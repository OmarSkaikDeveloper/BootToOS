using System;
using System.Windows;
using System.Windows.Threading;
using BootToOS.Security;
using BootToOS.Service;
using BootToOS.UI;

namespace BootToOS
{
    public partial class App : Application
    {
        private readonly bool _isWinlogonListener;
        private readonly bool _openSettingsOnLoad;
        private WinlogonListener? _winlogonListener;

        public App() : this(false, false)
        {
        }

        public App(bool isWinlogonListener, bool openSettingsOnLoad = false)
        {
            _isWinlogonListener = isWinlogonListener;
            _openSettingsOnLoad = openSettingsOnLoad;
            UI.WheelScrolling.Register();
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            if (_isWinlogonListener)
            {
                // Fail-safe: never leave a hung or crashed window blocking LogonUI on Winlogon desktop.
                DispatcherUnhandledException += OnWinlogonDispatcherException;
                AppDomain.CurrentDomain.UnhandledException += OnWinlogonDomainException;
                _winlogonListener = new WinlogonListener();
                return;
            }

            var mainWindow = new MainWindow(_openSettingsOnLoad);
            MainWindow = mainWindow;
            mainWindow.Closed += (_, _) => Shutdown();
            mainWindow.Show();
        }

        private void OnWinlogonDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            e.Handled = true;
            ProtectedConfigStore.WriteAuditLog($"Winlogon UI exception caught safely: {e.Exception.Message}");
            _winlogonListener?.Dispose();
            Shutdown();
        }

        private void OnWinlogonDomainException(object sender, UnhandledExceptionEventArgs e)
        {
            if (e.ExceptionObject is Exception ex)
                ProtectedConfigStore.WriteAuditLog($"Winlogon domain exception: {ex.Message}");
            _winlogonListener?.Dispose();
            Environment.Exit(1);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _winlogonListener?.Dispose();
            _winlogonListener = null;
            base.OnExit(e);
        }
    }
}
