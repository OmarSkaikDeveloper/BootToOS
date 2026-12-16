using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BootToOS.Boot;
using BootToOS.Localization;
using BootToOS.Security;
using BootToOS.Service;

namespace BootToOS.UI
{
    public partial class MainWindow : Window
    {
        internal sealed class TargetViewModel
        {
            public required BootTarget Target { get; init; }
            public required bool IsPinned { get; init; }
            public string DisplayName => IsPinned ? $"★ {Target.DisplayName}" : Target.DisplayName;
            public string SourceSummary => Target.SourceSummary;
            public string Monogram => OsTargetVisuals.Monogram(Target.DisplayName);
            public Brush TileBrush => OsTargetVisuals.TileBrush(Target.Category);
            public string StatusBadge => OsTargetVisuals.Badge(Target).Text;
            public Brush BadgeForeground => OsTargetVisuals.Badge(Target).Foreground;
            public Brush BadgeBackground => OsTargetVisuals.Badge(Target).Background;
        }

        private FirmwareCompatibilityReport? _report;
        private IReadOnlyList<BootTarget> _targets = Array.Empty<BootTarget>();
        private string _pinnedEntryId = string.Empty;
        private bool _showAllTargets;

        public MainWindow(bool openSettingsOnLoad = false)
        {
            InitializeComponent();
            WindowSizing.FitToScreen(this);
            PreviewKeyDown += MainWindow_PreviewKeyDown;
            ApplyLocalizationAndReload();

            Loaded += (_, _) =>
            {
                if (openSettingsOnLoad)
                    OpenSettingsDialog(initialTabIndex: 0);
            };
        }

        private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            ScreenCaptureHelper.HandlePrintScreenKey(this, e);
        }

        private void ApplyLocalizationAndReload()
        {
            BootSettings settings = ProtectedConfigStore.LoadSettings();
            LocalizationManager.Initialize(settings.Language);
            FlowDirection = LocalizationManager.FlowDirection;

            Title = LocalizationManager.T("WindowTitleMain");
            AppTitleText.Text = LocalizationManager.T("AppTitle");
            AppSubtitleText.Text = LocalizationManager.T("AppSubtitle");
            SelectTitleText.Text = LocalizationManager.T("SelectTargetTitle");
            SelectHintText.Text = LocalizationManager.T("SelectTargetHint");
            SettingsIconButton.ToolTip = LocalizationManager.T("Settings");
            CompatibilityButton.Content = LocalizationManager.T("CompatibilityButton");
            RefreshButton.Content = LocalizationManager.T("Refresh");
            BootButton.Content = LocalizationManager.T("BootSelected");
            CloseButton.Content = LocalizationManager.T("Close");

            LoadSystemState(settings);
        }

        private void LoadSystemState(BootSettings settings)
        {
            bool serviceInstalled = ServiceInstaller.IsServiceInstalled();
            bool serviceRunning = ServiceInstaller.IsServiceRunning();
            FirmwareCompatibilityReport report = BootManager.GetCompatibilityReport(serviceInstalled, serviceRunning);
            IReadOnlyList<BootTarget> targets = BootManager.DiscoverAllTargets(out _);

            ShowState(report, settings.LockScreenEnabled && serviceRunning, settings.PinnedEntryId, targets);
        }

        /// <summary>
        /// Fills the window from already-collected data. Also used by tools/Screenshots with sample data.
        /// </summary>
        internal void ShowState(
            FirmwareCompatibilityReport report,
            bool lockScreenServiceOn,
            string pinnedEntryId,
            IReadOnlyList<BootTarget> targets)
        {
            _report = report;

            UefiStatusBadge.Text = report.IsUefi
                ? LocalizationManager.T("StatusUefiOk")
                : LocalizationManager.T("StatusBiosUnsupported");
            UefiStatusDot.Fill = (Brush)FindResource(report.IsUefi ? "SuccessBrush" : "DangerBrush");

            SecureBootStatusBadge.Text = report.SecureBootEnabled == true
                ? LocalizationManager.T("StatusSecureBootOn")
                : LocalizationManager.T("StatusSecureBootOff");
            SecureBootStatusDot.Fill = (Brush)FindResource(report.SecureBootEnabled == true ? "WarningBrush" : "SuccessBrush");

            ServiceStatusBadge.Text = lockScreenServiceOn
                ? LocalizationManager.T("StatusServiceOn")
                : LocalizationManager.T("StatusServiceOff");
            ServiceStatusDot.Fill = (Brush)FindResource(lockScreenServiceOn ? "SuccessBrush" : "TextMutedBrush");

            _targets = targets;
            _pinnedEntryId = pinnedEntryId ?? string.Empty;
            ShowTargets();
        }

