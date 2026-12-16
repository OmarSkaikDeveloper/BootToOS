using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BootToOS.Boot;
using BootToOS.Localization;
using BootToOS.Security;

namespace BootToOS.UI
{
    public partial class ConfirmBootWindow : Window
    {
        internal sealed class LockTargetViewModel
        {
            public required BootTarget Target { get; init; }
            public string DisplayName => Target.DisplayName;
            public string SourceSummary => Target.SourceSummary;
            public string Monogram => OsTargetVisuals.Monogram(Target.DisplayName);
            public Brush TileBrush => OsTargetVisuals.TileBrush(Target.Category);
            public string StatusBadge => OsTargetVisuals.Badge(Target).Text;
            public Brush BadgeForeground => OsTargetVisuals.Badge(Target).Foreground;
            public Brush BadgeBackground => OsTargetVisuals.Badge(Target).Background;
        }

        private readonly BootSettings _settings;
        private readonly DispatcherTimer _autoCloseTimer;
        private int _secondsRemaining;
        private bool _actionTaken;
        private readonly bool _pinAvailable;
        private bool _pinVerified;
        private bool _isAppsExpanded;
        private int _openAppsCount;

        public ConfirmBootWindow()
        {
            InitializeComponent();
            WindowSizing.FitToScreen(this);
            _settings = ProtectedConfigStore.LoadSettings();
            LocalizationManager.Initialize(_settings.Language);
            FlowDirection = LocalizationManager.FlowDirection;

            _secondsRemaining = Math.Clamp(_settings.DialogTimeoutSeconds, 10, 120);
            ApplyLocalizedLabels();

            // The PIN is always required here. If it is missing or cannot be read, stay locked (fail closed).
            _pinVerified = false;
            ActionPanel.Visibility = Visibility.Collapsed;
            ConfirmButton.IsEnabled = false;

            PinState pinState = ProtectedConfigStore.GetPinState();
            _pinAvailable = LockScreenPolicy.CanUnlockWithPin(pinState);
            if (_pinAvailable)
            {
                PinGatePanel.Visibility = Visibility.Visible;
                UpdateLockoutBanner();
            }
            else
            {
                PinGatePanel.Visibility = Visibility.Collapsed;
                ShowInlineError(LocalizationManager.T(
                    pinState == PinState.NotSet ? "LockPinMissing" : "LockPinUnreadable"));
            }

            _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _autoCloseTimer.Tick += AutoCloseTimer_Tick;
            _autoCloseTimer.Start();

            Loaded += (_, _) =>
            {
                RecenterOnPrimaryScreen();
                Activate();
                if (_pinAvailable)
                    PinInputBox.Focus();
                else
                    CancelButton.Focus();
            };

            System.Media.SystemSounds.Exclamation.Play();
        }

        private void ApplyLocalizedLabels()
        {
            TitleText.Text = LocalizationManager.T("LockTitle");
            HeaderSubtitleText.Text = LocalizationManager.T("LockSubtitle");
            PinPromptText.Text = LocalizationManager.T("LockPinPrompt");
            UnlockPinButton.Content = LocalizationManager.T("LockUnlockButton");
            ConfirmButton.Content = LocalizationManager.T("LockConfirmBoot");
            CancelButton.Content = LocalizationManager.Format("LockCancelCountdown", _secondsRemaining);
        }

        private void LoadUnlockedState()
        {
            if (!_pinVerified)
                return;

            IReadOnlyList<BootTarget> allTargets = BootManager.DiscoverAllTargets(out _);
            // Same default as the main window: leave out disk default (fallback) loaders unless nothing else is left.
            List<BootTarget> offered = TargetVisibility.Filter(
                LockScreenPolicy.FilterTargets(allTargets), showAll: false, _settings.PinnedEntryId, out _, out _);
            ShowTargetList(offered);
        }

        /// <summary>
        /// Shows the OS list. Display only: Confirm_Click still refuses to boot until the PIN was verified.
        /// Also used by tools/Screenshots with sample data.
        /// </summary>
        internal void ShowTargetList(IReadOnlyList<BootTarget> candidates)
        {
            PinGatePanel.Visibility = Visibility.Collapsed;
            ActionPanel.Visibility = Visibility.Visible;

            List<LockTargetViewModel> items = candidates
                .Select(t => new LockTargetViewModel { Target = t })
                .ToList();

            OsTargetsList.ItemsSource = items;

            if (items.Count > 0)
            {
                LockTargetViewModel? pinned = items.FirstOrDefault(i =>
                    !string.IsNullOrWhiteSpace(_settings.PinnedEntryId) &&
                    string.Equals(i.Target.Id, _settings.PinnedEntryId, StringComparison.OrdinalIgnoreCase));

                OsTargetsList.SelectedItem = pinned ?? items[0];
                ConfirmButton.IsEnabled = true;
            }
            else
            {
                ConfirmButton.IsEnabled = false;
                ShowInlineError(LocalizationManager.T("LockNoOs"));
            }

            LoadSessionPrivacyState();
        }

