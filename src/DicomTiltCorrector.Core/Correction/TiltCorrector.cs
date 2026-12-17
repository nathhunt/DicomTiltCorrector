using FellowOakDicom;
using itk.simple;

namespace DicomTiltCorrector.Core.Correction;

/// <summary>What <see cref="TiltCorrector.Correct"/> did.</summary>
public sealed class CorrectionResult
{
    /// <summary>True when the series had no tilt: nothing was resampled and <see cref="Datasets"/> is empty.</summary>
    public bool SkippedNoTilt { get; init; }
    public PatientOrientation Source { get; init; }
    public PatientOrientation Target { get; init; }
    public double TiltDegrees { get; init; }
    public double OutputSliceSpacing { get; init; }
    public string? NewSeriesInstanceUid { get; init; }
    public List<DicomDataset> Datasets { get; init; } = new();
}

/// <summary>
/// Corrects CT gantry tilt by resampling the volume into the standard axial orientation of the
/// chosen patient position, using SimpleITK. Works on datasets in memory: the file layer
/// (<see cref="Files.SeriesCorrector"/>) and any other caller supply and keep them.
/// </summary>
/// <remarks>
/// Pipeline:
/// <list type="number">
///   <item>Load, validate and sort slices via <see cref="DicomSeriesLoader"/>; check the patient
///         position and the pixel format.</item>
///   <item>Skip the series if it has no tilt (its orientation already lies along the patient axes).</item>
///   <item>Check the target position is allowed (supine → supine, prone → prone).</item>
///   <item>Determine output slice spacing from the SliceThickness tag.</item>
///   <item>Resample to identity orientation via <see cref="SimpleItkResampler"/>.</item>
///   <item>Build output DICOM datasets in the target layout via <see cref="DicomSeriesWriter"/>.</item>
/// </list>
/// </remarks>
public static class TiltCorrector
{
    /// <param name="slices">Every slice of one series, with pixel data.</param>
    /// <param name="targets">Which position each source position is resampled into.</param>
    /// <param name="overrideTarget">The position for this series, instead of <paramref name="targets"/>.</param>
    public static CorrectionResult Correct(
        IReadOnlyList<DicomDataset> slices,
        OrientationTargets targets,
        IProgress<string> progress,
        CancellationToken ct = default,
        PatientOrientation? overrideTarget = null)
    {
        DicomTiltCorrector.Core.Logging.AppLog.Debug($"Loading {slices.Count} slices");

        // ── 1. Load, sort and validate ────────────────────────────────────
        var sortedSlices = DicomSeriesLoader.Load(slices);
        var source = DicomLoadValidators.AssertPatientPosition(sortedSlices);
        DicomLoadValidators.AssertSupportedImageFormat(sortedSlices);

        var (row, col) = OrientationHelper.ParseIOP(sortedSlices[0].Dataset.GetString(DicomTag.ImageOrientationPatient));
        double tilt = OrientationHelper.TiltDegrees(row, col);
        progress.Report($"Scanned {source} ({PatientOrientations.Describe(source)}), tilt {tilt:F2}°");

        // ── 2. Nothing to correct? ────────────────────────────────────────
        if (OrientationHelper.IsAxisAligned(row, col))
        {
            progress.Report("No gantry tilt: the series is already along the patient axes. Skipped.");
            return new CorrectionResult { SkippedNoTilt = true, Source = source, Target = source, TiltDegrees = tilt };
        }

        // ── 3. Target position ────────────────────────────────────────────
        var target = overrideTarget ?? targets.For(source);
        PatientOrientations.AssertAllowed(source, target);
        progress.Report(target == source ? $"Resampling into {target} (same position)" : $"Resampling into {target} ({PatientOrientations.Describe(target)})");

        // ── 4. Output slice spacing ───────────────────────────────────────
        double spacing = SliceSpacingCalculator.Compute(sortedSlices, progress);
        ct.ThrowIfCancellationRequested();

        // ── 5. Resample ───────────────────────────────────────────────────
        Image corrected;
        try
        {
            corrected = SimpleItkResampler.Resample(sortedSlices, progress, spacing, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Resampling failed: {ex.Message}", ex);
        }

        // ── 6. Build output datasets ──────────────────────────────────────
        try
        {
            DicomTiltCorrector.Core.Logging.AppLog.Debug("Building output datasets");
            var writer = new DicomSeriesWriter(progress, sortedSlices, target);
            var datasets = writer.BuildDatasets(corrected, ct);
            return new CorrectionResult
            {
                Source = source,
                Target = target,
                TiltDegrees = tilt,
                OutputSliceSpacing = spacing,
                NewSeriesInstanceUid = writer.NewSeriesInstanceUid,
                Datasets = datasets,
            };
        }
        finally
        {
            corrected.Dispose();
        }
    }
}
