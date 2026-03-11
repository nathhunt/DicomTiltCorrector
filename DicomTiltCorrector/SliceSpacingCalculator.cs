using System;
using System.Collections.Generic;
using FellowOakDicom;

namespace DicomTiltCorrector
{
    /// <summary>
    /// Determines the slice spacing for a sorted DICOM series.
    ///
    /// Extracted from <see cref="DicomSeriesProcessor"/> so that the logic
    /// is reachable from unit tests without any file-system or resampling
    /// infrastructure.
    /// </summary>
    public static class SliceSpacingCalculator
    {
        /// <summary>
        /// Return the slice spacing (mm) for <paramref name="slices"/>.
        ///
        /// Strategy (in order):
        /// <list type="number">
        ///   <item>Read <c>SliceThickness</c> from the first slice's dataset.
        ///         If the tag is present and positive, return it.</item>
        ///   <item>Otherwise compute the median centre-to-centre distance
        ///         between consecutive sorted slice positions and return that.</item>
        ///   <item>If there is only one slice (no gaps to measure), return 1.0 mm
        ///         as a safe fallback.</item>
        /// </list>
        /// </summary>
        /// <param name="slices">
        ///   Slices sorted by <see cref="DicomSeriesLoader.SliceInfo.SlicePosition"/>.
        /// </param>
        public static double Compute(IReadOnlyList<DicomSeriesLoader.SliceInfo> slices)
        {
            if (slices == null) throw new ArgumentNullException(nameof(slices));
            if (slices.Count == 0) throw new ArgumentException("Slice list is empty.", nameof(slices));

            // ── 1. Try SliceThickness tag ─────────────────────────────────────
            try
            {
                var ds = slices[0].DicomFile.Dataset;
                if (ds.Contains(DicomTag.SliceThickness))
                {
                    double st = ds.GetSingleValue<double>(DicomTag.SliceThickness);
                    if (st > 0) return st;
                }
            }
            catch { /* tag unreadable — fall through to measured spacing */ }

            // ── 2. Fallback: median gap between sorted positions ──────────────
            return MedianPositionSpacing(slices);
        }

        /// <summary>
        /// Compute the median absolute gap between consecutive
        /// <see cref="DicomSeriesLoader.SliceInfo.SlicePosition"/> values.
        /// Returns 1.0 if there are fewer than two slices.
        /// </summary>
        /// <remarks>
        /// Public so tests can also exercise just the median calculation
        /// in isolation, independently of the DICOM tag fallback path.
        /// </remarks>
        public static double MedianPositionSpacing(IReadOnlyList<DicomSeriesLoader.SliceInfo> slices)
        {
            if (slices == null) throw new ArgumentNullException(nameof(slices));
            if (slices.Count < 2) return 1.0;

            double[] diffs = new double[slices.Count - 1];
            for (int i = 0; i < diffs.Length; i++)
                diffs[i] = Math.Abs(slices[i + 1].SlicePosition - slices[i].SlicePosition);

            Array.Sort(diffs);
            return diffs[diffs.Length / 2];
        }
    }
}
