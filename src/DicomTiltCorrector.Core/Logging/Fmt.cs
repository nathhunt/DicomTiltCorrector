using System.Globalization;

namespace DicomTiltCorrector.Core.Logging;

/// <summary>Dates as used in New Zealand: day / month / year, 24-hour time, whatever the PC's settings.</summary>
public static class Fmt
{
    /// <summary>"20/10/2026"</summary>
    public static string Date(DateTime d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    /// <summary>"20/10/2026 14:23"</summary>
    public static string DateTimeMinutes(DateTime d) => d.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
    /// <summary>"20/10/2026 14:23:18"</summary>
    public static string DateTimeSeconds(DateTime d) => d.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture);
}
