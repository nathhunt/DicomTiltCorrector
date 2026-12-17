using DicomTiltCorrector.Core.Correction;
using FellowOakDicom;

namespace DicomTiltCorrector.Tests.Support;

/// <summary>A temporary folder deleted at the end of the test.</summary>
public sealed class TempFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dtc-test-" + Guid.NewGuid().ToString("N"));

    public TempFolder() => Directory.CreateDirectory(Path);

    public string Sub(params string[] parts) => System.IO.Path.Combine(new[] { Path }.Concat(parts).ToArray());

    /// <summary>Writes a synthetic series as files into <paramref name="folder"/> (created).</summary>
    public static void WriteSeries(string folder, SyntheticCt.Options o)
    {
        Directory.CreateDirectory(folder);
        int i = 0;
        foreach (var ds in SyntheticCt.Make(o))
            new DicomFile(ds).Save(System.IO.Path.Combine(folder, $"{o.SeriesUid.GetHashCode():X8}_{++i:000}.dcm"));
    }

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch { }
    }
}