        private void LoadSessionPrivacyState()
        {
            bool canShowDetails = LockScreenPolicy.CanShowOpenApps(_settings.ShowOpenAppsOnLockScreen, _pinVerified);

            if (canShowDetails)
            {
                List<OpenAppInfo> apps = SessionInspector.GetOpenUserApps();
                _openAppsCount = apps.Count;
                if (_openAppsCount > 0)
                {
                    PrivacyNoticeBox.Visibility = Visibility.Collapsed;
                    SessionWarningBox.Visibility = Visibility.Visible;
                    SessionWarningTitleText.Text = LocalizationManager.Format("LockAppsWarningTitle", _openAppsCount);
                    ToggleAppsListButton.Content = LocalizationManager.Format("LockAppsPreview", _openAppsCount);
                    OpenAppsListBox.ItemsSource = apps;
                    return;
                }
            }

            // Privacy-safe default: never expose usernames or open window titles.
            SessionWarningBox.Visibility = Visibility.Collapsed;
            List<string> sessions = SessionInspector.GetLoggedInUserSessions();
            if (sessions.Count > 0)
            {
                PrivacyNoticeBox.Visibility = Visibility.Visible;
                PrivacyNoticeText.Text = LocalizationManager.T("LockPrivacyNotice");
            }
            else
            {
                PrivacyNoticeBox.Visibility = Visibility.Collapsed;
            }
        }

        private bool UpdateLockoutBanner()
        {
            TimeSpan remaining = ProtectedConfigStore.GetRemainingLockout();
            if (remaining > TimeSpan.Zero)
            {
                int secs = (int)Math.Ceiling(remaining.TotalSeconds);
                ShowInlineError(LocalizationManager.Format("LockLockoutMsg", secs));
                _lockoutBannerShown = true;
                UnlockPinButton.IsEnabled = false;
                PinInputBox.IsEnabled = false;
                return true;
            }

            // The wait is over: remove the countdown message instead of leaving "wait 0 seconds" on screen.
            if (_lockoutBannerShown)
            {
                _lockoutBannerShown = false;
                InlineErrorBanner.Visibility = Visibility.Collapsed;
                PinInputBox.Focus();
            }

            UnlockPinButton.IsEnabled = true;
            PinInputBox.IsEnabled = true;
            return false;
        }

        private bool _lockoutBannerShown;

        private void UnlockPin_Click(object sender, RoutedEventArgs e)
        {
            AttemptPinUnlock();
        }

        private void PinInputBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                AttemptPinUnlock();
            }
        }

        private void AttemptPinUnlock()
        {
            if (!_pinAvailable || UpdateLockoutBanner())
                return;

            string candidate = PinInputBox.Password;
            PinInputBox.Clear();

            var (isValid, lockoutRemaining, _) = ProtectedConfigStore.VerifyPinWithLockout(candidate);
            if (isValid)
            {
                _pinVerified = true;
                InlineErrorBanner.Visibility = Visibility.Collapsed;
                _secondsRemaining = Math.Max(_secondsRemaining, 30);
                LoadUnlockedState();
                RecenterOnPrimaryScreen();
                return;
            }

            if (lockoutRemaining > TimeSpan.Zero)
            {
                UpdateLockoutBanner();
            }
            else
            {
                _lockoutBannerShown = false;
                ShowInlineError(LocalizationManager.T("LockPinInvalid"));
                PinInputBox.Focus();
            }
        }

        private void ToggleAppsList_Click(object sender, RoutedEventArgs e)
        {
            _isAppsExpanded = !_isAppsExpanded;
            OpenAppsListBox.Visibility = _isAppsExpanded ? Visibility.Visible : Visibility.Collapsed;
            ToggleAppsListButton.Content = _isAppsExpanded
                ? LocalizationManager.Format("LockHideApps", _openAppsCount)
                : LocalizationManager.Format("LockAppsPreview", _openAppsCount);

            if (_isAppsExpanded && _secondsRemaining < 45)
                _secondsRemaining = 45;

            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(RecenterOnPrimaryScreen));
        }

        private void Confirm_Click(object sender, RoutedEventArgs e)
        {
            if (_actionTaken || !_pinVerified)
                return;

            if (OsTargetsList.SelectedItem is not LockTargetViewModel vm || !vm.Target.IsRegisteredInUefi)
                return;

            _actionTaken = true;
            ConfirmButton.IsEnabled = false;
            CancelButton.IsEnabled = false;

            if (!BootManager.BootToTarget(
                vm.Target,
                allowCreateEntry: false, // never write new firmware entries from the Lock Screen
                forceCloseApps: _settings.ForceCloseAppsOnLockScreen,
                out string? error))
            {
                _actionTaken = false;
                ConfirmButton.IsEnabled = true;
                CancelButton.IsEnabled = true;
                ShowInlineError(error ?? LocalizationManager.T("ErrorUefiBootSet"));
                return;
            }

            _autoCloseTimer.Stop();
            Close();
        }

        private void ShowInlineError(string message)
        {
            InlineErrorText.Text = message;
            InlineErrorBanner.Visibility = Visibility.Visible;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(RecenterOnPrimaryScreen));
        }

        private void AutoCloseTimer_Tick(object? sender, EventArgs e)
        {
            if (_pinAvailable && !_pinVerified)
                UpdateLockoutBanner();

            _secondsRemaining--;
            CancelButton.Content = LocalizationManager.Format("LockCancelCountdown", Math.Max(0, _secondsRemaining));

            if (_secondsRemaining <= 0)
                CloseSafely();
        }

        private void RecenterOnPrimaryScreen()
        {
            double screenW = SystemParameters.PrimaryScreenWidth;
            double screenH = SystemParameters.PrimaryScreenHeight;
            if (ActualWidth > 0 && ActualHeight > 0)
            {
                Left = Math.Max(0, (screenW - ActualWidth) / 2.0);
                Top = Math.Max(0, (screenH - ActualHeight) / 2.0);
            }
        }

        private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
                DragMove();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            CloseSafely();
        }

        private void CloseSafely()
        {
            if (_actionTaken)
                return;
            _actionTaken = true;
            _autoCloseTimer.Stop();
            Close();
        }

        protected override void OnClosed(EventArgs e)
        {
            _autoCloseTimer.Stop();
            PinInputBox.Clear();
            base.OnClosed(e);
        }
    }
}
