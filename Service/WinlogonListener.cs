using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using BootToOS.Boot;
using BootToOS.Interop;
using BootToOS.Security;
using BootToOS.UI;

namespace BootToOS.Service
{
    /// <summary>
    /// Runs strictly inside winsta0\winlogon on the active physical console session,
    /// listening for the configured hotkey (default: Ctrl+Shift+Alt+O).
    /// </summary>
    internal sealed class WinlogonListener : IDisposable
    {
        private const int HotkeyId = 0xB007;

        private readonly uint _sessionId;
        private readonly HwndSource _hwndSource;
        private readonly DispatcherTimer _watchdogTimer;
        private readonly uint _hotkeyModifiers;
        private readonly uint _hotkeyVirtualKey;

        private bool _hotkeyRegistered;
        private bool _loggedRegisterFailure;
        private ConfirmBootWindow? _activeDialog;
        private bool _disposed;

        public WinlogonListener()
        {
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            _sessionId = (uint)Process.GetCurrentProcess().SessionId;

            BootSettings settings = ProtectedConfigStore.LoadSettings();
            _hotkeyModifiers = settings.HotkeyModifiers | NativeMethods.MOD_NOREPEAT;
            _hotkeyVirtualKey = settings.HotkeyVirtualKey;

            var parameters = new HwndSourceParameters("BootToOSWinlogonHotkeySink")
            {
                Width = 0,
                Height = 0,
                PositionX = 0,
                PositionY = 0,
                WindowStyle = unchecked((int)0x80000000) // WS_POPUP
            };

            _hwndSource = new HwndSource(parameters);
            _hwndSource.AddHook(WndProc);

            TryRegisterHotkey();

            _watchdogTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _watchdogTimer.Tick += WatchdogTimer_Tick;
            _watchdogTimer.Start();
        }

        private void TryRegisterHotkey()
        {
            if (_hotkeyRegistered || _hwndSource.Handle == IntPtr.Zero)
                return;

            _hotkeyRegistered = NativeMethods.RegisterHotKey(
                _hwndSource.Handle,
                HotkeyId,
                _hotkeyModifiers,
                _hotkeyVirtualKey);

            if (!_hotkeyRegistered && !_loggedRegisterFailure)
            {
                _loggedRegisterFailure = true;
                ProtectedConfigStore.WriteAuditLog(
                    $"Winlogon RegisterHotKey failed (mods=0x{_hotkeyModifiers:X}, vk=0x{_hotkeyVirtualKey:X}, err={Marshal.GetLastWin32Error()}).");
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
            {
                handled = true;
                OnHotkeyTriggered();
            }

            return IntPtr.Zero;
        }

        private void OnHotkeyTriggered()
        {
            BootSettings settings = ProtectedConfigStore.LoadSettings();
            if (!settings.LockScreenEnabled)
                return;

            if (!IsActuallyOnPhysicalLogonScreen())
                return;

            if (_activeDialog != null)
            {
                _activeDialog.Activate();
                return;
            }

            var dialog = new ConfirmBootWindow();
            _activeDialog = dialog;
            dialog.Closed += (_, _) =>
            {
                if (ReferenceEquals(_activeDialog, dialog))
                    _activeDialog = null;
            };
            dialog.Show();
            dialog.Activate();
        }

        private bool IsActuallyOnPhysicalLogonScreen()
        {
            uint activeConsole = NativeMethods.WTSGetActiveConsoleSessionId();
            return _sessionId == activeConsole &&
                   SessionInspector.IsPhysicalConsoleSession(_sessionId) &&
                   SessionInspector.IsLogonUIRunningInSession(_sessionId) &&
                   SessionInspector.IsInputDesktopWinlogon();
        }

        private void WatchdogTimer_Tick(object? sender, EventArgs e)
        {
            uint activeConsole = NativeMethods.WTSGetActiveConsoleSessionId();
            BootSettings settings = ProtectedConfigStore.LoadSettings();

            if (!settings.LockScreenEnabled ||
                _sessionId != activeConsole ||
                !SessionInspector.IsLogonUIRunningInSession(_sessionId))
            {
                Dispose();
                Application.Current.Shutdown();
                return;
            }

            if (!_hotkeyRegistered)
                TryRegisterHotkey();
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            _watchdogTimer.Stop();

            if (_activeDialog != null)
            {
                try { _activeDialog.Close(); } catch { }
                _activeDialog = null;
            }

            if (_hotkeyRegistered && _hwndSource.Handle != IntPtr.Zero)
            {
                NativeMethods.UnregisterHotKey(_hwndSource.Handle, HotkeyId);
                _hotkeyRegistered = false;
            }

            _hwndSource.RemoveHook(WndProc);
            _hwndSource.Dispose();
        }
    }
}
