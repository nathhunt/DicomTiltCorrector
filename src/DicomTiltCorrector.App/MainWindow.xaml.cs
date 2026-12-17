using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using DicomTiltCorrector.Core.Logging;

namespace DicomTiltCorrector.App
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            DataContextChanged += (s, e) =>
            {
                if (e.OldValue is MainViewModel old) { old.Finished -= OnFinished; old.CurrentRowChanged -= OnCurrentRow; }
                if (e.NewValue is MainViewModel vm) { vm.Finished += OnFinished; vm.CurrentRowChanged += OnCurrentRow; }
            };
        }

        // keep the series being corrected in view
        void OnCurrentRow(object sender, SeriesRow row)
        {
            try { List.ScrollIntoView(row); }
            catch (Exception ex) { AppLog.Warn("Couldn't scroll the list to the series being corrected", ex); }
        }

        // finished: flash the taskbar button if the window isn't in front
        void OnFinished(object sender, EventArgs e)
        {
            if (IsActive) return;
            try
            {
                var info = new FLASHWINFO
                {
                    cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
                    hwnd = new WindowInteropHelper(this).Handle,
                    dwFlags = FLASHW_ALL | FLASHW_TIMERNOFG,
                    uCount = 3,
                };
                FlashWindowEx(ref info);
            }
            catch (Exception ex) { AppLog.Warn("Couldn't flash the taskbar button", ex); }
        }

        const uint FLASHW_ALL = 3, FLASHW_TIMERNOFG = 12;

        [StructLayout(LayoutKind.Sequential)]
        struct FLASHWINFO { public uint cbSize; public IntPtr hwnd; public uint dwFlags; public uint uCount; public uint dwTimeout; }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool FlashWindowEx(ref FLASHWINFO pwfi);

        // A folder dropped on the window becomes the input folder (a file dropped: its folder).
        void Window_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        void Window_Drop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            if (!(DataContext is MainViewModel vm) || vm.IsBusy) return;
            if (!(e.Data.GetData(DataFormats.FileDrop) is string[] dropped) || dropped.Length == 0) return;
            try
            {
                string folder = dropped.FirstOrDefault(Directory.Exists) ?? dropped.Where(File.Exists).Select(Path.GetDirectoryName).FirstOrDefault();
                if (folder != null) vm.InputFolder = folder;
            }
            catch (Exception ex)
            {
                AppLog.Error("The dropped folder could not be used: " + ex.Message, ex, "Dropped", string.Join("; ", dropped));
            }
        }
    }
}
