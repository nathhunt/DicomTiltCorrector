using DicomTiltCorrector.Core.Correction;
using DicomTiltCorrector.Core.Files;

namespace DicomTiltCorrector.Cli;

/// <summary>The command line, read over the defaults in the settings file.</summary>
internal sealed class CliOptions
{
    public string InputFolder { get; set; } = "";
    public string OutputFolder { get; set; } = "";
    public bool IncludeSubfolders { get; set; }
    public bool Overwrite { get; set; }
    public bool DeleteOriginals { get; set; }
    public bool ListOnly { get; set; }
    public bool Verbose { get; set; }
    public bool Help { get; set; }
    public OrientationTargets Targets { get; set; } = new();

    /// <summary>Reads <paramref name="args"/> over <paramref name="defaults"/>. Throws <see cref="ArgumentException"/> with a message for the user.</summary>
    public static CliOptions Parse(string[] args, CorrectorSettings defaults)
    {
        var o = new CliOptions
        {
            InputFolder = defaults.InputFolder,
            OutputFolder = defaults.OutputFolder,
            IncludeSubfolders = defaults.IncludeSubfolders,
            Overwrite = defaults.Overwrite,
            DeleteOriginals = defaults.DeleteOriginals,
            Targets = defaults.Targets.Copy(),
        };
        var positional = new List<string>();

        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string Next()
            {
                if (i + 1 >= args.Length) throw new ArgumentException($"{a} needs a value.");
                return args[++i];
            }

            switch (a.ToLowerInvariant())
            {
                case "-h": case "--help": case "/?": o.Help = true; break;
                case "-s": case "--subfolders": o.IncludeSubfolders = true; break;
                case "--no-subfolders": o.IncludeSubfolders = false; break;
                case "-o": case "--overwrite": o.Overwrite = true; break;
                case "--no-overwrite": o.Overwrite = false; break;
                case "--delete-originals": o.DeleteOriginals = true; break;
                case "--keep-originals": o.DeleteOriginals = false; break;
                case "-l": case "--list": o.ListOnly = true; break;
                case "-v": case "--verbose": o.Verbose = true; break;
                case "--debug": break;   // read by AppLog.DebugRequested
                case "--hfs-to": SetTarget(o, PatientOrientation.HFS, Next()); break;
                case "--ffs-to": SetTarget(o, PatientOrientation.FFS, Next()); break;
                case "--hfp-to": SetTarget(o, PatientOrientation.HFP, Next()); break;
                case "--ffp-to": SetTarget(o, PatientOrientation.FFP, Next()); break;
                default:
                    if (a.StartsWith('-') && a.Length > 1) throw new ArgumentException($"Unknown option: {a}");
                    positional.Add(a);
                    break;
            }
        }

        if (positional.Count > 2) throw new ArgumentException("Too many folders: give the input folder and, optionally, the output folder.");
        if (positional.Count >= 1) o.InputFolder = positional[0];
        if (positional.Count >= 2) o.OutputFolder = positional[1];
        return o;
    }

    static void SetTarget(CliOptions o, PatientOrientation source, string value)
    {
        if (!PatientOrientations.TryParse(value, out var target))
            throw new ArgumentException($"--{source.ToString().ToLowerInvariant()}-to: '{value}' is not HFS, FFS, HFP or FFP.");
        if (!PatientOrientations.IsAllowed(source, target))
            throw new ArgumentException(
                $"--{source.ToString().ToLowerInvariant()}-to {target}: a {(source.IsSupine() ? "supine" : "prone")} series can only be resampled to " +
                string.Join(" or ", PatientOrientations.AllowedTargets(source)) + ".");
        o.Targets.Set(source, target);
    }

    public const string Usage = """
        Usage:
          DicomTiltCorrectorCli [inputFolder] [outputFolder] [options]

        Finds every CT series in the input folder, corrects the gantry tilt of each tilted
        one, and writes each corrected series to a folder of its own in the output folder
        (<PatientID>_S<series number + 1000>_<description>-Rsmpld). Series without tilt are
        skipped, as are series corrected before (unless --overwrite). The folders default to
        those in DicomTiltCorrector.settings.json beside the program (set in the app's Settings).

        Options:
          -s, --subfolders      Include subfolders of the input folder (--no-subfolders: don't)
          -o, --overwrite       Replace series already in the output folder (--no-overwrite: don't)
              --delete-originals
                                Delete each series' original files once it is corrected
                                (--keep-originals: keep them; the default unless set in Settings)
          -l, --list            Only list the series found and what would be done
          -v, --verbose         Show every step of each correction
              --hfs-to HFS|FFS  The position head-first supine series are resampled into
              --ffs-to HFS|FFS  ... feet-first supine series
              --hfp-to HFP|FFP  ... head-first prone series
              --ffp-to HFP|FFP  ... feet-first prone series
                                (default: the settings file's; with none, the same position)
              --debug           Debug logging for this run
          -h, --help            This help

        Supine series can only be resampled to a supine position, and prone to prone.

        Exit codes: 0 done (including nothing to do), 1 wrong arguments or folder,
                    2 at least one series failed, 3 cancelled (Ctrl+C).

        Example:
          DicomTiltCorrectorCli C:\scans\tilted C:\scans\corrected --ffs-to HFS
        """;
}
