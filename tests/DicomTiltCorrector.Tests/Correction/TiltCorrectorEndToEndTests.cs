using DicomTiltCorrector.Core.Correction;
using DicomTiltCorrector.Tests.Support;
using FellowOakDicom;

namespace DicomTiltCorrector.Tests.Correction;

/// <summary>
/// The whole correction on synthetic tilted series (SimpleITK included): wherever the corrected
/// series is sampled through its own geometry tags, it must show the phantom that was scanned.
/// This is what catches a sheared, mirrored or shifted volume.
/// </summary>
public class TiltCorrectorEndToEndTests
{
    static readonly IProgress<string> Quiet = new Progress<string>(_ => { });

    static CorrectionResult Run(SyntheticCt.Options o, PatientOrientation? target = null)
    {
        var targets = new OrientationTargets();
        if (target.HasValue) targets.Set(o.Position, target.Value);
        return TiltCorrector.Correct(SyntheticCt.Make(o), targets, Quiet);
    }

    /// <summary>Checks the rod, the water, the air and the marker at several heights.</summary>
    static void AssertMatchesPhantom(SyntheticCt.Options o, IReadOnlyList<DicomDataset> output)
    {
        foreach (double z in SyntheticCt.FullyCoveredZ(o))
        {
            SyntheticCt.SampleHu(output, SyntheticCt.Rod.x, SyntheticCt.Rod.y, z)
                .Should().BeApproximately(1000, 20, $"the bone rod is at ({SyntheticCt.Rod.x}, {SyntheticCt.Rod.y}) at z = {z:F1}");
            SyntheticCt.SampleHu(output, -20, -40, z)
                .Should().BeApproximately(0, 20, $"(-20, -40) is inside the water body at z = {z:F1}");
            SyntheticCt.SampleHu(output, -95, 5, z)
                .Should().BeApproximately(-1000, 20, $"(-95, 5) is outside the body at z = {z:F1}");
            // 6 mm either side of the rod's edge: rod inside, water outside (a shear or shift moves these)
            SyntheticCt.SampleHu(output, SyntheticCt.Rod.x, SyntheticCt.Rod.y - SyntheticCt.Rod.r + 6, z)
                .Should().BeApproximately(1000, 60, $"just inside the rod's anterior edge at z = {z:F1}");
            SyntheticCt.SampleHu(output, SyntheticCt.Rod.x, SyntheticCt.Rod.y - SyntheticCt.Rod.r - 6, z)
                .Should().BeApproximately(0, 60, $"just outside the rod's anterior edge at z = {z:F1}");
        }
        var m = SyntheticCt.Marker(o);
        SyntheticCt.SampleHu(output, m.x, m.y, m.z).Should().BeApproximately(500, 40, "the marker sphere's centre");
        SyntheticCt.SampleHu(output, m.x, m.y, m.z + SyntheticCt.MarkerRadius + 6).Should().BeApproximately(0, 40, "above the marker");
        SyntheticCt.SampleHu(output, m.x, m.y, m.z - SyntheticCt.MarkerRadius - 6).Should().BeApproximately(0, 40, "below the marker");
    }

    [SimpleItkTheory]
    [InlineData(PatientOrientation.HFS, PatientOrientation.HFS, 15)]
    [InlineData(PatientOrientation.HFS, PatientOrientation.FFS, 15)]
    [InlineData(PatientOrientation.FFS, PatientOrientation.FFS, 15)]
    [InlineData(PatientOrientation.FFS, PatientOrientation.HFS, -15)]
    [InlineData(PatientOrientation.HFP, PatientOrientation.HFP, 20)]
    [InlineData(PatientOrientation.HFP, PatientOrientation.FFP, -10)]
    [InlineData(PatientOrientation.FFP, PatientOrientation.FFP, 12)]
    [InlineData(PatientOrientation.FFP, PatientOrientation.HFP, 25)]
    public void Correct_PutsTheAnatomyWhereItWasScanned(PatientOrientation source, PatientOrientation target, double tilt)
    {
        var o = new SyntheticCt.Options { Position = source, TiltDegrees = tilt };

        var result = Run(o, target);

        result.SkippedNoTilt.Should().BeFalse();
        result.Source.Should().Be(source);
        result.Target.Should().Be(target);
        AssertMatchesPhantom(o, result.Datasets);
    }

    [SimpleItkTheory]
    [InlineData(PatientOrientation.HFS)]
    [InlineData(PatientOrientation.FFS)]
    [InlineData(PatientOrientation.HFP)]
    [InlineData(PatientOrientation.FFP)]
    public void Correct_WritesTheTargetPositionsStandardOrientation(PatientOrientation target)
    {
        var source = target.IsSupine() ? PatientOrientation.HFS : PatientOrientation.HFP;
        var result = Run(new SyntheticCt.Options { Position = source, Slices = 40 }, target);

        foreach (var ds in result.Datasets)
        {
            ds.GetValues<double>(DicomTag.ImageOrientationPatient).Should().Equal(PatientOrientations.OutputIop(target));
            ds.GetString(DicomTag.PatientPosition).Should().Be(target.ToString());
        }
    }

