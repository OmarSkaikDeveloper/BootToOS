using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using BootToOS.Interop;

namespace BootToOS.Boot
{
    /// <summary>
    /// Inspects Windows console sessions, LogonUI/Winlogon state, and open desktop windows.
    /// </summary>
    internal static class SessionInspector
    {
        private static readonly HashSet<string> IgnoredShellProcesses = new(StringComparer.OrdinalIgnoreCase)
        {
            "TextInputHost",
            "WindowsInputExperience",
            "ShellExperienceHost",
            "StartMenuExperienceHost",
            "SearchHost",
            "SearchApp",
            "SearchUI",
            "LockApp",
            "LogonUI",
            "BootToOS",
            "FydeOSBoot",
            "dwm",
            "csrss",
            "ShellHost"
        };

        private static readonly HashSet<string> IgnoredShellClasses = new(StringComparer.OrdinalIgnoreCase)
        {
            "Progman",
            "WorkerW",
            "Shell_TrayWnd",
            "Shell_SecondaryTrayWnd",
            "NotifyIconOverflowWindow",
            "TopLevelWindowForOverflowXamlSink",
            "ForegroundStaging",
            "ApplicationManager_DesktopShellWindow"
        };

        public static bool IsPhysicalConsoleSession(uint sessionId)
        {
            if (sessionId == 0xFFFFFFFF || sessionId == 0)
                return false;

            if (!NativeMethods.WTSQuerySessionInformationW(
                IntPtr.Zero,
                sessionId,
                NativeMethods.WTS_INFO_CLASS.WTSClientProtocolType,
                out IntPtr buffer,
                out uint bytesReturned))
            {
                return false;
            }

            try
            {
                if (bytesReturned >= 2 && buffer != IntPtr.Zero)
                {
                    ushort protocolType = (ushort)Marshal.ReadInt16(buffer);
                    return protocolType == 0; // 0 = Console, 2 = RDP
                }
            }
            finally
            {
                NativeMethods.WTSFreeMemory(buffer);
            }

            return false;
        }

        public static bool IsLogonUIRunningInSession(uint sessionId)
        {
            if (sessionId == 0xFFFFFFFF || sessionId == 0)
                return false;

            Process[] processes = Process.GetProcessesByName("LogonUI");
            try
            {
                foreach (Process proc in processes)
                {
                    try
                    {
                        // A name match alone is not enough: any user can start a program called LogonUI.exe.
                        // Only the real one (System32\LogonUI.exe running as SYSTEM) counts.
                        if ((uint)proc.SessionId == sessionId && !proc.HasExited && IsGenuineLogonUI(proc.Id))
                            return true;
                    }
                    catch
                    {
                        // Ignore exited processes.
                    }
                }
            }
            finally
            {
                foreach (Process proc in processes)
                    proc.Dispose();
            }

            return false;
        }

        /// <summary>True when the process is %SystemRoot%\System32\LogonUI.exe and runs as LocalSystem.</summary>
        internal static bool IsGenuineLogonUI(int processId)
        {
            IntPtr hProcess = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
            if (hProcess == IntPtr.Zero)
                return false;

            IntPtr hToken = IntPtr.Zero;
            try
            {
                var buffer = new StringBuilder(1024);
                uint size = (uint)buffer.Capacity;
                if (!NativeMethods.QueryFullProcessImageNameW(hProcess, 0, buffer, ref size))
                    return false;

                string expected = System.IO.Path.Combine(Environment.SystemDirectory, "LogonUI.exe");
                if (!string.Equals(buffer.ToString(), expected, StringComparison.OrdinalIgnoreCase))
                    return false;

                if (!NativeMethods.OpenProcessToken(hProcess, NativeMethods.TOKEN_QUERY, out hToken))
                    return false;

                using var identity = new System.Security.Principal.WindowsIdentity(hToken);
                return identity.User != null &&
                       identity.User.IsWellKnown(System.Security.Principal.WellKnownSidType.LocalSystemSid);
            }
            catch
            {
                return false;
            }
            finally
            {
                if (hToken != IntPtr.Zero) NativeMethods.CloseHandle(hToken);
                NativeMethods.CloseHandle(hProcess);
            }
        }

        public static bool IsInputDesktopWinlogon()
        {
            IntPtr hDesktop = NativeMethods.OpenInputDesktop(0, false, NativeMethods.DESKTOP_READOBJECTS);
            if (hDesktop == IntPtr.Zero)
                return false;

            try
            {
                var nameBuffer = new StringBuilder(128);
                if (NativeMethods.GetUserObjectInformationW(
                    hDesktop,
                    NativeMethods.UOI_NAME,
                    nameBuffer,
                    (uint)(nameBuffer.Capacity * 2),
                    out _))
                {
                    return string.Equals(nameBuffer.ToString(), "Winlogon", StringComparison.OrdinalIgnoreCase);
                }
            }
            finally
            {
                NativeMethods.CloseDesktop(hDesktop);
            }

            return false;
        }

