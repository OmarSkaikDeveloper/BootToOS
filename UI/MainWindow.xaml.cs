using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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

            public string StatusBadge
            {
                get
                {
                    if (Target.IsCurrentWindows)
                        return LocalizationManager.T("BadgeCurrentOs");
                    if (Target.IsRegisteredInUefi)
                        return LocalizationManager.T("BadgeRegistered");
                    return LocalizationManager.T("BadgeDiscovered");
                }
            }
        }

        private FirmwareCompatibilityReport? _report;
        private IReadOnlyList<BootTarget> _targets = Array.Empty<BootTarget>();

        public MainWindow(bool openSettingsOnLoad = false)
        {
            InitializeComponent();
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
            _report = BootManager.GetCompatibilityReport(serviceInstalled, serviceRunning);

            UefiStatusBadge.Text = _report.IsUefi
                ? LocalizationManager.T("StatusUefiOk")
                : LocalizationManager.T("StatusBiosUnsupported");

            SecureBootStatusBadge.Text = _report.SecureBootEnabled == true
                ? LocalizationManager.T("StatusSecureBootOn")
                : LocalizationManager.T("StatusSecureBootOff");

            ServiceStatusBadge.Text = (settings.LockScreenEnabled && serviceRunning)
                ? LocalizationManager.T("StatusServiceOn")
                : LocalizationManager.T("StatusServiceOff");

            _targets = BootManager.DiscoverAllTargets(out _);
            List<TargetViewModel> viewModels = _targets.Select(t => new TargetViewModel
            {
                Target = t,
                IsPinned = !string.IsNullOrWhiteSpace(settings.PinnedEntryId) &&
                           string.Equals(t.Id, settings.PinnedEntryId, StringComparison.OrdinalIgnoreCase)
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
                TargetViewModel? preferred = viewModels.FirstOrDefault(v => v.IsPinned)
                    ?? viewModels.FirstOrDefault(v => !v.Target.IsCurrentWindows)
                    ?? viewModels[0];
                TargetsListBox.SelectedItem = preferred;
                BootButton.IsEnabled = _report.IsUefi;
            }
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
