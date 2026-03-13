using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FellowOakDicom;

namespace DicomTiltCorrector
{
    /// <summary>
    /// Loads all DICOM files from a folder, validates they form a single series
    /// with uniform orientation and spacing, and returns them sorted by slice position.
    ///
    /// Unlike the previous implementation, this class does not attempt to work around
    /// inconsistencies. If multiple series, mixed orientations, or non-uniform spacing
    /// are detected, an exception is thrown immediately with a clear diagnostic message.
    /// </summary>
    public class DicomSeriesLoader
    {
        public class SliceInfo
        {
            public string FilePath { get; set; } = "";
            public DicomFile DicomFile { get; set; } = null!;
            public double SlicePosition { get; set; }
            public double[] ImagePositionPatient { get; set; } = new double[3];
            public int InstanceNumber { get; set; }
        }

        // Maximum per-element sum-of-absolute-differences allowed between a
        // slice's IOP and the reference IOP before the slice is rejected.
        private const double IopTolerance = 0.01;

        // Maximum deviation from the reference slice gap before spacing is
        // considered non-uniform.
        private const double SpacingTolerance = 0.01; // mm

        /// <summary>
        /// Load and sort all DICOM slices in <paramref name="folder"/>.
        /// Throws <see cref="InvalidOperationException"/> if the folder contains
        /// multiple series, mixed orientations, or non-uniform slice spacing.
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

            // ── Validate: exactly one SeriesInstanceUID ────────────────────────
            AssertSingleSeries(candidates);

            // ── Validate: all slices share the same IOP ───────────────────────
            var (refRow, refCol) = AssertUniformIop(candidates);
            double[] normal = OrientationHelper.SliceNormal(refRow, refCol);

            Console.WriteLine($"[Loader] IOP row   : ({refRow[0]:F6}, {refRow[1]:F6}, {refRow[2]:F6})");
            Console.WriteLine($"[Loader] IOP col   : ({refCol[0]:F6}, {refCol[1]:F6}, {refCol[2]:F6})");
            Console.WriteLine($"[Loader] Normal    : ({normal[0]:F4}, {normal[1]:F4}, {normal[2]:F4})");
            Console.WriteLine($"[Loader] Loaded {candidates.Count} valid DICOM slices.");

            // ── Compute slice positions and sort ──────────────────────────────
            foreach (var s in candidates)
                s.SlicePosition = OrientationHelper.Dot(s.ImagePositionPatient, normal);

            candidates.Sort((a, b) => a.ImagePositionPatient[2].CompareTo(b.ImagePositionPatient[2]));

            // ── Validate: uniform slice spacing ───────────────────────────────
            AssertUniformSpacing(candidates);

            double firstPos = candidates[0].SlicePosition;
            double lastPos = candidates[candidates.Count - 1].SlicePosition;
            Console.WriteLine($"[Loader] Slice positions: {firstPos:F3} → {lastPos:F3} mm ({candidates.Count} slices)");

            return candidates;
        }

        // ── Validators ────────────────────────────────────────────────────────

        /// <summary>
        /// Throws if more than one SeriesInstanceUID is present in the candidate list.
        /// </summary>
        private static void AssertSingleSeries(List<SliceInfo> candidates)
        {
            var uids = candidates
                .Select(s => s.DicomFile.Dataset.GetString(DicomTag.SeriesInstanceUID) ?? "")
                .Distinct()
                .OrderBy(u => u)
                .ToList();

            if (uids.Count > 1)
                throw new InvalidOperationException(
                    $"Folder contains {uids.Count} distinct SeriesInstanceUIDs. " +
                    $"Please provide a folder with exactly one series.\n" +
                    $"  UIDs found:\n" +
                    string.Join("\n", uids.Select(u => $"    {u}")));
        }

        /// <summary>
        /// Throws if any slice's IOP differs from the first slice's IOP by more
        /// than <see cref="IopTolerance"/>. Returns the reference IOP on success.
        /// </summary>
        private static (double[] row, double[] col) AssertUniformIop(List<SliceInfo> candidates)
        {
            string iopStr0 = candidates[0].DicomFile.Dataset.GetString(DicomTag.ImageOrientationPatient)!;
            var (refRow, refCol) = OrientationHelper.ParseIOP(iopStr0);

            foreach (var s in candidates)
            {
                string iopStr = s.DicomFile.Dataset.GetString(DicomTag.ImageOrientationPatient)!;
                var (row, col) = OrientationHelper.ParseIOP(iopStr);

                double diff = Math.Abs(row[0] - refRow[0]) + Math.Abs(row[1] - refRow[1]) + Math.Abs(row[2] - refRow[2])
                            + Math.Abs(col[0] - refCol[0]) + Math.Abs(col[1] - refCol[1]) + Math.Abs(col[2] - refCol[2]);

                if (diff > IopTolerance)
                    throw new InvalidOperationException(
                        $"IOP mismatch on slice '{Path.GetFileName(s.FilePath)}' (diff={diff:F4}). " +
                        $"All slices must share the same ImageOrientationPatient.\n" +
                        $"  Reference : [{string.Join(", ", refRow.Concat(refCol).Select(v => v.ToString("F6")))}]\n" +
                        $"  This slice: [{string.Join(", ", row.Concat(col).Select(v => v.ToString("F6")))}]");
            }

            return (refRow, refCol);
        }

        /// <summary>
        /// Throws if the gap between any two consecutive slices deviates from the
        /// first gap by more than <see cref="SpacingTolerance"/> mm.
        /// Assumes slices are already sorted by position.
        /// </summary>
        private static void AssertUniformSpacing(List<SliceInfo> slices)
        {
            if (slices.Count < 2) return;

            double refGap = slices[1].SlicePosition - slices[0].SlicePosition;

            for (int i = 1; i < slices.Count - 1; i++)
            {
                double gap = slices[i + 1].SlicePosition - slices[i].SlicePosition;
                double delta = Math.Abs(gap - refGap);

                if (delta > SpacingTolerance)
                    throw new InvalidOperationException(
                        $"Non-uniform slice spacing detected between slices {i} and {i + 1} " +
                        $"('{Path.GetFileName(slices[i].FilePath)}' → '{Path.GetFileName(slices[i + 1].FilePath)}').\n" +
                        $"  Expected gap : {refGap:F4} mm\n" +
                        $"  Actual gap   : {gap:F4} mm\n" +
                        $"  Delta        : {delta:F4} mm\n" +
                        $"The series may contain gaps, duplicate slices, or mixed acquisitions.");
            }
        }
    }
}