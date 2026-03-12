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
        /// Strategy:
        /// <list type="number">
        ///   <item>If there are two or more slices, compute the median
        ///         centre-to-centre distance from the sorted SlicePosition
        ///         values and return it.  This is always preferred because
        ///         the SliceThickness tag describes the acquisition aperture
        ///         (beam collimation), NOT the reconstruction spacing, and
        ///         the two frequently differ — especially on tilted series
        ///         where using the wrong value corrupts the AABB geometry.</item>
        ///   <item>If there is only one slice, fall back to the SliceThickness
        ///         tag (if present and positive), otherwise return 1.0 mm.</item>
        /// </list>
        /// </summary>
        /// <param name="slices">
        ///   Slices sorted by <see cref="DicomSeriesLoader.SliceInfo.SlicePosition"/>.
        /// </param>
        public static double Compute(IReadOnlyList<DicomSeriesLoader.SliceInfo> slices)
        {
            if (slices == null) throw new ArgumentNullException(nameof(slices));
            if (slices.Count == 0) throw new ArgumentException("Slice list is empty.", nameof(slices));

            // ── 1. Prefer measured IPP gap whenever we have enough slices ─────
            if (slices.Count >= 2)
                return MedianPositionSpacing(slices);

            // ── 2. Single-slice fallback: try SliceThickness tag ─────────────
            try
            {
                var ds = slices[0].DicomFile.Dataset;
                if (ds.Contains(DicomTag.SliceThickness))
                {
                    double st = ds.GetSingleValue<double>(DicomTag.SliceThickness);
                    if (st > 0) return st;
                }
            }
            catch { /* tag unreadable — fall through */ }

            return 1.0;
        }

        /// <summary>
        /// Compute the median absolute gap between consecutive
        /// <see cref="DicomSeriesLoader.SliceInfo.SlicePosition"/> values.
        /// Returns 1.0 if there are fewer than two slices.
        /// </summary>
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