using System.Globalization;

namespace DicomTiltCorrector.Core.Correction;

/// <summary>
/// Helpers for DICOM image orientation (patient) calculations.
/// Image Orientation Patient tag (0020,0037) = [Xx, Xy, Xz, Yx, Yy, Yz]
/// where X is the row direction cosine and Y is the column direction cosine.
/// </summary>
public static class OrientationHelper
{
    /// <summary>A direction cosine closer than this to a patient axis counts as on that axis.</summary>
    public const double AxisTolerance = 1e-4;

    /// <summary>
    /// Parse the six-element ImageOrientationPatient string into two 3-vectors.
    /// Always parsed with the invariant culture: DICOM decimal strings use '.' whatever the PC's settings.
    /// </summary>
    public static (double[] row, double[] col) ParseIOP(string iop)
    {
        var parts = iop.Split('\\');
        if (parts.Length != 6)
            throw new FormatException($"Expected 6 values in ImageOrientationPatient, got: {iop}");

        double P(int i) => double.Parse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture);
        double[] row = { P(0), P(1), P(2) };
        double[] col = { P(3), P(4), P(5) };
        return (row, col);
    }

    /// <summary>Compute the normalised slice normal from IOP (row × col).</summary>
    public static double[] SliceNormal(double[] row, double[] col)
    {
        double[] n = Cross(row, col);
        double len = Length(n);
        if (len < 1e-10) throw new InvalidOperationException("Cannot normalise zero vector.");
        return new double[] { n[0] / len, n[1] / len, n[2] / len };
    }

    /// <summary>Dot product of two 3-vectors.</summary>
    public static double Dot(double[] a, double[] b)
        => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];

    /// <summary>Cross product of two 3-vectors.</summary>
    public static double[] Cross(double[] a, double[] b) => new[]
    {
        a[1] * b[2] - a[2] * b[1],
        a[2] * b[0] - a[0] * b[2],
        a[0] * b[1] - a[1] * b[0],
    };

    public static double Length(double[] v) => Math.Sqrt(Dot(v, v));

    /// <summary>
    /// The gantry tilt shown to the user: the angle (degrees, 0–90) between the slice normal and
    /// the patient's head–foot (z) axis. 0 for a true axial series.
    /// </summary>
    public static double TiltDegrees(double[] row, double[] col)
    {
        double[] n = SliceNormal(row, col);
        double c = Math.Min(1.0, Math.Abs(n[2]));
        return Math.Acos(c) * 180.0 / Math.PI;
    }

    /// <summary>
    /// True when both the row and column directions lie along patient axes (each cosine 0 or ±1),
    /// i.e. the series is a plain axial / coronal / sagittal one with no tilt to correct.
    /// </summary>
    public static bool IsAxisAligned(double[] row, double[] col)
        => IsOnAxis(row) && IsOnAxis(col);

    static bool IsOnAxis(double[] v)
    {
        int ones = 0;
        foreach (double x in v)
        {
            double a = Math.Abs(x);
            if (Math.Abs(a - 1) < AxisTolerance) ones++;
            else if (a > AxisTolerance) return false;
        }
        return ones == 1;
    }
}
