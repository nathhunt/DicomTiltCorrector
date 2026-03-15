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
            DicomLoadValidators.AssertSingleSeries(candidates);
            DicomLoadValidators.AssertPatientPosition(candidates);

            // ── Validate: all slices share the same IOP ───────────────────────
            var (refRow, refCol) = DicomLoadValidators.AssertUniformIop(candidates);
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
            DicomLoadValidators.AssertUniformSpacing(candidates);

            double firstPos = candidates[0].SlicePosition;
            double lastPos = candidates[candidates.Count - 1].SlicePosition;
            Console.WriteLine($"[Loader] Slice positions: {firstPos:F3} → {lastPos:F3} mm ({candidates.Count} slices)");

            return candidates;
        }
    }
}