using FellowOakDicom;
using static DicomTiltCorrector.Core.Correction.DicomSeriesLoader;

namespace DicomTiltCorrector.Core.Correction;

public static class DicomLoadValidators
{
    // Maximum per-element sum-of-absolute-differences allowed between a
    // slice's IOP and the reference IOP before the slice is rejected.
    private const double IopTolerance = 0.01;

    // Maximum deviation from the reference slice gap before spacing is
    // considered non-uniform.
    internal const double SpacingTolerance = 0.01; // mm

    private static string Sop(SliceInfo s) => s.Dataset.GetString(DicomTag.SOPInstanceUID) ?? "(no SOPInstanceUID)";

    /// <summary>
    /// Throws if more than one SeriesInstanceUID is present in the candidate list.
    /// </summary>
    public static void AssertSingleSeries(List<SliceInfo> candidates)
    {
        var uids = candidates
            .Select(s => s.Dataset.GetString(DicomTag.SeriesInstanceUID) ?? "")
            .Distinct()
            .OrderBy(u => u)
            .ToList();

        if (uids.Count > 1)
            throw new InvalidOperationException(
                $"Input contains {uids.Count} distinct SeriesInstanceUIDs. " +
                $"Exactly one series is needed.\n" +
                $"  UIDs found:\n" +
                string.Join("\n", uids.Select(u => $"    {u}")));
    }

    /// <summary>
    /// Throws if any slice's IOP differs from the first slice's IOP by more
    /// than <see cref="IopTolerance"/>. Returns the reference IOP on success.
    /// </summary>
    public static (double[] row, double[] col) AssertUniformIop(List<SliceInfo> candidates)
    {
        string iopStr0 = candidates[0].Dataset.GetString(DicomTag.ImageOrientationPatient)!;
        var (refRow, refCol) = OrientationHelper.ParseIOP(iopStr0);

        foreach (var s in candidates)
        {
            string iopStr = s.Dataset.GetString(DicomTag.ImageOrientationPatient)!;
            var (row, col) = OrientationHelper.ParseIOP(iopStr);

            double diff = Math.Abs(row[0] - refRow[0]) + Math.Abs(row[1] - refRow[1]) + Math.Abs(row[2] - refRow[2])
                        + Math.Abs(col[0] - refCol[0]) + Math.Abs(col[1] - refCol[1]) + Math.Abs(col[2] - refCol[2]);

            if (diff > IopTolerance)
                throw new InvalidOperationException(
                    $"IOP mismatch on slice '{Sop(s)}' (diff={diff:F4}). " +
                    $"All slices must share the same ImageOrientationPatient.\n" +
                    $"  Reference : [{string.Join(", ", refRow.Concat(refCol).Select(v => v.ToString("F6")))}]\n" +
                    $"  This slice: [{string.Join(", ", row.Concat(col).Select(v => v.ToString("F6")))}]");
        }

        return (refRow, refCol);
    }

    /// <summary>
    /// Throws if two slices share a position, or if the step between any two consecutive slices
    /// deviates from the first step by more than <see cref="SpacingTolerance"/> mm, either along
    /// the slice normal or in any direction (a slice shifted sideways within its plane).
    /// Assumes slices are already sorted by <see cref="SliceInfo.SlicePosition"/>.
    /// </summary>
    public static void AssertUniformSpacing(List<SliceInfo> slices)
    {
        if (slices.Count < 2) return;

        double refGap = slices[1].SlicePosition - slices[0].SlicePosition;
        double[] refStep = Sub(slices[1].ImagePositionPatient, slices[0].ImagePositionPatient);

        if (refGap <= SpacingTolerance)
            throw new InvalidOperationException(
                $"Slices '{Sop(slices[0])}' and '{Sop(slices[1])}' are at the same position ({slices[0].SlicePosition:F3} mm). " +
                "The series may contain duplicate slices.");

        for (int i = 1; i < slices.Count - 1; i++)
        {
            double gap = slices[i + 1].SlicePosition - slices[i].SlicePosition;
            double delta = Math.Abs(gap - refGap);

            if (delta > SpacingTolerance)
                throw new InvalidOperationException(
                    $"Non-uniform slice spacing detected between slices {i} and {i + 1} " +
                    $"('{Sop(slices[i])}' → '{Sop(slices[i + 1])}').\n" +
                    $"  Expected gap : {refGap:F4} mm\n" +
                    $"  Actual gap   : {gap:F4} mm\n" +
                    $"  Delta        : {delta:F4} mm\n" +
                    $"The series may contain gaps, duplicate slices, or mixed acquisitions.");

            double[] step = Sub(slices[i + 1].ImagePositionPatient, slices[i].ImagePositionPatient);
            double off = OrientationHelper.Length(Sub(step, refStep));
            if (off > SpacingTolerance * 2)
                throw new InvalidOperationException(
                    $"Slices {i} and {i + 1} ('{Sop(slices[i])}' → '{Sop(slices[i + 1])}') are not stacked like the others: " +
                    $"the step between their positions differs from the first step by {off:F4} mm.\n" +
                    $"  First step : ({refStep[0]:F3}, {refStep[1]:F3}, {refStep[2]:F3}) mm\n" +
                    $"  This step  : ({step[0]:F3}, {step[1]:F3}, {step[2]:F3}) mm");
        }
    }

