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

            // Build the source 3D volume by placing each slice at its correct
            // physical Z position on a uniform grid.
            //
            //
            // This preserves the true physical inter-slice distances and lets ITK
            // resample correctly.
            var fileReader = new ImageFileReader();
            fileReader.SetLoadPrivateTags(false);

            // Read first slice to get 2D dimensions and pixel spacing
            fileReader.SetFileName(sortedSlices[0].FilePath);
            Image slice0 = fileReader.Execute();
            int nx = (int)slice0.GetSize()[0];
            int ny = (int)slice0.GetSize()[1];
            double sx = slice0.GetSpacing()[0];
            double sy = slice0.GetSpacing()[1];
            slice0.Dispose();

            double gridStep = (forcedSliceSpacingMm > 0) ? forcedSliceSpacingMm : 3.0;
            double z0grid = sortedSlices[0].ImagePositionPatient[2];
            double zNgrid = sortedSlices[sortedSlices.Count - 1].ImagePositionPatient[2];
            int nz = (int)Math.Round((zNgrid - z0grid) / gridStep) + 1;

            Console.WriteLine($"[ITK] Grid: {nz} slots at {gridStep:F4} mm from Z={z0grid:F3} to Z={z0grid + (nz - 1) * gridStep:F3}");

            // Allocate the 3D float32 volume — initialise to 0 (background filled below)
            Image src = new Image(
                new VectorUInt32(new uint[] { (uint)nx, (uint)ny, (uint)nz }),
                PixelIDValueEnum.sitkFloat32);

            IntPtr vol3DPtr = src.GetBufferAsFloat();
            int sliceFloats = nx * ny;
            int sliceBytes = sliceFloats * sizeof(float);

            // Fill unoccupied slots with the DICOM air value in float space.
            // RescaleSlope=1, RescaleIntercept=-1024, so stored air = 0, float air = -1024.
            // We'll use -1024.0f as the background so ITK's resampler fills border
            // regions with air rather than zero (which would be -1024 HU anyway for
            // slope=1/intercept=-1024, but let's be explicit).
            unsafe
            {
                float* p = (float*)vol3DPtr;
                int total = nz * sliceFloats;
                for (int k = 0; k < total; k++) p[k] = -1024.0f;
            }

            // ── Copy each DICOM slice into its correct Z slot in the 3-D buffer ───────────
            //
            // For each slice we project its IPP Z coordinate onto the uniform grid by
            // rounding to the nearest slot index:
            //
            //   zIdx = round( (sliceZ - z0grid) / gridStep )
            //
            // Slices that fall outside [0, nz) are skipped with a warning — this should
            // not happen with a well-formed series but can occur if the loader's Z range
            // and the grid extent disagree by more than half a grid step.
            //
            // Each 2-D slice is read fresh from disk, cast to float32, and memcpy'd
            // directly into the pre-allocated float buffer at the correct Z offset.
            // Reading slice-by-slice (rather than via ImageSeriesReader) guarantees that
            // the file order matches the loader's sort order and avoids ITK re-sorting
            // the files by its own internal heuristic.
            //
            // After the loop, occupiedCount reflects how many grid slots received real
            // data.  Any remaining slots (occupiedCount < nz) were left at the pre-fill
            // value of -1024.0f and will be filled by the interpolation pass that follows.

            int occupiedCount = 0;
            for (int i = 0; i < sortedSlices.Count; i++)
            {
                double sliceZ = sortedSlices[i].ImagePositionPatient[2];
                int zIdx = (int)Math.Round((sliceZ - z0grid) / gridStep);
                if (zIdx < 0 || zIdx >= nz)
                {
                    Console.WriteLine($"  [SKIP] Slice {i} Z={sliceZ:F3} maps to out-of-range index {zIdx}");
                    continue;
                }

                fileReader.SetFileName(sortedSlices[i].FilePath);
                Image slice2D = fileReader.Execute();
                Image sliceF = SimpleITK.Cast(slice2D, PixelIDValueEnum.sitkFloat32);
                slice2D.Dispose();

                IntPtr slicePtr = sliceF.GetBufferAsFloat();
                unsafe
                {
                    Buffer.MemoryCopy(
                        (void*)slicePtr,
                        (void*)((byte*)vol3DPtr + (long)zIdx * sliceBytes),
                        sliceBytes,
                        sliceBytes);
                }
                sliceF.Dispose();
                occupiedCount++;

                if ((i + 1) % 50 == 0 || i == sortedSlices.Count - 1)
                    Console.WriteLine($"  Copied {i + 1}/{sortedSlices.Count} slices …");
            }
            Console.WriteLine($"[ITK] Placed {occupiedCount}/{nz} slots ({nz - occupiedCount} empty = interpolated)");

            // Fill empty slots by linear interpolation between neighbouring filled slots.
            // Without this, the resampler sees -1024 air between real slices and
            // interpolates toward air, producing dark banded gaps in the output.
            unsafe
            {
                float* vol = (float*)vol3DPtr;
                // Track which slots were filled
                bool[] filled = new bool[nz];
                for (int i = 0; i < sortedSlices.Count; i++)
                {
                    double sliceZ = sortedSlices[i].ImagePositionPatient[2];
                    int zIdx = (int)Math.Round((sliceZ - z0grid) / gridStep);
                    if (zIdx >= 0 && zIdx < nz) filled[zIdx] = true;
                }

                // Forward pass: fill each empty slot from the nearest filled neighbours
                for (int z = 0; z < nz; z++)
                {
                    if (filled[z]) continue;

                    // Find nearest filled slot below and above
                    int lo = z - 1; while (lo >= 0 && !filled[lo]) lo--;
                    int hi = z + 1; while (hi < nz && !filled[hi]) hi++;

                    if (lo < 0 && hi >= nz) continue; // no neighbours at all
                    if (lo < 0) { lo = hi; }           // extrapolate from above
                    if (hi >= nz) { hi = lo; }         // extrapolate from below

                    float t = (lo == hi) ? 0.0f : (float)(z - lo) / (float)(hi - lo);

                    float* src_lo = vol + (long)lo * sliceFloats;
                    float* src_hi = vol + (long)hi * sliceFloats;
                    float* dst = vol + (long)z * sliceFloats;

                    for (int k = 0; k < sliceFloats; k++)
                        dst[k] = src_lo[k] + t * (src_hi[k] - src_lo[k]);

                    filled[z] = true;
                }
            }
            Console.WriteLine($"[ITK] Empty slots filled by linear interpolation.");

            double measuredSzNormal = gridStep;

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

            // Note: srcSize[2] == nz (grid slots), not sortedSlices.Count (filled slices) — expected.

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