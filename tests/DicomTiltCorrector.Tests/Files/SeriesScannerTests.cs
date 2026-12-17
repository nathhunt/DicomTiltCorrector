using DicomTiltCorrector.Core.Correction;
using DicomTiltCorrector.Core.Files;
using DicomTiltCorrector.Tests.Support;
using FellowOakDicom;

namespace DicomTiltCorrector.Tests.Files;

public class SeriesScannerTests
{
    static SyntheticCt.Options Small(string uid, PatientOrientation p = PatientOrientation.HFS, double tilt = 15, int number = 3)
        => new() { SeriesUid = uid, Position = p, TiltDegrees = tilt, Slices = 6, Pixels = 8, SeriesNumber = number };

    [Fact]
    public void Scan_FolderWithSeveralSeries_ListsEachWithItsState()
    {
        using var t = new TempFolder();
        TempFolder.WriteSeries(t.Path, Small("1.2.3.1"));
        TempFolder.WriteSeries(t.Path, Small("1.2.3.2", PatientOrientation.FFP, -12, 4));
        TempFolder.WriteSeries(t.Path, Small("1.2.3.3", PatientOrientation.HFS, 0, 5));
        TempFolder.WriteSeries(t.Path, Small("1.2.3.4", number: 6) with { Modality = "MR" });
        File.WriteAllText(t.Sub("notes.txt"), "not DICOM");
        var rt = new DicomDataset { { DicomTag.SOPClassUID, DicomUID.RTStructureSetStorage }, { DicomTag.SOPInstanceUID, "1.2.3.9" }, { DicomTag.Modality, "RTSTRUCT" } };
        new DicomFile(rt).Save(t.Sub("rs.dcm"));

        var result = SeriesScanner.Scan(t.Path, includeSubfolders: false);

        result.NotDicom.Should().Be(1);
        result.NonImage.Should().Be(1);
        result.Series.Should().HaveCount(4);

        var hfs = result.Series.Single(s => s.SeriesInstanceUid == "1.2.3.1");
        hfs.State.Should().Be(SeriesState.ToCorrect);
        hfs.Position.Should().Be(PatientOrientation.HFS);
        hfs.TiltDegrees.Should().BeApproximately(15, 1e-3);
        hfs.SliceCount.Should().Be(6);
        hfs.PatientId.Should().Be("PHANTOM01");
        hfs.PatientName.Should().Be("TEST, PHANTOM");
        hfs.SeriesNumber.Should().Be(3);
        hfs.StudyDate.Should().Be(new DateTime(2026, 12, 17));

        var ffp = result.Series.Single(s => s.SeriesInstanceUid == "1.2.3.2");
        ffp.State.Should().Be(SeriesState.ToCorrect);
        ffp.Position.Should().Be(PatientOrientation.FFP);
        ffp.TiltDegrees.Should().BeApproximately(12, 1e-3);

        result.Series.Single(s => s.SeriesInstanceUid == "1.2.3.3").State.Should().Be(SeriesState.NoTilt);

        var mr = result.Series.Single(s => s.SeriesInstanceUid == "1.2.3.4");
        mr.State.Should().Be(SeriesState.CannotCorrect);
        mr.Reason.Should().Contain("Not a CT series");
    }

    [Fact]
    public void Scan_Subfolders_OnlyWhenAsked()
    {
        using var t = new TempFolder();
        TempFolder.WriteSeries(t.Sub("a", "b"), Small("1.2.3.1"));

        SeriesScanner.Scan(t.Path, includeSubfolders: false).Series.Should().BeEmpty();
        var found = SeriesScanner.Scan(t.Path, includeSubfolders: true).Series.Should().ContainSingle().Subject;
        found.RelativeFolder.Should().Be(Path.Combine("a", "b"));
    }

    [Fact]
    public void Scan_UnsupportedPositionOrMissingSlice_CannotCorrectWithAReason()
    {
        using var t = new TempFolder();
        TempFolder.WriteSeries(t.Sub("lat"), Small("1.2.3.1"));
        foreach (var f in Directory.GetFiles(t.Sub("lat")))
        {
            var file = DicomFile.Open(f);
            file.Dataset.AddOrUpdate(DicomTag.PatientPosition, "HFDL");
            file.Save(f + ".tmp"); File.Move(f + ".tmp", f, true);
        }
        TempFolder.WriteSeries(t.Sub("gap"), Small("1.2.3.2") with { Shuffle = false });
        File.Delete(Directory.GetFiles(t.Sub("gap")).OrderBy(f => f).ElementAt(3));   // a middle slice

        var lat = SeriesScanner.Scan(t.Sub("lat"), false).Series.Single();
        lat.State.Should().Be(SeriesState.CannotCorrect);
        lat.Reason.Should().Contain("Unsupported PatientPosition");
        lat.PositionText.Should().Be("HFDL");
        lat.Position.Should().BeNull();

        var gap = SeriesScanner.Scan(t.Sub("gap"), false).Series.Single();
        gap.State.Should().Be(SeriesState.CannotCorrect);
        gap.Reason.Should().Contain("Non-uniform slice spacing");
    }

    [Fact]
    public void Scan_OutputFolderAlreadyHoldsTheCorrectedSeries_OutputExists()
    {
        using var t = new TempFolder();
        TempFolder.WriteSeries(t.Sub("in"), Small("1.2.3.1"));
        var entry = SeriesScanner.Scan(t.Sub("in"), false).Series.Single();
        Directory.CreateDirectory(OutputNaming.FolderFor(entry, t.Sub("out")));
        File.WriteAllText(Path.Combine(OutputNaming.FolderFor(entry, t.Sub("out")), "CT0001.dcm"), "x");

        var again = SeriesScanner.Scan(t.Sub("in"), false, outputRoot: t.Sub("out")).Series.Single();

        again.State.Should().Be(SeriesState.OutputExists);
        again.CanCorrect.Should().BeTrue();
    }

    [Fact]
    public void Scan_MissingFolder_Throws()
    {
        Action act = () => SeriesScanner.Scan(Path.Combine(Path.GetTempPath(), "no-such-" + Guid.NewGuid()), false);
        act.Should().Throw<DirectoryNotFoundException>();
    }

    [Theory]
    [InlineData("SMITH^JOHN^^^", "SMITH, JOHN")]
    [InlineData("SMITH", "SMITH")]
    [InlineData("", "")]
    public void FormatName(string dicom, string expected) => SeriesScanner.FormatName(dicom).Should().Be(expected);
}