    [SimpleItkFact]
    public void Correct_OverlappingSlices_UsesSliceThicknessForTheOutputAndKeepsTheGeometry()
    {
        // 3 mm slices every 2 mm (overlapping reconstruction)
        var o = new SyntheticCt.Options { TableStep = 2.0, SliceThickness = 3.0, Slices = 80 };

        var result = Run(o);

        result.OutputSliceSpacing.Should().BeApproximately(3.0, 1e-9);
        result.Datasets[0].GetSingleValue<double>(DicomTag.SliceThickness).Should().BeApproximately(3.0, 1e-6);
        AssertMatchesPhantom(o, result.Datasets);
    }

    [SimpleItkFact]
    public void Correct_NoSliceThickness_UsesTheSpacingAlongTheNormal()
    {
        var o = new SyntheticCt.Options { SliceThickness = null, TableStep = 2.5, TiltDegrees = 20 };

        var result = Run(o);

        result.OutputSliceSpacing.Should().BeApproximately(2.5 * Math.Cos(20 * Math.PI / 180), 1e-3);
        AssertMatchesPhantom(o, result.Datasets);
    }

    [SimpleItkFact]
    public void Correct_Unsigned12Bit_RoundTripsTheValues()
    {
        var o = new SyntheticCt.Options { Signed = false, BitsStored = 12, Intercept = -1024 };

        var result = Run(o);

        result.Datasets[0].GetSingleValue<ushort>(DicomTag.PixelRepresentation).Should().Be(0);
        result.Datasets[0].GetSingleValue<ushort>(DicomTag.BitsStored).Should().Be(12);
        AssertMatchesPhantom(o, result.Datasets);
    }

    [SimpleItkFact]
    public void Correct_PaddingOutsideTheFieldOfView_BecomesAirNotPadding()
    {
        var o = new SyntheticCt.Options { PaddingValue = -2000, FovRadius = 100 };

        var result = Run(o);

        AssertMatchesPhantom(o, result.Datasets);
        // the corner of a middle slice is outside the scanner's field of view: air, not −3024 HU
        var mid = result.Datasets[result.Datasets.Count / 2];
        double[] ipp = mid.GetValues<double>(DicomTag.ImagePositionPatient);
        SyntheticCt.SampleHu(result.Datasets, ipp[0], ipp[1], ipp[2]).Should().BeApproximately(-1000, 1);
        result.Datasets.Should().OnlyContain(d => !d.Contains(DicomTag.PixelPaddingValue));
    }

    [SimpleItkFact]
    public void Correct_SetsSeriesTagsAndNumbersSlicesFromInferior()
    {
        var o = new SyntheticCt.Options { Slices = 40, PatientName = "Tāwhiri^Mātene" };

        var result = Run(o);
        var output = result.Datasets;

        output.Select(d => d.GetString(DicomTag.SeriesInstanceUID)).Distinct().Should().ContainSingle()
              .Which.Should().Be(result.NewSeriesInstanceUid).And.NotBe(o.SeriesUid);
        output.Select(d => d.GetString(DicomTag.SOPInstanceUID)).Distinct().Should().HaveCount(output.Count);
        output.Should().OnlyContain(d => d.GetString(DicomTag.SeriesNumber) == "1003");
        output.Should().OnlyContain(d => d.GetString(DicomTag.SeriesDescription) == "Head 2.5mm-Rsmpld");
        output.Should().OnlyContain(d => d.GetString(DicomTag.FrameOfReferenceUID) == "1.2.826.0.1.3680043.2.1125.1.3");
        output.Select(d => d.GetSingleValue<int>(DicomTag.InstanceNumber)).Should().Equal(Enumerable.Range(1, output.Count));
        output.Select(d => d.GetValues<double>(DicomTag.ImagePositionPatient)[2]).Should().BeInAscendingOrder();

        // the name survives being written and read back (SpecificCharacterSet copied)
        using var ms = new MemoryStream();
        new DicomFile(output[0]).Save(ms);
        ms.Position = 0;
        DicomFile.Open(ms).Dataset.GetString(DicomTag.PatientName).Should().Be("Tāwhiri^Mātene");
    }

    [SimpleItkFact]
    public void Correct_UntiltedSeries_IsSkipped()
    {
        var result = Run(new SyntheticCt.Options { Position = PatientOrientation.FFS, TiltDegrees = 0, Slices = 10 });

        result.SkippedNoTilt.Should().BeTrue();
        result.Datasets.Should().BeEmpty();
    }

    [Fact]
    public void Correct_SupineToProne_IsRefusedBeforeResampling()
    {
        var slices = SyntheticCt.Make(new SyntheticCt.Options { Slices = 10 });
        var targets = new OrientationTargets { Hfs = PatientOrientation.HFP };   // set directly: Set() refuses it

        Action act = () => TiltCorrector.Correct(slices, targets, Quiet);

        act.Should().Throw<InvalidOperationException>().WithMessage("*supine*prone*");
    }

    [Fact]
    public void Correct_OverrideTargetProneForSupine_IsRefused()
    {
        var slices = SyntheticCt.Make(new SyntheticCt.Options { Position = PatientOrientation.FFS, Slices = 10 });

        Action act = () => TiltCorrector.Correct(slices, new OrientationTargets(), Quiet, default, PatientOrientation.FFP);

        act.Should().Throw<InvalidOperationException>().WithMessage("*cannot be resampled*");
    }
}