        public static List<string> GetLoggedInUserSessions()
        {
            var users = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (!NativeMethods.WTSEnumerateSessions(
                IntPtr.Zero,
                0,
                1,
                out IntPtr pSessionInfo,
                out uint count))
            {
                return users;
            }

            try
            {
                int structSize = Marshal.SizeOf<NativeMethods.WTS_SESSION_INFO>();
                for (int i = 0; i < count; i++)
                {
                    IntPtr current = IntPtr.Add(pSessionInfo, i * structSize);
                    var info = Marshal.PtrToStructure<NativeMethods.WTS_SESSION_INFO>(current);

                    if (info.SessionId == 0)
                        continue;

                    if (info.State != NativeMethods.WTS_CONNECTSTATE_CLASS.WTSActive &&
                        info.State != NativeMethods.WTS_CONNECTSTATE_CLASS.WTSDisconnected &&
                        info.State != NativeMethods.WTS_CONNECTSTATE_CLASS.WTSConnected)
                    {
                        continue;
                    }

                    if (NativeMethods.WTSQuerySessionInformationW(
                        IntPtr.Zero,
                        info.SessionId,
                        NativeMethods.WTS_INFO_CLASS.WTSUserName,
                        out IntPtr pUserName,
                        out uint bytesReturned))
                    {
                        try
                        {
                            if (bytesReturned > 2 && pUserName != IntPtr.Zero)
                            {
                                string? userName = Marshal.PtrToStringUni(pUserName)?.Trim();
                                if (!string.IsNullOrWhiteSpace(userName) && seen.Add(userName))
                                    users.Add(userName);
                            }
                        }
                        finally
                        {
                            NativeMethods.WTSFreeMemory(pUserName);
                        }
                    }
                }
            }
            finally
            {
                NativeMethods.WTSFreeMemory(pSessionInfo);
            }

            return users;
        }

        public static List<OpenAppInfo> GetOpenUserApps()
        {
            var apps = new List<OpenAppInfo>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            IntPtr hDefaultDesktop = NativeMethods.OpenDesktopW(
                "Default",
                0,
                false,
                NativeMethods.DESKTOP_READOBJECTS | NativeMethods.DESKTOP_ENUMERATE);

            if (hDefaultDesktop == IntPtr.Zero)
                return apps;

            try
            {
                NativeMethods.EnumDesktopWindowsDelegate callback = (hwnd, _) =>
                {
                    try
                    {
                        if (!NativeMethods.IsWindowVisible(hwnd))
                            return true;

                        int textLen = NativeMethods.GetWindowTextLengthW(hwnd);
                        if (textLen <= 0)
                            return true;

                        long exStyle = NativeMethods.GetWindowLongPtrW(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
                        if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0 &&
                            (exStyle & NativeMethods.WS_EX_APPWINDOW) == 0)
                        {
                            return true;
                        }

                        if (!NativeMethods.GetWindowRect(hwnd, out var rect) ||
                            (rect.Right - rect.Left) <= 0 ||
                            (rect.Bottom - rect.Top) <= 0)
                        {
                            return true;
                        }

                        var classSb = new StringBuilder(256);
                        NativeMethods.GetClassNameW(hwnd, classSb, classSb.Capacity);
                        string className = classSb.ToString();
                        if (IgnoredShellClasses.Contains(className))
                            return true;

                        var titleSb = new StringBuilder(textLen + 1);
                        NativeMethods.GetWindowTextW(hwnd, titleSb, titleSb.Capacity);
                        string title = titleSb.ToString().Trim();
                        if (string.IsNullOrWhiteSpace(title))
                            return true;

                        NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
                        if (pid == 0)
                            return true;

                        string processName;
                        string displayName;
                        try
                        {
                            using var proc = Process.GetProcessById((int)pid);
                            processName = proc.ProcessName;
                            try
                            {
                                string? desc = proc.MainModule?.FileVersionInfo.FileDescription?.Trim();
                                displayName = !string.IsNullOrWhiteSpace(desc) ? desc : processName;
                            }
                            catch
                            {
                                displayName = processName;
                            }
                        }
                        catch
                        {
                            return true;
                        }

                        if (IgnoredShellProcesses.Contains(processName))
                            return true;

                        if (string.Equals(processName, "explorer", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(className, "CabinetWClass", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(className, "ExploreWClass", StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }

                        int dwmHr = NativeMethods.DwmGetWindowAttribute(
                            hwnd,
                            NativeMethods.DWMWA_CLOAKED,
                            out int cloaked,
                            sizeof(int));

                        if (dwmHr == 0 && cloaked != 0)
                        {
                            if ((cloaked & (NativeMethods.DWM_CLOAKED_APP | NativeMethods.DWM_CLOAKED_INHERITED)) != 0)
                                return true;

                            if (string.Equals(processName, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(className, "Windows.UI.Core.CoreWindow", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(processName, "SystemSettings", StringComparison.OrdinalIgnoreCase))
                            {
                                return true;
                            }
                        }

                        if (string.Equals(processName, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
                            displayName = "Windows App";

                        string dedupeKey = $"{processName}|{title}";
                        if (seen.Add(dedupeKey))
                        {
                            apps.Add(new OpenAppInfo
                            {
                                ProcessName = processName,
                                DisplayName = displayName,
                                WindowTitle = title
                            });
                        }
                    }
                    catch
                    {
                        // Ignore windows that disappear during enumeration.
                    }

                    return true;
                };

                NativeMethods.EnumDesktopWindows(hDefaultDesktop, callback, IntPtr.Zero);
                GC.KeepAlive(callback);
            }
            finally
            {
                NativeMethods.CloseDesktop(hDefaultDesktop);
            }

            return apps;
        }
    }
}
