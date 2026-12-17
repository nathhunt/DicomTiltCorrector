using System.Globalization;
using DicomTiltCorrector.Core.Correction;
using DicomTiltCorrector.Tests.Support;
using FellowOakDicom;

namespace DicomTiltCorrector.Tests.Correction;

/// <summary>Tilt angle, axis alignment, culture-proof parsing, sorting along the normal, the slice step and the source geometry.</summary>
public class GeometryAdditionsTests
{
    [Fact]
    public void ParseIOP_IgnoresTheCurrentCulture()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");   // ',' as the decimal separator
            var (row, col) = OrientationHelper.ParseIOP("1\\0\\0\\0\\0.965926\\-0.258819");
            col[1].Should().BeApproximately(0.965926, 1e-9);
            col[2].Should().BeApproximately(-0.258819, 1e-9);
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(-22.5)]
    public void TiltDegrees_IsTheGantryTilt(double tilt)
    {
        foreach (var p in PatientOrientations.All)
        {
            var (row, col) = SyntheticCt.TiltedIop(p, tilt);
            OrientationHelper.TiltDegrees(row, col).Should().BeApproximately(Math.Abs(tilt), 1e-6);
        }
    }

    [Fact]
    public void IsAxisAligned()
    {
        foreach (var p in PatientOrientations.All)
        {
            var (row, col) = SyntheticCt.TiltedIop(p, 0);
            OrientationHelper.IsAxisAligned(row, col).Should().BeTrue();
            var (trow, tcol) = SyntheticCt.TiltedIop(p, 0.5);
            OrientationHelper.IsAxisAligned(trow, tcol).Should().BeFalse();
        }
        // a coronal series is axis-aligned too (no tilt to correct)
        OrientationHelper.IsAxisAligned(new double[] { 1, 0, 0 }, new double[] { 0, 0, -1 }).Should().BeTrue();
    }

    [Theory]
    [InlineData(PatientOrientation.HFS)]
    [InlineData(PatientOrientation.FFS)]
    [InlineData(PatientOrientation.HFP)]
    [InlineData(PatientOrientation.FFP)]
    public void Load_SortsAlongTheSliceNormal(PatientOrientation p)
    {
        var slices = DicomSeriesLoader.Load(SyntheticCt.Make(new SyntheticCt.Options { Position = p, Slices = 12, Pixels = 8 }));

        slices.Select(s => s.SlicePosition).Should().BeInAscendingOrder();
        // feet-first: the normal points toward −z, so the stack runs from superior to inferior
        var z = slices.Select(s => s.ImagePositionPatient[2]).ToList();
        if (p == PatientOrientation.FFS || p == PatientOrientation.FFP) z.Should().BeInDescendingOrder();
        else z.Should().BeInAscendingOrder();
    }

    [Fact]
    public void SliceStep_TiltedSeries_IsTheCouchStepNotTheNormal()
    {
        var slices = DicomSeriesLoader.Load(SyntheticCt.Make(new SyntheticCt.Options { TiltDegrees = 20, TableStep = 3, Slices = 10, Pixels = 8 }));

        double[] step = DicomSeriesLoader.SliceStep(slices);

        step[0].Should().BeApproximately(0, 1e-3);
        step[1].Should().BeApproximately(0, 1e-3);
        step[2].Should().BeApproximately(3, 1e-3);
        (slices[1].SlicePosition - slices[0].SlicePosition).Should().BeApproximately(3 * Math.Cos(20 * Math.PI / 180), 1e-3);
    }

    [Fact]
    public void ComputeSourceGeometry_StacksAlongTheCouchStep()
    {
        var slices = DicomSeriesLoader.Load(SyntheticCt.Make(new SyntheticCt.Options { TiltDegrees = 15, TableStep = 2.5, Slices = 10, Pixels = 8, PixelSpacing = 1.5 }));

        var geo = SimpleItkResampler.ComputeSourceGeometry(slices, 2.5);

        geo.Spacing.Should().Equal(new[] { 1.5, 1.5, 2.5 }, (a, b) => Math.Abs(a - b) < 1e-3);
        new[] { geo.Direction[2], geo.Direction[5], geo.Direction[8] }.Should().Equal(new[] { 0.0, 0.0, 1.0 }, (a, b) => Math.Abs(a - b) < 1e-4);
        geo.Size.Should().Equal(8u, 8u, 10u);
        geo.Origin.Should().Equal(slices[0].ImagePositionPatient);
    }

    [Fact]
    public void AssertUniformSpacing_DuplicateSlice_Throws()
    {
        var ds = SyntheticCt.Make(new SyntheticCt.Options { Slices = 5, Pixels = 4, Shuffle = false });
        var dup = ds[2].Clone();
        dup.AddOrUpdate(DicomTag.SOPInstanceUID, "9.9.9");
        ds.Insert(3, dup);

        Action act = () => DicomSeriesLoader.Load(ds);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void AssertUniformSpacing_SliceShiftedWithinItsPlane_Throws()
    {
        var ds = SyntheticCt.Make(new SyntheticCt.Options { Slices = 6, Pixels = 4, Shuffle = false, TiltDegrees = 0 });
        var ipp = ds[3].GetValues<double>(DicomTag.ImagePositionPatient);
        ds[3].AddOrUpdate(DicomTag.ImagePositionPatient, new[] { ipp[0] + 1.0, ipp[1], ipp[2] });   // 1 mm sideways

        Action act = () => DicomSeriesLoader.Load(ds);

        act.Should().Throw<InvalidOperationException>().WithMessage("*not stacked like the others*");
    }

    [Fact]
    public void AssertSupportedImageFormat_Accepts16BitUncompressed()
    {
        var slices = DicomSeriesLoader.Load(SyntheticCt.Make(new SyntheticCt.Options { Slices = 3, Pixels = 4 }));
        Action act = () => DicomLoadValidators.AssertSupportedImageFormat(slices);
        act.Should().NotThrow();
    }

    [Theory]
    [InlineData("bits")]
    [InlineData("samples")]
    [InlineData("size")]
    [InlineData("spacing")]
    [InlineData("compressed")]
    public void AssertSupportedImageFormat_Refuses(string what)
    {
        var ds = SyntheticCt.Make(new SyntheticCt.Options { Slices = 3, Pixels = 4, Shuffle = false });
        switch (what)
        {
            case "bits": ds[1].AddOrUpdate(DicomTag.BitsAllocated, (ushort)8); break;
            case "samples": ds[1].AddOrUpdate(DicomTag.SamplesPerPixel, (ushort)3); break;
            case "size": ds[1].AddOrUpdate(DicomTag.Rows, (ushort)5); break;
            case "spacing": ds[1].AddOrUpdate(DicomTag.PixelSpacing, new decimal[] { 1, 1 }); break;
            case "compressed":
                var compressed = new DicomDataset(DicomTransferSyntax.JPEGProcess14SV1);
                ds[1].CopyTo(compressed);
                ds[1] = compressed;
                break;
        }
        var slices = DicomSeriesLoader.Load(ds);

        Action act = () => DicomLoadValidators.AssertSupportedImageFormat(slices);

        act.Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData(PatientOrientation.HFS, 0.0, 0.0)]
    [InlineData(PatientOrientation.FFS, 9.0, 0.0)]
    [InlineData(PatientOrientation.HFP, 9.0, 4.0)]
    [InlineData(PatientOrientation.FFP, 0.0, 4.0)]
    public void OutputIpp_IsTheFirstTransmittedVoxel(PatientOrientation target, double dx, double dy)
    {
        // identity grid at (10, 20, 30), 4 × 3 voxels of 3 × 2 mm, slice 2 of 2 mm
        var ipp = DicomWriterHelpers.OutputIpp(new[] { 10.0, 20, 30 }, new[] { 3.0, 2, 2 }, 4, 3, 2, target);
        ipp.Should().Equal(10 + dx, 20 + dy, 34);
    }

    [Theory]
    [InlineData("Head 2.5mm", "Head 2.5mm-Rsmpld")]
    [InlineData("", "Rsmpld")]
    [InlineData(null, "Rsmpld")]
    public void ResampledDescription(string? original, string expected)
        => DicomWriterHelpers.ResampledDescription(original).Should().Be(expected);

    [Fact]
    public void ResampledDescription_StaysWithin64Characters()
        => DicomWriterHelpers.ResampledDescription(new string('x', 70)).Should().HaveLength(64).And.EndWith("-Rsmpld");

    [Fact]
    public void IsIdentityDirection()
    {
        DicomWriterHelpers.IsIdentityDirection(new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }).Should().BeTrue();
        DicomWriterHelpers.IsIdentityDirection(new double[] { -1, 0, 0, 0, 1, 0, 0, 0, 1 }).Should().BeFalse();
    }
}
