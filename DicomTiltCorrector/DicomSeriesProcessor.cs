using System;
using System.IO;
using FellowOakDicom;
using itk.simple;

namespace DicomTiltCorrector
{
    /// <summary>
    /// Orchestrates the full tilt-correction pipeline:
    ///   1. Load    → <see cref="DicomSeriesLoader"/>
    ///   2. Resample → <see cref="SimpleItkResampler"/>
    ///   3. Write   → <see cref="DicomSeriesWriter"/>
    ///
    /// Slice-spacing measurement is delegated to
    /// <see cref="SliceSpacingCalculator.Compute"/> so the logic can be
    /// unit-tested without any file-system or resampling infrastructure.
    /// </summary>
    public class DicomSeriesProcessor
    {
        public void ProcessSeries(string inputFolder, string outputFolder)
        {
            // ── Step 1: Load & sort reference slices ──────────────────────────
            var loader = new DicomSeriesLoader();
            var slices = loader.Load(inputFolder);

            if (slices.Count == 0)
                throw new InvalidOperationException("No DICOM slices loaded.");

            // ── Measure original slice spacing ────────────────────────────────
            double sliceSpacing = SliceSpacingCalculator.Compute(slices);
            Console.WriteLine($"[Proc]  Slice spacing  : {sliceSpacing:F4} mm");

            // ── Detect patient orientation ────────────────────────────────────
            var firstDs = slices[0].DicomFile.Dataset;
            string iopStr = firstDs.GetString(DicomTag.ImageOrientationPatient)
                            ?? "1\\0\\0\\0\\1\\0";
            var (row, col) = OrientationHelper.ParseIOP(iopStr);

            if (row [0] == 1 && row[1] == 0 && row[2] == 0 &&
                col[0] == 0 && col[1] == 1 && col[2] == 0)
            {
                Console.WriteLine("[Proc]  Patient orientation is already HFS identity. Copying files without resampling.");
                CopyFiles(slices, outputFolder);
                return;
            }
            else
            {
                Console.WriteLine("[Proc]  Detected patient orientation is NOT HFS identity. Proceeding with resampling.");
            }
            
            // ── Step 2: Resample via SimpleITK ────────────────────────────────
            var resampler = new SimpleItkResampler();
            Image corrected = resampler.Resample(inputFolder, sliceSpacing);

            // ── Step 3: Write corrected DICOM slices ──────────────────────────
            var writer = new DicomSeriesWriter(slices);
            writer.Write(corrected, outputFolder);

            corrected.Dispose();
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private void CopyFiles(System.Collections.Generic.List<DicomSeriesLoader.SliceInfo> slices,
                               string outputFolder)
        {
            Directory.CreateDirectory(outputFolder);
            int n = 0;
            foreach (var s in slices)
            {
                string dest = Path.Combine(outputFolder, Path.GetFileName(s.FilePath));
                File.Copy(s.FilePath, dest, overwrite: true);
                n++;
            }
            Console.WriteLine($"[Proc]  Copied {n} files to {outputFolder}");
        }
    }
}
