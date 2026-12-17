using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using BootToOS.Boot;
using BootToOS.Localization;
using BootToOS.Security;
using BootToOS.Service;

namespace BootToOS.UI
{
    public partial class SettingsWindow : Window
    {
        private sealed class ComboItem
        {
            public string Value { get; init; } = string.Empty;
            public string Label { get; init; } = string.Empty;
            public override string ToString() => Label;
        }

        private sealed class DiagnosticRow
        {
            public string Label { get; init; } = string.Empty;
            public string Value { get; init; } = string.Empty;
            public FlowDirection ValueDirection { get; init; } = FlowDirection.LeftToRight;
            public Brush ValueBrush { get; init; } = Brushes.White;
        }

        private readonly IReadOnlyList<BootTarget> _targets;
        private BootSettings _settings;
        private uint _hotkeyMods;
        private uint _hotkeyVk;
        private FirmwareCompatibilityReport? _lastReport;

        internal SettingsWindow(IReadOnlyList<BootTarget> targets, int initialTabIndex = 0)
        {
            InitializeComponent();
            WindowSizing.FitToScreen(this);
            PreviewKeyDown += SettingsWindow_PreviewKeyDown;

            _targets = targets;
            _settings = ProtectedConfigStore.LoadSettings();

            LocalizationManager.Initialize(_settings.Language);
            FlowDirection = LocalizationManager.FlowDirection;

            _hotkeyMods = _settings.HotkeyModifiers;
            _hotkeyVk = _settings.HotkeyVirtualKey;

            BindLocalizedLabels();
            LoadFieldsFromSettings();
            RefreshDiagnostics();

            if (initialTabIndex >= 0 && initialTabIndex < MainTabControl.Items.Count)
                MainTabControl.SelectedIndex = initialTabIndex;
        }

        private void SettingsWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            ScreenCaptureHelper.HandlePrintScreenKey(this, e);
        }

        private void BindLocalizedLabels()
        {
            string title = LocalizationManager.T("SettingsWindowTitle");
            Title = title;
            WindowHeaderTitle.Text = title;
            TabSettingsHeader.Header = LocalizationManager.T("TabSettings");
            TabDiagnosticsHeader.Header = LocalizationManager.T("TabDiagnostics");
            LanguageLabel.Text = LocalizationManager.T("LanguageLabel");
            LockScreenSectionTitle.Text = LocalizationManager.T("LockScreenSection");
            EnableLockScreenCheck.Content = LocalizationManager.T("EnableLockScreenLabel");
            EnableLockScreenWarningText.Text = LocalizationManager.T("EnableLockScreenWarning");
            PinRequiredText.Text = LocalizationManager.T("PinRequiredLabel");
            PinReuseWarningText.Text = LocalizationManager.T("PinReuseWarning");
            SetPinButton.Content = LocalizationManager.T("SetPinButton");
            ClearPinButton.Content = LocalizationManager.T("ClearPinButton");
            ShowAppsCheck.Content = LocalizationManager.T("ShowAppsLabel");
            ForceCloseCheck.Content = LocalizationManager.T("ForceCloseLabel");
            HotkeyLabel.Text = LocalizationManager.T("HotkeyLabel");
            HotkeyHintText.Text = LocalizationManager.T("HotkeyHint");
            TimeoutLabel.Text = LocalizationManager.T("TimeoutLabel");
            PinnedOsLabel.Text = LocalizationManager.T("PinnedOsLabel");
            DiagRunButton.Content = LocalizationManager.T("DiagRunButton");
            DiagCleanCreatedButton.Content = LocalizationManager.T("DiagCleanCreated");
            FeedbackSectionTitle.Text = LocalizationManager.T("FeedbackSection");
            FeedbackHintText.Text = LocalizationManager.T("FeedbackHint");
            ReportBugButton.Content = LocalizationManager.T("ReportBugButton");
            ReportSecurityButton.Content = LocalizationManager.T("ReportSecurityButton");
            SaveButton.Content = LocalizationManager.T("SaveSettings");
            CancelButton.Content = LocalizationManager.T("Cancel");
        }

