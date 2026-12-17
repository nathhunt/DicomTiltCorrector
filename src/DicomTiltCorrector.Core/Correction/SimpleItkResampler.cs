using System.Runtime.InteropServices;
using FellowOakDicom;
using FellowOakDicom.Imaging;
using itk.simple;

namespace DicomTiltCorrector.Core.Correction;

/// <summary>
/// Converts a sorted list of tilted DICOM slices into a SimpleITK
/// <see cref="Image"/> resampled to standard identity (LPS-aligned) orientation.
/// </summary>
public static class SimpleItkResampler
{
    /// <summary>
    /// The geometry of the source volume as SimpleITK needs it: voxel (i, j, k) is at
    /// origin + i·sx·row + j·sy·col + k·|step|·(step / |step|).
    /// </summary>
    /// <remarks>
    /// The third axis is the actual step between consecutive slices' ImagePositionPatient, not the
    /// slice normal. With gantry tilt the couch moves along z while the image planes are tilted, so
    /// each slice is shifted within its plane relative to the one before; stacking the slices along
    /// the normal instead would shear the volume (the error grows by |step|·sin(tilt) per slice).
    /// The direction matrix is then not orthogonal, which SimpleITK's resampling handles: it maps
    /// each output point back through the inverse of direction × spacing.
    /// </remarks>
    public readonly record struct SourceGeometry(double[] Origin, double[] Direction, double[] Spacing, uint[] Size);

    /// <summary>Works out <see cref="SourceGeometry"/> from the sorted slices' tags (no pixel data needed).</summary>
    public static SourceGeometry ComputeSourceGeometry(IReadOnlyList<DicomSeriesLoader.SliceInfo> sortedSlices, double fallbackThickness)
    {
        var ds0 = sortedSlices[0].Dataset;
        var (rowDir, colDir) = OrientationHelper.ParseIOP(ds0.GetString(DicomTag.ImageOrientationPatient));
        var pixSpac = ds0.GetValues<double>(DicomTag.PixelSpacing);   // [row spacing (y), column spacing (x)]

        int nx = ds0.GetSingleValue<int>(DicomTag.Columns);
        int ny = ds0.GetSingleValue<int>(DicomTag.Rows);
        int nz = sortedSlices.Count;

        double[] step = DicomSeriesLoader.SliceStep(sortedSlices, fallbackThickness);
        double sz = OrientationHelper.Length(step);
        double[] stackDir = { step[0] / sz, step[1] / sz, step[2] / sz };

        // Row-major: columns are the image's x (row direction), y (column direction) and z (slice step).
        double[] direction =
        {
            rowDir[0], colDir[0], stackDir[0],
            rowDir[1], colDir[1], stackDir[1],
            rowDir[2], colDir[2], stackDir[2],
        };
        double[] ipp0 = sortedSlices[0].ImagePositionPatient;
        return new SourceGeometry(new[] { ipp0[0], ipp0[1], ipp0[2] }, direction,
                                  new[] { pixSpac[1], pixSpac[0], sz }, new[] { (uint)nx, (uint)ny, (uint)nz });
    }

