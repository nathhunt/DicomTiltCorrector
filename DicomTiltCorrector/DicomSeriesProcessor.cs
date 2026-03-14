using System;
using System.IO;
using FellowOakDicom;
using itk.simple;

namespace DicomTiltCorrector
{
    public class DicomSeriesProcessor
    {
        public void ProcessSeries(string inputFolder, string outputFolder)
        {
            // ── Step 1: Load & sort ───────────────────────────────────────────
            var loader = new DicomSeriesLoader();
            var slices = loader.Load(inputFolder);

            if (slices.Count == 0)
                throw new InvalidOperationException("No DICOM slices loaded.");

            double sliceSpacing = SliceSpacingCalculator.Compute(slices);
            Console.WriteLine($"[Proc]  Slice spacing  : {sliceSpacing:F4} mm");

            var firstDs = slices[0].DicomFile.Dataset;
            string iopStr = firstDs.GetString(DicomTag.ImageOrientationPatient) ?? "1\\0\\0\\0\\1\\0";
            var (row, col) = OrientationHelper.ParseIOP(iopStr);

            if (row[0] == 1 && row[1] == 0 && row[2] == 0 &&
                col[0] == 0 && col[1] == 1 && col[2] == 0)
            {
                Console.WriteLine("[Proc]  Already HFS identity — copying without resampling.");
                CopyFiles(slices, outputFolder);
                return;
            }

            Console.WriteLine("[Proc]  Non-identity IOP detected. Resampling to HFS.");

            // ── Derive corrected PatientPosition ──────────────────────────────
            //
            // After resampling to identity IOP the output is always in standard
            // orientation with Z increasing toward superior.  Eclipse uses
            // PatientPosition + IOP together to set the anatomical frame —
            // leaving FFS with identity IOP causes a severe display error.
            string origPos = "HFS";
            try { origPos = firstDs.GetString(DicomTag.PatientPosition) ?? "HFS"; } catch { }

            // Prone is preserved; feet-first vs head-first collapses to HF after
            // correction because identity IOP always means head-up in LPS.
            string correctedPos = (origPos == "HFP" || origPos == "FFP") ? "HFP" : "HFS";
            Console.WriteLine($"[Proc]  PatientPosition : {origPos} -> {correctedPos}");

            // ── Step 2: Resample ──────────────────────────────────────────────
            //
            // Pass the loader's sorted slice list directly so ITK reads the
            // same files in the same order.  Letting ITK rediscover the series
            // via GetGDCMSeriesFileNames risks picking a different interleaved
            // sub-series or sort order, producing a wrong origin and spacing.
            var resampler = new SimpleItkResampler();
            Image corrected = resampler.Resample(slices, sliceSpacing);

            // ── Step 3: Write ─────────────────────────────────────────────────
            var writer = new DicomSeriesWriter(slices, correctedPos);
            writer.Write(corrected, outputFolder);

            corrected.Dispose();
        }

        private void CopyFiles(System.Collections.Generic.List<DicomSeriesLoader.SliceInfo> slices,
                               string outputFolder)
        {
            Directory.CreateDirectory(outputFolder);
            foreach (var s in slices)
                File.Copy(s.FilePath, Path.Combine(outputFolder, Path.GetFileName(s.FilePath)), overwrite: true);
            Console.WriteLine($"[Proc]  Copied {slices.Count} files to {outputFolder}");
        }
    }
}