        private void LoadFieldsFromSettings()
        {
            LanguageCombo.ItemsSource = new[]
            {
                new ComboItem { Value = "auto", Label = LocalizationManager.T("LangAuto") },
                new ComboItem { Value = "en", Label = LocalizationManager.T("LangEnglish") },
                new ComboItem { Value = "ar", Label = LocalizationManager.T("LangArabic") }
            };
            LanguageCombo.SelectedItem = ((ComboItem[])LanguageCombo.ItemsSource)
                .FirstOrDefault(i => string.Equals(i.Value, _settings.Language, StringComparison.OrdinalIgnoreCase))
                ?? ((ComboItem[])LanguageCombo.ItemsSource)[0];

            EnableLockScreenCheck.IsChecked = _settings.LockScreenEnabled;
            ShowAppsCheck.IsChecked = _settings.ShowOpenAppsOnLockScreen;
            ForceCloseCheck.IsChecked = _settings.ForceCloseAppsOnLockScreen;

            HotkeyCaptureBox.Text = HotkeyFormatter.Format(_hotkeyMods, _hotkeyVk);
            TimeoutTextBox.Text = _settings.DialogTimeoutSeconds.ToString();

            var pinnedOptions = new List<ComboItem>
            {
                new() { Value = string.Empty, Label = LocalizationManager.T("NoPinnedOs") }
            };
            foreach (BootTarget t in _targets.Where(t => !t.IsCurrentWindows))
            {
                pinnedOptions.Add(new ComboItem { Value = t.Id, Label = $"{t.DisplayName} ({t.EfiPath})" });
            }
            PinnedOsCombo.ItemsSource = pinnedOptions;
            PinnedOsCombo.SelectedItem = pinnedOptions.FirstOrDefault(p =>
                string.Equals(p.Value, _settings.PinnedEntryId, StringComparison.OrdinalIgnoreCase))
                ?? pinnedOptions[0];

            UpdatePinStatusLabel();
            UpdateLockScreenSubControls();
        }

        private void UpdatePinStatusLabel()
        {
            bool hasPin = ProtectedConfigStore.HasConfiguredPin();
            PinStatusText.Text = hasPin
                ? LocalizationManager.T("PinConfigured")
                : LocalizationManager.T("PinNotConfigured");
            ClearPinButton.IsEnabled = hasPin;
        }

        private void EnableLockScreenCheck_Changed(object sender, RoutedEventArgs e)
        {
            UpdateLockScreenSubControls();
        }

        private void UpdateLockScreenSubControls()
        {
            bool enabled = EnableLockScreenCheck.IsChecked == true;
            NewPinBox.IsEnabled = enabled;
            SetPinButton.IsEnabled = enabled;
            ShowAppsCheck.IsEnabled = enabled;
            ForceCloseCheck.IsEnabled = enabled;
            HotkeyCaptureBox.IsEnabled = enabled;
            TimeoutTextBox.IsEnabled = enabled;
        }

        private void SetPinButton_Click(object sender, RoutedEventArgs e)
        {
            string pin = NewPinBox.Password;
            if (!PinSecurity.IsAcceptableNewPin(pin))
            {
                DarkDialogWindow.Info(this, "BootToOS", LocalizationManager.T("PinTooShort"), isError: true);
                return;
            }

            try
            {
                ProtectedConfigStore.SetPin(pin);
                NewPinBox.Clear();
                UpdatePinStatusLabel();
                DarkDialogWindow.Info(this, "BootToOS", LocalizationManager.T("PinUpdated"));
            }
            catch (Exception ex)
            {
                DarkDialogWindow.Info(this, "BootToOS", ex.Message, isError: true);
            }
        }

