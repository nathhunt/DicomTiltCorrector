using DicomTiltCorrector.Core.Correction;

namespace DicomTiltCorrector.Core.Files;

/// <summary>What can be done with a series found in the input folder.</summary>
public enum SeriesState
{
    /// <summary>Tilted, valid: will be corrected.</summary>
    ToCorrect,
    /// <summary>Already along the patient axes: nothing to correct, skipped.</summary>
    NoTilt,
    /// <summary>The corrected series' output folder already exists (corrected before); redone only with Overwrite.</summary>
    OutputExists,
    /// <summary>Can't be corrected; <see cref="SeriesEntry.Reason"/> says why.</summary>
    CannotCorrect,
}

/// <summary>One series found by <see cref="SeriesScanner"/>: what it is, where its files are, and whether it can be corrected.</summary>
public sealed class SeriesEntry
{
    public string SeriesInstanceUid { get; init; } = "";
    /// <summary>Its image files, in file-name order.</summary>
    public List<string> Files { get; init; } = new();
    /// <summary>The folder holding its files, relative to the scanned folder ("" for the folder itself; the first file's folder when they are spread over several).</summary>
    public string RelativeFolder { get; init; } = "";

    public string PatientId { get; init; } = "";
    public string PatientName { get; init; } = "";
    public DateTime? StudyDate { get; init; }
    public string StudyDescription { get; init; } = "";
    public int? SeriesNumber { get; init; }
    public string SeriesDescription { get; init; } = "";
    public string Modality { get; init; } = "";
    public int SliceCount => Files.Count;

    /// <summary>The PatientPosition tag as found ("" when missing).</summary>
    public string PositionText { get; init; } = "";
    /// <summary>The position, when it is one of HFS, FFS, HFP and FFP.</summary>
    public PatientOrientation? Position { get; init; }
    /// <summary>Gantry tilt in degrees (angle between the slice normal and the head–foot axis), when the orientation could be read.</summary>
    public double? TiltDegrees { get; init; }
    public double? SliceThickness { get; init; }

    public SeriesState State { get; set; }
    /// <summary>Why it can't be corrected, or why it is skipped ("" when it will be corrected).</summary>
    public string Reason { get; set; } = "";

    public bool CanCorrect => State == SeriesState.ToCorrect || State == SeriesState.OutputExists;

    public override string ToString() => $"{PatientId} S{SeriesNumber} {SeriesDescription} ({SliceCount} slices)";
}

/// <summary>What a scan found.</summary>
public sealed class ScanResult
{
    public string Folder { get; init; } = "";
    public List<SeriesEntry> Series { get; init; } = new();
    public int FilesExamined { get; set; }
    /// <summary>Files that are not DICOM (or could not be read).</summary>
    public int NotDicom { get; set; }
    /// <summary>DICOM files that are not image slices (RT structures, plans, dose, …): left out.</summary>
    public int NonImage { get; set; }
}
