using System;
using System.Collections.Generic;
using FellowOakDicom;
using itk.simple;

namespace DicomTiltCorrector
{
    /// <summary>
    /// Uses SimpleITK to resample a tilted DICOM series into a standard axial
    /// volume with identity direction cosines (HFS IOP = "1\0\0\0\1\0").
    ///
    /// CRITICAL: The series file list MUST be supplied by the caller (from
    /// <see cref="DicomSeriesLoader"/>) in the correct slice order.  Do NOT
    /// use ITK's own series-discovery (<c>GetGDCMSeriesFileNames</c>) — when
    /// multiple series or interleaved acquisitions exist in the same folder,
    /// ITK may load a different subset or ordering than the loader, producing
    /// a completely wrong origin, spacing, and pixel mapping.
    /// </summary>
    public class SimpleItkResampler
    {
        /// <summary>
        /// Resample the volume described by <paramref name="sortedSlices"/> to
        /// identity orientation and return the corrected SimpleITK Image.
        /// </summary>
        /// <param name="sortedSlices">
        ///   Slices sorted by SlicePosition as produced by
        ///   <see cref="DicomSeriesLoader.Load"/>.  The file paths are fed
        ///   directly to ITK's ImageSeriesReader so that both the loader and
        ///   the resampler operate on exactly the same files in the same order.
        /// </param>
        /// <param name="forcedSliceSpacingMm">
        ///   True centre-to-centre slice spacing (mm) measured from the DICOM
        ///   IPP values by <see cref="SliceSpacingCalculator"/>.  Used to set
        ///   the output Z voxel spacing.  Pass ≤ 0 to use the spacing ITK
        ///   measures directly from the series geometry.
        /// </param>
        public Image Resample(IReadOnlyList<DicomSeriesLoader.SliceInfo> sortedSlices,
                              double forcedSliceSpacingMm = 0)
        {
            if (sortedSlices == null || sortedSlices.Count == 0)
                throw new ArgumentException("sortedSlices must not be null or empty.");

            // ── 1. Read the series using ITK's ImageSeriesReader ───────────────
            //
            // Supply the file list in loader sort order (sorted by SlicePosition
            // projection onto the slice normal).  ImageSeriesReader respects this
            // order when given an explicit VectorString — it does NOT re-sort
            // internally, unlike GetGDCMSeriesFileNames which applies its own
            // heuristic and may pick a different subset or ordering when multiple
            // series share a folder.
            //
            // Using ImageSeriesReader instead of manual per-slice memcpy gives us:
            //   • Correct physical geometry (origin, spacing, direction) derived
            //     directly from the DICOM IPP/IOP metadata of every slice.
            //   • No uniform-grid snapping, so non-uniform or irregular slice
            //     spacing is handled exactly rather than approximated.
            //   • No slot-collision risk (two slices rounding to the same index).
            //   • No need for a separate interpolation pass to fill empty slots.
            Console.WriteLine($"[ITK] Reading {sortedSlices.Count} slices via ImageSeriesReader …");

            var fileNames = new VectorString();
            foreach (var slice in sortedSlices)
                fileNames.Add(slice.FilePath);

            var seriesReader = new ImageSeriesReader();
            seriesReader.SetFileNames(fileNames);
            seriesReader.LoadPrivateTagsOff();

            Image src = seriesReader.Execute();

            // ── 2. Report what ITK loaded ──────────────────────────────────────
            VectorDouble srcSpacing = src.GetSpacing();
            VectorUInt32 srcSize = src.GetSize();
            VectorDouble srcOrigin = src.GetOrigin();
            VectorDouble srcDir = src.GetDirection();

            Console.WriteLine($"[ITK] Input size     : {srcSize[0]} × {srcSize[1]} × {srcSize[2]}");
            Console.WriteLine($"[ITK] Input spacing  : {srcSpacing[0]:F4} × {srcSpacing[1]:F4} × {srcSpacing[2]:F4} mm");
            Console.WriteLine($"[ITK] Input origin   : ({srcOrigin[0]:F3}, {srcOrigin[1]:F3}, {srcOrigin[2]:F3})");
            Console.WriteLine($"[ITK] Input dir[0]   : ({srcDir[0]:F6}, {srcDir[1]:F6}, {srcDir[2]:F6})");
            Console.WriteLine($"[ITK] Input dir[1]   : ({srcDir[3]:F6}, {srcDir[4]:F6}, {srcDir[5]:F6})");
            Console.WriteLine($"[ITK] Input dir[2]   : ({srcDir[6]:F6}, {srcDir[7]:F6}, {srcDir[8]:F6})");

            // ── 3. Choose output spacing ───────────────────────────────────────
            double outSx = srcSpacing[0];
            double outSy = srcSpacing[1];
            double outSz = (forcedSliceSpacingMm > 0) ? forcedSliceSpacingMm : srcSpacing[2];

            Console.WriteLine($"[ITK] Output spacing : {outSx:F4} × {outSy:F4} × {outSz:F4} mm");

            // ── 4. Compute output bounding box ─────────────────────────────────
            //
            // The tilted input volume's axis-aligned bounding box (AABB) defines
            // the output extent.  We pass the full input geometry so that no
            // anatomy is clipped when the gantry tilt rotates corner voxels
            // outside the original X/Y footprint.
            var (aabbOrigin, gridSize) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                origin: new[] { srcOrigin[0], srcOrigin[1], srcOrigin[2] },
                direction: new[]
                {
                    srcDir[0], srcDir[1], srcDir[2],
                    srcDir[3], srcDir[4], srcDir[5],
                    srcDir[6], srcDir[7], srcDir[8]
                },
                spacing: new[] { srcSpacing[0], srcSpacing[1], srcSpacing[2] },
                size: new[] { srcSize[0], srcSize[1], srcSize[2] },
                outSx: outSx,
                outSy: outSy,
                outSz: outSz);

