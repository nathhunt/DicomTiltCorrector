using DicomTiltCorrector.Cli;
using DicomTiltCorrector.Core.Correction;
using DicomTiltCorrector.Core.Files;
using DicomTiltCorrector.Tests.Support;

namespace DicomTiltCorrector.Tests.Cli;

public class CliTests
{
    [Fact]
    public void Parse_FoldersAndOptions_OverTheSettings()
    {
        var defaults = new CorrectorSettings { InputFolder = "in-default", OutputFolder = "out-default", IncludeSubfolders = true };
        defaults.Targets.Set(PatientOrientation.FFS, PatientOrientation.HFS);

        var o = CliOptions.Parse(new[] { "in", "--no-subfolders", "-o", "--hfp-to", "ffp" }, defaults);

        o.InputFolder.Should().Be("in");
        o.OutputFolder.Should().Be("out-default");
        o.IncludeSubfolders.Should().BeFalse();
        o.Overwrite.Should().BeTrue();
        o.Targets.For(PatientOrientation.FFS).Should().Be(PatientOrientation.HFS, "from the settings");
        o.Targets.For(PatientOrientation.HFP).Should().Be(PatientOrientation.FFP);
        defaults.Targets.For(PatientOrientation.HFP).Should().Be(PatientOrientation.HFP, "the settings are not changed");
    }

    [Fact]
    public void Parse_Originals_KeptByDefault_DeleteFromSettingsOrOption()
    {
        CliOptions.Parse(new[] { "in" }, new CorrectorSettings()).DeleteOriginals.Should().BeFalse();
        CliOptions.Parse(new[] { "in", "--delete-originals" }, new CorrectorSettings()).DeleteOriginals.Should().BeTrue();
        var deleting = new CorrectorSettings { DeleteOriginals = true };
        CliOptions.Parse(new[] { "in" }, deleting).DeleteOriginals.Should().BeTrue();
        CliOptions.Parse(new[] { "in", "--keep-originals" }, deleting).DeleteOriginals.Should().BeFalse();
    }

    [Theory]
    [InlineData("--hfs-to", "HFP", "supine")]
    [InlineData("--ffp-to", "FFS", "prone")]
    [InlineData("--hfs-to", "XYZ", "not HFS")]
    [InlineData("--hfs-to", null, "needs a value")]
    [InlineData("--bogus", null, "Unknown option")]
    public void Parse_Refuses(string option, string? value, string message)
    {
        var args = value == null ? new[] { option } : new[] { option, value };
        Action act = () => CliOptions.Parse(args, new CorrectorSettings());
        act.Should().Throw<ArgumentException>().WithMessage($"*{message}*");
    }

    [Fact]
    public void Parse_ThreeFolders_Refused()
    {
        Action act = () => CliOptions.Parse(new[] { "a", "b", "c" }, new CorrectorSettings());
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Run_MissingInput_Is1()
    {
        var o = new CliOptions { InputFolder = Path.Combine(Path.GetTempPath(), "none-" + Guid.NewGuid()), OutputFolder = "x" };
        new CliRunner(TextWriter.Null, TextWriter.Null).Run(o, default).Should().Be(1);
    }

    [Fact]
    public void Run_OutputSameAsInput_Is1()
    {
        using var t = new TempFolder();
        var err = new StringWriter();
        new CliRunner(TextWriter.Null, err).Run(new CliOptions { InputFolder = t.Path, OutputFolder = t.Path + "/" }, default).Should().Be(1);
        err.ToString().Should().Contain("must not be the input folder");
    }

    [Fact]
    public void Run_ListOnly_WritesNothing()
    {
        using var t = new TempFolder();
        TempFolder.WriteSeries(t.Sub("in"), new SyntheticCt.Options { Slices = 6, Pixels = 8 });
        var output = new StringWriter();

        int code = new CliRunner(output, TextWriter.Null).Run(new CliOptions { InputFolder = t.Sub("in"), OutputFolder = t.Sub("out"), ListOnly = true }, default);

        code.Should().Be(0);
        output.ToString().Should().Contain("1 series").And.Contain("HFS → HFS").And.Contain("tilt 15.0°").And.Contain("to correct");
        Directory.Exists(t.Sub("out")).Should().BeFalse();
    }

    [SimpleItkFact]
    public void Run_CorrectsTiltedSeries_SkipsTheRest_ThenSkipsWhatWasDone()
    {
        using var t = new TempFolder();
        TempFolder.WriteSeries(t.Sub("in"), new SyntheticCt.Options { SeriesUid = "1.2.3.1", Position = PatientOrientation.FFS, Slices = 40 });
        TempFolder.WriteSeries(t.Sub("in"), new SyntheticCt.Options { SeriesUid = "1.2.3.2", SeriesNumber = 4, TiltDegrees = 0, Slices = 10 });
        TempFolder.WriteSeries(t.Sub("in"), new SyntheticCt.Options { SeriesUid = "1.2.3.3", SeriesNumber = 5, Position = PatientOrientation.HFP, TiltDegrees = -10, Slices = 40 });
        var options = new CliOptions { InputFolder = t.Sub("in"), OutputFolder = t.Sub("out") };
        options.Targets.Set(PatientOrientation.FFS, PatientOrientation.HFS);
        var output = new StringWriter();

        int code = new CliRunner(output, TextWriter.Null).Run(options, default);

        code.Should().Be(0, output.ToString());
        output.ToString().Should().Contain("skipped: no tilt").And.Contain("FFS → HFS").And.Contain("[DONE] 2 corrected");
        Directory.GetDirectories(t.Sub("out")).Select(Path.GetFileName).Should().BeEquivalentTo(
            "PHANTOM01_S1003_Head 2.5mm-Rsmpld", "PHANTOM01_S1005_Head 2.5mm-Rsmpld");

        var again = new StringWriter();
        new CliRunner(again, TextWriter.Null).Run(options, default).Should().Be(0);
        again.ToString().Should().Contain("already corrected").And.Contain("Nothing to correct");
    }
}
