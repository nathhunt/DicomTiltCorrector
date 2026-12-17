// CorrectorSettings.cs - the defaults, in DicomTiltCorrector.settings.json in the same folder as
// the apps (so every user of a deployed folder gets the same defaults, and the GUI and the
// command-line tool share them):
//   {
//     "InputFolder":  "\\\\server\\CT\\Tilted",     where the tilted series are
//     "OutputFolder": "\\\\server\\CT\\Corrected",  where the corrected series go (a folder each)
//     "IncludeSubfolders": false,
//     "Overwrite": false,                            replace a series corrected before
//     "DeleteOriginals": false,                      delete a series' original files once it is corrected
//     "ShowSkipped": true,                           list the series that won't be corrected, with why
//     "Targets": { "Hfs": "HFS", "Ffs": "FFS",       the position each position is resampled into:
//                  "Hfp": "HFP", "Ffp": "FFP" },      supine → HFS or FFS, prone → HFP or FFP
//     "LogFolder": "",                               the log folder; empty = the Logs folder beside the app
//     "LogRetentionDays": 30,                        logs older than this are deleted when the app starts
//     "DebugLoggingUntil": null                      debug logging on until then (null = off)
//   }
// A file from an earlier version, without some of these, gets their defaults. A target that is not
// allowed (supine → prone or prone → supine) is replaced by the same position, and logged.

using System.Text.Json;
using System.Text.Json.Serialization;
using DicomTiltCorrector.Core.Correction;
using DicomTiltCorrector.Core.Logging;

namespace DicomTiltCorrector.Core.Files;

public sealed class CorrectorSettings
{
    public string InputFolder { get; set; } = "";
    public string OutputFolder { get; set; } = "";
    public bool IncludeSubfolders { get; set; }
    public bool Overwrite { get; set; }
    /// <summary>Delete a series' original files once its corrected series is written (default: keep them).</summary>
    public bool DeleteOriginals { get; set; }
    public bool ShowSkipped { get; set; } = true;
    public OrientationTargets Targets { get; set; } = new();

    public string LogFolder { get; set; } = "";
    public int LogRetentionDays { get; set; } = AppLog.DefaultRetentionDays;
    /// <summary>Debug logging is on until then, for everyone (null = off; DateTime.MaxValue = until turned off).</summary>
    public DateTime? DebugLoggingUntil { get; set; }

    public const string FileName = "DicomTiltCorrector.settings.json";

    /// <summary>The settings file: beside the app.</summary>
    public static string FilePath => Path.Combine(AppContext.BaseDirectory, FileName);

    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>The saved settings; defaults when there is no file. <paramref name="error"/> says why a file couldn't be read.</summary>
    public static CorrectorSettings Load(out string? error) => Load(FilePath, out error);

    public static CorrectorSettings Load(string path, out string? error)
    {
        error = null;
        CorrectorSettings settings = new();
        try
        {
            if (File.Exists(path))
                settings = JsonSerializer.Deserialize<CorrectorSettings>(File.ReadAllText(path), Json) ?? new CorrectorSettings();
        }
        catch (Exception ex)
        {
            error = "The settings file could not be read (" + ex.Message + "): " + path;
            AppLog.Error("The settings file could not be read; using the defaults", ex, "Settings file", path);
            settings = new CorrectorSettings();
        }
        settings.Targets ??= new OrientationTargets();
        foreach (string fix in settings.Targets.Sanitise())
        {
            AppLog.Warn("Settings: " + fix, null, "Settings file", path);
            error = (error == null ? "" : error + "\n") + "Settings: " + fix;
        }
        return settings;
    }

    /// <summary>Saves beside the app; returns an error message (e.g. the folder is read-only), or null.</summary>
    public string? Save() => Save(FilePath);

    public string? Save(string path)
    {
        try
        {
            File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
            return null;
        }
        catch (Exception ex)
        {
            AppLog.Error("The settings could not be saved", ex, "Settings file", path);
            return "The settings could not be saved to " + path + ": " + ex.Message +
                   "\n\nThe settings file lives beside the app, so the app's folder must be writable for whoever changes the settings.";
        }
    }

    public CorrectorSettings Copy()
    {
        var c = (CorrectorSettings)MemberwiseClone();
        c.Targets = Targets.Copy();
        return c;
    }
}
