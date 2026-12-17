namespace DicomTiltCorrector.Core.Correction;

/// <summary>The patient positions this tool corrects (DICOM Patient Position, 0018,5100).</summary>
public enum PatientOrientation
{
    /// <summary>Head first supine.</summary>
    HFS,
    /// <summary>Feet first supine.</summary>
    FFS,
    /// <summary>Head first prone.</summary>
    HFP,
    /// <summary>Feet first prone.</summary>
    FFP,
}

/// <summary>
/// What each patient position means for the corrected series: the non-tilted
/// ImageOrientationPatient written for it, and which positions a series may be resampled into.
/// </summary>
/// <remarks>
/// The output orientation for each position is the one CT scanners write for an untilted axial
/// series of a patient in that position (rows run along ±x, columns along ±y):
/// <code>
///   HFS   1\0\0\0\1\0     row → patient left,  column → posterior
///   FFS  -1\0\0\0\1\0     row → patient right, column → posterior
///   HFP  -1\0\0\0\-1\0    row → patient right, column → anterior
///   FFP   1\0\0\0\-1\0    row → patient left,  column → anterior
/// </code>
/// Supine stays supine and prone stays prone: changing between them would turn the anatomy
/// upside down relative to the couch, which resampling cannot do.
/// </remarks>
public static class PatientOrientations
{
    public static readonly IReadOnlyList<PatientOrientation> All =
        new[] { PatientOrientation.HFS, PatientOrientation.FFS, PatientOrientation.HFP, PatientOrientation.FFP };

    /// <summary>"HFS" etc. (trimmed, any case) as a position; false for anything else (e.g. "LFP", "").</summary>
    public static bool TryParse(string? text, out PatientOrientation position)
    {
        position = PatientOrientation.HFS;
        if (string.IsNullOrWhiteSpace(text)) return false;
        switch (text.Trim().ToUpperInvariant())
        {
            case "HFS": position = PatientOrientation.HFS; return true;
            case "FFS": position = PatientOrientation.FFS; return true;
            case "HFP": position = PatientOrientation.HFP; return true;
            case "FFP": position = PatientOrientation.FFP; return true;
            default: return false;
        }
    }

    public static bool IsSupine(this PatientOrientation p) => p == PatientOrientation.HFS || p == PatientOrientation.FFS;
    public static bool IsProne(this PatientOrientation p) => !p.IsSupine();

    /// <summary>The positions a series acquired in <paramref name="source"/> may be resampled into (supine → supine, prone → prone).</summary>
    public static IReadOnlyList<PatientOrientation> AllowedTargets(PatientOrientation source)
        => source.IsSupine()
            ? new[] { PatientOrientation.HFS, PatientOrientation.FFS }
            : new[] { PatientOrientation.HFP, PatientOrientation.FFP };

    public static bool IsAllowed(PatientOrientation source, PatientOrientation target)
        => source.IsSupine() == target.IsSupine();

    /// <summary>Throws when <paramref name="target"/> is not allowed for <paramref name="source"/>.</summary>
    public static void AssertAllowed(PatientOrientation source, PatientOrientation target)
    {
        if (!IsAllowed(source, target))
            throw new InvalidOperationException(
                $"A {Describe(source)} ({source}) series cannot be resampled to {Describe(target)} ({target}): " +
                "supine series can only be resampled to a supine position, and prone to prone.");
    }

    /// <summary>"Head first supine" etc.</summary>
    public static string Describe(PatientOrientation p) => p switch
    {
        PatientOrientation.HFS => "Head first supine",
        PatientOrientation.FFS => "Feet first supine",
        PatientOrientation.HFP => "Head first prone",
        PatientOrientation.FFP => "Feet first prone",
        _ => p.ToString(),
    };

    /// <summary>The ImageOrientationPatient written for an output series in this position.</summary>
    public static double[] OutputIop(PatientOrientation p) => p switch
    {
        PatientOrientation.HFS => new double[] { 1, 0, 0, 0, 1, 0 },
        PatientOrientation.FFS => new double[] { -1, 0, 0, 0, 1, 0 },
        PatientOrientation.HFP => new double[] { -1, 0, 0, 0, -1, 0 },
        PatientOrientation.FFP => new double[] { 1, 0, 0, 0, -1, 0 },
        _ => throw new ArgumentOutOfRangeException(nameof(p)),
    };

    /// <summary>The output rows run toward −x (patient right): columns are mirrored from the identity grid.</summary>
    public static bool FlipX(PatientOrientation p) => OutputIop(p)[0] < 0;

    /// <summary>The output columns run toward −y (anterior): rows are mirrored from the identity grid.</summary>
    public static bool FlipY(PatientOrientation p) => OutputIop(p)[4] < 0;
}

/// <summary>Which position each source position is resampled into. Defaults: the same position.</summary>
public sealed class OrientationTargets
{
    public PatientOrientation Hfs { get; set; } = PatientOrientation.HFS;
    public PatientOrientation Ffs { get; set; } = PatientOrientation.FFS;
    public PatientOrientation Hfp { get; set; } = PatientOrientation.HFP;
    public PatientOrientation Ffp { get; set; } = PatientOrientation.FFP;

    public PatientOrientation For(PatientOrientation source) => source switch
    {
        PatientOrientation.HFS => Hfs,
        PatientOrientation.FFS => Ffs,
        PatientOrientation.HFP => Hfp,
        PatientOrientation.FFP => Ffp,
        _ => source,
    };

    public void Set(PatientOrientation source, PatientOrientation target)
    {
        PatientOrientations.AssertAllowed(source, target);
        switch (source)
        {
            case PatientOrientation.HFS: Hfs = target; break;
            case PatientOrientation.FFS: Ffs = target; break;
            case PatientOrientation.HFP: Hfp = target; break;
            case PatientOrientation.FFP: Ffp = target; break;
        }
    }

    /// <summary>
    /// Replaces any target that is not allowed for its source (e.g. a hand-edited settings file
    /// that maps HFS to HFP) with the source itself. Returns a description of each fix, for the log.
    /// </summary>
    public List<string> Sanitise()
    {
        var fixes = new List<string>();
        foreach (var source in PatientOrientations.All)
        {
            var target = For(source);
            if (!PatientOrientations.IsAllowed(source, target))
            {
                fixes.Add($"{source} → {target} is not allowed (supine to supine, prone to prone only); using {source} → {source}.");
                switch (source)
                {
                    case PatientOrientation.HFS: Hfs = source; break;
                    case PatientOrientation.FFS: Ffs = source; break;
                    case PatientOrientation.HFP: Hfp = source; break;
                    case PatientOrientation.FFP: Ffp = source; break;
                }
            }
        }
        return fixes;
    }

    public OrientationTargets Copy() => (OrientationTargets)MemberwiseClone();
}
