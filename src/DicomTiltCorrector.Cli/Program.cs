using DicomTiltCorrector.Core.Correction;
using DicomTiltCorrector.Core.Files;
using DicomTiltCorrector.Core.Logging;

namespace DicomTiltCorrector.Cli;

internal static class Program
{
    static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine($"=== DICOM Tilt Corrector {Version()} ===");

        var settings = CorrectorSettings.Load(out string? settingsError);
        AppLog.Start("DicomTiltCorrectorCli", Version(), settings.LogFolder, settings.LogRetentionDays);
        AppLog.ConfigureDebug(settings.DebugLoggingUntil, AppLog.DebugRequested(args), CorrectorSettings.FilePath);
        if (settingsError != null) Console.Error.WriteLine("[WARN] " + settingsError);

        try
        {
            CliOptions options;
            try { options = CliOptions.Parse(args, settings); }
            catch (ArgumentException ex)
            {
                Console.Error.WriteLine("[ERROR] " + ex.Message);
                Console.Error.WriteLine("Run with --help for the options.");
                return 1;
            }
            if (options.Help || args.Length == 0 && string.IsNullOrWhiteSpace(options.InputFolder))
            {
                Console.WriteLine(CliOptions.Usage);
                return args.Length == 0 ? 1 : 0;
            }

            using var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                Console.Error.WriteLine("\nCancelling…");
                cts.Cancel();
            };
            return new CliRunner(Console.Out, Console.Error).Run(options, cts.Token);
        }
        finally
        {
            AppLog.Stop();
        }
    }

    static string Version()
        => typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "";
}

/// <summary>Scans, lists, and corrects: what the GUI does, written to the console.</summary>
internal sealed class CliRunner(TextWriter output, TextWriter error)
{
    public int Run(CliOptions o, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(o.InputFolder) || !Directory.Exists(o.InputFolder))
        {
            error.WriteLine($"[ERROR] Input folder not found: {(o.InputFolder.Length > 0 ? o.InputFolder : "(none given, and none in the settings)")}");
            return 1;
        }
        if (!o.ListOnly && string.IsNullOrWhiteSpace(o.OutputFolder))
        {
            error.WriteLine("[ERROR] No output folder: give one after the input folder, or set one in the app's Settings.");
            return 1;
        }
        if (!o.ListOnly && SamePath(o.InputFolder, o.OutputFolder))
        {
            error.WriteLine("[ERROR] The output folder must not be the input folder.");
            return 1;
        }

        output.WriteLine($"Input  : {o.InputFolder}{(o.IncludeSubfolders ? " (and subfolders)" : "")}");
        if (!o.ListOnly) output.WriteLine($"Output : {o.OutputFolder}{(o.Overwrite ? " (overwrite)" : "")}");
        if (!o.ListOnly) output.WriteLine($"Originals: {(o.DeleteOriginals ? "DELETED once each series is corrected" : "kept")}");
        output.WriteLine("Positions: " + string.Join(", ", PatientOrientations.All.Select(p => $"{p} → {o.Targets.For(p)}")));
        output.WriteLine();

        ScanResult scan;
        try
        {
            scan = SeriesScanner.Scan(o.InputFolder, o.IncludeSubfolders, o.ListOnly ? null : o.OutputFolder, null, ct);
        }
        catch (OperationCanceledException) { error.WriteLine("Cancelled."); return 3; }
        catch (Exception ex)
        {
            AppLog.Error("The input folder could not be read", ex, "Folder", o.InputFolder);
            error.WriteLine($"[ERROR] The input folder could not be read: {ex.Message}");
            return 1;
        }

        output.WriteLine($"{scan.Series.Count} series in {scan.FilesExamined} files" +
                         (scan.NonImage > 0 ? $"; {scan.NonImage} other DICOM files left out" : "") +
                         (scan.NotDicom > 0 ? $"; {scan.NotDicom} files that aren't DICOM left out" : "") + ".");
        foreach (var s in scan.Series) output.WriteLine("  " + Describe(s, o));
        output.WriteLine();

        var todo = scan.Series.Where(s => s.State == SeriesState.ToCorrect || (s.State == SeriesState.OutputExists && o.Overwrite)).ToList();
        if (o.ListOnly) return 0;
        if (todo.Count == 0)
        {
            output.WriteLine("Nothing to correct.");
            return 0;
        }

        int done = 0, failed = 0, index = 0;
        var progress = new ConsoleProgress(output, o.Verbose);
        foreach (var s in todo)
        {
            if (ct.IsCancellationRequested) break;
            output.WriteLine($"[{++index}/{todo.Count}] {Title(s)}");
            try
            {
                var r = SeriesCorrector.CorrectToFolder(s, o.OutputFolder, o.Targets, o.Overwrite, progress, ct, deleteOriginals: o.DeleteOriginals);
                if (r.Correction.SkippedNoTilt) { output.WriteLine("  Skipped: no tilt"); continue; }
                output.WriteLine($"  Corrected: {r.Correction.Source} → {r.Correction.Target}, {r.FilesWritten} slices → {r.OutputFolder}");
                if (o.DeleteOriginals)
                    output.WriteLine(r.OriginalsNotDeleted.Count == 0
                        ? $"  Originals deleted ({r.OriginalsDeleted} files)"
                        : $"  [WARN] {r.OriginalsNotDeleted.Count} original files could not be deleted (see the log); {r.OriginalsDeleted} deleted");
                done++;
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                failed++;
                AppLog.Error("Series not corrected: " + ex.Message, ex, "Series", s.ToString(), "Output", o.OutputFolder);
                error.WriteLine($"  [FAILED] {ex.Message}");
            }
        }

        output.WriteLine();
        if (ct.IsCancellationRequested)
        {
            output.WriteLine($"Cancelled: {done} corrected, {failed} failed, {todo.Count - done - failed} not done.");
            return 3;
        }
        output.WriteLine($"[DONE] {done} corrected" + (failed > 0 ? $", {failed} failed" : "") + ".");
        return failed > 0 ? 2 : 0;
    }

    internal static string Title(SeriesEntry s)
        => $"{s.PatientId} {s.PatientName} · S{s.SeriesNumber} {s.SeriesDescription} · {s.SliceCount} slices";

    internal static string Describe(SeriesEntry s, CliOptions o)
    {
        string position = s.Position.HasValue
            ? $"{s.Position} → {o.Targets.For(s.Position.Value)}"
            : (s.PositionText.Length > 0 ? s.PositionText : "no position");
        string tilt = s.TiltDegrees.HasValue ? $"tilt {s.TiltDegrees:F1}°" : "tilt ?";
        string state = s.State switch
        {
            SeriesState.ToCorrect => "to correct",
            SeriesState.NoTilt => "skipped: no tilt",
            SeriesState.OutputExists => o.Overwrite ? "to correct again (overwrite)" : "skipped: " + s.Reason.ToLowerInvariant(),
            _ => "can't correct: " + s.Reason,
        };
        return $"{Title(s)} · {(s.State == SeriesState.NoTilt ? s.PositionText : position)} · {tilt} · {state}";
    }

    static bool SamePath(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    sealed class ConsoleProgress(TextWriter output, bool verbose) : IProgress<string>
    {
        public void Report(string value)
        {
            if (verbose || value.StartsWith("PatientPosition") || value.StartsWith("Written to") || value.StartsWith("No gantry tilt"))
                output.WriteLine("    " + value.TrimStart());
        }
    }
}