        /// <summary>Fills the OS list, hiding the extra entries unless "Show all" is on.</summary>
        private void ShowTargets()
        {
            string pinnedEntryId = _pinnedEntryId;
            List<BootTarget> visible = TargetVisibility.Filter(
                _targets, _showAllTargets, pinnedEntryId, out int hiddenCount, out int extraCount);

            ShowAllButton.Visibility = extraCount > 0 ? Visibility.Visible : Visibility.Collapsed;
            ShowAllButton.Content = _showAllTargets
                ? LocalizationManager.T("HideExtraTargets")
                : LocalizationManager.Format("ShowAllTargets", hiddenCount);
            ShowAllButton.ToolTip = LocalizationManager.T("ShowAllTargetsTip");

            BootTarget? previouslySelected = (TargetsListBox.SelectedItem as TargetViewModel)?.Target;

            List<TargetViewModel> viewModels = visible.Select(t => new TargetViewModel
            {
                Target = t,
                IsPinned = !string.IsNullOrWhiteSpace(pinnedEntryId) &&
                           string.Equals(t.Id, pinnedEntryId, StringComparison.OrdinalIgnoreCase)
            }).ToList();

            TargetsListBox.ItemsSource = viewModels;

            if (viewModels.Count == 0)
            {
                EmptyListText.Text = LocalizationManager.T("NoTargetsFound");
                EmptyListText.Visibility = Visibility.Visible;
                BootButton.IsEnabled = false;
            }
            else
            {
                EmptyListText.Visibility = Visibility.Collapsed;
                TargetViewModel? preferred =
                    viewModels.FirstOrDefault(v => previouslySelected != null && ReferenceEquals(v.Target, previouslySelected))
                    ?? viewModels.FirstOrDefault(v => v.IsPinned)
                    ?? viewModels.FirstOrDefault(v => !v.Target.IsCurrentWindows)
                    ?? viewModels[0];
                TargetsListBox.SelectedItem = preferred;
                BootButton.IsEnabled = _report?.IsUefi == true;
            }
        }

        private void ShowAllButton_Click(object sender, RoutedEventArgs e)
        {
            _showAllTargets = !_showAllTargets;
            ShowTargets();
        }

        private void TargetsListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
                return;

            if (ItemsControl.ContainerFromElement(TargetsListBox, e.OriginalSource as DependencyObject) is ListBoxItem item &&
                item.DataContext is TargetViewModel)
            {
                ExecuteBootForSelected();
            }
        }

        private void BootButton_Click(object sender, RoutedEventArgs e)
        {
            ExecuteBootForSelected();
        }

        private void ExecuteBootForSelected()
        {
            if (TargetsListBox.SelectedItem is not TargetViewModel vm)
                return;

            BootTarget target = vm.Target;
            bool createIfMissing = !target.IsRegisteredInUefi;

            if (createIfMissing)
            {
                string bitLockerNote = _report?.BitLockerActive == true
                    ? LocalizationManager.T("ConfirmBitLockerWarning")
                    : string.Empty;

                bool confirmedCreate = DarkDialogWindow.Confirm(
                    this,
                    LocalizationManager.T("ConfirmCreateEntryTitle"),
                    LocalizationManager.Format(
                        "ConfirmCreateEntryBody",
                        target.EfiPath,
                        target.DeviceString,
                        target.DisplayName,
                        bitLockerNote),
                    isDangerOrWarning: true);

                if (!confirmedCreate)
                    return;
            }
            else
            {
                bool confirmedBoot = DarkDialogWindow.Confirm(
                    this,
                    LocalizationManager.T("ConfirmBootTitle"),
                    LocalizationManager.Format("ConfirmBootBody", target.DisplayName));

                if (!confirmedBoot)
                    return;
            }

            if (!BootManager.BootToTarget(target, allowCreateEntry: createIfMissing, forceCloseApps: false, out string? error))
            {
                DarkDialogWindow.Info(
                    this,
                    LocalizationManager.T("BootFailedTitle"),
                    LocalizationManager.Format("BootFailedBody", error ?? "Unknown error"),
                    isError: true);
                return;
            }

            Application.Current.Shutdown();
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            LoadSystemState(ProtectedConfigStore.LoadSettings());
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            OpenSettingsDialog(initialTabIndex: 0);
        }

        private void CompatibilityButton_Click(object sender, RoutedEventArgs e)
        {
            OpenSettingsDialog(initialTabIndex: 1);
        }

        private void OpenSettingsDialog(int initialTabIndex = 0)
        {
            var settingsWin = new SettingsWindow(_targets, initialTabIndex) { Owner = this };
            settingsWin.ShowDialog();
            ApplyLocalizationAndReload();
        }

        private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
                DragMove();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
