using System;
using System.IO;

namespace DicomTiltCorrector
{
    class Program
    {
        static int Main(string[] args)
        {
            Console.WriteLine("=== DICOM Tilt Corrector ===");
            Console.WriteLine("Removes gantry tilt and resamples to standard HFS/FFS orientation.\n");

            if (args.Length < 2)
            {
                PrintUsage();
                return 1;
            }

            string inputFolder  = args[0];
            string outputFolder = args[1];

            if (!Directory.Exists(inputFolder))
            {
                Console.Error.WriteLine($"[ERROR] Input folder not found: {inputFolder}");
                return 1;
            }

            try
            {
                Directory.CreateDirectory(outputFolder);

                var processor = new DicomSeriesProcessor();
                processor.ProcessSeries(inputFolder, outputFolder);

                Console.WriteLine("\n[DONE] Processing complete.");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"\n[FATAL] {ex.Message}");
                Console.Error.WriteLine(ex.StackTrace);
                return 2;
            }
        }

        static void PrintUsage()
        {
            Console.WriteLine("Usage:");
            Console.WriteLine("  DicomTiltCorrector <inputFolder> <outputFolder>");
            Console.WriteLine();
            Console.WriteLine("Arguments:");
            Console.WriteLine("  inputFolder   Folder containing the tilted DICOM slice files");
            Console.WriteLine("  outputFolder  Folder where corrected DICOM slices will be written");
            Console.WriteLine();
            Console.WriteLine("Example:");
            Console.WriteLine("  DicomTiltCorrector C:\\scans\\tilted C:\\scans\\corrected");
        }
    }
}
