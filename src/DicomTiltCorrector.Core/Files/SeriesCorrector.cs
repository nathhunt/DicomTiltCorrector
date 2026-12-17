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
    /// <summary>Original files deleted after the corrected series was written (0 unless asked for).</summary>
    public int OriginalsDeleted { get; init; }
    /// <summary>Original files that could not be deleted, with why ("path: reason").</summary>
    public IReadOnlyList<string> OriginalsNotDeleted { get; init; } = Array.Empty<string>();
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
/// With <c>deleteOriginals</c>, the series' original files are deleted only after that, once the
/// corrected series is complete in its folder; a series that is skipped, fails or is cancelled
/// keeps its originals.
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
        PatientOrientation? overrideTarget = null,
        bool deleteOriginals = false)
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
            }

            ct.ThrowIfCancellationRequested();
            MoveIntoPlace(temp, finalFolder, overwrite);
            progress.Report($"Written {result.Datasets.Count} files to {finalFolder}");
            AppLog.Activity("Series corrected", "Series", series.ToString(), "Position", $"{result.Source} -> {result.Target}",
                            "Tilt", $"{result.TiltDegrees:F2}°", "Slices out", result.Datasets.Count, "Folder", finalFolder);

            int deleted = 0;
            var notDeleted = new List<string>();
            if (deleteOriginals)
                (deleted, notDeleted) = DeleteOriginals(series, finalFolder, result.Datasets.Count, progress);
            return new FileCorrectionResult
            {
                Correction = result, OutputFolder = finalFolder, FilesWritten = result.Datasets.Count,
                OriginalsDeleted = deleted, OriginalsNotDeleted = notDeleted,
            };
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

    /// <summary>
    /// Deletes the series' original files, after checking the corrected series is all in
    /// <paramref name="finalFolder"/>. Not cancellable: once started it finishes, so a series is never
    /// left half-deleted by a cancel. A file that can't be deleted is reported, not thrown.
    /// </summary>
    internal static (int Deleted, List<string> NotDeleted) DeleteOriginals(SeriesEntry series, string finalFolder, int expectedFiles, IProgress<string> progress)
    {
        var notDeleted = new List<string>();
        int written = Directory.Exists(finalFolder) ? Directory.EnumerateFiles(finalFolder, "*.dcm").Count() : 0;
        if (written < expectedFiles)
        {
            string why = $"the corrected series' folder has {written} of its {expectedFiles} files";
            AppLog.Warn("Originals kept: " + why, null, "Series", series.ToString(), "Folder", finalFolder);
            progress.Report($"Originals kept: {why}");
            notDeleted.AddRange(series.Files.Select(f => f + ": " + why));
            return (0, notDeleted);
        }
        string final = Path.GetFullPath(finalFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        int deleted = 0;
        foreach (string file in series.Files)
        {
            if (Path.GetFullPath(file).StartsWith(final, StringComparison.OrdinalIgnoreCase)) continue;   // never the corrected files
            try
            {
                if (!File.Exists(file)) continue;
                var attributes = File.GetAttributes(file);
                if ((attributes & FileAttributes.ReadOnly) != 0) File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
                File.Delete(file);
                deleted++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                notDeleted.Add(file + ": " + ex.Message);
                AppLog.Warn("An original file could not be deleted", ex, "File", file);
            }
        }
        progress.Report(notDeleted.Count == 0
            ? $"Deleted the {deleted} original files"
            : $"Deleted {deleted} original files; {notDeleted.Count} could not be deleted");
        AppLog.Activity("Originals deleted", "Series", series.ToString(), "Deleted", deleted, "Not deleted", notDeleted.Count);
        return (deleted, notDeleted);
    }

    static void TryDelete(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception ex) { AppLog.Warn("Could not delete the temporary folder " + folder, ex); }
    }
}
