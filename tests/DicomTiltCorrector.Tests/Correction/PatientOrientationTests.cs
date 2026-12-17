using DicomTiltCorrector.Core.Correction;

namespace DicomTiltCorrector.Tests.Correction;

public class PatientOrientationTests
{
    [Theory]
    [InlineData("HFS", PatientOrientation.HFS)]
    [InlineData(" ffs ", PatientOrientation.FFS)]
    [InlineData("hfp", PatientOrientation.HFP)]
    [InlineData("FFP", PatientOrientation.FFP)]
    public void TryParse_KnownPositions(string text, PatientOrientation expected)
    {
        PatientOrientations.TryParse(text, out var p).Should().BeTrue();
        p.Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("LFP")]
    [InlineData("HFDL")]
    public void TryParse_OtherValues_False(string? text)
        => PatientOrientations.TryParse(text, out _).Should().BeFalse();

    [Fact]
    public void AllowedTargets_SupineToSupine_ProneToProne()
    {
        PatientOrientations.AllowedTargets(PatientOrientation.HFS).Should().Equal(PatientOrientation.HFS, PatientOrientation.FFS);
        PatientOrientations.AllowedTargets(PatientOrientation.FFS).Should().Equal(PatientOrientation.HFS, PatientOrientation.FFS);
        PatientOrientations.AllowedTargets(PatientOrientation.HFP).Should().Equal(PatientOrientation.HFP, PatientOrientation.FFP);
        PatientOrientations.AllowedTargets(PatientOrientation.FFP).Should().Equal(PatientOrientation.HFP, PatientOrientation.FFP);
    }

    [Theory]
    [InlineData(PatientOrientation.HFS, PatientOrientation.HFP)]
    [InlineData(PatientOrientation.FFS, PatientOrientation.FFP)]
    [InlineData(PatientOrientation.HFP, PatientOrientation.HFS)]
    [InlineData(PatientOrientation.FFP, PatientOrientation.FFS)]
    public void AssertAllowed_SupineProneSwap_Throws(PatientOrientation source, PatientOrientation target)
    {
        PatientOrientations.IsAllowed(source, target).Should().BeFalse();
        Action act = () => PatientOrientations.AssertAllowed(source, target);
        act.Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData(PatientOrientation.HFS, new double[] { 1, 0, 0, 0, 1, 0 }, false, false)]
    [InlineData(PatientOrientation.FFS, new double[] { -1, 0, 0, 0, 1, 0 }, true, false)]
    [InlineData(PatientOrientation.HFP, new double[] { -1, 0, 0, 0, -1, 0 }, true, true)]
    [InlineData(PatientOrientation.FFP, new double[] { 1, 0, 0, 0, -1, 0 }, false, true)]
    public void OutputIop_AndFlips(PatientOrientation p, double[] iop, bool flipX, bool flipY)
    {
        PatientOrientations.OutputIop(p).Should().Equal(iop);
        PatientOrientations.FlipX(p).Should().Be(flipX);
        PatientOrientations.FlipY(p).Should().Be(flipY);
    }

    [Fact]
    public void OrientationTargets_DefaultToTheSamePosition()
    {
        var t = new OrientationTargets();
        foreach (var p in PatientOrientations.All) t.For(p).Should().Be(p);
    }

    [Fact]
    public void OrientationTargets_Set_RefusesSupineToProne()
    {
        var t = new OrientationTargets();
        t.Set(PatientOrientation.FFS, PatientOrientation.HFS);
        t.For(PatientOrientation.FFS).Should().Be(PatientOrientation.HFS);

        Action act = () => t.Set(PatientOrientation.HFS, PatientOrientation.FFP);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void OrientationTargets_Sanitise_ReplacesDisallowedTargets()
    {
        var t = new OrientationTargets { Hfs = PatientOrientation.HFP, Ffs = PatientOrientation.HFS, Ffp = PatientOrientation.FFS };

        var fixes = t.Sanitise();

        fixes.Should().HaveCount(2);
        t.Hfs.Should().Be(PatientOrientation.HFS);
        t.Ffs.Should().Be(PatientOrientation.HFS);   // allowed: kept
        t.Ffp.Should().Be(PatientOrientation.FFP);
    }
}
