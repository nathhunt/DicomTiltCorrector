using DicomTiltCorrector.Core.Correction;
using FellowOakDicom;

namespace DicomTiltCorrector.Tests.Support;

/// <summary>
/// Builds a synthetic CT series the way a scanner with a tilted gantry does: the couch steps
/// along z, the image planes are tilted about the x axis, and the centre of every plane lies on
/// the z axis. Each pixel holds the HU of an analytic phantom at that pixel's patient coordinate,
/// so any output can be checked anywhere against <see cref="Phantom"/>.
/// </summary>
public static class SyntheticCt
{
    public sealed record Options
    {
        public PatientOrientation Position { get; init; } = PatientOrientation.HFS;
        public double TiltDegrees { get; init; } = 15;
        public int Slices { get; init; } = 64;
        public int Pixels { get; init; } = 96;
        public double PixelSpacing { get; init; } = 2.5;
        /// <summary>Couch step between slices along z (mm).</summary>
        public double TableStep { get; init; } = 2.5;
        /// <summary>The SliceThickness tag; null = not written.</summary>
        public double? SliceThickness { get; init; } = 2.5;
        public bool Signed { get; init; } = true;
        public int BitsStored { get; init; } = 16;
        public double Slope { get; init; } = 1;
        public double Intercept { get; init; } = -1024;
        /// <summary>Stored value written outside a circular field of view of radius <see cref="FovRadius"/> (null = no padding).</summary>
        public int? PaddingValue { get; init; }
        public double FovRadius { get; init; } = 115;
        public double FirstZ { get; init; } = 0;
        public string SeriesUid { get; init; } = "1.2.826.0.1.3680043.2.1125.1.1";
        public int SeriesNumber { get; init; } = 3;
        public string SeriesDescription { get; init; } = "Head 2.5mm";
        public string PatientName { get; init; } = "TEST^PHANTOM";
        public string PatientId { get; init; } = "PHANTOM01";
        public string Modality { get; init; } = "CT";
        public bool Shuffle { get; init; } = true;
    }

    // ── The phantom (patient coordinates, mm, LPS) ──────────────────────────
    public static readonly (double x, double y, double r) Body = (10, 5, 90);       // water, along z
    public static readonly (double x, double y, double r) Rod = (45, -35, 12);      // bone, along z
    public const double MarkerRadius = 15;                                          // 500 HU sphere

    /// <summary>The marker sphere's centre: x −40, y 30, at the middle of the scanned z range.</summary>
    public static (double x, double y, double z) Marker(Options o) => (-40, 30, MiddleZ(o));

    public static double Phantom(Options o, double x, double y, double z)
    {
        var m = Marker(o);
        if (Sq(x - m.x) + Sq(y - m.y) + Sq(z - m.z) < Sq(MarkerRadius)) return 500;
        if (Sq(x - Rod.x) + Sq(y - Rod.y) < Sq(Rod.r)) return 1000;
        if (Sq(x - Body.x) + Sq(y - Body.y) < Sq(Body.r)) return 0;
        return -1000;
    }

    /// <summary>The scanner's standard untilted orientation for the position, tilted by the gantry about x.</summary>
    public static (double[] row, double[] col) TiltedIop(PatientOrientation position, double tiltDegrees)
    {
        double[] iop = PatientOrientations.OutputIop(position);
        double t = tiltDegrees * Math.PI / 180;
        double[] Rx(double[] v) => new[] { v[0], v[1] * Math.Cos(t) - v[2] * Math.Sin(t), v[1] * Math.Sin(t) + v[2] * Math.Cos(t) };
        return (Rx(new[] { iop[0], iop[1], iop[2] }), Rx(new[] { iop[3], iop[4], iop[5] }));
    }

    /// <summary>How far a tilted plane reaches above and below its centre in z (mm).</summary>
    public static double HalfZExtent(Options o)
        => (o.Pixels - 1) / 2.0 * o.PixelSpacing * Math.Abs(Math.Sin(o.TiltDegrees * Math.PI / 180));

    public static double MiddleZ(Options o) => o.FirstZ + (o.Slices - 1) * o.TableStep / 2;

    /// <summary>z values (mm) where every in-plane point of interest was scanned.</summary>
    public static double[] FullyCoveredZ(Options o)
    {
        double lo = o.FirstZ + HalfZExtent(o) + 5, hi = o.FirstZ + (o.Slices - 1) * o.TableStep - HalfZExtent(o) - 5;
        if (hi <= lo) throw new InvalidOperationException("Too few slices for this tilt.");
        return new[] { lo, (lo + hi) / 2, hi };
    }

