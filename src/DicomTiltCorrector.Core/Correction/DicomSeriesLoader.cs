using FellowOakDicom;

namespace DicomTiltCorrector.Core.Correction;

/// <summary>
/// Loads a list of raw <see cref="DicomDataset"/> objects into a sorted,
/// validated collection of <see cref="SliceInfo"/> records ready for
/// geometry processing.
/// </summary>
public static class DicomSeriesLoader
{
    /// <summary>
    /// Metadata extracted from a single DICOM slice during loading.
    /// Used throughout the correction pipeline to avoid re-reading tags.
    /// </summary>
    public class SliceInfo
    {
        /// <summary>The raw DICOM dataset for this slice.</summary>
        public DicomDataset Dataset { get; set; } = null!;

        /// <summary>
        /// Projection of <see cref="ImagePositionPatient"/> onto the slice
        /// normal (row × col). Slices are sorted by it, and it is used for
        /// nearest-reference matching and uniform-spacing validation.
        /// </summary>
        public double SlicePosition { get; set; }

        /// <summary>
        /// The three-element LPS coordinate of the upper-left voxel centre
        /// (DICOM tag ImagePositionPatient).
        /// </summary>
        public double[] ImagePositionPatient { get; set; } = new double[3];

        /// <summary>DICOM InstanceNumber tag value.</summary>
        public int InstanceNumber { get; set; }
    }

    /// <summary>
    /// Validates and sorts a flat list of datasets into a geometry-ready
    /// <see cref="SliceInfo"/> collection.
    /// </summary>
    /// <remarks>
    /// Steps performed:
    /// <list type="number">
    ///   <item>Filter out any datasets missing IPP or IOP tags.</item>
    ///   <item>Assert all slices share a single SeriesInstanceUID.</item>
    ///   <item>Assert all slices share a uniform ImageOrientationPatient.</item>
    ///   <item>Compute <see cref="SliceInfo.SlicePosition"/> as the IPP dot-product with the slice normal.</item>
    ///   <item>Sort by <see cref="SliceInfo.SlicePosition"/> (ascending), so the stack runs along the normal.</item>
    ///   <item>Assert a uniform step between consecutive slices (along the normal and in 3-D).</item>
    /// </list>
    /// Sorting along the normal rather than by IPP-Z matters: for a feet-first series the normal
    /// points toward −z, and the resampler builds the volume from the first slice in this order.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// Thrown if the series fails any validation check (mixed UIDs, non-uniform
    /// IOP, non-uniform spacing, or no valid slices).
    /// </exception>
    public static List<SliceInfo> Load(IEnumerable<DicomDataset> datasets)
    {
        var candidates = new List<SliceInfo>();

        foreach (var ds in datasets)
        {
            if (!ds.Contains(DicomTag.ImagePositionPatient)) continue;
            if (!ds.Contains(DicomTag.ImageOrientationPatient)) continue;

            double[] ipp;
            try { ipp = ds.GetValues<double>(DicomTag.ImagePositionPatient); }
            catch { continue; }
            if (ipp == null || ipp.Length < 3) continue;

            candidates.Add(new SliceInfo
            {
                Dataset = ds,
                ImagePositionPatient = new[] { ipp[0], ipp[1], ipp[2] },
                InstanceNumber = ds.GetSingleValueOrDefault(DicomTag.InstanceNumber, 0)
            });
        }

        if (candidates.Count == 0)
            throw new InvalidOperationException("No valid DICOM slices in input (each slice needs ImagePositionPatient and ImageOrientationPatient).");

        DicomLoadValidators.AssertSingleSeries(candidates);
        var (refRow, refCol) = DicomLoadValidators.AssertUniformIop(candidates);
        double[] normal = OrientationHelper.SliceNormal(refRow, refCol);

        foreach (var s in candidates)
            s.SlicePosition = OrientationHelper.Dot(s.ImagePositionPatient, normal);

        candidates.Sort((a, b) => a.SlicePosition.CompareTo(b.SlicePosition));

        DicomLoadValidators.AssertUniformSpacing(candidates);
        return candidates;
    }

    /// <summary>
    /// The mean step between consecutive slices' ImagePositionPatient (mm, LPS), from the first to
    /// the last slice. For a tilted acquisition this is NOT along the slice normal: the couch moves
    /// along z while the image planes are tilted, so each slice is also shifted within its plane.
    /// For a single slice the step is the normal scaled by <paramref name="singleSliceThickness"/>.
    /// </summary>
    public static double[] SliceStep(IReadOnlyList<SliceInfo> sorted, double singleSliceThickness = 1.0)
    {
        if (sorted.Count == 0) throw new ArgumentException("No slices.", nameof(sorted));
        if (sorted.Count == 1)
        {
            var (row, col) = OrientationHelper.ParseIOP(sorted[0].Dataset.GetString(DicomTag.ImageOrientationPatient));
            double[] n = OrientationHelper.SliceNormal(row, col);
            return new[] { n[0] * singleSliceThickness, n[1] * singleSliceThickness, n[2] * singleSliceThickness };
        }
        double[] first = sorted[0].ImagePositionPatient, last = sorted[sorted.Count - 1].ImagePositionPatient;
        int gaps = sorted.Count - 1;
        return new[] { (last[0] - first[0]) / gaps, (last[1] - first[1]) / gaps, (last[2] - first[2]) / gaps };
    }
}
