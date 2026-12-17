using System.Globalization;
using DicomTiltCorrector.Core.Correction;
using DicomTiltCorrector.Core.Logging;
using FellowOakDicom;

namespace DicomTiltCorrector.Core.Files;

/// <summary>
/// Finds the series in a folder and works out, from the headers alone (pixel data is not read),
/// whether each can be corrected: the same checks the correction makes before it resamples.
/// A folder may hold any number of series; files that are not DICOM images are counted and left out.
/// </summary>
public static class SeriesScanner
{
    /// <param name="outputRoot">When given, a series whose output folder already holds files is marked <see cref="SeriesState.OutputExists"/>.</param>
    public static ScanResult Scan(string folder, bool includeSubfolders, string? outputRoot = null,
                                  IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException($"The folder was not found: {folder}");

        var files = Directory.EnumerateFiles(folder, "*", new EnumerationOptions
        {
            RecurseSubdirectories = includeSubfolders,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.System,
        }).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();

        var result = new ScanResult { Folder = folder };
        var groups = new Dictionary<string, List<(string path, DicomDataset ds)>>();
        var order = new List<string>();

        foreach (string file in files)
        {
            ct.ThrowIfCancellationRequested();
            result.FilesExamined++;
            if (result.FilesExamined % 100 == 0) progress?.Report($"Reading {result.FilesExamined} of {files.Count} files…");

            DicomDataset ds;
            try
            {
                // Headers only: tags above 64 KB (the pixel data) are skipped.
                ds = DicomFile.Open(file, FileReadOption.SkipLargeTags).Dataset;
            }
            catch (Exception ex)
            {
                result.NotDicom++;
                AppLog.Debug("Not DICOM (left out): " + file, "Reason", ex.Message);
                continue;
            }

            if (!IsImageSlice(ds))
            {
                result.NonImage++;
                AppLog.Debug("Not an image slice (left out): " + file, "SOP class", ds.GetSingleValueOrDefault(DicomTag.SOPClassUID, ""));
                continue;
            }

            string uid = ds.GetSingleValueOrDefault(DicomTag.SeriesInstanceUID, "");
            if (!groups.TryGetValue(uid, out var list))
            {
                groups[uid] = list = new List<(string, DicomDataset)>();
                order.Add(uid);
            }
            list.Add((file, ds));
        }

        foreach (string uid in order)
        {
            ct.ThrowIfCancellationRequested();
            var entry = Analyse(folder, uid, groups[uid]);
            if (entry.State == SeriesState.ToCorrect && !string.IsNullOrWhiteSpace(outputRoot)
                && OutputNaming.HasFiles(OutputNaming.FolderFor(entry, outputRoot)))
            {
                entry.State = SeriesState.OutputExists;
                entry.Reason = "Already corrected: " + OutputNaming.FolderName(entry) + " is in the output folder";
            }
            result.Series.Add(entry);
        }

        progress?.Report($"{result.Series.Count} series found in {result.FilesExamined} files.");
        return result;
    }

    /// <summary>An image slice: has rows, columns, a position and an orientation.</summary>
    internal static bool IsImageSlice(DicomDataset ds)
        => ds.Contains(DicomTag.Rows) && ds.Contains(DicomTag.Columns)
        && ds.Contains(DicomTag.ImagePositionPatient) && ds.Contains(DicomTag.ImageOrientationPatient);

    /// <summary>Builds the entry for one series and runs the checks the correction will make.</summary>
    internal static SeriesEntry Analyse(string root, string uid, List<(string path, DicomDataset ds)> slices)
    {
        var ds0 = slices[0].ds;
        string positionText = ds0.GetSingleValueOrDefault(DicomTag.PatientPosition, "").Trim();
        PatientOrientation? position = PatientOrientations.TryParse(positionText, out var p) ? p : null;

        double? tilt = null;
        try
        {
            var (row, col) = OrientationHelper.ParseIOP(ds0.GetString(DicomTag.ImageOrientationPatient));
            tilt = OrientationHelper.TiltDegrees(row, col);
        }
        catch { }

        string relative = Path.GetRelativePath(root, Path.GetDirectoryName(slices[0].path) ?? root);
        var entry = new SeriesEntry
        {
            SeriesInstanceUid = uid,
            Files = slices.Select(s => s.path).ToList(),
            RelativeFolder = relative == "." ? "" : relative,
            PatientId = ds0.GetSingleValueOrDefault(DicomTag.PatientID, "").Trim(),
            PatientName = FormatName(ds0.GetSingleValueOrDefault(DicomTag.PatientName, "")),
            StudyDate = ReadDate(ds0),
            StudyDescription = ds0.GetSingleValueOrDefault(DicomTag.StudyDescription, "").Trim(),
            SeriesNumber = ds0.TryGetSingleValue(DicomTag.SeriesNumber, out int sn) ? sn : null,
            SeriesDescription = ds0.GetSingleValueOrDefault(DicomTag.SeriesDescription, "").Trim(),
            Modality = ds0.GetSingleValueOrDefault(DicomTag.Modality, "").Trim(),
            PositionText = positionText,
            Position = position,
            TiltDegrees = tilt,
            SliceThickness = ds0.TryGetSingleValue(DicomTag.SliceThickness, out double st) ? st : null,
        };

        try
        {
            if (!string.Equals(entry.Modality, "CT", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Not a CT series ({(entry.Modality.Length > 0 ? entry.Modality : "no modality")})");
            if (uid.Length == 0)
                throw new InvalidOperationException("The slices have no SeriesInstanceUID");
            if (slices.Count < 2)
                throw new InvalidOperationException("Only one slice: a volume needs at least two");

            var sorted = DicomSeriesLoader.Load(slices.Select(s => s.ds));
            DicomLoadValidators.AssertPatientPosition(sorted);
            DicomLoadValidators.AssertSupportedImageFormat(sorted);

            var (row, col) = OrientationHelper.ParseIOP(ds0.GetString(DicomTag.ImageOrientationPatient));
            if (OrientationHelper.IsAxisAligned(row, col))
            {
                entry.State = SeriesState.NoTilt;
                entry.Reason = "No gantry tilt: nothing to correct";
            }
            else entry.State = SeriesState.ToCorrect;
        }
        catch (Exception ex)
        {
            entry.State = SeriesState.CannotCorrect;
            entry.Reason = FirstLine(ex.Message);
            AppLog.Debug("Series can't be corrected: " + entry, "Reason", ex.Message);
        }
        return entry;
    }

    static string FirstLine(string message)
    {
        string first = message.Split('\n')[0].Trim();
        return first.EndsWith('.') ? first.Substring(0, first.Length - 1) : first;
    }

    /// <summary>"SMITH^JOHN^^^" → "SMITH, JOHN".</summary>
    internal static string FormatName(string dicomName)
    {
        var parts = dicomName.Split('^').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        if (parts.Count == 0) return "";
        return parts.Count == 1 ? parts[0] : parts[0] + ", " + string.Join(" ", parts.Skip(1));
    }

    static DateTime? ReadDate(DicomDataset ds)
    {
        foreach (var tag in new[] { DicomTag.StudyDate, DicomTag.SeriesDate, DicomTag.AcquisitionDate })
        {
            string s = ds.GetSingleValueOrDefault(tag, "").Trim();
            if (DateTime.TryParseExact(s, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        }
        return null;
    }
}