            var outOrigin = new VectorDouble(aabbOrigin);
            var outSize = new VectorUInt32(gridSize);

            Console.WriteLine($"[ITK] Output size    : {outSize[0]} × {outSize[1]} × {outSize[2]}");
            Console.WriteLine($"[ITK] Output origin  : ({outOrigin[0]:F3}, {outOrigin[1]:F3}, {outOrigin[2]:F3})");

            // ── 5. Identity direction ──────────────────────────────────────────
            //
            // The output volume is resampled into standard HFS axial orientation:
            // X → left-to-right, Y → posterior-to-anterior, Z → inferior-to-superior.
            var identityDir = new VectorDouble(new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 });

            // ── 6. Resample ────────────────────────────────────────────────────
            //
            // Linear interpolation is used to avoid aliasing artefacts at the
            // resampled voxel boundaries.  The default pixel value is set to the
            // corner voxel of the source volume (typically air, ~ -1024 HU) so
            // that regions outside the original FOV are filled with a clinically
            // neutral background rather than zero (which would be water density).
            Console.WriteLine("[ITK] Resampling with linear interpolation …");

            Image srcFloat = SimpleITK.Cast(src, PixelIDValueEnum.sitkFloat64);
            double bgValue = srcFloat.GetPixelAsDouble(new VectorUInt32(new uint[] { 0, 0, 0 }));
            srcFloat.Dispose();

            var resample = new ResampleImageFilter();
            resample.SetOutputDirection(identityDir);
            resample.SetOutputOrigin(outOrigin);
            resample.SetOutputSpacing(new VectorDouble(new double[] { outSx, outSy, outSz }));
            resample.SetSize(outSize);
            resample.SetInterpolator(InterpolatorEnum.sitkLinear);
            resample.SetDefaultPixelValue(bgValue);

            Image result = resample.Execute(src);

            VectorDouble resDir = result.GetDirection();
            Console.WriteLine($"[ITK] Result dir[0]  : ({resDir[0]:F6}, {resDir[1]:F6}, {resDir[2]:F6})");
            Console.WriteLine($"[ITK] Result dir[1]  : ({resDir[3]:F6}, {resDir[4]:F6}, {resDir[5]:F6})");
            Console.WriteLine($"[ITK] Result dir[2]  : ({resDir[6]:F6}, {resDir[7]:F6}, {resDir[8]:F6})");
            Console.WriteLine("[ITK] Resampling complete.");

            src.Dispose();
            return result;
        }
    }
}