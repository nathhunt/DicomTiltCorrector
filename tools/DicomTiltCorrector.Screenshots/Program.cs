// Takes the README's screenshots: synthetic tilted series in several positions, the real app opened
// on them (its own settings file beside this tool), then the list, a finished run with one series'
// details open, and the Settings window, each saved as a PNG at 1.5× scale.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DicomTiltCorrector.App;
using DicomTiltCorrector.Core.Correction;
using DicomTiltCorrector.Core.Files;
using DicomTiltCorrector.Tests.Support;
using FellowOakDicom;

namespace DicomTiltCorrector.Screenshots
{
    static class Program
    {
        const double Scale = 1.5;
        static string _outDir;
        static int _exitCode = 1;

        [STAThread]
        static int Main(string[] args)
        {
            _outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "screenshots");
            Directory.CreateDirectory(_outDir);
            string work = Path.Combine(Path.GetTempPath(), "dtc-screenshots");
            if (Directory.Exists(work)) Directory.Delete(work, true);
            string input = Path.Combine(work, "CT"), output = Path.Combine(work, "Corrected");
            WriteDemoSeries(input);

            // the app's settings: beside this tool, as they would be beside the app
            var settings = new CorrectorSettings { InputFolder = input, OutputFolder = output, IncludeSubfolders = true, ShowSkipped = true };
            settings.Targets.Set(PatientOrientation.FFS, PatientOrientation.HFS);
            string error = settings.Save();
            if (error != null) { Console.Error.WriteLine(error); return 1; }

            var app = new App.App();
            app.InitializeComponent();
            var timeout = new DispatcherTimer(TimeSpan.FromMinutes(5), DispatcherPriority.Send, (s, e) =>
            {
                Console.Error.WriteLine("Timed out.");
                Environment.Exit(2);
            }, app.Dispatcher);
            timeout.Start();
            app.Dispatcher.BeginInvoke(new Action(async () =>
            {
                try { await Drive(app); _exitCode = 0; }
                catch (Exception ex) { Console.Error.WriteLine("Failed: " + ex); }
                finally { app.Shutdown(); }
            }));
            app.Run();
            return _exitCode;
        }

        static async Task Drive(Application app)
        {
            // the app's own start-up shows the main window and its view model
            await WaitFor(() => app.MainWindow?.DataContext is MainViewModel, "the main window");
            var window = app.MainWindow;
            var vm = (MainViewModel)window.DataContext;
            // without a resizable frame a window can be larger than the build machine's screen
            window.WindowStyle = WindowStyle.None;
            window.ResizeMode = ResizeMode.NoResize;
            window.Left = 0; window.Top = 0; window.Width = 1180; window.Height = 860;
            vm.Message = "";
            await WaitFor(() => !vm.IsSearching && vm.Rows.Count >= 5, "the series list");

            await Save(window, "main.png");

            await vm.CorrectCommand.ExecuteAsync(null);
            await WaitFor(() => vm.IsDone, "the correction");
            var list = (DataGrid)window.FindName("List");
            SeriesRow ffs = vm.Rows.First(r => r.Source == "FFS");
            list.SelectedItem = ffs;
            list.ScrollIntoView(ffs);
            await Save(window, "finished.png");

            var svm = new SettingsViewModel(CorrectorSettings.Load(out _));
            svm.Lock.Unlocked = true;
            var settingsWindow = new SettingsWindow { DataContext = svm, Left = 0, Top = 0, ShowInTaskbar = true };
            settingsWindow.Show();
            await Save(settingsWindow, "settings.png");
            settingsWindow.Close();
        }

        static async Task WaitFor(Func<bool> condition, string what)
        {
            for (int i = 0; i < 1200 && !condition(); i++) await Task.Delay(100);
            if (!condition()) throw new TimeoutException("Waited too long for " + what + ".");
        }

        /// <summary>Saves the window's client area (with its background) as a PNG.</summary>
        static async Task Save(Window window, string name)
        {
            window.UpdateLayout();
            await Task.Delay(500);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var root = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
            double w = root.ActualWidth, h = root.ActualHeight;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(window.Background ?? Brushes.White, null, new Rect(0, 0, w, h));
                dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, w, h));
            }
            var bitmap = new RenderTargetBitmap((int)Math.Round(w * Scale), (int)Math.Round(h * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            string path = Path.Combine(_outDir, name);
            using (var f = File.Create(path)) png.Save(f);
            Console.WriteLine($"Saved {path} ({w:0} × {h:0})");
        }

        // ── The demo series: one of each case the list shows ──────────────────────
        static void WriteDemoSeries(string root)
        {
            var common = new SyntheticCt.Options { Slices = 90, Pixels = 128, PixelSpacing = 2.0, Shuffle = false };
            Write(Path.Combine(root, "DEMO001"), common with
            {
                PatientId = "DEMO001", PatientName = "SMITH^JANE", SeriesUid = "1.2.826.0.1.3680043.2.1125.9.1",
                SeriesNumber = 3, SeriesDescription = "Head 2.5mm", Position = PatientOrientation.HFS, TiltDegrees = 12,
            });
            Write(Path.Combine(root, "DEMO001"), common with
            {
                PatientId = "DEMO001", PatientName = "SMITH^JANE", SeriesUid = "1.2.826.0.1.3680043.2.1125.9.2",
                SeriesNumber = 5, SeriesDescription = "Head axial", Position = PatientOrientation.HFS, TiltDegrees = 0, Slices = 40,
            });
            Write(Path.Combine(root, "DEMO002"), common with
            {
                PatientId = "DEMO002", PatientName = "BROWN^ALEX", SeriesUid = "1.2.826.0.1.3680043.2.1125.9.3",
                SeriesNumber = 4, SeriesDescription = "Brain 2mm", Position = PatientOrientation.FFS, TiltDegrees = 15, TableStep = 2, SliceThickness = 2,
            });
            Write(Path.Combine(root, "DEMO003"), common with
            {
                PatientId = "DEMO003", PatientName = "TAYLOR^SAM", SeriesUid = "1.2.826.0.1.3680043.2.1125.9.4",
                SeriesNumber = 2, SeriesDescription = "Head prone", Position = PatientOrientation.HFP, TiltDegrees = 10,
            });
            Write(Path.Combine(root, "DEMO004"), common with
            {
                PatientId = "DEMO004", PatientName = "LEE^CHRIS", SeriesUid = "1.2.826.0.1.3680043.2.1125.9.5",
                SeriesNumber = 6, SeriesDescription = "Head decubitus", TiltDegrees = 14, Slices = 50,
            }, patientPosition: "HFDL");
        }

        static void Write(string folder, SyntheticCt.Options o, string patientPosition = null)
        {
            Directory.CreateDirectory(folder);
            int i = 0;
            foreach (DicomDataset ds in SyntheticCt.Make(o))
            {
                if (patientPosition != null) ds.AddOrUpdate(DicomTag.PatientPosition, patientPosition);
                new DicomFile(ds).Save(Path.Combine(folder, $"S{o.SeriesNumber}_{++i:000}.dcm"));
            }
        }
    }
}
