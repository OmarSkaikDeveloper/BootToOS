using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using BootToOS.Boot;
using BootToOS.Interop;
using BootToOS.Localization;
using BootToOS.Security;
using BootToOS.Service;

namespace BootToOS
{
    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            // Harden native DLL probing order before loading any UI/system modules.
            try
            {
                NativeMethods.SetDefaultDllDirectories(
                    NativeMethods.LOAD_LIBRARY_SEARCH_SYSTEM32 |
                    NativeMethods.LOAD_LIBRARY_SEARCH_APPLICATION_DIR);
            }
            catch
            {
                // Best-effort on older environments.
            }

            LocalizationManager.Initialize();

            if (HasArg(args, "--service"))
            {
                WindowsServiceHost.Run();
                return;
            }

            bool silent = HasArg(args, "--silent");

            if (HasArg(args, "--install-in-place"))
            {
                ServiceInstaller.Install(silent, inPlace: true, enableLockScreen: true);
                return;
            }

            if (HasArg(args, "--install"))
            {
                ServiceInstaller.Install(silent, inPlace: false, enableLockScreen: true);
                return;
            }

            if (HasArg(args, "--uninstall-service-only"))
            {
                ServiceInstaller.Uninstall(silent, serviceOnly: true);
                return;
            }

            if (HasArg(args, "--uninstall"))
            {
                ServiceInstaller.Uninstall(silent, serviceOnly: false);
                return;
            }

            if (HasArg(args, "--boot-pinned"))
            {
                RunPinnedBoot(autoConfirm: HasArg(args, "--yes"));
                return;
            }

            bool isWinlogonListener = HasArg(args, "--winlogon-listener");
            bool openSettings = HasArg(args, "--settings");

            var app = new App(isWinlogonListener, openSettings);
            app.InitializeComponent();
            app.Run();
        }

        private static void RunPinnedBoot(bool autoConfirm)
        {
            BootSettings settings = ProtectedConfigStore.LoadSettings();
            IReadOnlyList<BootTarget> targets = BootManager.DiscoverAllTargets(out _);
            BootTarget? target = targets.FirstOrDefault(t =>
                !string.IsNullOrWhiteSpace(settings.PinnedEntryId) &&
                string.Equals(t.Id, settings.PinnedEntryId, StringComparison.OrdinalIgnoreCase));

            if (target == null)
            {
                var app = new App(isWinlogonListener: false, openSettingsOnLoad: false);
                app.InitializeComponent();
                app.Run();
                return;
            }

            if (!autoConfirm)
            {
                MessageBoxResult confirm = MessageBox.Show(
                    LocalizationManager.Format("ConfirmBootBody", target.DisplayName),
                    LocalizationManager.T("ConfirmBootTitle"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (confirm != MessageBoxResult.Yes)
                    return;
            }

            if (!BootManager.BootToTarget(target, allowCreateEntry: !target.IsRegisteredInUefi, forceCloseApps: false, out string? error))
            {
                MessageBox.Show(
                    LocalizationManager.Format("BootFailedBody", error ?? "Unknown error"),
                    LocalizationManager.T("BootFailedTitle"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                Environment.ExitCode = 1;
            }
        }

        private static bool HasArg(string[] args, string flag)
        {
            return args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));
        }
    }
}
