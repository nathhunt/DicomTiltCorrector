// MainViewModel.cs - the one window: where the series come from (a folder), where the corrected
// series go, which position each patient position is resampled into, the list of the series found,
// and Correct. The scan is Core.Files.SeriesScanner; each correction is Core.Files.SeriesCorrector.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DicomTiltCorrector.App.Shared;
using DicomTiltCorrector.Core.Correction;
using DicomTiltCorrector.Core.Files;
using DicomTiltCorrector.Core.Logging;

namespace DicomTiltCorrector.App
{
    public partial class MainViewModel : ObservableObject
    {
        CorrectorSettings _settings;

        // ---- where from / where to ----
        [ObservableProperty] private string _inputFolder = "";
        [ObservableProperty] private bool _includeSubfolders;
        [ObservableProperty] private string _outputFolder = "";
        [ObservableProperty] private bool _overwrite;
        /// <summary>Delete each series' original files once it is corrected (default: keep).</summary>
        [ObservableProperty] private bool _deleteOriginals;
        public IReadOnlyList<KeyValuePair<bool, string>> OriginalsChoices { get; } = new[]
        {
            new KeyValuePair<bool, string>(false, "Keep the originals"),
            new KeyValuePair<bool, string>(true, "Delete the originals"),
        };
        [ObservableProperty] private bool _showSkipped = true;

        // ---- the position each patient position is resampled into (this session; defaults in Settings) ----
        public IReadOnlyList<TargetChoice> SupineChoices { get; } = TargetChoice.For(PatientOrientation.HFS);
        public IReadOnlyList<TargetChoice> ProneChoices { get; } = TargetChoice.For(PatientOrientation.HFP);
        [ObservableProperty] private PatientOrientation _hfsTarget = PatientOrientation.HFS;
        [ObservableProperty] private PatientOrientation _ffsTarget = PatientOrientation.FFS;
        [ObservableProperty] private PatientOrientation _hfpTarget = PatientOrientation.HFP;
        [ObservableProperty] private PatientOrientation _ffpTarget = PatientOrientation.FFP;
        public bool TargetsAreDefault
        {
            get
            {
                var d = _settings.Targets;
                return HfsTarget == d.Hfs && FfsTarget == d.Ffs && HfpTarget == d.Hfp && FfpTarget == d.Ffp;
            }
        }
        /// <summary>"FFS → HFS" etc. for each position that changes; "Each series keeps its position" when none does.</summary>
        public string TargetsSummary
        {
            get
            {
                var t = CurrentTargets();
                var changes = PatientOrientations.All.Where(p => t.For(p) != p).Select(p => p + " → " + t.For(p)).ToList();
                return changes.Count == 0 ? "" : "Changes position: " + string.Join(", ", changes);
            }
        }

        OrientationTargets CurrentTargets()
        {
            return new OrientationTargets { Hfs = HfsTarget, Ffs = FfsTarget, Hfp = HfpTarget, Ffp = FfpTarget };
        }

        // ---- the list ----
        public ObservableCollection<SeriesRow> Rows { get; } = new ObservableCollection<SeriesRow>();
        List<SeriesRow> _all = new List<SeriesRow>();
        [ObservableProperty] private string _listSummary = "";
        [ObservableProperty] private bool _isSearching;
        /// <summary>The list fills the window (From / To / positions hidden).</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ShowFromTo), nameof(ShowFolded), nameof(ExpandText), nameof(ExpandIcon))]
        private bool _listExpanded;
        public string ExpandText { get { return ListExpanded ? "Show the folders" : "Expand the list"; } }
        public string ExpandIcon { get { return ListExpanded ? "\uE73F" : "\uE740"; } }   // back to window / full screen

        [ObservableProperty] private string _message = "";

