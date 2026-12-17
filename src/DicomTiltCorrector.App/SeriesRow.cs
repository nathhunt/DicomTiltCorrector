// SeriesRow.cs - a series in the list: what it is, the position it was scanned in and the one it
// will be resampled into, and what happened to it.

using System;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using DicomTiltCorrector.Core.Correction;
using DicomTiltCorrector.Core.Files;
using DicomTiltCorrector.Core.Logging;

namespace DicomTiltCorrector.App
{
    public enum RowOutcome { None, Corrected, Skipped, Failed, Cancelled }

    public partial class SeriesRow : ObservableObject
    {
        public SeriesEntry Entry { get; }

        public string Patient
        {
            get
            {
                if (Entry.PatientName.Length == 0) return Entry.PatientId;
                return Entry.PatientId.Length == 0 ? Entry.PatientName : Entry.PatientId + " · " + Entry.PatientName;
            }
        }
        public string StudyDate { get { return Entry.StudyDate.HasValue ? Fmt.Date(Entry.StudyDate.Value) : ""; } }
        public string Series
        {
            get
            {
                string number = Entry.SeriesNumber.HasValue ? "S" + Entry.SeriesNumber.Value : "";
                return number.Length > 0 && Entry.SeriesDescription.Length > 0 ? number + " · " + Entry.SeriesDescription : number + Entry.SeriesDescription;
            }
        }
        public int Slices { get { return Entry.SliceCount; } }
        public string Tilt { get { return Entry.TiltDegrees.HasValue ? Entry.TiltDegrees.Value.ToString("0.0") + "°" : ""; } }
        public string Folder { get { return Entry.RelativeFolder; } }

        /// <summary>The position it was scanned in: "FFS", or the tag as found ("HFDL"), or "none".</summary>
        public string Source { get { return Entry.Position.HasValue ? Entry.Position.Value.ToString() : Entry.PositionText.Length > 0 ? Entry.PositionText : "none"; } }
        public string SourceTooltip
        {
            get
            {
                return Entry.Position.HasValue ? "Scanned " + PatientOrientations.Describe(Entry.Position.Value).ToLowerInvariant() + " (Patient Position " + Entry.Position.Value + ")"
                     : Entry.PositionText.Length > 0 ? "Patient Position " + Entry.PositionText + ": not one this app corrects (HFS, FFS, HFP, FFP)"
                     : "The series has no Patient Position";
            }
        }

        /// <summary>The positions it may be resampled into (supine → HFS, FFS; prone → HFP, FFP); empty when it can't be corrected.</summary>
        public IReadOnlyList<TargetChoice> TargetChoices { get; }
        public bool HasTargetChoice { get { return TargetChoices.Count > 0; } }

        /// <summary>The position it will be resampled into.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ChangesPosition), nameof(TargetTooltip))]
        private PatientOrientation? _target;

        /// <summary>The user chose this row's position (it no longer follows "Resample into" above the list).</summary>
        public bool TargetChosenHere { get; private set; }
        bool _settingTarget;

        /// <summary>Resampled into a different position from the one it was scanned in (shown highlighted).</summary>
        public bool ChangesPosition { get { return Target.HasValue && Entry.Position.HasValue && Target.Value != Entry.Position.Value; } }
        public string TargetTooltip
        {
            get
            {
                if (!Target.HasValue || !Entry.Position.HasValue) return null;
                string to = PatientOrientations.Describe(Target.Value).ToLowerInvariant();
                return ChangesPosition
                    ? "Scanned " + PatientOrientations.Describe(Entry.Position.Value).ToLowerInvariant() + "; the corrected series will be " + to +
                      " (Patient Position " + Target.Value + ", Image Orientation " + IopText(Target.Value) + ")" + (TargetChosenHere ? ". Chosen for this series." : ".")
                    : "Stays " + to + " (Image Orientation " + IopText(Target.Value) + ")" + (TargetChosenHere ? ". Chosen for this series." : ".");
            }
        }

        static string IopText(PatientOrientation p) { return string.Join("\\", PatientOrientations.OutputIop(p)); }

