using DicomTiltCorrector.Core.Correction;
using DicomTiltCorrector.Core.Files;
using DicomTiltCorrector.Tests.Support;

namespace DicomTiltCorrector.Tests.Files;

public class OutputAndSettingsTests
{
    [Fact]
    public void FolderName_IdNewSeriesNumberAndDescription_SafeForWindows()
    {
        var e = new SeriesEntry { PatientId = "AB12/34", SeriesNumber = 3, SeriesDescription = "Head: 2.5mm?" };
        OutputNaming.FolderName(e).Should().Be("AB12_34_S1003_Head_ 2.5mm_-Rsmpld");
    }

    [Fact]
    public void FolderName_MissingValues()
        => OutputNaming.FolderName(new SeriesEntry()).Should().Be("NoPatientID_S1000_Rsmpld");

    [Fact]
    public void FileName() => OutputNaming.FileName("CT", 7).Should().Be("CT0007.dcm");

    [Fact]
    public void Settings_RoundTrip_WithTargetsAsText()
    {
        using var t = new TempFolder();
        string path = t.Sub("s.json");
        var s = new CorrectorSettings { InputFolder = @"\\server\in", Overwrite = true, DeleteOriginals = true };
        s.Targets.Set(PatientOrientation.FFS, PatientOrientation.HFS);

        s.Save(path).Should().BeNull();
        File.ReadAllText(path).Should().Contain("\"Ffs\": \"HFS\"");
        var loaded = CorrectorSettings.Load(path, out string? error);

        error.Should().BeNull();
        loaded.InputFolder.Should().Be(@"\\server\in");
        loaded.Overwrite.Should().BeTrue();
        loaded.DeleteOriginals.Should().BeTrue();
        loaded.Targets.For(PatientOrientation.FFS).Should().Be(PatientOrientation.HFS);
        loaded.Targets.For(PatientOrientation.HFP).Should().Be(PatientOrientation.HFP);
    }

    [Fact]
    public void Settings_NoFile_Defaults()
    {
        var s = CorrectorSettings.Load(Path.Combine(Path.GetTempPath(), "none-" + Guid.NewGuid() + ".json"), out string? error);
        error.Should().BeNull();
        s.ShowSkipped.Should().BeTrue();
        foreach (var p in PatientOrientations.All) s.Targets.For(p).Should().Be(p);
    }

    [Fact]
    public void Settings_HandEditedSupineToProne_IsReplacedAndReported()
    {
        using var t = new TempFolder();
        string path = t.Sub("s.json");
        File.WriteAllText(path, "{ \"Targets\": { \"Hfs\": \"FFP\" } }");

        var s = CorrectorSettings.Load(path, out string? error);

        s.Targets.Hfs.Should().Be(PatientOrientation.HFS);
        error.Should().Contain("not allowed");
    }

    [Fact]
    public void Settings_Unreadable_DefaultsWithAnError()
    {
        using var t = new TempFolder();
        string path = t.Sub("s.json");
        File.WriteAllText(path, "{ not json");

        var s = CorrectorSettings.Load(path, out string? error);

        error.Should().Contain("could not be read");
        s.Overwrite.Should().BeFalse();
        s.DeleteOriginals.Should().BeFalse("the originals are kept unless asked otherwise");
    }
}