    /// <summary>
    /// Builds an ITK image from the supplied slices and resamples it to an
    /// axis-aligned (identity direction) grid.
    /// </summary>
    /// <remarks>
    /// Steps:
    /// <list type="number">
    ///   <item>Work out the source geometry (<see cref="ComputeSourceGeometry"/>).</item>
    ///   <item>Decode each slice to HU with its own RescaleSlope/Intercept (<see cref="PixelCodec.DecodeToHu"/>)
    ///         straight into a <c>sitkFloat32</c> image.</item>
    ///   <item>Compute the axis-aligned bounding box via <see cref="VolumeGeometry.ComputeAxisAlignedBoundingBox"/>
    ///         so no anatomy is clipped when tilt rotates corners outside the original XY footprint.</item>
    ///   <item>Resample with <c>ResampleImageFilter</c> using identity direction, linear interpolation,
    ///         and a background of −1000 HU (air).</item>
    /// </list>
    /// </remarks>
    /// <param name="sortedSlices">Slices sorted along the normal, as returned by <see cref="DicomSeriesLoader.Load"/>; with pixel data.</param>
    /// <param name="progress">Progress sink for status messages.</param>
    /// <param name="outputSliceSpacingMm">Output Z spacing (from <see cref="SliceSpacingCalculator.Compute"/>).</param>
    /// <returns>A 3-D <c>sitkFloat32</c> HU image in identity orientation. Caller disposes it.</returns>
    public static Image Resample(IReadOnlyList<DicomSeriesLoader.SliceInfo> sortedSlices,
                                 IProgress<string> progress,
                                 double outputSliceSpacingMm,
                                 CancellationToken ct = default)
    {
        if (sortedSlices == null || sortedSlices.Count == 0)
            throw new ArgumentException("sortedSlices must not be null or empty.");
        if (outputSliceSpacingMm <= 0) throw new ArgumentOutOfRangeException(nameof(outputSliceSpacingMm));

        var geo = ComputeSourceGeometry(sortedSlices, outputSliceSpacingMm);
        int nx = (int)geo.Size[0], ny = (int)geo.Size[1], nz = (int)geo.Size[2];
        int planePixels = nx * ny;

        // ── Pixels → HU, slice by slice, straight into the ITK buffer ─────
        Image src = new Image((uint)nx, (uint)ny, (uint)nz, PixelIDValueEnum.sitkFloat32);
        try
        {
            IntPtr bufferPtr = src.GetBufferAsFloat();   // x fastest, then y, then z
            var plane = new float[planePixels];
            for (int z = 0; z < nz; z++)
            {
                ct.ThrowIfCancellationRequested();
                var ds = sortedSlices[z].Dataset;
                bool signed = ds.GetSingleValueOrDefault(DicomTag.PixelRepresentation, (ushort)0) == 1;
                int bitsStored = ds.GetSingleValueOrDefault(DicomTag.BitsStored, (ushort)16);
                double slope = ds.GetSingleValueOrDefault(DicomTag.RescaleSlope, 1.0);
                double intercept = ds.GetSingleValueOrDefault(DicomTag.RescaleIntercept, 0.0);
                int? padding = ds.Contains(DicomTag.PixelPaddingValue) ? ReadPadding(ds, signed) : null;

                byte[] raw = DicomPixelData.Create(ds).GetFrame(0).Data;
                PixelCodec.DecodeToHu(raw, plane, signed, bitsStored, slope == 0 ? 1.0 : slope, intercept, padding);
                Marshal.Copy(plane, 0, IntPtr.Add(bufferPtr, z * planePixels * sizeof(float)), planePixels);
            }

            src.SetSpacing(new VectorDouble(geo.Spacing));
            src.SetOrigin(new VectorDouble(geo.Origin));
            src.SetDirection(new VectorDouble(geo.Direction));

            var d = geo.Direction;
            DicomTiltCorrector.Core.Logging.AppLog.Debug($"[ITK] Input size     : {nx} x {ny} x {nz}");
            DicomTiltCorrector.Core.Logging.AppLog.Debug($"[ITK] Input spacing  : {geo.Spacing[0]:F4} x {geo.Spacing[1]:F4} x {geo.Spacing[2]:F4} mm (slice step)");
            DicomTiltCorrector.Core.Logging.AppLog.Debug($"[ITK] Input origin   : ({geo.Origin[0]:F3}, {geo.Origin[1]:F3}, {geo.Origin[2]:F3})");
            DicomTiltCorrector.Core.Logging.AppLog.Debug($"[ITK] Row direction  : ({d[0]:F6}, {d[3]:F6}, {d[6]:F6})");
            DicomTiltCorrector.Core.Logging.AppLog.Debug($"[ITK] Col direction  : ({d[1]:F6}, {d[4]:F6}, {d[7]:F6})");
            DicomTiltCorrector.Core.Logging.AppLog.Debug($"[ITK] Slice step dir : ({d[2]:F6}, {d[5]:F6}, {d[8]:F6})");

            // ── Output grid: the axis-aligned bounding box of the tilted volume ──
            double outSx = geo.Spacing[0], outSy = geo.Spacing[1], outSz = outputSliceSpacingMm;
            var (aabbOrigin, gridSize) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                geo.Origin, geo.Direction, geo.Spacing, geo.Size, outSx, outSy, outSz);

            progress.Report($"Resampling {nx} × {ny} × {nz} → {gridSize[0]} × {gridSize[1]} × {gridSize[2]} voxels " +
                            $"({outSx:F3} × {outSy:F3} × {outSz:F3} mm, linear)…");
            DicomTiltCorrector.Core.Logging.AppLog.Debug($"[ITK] Output origin  : ({aabbOrigin[0]:F3}, {aabbOrigin[1]:F3}, {aabbOrigin[2]:F3})");

            ct.ThrowIfCancellationRequested();

            using var resample = new ResampleImageFilter();
            resample.SetOutputDirection(new VectorDouble(new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }));
            resample.SetOutputOrigin(new VectorDouble(aabbOrigin));
            resample.SetOutputSpacing(new VectorDouble(new[] { outSx, outSy, outSz }));
            resample.SetSize(new VectorUInt32(gridSize));
            resample.SetInterpolator(InterpolatorEnum.sitkLinear);
            resample.SetDefaultPixelValue(PixelCodec.BackgroundHu);
            resample.SetOutputPixelType(PixelIDValueEnum.sitkFloat32);

            Image result = resample.Execute(src);
            return result;
        }
        finally
        {
            src.Dispose();
        }
    }

    /// <summary>PixelPaddingValue as a stored value (it has the pixel data's signedness: US or SS).</summary>
    private static int? ReadPadding(DicomDataset ds, bool signed)
    {
        try
        {
            var item = ds.GetDicomItem<DicomElement>(DicomTag.PixelPaddingValue);
            if (item == null || item.Count == 0) return null;
            int v = item.ValueRepresentation == DicomVR.SS ? item.Get<short>(0) : item.Get<ushort>(0);
            if (signed && v > short.MaxValue) v -= 65536;   // US read of a signed value
            return v;
        }
        catch { return null; }
    }
}