    public static List<DicomDataset> Make(Options o)
    {
        var (row, col) = TiltedIop(o.Position, o.TiltDegrees);
        int n = o.Pixels;
        double half = (n - 1) / 2.0 * o.PixelSpacing;
        var (min, max) = PixelCodec.StoredRange(o.Signed, o.BitsStored);
        string study = "1.2.826.0.1.3680043.2.1125.1.2", frame = "1.2.826.0.1.3680043.2.1125.1.3";

        var list = new List<DicomDataset>();
        for (int k = 0; k < o.Slices; k++)
        {
            double cz = o.FirstZ + k * o.TableStep;
            double[] ipp = { -half * (row[0] + col[0]), -half * (row[1] + col[1]), cz - half * (row[2] + col[2]) };

            var words = new ushort[n * n];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    double u = i * o.PixelSpacing, v = j * o.PixelSpacing;
                    double x = ipp[0] + u * row[0] + v * col[0];
                    double y = ipp[1] + u * row[1] + v * col[1];
                    double z = ipp[2] + u * row[2] + v * col[2];
                    int stored;
                    if (o.PaddingValue.HasValue && Sq(u - half) + Sq(v - half) > Sq(o.FovRadius)) stored = o.PaddingValue.Value;
                    else stored = PixelCodec.ToStored(Phantom(o, x, y, z), o.Slope, o.Intercept, min, max);
                    words[j * n + i] = o.Signed ? unchecked((ushort)(short)stored) : (ushort)stored;
                }

            var ds = new DicomDataset(DicomTransferSyntax.ExplicitVRLittleEndian)
            {
                { DicomTag.SpecificCharacterSet, "ISO_IR 192" },
                { DicomTag.SOPClassUID, DicomUID.CTImageStorage },
                { DicomTag.SOPInstanceUID, $"{o.SeriesUid}.{k + 1}" },
                { DicomTag.Modality, o.Modality },
                { DicomTag.PatientName, o.PatientName },
                { DicomTag.PatientID, o.PatientId },
                { DicomTag.StudyDate, "20261217" },
                { DicomTag.StudyInstanceUID, study },
                { DicomTag.SeriesInstanceUID, o.SeriesUid },
                { DicomTag.FrameOfReferenceUID, frame },
                { DicomTag.SeriesNumber, o.SeriesNumber.ToString() },
                { DicomTag.SeriesDescription, o.SeriesDescription },
                { DicomTag.InstanceNumber, (k + 1).ToString() },
                { DicomTag.PatientPosition, o.Position.ToString() },
                { DicomTag.GantryDetectorTilt, (decimal)o.TiltDegrees },
                { DicomTag.ImagePositionPatient, ipp.Select(v => (decimal)Math.Round(v, 4)).ToArray() },
                { DicomTag.ImageOrientationPatient, row.Concat(col).Select(v => (decimal)Math.Round(v, 6)).ToArray() },
                { DicomTag.PixelSpacing, new[] { (decimal)o.PixelSpacing, (decimal)o.PixelSpacing } },
                { DicomTag.Rows, (ushort)n },
                { DicomTag.Columns, (ushort)n },
                { DicomTag.SamplesPerPixel, (ushort)1 },
                { DicomTag.PhotometricInterpretation, "MONOCHROME2" },
                { DicomTag.BitsAllocated, (ushort)16 },
                { DicomTag.BitsStored, (ushort)o.BitsStored },
                { DicomTag.HighBit, (ushort)(o.BitsStored - 1) },
                { DicomTag.PixelRepresentation, (ushort)(o.Signed ? 1 : 0) },
                { DicomTag.RescaleSlope, (decimal)o.Slope },
                { DicomTag.RescaleIntercept, (decimal)o.Intercept },
            };
            if (o.SliceThickness.HasValue) ds.Add(DicomTag.SliceThickness, (decimal)o.SliceThickness.Value);
            if (o.PaddingValue.HasValue)
            {
                if (o.Signed) ds.Add(new DicomSignedShort(DicomTag.PixelPaddingValue, (short)o.PaddingValue.Value));
                else ds.Add(new DicomUnsignedShort(DicomTag.PixelPaddingValue, (ushort)o.PaddingValue.Value));
            }
            ds.Add(new DicomOtherWord(DicomTag.PixelData, words));
            list.Add(ds);
        }

        if (o.Shuffle)
        {
            var rng = new Random(42);
            list = list.OrderBy(_ => rng.Next()).ToList();
        }
        return list;
    }

    /// <summary>
    /// The HU an output series holds at patient point (x, y, z), found through each slice's own
    /// ImagePositionPatient / ImageOrientationPatient / PixelSpacing (nearest pixel, nearest slice):
    /// what a planning system would display there. NaN outside the output.
    /// </summary>
    public static double SampleHu(IReadOnlyList<DicomDataset> output, double x, double y, double z)
    {
        var slice = output.OrderBy(d => Math.Abs(d.GetValues<double>(DicomTag.ImagePositionPatient)[2] - z)).First();
        double[] ipp = slice.GetValues<double>(DicomTag.ImagePositionPatient);
        double[] iop = slice.GetValues<double>(DicomTag.ImageOrientationPatient);
        double[] ps = slice.GetValues<double>(DicomTag.PixelSpacing);
        int rows = slice.GetSingleValue<int>(DicomTag.Rows), cols = slice.GetSingleValue<int>(DicomTag.Columns);
        double[] d = { x - ipp[0], y - ipp[1], z - ipp[2] };
        int i = (int)Math.Round((d[0] * iop[0] + d[1] * iop[1] + d[2] * iop[2]) / ps[1]);
        int j = (int)Math.Round((d[0] * iop[3] + d[1] * iop[4] + d[2] * iop[5]) / ps[0]);
        if (i < 0 || j < 0 || i >= cols || j >= rows) return double.NaN;

        ushort[] words = slice.GetValues<ushort>(DicomTag.PixelData);
        bool signed = slice.GetSingleValue<ushort>(DicomTag.PixelRepresentation) == 1;
        int stored = signed ? (short)words[j * cols + i] : words[j * cols + i];
        return stored * slice.GetSingleValue<double>(DicomTag.RescaleSlope) + slice.GetSingleValue<double>(DicomTag.RescaleIntercept);
    }

    static double Sq(double v) => v * v;
}