    /// <summary>
    /// Throws if any slice is missing the PatientPosition tag, if multiple distinct values are
    /// found, or if the position is not one of HFS, FFS, HFP and FFP. Returns the position.
    /// </summary>
    public static PatientOrientation AssertPatientPosition(List<SliceInfo> slices)
    {
        var missing = slices.Where(s => string.IsNullOrWhiteSpace(s.Dataset.GetSingleValueOrDefault(DicomTag.PatientPosition, ""))).ToList();
        if (missing.Any())
            throw new InvalidOperationException(
                $"PatientPosition tag is missing from {missing.Count} slice(s):\n" +
                string.Join("\n", missing.Take(10).Select(s => $"  {Sop(s)}")));

        var positions = slices.Select(s => s.Dataset.GetSingleValueOrDefault(DicomTag.PatientPosition, "").Trim()).Distinct().ToList();
        if (positions.Count > 1)
            throw new InvalidOperationException(
                $"Multiple PatientPosition values found in series: {string.Join(", ", positions)}. " +
                $"All slices must share the same PatientPosition.");

        if (!PatientOrientations.TryParse(positions[0], out var position))
            throw new InvalidOperationException(
                $"Unsupported PatientPosition value found in series: {positions[0]}. " +
                $"Only HFS, FFS, HFP and FFP are supported.");

        return position;
    }

    /// <summary>
    /// Throws unless every slice is single-sample, 16-bit, uncompressed little-endian greyscale
    /// with the same Rows, Columns and PixelSpacing (what the resampler reads).
    /// Works on headers only: the pixel data need not be loaded.
    /// </summary>
    public static void AssertSupportedImageFormat(List<SliceInfo> slices)
    {
        var ds0 = slices[0].Dataset;
        if (!ds0.Contains(DicomTag.Rows) || !ds0.Contains(DicomTag.Columns))
            throw new InvalidOperationException("The slices have no Rows / Columns.");
        if (!ds0.Contains(DicomTag.PixelSpacing))
            throw new InvalidOperationException("The slices have no PixelSpacing.");

        int rows = ds0.GetSingleValue<int>(DicomTag.Rows), cols = ds0.GetSingleValue<int>(DicomTag.Columns);
        double[] spacing0 = ds0.GetValues<double>(DicomTag.PixelSpacing);
        if (spacing0.Length < 2 || spacing0[0] <= 0 || spacing0[1] <= 0)
            throw new InvalidOperationException($"PixelSpacing is not valid: {ds0.GetString(DicomTag.PixelSpacing)}.");

        foreach (var s in slices)
        {
            var ds = s.Dataset;
            var ts = ds.InternalTransferSyntax;
            if (ts.IsEncapsulated)
                throw new InvalidOperationException(
                    $"The slices are compressed ({ts.UID.Name}). Only uncompressed DICOM can be corrected: " +
                    "export the series uncompressed and try again.");
            if (ts.Endian == FellowOakDicom.IO.Endian.Big)
                throw new InvalidOperationException($"Big-endian DICOM ({ts.UID.Name}) is not supported.");

            ushort spp = ds.GetSingleValueOrDefault(DicomTag.SamplesPerPixel, (ushort)1);
            ushort bitsAllocated = ds.GetSingleValueOrDefault(DicomTag.BitsAllocated, (ushort)16);
            ushort bitsStored = ds.GetSingleValueOrDefault(DicomTag.BitsStored, bitsAllocated);
            ushort pixelRep = ds.GetSingleValueOrDefault(DicomTag.PixelRepresentation, (ushort)0);
            int frames = ds.GetSingleValueOrDefault(DicomTag.NumberOfFrames, 1);

            if (spp != 1)
                throw new InvalidOperationException($"Slice '{Sop(s)}' has {spp} samples per pixel; only greyscale images can be corrected.");
            if (bitsAllocated != 16 || bitsStored < 1 || bitsStored > 16)
                throw new InvalidOperationException($"Slice '{Sop(s)}' has {bitsAllocated} bits allocated ({bitsStored} stored); only 16-bit images can be corrected.");
            if (pixelRep > 1)
                throw new InvalidOperationException($"Slice '{Sop(s)}' has an invalid PixelRepresentation ({pixelRep}).");
            if (frames != 1)
                throw new InvalidOperationException($"Slice '{Sop(s)}' has {frames} frames; only single-frame images can be corrected.");
            if (ds.GetSingleValueOrDefault(DicomTag.Rows, 0) != rows || ds.GetSingleValueOrDefault(DicomTag.Columns, 0) != cols)
                throw new InvalidOperationException($"Slice '{Sop(s)}' is not {cols} × {rows} pixels like the first slice.");

            double[] spacing = ds.TryGetValues<double>(DicomTag.PixelSpacing, out var sp) ? sp : Array.Empty<double>();
            if (spacing.Length < 2 || Math.Abs(spacing[0] - spacing0[0]) > 1e-4 || Math.Abs(spacing[1] - spacing0[1]) > 1e-4)
                throw new InvalidOperationException($"Slice '{Sop(s)}' has a different PixelSpacing from the first slice.");
        }
    }

    private static double[] Sub(double[] a, double[] b) => new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };
}
