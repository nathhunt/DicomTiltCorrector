// SystemSettingsLock.cs - the safeguard on settings that affect everyone using a copy of an app
// (they are saved beside the app): they start locked (greyed out) and are edited only after
// Unlock is pressed. Unlocking is logged. Whether this user can save them shows at Save (which
// says why if the app's folder isn't writable for them); nothing is written to find out sooner.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DicomTiltCorrector.Core.Logging;

namespace DicomTiltCorrector.App.Shared
{
    public partial class SystemSettingsLock : ObservableObject
    {
        readonly string _what;

        /// <summary>The settings for everyone can be edited.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Locked), nameof(ButtonText), nameof(Icon), nameof(Text))]
        private bool _unlocked;

        public bool Locked { get { return !Unlocked; } }
        public string ButtonText { get { return Unlocked ? "Lock" : "Unlock to edit"; } }
        /// <summary>Segoe Fluent Icons: Lock / Unlock.</summary>
        public string Icon { get { return Unlocked ? "" : ""; } }
        public string Text
        {
            get
            {
                return Unlocked
                    ? "Unlocked: changes to these settings apply to everyone using this copy of the app."
                    : "These settings apply to everyone using this copy of the app. They are locked so they aren't changed by accident.";
            }
        }

        /// <param name="what">What the settings are, for the log, e.g. "the converter's settings".</param>
        public SystemSettingsLock(string what) { _what = what; }

        [RelayCommand]
        void Toggle()
        {
            Unlocked = !Unlocked;
            if (Unlocked) AppLog.Info("Unlocked " + _what + " for editing (settings for everyone, saved beside the app in " + AppContext.BaseDirectory + ")");
        }
    }
}
