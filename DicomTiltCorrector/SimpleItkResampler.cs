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
        ///   the output Z voxel spacing.  Pass ≤ 0 to use srcSpacing[2].
        /// </param>
        public Image Resample(IReadOnlyList<DicomSeriesLoader.SliceInfo> sortedSlices,
                              double forcedSliceSpacingMm = 0)
        {
            if (sortedSlices == null || sortedSlices.Count == 0)
                throw new ArgumentException("sortedSlices must not be null or empty.");

            // ── 1. Build the file-name list in loader sort order ───────────────
            //
            // Pass the files to ITK in exactly the order the loader sorted them
            // (by SlicePosition projection onto the slice normal).  This ensures
            // ITK builds the 3-D volume with the correct origin and spacing even
            // when the folder contains interleaved series or out-of-order files.
            Console.WriteLine($"[ITK] Reading {sortedSlices.Count} slices in loader sort order …");

            // Read each slice and copy its pixel buffer directly into the 3D volume.
            // This is ~100× faster than SimpleITK.Paste and avoids the JoinSeries
            // 3D pixel-type restriction. It also guarantees our loader sort order
            // is respected exactly — ImageSeriesReader re-sorts by DICOM metadata.
            var fileReader = new ImageFileReader();
            fileReader.SetLoadPrivateTags(false);

            // Read first slice to get 2D dimensions and pixel spacing
            fileReader.SetFileName(sortedSlices[0].FilePath);
            Image slice0 = fileReader.Execute();
            int nx = (int)slice0.GetSize()[0];
            int ny = (int)slice0.GetSize()[1];
            double sx = slice0.GetSpacing()[0];
            double sy = slice0.GetSpacing()[1];
            int nz = sortedSlices.Count;
            slice0.Dispose();

            // Measured inter-slice distance along the slice normal
            double measuredSzNormal = (nz > 1)
                ? Math.Abs(sortedSlices[nz - 1].SlicePosition - sortedSlices[0].SlicePosition) / (nz - 1)
                : 1.0;

            // Allocate the output 3D float32 volume (all zeros initially)
            Image src = new Image(
                new VectorUInt32(new uint[] { (uint)nx, (uint)ny, (uint)nz }),
                PixelIDValueEnum.sitkFloat32);

            // Get a direct pointer to the 3D volume's pixel buffer
            IntPtr vol3DPtr = src.GetBufferAsFloat();
            int sliceFloats = nx * ny;
            int sliceBytes = sliceFloats * sizeof(float);

            for (int i = 0; i < nz; i++)
            {
                fileReader.SetFileName(sortedSlices[i].FilePath);
                Image slice2D = fileReader.Execute();
                Image sliceF = SimpleITK.Cast(slice2D, PixelIDValueEnum.sitkFloat32);
                slice2D.Dispose();

                // Copy this slice's floats into the correct Z plane of the volume
                IntPtr slicePtr = sliceF.GetBufferAsFloat();
                unsafe
                {
                    Buffer.MemoryCopy(
                        (void*)slicePtr,
                        (void*)(vol3DPtr + i * sliceBytes),
                        sliceBytes,
                        sliceBytes);
                }
                sliceF.Dispose();

                if ((i + 1) % 50 == 0 || i == nz - 1)
                    Console.WriteLine($"  Copied {i + 1}/{nz} slices …");
            }

            // Set geometry: spacing, origin, direction
            src.SetSpacing(new VectorDouble(new double[] { sx, sy, measuredSzNormal }));

            // Set origin to the first slice's IPP
            double[] ipp0 = sortedSlices[0].ImagePositionPatient;
            src.SetOrigin(new VectorDouble(new double[] { ipp0[0], ipp0[1], ipp0[2] }));

            // Restore direction matrix from first slice's IOP.
            // JoinSeries sets direction to identity — we must put the tilted
            // matrix back so that the AABB calculation and the resample transform
            // both operate in the correct physical coordinate frame.
            //
            // ITK SetDirection is row-major, 9 elements laid out as:
            //   [row0_x, row0_y, row0_z,  row1_x, row1_y, row1_z,  row2_x, row2_y, row2_z]
            // where the three rows are the LPS-X, LPS-Y, and LPS-Z axis directions
            // expressed in the image's own coordinate system.
            //
            // For DICOM IOP the columns of the direction matrix are:
            //   col0 = row cosine  (IOP[0..2])   — X axis in patient space
            //   col1 = col cosine  (IOP[3..5])   — Y axis in patient space
            //   col2 = slice normal (row × col)  — Z axis in patient space
            //
            // So the rows of the ITK direction matrix are the transposes of those,
            // i.e. the X/Y/Z components of each cosine vector:
            var firstDs = sortedSlices[0].DicomFile.Dataset;
            string iopStr = firstDs.GetString(FellowOakDicom.DicomTag.ImageOrientationPatient)
                            ?? "1\\0\\0\\0\\1\\0";
            var (iopRow, iopCol) = OrientationHelper.ParseIOP(iopStr);
            double[] iopNormal = OrientationHelper.SliceNormal(iopRow, iopCol);
            // Row-major layout: each row = one LPS axis expressed in image coords
            src.SetDirection(new VectorDouble(new double[]
            {
                iopRow[0],    iopCol[0],    iopNormal[0],   // LPS-X row
                iopRow[1],    iopCol[1],    iopNormal[1],   // LPS-Y row
                iopRow[2],    iopCol[2],    iopNormal[2]    // LPS-Z row
            }));

            Console.WriteLine($"[ITK] Corrected origin   : ({ipp0[0]:F3}, {ipp0[1]:F3}, {ipp0[2]:F3})");
            Console.WriteLine($"[ITK] Corrected Z spacing: {measuredSzNormal:F4} mm (along normal)");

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

            if ((int)srcSize[2] != sortedSlices.Count)
                Console.WriteLine($"[ITK] WARNING: ITK loaded {srcSize[2]} slices but loader " +
                                  $"provided {sortedSlices.Count}.");

            // ── 3. Choose output spacing ───────────────────────────────────────
            double outSx = srcSpacing[0];
            double outSy = srcSpacing[1];
            double outSz = (forcedSliceSpacingMm > 0) ? forcedSliceSpacingMm : srcSpacing[2];

            Console.WriteLine($"[ITK] Output spacing : {outSx:F4} × {outSy:F4} × {outSz:F4} mm");

            // ── 4. Compute output bounding box ─────────────────────────────────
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
            var identityDir = new VectorDouble(new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 });

            // ── 6. Resample ────────────────────────────────────────────────────
            Console.WriteLine("[ITK] Resampling with Linear interpolation …");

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