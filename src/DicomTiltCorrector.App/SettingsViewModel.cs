// SettingsViewModel.cs - the default folders and the position each patient position is resampled
// into, saved in DicomTiltCorrector.settings.json beside the app (shared with the command-line tool).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DicomTiltCorrector.App.Shared;
using DicomTiltCorrector.Core.Correction;
using DicomTiltCorrector.Core.Files;
using DicomTiltCorrector.Core.Logging;

namespace DicomTiltCorrector.App
{
    public partial class SettingsViewModel : ObservableObject
    {
        public CorrectorSettings Settings { get; }

        [ObservableProperty] private string _inputFolder;
        [ObservableProperty] private string _outputFolder;
        [ObservableProperty] private bool _includeSubfolders;
        [ObservableProperty] private bool _overwrite;
        [ObservableProperty] private bool _deleteOriginals;
        public IReadOnlyList<KeyValuePair<bool, string>> OriginalsChoices { get; } = new[]
        {
            new KeyValuePair<bool, string>(false, "Keep the originals"),
            new KeyValuePair<bool, string>(true, "Delete the originals"),
        };
        [ObservableProperty] private bool _showSkipped;

        public IReadOnlyList<TargetChoice> SupineChoices { get; } = TargetChoice.For(PatientOrientation.HFS);
        public IReadOnlyList<TargetChoice> ProneChoices { get; } = TargetChoice.For(PatientOrientation.HFP);
        [ObservableProperty] private PatientOrientation _hfsTarget;
        [ObservableProperty] private PatientOrientation _ffsTarget;
        [ObservableProperty] private PatientOrientation _hfpTarget;
        [ObservableProperty] private PatientOrientation _ffpTarget;

        [ObservableProperty] private string _logFolder;
        [ObservableProperty] private int _logRetentionDays;
        public IReadOnlyList<KeyValuePair<int, string>> RetentionChoices { get { return AppLog.RetentionChoices; } }
        [ObservableProperty] private int _debugChoice;
        public IReadOnlyList<KeyValuePair<int, string>> DebugChoices { get; }
        public string DebugNow { get { return AppLog.DebugEnabled ? "Debug logging is on now." : ""; } }
        public string LogWhere { get { return AppLog.WhereText; } }
        public string DefaultLogFolder { get { return AppLog.DefaultFolder; } }

        public string FilePath { get { return CorrectorSettings.FilePath; } }

        /// <summary>Every setting here applies to everyone using this copy of the app: locked until Unlock is pressed.</summary>
        public SystemSettingsLock Lock { get; } = new SystemSettingsLock("the tilt corrector's settings");

        public SettingsViewModel(CorrectorSettings settings)
        {
            Settings = settings;
            _inputFolder = settings.InputFolder ?? "";
            _outputFolder = settings.OutputFolder ?? "";
            _includeSubfolders = settings.IncludeSubfolders;
            _overwrite = settings.Overwrite;
            _deleteOriginals = settings.DeleteOriginals;
            _showSkipped = settings.ShowSkipped;
            _hfsTarget = settings.Targets.Hfs;
            _ffsTarget = settings.Targets.Ffs;
            _hfpTarget = settings.Targets.Hfp;
            _ffpTarget = settings.Targets.Ffp;
            _logFolder = settings.LogFolder ?? "";
            _logRetentionDays = AppLog.RetentionChoices.Any(c => c.Key == settings.LogRetentionDays) ? settings.LogRetentionDays : AppLog.DefaultRetentionDays;
            int selected;
            DebugChoices = AppLog.DebugChoicesFor(settings.DebugLoggingUntil, DateTime.Now, out selected);
            _debugChoice = selected;
        }

        [RelayCommand]
        void BrowseInput()
        {
            string p = Dialogs.PickFolder("Default folder with the CT series", InputFolder);
            if (p != null) InputFolder = p;
        }

        [RelayCommand]
        void BrowseOutput()
        {
            string p = Dialogs.PickFolder("Default folder for the corrected series", OutputFolder);
            if (p != null) OutputFolder = p;
        }

        [RelayCommand]
        void BrowseLogFolder()
        {
            string p = Dialogs.PickFolder("Folder for the logs (empty = the Logs folder beside the app)", AppLog.Resolve(LogFolder));
            if (p != null) LogFolder = p;
        }

        [RelayCommand] void OpenLogFolder() { Dialogs.OpenFolder(AppLog.Folder ?? AppLog.Resolve(LogFolder)); }

        [RelayCommand]
        void SamePositions()
        {
            HfsTarget = PatientOrientation.HFS;
            FfsTarget = PatientOrientation.FFS;
            HfpTarget = PatientOrientation.HFP;
            FfpTarget = PatientOrientation.FFP;
        }

        /// <summary>Checks and saves; returns false (after a message) when it can't.</summary>
        public bool Save()
        {
            if (!Lock.Unlocked) return false;
            string input = (InputFolder ?? "").Trim().Trim('"'), output = (OutputFolder ?? "").Trim().Trim('"');
            if (input.Length > 0 && output.Length > 0 &&
                string.Equals(Path.GetFullPath(input).TrimEnd('\\', '/'), Path.GetFullPath(output).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            {
                Dialogs.Warn("The output folder must not be the input folder.");
                return false;
            }
            if (input.Length > 0 && !Directory.Exists(input) &&
                !Dialogs.Confirm("The input folder was not found:\n" + input + "\n\nSave it anyway?")) return false;

            var targets = new OrientationTargets();
            try
            {
                targets.Set(PatientOrientation.HFS, HfsTarget);
                targets.Set(PatientOrientation.FFS, FfsTarget);
                targets.Set(PatientOrientation.HFP, HfpTarget);
                targets.Set(PatientOrientation.FFP, FfpTarget);
            }
            catch (InvalidOperationException ex) { Dialogs.Warn(ex.Message); return false; }

            Settings.InputFolder = input;
            Settings.OutputFolder = output;
            Settings.IncludeSubfolders = IncludeSubfolders;
            Settings.Overwrite = Overwrite;
            Settings.DeleteOriginals = DeleteOriginals;
            Settings.ShowSkipped = ShowSkipped;
            Settings.Targets = targets;
            bool logChanged = !string.Equals((Settings.LogFolder ?? "").Trim(), (LogFolder ?? "").Trim(), StringComparison.OrdinalIgnoreCase)
                              || Settings.LogRetentionDays != LogRetentionDays;
            Settings.LogFolder = (LogFolder ?? "").Trim().Trim('"');
            Settings.LogRetentionDays = LogRetentionDays;
            DateTime? oldDebug = Settings.DebugLoggingUntil;
            Settings.DebugLoggingUntil = AppLog.DebugUntilFor(DebugChoice, DateTime.Now, oldDebug);
            string error = Settings.Save();
            if (error != null) { Settings.DebugLoggingUntil = oldDebug; Dialogs.Warn(error); return false; }
            if (logChanged) AppLog.Reconfigure(Settings.LogFolder, Settings.LogRetentionDays);
            if (Settings.DebugLoggingUntil != oldDebug) AppLog.ConfigureDebug(Settings.DebugLoggingUntil, App.DebugForRun, CorrectorSettings.FilePath);
            AppLog.Info("Settings saved to " + CorrectorSettings.FilePath + Environment.NewLine + File.ReadAllText(CorrectorSettings.FilePath));
            return true;
        }
    }
}
