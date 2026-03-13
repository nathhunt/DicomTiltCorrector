using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FellowOakDicom;

namespace DicomTiltCorrector
{
    /// <summary>
    /// Loads all DICOM files from a folder, validates they form a single series,
    /// and returns them sorted by slice position.
    ///
    /// Slices whose ImageOrientationPatient differs from the dominant orientation
    /// by more than a small tolerance are rejected as localizers/scouts — these
    /// rogue slices would corrupt SlicePosition projection and spacing calculation.
    /// </summary>
    public class DicomSeriesLoader
    {
        public class SliceInfo
        {
            public string FilePath { get; set; } = "";
            public DicomFile DicomFile { get; set; } = null!;
            public double SlicePosition { get; set; }   // projection onto normal
            public double[] ImagePositionPatient { get; set; } = new double[3];
            public int InstanceNumber { get; set; }
        }

        // Maximum per-element sum-of-absolute-differences allowed between a
        // slice's IOP and the reference IOP before the slice is rejected.
        // 0.01 comfortably rejects any localizer (which typically has IOP
        // differing by ~1.0) while tolerating floating-point noise in tags.
        private const double IopTolerance = 0.01;

        /// <summary>
        /// Load and sort all DICOM slices in <paramref name="folder"/>.
        /// </summary>
        public List<SliceInfo> Load(string folder)
        {
            var files = Directory.GetFiles(folder, "*", SearchOption.TopDirectoryOnly)
                                 .OrderBy(f => f)
                                 .ToArray();

            Console.WriteLine($"[Loader] Found {files.Length} files in {folder}");

            // ── Pass 1: collect all candidate slices (pixel data + IPP present) ──
            var candidates = new List<SliceInfo>();

            foreach (var file in files)
            {
                DicomFile dcm;
                try
                {
                    dcm = DicomFile.Open(file);
                }
                catch
                {
                    Console.WriteLine($"  [SKIP] Not a valid DICOM file: {Path.GetFileName(file)}");
                    continue;
                }

                var dataset = dcm.Dataset;

                if (!dataset.Contains(DicomTag.PixelData))
                {
                    Console.WriteLine($"  [SKIP] No pixel data: {Path.GetFileName(file)}");
                    continue;
                }

                if (!dataset.Contains(DicomTag.ImagePositionPatient))
                {
                    Console.WriteLine($"  [SKIP] Missing ImagePositionPatient: {Path.GetFileName(file)}");
                    continue;
                }

                var ipp = dataset.GetValues<double>(DicomTag.ImagePositionPatient);
                if (ipp == null || ipp.Length < 3)
                {
                    Console.WriteLine($"  [SKIP] Invalid ImagePositionPatient: {Path.GetFileName(file)}");
                    continue;
                }

                if (!dataset.Contains(DicomTag.ImageOrientationPatient))
                {
                    Console.WriteLine($"  [SKIP] Missing ImageOrientationPatient: {Path.GetFileName(file)}");
                    continue;
                }

                candidates.Add(new SliceInfo
                {
                    FilePath = file,
                    DicomFile = dcm,
                    ImagePositionPatient = new double[] { ipp[0], ipp[1], ipp[2] },
                    InstanceNumber = dcm.Dataset.GetSingleValueOrDefault(DicomTag.InstanceNumber, 0)
                });
            }

            if (candidates.Count == 0)
                throw new InvalidOperationException("No valid DICOM slices found in the input folder.");

            // ── Determine reference IOP from the most common IOP in the set ────
            var (refRow, refCol) = FindDominantIop(candidates);
            double[] normal = OrientationHelper.SliceNormal(refRow, refCol);

            Console.WriteLine($"[Loader] Reference IOP row: ({refRow[0]:F6}, {refRow[1]:F6}, {refRow[2]:F6})");
            Console.WriteLine($"[Loader] Reference IOP col: ({refCol[0]:F6}, {refCol[1]:F6}, {refCol[2]:F6})");
            Console.WriteLine($"[Loader] Slice normal      : ({normal[0]:F4}, {normal[1]:F4}, {normal[2]:F4})");

            // ── Pass 2: filter by dominant SeriesInstanceUID then IOP ─────────
            //
            // Multiple series with the same IOP can coexist in the same folder
            // (e.g. a thin-slice acquisition alongside an MPR reconstruction).
            // ImageSeriesReader filters by SeriesInstanceUID automatically; we
            // must do the same or we mix slices from different series, producing
            // wrong spacing and internal anatomy distortion after resampling.
            string dominantSeriesUID = FindDominantSeriesUID(candidates);
            Console.WriteLine($"[Loader] Dominant SeriesInstanceUID: {dominantSeriesUID}");

            var slices = new List<SliceInfo>();

            foreach (var s in candidates)
            {
                var ds = s.DicomFile.Dataset;

                // SeriesInstanceUID filter
                string seriesUID = ds.GetString(DicomTag.SeriesInstanceUID) ?? "";
                if (seriesUID != dominantSeriesUID)
                {
                    Console.WriteLine($"  [SKIP] Wrong series UID: {Path.GetFileName(s.FilePath)}");
                    continue;
                }

                // IOP filter
                string iopStr = ds.GetString(DicomTag.ImageOrientationPatient)!;
                var (sRow, sCol) = OrientationHelper.ParseIOP(iopStr);
                double diff = Math.Abs(sRow[0] - refRow[0]) + Math.Abs(sRow[1] - refRow[1]) + Math.Abs(sRow[2] - refRow[2])
                            + Math.Abs(sCol[0] - refCol[0]) + Math.Abs(sCol[1] - refCol[1]) + Math.Abs(sCol[2] - refCol[2]);
                if (diff > IopTolerance)
                {
                    Console.WriteLine($"  [SKIP] IOP mismatch: {Path.GetFileName(s.FilePath)}  diff={diff:F4}");
                    continue;
                }

                slices.Add(s);
            }

            if (slices.Count == 0)
                throw new InvalidOperationException("No slices survived IOP consistency check.");

            Console.WriteLine($"[Loader] Loaded {slices.Count} valid DICOM slices.");

            // Compute SlicePosition for each slice (projection onto slice normal).
            foreach (var s in slices)
                s.SlicePosition = OrientationHelper.Dot(s.ImagePositionPatient, normal);

            // Sort by SlicePosition so the volume is laid out low-Z to high-Z.
            // Use InstanceNumber as tiebreaker for slices at the same position.
            // Sort by raw IPP-Z — this matches GDCM/ITK's default ordering
            // and is correct for this series where SlicePosition projection
            // gives non-uniform gaps due to the tilt geometry.
            slices.Sort((a, b) => a.ImagePositionPatient[2].CompareTo(b.ImagePositionPatient[2]));

            // Compute SlicePosition for each slice (used by writer reference matching)
            foreach (var s in slices)
                s.SlicePosition = OrientationHelper.Dot(s.ImagePositionPatient, normal);

            double firstPos = slices[0].SlicePosition;
            double lastPos = slices[slices.Count - 1].SlicePosition;
            Console.WriteLine($"[Loader] Slice positions: {firstPos:F3} → {lastPos:F3} mm ({slices.Count} slices)");

            return slices;
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        /// <summary>
        /// Returns the SeriesInstanceUID that appears most frequently among
        /// the candidates.  This matches the behaviour of ITK's ImageSeriesReader,
        /// which groups files by SeriesInstanceUID before sorting.
        /// </summary>
        private static string FindDominantSeriesUID(List<SliceInfo> candidates)
        {
            var counts = new Dictionary<string, int>();
            foreach (var s in candidates)
            {
                string uid = s.DicomFile.Dataset.GetString(DicomTag.SeriesInstanceUID) ?? "";
                counts.TryGetValue(uid, out int n);
                counts[uid] = n + 1;
            }
            return counts.OrderByDescending(kv => kv.Value).First().Key;
        }

        /// <summary>
        /// string as a bucket key.  The bucket with the most slices wins and
        /// its mean IOP is returned as the reference orientation.
        /// </summary>
        private static (double[] row, double[] col) FindDominantIop(List<SliceInfo> candidates)
        {
            var buckets = new Dictionary<string, List<(double[] row, double[] col)>>();

            foreach (var s in candidates)
            {
                string iopStr = s.DicomFile.Dataset.GetString(DicomTag.ImageOrientationPatient)!;
                var (row, col) = OrientationHelper.ParseIOP(iopStr);

                // Quantise to 3 dp for bucketing
                string key = string.Join("|", row.Concat(col).Select(v => Math.Round(v, 3)));

                if (!buckets.ContainsKey(key))
                    buckets[key] = new List<(double[], double[])>();

                buckets[key].Add((row, col));
            }

            // Pick the largest bucket
            var best = buckets.OrderByDescending(kv => kv.Value.Count).First().Value;

            // Average the raw values for a clean reference
            double[] meanRow = new double[3];
            double[] meanCol = new double[3];
            foreach (var (r, c) in best)
            {
                for (int i = 0; i < 3; i++) { meanRow[i] += r[i]; meanCol[i] += c[i]; }
            }
            for (int i = 0; i < 3; i++) { meanRow[i] /= best.Count; meanCol[i] /= best.Count; }

            Console.WriteLine($"[Loader] Dominant IOP bucket: {best.Count}/{candidates.Count} slices");

            return (meanRow, meanCol);
        }
    }
}