        private void ClearPinButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                ProtectedConfigStore.ClearPin();
            }
            catch (Exception ex)
            {
                DarkDialogWindow.Info(this, "BootToOS", ex.Message, isError: true);
                return;
            }
            UpdatePinStatusLabel();

            // Without a PIN the Lock Screen stays locked anyway; untick the feature so Save turns it off cleanly.
            bool wasEnabled = EnableLockScreenCheck.IsChecked == true;
            EnableLockScreenCheck.IsChecked = false;
            DarkDialogWindow.Info(this, "BootToOS", LocalizationManager.T(wasEnabled ? "PinClearedLockOff" : "PinCleared"));
        }

        private void HotkeyCaptureBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (ScreenCaptureHelper.HandlePrintScreenKey(this, e))
                return;

            e.Handled = true;
            if (HotkeyFormatter.TryExtractFromKeyEvent(e, out uint mods, out uint vk))
            {
                _hotkeyMods = mods;
                _hotkeyVk = vk;
                HotkeyCaptureBox.Text = HotkeyFormatter.Format(_hotkeyMods, _hotkeyVk);
            }
        }

        private void RefreshDiagnostics()
        {
            bool installed = ServiceInstaller.IsServiceInstalled();
            bool running = ServiceInstaller.IsServiceRunning();
            ShowDiagnostics(BootManager.GetCompatibilityReport(installed, running), installed, running);
        }

        /// <summary>
        /// Fills the Compatibility tab from an already-collected report. Also used by tools/Screenshots.
        /// </summary>
        internal void ShowDiagnostics(FirmwareCompatibilityReport r, bool installed, bool running)
        {
            _lastReport = r;

            Brush accentBrush = (Brush)FindResource("AccentBrush");
            Brush warningBrush = (Brush)FindResource("WarningBrush");
            Brush okBrush = (Brush)FindResource("SuccessBrush");
            Brush mutedBrush = (Brush)FindResource("TextSecondaryBrush");
            FlowDirection localizedDir = LocalizationManager.FlowDirection;

            string serviceText = installed
                ? (running ? LocalizationManager.T("StateServiceRunning") : LocalizationManager.T("StateServiceStopped"))
                : LocalizationManager.T("StateServiceNotInstalled");

            var rows = new List<DiagnosticRow>
            {
                new() { Label = LocalizationManager.T("DiagFirmware"), Value = r.FirmwareLabel, ValueDirection = FlowDirection.LeftToRight, ValueBrush = r.IsUefi ? okBrush : warningBrush },
                new() { Label = LocalizationManager.T("DiagArch"), Value = r.Architecture, ValueDirection = FlowDirection.LeftToRight, ValueBrush = accentBrush },
                new() { Label = LocalizationManager.T("DiagSecureBoot"), Value = FormatTriState(r.SecureBootEnabled), ValueDirection = localizedDir, ValueBrush = r.SecureBootEnabled == true ? warningBrush : okBrush },
                new() { Label = LocalizationManager.T("DiagBitLocker"), Value = FormatTriState(r.BitLockerActive), ValueDirection = localizedDir, ValueBrush = r.BitLockerActive == true ? warningBrush : okBrush },
                new() { Label = LocalizationManager.T("DiagFastStartup"), Value = FormatTriState(r.FastStartupEnabled), ValueDirection = localizedDir, ValueBrush = mutedBrush },
                new() { Label = LocalizationManager.T("DiagEspCount"), Value = r.FixedEspCount.ToString(), ValueDirection = FlowDirection.LeftToRight, ValueBrush = accentBrush },
                new() { Label = LocalizationManager.T("DiagService"), Value = serviceText, ValueDirection = localizedDir, ValueBrush = running ? okBrush : mutedBrush },
                new() { Label = LocalizationManager.T("DiagLastAttempt"), Value = string.IsNullOrWhiteSpace(r.LastBootTargetName) ? "-" : $"{r.LastBootTargetName} ({r.LastBootAttemptUtc})", ValueDirection = FlowDirection.LeftToRight, ValueBrush = mutedBrush }
            };

            DiagnosticsRowsControl.ItemsSource = rows;

            if (r.BitLockerActive == true)
            {
                BitLockerNoticeText.Text = LocalizationManager.T("ConfirmBitLockerWarning");
                BitLockerNoticeBox.Visibility = Visibility.Visible;
            }
            else
            {
                BitLockerNoticeBox.Visibility = Visibility.Collapsed;
            }
        }

        private static string FormatTriState(bool? value) => value switch
        {
            true => LocalizationManager.T("StateEnabled"),
            false => LocalizationManager.T("StateDisabled"),
            null => LocalizationManager.T("StateUnknown")
        };

        private void DiagRunButton_Click(object sender, RoutedEventArgs e)
        {
            RefreshDiagnostics();
        }

        private void ReportBugButton_Click(object sender, RoutedEventArgs e)
        {
            string details = FeedbackReporter.CollectSystemDetails(_lastReport, _targets);
            OpenFeedbackLink(FeedbackReporter.BuildBugReportUrl(details));
        }

        private void ReportSecurityButton_Click(object sender, RoutedEventArgs e)
        {
            OpenFeedbackLink(FeedbackReporter.SecurityAdvisoryUrl);
        }

        private void OpenFeedbackLink(string url)
        {
            if (!FeedbackReporter.TryOpen(url))
            {
                DarkDialogWindow.Info(
                    this,
                    "BootToOS",
                    LocalizationManager.Format("ReportOpenFailed", FeedbackReporter.RepositoryUrl + "/issues"),
                    isError: true);
            }
        }

        private void DiagCleanCreatedButton_Click(object sender, RoutedEventArgs e)
        {
            BootSettings current = ProtectedConfigStore.LoadSettings();
            if (current.CreatedEntries.Count == 0)
            {
                DarkDialogWindow.Info(this, "BootToOS", LocalizationManager.T("DiagNoCreated"));
                return;
            }

            bool confirmed = DarkDialogWindow.Confirm(
                this,
                "BootToOS",
                LocalizationManager.Format("DiagCleanConfirm", current.CreatedEntries.Count),
                isDangerOrWarning: true);

            if (!confirmed)
                return;

            int removed = BootManager.CleanupCreatedEntries(out List<string> errors);
            string msg = LocalizationManager.Format("DiagCleanDone", removed);
            if (errors.Count > 0)
                msg += Environment.NewLine + string.Join(Environment.NewLine, errors);

            DarkDialogWindow.Info(this, "BootToOS", msg);
            RefreshDiagnostics();
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                bool enableLockScreen = EnableLockScreenCheck.IsChecked == true;
                if (enableLockScreen && !ProtectedConfigStore.HasConfiguredPin())
                {
                    DarkDialogWindow.Info(this, "BootToOS", LocalizationManager.T("LockScreenNeedsPin"), isError: true);
                    return;
                }

                if (!int.TryParse(TimeoutTextBox.Text.Trim(), out int timeout))
                    timeout = 30;
                timeout = Math.Clamp(timeout, 10, 120);

                // Start from what is stored now, not from the copy loaded when this window opened: the Compatibility
                // tab may have changed stored values meanwhile (for example removed the entries BootToOS created).
                BootSettings settings = ProtectedConfigStore.LoadSettingsForUpdate();
                settings.Language = (LanguageCombo.SelectedItem as ComboItem)?.Value ?? "auto";
                settings.LockScreenEnabled = enableLockScreen;
                settings.RequirePinOnLockScreen = true;
                settings.ShowOpenAppsOnLockScreen = ShowAppsCheck.IsChecked == true;
                settings.ShowAppsOnlyAfterPin = true;
                settings.ForceCloseAppsOnLockScreen = ForceCloseCheck.IsChecked == true;
                settings.HotkeyModifiers = _hotkeyMods;
                settings.HotkeyVirtualKey = _hotkeyVk;
                settings.DialogTimeoutSeconds = timeout;
                settings.PinnedEntryId = (PinnedOsCombo.SelectedItem as ComboItem)?.Value ?? string.Empty;

                ProtectedConfigStore.SaveSettings(settings);
                _settings = settings;

                // The service re-reads settings from the registry every few seconds, so it only needs
                // (re)installing when it is missing or not running — not on every save.
                // The lock-screen listener is relaunched on every lock and reads the new hotkey/PIN settings then.
                string? serviceError = null;
                if (enableLockScreen)
                {
                    if (!(ServiceInstaller.IsServiceInstalled() && ServiceInstaller.IsServiceRunning()))
                    {
                        bool inProgramFiles = AclHelper.IsPathAdminProtected(Environment.ProcessPath ?? string.Empty, out _);
                        ServiceInstaller.Install(silent: true, inPlace: inProgramFiles, enableLockScreen: true, out serviceError);
                    }
                }
                else if (ServiceInstaller.IsServiceInstalled())
                {
                    ServiceInstaller.Uninstall(silent: true, serviceOnly: true, out serviceError);
                }

                if (serviceError != null)
                {
                    // Install turns the feature back off when it fails; show that instead of "saved".
                    EnableLockScreenCheck.IsChecked = ProtectedConfigStore.LoadSettings().LockScreenEnabled;
                    DarkDialogWindow.Info(this, "BootToOS", LocalizationManager.Format("ServiceSetupFailed", serviceError), isError: true);
                    return;
                }

                DarkDialogWindow.Info(this, "BootToOS", LocalizationManager.T("SettingsSaved"));
                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                DarkDialogWindow.Info(this, "BootToOS", LocalizationManager.Format("SettingsSaveError", ex.Message), isError: true);
            }
        }

        private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
                DragMove();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
