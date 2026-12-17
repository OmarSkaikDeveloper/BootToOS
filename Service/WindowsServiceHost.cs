using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using BootToOS.Boot;
using BootToOS.Interop;
using BootToOS.Security;

namespace BootToOS.Service
{
    /// <summary>
    /// Windows Service (LocalSystem) that monitors console sessions and spawns the Winlogon listener
    /// ONLY when LockScreenEnabled is explicitly turned on and LogonUI is active on the physical console.
    /// </summary>
    internal static class WindowsServiceHost
    {
        private static NativeMethods.ServiceMainProc? _serviceMainDelegate;
        private static NativeMethods.ServiceControlHandlerEx? _ctrlHandlerDelegate;
        private static IntPtr _serviceStatusHandle = IntPtr.Zero;
        private static NativeMethods.SERVICE_STATUS _serviceStatus;

        private static readonly ManualResetEventSlim _stopEvent = new(false);
        private static readonly AutoResetEvent _wakeEvent = new(false);

        // The service control handler runs on a different thread than ServiceMain; both report status.
        private static readonly object _statusLock = new();

        private static Process? _listenerProcess;
        private static uint _listenerSessionId = 0xFFFFFFFF;

        // If the listener keeps exiting right after start, wait before relaunching instead of looping forever.
        private const int MaxQuickRestarts = 5;
        private static readonly TimeSpan QuickRestartWindow = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan RestartBackoff = TimeSpan.FromMinutes(2);
        private static readonly System.Collections.Generic.Queue<DateTime> _recentLaunchesUtc = new();
        private static DateTime _noLaunchBeforeUtc = DateTime.MinValue;

        private static void ReportStatus(uint state, uint controlsAccepted, uint checkPoint, uint waitHint)
        {
            lock (_statusLock)
            {
                _serviceStatus.dwCurrentState = state;
                _serviceStatus.dwControlsAccepted = controlsAccepted;
                _serviceStatus.dwCheckPoint = checkPoint;
                _serviceStatus.dwWaitHint = waitHint;
                NativeMethods.SetServiceStatus(_serviceStatusHandle, ref _serviceStatus);
            }
        }

        public static void Run()
        {
            _serviceMainDelegate = ServiceMain;
            IntPtr serviceNamePtr = Marshal.StringToHGlobalUni(ServiceInstaller.ServiceName);

            try
            {
                var table = new NativeMethods.SERVICE_TABLE_ENTRYW[]
                {
                    new() { lpServiceName = serviceNamePtr, lpServiceProc = _serviceMainDelegate },
                    new() { lpServiceName = IntPtr.Zero, lpServiceProc = null }
                };

                if (!NativeMethods.StartServiceCtrlDispatcherW(table))
                {
                    ProtectedConfigStore.WriteAuditLog($"StartServiceCtrlDispatcherW failed: {Marshal.GetLastWin32Error()}");
                }
            }
            finally
            {
                Marshal.FreeHGlobal(serviceNamePtr);
            }
        }

        private static void ServiceMain(uint argc, IntPtr argv)
        {
            _ctrlHandlerDelegate = ControlHandler;
            _serviceStatusHandle = NativeMethods.RegisterServiceCtrlHandlerExW(
                ServiceInstaller.ServiceName,
                _ctrlHandlerDelegate,
                IntPtr.Zero);

            if (_serviceStatusHandle == IntPtr.Zero)
            {
                ProtectedConfigStore.WriteAuditLog($"RegisterServiceCtrlHandlerExW failed: {Marshal.GetLastWin32Error()}");
                return;
            }

            lock (_statusLock)
            {
                _serviceStatus = new NativeMethods.SERVICE_STATUS
                {
                    dwServiceType = NativeMethods.SERVICE_WIN32_OWN_PROCESS
                };
            }
            ReportStatus(NativeMethods.SERVICE_START_PENDING, 0, 1, 3000);

            EnableServicePrivileges();

            ReportStatus(
                NativeMethods.SERVICE_RUNNING,
                NativeMethods.SERVICE_ACCEPT_STOP |
                NativeMethods.SERVICE_ACCEPT_SHUTDOWN |
                NativeMethods.SERVICE_ACCEPT_SESSIONCHANGE |
                NativeMethods.SERVICE_ACCEPT_POWEREVENT,
                0,
                0);

            ProtectedConfigStore.WriteAuditLog("BootToOSService started.");

            try
            {
                RunMonitorLoop();
            }
            catch (Exception ex)
            {
                ProtectedConfigStore.WriteAuditLog($"Service loop exception: {ex.Message}");
            }
            finally
            {
                StopListenerProcess();

                ReportStatus(NativeMethods.SERVICE_STOPPED, 0, 0, 0);

                ProtectedConfigStore.WriteAuditLog("BootToOSService stopped.");
            }
        }

