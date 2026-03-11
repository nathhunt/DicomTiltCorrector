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
    /// </summary>
    public class DicomSeriesLoader
    {
        public class SliceInfo
        {
            public string FilePath { get; set; } = "";
            public DicomFile DicomFile { get; set; } = null!;
            public double SlicePosition { get; set; }   // projection onto normal
            public double[] ImagePositionPatient { get; set; } = new double[3];
        }

        /// <summary>
        /// Load and sort all DICOM slices in <paramref name="folder"/>.
        /// </summary>
        public List<SliceInfo> Load(string folder)
        {
            var files = Directory.GetFiles(folder, "*", SearchOption.TopDirectoryOnly)
                                 .OrderBy(f => f)
                                 .ToArray();

            Console.WriteLine($"[Loader] Found {files.Length} files in {folder}");

            var slices = new List<SliceInfo>();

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

                // Must have pixel data
                if (!dataset.Contains(DicomTag.PixelData))
                {
                    Console.WriteLine($"  [SKIP] No pixel data: {Path.GetFileName(file)}");
                    continue;
                }

                // Must have ImagePositionPatient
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

                slices.Add(new SliceInfo
                {
                    FilePath = file,
                    DicomFile = dcm,
                    ImagePositionPatient = new double[] { ipp[0], ipp[1], ipp[2] }
                });
            }

            if (slices.Count == 0)
                throw new InvalidOperationException("No valid DICOM slices found in the input folder.");

            Console.WriteLine($"[Loader] Loaded {slices.Count} valid DICOM slices.");

            // Determine slice sort direction from IOP of first slice
            var firstDs = slices[0].DicomFile.Dataset;
            string iopStr = firstDs.GetString(DicomTag.ImageOrientationPatient)
                            ?? throw new InvalidOperationException("Missing ImageOrientationPatient tag.");

            var (row, col) = OrientationHelper.ParseIOP(iopStr);
            double[] normal = OrientationHelper.SliceNormal(row, col);

            Console.WriteLine($"[Loader] Slice normal  : ({normal[0]:F4}, {normal[1]:F4}, {normal[2]:F4})");
            Console.WriteLine($"[Loader] Tilt angle    : {OrientationHelper.TiltAngleDeg(row, col):F3}°");

            // Project each IPP onto the normal to get sort key
            foreach (var s in slices)
            {
                s.SlicePosition = OrientationHelper.Dot(s.ImagePositionPatient, normal);
            }

            slices.Sort((a, b) => a.SlicePosition.CompareTo(b.SlicePosition));

            double firstPos = slices[0].SlicePosition;
            double lastPos = slices[slices.Count - 1].SlicePosition;
            Console.WriteLine($"[Loader] Slice positions: {firstPos:F3} → {lastPos:F3} mm");

            return slices;
        }
    }
}