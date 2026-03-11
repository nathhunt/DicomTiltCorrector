using System;
using itk.simple;

namespace DicomTiltCorrector
{
    /// <summary>
    /// Uses SimpleITK to resample a tilted DICOM series into a standard axial
    /// volume whose direction cosines are the HFS identity matrix:
    ///
    ///     [ 1  0  0 ]
    ///     [ 0  1  0 ]   →  DICOM IOP = "1\0\0\0\1\0"
    ///     [ 0  0  1 ]
    ///
    /// How it works
    /// ─────────────
    /// SimpleITK stores a volume as:
    ///     physical_point = origin + direction_matrix * diag(spacing) * index
    ///
    /// The direction matrix is built from the DICOM IOP tag:
    ///     col 0 = row cosine  (IOP[0..2])
    ///     col 1 = col cosine  (IOP[3..5])
    ///     col 2 = row × col   (slice normal, computed by ITK from IOP)
    ///
    /// For a tilted series that matrix is NOT the identity. When we ask
    /// ResampleImageFilter to produce an output with the identity direction,
    /// ITK's built-in transform pipeline correctly maps every output voxel
    /// back through the tilted input coordinate system via bilinear/B-Spline
    /// interpolation — no additional transform object is needed.
    ///
    /// We only need to supply the correct output:
    ///   • direction  = identity  (no tilt)
    ///   • origin     = min-corner of the AABB that encloses the tilted volume
    ///   • spacing    = original in-plane spacing  ×  original slice spacing
    ///   • size       = ceil(AABB extent / spacing)
    ///
    /// The AABB calculation is delegated to <see cref="VolumeGeometry.ComputeAxisAlignedBoundingBox"/>
    /// so it can be tested independently without any ITK or DICOM infrastructure.
    /// </summary>
    public class SimpleItkResampler
    {
        /// <summary>
        /// Read the series in <paramref name="inputFolder"/>, resample to HFS identity
        /// orientation and return the corrected SimpleITK <see cref="Image"/>.
        /// </summary>
        /// <param name="inputFolder">Folder containing the tilted DICOM slice files.</param>
        /// <param name="forcedSliceSpacingMm">
        ///   Override the Z spacing of the output grid (mm).
        ///   Pass ≤ 0 to use the spacing ITK detected from the series.
        /// </param>
        public Image Resample(string inputFolder, double forcedSliceSpacingMm = 0)
        {
            // ── 1. Read the tilted volume ──────────────────────────────────────
            Console.WriteLine("[ITK] Reading DICOM series …");

            var seriesIds = ImageSeriesReader.GetGDCMSeriesIDs(inputFolder);
            if (seriesIds.Count == 0)
                throw new InvalidOperationException(
                    "SimpleITK: no DICOM series found in: " + inputFolder);

            string seriesUID = seriesIds[0];
            Console.WriteLine($"[ITK] Series UID : {seriesUID}");

            var reader = new ImageSeriesReader();
            reader.SetFileNames(ImageSeriesReader.GetGDCMSeriesFileNames(inputFolder, seriesUID));
            Image src = reader.Execute();

            // ── 2. Report what ITK loaded ──────────────────────────────────────
            VectorDouble srcSpacing = src.GetSpacing();    // [sx, sy, sz]
            VectorUInt32 srcSize    = src.GetSize();       // [nx, ny, nz]
            VectorDouble srcOrigin  = src.GetOrigin();     // LPS of voxel [0,0,0]
            VectorDouble srcDir     = src.GetDirection();  // 9-element row-major 3×3

            Console.WriteLine($"[ITK] Input size     : {srcSize[0]} × {srcSize[1]} × {srcSize[2]}");
            Console.WriteLine($"[ITK] Input spacing  : {srcSpacing[0]:F4} × {srcSpacing[1]:F4} × {srcSpacing[2]:F4} mm");
            Console.WriteLine($"[ITK] Input origin   : ({srcOrigin[0]:F3}, {srcOrigin[1]:F3}, {srcOrigin[2]:F3})");
            Console.WriteLine($"[ITK] Input dir[0]   : ({srcDir[0]:F6}, {srcDir[1]:F6}, {srcDir[2]:F6})");
            Console.WriteLine($"[ITK] Input dir[1]   : ({srcDir[3]:F6}, {srcDir[4]:F6}, {srcDir[5]:F6})");
            Console.WriteLine($"[ITK] Input dir[2]   : ({srcDir[6]:F6}, {srcDir[7]:F6}, {srcDir[8]:F6})");

            // ── 3. Measure tilt ────────────────────────────────────────────────
            double tiltDeg = SliceNormalTiltDeg(srcDir);
            Console.WriteLine($"[ITK] Tilt angle     : {tiltDeg:F4}°");

            if (tiltDeg < 0.05)
            {
                Console.WriteLine("[ITK] Tilt is negligible — returning volume unchanged.");
                return src;
            }

            // ── 4. Choose output spacing ───────────────────────────────────────
            double outSx = srcSpacing[0];
            double outSy = srcSpacing[1];
            double outSz = (forcedSliceSpacingMm > 0) ? forcedSliceSpacingMm : srcSpacing[2];

            Console.WriteLine($"[ITK] Output spacing : {outSx:F4} × {outSy:F4} × {outSz:F4} mm");

            // ── 5. Compute output bounding box (identity direction) ────────────
            // Delegates to VolumeGeometry so the pure geometry logic can be
            // unit-tested without any ITK or DICOM infrastructure.
            var (aabbOrigin, gridSize) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                origin:    new[] { srcOrigin[0], srcOrigin[1], srcOrigin[2] },
                direction: new[]
                {
                    srcDir[0], srcDir[1], srcDir[2],
                    srcDir[3], srcDir[4], srcDir[5],
                    srcDir[6], srcDir[7], srcDir[8]
                },
                spacing:   new[] { srcSpacing[0], srcSpacing[1], srcSpacing[2] },
                size:      new[] { srcSize[0], srcSize[1], srcSize[2] },
                outSx:     outSx,
                outSy:     outSy,
                outSz:     outSz);

