using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace BootToOS.Security
{
    internal enum PinState
    {
        NotSet,
        Set,
        Unreadable
    }

    internal sealed class BootSettings
    {
        public string Language { get; set; } = "auto"; // auto | en | ar
        public bool LockScreenEnabled { get; set; } = false;
        public bool ShowOpenAppsOnLockScreen { get; set; } = false;
        // Kept only so older registry values still load. The Lock Screen now always requires
        // the PIN and always hides open apps until it is entered (see LockScreenPolicy).
        public bool ShowAppsOnlyAfterPin { get; set; } = true;
        public bool RequirePinOnLockScreen { get; set; } = true;
        public bool ForceCloseAppsOnLockScreen { get; set; } = false;
        public uint HotkeyModifiers { get; set; } = 0x0001 | 0x0002 | 0x0004; // Alt + Ctrl + Shift
        public uint HotkeyVirtualKey { get; set; } = 0x4F; // 'O'
        public int DialogTimeoutSeconds { get; set; } = 30;
        public string PinnedEntryId { get; set; } = string.Empty;
        public List<string> CreatedEntries { get; set; } = new();
        public string LastBootTargetId { get; set; } = string.Empty;
        public string LastBootTargetName { get; set; } = string.Empty;
        public string LastBootAttemptUtc { get; set; } = string.Empty;
    }

    /// <summary>
    /// Stores non-sensitive settings in HKLM\SOFTWARE\BootToOS (Admins+SYSTEM write, Users read)
    /// and PIN hashes + lockout state in HKLM\SOFTWARE\BootToOS\Security (SYSTEM+Admins ONLY).
    /// </summary>
    internal static class ProtectedConfigStore
    {
        private const string RootSubKey = @"SOFTWARE\BootToOS";
        private const string SecuritySubKey = @"SOFTWARE\BootToOS\Security";

        public static readonly string DataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "BootToOS");

        public static readonly string BackupDirectory = Path.Combine(DataDirectory, "Backups");
        public static readonly string LogFilePath = Path.Combine(DataDirectory, "boottoos.log");

        private static readonly SecurityIdentifier SystemSid = new(WellKnownSidType.LocalSystemSid, null);
        private static readonly SecurityIdentifier AdminsSid = new(WellKnownSidType.BuiltinAdministratorsSid, null);
        private static readonly SecurityIdentifier UsersSid = new(WellKnownSidType.BuiltinUsersSid, null);

        // Serialises PIN checks and log writes across processes (the app, the service and the Lock-Screen dialog).
        private const string PinMutexName = @"Global\BootToOS.PinVerify";
        private const string LogMutexName = @"Global\BootToOS.AuditLog";
        private static readonly object LogLock = new();
        private static bool _dataDirectoryEnsured;

        /// <summary>Reads settings; on a read error returns safe defaults (for display only).</summary>
        public static BootSettings LoadSettings() => LoadSettingsCore(throwOnError: false);

        /// <summary>
        /// Reads settings for a read-modify-write. Throws on a read error, so a temporary failure can never
        /// write the defaults back over the user's real settings.
        /// </summary>
        public static BootSettings LoadSettingsForUpdate() => LoadSettingsCore(throwOnError: true);

        private static BootSettings LoadSettingsCore(bool throwOnError)
        {
            var settings = new BootSettings();
            try
            {
                using RegistryKey? key = Registry.LocalMachine.OpenSubKey(RootSubKey, writable: false);
                if (key == null)
                    return settings;

                settings.Language = (key.GetValue("Language") as string) ?? "auto";
                settings.LockScreenEnabled = Convert.ToInt32(key.GetValue("LockScreenEnabled", 0)) != 0;
                settings.ShowOpenAppsOnLockScreen = Convert.ToInt32(key.GetValue("ShowOpenAppsOnLockScreen", 0)) != 0;
                settings.ShowAppsOnlyAfterPin = Convert.ToInt32(key.GetValue("ShowAppsOnlyAfterPin", 1)) != 0;
                settings.RequirePinOnLockScreen = Convert.ToInt32(key.GetValue("RequirePinOnLockScreen", 1)) != 0;
                settings.ForceCloseAppsOnLockScreen = Convert.ToInt32(key.GetValue("ForceCloseAppsOnLockScreen", 0)) != 0;

                uint mods = unchecked((uint)Convert.ToInt32(key.GetValue("HotkeyModifiers", (int)(0x0001 | 0x0002 | 0x0004))));
                uint vk = unchecked((uint)Convert.ToInt32(key.GetValue("HotkeyVirtualKey", 0x4F)));
                settings.HotkeyModifiers = mods == 0 ? (0x0001 | 0x0002 | 0x0004) : mods;
                settings.HotkeyVirtualKey = vk == 0 ? 0x4Fu : vk;

                int timeout = Convert.ToInt32(key.GetValue("DialogTimeoutSeconds", 30));
                settings.DialogTimeoutSeconds = Math.Clamp(timeout, 10, 120);

                settings.PinnedEntryId = (key.GetValue("PinnedEntryId") as string) ?? string.Empty;
                if (key.GetValue("CreatedEntries") is string[] created)
                {
                    settings.CreatedEntries = created
                        .Where(s => !string.IsNullOrWhiteSpace(s))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }

                settings.LastBootTargetId = (key.GetValue("LastBootTargetId") as string) ?? string.Empty;
                settings.LastBootTargetName = (key.GetValue("LastBootTargetName") as string) ?? string.Empty;
                settings.LastBootAttemptUtc = (key.GetValue("LastBootAttemptUtc") as string) ?? string.Empty;
            }
            catch when (!throwOnError)
            {
                // Return safe defaults on read failure.
            }

            return settings;
        }

        public static void SaveSettings(BootSettings settings)
        {
            using RegistryKey key = OpenOrCreateRootKeyWithAcl();
            key.SetValue("Language", NormalizeLanguage(settings.Language), RegistryValueKind.String);
            key.SetValue("LockScreenEnabled", settings.LockScreenEnabled ? 1 : 0, RegistryValueKind.DWord);
            key.SetValue("ShowOpenAppsOnLockScreen", settings.ShowOpenAppsOnLockScreen ? 1 : 0, RegistryValueKind.DWord);
            key.SetValue("ShowAppsOnlyAfterPin", settings.ShowAppsOnlyAfterPin ? 1 : 0, RegistryValueKind.DWord);
            key.SetValue("RequirePinOnLockScreen", settings.RequirePinOnLockScreen ? 1 : 0, RegistryValueKind.DWord);
            key.SetValue("ForceCloseAppsOnLockScreen", settings.ForceCloseAppsOnLockScreen ? 1 : 0, RegistryValueKind.DWord);
            key.SetValue("HotkeyModifiers", unchecked((int)settings.HotkeyModifiers), RegistryValueKind.DWord);
            key.SetValue("HotkeyVirtualKey", unchecked((int)settings.HotkeyVirtualKey), RegistryValueKind.DWord);
            key.SetValue("DialogTimeoutSeconds", Math.Clamp(settings.DialogTimeoutSeconds, 10, 120), RegistryValueKind.DWord);
            key.SetValue("PinnedEntryId", settings.PinnedEntryId ?? string.Empty, RegistryValueKind.String);
            key.SetValue("CreatedEntries", settings.CreatedEntries.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), RegistryValueKind.MultiString);
            key.SetValue("LastBootTargetId", settings.LastBootTargetId ?? string.Empty, RegistryValueKind.String);
            key.SetValue("LastBootTargetName", settings.LastBootTargetName ?? string.Empty, RegistryValueKind.String);
            key.SetValue("LastBootAttemptUtc", settings.LastBootAttemptUtc ?? string.Empty, RegistryValueKind.String);
        }

        public static void RecordCreatedEntry(string identifier)
        {
            if (string.IsNullOrWhiteSpace(identifier))
                return;

            BootSettings settings = LoadSettingsForUpdate();
            if (!settings.CreatedEntries.Contains(identifier, StringComparer.OrdinalIgnoreCase))
            {
                settings.CreatedEntries.Add(identifier);
                SaveSettings(settings);
            }
        }

        public static void RemoveCreatedEntryRecord(string identifier)
        {
            if (string.IsNullOrWhiteSpace(identifier))
                return;

            BootSettings settings = LoadSettingsForUpdate();
            if (settings.CreatedEntries.RemoveAll(e => string.Equals(e, identifier, StringComparison.OrdinalIgnoreCase)) > 0)
            {
                if (string.Equals(settings.PinnedEntryId, identifier, StringComparison.OrdinalIgnoreCase))
                    settings.PinnedEntryId = string.Empty;
                SaveSettings(settings);
            }
        }

        public static void RecordLastBootAttempt(string identifier, string displayName)
        {
            BootSettings settings = LoadSettingsForUpdate();
            settings.LastBootTargetId = identifier;
            settings.LastBootTargetName = displayName;
            settings.LastBootAttemptUtc = DateTime.UtcNow.ToString("O");
            SaveSettings(settings);
        }

        public static bool HasConfiguredPin() => GetPinState() == PinState.Set;

        /// <summary>
        /// Distinguishes "no PIN was ever set" from "the PIN could not be read", so callers can fail closed.
        /// </summary>
        public static PinState GetPinState()
        {
            try
            {
                using RegistryKey? key = Registry.LocalMachine.OpenSubKey(SecuritySubKey, writable: false);
                if (key == null)
                    return PinState.NotSet;

                object? rawHash = key.GetValue("PinHash");
                object? rawSalt = key.GetValue("PinSalt");
                if (rawHash == null && rawSalt == null)
                    return PinState.NotSet;

                return rawHash is string hash && rawSalt is string salt &&
                       !string.IsNullOrWhiteSpace(hash) && !string.IsNullOrWhiteSpace(salt)
                    ? PinState.Set
                    : PinState.Unreadable;
            }
            catch
            {
                return PinState.Unreadable;
            }
        }

        public static void SetPin(string newPin)
        {
            (string hash, string salt) = PinSecurity.HashPin(newPin);
            using RegistryKey key = OpenOrCreateSecurityKeyWithAcl();
            key.SetValue("PinHash", hash, RegistryValueKind.String);
            key.SetValue("PinSalt", salt, RegistryValueKind.String);
            key.SetValue("FailedAttempts", 0, RegistryValueKind.DWord);
            key.SetValue("LockoutUntilUtcTicks", 0L, RegistryValueKind.QWord);
        }

        public static void ClearPin()
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(SecuritySubKey, writable: true);
            if (key == null)
                return;

            key.DeleteValue("PinHash", throwOnMissingValue: false);
            key.DeleteValue("PinSalt", throwOnMissingValue: false);
            key.SetValue("FailedAttempts", 0, RegistryValueKind.DWord);
            key.SetValue("LockoutUntilUtcTicks", 0L, RegistryValueKind.QWord);
        }

        public static TimeSpan GetRemainingLockout()
        {
            try
            {
                using RegistryKey? key = Registry.LocalMachine.OpenSubKey(SecuritySubKey, writable: false);
                if (key == null)
                    return TimeSpan.Zero;

                object? rawTicks = key.GetValue("LockoutUntilUtcTicks");
                if (rawTicks == null)
                    return TimeSpan.Zero;

                long untilTicks = Convert.ToInt64(rawTicks);
                if (untilTicks <= 0)
                    return TimeSpan.Zero;

                DateTime untilUtc = new(untilTicks, DateTimeKind.Utc);
                TimeSpan remaining = untilUtc - DateTime.UtcNow;
                return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
            }
            catch
            {
                return TimeSpan.Zero;
            }
        }

        public static (bool IsValid, TimeSpan LockoutRemaining, int FailedAttempts) VerifyPinWithLockout(string candidatePin)
        {
            // Two checks running at once (for example two Lock-Screen dialogs) must not both read the same
            // failure count and each write count+1, which would undercount failed attempts.
            using var mutex = new System.Threading.Mutex(false, PinMutexName);
            bool owned = false;
            try
            {
                try
                {
                    owned = mutex.WaitOne(TimeSpan.FromSeconds(10));
                }
                catch (System.Threading.AbandonedMutexException)
                {
                    owned = true; // the previous holder exited; the state in the registry is still consistent
                }

                if (!owned)
                    return (false, TimeSpan.FromSeconds(5), ReadFailedAttempts());

                return VerifyPinWithLockoutCore(candidatePin);
            }
            finally
            {
                if (owned)
                    mutex.ReleaseMutex();
            }
        }

        private static (bool IsValid, TimeSpan LockoutRemaining, int FailedAttempts) VerifyPinWithLockoutCore(string candidatePin)
        {
            TimeSpan activeLockout = GetRemainingLockout();
            if (activeLockout > TimeSpan.Zero)
            {
                int currentFailures = ReadFailedAttempts();
                return (false, activeLockout, currentFailures);
            }

            string? hash = null;
            string? salt = null;
            try
            {
                using RegistryKey? key = Registry.LocalMachine.OpenSubKey(SecuritySubKey, writable: false);
                hash = key?.GetValue("PinHash") as string;
                salt = key?.GetValue("PinSalt") as string;
            }
            catch
            {
                return (false, TimeSpan.Zero, 0);
            }

            bool ok = PinSecurity.VerifyPin(candidatePin, hash, salt);
            try
            {
                using RegistryKey secKey = OpenOrCreateSecurityKeyWithAcl();
                if (ok)
                {
                    secKey.SetValue("FailedAttempts", 0, RegistryValueKind.DWord);
                    secKey.SetValue("LockoutUntilUtcTicks", 0L, RegistryValueKind.QWord);
                    return (true, TimeSpan.Zero, 0);
                }

                int attempts = ReadFailedAttempts() + 1;
                secKey.SetValue("FailedAttempts", attempts, RegistryValueKind.DWord);

                TimeSpan lockout = PinSecurity.GetLockoutDuration(attempts);
                if (lockout > TimeSpan.Zero)
                {
                    long untilTicks = (DateTime.UtcNow + lockout).Ticks;
                    secKey.SetValue("LockoutUntilUtcTicks", untilTicks, RegistryValueKind.QWord);
                }

                return (false, lockout, attempts);
            }
            catch (Exception ex)
            {
                if (ok)
                    return (true, TimeSpan.Zero, 0);

                // The failed attempt could not be counted. Fail closed: make the user wait instead of
                // allowing unlimited fast guesses while the registry is not writable.
                WriteAuditLog($"Could not record a failed PIN attempt: {ex.Message}");
                return (false, TimeSpan.FromSeconds(30), ReadFailedAttempts());
            }
        }

        private static int ReadFailedAttempts()
        {
            try
            {
                using RegistryKey? key = Registry.LocalMachine.OpenSubKey(SecuritySubKey, writable: false);
                return Convert.ToInt32(key?.GetValue("FailedAttempts", 0) ?? 0);
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>
        /// Locks down C:\ProgramData\BootToOS once per process (not on every log line).
        /// </summary>
        public static void EnsureDataDirectory()
        {
            lock (LogLock)
            {
                if (_dataDirectoryEnsured)
                    return;
                AclHelper.EnsureAdminOnlyDirectory(DataDirectory);
                _dataDirectoryEnsured = true;
            }
        }

        /// <summary>
        /// Keeps one log entry on one line: line breaks in text that came from outside (for example a UEFI
        /// entry name or command output) cannot create fake log lines.
        /// </summary>
        internal static string SanitizeLogMessage(string? message)
        {
            if (string.IsNullOrEmpty(message))
                return string.Empty;

            var sb = new System.Text.StringBuilder(message.Length);
            foreach (char c in message)
            {
                if (c == '\r')
                    continue;
                if (c == '\n')
                    sb.Append(" | ");
                else if (char.IsControl(c) || c == '\u2028' || c == '\u2029')
                    sb.Append(' ');
                else
                    sb.Append(c);
            }
            return sb.ToString();
        }

        public static void WriteAuditLog(string message)
        {
            try
            {
                EnsureDataDirectory();

                lock (LogLock)
                {
                    using var mutex = new System.Threading.Mutex(false, LogMutexName);
                    bool owned = false;
                    try
                    {
                        try { owned = mutex.WaitOne(TimeSpan.FromSeconds(2)); }
                        catch (System.Threading.AbandonedMutexException) { owned = true; }

                        AclHelper.ThrowIfReparsePoint(LogFilePath);

                        if (owned && File.Exists(LogFilePath) && new FileInfo(LogFilePath).Length > 512 * 1024)
                        {
                            string rotated = Path.Combine(DataDirectory, "boottoos.log.old");
                            if (File.Exists(rotated) && !AclHelper.HasAnyReparsePointInPath(rotated))
                                File.Delete(rotated);
                            File.Move(LogFilePath, rotated);
                        }

                        File.AppendAllText(
                            LogFilePath,
                            $"[{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z] {SanitizeLogMessage(message)}{Environment.NewLine}");
                    }
                    finally
                    {
                        if (owned)
                            mutex.ReleaseMutex();
                    }
                }
            }
            catch
            {
                // Logging must never crash boot or service operations.
            }
        }

        private static RegistryKey OpenOrCreateRootKeyWithAcl()
        {
            RegistryKey key = Registry.LocalMachine.CreateSubKey(RootSubKey, writable: true)
                ?? throw new InvalidOperationException("Unable to open HKLM\\SOFTWARE\\BootToOS.");

            var security = new RegistrySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.SetOwner(AdminsSid);
            security.AddAccessRule(new RegistryAccessRule(
                SystemSid,
                RegistryRights.FullControl,
                InheritanceFlags.None,
                PropagationFlags.None,
                AccessControlType.Allow));
            security.AddAccessRule(new RegistryAccessRule(
                AdminsSid,
                RegistryRights.FullControl,
                InheritanceFlags.None,
                PropagationFlags.None,
                AccessControlType.Allow));
            security.AddAccessRule(new RegistryAccessRule(
                UsersSid,
                RegistryRights.ReadKey,
                InheritanceFlags.None,
                PropagationFlags.None,
                AccessControlType.Allow));

            key.SetAccessControl(security);
            return key;
        }

        private static RegistryKey OpenOrCreateSecurityKeyWithAcl()
        {
            OpenOrCreateRootKeyWithAcl().Dispose();

            RegistryKey key = Registry.LocalMachine.CreateSubKey(SecuritySubKey, writable: true)
                ?? throw new InvalidOperationException("Unable to open HKLM\\SOFTWARE\\BootToOS\\Security.");

            var security = new RegistrySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.SetOwner(AdminsSid);
            security.AddAccessRule(new RegistryAccessRule(
                SystemSid,
                RegistryRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
            security.AddAccessRule(new RegistryAccessRule(
                AdminsSid,
                RegistryRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));

            key.SetAccessControl(security);
            return key;
        }

        private static string NormalizeLanguage(string? language)
        {
            return language?.ToLowerInvariant() switch
            {
                "ar" => "ar",
                "en" => "en",
                _ => "auto"
            };
        }
    }
}