        private static uint ControlHandler(uint control, uint eventType, IntPtr eventData, IntPtr context)
        {
            switch (control)
            {
                case NativeMethods.SERVICE_CONTROL_STOP:
                case NativeMethods.SERVICE_CONTROL_SHUTDOWN:
                    ReportStatus(NativeMethods.SERVICE_STOP_PENDING, 0, 1, 3000);
                    _stopEvent.Set();
                    _wakeEvent.Set();
                    return NativeMethods.NO_ERROR;

                case NativeMethods.SERVICE_CONTROL_SESSIONCHANGE:
                case NativeMethods.SERVICE_CONTROL_POWEREVENT:
                    _wakeEvent.Set();
                    return NativeMethods.NO_ERROR;

                default:
                    return NativeMethods.ERROR_CALL_NOT_IMPLEMENTED;
            }
        }

        private static void RunMonitorLoop()
        {
            while (!_stopEvent.IsSet)
            {
                try
                {
                    SyncListenerWithConsoleState();
                }
                catch (Exception ex)
                {
                    ProtectedConfigStore.WriteAuditLog($"Service sync error: {ex.Message}");
                }

                // Session-change control wakes immediately; 2.5s fallback covers LogonUI transitions.
                _wakeEvent.WaitOne(2500);
            }
        }

        private static void SyncListenerWithConsoleState()
        {
            BootSettings settings = ProtectedConfigStore.LoadSettings();
            if (!settings.LockScreenEnabled)
            {
                StopListenerProcess();
                return;
            }

            uint activeSessionId = NativeMethods.WTSGetActiveConsoleSessionId();
            bool shouldListen =
                SessionInspector.IsPhysicalConsoleSession(activeSessionId) &&
                SessionInspector.IsLogonUIRunningInSession(activeSessionId);

            if (shouldListen)
            {
                bool needsLaunch =
                    _listenerProcess == null ||
                    _listenerProcess.HasExited ||
                    _listenerSessionId != activeSessionId;

                if (needsLaunch && DateTime.UtcNow >= _noLaunchBeforeUtc)
                {
                    StopListenerProcess();

                    DateTime now = DateTime.UtcNow;
                    while (_recentLaunchesUtc.Count > 0 && now - _recentLaunchesUtc.Peek() > QuickRestartWindow)
                        _recentLaunchesUtc.Dequeue();

                    if (_recentLaunchesUtc.Count >= MaxQuickRestarts)
                    {
                        _noLaunchBeforeUtc = now + RestartBackoff;
                        _recentLaunchesUtc.Clear();
                        ProtectedConfigStore.WriteAuditLog(
                            $"Winlogon listener exited {MaxQuickRestarts} times within {QuickRestartWindow.TotalSeconds:0}s; waiting {RestartBackoff.TotalMinutes:0} min before relaunching.");
                        return;
                    }

                    _recentLaunchesUtc.Enqueue(now);
                    LaunchListenerInWinlogon(activeSessionId);
                }
            }
            else
            {
                StopListenerProcess();
            }
        }