            var outOrigin = new VectorDouble(aabbOrigin);
            var outSize   = new VectorUInt32(gridSize);

            Console.WriteLine($"[ITK] Output size    : {outSize[0]} × {outSize[1]} × {outSize[2]}");
            Console.WriteLine($"[ITK] Output origin  : ({outOrigin[0]:F3}, {outOrigin[1]:F3}, {outOrigin[2]:F3})");

            // ── 6. Build identity direction ────────────────────────────────────
            var identityDir = new VectorDouble(new double[]
            {
                1, 0, 0,
                0, 1, 0,
                0, 0, 1
            });

            // ── 7. Resample ────────────────────────────────────────────────────
            Console.WriteLine("[ITK] Resampling with B-Spline interpolation …");

            double bgValue = src.GetPixelAsDouble(new VectorUInt32(new uint[] { 0, 0, 0 }));

            var resample = new ResampleImageFilter();
            resample.SetOutputDirection(identityDir);
            resample.SetOutputOrigin(outOrigin);
            resample.SetOutputSpacing(new VectorDouble(new double[] { outSx, outSy, outSz }));
            resample.SetSize(outSize);
            resample.SetInterpolator(InterpolatorEnum.sitkBSpline);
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

        // ── Private helpers ───────────────────────────────────────────────────

        /// <summary>
        /// Angle (degrees) between the volume's Z-axis (slice normal, column 2
        /// of the direction matrix) and the LPS Z-axis (0, 0, 1).
        /// </summary>
        private static double SliceNormalTiltDeg(VectorDouble dir)
        {
            double nx = dir[2], ny = dir[5], nz = dir[8];
            double cosAngle = Math.Abs(nz) / Math.Sqrt(nx * nx + ny * ny + nz * nz);
            return Math.Acos(Math.Min(1.0, cosAngle)) * 180.0 / Math.PI;
        }
    }
}