        // ---- correcting ----
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ShowPanel), nameof(TaskbarState), nameof(TaskbarValue), nameof(ShowFromTo), nameof(ShowFolded), nameof(Title))]
        private bool _isBusy;
        [ObservableProperty] private double _progress;
        [ObservableProperty] private string _result = "";
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ShowPanel), nameof(TaskbarState), nameof(TaskbarValue), nameof(ShowFromTo), nameof(ShowFolded), nameof(ShowRetry), nameof(ShowCorrect))]
        private bool _isDone;
        [ObservableProperty] private string _panelTitle = "";
        [ObservableProperty] private string _panelDetail = "";
        [ObservableProperty] private string _panelTooltip = "";
        /// <summary>"running", "ok", "failed" or "cancelled": the panel's colour and icon.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(PanelIcon), nameof(TaskbarState))]
        private string _panelKind = "running";
        public string PanelIcon { get { return PanelKind == "ok" ? "\uE73E" : PanelKind == "failed" ? "\uE7BA" : "\uE711"; } }   // check, warning, cross
        public bool ShowPanel { get { return IsBusy || IsDone; } }
        public bool ShowFromTo { get { return !ListExpanded && !ShowPanel; } }
        public bool ShowFolded { get { return !ListExpanded && ShowPanel; } }
        [ObservableProperty] private string _fromSummary = "";
        [ObservableProperty] private string _toSummary = "";
        [ObservableProperty] private GridLength _barDone = new GridLength(0, GridUnitType.Star);
        [ObservableProperty] private GridLength _barFailed = new GridLength(0, GridUnitType.Star);
        [ObservableProperty] private GridLength _barLeft = new GridLength(1, GridUnitType.Star);
        [ObservableProperty] private bool _isCancelling;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ShowFailedText))]
        private bool _failedOnly;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ShowFailedText), nameof(HasFailed), nameof(ShowRetry), nameof(ShowCorrect), nameof(RetryFailedText))]
        private int _failedCount;
        public bool HasFailed { get { return FailedCount > 0; } }
        public bool ShowRetry { get { return IsDone && FailedCount > 0; } }
        public bool ShowCorrect { get { return !ShowRetry; } }
        public string RetryFailedText { get { return "↻ Retry " + FailedCount + " failed"; } }
        public string ShowFailedText { get { return FailedOnly ? "Show all" : "Show failed (" + FailedCount + ")"; } }

        /// <summary>Raised when a correction run ends (the window flashes in the taskbar if it isn't in front).</summary>
        public event EventHandler Finished;
        /// <summary>Raised when the row being corrected changes (the window scrolls it into view).</summary>
        public event EventHandler<SeriesRow> CurrentRowChanged;
        HashSet<SeriesRow> _failedRows = new HashSet<SeriesRow>();
        List<SeriesRow> _batch = new List<SeriesRow>();
        string _batchOutput = "";
        bool _batchOverwrite;
        bool _batchDeleteOriginals;
        CancellationTokenSource _runCts;
        int _doneCount, _totalCount;

        string BaseTitle { get; } = "DICOM Tilt Corrector " + AppVersion.Version;
        public string Title { get { return IsBusy && _totalCount > 0 ? "Correcting " + Math.Min(_doneCount + 1, _totalCount) + "/" + _totalCount + " – " + BaseTitle : BaseTitle; } }

        public System.Windows.Shell.TaskbarItemProgressState TaskbarState
        {
            get
            {
                if (IsBusy) return System.Windows.Shell.TaskbarItemProgressState.Normal;
                if (IsDone && PanelKind == "failed") return System.Windows.Shell.TaskbarItemProgressState.Error;
                return System.Windows.Shell.TaskbarItemProgressState.None;
            }
        }
        public double TaskbarValue { get { return IsBusy ? Progress / 100.0 : 1.0; } }
        partial void OnProgressChanged(double value) { OnPropertyChanged(nameof(TaskbarValue)); }

        public string EnvironmentText { get { return AppVersion.EnvironmentText; } }

        public string FixedOptions { get; } =
            "Resamples tilted CT series to axial slices, as new series. The originals are not changed.";
        public string FixedOptionsDetail { get; } =
            "Linear interpolation; slice spacing = Slice Thickness. Each new series: series number + 1000, description + \"-Rsmpld\".";

        public int ToCorrect { get { return _all.Count(r => r.Include && r.CanCorrect); } }
        public int SkippedCount { get { return _all.Count(r => !r.CanCorrect && r.Outcome == RowOutcome.None); } }
        public string CorrectText { get { int n = ToCorrect; return n == 1 ? "Correct 1 series" : "Correct " + n + " series"; } }
        public string ShowSkippedText { get { return "Show skipped series (" + SkippedCount + ")"; } }
        public bool InputIsDefault { get { return SamePath(InputFolder, _settings.InputFolder); } }
        public bool OutputIsDefault { get { return SamePath(OutputFolder, _settings.OutputFolder); } }

        CancellationTokenSource _searchCts;
        int _searchVersion;
        bool _applying;

        public MainViewModel(string[] args = null)
        {
            string error;
            _settings = CorrectorSettings.Load(out error);
            ApplySettings();
            // a folder given on the command line (e.g. dropped on the exe) is the input folder for this session
            string folderArg = (args ?? Array.Empty<string>()).FirstOrDefault(a => !a.StartsWith("-", StringComparison.Ordinal) && Directory.Exists(a));
            if (folderArg != null) { _applying = true; InputFolder = folderArg; _applying = false; }
            if (error != null) Message = error;
            else if (string.IsNullOrWhiteSpace(_settings.InputFolder) || string.IsNullOrWhiteSpace(_settings.OutputFolder))
                Message = "Set the default folders in Settings.";
            Refresh();
        }

        void ApplySettings()
        {
            _applying = true;
            try
            {
                InputFolder = _settings.InputFolder ?? "";
                OutputFolder = _settings.OutputFolder ?? "";
                IncludeSubfolders = _settings.IncludeSubfolders;
                Overwrite = _settings.Overwrite;
                DeleteOriginals = _settings.DeleteOriginals;
                ShowSkipped = _settings.ShowSkipped;
                HfsTarget = _settings.Targets.Hfs;
                FfsTarget = _settings.Targets.Ffs;
                HfpTarget = _settings.Targets.Hfp;
                FfpTarget = _settings.Targets.Ffp;
            }
            finally { _applying = false; }
            OnPropertyChanged(nameof(InputIsDefault));
            OnPropertyChanged(nameof(OutputIsDefault));
            TargetsChanged();
        }

        static bool SamePath(string a, string b)
        {
            a = (a ?? "").Trim().Trim('"').TrimEnd('\\', '/');
            b = (b ?? "").Trim().Trim('"').TrimEnd('\\', '/');
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        partial void OnInputFolderChanged(string value) { OnPropertyChanged(nameof(InputIsDefault)); if (!_applying) Refresh(); }
        partial void OnIncludeSubfoldersChanged(bool value) { if (!_applying) Refresh(); }
        partial void OnOutputFolderChanged(string value) { OnPropertyChanged(nameof(OutputIsDefault)); if (!_applying) Refresh(); }
        partial void OnOverwriteChanged(bool value) { if (!_applying) Refresh(); }
        partial void OnShowSkippedChanged(bool value) { FillRows(); }
        partial void OnHfsTargetChanged(PatientOrientation value) { TargetsChanged(); }
        partial void OnFfsTargetChanged(PatientOrientation value) { TargetsChanged(); }
        partial void OnHfpTargetChanged(PatientOrientation value) { TargetsChanged(); }
        partial void OnFfpTargetChanged(PatientOrientation value) { TargetsChanged(); }

        void TargetsChanged()
        {
            OnPropertyChanged(nameof(TargetsAreDefault));
            OnPropertyChanged(nameof(TargetsSummary));
            if (_applying) return;
            var t = CurrentTargets();
            foreach (SeriesRow r in _all) r.ApplyDefaultTarget(t);
            if (!IsBusy) ClearResult();
        }

        [RelayCommand] void DefaultTargets()
        {
            HfsTarget = _settings.Targets.Hfs;
            FfsTarget = _settings.Targets.Ffs;
            HfpTarget = _settings.Targets.Hfp;
            FfpTarget = _settings.Targets.Ffp;
        }

        // =========================================================================================
        // The list
        // =========================================================================================

        /// <summary>Scans the input folder again (in the background; a newer request replaces an older one).</summary>
        async void Refresh()
        {
            if (IsBusy) return;
            _searchCts?.Cancel();
            var cts = _searchCts = new CancellationTokenSource();
            int version = ++_searchVersion;
            ClearResult();
            string input = (InputFolder ?? "").Trim().Trim('"'), output = (OutputFolder ?? "").Trim().Trim('"');
            bool subfolders = IncludeSubfolders, overwrite = Overwrite;

            ScanResult scan = null;
            string problem = null;
            if (input.Length == 0) problem = "Choose an input folder.";
            else if (!Directory.Exists(input)) problem = "The input folder was not found: " + input;
            else if (output.Length > 0 && SamePath(Full(input), Full(output))) problem = "The output folder must not be the input folder.";
            AppLog.Debug("Listing the series", "Input", input, "Include subfolders", subfolders, "Output folder", output, "Replace", overwrite, "Problem", problem ?? "(none)");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            if (problem == null)
            {
                IsSearching = true;
                ListSummary = "Looking for series in " + input + "…";
                var progress = new Progress<string>(m => { if (version == _searchVersion && IsSearching) ListSummary = m; });
                try
                {
                    scan = await Task.Run(() => SeriesScanner.Scan(input, subfolders, output.Length > 0 ? output : null, progress, cts.Token), cts.Token);
                }
                catch (OperationCanceledException) { return; }
                catch (Exception ex)
                {
                    problem = "The input folder could not be read: " + ex.Message;
                    AppLog.Error("Finding the series failed: " + ex.Message, ex, "Input", input, "Include subfolders", subfolders);
                }
                finally { if (version == _searchVersion) IsSearching = false; }
            }
            if (version != _searchVersion) return;   // a newer scan has started
            AppLog.Debug("Listed " + (scan?.Series.Count ?? 0) + " series in " + clock.ElapsedMilliseconds + " ms");

            var targets = CurrentTargets();
            _all = (scan?.Series ?? new List<SeriesEntry>())
                .OrderBy(s => s.PatientId, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.StudyDate).ThenBy(s => s.SeriesNumber)
                .Select(s => new SeriesRow(s, targets, overwrite)).ToList();
            foreach (SeriesRow r in _all)
                r.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName == nameof(SeriesRow.Include)) { Counts(); if (!IsBusy) ClearResult(); }
                };
            FillRows();

            if (problem != null) ListSummary = problem;
            else if (_all.Count == 0)
                ListSummary = "No CT series found" + (scan.FilesExamined == 0 ? (subfolders ? " (the folder is empty)" : " (try Include subfolders)") : " in " + scan.FilesExamined + " files");
            else
            {
                int correct = _all.Count(r => r.CanCorrect), noTilt = _all.Count(r => r.Entry.State == SeriesState.NoTilt),
                    before = _all.Count(r => r.Entry.State == SeriesState.OutputExists && !r.CanCorrect),
                    cannot = _all.Count(r => r.Entry.State == SeriesState.CannotCorrect);
                var parts = new List<string> { correct + " to correct" };
                if (noTilt > 0) parts.Add(noTilt + " without tilt");
                if (before > 0) parts.Add(before + " corrected before");
                if (cannot > 0) parts.Add(cannot + " can't be corrected");
                if (scan.NonImage + scan.NotDicom > 0) parts.Add(scan.NonImage + scan.NotDicom + " other files ignored");
                ListSummary = _all.Count + " series: " + string.Join(" · ", parts);
            }
            Counts();
        }

        static string Full(string path)
        {
            try { return Path.GetFullPath(path); } catch { return path; }
        }

        void FillRows()
        {
            Rows.Clear();
            if (FailedOnly) { foreach (SeriesRow r in _all.Where(_failedRows.Contains)) Rows.Add(r); }
            else foreach (SeriesRow r in _all.Where(r => ShowSkipped || r.CanCorrect || r.Outcome != RowOutcome.None)) Rows.Add(r);
            OnPropertyChanged(nameof(ShowSkippedText));
        }

        void Counts()
        {
            OnPropertyChanged(nameof(ToCorrect));
            OnPropertyChanged(nameof(SkippedCount));
            OnPropertyChanged(nameof(CorrectText));
            OnPropertyChanged(nameof(ShowSkippedText));
            CorrectCommand.NotifyCanExecuteChanged();
        }

        [RelayCommand] void SelectAll() { foreach (SeriesRow r in _all.Where(r => r.CanCorrect)) r.Include = true; }
        [RelayCommand] void SelectNone() { foreach (SeriesRow r in _all) r.Include = false; }
        [RelayCommand] void RefreshList() { Refresh(); }
        [RelayCommand] void ToggleListExpanded() { ListExpanded = !ListExpanded; }
        [RelayCommand] void CollapseList() { ListExpanded = false; }

        // =========================================================================================
        // Folders
        // =========================================================================================

        [RelayCommand]
        void BrowseInput()
        {
            string p = Dialogs.PickFolder("Folder with the CT series (this session; the default is in Settings)", InputFolder);
            if (p != null) InputFolder = p;
        }

        [RelayCommand]
        void BrowseOutput()
        {
            string p = Dialogs.PickFolder("Folder for the corrected series (this session; the default is in Settings)", OutputFolder);
            if (p != null) OutputFolder = p;
        }

        [RelayCommand] void DefaultInput() { InputFolder = _settings.InputFolder ?? ""; }
        [RelayCommand] void DefaultOutput() { OutputFolder = _settings.OutputFolder ?? ""; }
        [RelayCommand] void OpenOutput() { Dialogs.OpenFolder((OutputFolder ?? "").Trim().Trim('"')); }
        [RelayCommand] void OpenRowOutput(SeriesRow row) { if (row?.HasOutput == true) Dialogs.OpenFolder(row.OutputFolder); }

        [RelayCommand]
        void ShowSettings()
        {
            var vm = new SettingsViewModel(_settings.Copy());
            if (Dialogs.ShowDialog(new SettingsWindow { DataContext = vm }) != true) return;
            _settings = vm.Settings;
            ApplySettings();
            foreach (SeriesRow r in _all) r.ApplyDefaultTarget(CurrentTargets());
            Message = "";
            Refresh();
        }

        [RelayCommand] void DismissMessage() { Message = ""; }

        // =========================================================================================
        // Correct
        // =========================================================================================

        bool CanCorrect() { return !IsBusy && ToCorrect > 0; }

        [RelayCommand(CanExecute = nameof(CanCorrect))]
        async Task Correct()
        {
            string output = (OutputFolder ?? "").Trim().Trim('"');
            if (output.Length == 0) { Dialogs.Warn("Choose the output folder first (the default is set in Settings)."); return; }
            try { Directory.CreateDirectory(output); }
            catch (Exception ex)
            {
                AppLog.Error("The output folder can't be used, nothing corrected: " + ex.Message, ex, "Output folder", output);
                Dialogs.Warn("The output folder can't be used: " + ex.Message + "\n\nThe details are in the log: " + AppLog.FilePath);
                return;
            }

            var todo = _all.Where(r => r.Include && r.CanCorrect).ToList();
            if (DeleteOriginals && !Dialogs.Confirm(
                    "Delete the original files?\n\n" +
                    "Each series' original files will be deleted from the input folder once its corrected series is written. " +
                    "Series that fail or are skipped keep their originals. This can't be undone.\n\n" +
                    "Correct " + todo.Count + " series and delete their originals?"))
                return;
            ClearResult();
            FromSummary = (InputFolder ?? "").Trim().Trim('"') + (IncludeSubfolders ? " (with subfolders)" : "") + (DeleteOriginals ? " · originals deleted" : "");
            ToSummary = output;
            _batch = todo;
            _batchOutput = output;
            _batchOverwrite = Overwrite;
            _batchDeleteOriginals = DeleteOriginals;
            foreach (SeriesRow r in _all) { r.Outcome = RowOutcome.None; r.OnRetry = false; }
            AppLog.Info("Correct " + todo.Count + " series" +
                        Environment.NewLine + "from " + FromSummary +
                        Environment.NewLine + "to " + output + (_batchOverwrite ? " (replacing series corrected before)" : "") +
                        (_batchDeleteOriginals ? Environment.NewLine + "The originals of each corrected series are deleted" : "") +
                        Environment.NewLine + "Positions: " + string.Join(", ", PatientOrientations.All.Select(p => p + " -> " + CurrentTargets().For(p))),
                        todo.Select(r => "  " + r.Entry + ": " + r.Source + " -> " + r.Target + (r.TargetChosenHere ? " (chosen for this series)" : "")));
            await RunBatch(todo, retry: false);
        }

        bool CanRetry() { return !IsBusy && ShowRetry; }

        [RelayCommand(CanExecute = nameof(CanRetry))]
        async Task RetryFailed()
        {
            var todo = _batch.Where(r => r.Failed).ToList();
            if (todo.Count == 0) return;
            AppLog.Info("Retry " + todo.Count + " failed series", todo.Select(r => "  " + r.Entry));
            await RunBatch(todo, retry: true);
        }

        [RelayCommand]
        async Task RetryRow(SeriesRow row)
        {
            if (row == null || !row.Failed || IsBusy) return;
            if (!_batch.Contains(row)) _batch.Add(row);
            AppLog.Info("Retry the failed series " + row.Entry);
            await RunBatch(new List<SeriesRow> { row }, retry: true);
        }

        /// <summary>Copies a row's details (e.g. for an email to IT).</summary>
        [RelayCommand]
        void CopyDetail(SeriesRow row)
        {
            if (row == null) return;
            string text = row.Patient + " · " + row.Series + ": " + row.Status +
                          (row.HasDetail ? Environment.NewLine + row.Detail : "") +
                          (row.HasSteps ? Environment.NewLine + Environment.NewLine + row.Steps : "");
            try { Clipboard.SetText(text); }
            catch (Exception ex) { AppLog.Warn("Couldn't copy to the clipboard", ex); }
        }

        async Task RunBatch(List<SeriesRow> todo, bool retry)
        {
            IsDone = false;
            if (FailedOnly) { FailedOnly = false; FillRows(); }
            IsCancelling = false;
            var cts = _runCts = new CancellationTokenSource();
            _doneCount = 0;
            _totalCount = todo.Count;
            foreach (SeriesRow r in todo) { r.Status = "Waiting"; r.StatusKind = "neutral"; r.Detail = ""; r.Outcome = RowOutcome.None; r.ClearSteps(); }
            int ok = 0, failed = 0, skipped = 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Progress = 0;
            ShowRunning(null, ok, failed, skipped);
            IsBusy = true;
            CorrectCommand.NotifyCanExecuteChanged();
            RetryFailedCommand.NotifyCanExecuteChanged();
            var logLines = new List<string>();
            int cancelledAt = -1;
            for (int i = 0; i < todo.Count; i++)
            {
                if (cts.IsCancellationRequested) { cancelledAt = i; break; }
                SeriesRow row = todo[i];
                row.Status = "Correcting…";
                row.StatusKind = "running";
                row.IsCurrent = true;
                CurrentRowChanged?.Invoke(this, row);
                ShowRunning(row, ok, failed, skipped);

                SeriesEntry entry = row.Entry;
                PatientOrientation? target = row.Target;
                var targets = CurrentTargets();
                bool overwrite = _batchOverwrite, deleteOriginals = _batchDeleteOriginals;
                var progress = new Progress<string>(m =>
                {
                    row.AddStep(m);
                    string step = m.Trim();
                    if (row.IsCurrent && step.Length > 0) row.Status = "Correcting: " + (step.Length > 70 ? step.Substring(0, 70) + "…" : step);
                });
                try
                {
                    FileCorrectionResult r = await Task.Run(() => SeriesCorrector.CorrectToFolder(entry, _batchOutput, targets, overwrite, progress, cts.Token, target, deleteOriginals));
                    if (r.Correction.SkippedNoTilt)
                    {
                        row.Outcome = RowOutcome.Skipped;
                        row.Status = "Skipped: no tilt";
                        row.StatusKind = "neutral";
                        skipped++;
                    }
                    else
                    {
                        row.Outcome = RowOutcome.Corrected;
                        row.OnRetry = retry;
                        row.OutputFolder = r.OutputFolder;
                        row.Status = "Corrected: " + r.Correction.Source + " → " + r.Correction.Target + ", " + r.FilesWritten + " slices" + (retry ? " (on retry)" : "");
                        row.StatusKind = "ok";
                        if (deleteOriginals && r.OriginalsNotDeleted.Count == 0)
                            row.Status += " · originals deleted";
                        else if (deleteOriginals)
                        {
                            row.Status += " · " + r.OriginalsNotDeleted.Count + " originals not deleted";
                            row.StatusKind = "caution";
                            row.Detail = r.OriginalsNotDeleted.Count + " original files could not be deleted (" + r.OriginalsDeleted + " were):" + Environment.NewLine +
                                         string.Join(Environment.NewLine, r.OriginalsNotDeleted.Take(10)) +
                                         (r.OriginalsNotDeleted.Count > 10 ? Environment.NewLine + "… and " + (r.OriginalsNotDeleted.Count - 10) + " more (all are in the log)" : "");
                        }
                        // done: again only with Replace on, and never once its originals are gone
                        row.CanCorrect = overwrite && !(deleteOriginals && r.OriginalsDeleted > 0);
                        ok++;
                    }
                    logLines.Add(row.Status + "  " + entry + (r.OutputFolder != null ? " -> " + r.OutputFolder : ""));
                }
                catch (OperationCanceledException)
                {
                    cancelledAt = i;
                    row.Outcome = RowOutcome.Cancelled;
                    row.Status = "Cancelled: nothing written";
                    row.StatusKind = "caution";
                    row.IsCurrent = false;
                    logLines.Add("Cancelled  " + entry);
                    break;
                }
                catch (Exception ex)
                {
                    row.Outcome = RowOutcome.Failed;
                    row.Status = "Failed: " + FirstLine(ex.Message);
                    row.StatusKind = "critical";
                    row.Detail = ex.Message;
                    failed++;
                    logLines.Add("FAILED  " + entry + ": " + ex.Message);
                    AppLog.Error("Correction of a series failed: " + ex.Message, ex, "Series", entry.ToString(), "UID", entry.SeriesInstanceUid, "Output", _batchOutput);
                }
                row.IsCurrent = false;
                _doneCount = i + 1;
                Progress = 100.0 * (i + 1) / todo.Count;
                ShowRunning(null, ok, failed, skipped);
            }
            if (cancelledAt >= 0)
                foreach (SeriesRow r in todo.Skip(cancelledAt + 1).Concat(todo.Skip(cancelledAt).Take(1).Where(r => r.Outcome == RowOutcome.None)))
                { r.Status = "Not corrected (cancelled)"; r.StatusKind = "caution"; r.Outcome = RowOutcome.Cancelled; }
            clock.Stop();

            Result = (retry ? "Retry: " : "") + (cancelledAt >= 0 ? "Cancelled: " + ok + " of " + todo.Count + " corrected" : ok + " corrected") +
                     (skipped > 0 ? ", " + skipped + " skipped" : "") + (failed > 0 ? ", " + failed + " failed" : "") + ".";
            AppLog.Info("Correction finished: " + Result + " (" + Elapsed(clock.Elapsed) + ")", logLines);
            foreach (SeriesRow r in todo) r.Include = false;   // done; a later Correct won't repeat them
            Counts();
            ShowFinished(cancelledAt >= 0, _batch.Count(r => r.Outcome == RowOutcome.Corrected), _batch.Count(r => r.Failed),
                         _batch.Count(r => r.Outcome == RowOutcome.Skipped), _batch.Count, _batchOutput, clock.Elapsed);
            _failedRows = new HashSet<SeriesRow>(_batch.Where(r => r.Failed));
            IsBusy = false;
            IsDone = true;
            CorrectCommand.NotifyCanExecuteChanged();
            RetryFailedCommand.NotifyCanExecuteChanged();
            Finished?.Invoke(this, EventArgs.Empty);
        }

        static string FirstLine(string message)
        {
            string first = (message ?? "").Split('\n')[0].Trim();
            return first.Length > 120 ? first.Substring(0, 120) + "…" : first;
        }

        void ShowRunning(SeriesRow current, int ok, int failed, int skipped)
        {
            PanelKind = "running";
            PanelTitle = "Correcting " + Math.Min(_doneCount + 1, _totalCount) + " of " + _totalCount + "…";
            PanelDetail = (IsCancelling ? "cancelling · " : "") + Math.Round(100.0 * _doneCount / Math.Max(1, _totalCount)) + " % · " +
                          ok + " corrected · " + failed + " failed" + (skipped > 0 ? " · " + skipped + " skipped" : "");
            PanelTooltip = current != null ? "Correcting " + current.Patient + " · " + current.Series : PanelTooltip;
            SetBar(ok + skipped, failed, _totalCount - _doneCount);
            OnPropertyChanged(nameof(Title));
        }

        void ShowFinished(bool cancelled, int ok, int failed, int skipped, int total, string output, TimeSpan took)
        {
            FailedCount = failed;
            string extra = (skipped > 0 ? ", " + skipped + " skipped" : "") + (failed > 0 ? ", " + failed + " failed" : "");
            if (cancelled)
            {
                PanelKind = "cancelled";
                PanelTitle = "Cancelled: " + ok + " of " + total + " corrected" + extra;
            }
            else if (failed > 0)
            {
                PanelKind = "failed";
                PanelTitle = "Finished: " + ok + " corrected" + extra;
            }
            else
            {
                PanelKind = "ok";
                PanelTitle = "Finished: " + ok + " series corrected" + (skipped > 0 ? ", " + skipped + " skipped" : "");
            }
            PanelDetail = "in " + Elapsed(took) + (failed > 0 ? " · details under each failed series and in the log" : "");
            PanelTooltip = failed > 0 ? "Details in the log: " + AppLog.FilePath : "Written to " + output;
            SetBar(ok + skipped, failed, total - ok - skipped - failed);
        }

        void SetBar(int done, int failed, int left)
        {
            BarDone = new GridLength(Math.Max(0, done), GridUnitType.Star);
            BarFailed = new GridLength(Math.Max(0, failed), GridUnitType.Star);
            BarLeft = new GridLength(Math.Max(0, left), GridUnitType.Star);
        }

        static string Elapsed(TimeSpan t)
        {
            return t.TotalHours >= 1 ? ((int)t.TotalHours) + ":" + t.ToString("mm\\:ss") : ((int)t.TotalMinutes) + ":" + t.ToString("ss");
        }

        /// <summary>Stops now: the series being corrected is abandoned (nothing of it is written) and the rest are not started.</summary>
        [RelayCommand]
        void Cancel()
        {
            if (!IsBusy || IsCancelling) return;
            IsCancelling = true;
            _runCts?.Cancel();
            PanelDetail = "cancelling · " + PanelDetail;
            AppLog.Activity("Correction cancelled by the user");
        }

        [RelayCommand]
        void ToggleFailedOnly()
        {
            FailedOnly = !FailedOnly;
            FillRows();
        }

        [RelayCommand] void DismissResult() { ClearResult(); }

        void ClearResult()
        {
            if (IsBusy) return;
            IsDone = false;
            Result = "";
            bool wasFiltered = FailedOnly;
            FailedOnly = false;
            FailedCount = 0;
            _failedRows.Clear();
            if (wasFiltered) FillRows();
        }
    }
}
