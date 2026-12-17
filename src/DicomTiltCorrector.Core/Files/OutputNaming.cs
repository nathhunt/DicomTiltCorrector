using System.Text;

namespace DicomTiltCorrector.Core.Files;

/// <summary>Where a corrected series is written: its own folder in the output folder, and one file per slice.</summary>
public static class OutputNaming
{
    /// <summary>
    /// "&lt;PatientID&gt;_S&lt;new series number&gt;_&lt;description&gt;-Rsmpld", made safe for a Windows folder name.
    /// The new series number is the original + 1000, as written in the corrected series.
    /// </summary>
    public static string FolderName(SeriesEntry series)
    {
        string id = series.PatientId.Length > 0 ? series.PatientId : "NoPatientID";
        string number = series.SeriesNumber.HasValue ? (series.SeriesNumber.Value + 1000).ToString() : "1000";
        string desc = series.SeriesDescription.Trim();
        string name = $"{id}_S{number}_{(desc.Length > 0 ? desc + "-Rsmpld" : "Rsmpld")}";
        return Safe(name, 80);
    }

    public static string FolderFor(SeriesEntry series, string outputRoot) => Path.Combine(outputRoot, FolderName(series));

    /// <summary>"CT0001.dcm": the modality and the 1-based instance number.</summary>
    public static string FileName(string modality, int instanceNumber)
        => Safe(string.IsNullOrWhiteSpace(modality) ? "IM" : modality.Trim(), 8) + instanceNumber.ToString("0000") + ".dcm";

    /// <summary>Invalid characters → '_', trailing dots and spaces trimmed, cut to <paramref name="max"/> characters.</summary>
    public static string Safe(string text, int max)
    {
        var invalid = new HashSet<char>(Path.GetInvalidFileNameChars()) { '<', '>', ':', '"', '/', '\\', '|', '?', '*' };
        var sb = new StringBuilder(text.Length);
        foreach (char c in text) sb.Append(invalid.Contains(c) || char.IsControl(c) ? '_' : c);
        string s = sb.ToString();
        if (s.Length > max) s = s.Substring(0, max);
        s = s.TrimEnd('.', ' ');
        return s.Length == 0 ? "_" : s;
    }

    /// <summary>True when the folder exists and holds any file.</summary>
    public static bool HasFiles(string folder)
    {
        try { return Directory.Exists(folder) && Directory.EnumerateFiles(folder).Any(); }
        catch { return false; }
    }
}
