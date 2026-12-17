using DicomTiltCorrector.Core.Correction;
using DicomTiltCorrector.Core.Logging;
using FellowOakDicom;

namespace DicomTiltCorrector.Core.Files;

/// <summary>What <see cref="SeriesCorrector.CorrectToFolder"/> did.</summary>
public sealed class FileCorrectionResult
{
    public CorrectionResult Correction { get; init; } = new();
    /// <summary>The folder the corrected series was written to (null when skipped).</summary>
    public string? OutputFolder { get; init; }
    public int FilesWritten { get; init; }
}

/// <summary>Thrown when the corrected series' folder already holds files and Overwrite is off.</summary>
public sealed class OutputExistsException : IOException
{
    public OutputExistsException(string folder)
        : base($"The output folder already exists and holds files: {folder}. Turn on Overwrite to replace it.") { Folder = folder; }
    public string Folder { get; }
}

/// <summary>
/// Corrects one series from its files to a folder of its own in the output folder:
/// reads every slice, runs <see cref="TiltCorrector"/>, and writes one file per corrected slice.
/// The files are written to a temporary folder first and moved into place only when all are
/// written, so a failure or a cancel never leaves a half-written series behind.
/// </summary>
public static class SeriesCorrector
{
    public static FileCorrectionResult CorrectToFolder(
        SeriesEntry series,
        string outputRoot,
        OrientationTargets targets,
        bool overwrite,
        IProgress<string> progress,
        CancellationToken ct = default,
        PatientOrientation? overrideTarget = null)
    {
        using var scope = AppLog.Scope("Correct series", "Series", series.ToString(), "UID", series.SeriesInstanceUid, "Output", outputRoot);

        string finalFolder = OutputNaming.FolderFor(series, outputRoot);
        if (!overwrite && OutputNaming.HasFiles(finalFolder)) throw new OutputExistsException(finalFolder);

        // ── Read ──────────────────────────────────────────────────────────
        progress.Report($"Reading {series.Files.Count} files…");
        var datasets = new List<DicomDataset>(series.Files.Count);
        foreach (string file in series.Files)
        {
            ct.ThrowIfCancellationRequested();
            datasets.Add(DicomFile.Open(file).Dataset);
        }

        // ── Correct ───────────────────────────────────────────────────────
        var result = TiltCorrector.Correct(datasets, targets, progress, ct, overrideTarget);
        datasets.Clear();
        if (result.SkippedNoTilt) return new FileCorrectionResult { Correction = result };

        // ── Write: temporary folder, then into place ──────────────────────
        Directory.CreateDirectory(outputRoot);
        string temp = Path.Combine(outputRoot, "." + OutputNaming.FolderName(series) + ".partial-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(temp);
        try
        {
            progress.Report($"Writing {result.Datasets.Count} files…");
            int i = 0;
            foreach (var ds in result.Datasets)
            {
                ct.ThrowIfCancellationRequested();
                i++;
                string modality = ds.GetSingleValueOrDefault(DicomTag.Modality, "CT");
                new DicomFile(ds).Save(Path.Combine(temp, OutputNaming.FileName(modality, i)));
                if (i % 50 == 0 || i == result.Datasets.Count) progress.Report($"  Written {i}/{result.Datasets.Count}");
            }

            ct.ThrowIfCancellationRequested();
            MoveIntoPlace(temp, finalFolder, overwrite);
            progress.Report($"Written to {finalFolder}");
            AppLog.Activity("Series corrected", "Series", series.ToString(), "Position", $"{result.Source} -> {result.Target}",
                            "Tilt", $"{result.TiltDegrees:F2}°", "Slices out", result.Datasets.Count, "Folder", finalFolder);
            return new FileCorrectionResult { Correction = result, OutputFolder = finalFolder, FilesWritten = result.Datasets.Count };
        }
        finally
        {
            TryDelete(temp);
        }
    }

    /// <summary>
    /// Moves the written files from <paramref name="temp"/> to <paramref name="final"/>. With
    /// <paramref name="overwrite"/>, the DICOM files already in <paramref name="final"/> are deleted
    /// first so two corrected series never end up mixed in one folder (other files are left alone).
    /// </summary>
    internal static void MoveIntoPlace(string temp, string final, bool overwrite)
    {
        if (!Directory.Exists(final))
        {
            Directory.Move(temp, final);
            return;
        }
        if (OutputNaming.HasFiles(final))
        {
            if (!overwrite) throw new OutputExistsException(final);
            foreach (string f in Directory.EnumerateFiles(final, "*.dcm"))
                File.Delete(f);
        }
        foreach (string f in Directory.EnumerateFiles(temp))
            File.Move(f, Path.Combine(final, Path.GetFileName(f)), overwrite: true);
    }

    static void TryDelete(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception ex) { AppLog.Warn("Could not delete the temporary folder " + folder, ex); }
    }
}