        /// <summary>Can be ticked: it can be corrected (a series corrected before only when Replace is on).</summary>
        /// <summary>Changes after a run: a corrected series can be done again only with Replace on, and never once its originals are deleted.</summary>
        [ObservableProperty] private bool _canCorrect;

        [ObservableProperty] private bool _include;
        [ObservableProperty] private string _status;
        /// <summary>"neutral", "running", "ok", "caution" or "critical".</summary>
        [ObservableProperty] private string _statusKind = "neutral";
        [ObservableProperty] private bool _isCurrent;
        /// <summary>Shown under the row when it is selected: why it failed or can't be corrected ("" for none).</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasDetail), nameof(HasDetails))]
        private string _detail = "";
        public bool HasDetail { get { return !string.IsNullOrEmpty(Detail); } }
        /// <summary>Every step of its last correction, shown under the row when it is selected.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasSteps), nameof(HasDetails))]
        private string _steps = "";
        public bool HasSteps { get { return !string.IsNullOrEmpty(Steps); } }
        public bool HasDetails { get { return HasDetail || HasSteps || HasOutput; } }
        readonly StringBuilder _stepText = new StringBuilder();

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Failed))]
        private RowOutcome _outcome;
        public bool Failed { get { return Outcome == RowOutcome.Failed; } }
        public bool OnRetry { get; set; }

        /// <summary>Where its corrected series was written (null until it is).</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasOutput), nameof(HasDetails))]
        private string _outputFolder;
        public bool HasOutput { get { return !string.IsNullOrEmpty(OutputFolder); } }

        public SeriesRow(SeriesEntry entry, OrientationTargets targets, bool overwrite)
        {
            Entry = entry;
            _canCorrect = entry.State == SeriesState.ToCorrect || (entry.State == SeriesState.OutputExists && overwrite);
            TargetChoices = _canCorrect && entry.Position.HasValue ? TargetChoice.For(entry.Position.Value) : Array.Empty<TargetChoice>();
            if (_canCorrect && entry.Position.HasValue) _target = targets.For(entry.Position.Value);
            _include = _canCorrect;
            switch (entry.State)
            {
                case SeriesState.ToCorrect:
                    _status = "To correct";
                    break;
                case SeriesState.NoTilt:
                    _status = "No tilt: skipped";
                    break;
                case SeriesState.OutputExists:
                    _status = overwrite ? "Corrected before: will redo" : "Corrected before (tick Replace to redo)";
                    _statusKind = overwrite ? "caution" : "neutral";
                    _detail = entry.Reason + ".";
                    break;
                default:
                    _status = "Can't correct: " + entry.Reason;
                    _statusKind = "caution";
                    _detail = entry.Reason + ".";
                    break;
            }
        }

        /// <summary>Follows "Resample into" above the list, unless the user chose this row's position.</summary>
        public void ApplyDefaultTarget(OrientationTargets targets)
        {
            if (TargetChosenHere || !HasTargetChoice) return;
            _settingTarget = true;
            try { Target = targets.For(Entry.Position.Value); }
            finally { _settingTarget = false; }
        }

        partial void OnCanCorrectChanged(bool value) { if (!value) Include = false; }

        partial void OnTargetChanged(PatientOrientation? oldValue, PatientOrientation? newValue)
        {
            if (_settingTarget) return;
            // a list row's combo box can push null (or a stale value) while WPF reuses or unloads it: keep the position
            if (HasTargetChoice && (!newValue.HasValue || !TargetChoices.Any(c => c.Value == newValue.Value)))
            {
                _settingTarget = true;
                try { Target = oldValue; }
                finally { _settingTarget = false; }
                return;
            }
            PatientOrientation? value = newValue;
            TargetChosenHere = true;
            OnPropertyChanged(nameof(TargetTooltip));
            AppLog.Activity("Position chosen for one series", "Series", Entry.ToString(), "Scanned", Source, "Resample into", value?.ToString() ?? "");
        }

        public void ClearSteps()
        {
            _stepText.Clear();
            Steps = "";
        }

        public void AddStep(string line)
        {
            if (_stepText.Length > 0) _stepText.AppendLine();
            _stepText.Append(line);
            Steps = _stepText.ToString();
        }
    }
}
