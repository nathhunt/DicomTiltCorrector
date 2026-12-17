namespace DicomTiltCorrector.Core.Correction;

/// <summary>
/// Low-level helpers used by <see cref="DicomSeriesWriter"/> when converting
/// resampled ITK slices back into DICOM datasets.
/// </summary>
public static class DicomWriterHelpers
{
    /// <summary>
    /// Returns the reference slice whose <see cref="DicomSeriesLoader.SliceInfo.SlicePosition"/>
    /// (normal projection of IPP) is closest to <paramref name="targetPosition"/>.
    /// </summary>
    public static DicomSeriesLoader.SliceInfo FindNearestReferenceSlice(
        double targetPosition,
        DicomSeriesLoader.SliceInfo[] referenceSlices)
    {
        DicomSeriesLoader.SliceInfo best = referenceSlices[0];
        double bestDist = double.MaxValue;

        foreach (var s in referenceSlices)
        {
            double dist = Math.Abs(s.SlicePosition - targetPosition);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = s;
            }
        }
        return best;
    }

    /// <summary>
    /// True when a row-major 3×3 direction matrix is identity (tolerance 1e-5). A non-identity
    /// resampled direction indicates a SimpleITK configuration error and would produce incorrect
    /// ImageOrientationPatient tags.
    /// </summary>
    public static bool IsIdentityDirection(IReadOnlyList<double> dir)
        => Math.Abs(dir[0] - 1) < 1e-5 && Math.Abs(dir[1]) < 1e-5 && Math.Abs(dir[2]) < 1e-5
        && Math.Abs(dir[3]) < 1e-5 && Math.Abs(dir[4] - 1) < 1e-5 && Math.Abs(dir[5]) < 1e-5
        && Math.Abs(dir[6]) < 1e-5 && Math.Abs(dir[7]) < 1e-5 && Math.Abs(dir[8] - 1) < 1e-5;

    /// <summary>
    /// ImagePositionPatient of output plane <paramref name="z"/> for a target orientation: the centre
    /// of the first transmitted voxel, which is the identity grid's last column when the rows run
    /// toward −x and its last row when the columns run toward −y.
    /// </summary>
    public static double[] OutputIpp(IReadOnlyList<double> origin, IReadOnlyList<double> spacing,
                                     int nx, int ny, int z, PatientOrientation target)
    {
        double x = origin[0] + (PatientOrientations.FlipX(target) ? (nx - 1) * spacing[0] : 0);
        double y = origin[1] + (PatientOrientations.FlipY(target) ? (ny - 1) * spacing[1] : 0);
        return new[] { x, y, origin[2] + z * spacing[2] };
    }

    /// <summary>"desc-Rsmpld", cut so the whole stays within the 64 characters a LO value may hold.</summary>
    public static string ResampledDescription(string? original)
    {
        string desc = (original ?? "").Trim();
        string suffix = desc.Length > 0 ? "-Rsmpld" : "Rsmpld";
        return desc.Substring(0, Math.Min(desc.Length, 64 - suffix.Length)) + suffix;
    }
}