        private static void LaunchListenerInWinlogon(uint sessionId)
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exePath))
                return;

            if (!AclHelper.IsPathAdminProtected(exePath, out string reason))
            {
                ProtectedConfigStore.WriteAuditLog($"Refused to launch Winlogon listener from unsafe path '{exePath}': {reason}");
                return;
            }

            IntPtr hProcessToken = IntPtr.Zero;
            IntPtr hDupToken = IntPtr.Zero;
            IntPtr hEnv = IntPtr.Zero;

            try
            {
                uint desiredAccess =
                    NativeMethods.TOKEN_ASSIGN_PRIMARY |
                    NativeMethods.TOKEN_DUPLICATE |
                    NativeMethods.TOKEN_QUERY |
                    NativeMethods.TOKEN_ADJUST_DEFAULT |
                    NativeMethods.TOKEN_ADJUST_SESSIONID |
                    NativeMethods.TOKEN_ADJUST_PRIVILEGES;

                if (!NativeMethods.OpenProcessToken(NativeMethods.GetCurrentProcess(), desiredAccess, out hProcessToken))
                {
                    ProtectedConfigStore.WriteAuditLog($"OpenProcessToken failed: {Marshal.GetLastWin32Error()}");
                    return;
                }

                if (!NativeMethods.DuplicateTokenEx(
                    hProcessToken,
                    NativeMethods.MAXIMUM_ALLOWED,
                    IntPtr.Zero,
                    NativeMethods.SECURITY_IMPERSONATION_LEVEL.SecurityImpersonation,
                    NativeMethods.TOKEN_TYPE.TokenPrimary,
                    out hDupToken))
                {
                    ProtectedConfigStore.WriteAuditLog($"DuplicateTokenEx failed: {Marshal.GetLastWin32Error()}");
                    return;
                }

                if (!NativeMethods.SetTokenInformation(
                    hDupToken,
                    NativeMethods.TOKEN_INFORMATION_CLASS.TokenSessionId,
                    ref sessionId,
                    sizeof(uint)))
                {
                    ProtectedConfigStore.WriteAuditLog($"SetTokenInformation failed: {Marshal.GetLastWin32Error()}");
                    return;
                }

                // Strip high-risk privileges not needed by the Winlogon UI listener.
                RemovePrivilege(hDupToken, "SeTcbPrivilege");
                RemovePrivilege(hDupToken, "SeAssignPrimaryTokenPrivilege");
                RemovePrivilege(hDupToken, "SeCreateTokenPrivilege");
                RemovePrivilege(hDupToken, "SeDebugPrivilege");
                RemovePrivilege(hDupToken, "SeLoadDriverPrivilege");
                RemovePrivilege(hDupToken, "SeTakeOwnershipPrivilege");

                NativeMethods.CreateEnvironmentBlock(out hEnv, hDupToken, false);

                var si = new NativeMethods.STARTUPINFOW
                {
                    cb = Marshal.SizeOf<NativeMethods.STARTUPINFOW>(),
                    lpDesktop = @"winsta0\winlogon",
                    dwFlags = NativeMethods.STARTF_USESHOWWINDOW,
                    wShowWindow = NativeMethods.SW_HIDE
                };

                string cmdLine = $"\"{exePath}\" --winlogon-listener";
                string? workDir = Path.GetDirectoryName(exePath);

                if (!NativeMethods.CreateProcessAsUserW(
                    hDupToken,
                    exePath,
                    cmdLine,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    false,
                    NativeMethods.CREATE_UNICODE_ENVIRONMENT | NativeMethods.NORMAL_PRIORITY_CLASS,
                    hEnv,
                    workDir,
                    ref si,
                    out var pi))
                {
                    ProtectedConfigStore.WriteAuditLog($"CreateProcessAsUserW failed: {Marshal.GetLastWin32Error()}");
                    return;
                }

                NativeMethods.CloseHandle(pi.hThread);
                try
                {
                    // Look the process up while our handle (pi.hProcess) still keeps its ID from being reused,
                    // so the ID can never point at an unrelated process that started later.
                    _listenerProcess = Process.GetProcessById((int)pi.dwProcessId);
                }
                finally
                {
                    NativeMethods.CloseHandle(pi.hProcess);
                }
                _listenerSessionId = sessionId;
                ProtectedConfigStore.WriteAuditLog($"Launched Winlogon listener (PID {pi.dwProcessId}) in session {sessionId}.");
            }
            catch (Exception ex)
            {
                ProtectedConfigStore.WriteAuditLog($"LaunchListenerInWinlogon exception: {ex.Message}");
            }
            finally
            {
                if (hEnv != IntPtr.Zero) NativeMethods.DestroyEnvironmentBlock(hEnv);
                if (hDupToken != IntPtr.Zero) NativeMethods.CloseHandle(hDupToken);
                if (hProcessToken != IntPtr.Zero) NativeMethods.CloseHandle(hProcessToken);
            }
        }

        private static void StopListenerProcess()
        {
            if (_listenerProcess == null)
                return;

            try
            {
                if (!_listenerProcess.HasExited)
                {
                    _listenerProcess.Kill(entireProcessTree: true);
                    _listenerProcess.WaitForExit(1500);
                }
            }
            catch
            {
                // Ignore if already exited.
            }
            finally
            {
                _listenerProcess.Dispose();
                _listenerProcess = null;
                _listenerSessionId = 0xFFFFFFFF;
            }
        }

        private static void EnableServicePrivileges()
        {
            if (!NativeMethods.OpenProcessToken(
                NativeMethods.GetCurrentProcess(),
                NativeMethods.TOKEN_ADJUST_PRIVILEGES | NativeMethods.TOKEN_QUERY,
                out IntPtr hToken))
            {
                return;
            }

            try
            {
                SetPrivilege(hToken, "SeTcbPrivilege", NativeMethods.SE_PRIVILEGE_ENABLED);
                SetPrivilege(hToken, "SeAssignPrimaryTokenPrivilege", NativeMethods.SE_PRIVILEGE_ENABLED);
                SetPrivilege(hToken, "SeIncreaseQuotaPrivilege", NativeMethods.SE_PRIVILEGE_ENABLED);
                SetPrivilege(hToken, "SeSystemEnvironmentPrivilege", NativeMethods.SE_PRIVILEGE_ENABLED);
            }
            finally
            {
                NativeMethods.CloseHandle(hToken);
            }
        }

        private static void RemovePrivilege(IntPtr hToken, string privilegeName)
        {
            SetPrivilege(hToken, privilegeName, NativeMethods.SE_PRIVILEGE_REMOVED);
        }

        private static void SetPrivilege(IntPtr hToken, string privilegeName, uint attribute)
        {
            if (!NativeMethods.LookupPrivilegeValueW(null, privilegeName, out var luid))
                return;

            var tp = new NativeMethods.TOKEN_PRIVILEGES
            {
                PrivilegeCount = 1,
                Privileges = new NativeMethods.LUID_AND_ATTRIBUTES
                {
                    Luid = luid,
                    Attributes = attribute
                }
            };

            NativeMethods.AdjustTokenPrivileges(hToken, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
        }
    }
}
