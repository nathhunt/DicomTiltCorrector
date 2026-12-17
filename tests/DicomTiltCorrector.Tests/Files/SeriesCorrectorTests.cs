using DicomTiltCorrector.Core.Correction;
using DicomTiltCorrector.Core.Files;
using DicomTiltCorrector.Tests.Support;
using FellowOakDicom;

namespace DicomTiltCorrector.Tests.Files;

public class SeriesCorrectorTests
{
    static readonly IProgress<string> Quiet = new Progress<string>(_ => { });

    static SyntheticCt.Options Series(PatientOrientation p = PatientOrientation.FFS)
        => new() { Position = p, TiltDegrees = 15, Slices = 64, Pixels = 96 };

    [SimpleItkFact]
    public void CorrectToFolder_WritesTheCorrectedSeriesToItsOwnFolder()
    {
        using var t = new TempFolder();
        var o = Series();
        TempFolder.WriteSeries(t.Sub("in"), o);
        var entry = SeriesScanner.Scan(t.Sub("in"), false).Series.Single();

        var result = SeriesCorrector.CorrectToFolder(entry, t.Sub("out"), new OrientationTargets(), overwrite: false, Quiet);

        result.OutputFolder.Should().Be(OutputNaming.FolderFor(entry, t.Sub("out")));
        var files = Directory.GetFiles(result.OutputFolder!).OrderBy(f => f).ToList();
        files.Should().HaveCount(result.FilesWritten).And.HaveCountGreaterThan(10);
        Path.GetFileName(files[0]).Should().Be("CT0001.dcm");
        Directory.GetDirectories(t.Sub("out")).Should().ContainSingle("the temporary folder is gone");

        var written = files.Select(f => DicomFile.Open(f).Dataset).ToList();
        written.Should().OnlyContain(d => d.GetString(DicomTag.PatientPosition) == "FFS");
        foreach (double z in SyntheticCt.FullyCoveredZ(o))
            SyntheticCt.SampleHu(written, SyntheticCt.Rod.x, SyntheticCt.Rod.y, z).Should().BeApproximately(1000, 20);

        // the corrected series is itself a valid, untilted series
        var rescanned = SeriesScanner.Scan(result.OutputFolder!, false).Series.Single();
        rescanned.State.Should().Be(SeriesState.NoTilt);
        rescanned.Position.Should().Be(PatientOrientation.FFS);
    }

    [SimpleItkFact]
    public void CorrectToFolder_OverrideTarget()
    {
        using var t = new TempFolder();
        TempFolder.WriteSeries(t.Sub("in"), Series(PatientOrientation.HFP) with { Slices = 40 });
        var entry = SeriesScanner.Scan(t.Sub("in"), false).Series.Single();

        var result = SeriesCorrector.CorrectToFolder(entry, t.Sub("out"), new OrientationTargets(), false, Quiet, default, PatientOrientation.FFP);

        result.Correction.Target.Should().Be(PatientOrientation.FFP);
        DicomFile.Open(Directory.GetFiles(result.OutputFolder!)[0]).Dataset.GetString(DicomTag.PatientPosition).Should().Be("FFP");
    }

    [SimpleItkFact]
    public void CorrectToFolder_ExistingOutput_RefusedUnlessOverwrite_ThenReplacedNotMixed()
    {
        using var t = new TempFolder();
        TempFolder.WriteSeries(t.Sub("in"), Series() with { Slices = 40 });
        var entry = SeriesScanner.Scan(t.Sub("in"), false).Series.Single();
        var first = SeriesCorrector.CorrectToFolder(entry, t.Sub("out"), new OrientationTargets(), false, Quiet);
        File.WriteAllText(Path.Combine(first.OutputFolder!, "readme.txt"), "keep me");
        File.WriteAllText(Path.Combine(first.OutputFolder!, "CT9999.dcm"), "stale");

        Action again = () => SeriesCorrector.CorrectToFolder(entry, t.Sub("out"), new OrientationTargets(), false, Quiet);
        again.Should().Throw<OutputExistsException>();

        var second = SeriesCorrector.CorrectToFolder(entry, t.Sub("out"), new OrientationTargets(), true, Quiet);

        var dcm = Directory.GetFiles(second.OutputFolder!, "*.dcm");
        dcm.Should().HaveCount(second.FilesWritten, "the earlier series' files were replaced, not mixed in");
        dcm.Select(f => DicomFile.Open(f).Dataset.GetString(DicomTag.SeriesInstanceUID)).Distinct().Should().ContainSingle()
           .Which.Should().Be(second.Correction.NewSeriesInstanceUid);
        File.Exists(Path.Combine(second.OutputFolder!, "readme.txt")).Should().BeTrue("files that aren't DICOM are left alone");
    }

    [SimpleItkFact]
    public void CorrectToFolder_Cancelled_LeavesNothingBehind()
    {
        using var t = new TempFolder();
        TempFolder.WriteSeries(t.Sub("in"), Series() with { Slices = 40 });
        var entry = SeriesScanner.Scan(t.Sub("in"), false).Series.Single();
        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress(m => { if (m.StartsWith("  Written")) cts.Cancel(); });

        Action act = () => SeriesCorrector.CorrectToFolder(entry, t.Sub("out"), new OrientationTargets(), false, progress, cts.Token);

        act.Should().Throw<OperationCanceledException>();
        Directory.EnumerateFileSystemEntries(t.Sub("out")).Should().BeEmpty();
    }

    [SimpleItkFact]
    public void CorrectToFolder_Untilted_SkippedAndNothingWritten()
    {
        using var t = new TempFolder();
        TempFolder.WriteSeries(t.Sub("in"), Series() with { TiltDegrees = 0, Slices = 10 });
        var entry = SeriesScanner.Scan(t.Sub("in"), false).Series.Single();

        var result = SeriesCorrector.CorrectToFolder(entry, t.Sub("out"), new OrientationTargets(), false, Quiet);

        result.Correction.SkippedNoTilt.Should().BeTrue();
        result.OutputFolder.Should().BeNull();
        Directory.Exists(t.Sub("out")).Should().BeFalse();
    }

    /// <summary>Reports on the calling thread (Progress&lt;T&gt; posts to the thread pool).</summary>
    sealed class SyncProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}
