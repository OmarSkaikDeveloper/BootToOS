using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using BootToOS.Localization;
using BootToOS.Security;
using Microsoft.Win32;

namespace BootToOS.Boot
{
    internal sealed class FirmwareEntry
    {
        public string Identifier { get; init; } = string.Empty;
        public string Path { get; init; } = string.Empty;
        public string Device { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
    }

    /// <summary>
    /// Discovers all UEFI OS targets, checks hardware compatibility, and executes safe one-time bootsequence transitions.
    /// </summary>
    internal static class BootManager
    {
        private static readonly Regex StrictGuidRegex = new(
            @"^\{[a-fA-F0-9]{8}-[a-fA-F0-9]{4}-[a-fA-F0-9]{4}-[a-fA-F0-9]{4}-[a-fA-F0-9]{12}\}$",
            RegexOptions.Compiled);

        private static readonly Regex GuidSearchRegex = new(
            @"\{?(?<guid>[a-fA-F0-9]{8}-[a-fA-F0-9]{4}-[a-fA-F0-9]{4}-[a-fA-F0-9]{4}-[a-fA-F0-9]{12})\}?",
            RegexOptions.Compiled);

        private static readonly Regex EfiPathRegex = new(
            @"\\EFI\\[^\s]+",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        internal sealed class CommandResult
        {
            public int ExitCode { get; init; }
            public string StandardOutput { get; init; } = string.Empty;
            public string StandardError { get; init; } = string.Empty;
        }

        public static IReadOnlyList<BootTarget> DiscoverAllTargets(out int fixedEspCount)
        {
            fixedEspCount = 0;
            var targets = new List<BootTarget>();
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            BootSettings settings = ProtectedConfigStore.LoadSettings();
            var createdSet = new HashSet<string>(settings.CreatedEntries, StringComparer.OrdinalIgnoreCase);

            IReadOnlyList<UefiLoadOption> nvramOptions = UefiNvramReader.ReadBootOptions();
            IReadOnlyList<FirmwareEntry> bcdEntries = EnumerateBcdFirmwareEntries();
            IReadOnlyList<DiscoveredEfiLoader> espLoaders = EspScanner.ScanFixedEsps(out fixedEspCount);

            // Map PartitionGuid -> KernelDevicePath for cross-referencing.
            var espByPartGuid = new Dictionary<Guid, DiscoveredEfiLoader>();
            foreach (DiscoveredEfiLoader loader in espLoaders)
            {
                if (loader.PartitionGuid != Guid.Empty && !espByPartGuid.ContainsKey(loader.PartitionGuid))
                    espByPartGuid[loader.PartitionGuid] = loader;
            }

            // 1. Add BCD firmware entries correlated with UEFI NVRAM descriptions/partition GUIDs.
            var matchedNvramNums = new HashSet<ushort>();
            foreach (FirmwareEntry bcd in bcdEntries)
            {
                if (!IsBootableFirmwareEntry(bcd))
                    continue;

                UefiLoadOption? matchedNvram = FindMatchingNvramOption(nvramOptions, bcd, matchedNvramNums, espByPartGuid);
                if (matchedNvram != null)
                    matchedNvramNums.Add(matchedNvram.BootNum);

                string bestDesc = !string.IsNullOrWhiteSpace(matchedNvram?.Description)
                    ? matchedNvram.Description
                    : bcd.Description;
                string bestPath = !string.IsNullOrWhiteSpace(matchedNvram?.FilePath)
                    ? matchedNvram.FilePath
                    : bcd.Path;
                Guid partGuid = matchedNvram?.PartitionGuid ?? Guid.Empty;

                if (EspScanner.IsIgnoredHelperBinary(Path.GetFileName(bestPath)))
                    continue;

                bool isWindows = string.Equals(bcd.Identifier, "{bootmgr}", StringComparison.OrdinalIgnoreCase) ||
                                 bestPath.IndexOf(@"\EFI\Microsoft\Boot\bootmgfw.efi", StringComparison.OrdinalIgnoreCase) >= 0;

                (string classifiedName, OsCategory category, int priority) =
                    EspScanner.ClassifyLoader(bestPath, bestDesc);

                espByPartGuid.TryGetValue(partGuid, out DiscoveredEfiLoader? espMatch);

                string dedupeKey = BuildDedupeKey(partGuid, bcd.Device, bestPath, bcd.Identifier);
                seenKeys.Add(dedupeKey);

                targets.Add(new BootTarget
                {
                    Id = bcd.Identifier,
                    Identifier = bcd.Identifier,
                    UefiBootNum = matchedNvram?.BootNum,
                    DisplayName = classifiedName,
                    EfiPath = bestPath,
                    DeviceString = bcd.Device,
                    PartitionGuid = partGuid,
                    VolumeGuidPath = espMatch?.VolumeGuidPath ?? string.Empty,
                    KernelDevicePath = espMatch?.KernelDevicePath ?? string.Empty,
                    IsRegisteredInUefi = true,
                    IsCurrentWindows = isWindows,
                    IsCreatedByBootToOS = createdSet.Contains(bcd.Identifier),
                    Category = category,
                    Priority = isWindows ? 100 : priority
                });
            }

            // 2. Add any UEFI NVRAM BootXXXX entries that were not returned by bcdedit.
            foreach (UefiLoadOption nvram in nvramOptions)
            {
                if (matchedNvramNums.Contains(nvram.BootNum) || string.IsNullOrWhiteSpace(nvram.FilePath))
                    continue;
                if (EspScanner.IsIgnoredHelperBinary(Path.GetFileName(nvram.FilePath)))
                    continue;

                (string classifiedName, OsCategory category, int priority) =
                    EspScanner.ClassifyLoader(nvram.FilePath, nvram.Description);

                string dedupeKey = BuildDedupeKey(nvram.PartitionGuid, string.Empty, nvram.FilePath, $"boot:{nvram.BootNum:X4}");
                if (!seenKeys.Add(dedupeKey))
                    continue;

                espByPartGuid.TryGetValue(nvram.PartitionGuid, out DiscoveredEfiLoader? espMatch);
                bool isWindows = nvram.FilePath.IndexOf(@"\EFI\Microsoft\Boot\bootmgfw.efi", StringComparison.OrdinalIgnoreCase) >= 0;

                targets.Add(new BootTarget
                {
                    Id = $"uefi:{nvram.BootNum:X4}",
                    Identifier = string.Empty,
                    UefiBootNum = nvram.BootNum,
                    DisplayName = classifiedName,
                    EfiPath = nvram.FilePath,
                    DeviceString = espMatch?.KernelDevicePath ?? string.Empty,
                    PartitionGuid = nvram.PartitionGuid,
                    VolumeGuidPath = espMatch?.VolumeGuidPath ?? string.Empty,
                    KernelDevicePath = espMatch?.KernelDevicePath ?? string.Empty,
                    IsRegisteredInUefi = true,
                    IsCurrentWindows = isWindows,
                    IsCreatedByBootToOS = false,
                    Category = category,
                    Priority = isWindows ? 100 : priority
                });
            }

            // 3. Add unregistered .efi OS loaders discovered on fixed ESP partitions across all disks.
            foreach (DiscoveredEfiLoader loader in espLoaders)
            {
                if (loader.Category == OsCategory.Windows)
                    continue;

                int espCount = fixedEspCount;
                bool alreadyRegistered = targets.Any(t =>
                    string.Equals(NormalizePath(t.EfiPath), NormalizePath(loader.EfiPath), StringComparison.OrdinalIgnoreCase) &&
                    IsSamePartition(t, loader, espCount));

                if (alreadyRegistered)
                    continue;

                string dedupeKey = BuildDedupeKey(loader.PartitionGuid, loader.KernelDevicePath, loader.EfiPath, loader.EfiPath);
                if (!seenKeys.Add(dedupeKey))
                    continue;

                targets.Add(new BootTarget
                {
                    Id = $"esp:{loader.PartitionGuid:N}:{loader.EfiPath}",
                    Identifier = string.Empty,
                    UefiBootNum = null,
                    DisplayName = loader.DisplayName,
                    EfiPath = loader.EfiPath,
                    DeviceString = loader.KernelDevicePath,
                    PartitionGuid = loader.PartitionGuid,
                    VolumeGuidPath = loader.VolumeGuidPath,
                    KernelDevicePath = loader.KernelDevicePath,
                    IsRegisteredInUefi = false,
                    IsCurrentWindows = false,
                    IsCreatedByBootToOS = false,
                    Category = loader.Category,
                    Priority = loader.Priority + 10
                });
            }

            return targets
                .OrderBy(t => t.IsCurrentWindows ? 1 : 0)
                .ThenBy(t => t.IsRegisteredInUefi ? 0 : 1)
                .ThenBy(t => t.Priority)
                .ThenBy(t => t.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static FirmwareCompatibilityReport GetCompatibilityReport(bool serviceInstalled, bool serviceRunning)
        {
            bool isUefi = UefiNvramReader.IsUefiFirmware();
            bool? secureBoot = ReadSecureBootState();
            bool? fastStartup = ReadFastStartupState();
            bool? bitLocker = ReadBitLockerStatus();
            int espCount = EspScanner.EnumerateFixedEspVolumes().Count;
            BootSettings settings = ProtectedConfigStore.LoadSettings();

            return new FirmwareCompatibilityReport
            {
                IsUefi = isUefi,
                FirmwareLabel = isUefi ? "UEFI" : "Legacy BIOS",
                Architecture = RuntimeInformation.OSArchitecture.ToString(),
                SecureBootEnabled = secureBoot,
                BitLockerActive = bitLocker,
                FastStartupEnabled = fastStartup,
                FixedEspCount = espCount,
                ServiceInstalled = serviceInstalled,
                ServiceRunning = serviceRunning,
                LastBootTargetName = settings.LastBootTargetName,
                LastBootAttemptUtc = settings.LastBootAttemptUtc
            };
        }

        public static bool BootToTarget(
            BootTarget target,
            bool allowCreateEntry,
            bool forceCloseApps,
            out string? errorMessage,
            bool dryRun = false)
        {
            errorMessage = null;

            if (!UefiNvramReader.IsUefiFirmware())
            {
                errorMessage = LocalizationManager.T("ErrorLegacyBios");
                return false;
            }

            try
            {
                string targetIdentifier = target.Identifier;

                if (!target.IsRegisteredInUefi)
                {
                    if (!allowCreateEntry)
                    {
                        errorMessage = "Target requires creating a UEFI firmware entry first.";
                        return false;
                    }

                    if (!IsSafeEfiPath(target.EfiPath))
                    {
                        errorMessage = $"Unsafe or invalid EFI path: '{target.EfiPath}'.";
                        return false;
                    }

                    if (dryRun)
                        return true;

                    ExportRotatedBcdBackup();
                    string? createdId = TryCreateFirmwareEntry(target, out string? createErr);
                    if (createdId == null)
                    {
                        errorMessage = createErr ?? "Failed to create UEFI firmware entry.";
                        return false;
                    }

                    targetIdentifier = createdId;
                }
                else if (string.IsNullOrWhiteSpace(targetIdentifier))
                {
                    // Entry came solely from UEFI NVRAM BootXXXX.
                    if (target.UefiBootNum.HasValue)
                    {
                        if (dryRun)
                            return true;

                        if (!UefiNvramReader.TrySetBootNext(target.UefiBootNum.Value))
                        {
                            errorMessage = LocalizationManager.T("ErrorUefiBootSet");
                            return false;
                        }

                        ProtectedConfigStore.RecordLastBootAttempt(target.Id, target.DisplayName);
                        return TriggerReboot(forceCloseApps, out errorMessage);
                    }

                    errorMessage = LocalizationManager.T("ErrorInvalidGuid");
                    return false;
                }

                if (!IsValidBcdIdentifier(targetIdentifier))
                {
                    errorMessage = LocalizationManager.T("ErrorInvalidGuid");
                    return false;
                }

                if (dryRun)
                    return true;

                ExportRotatedBcdBackup();

                CommandResult setRes = RunSystemCommand(
                    SystemPaths.BcdEditExe,
                    "/set",
                    "{fwbootmgr}",
                    "bootsequence",
                    targetIdentifier);

                if (setRes.ExitCode != 0)
                {
                    if (target.UefiBootNum.HasValue && UefiNvramReader.TrySetBootNext(target.UefiBootNum.Value))
                    {
                        ProtectedConfigStore.WriteAuditLog($"bcdedit bootsequence failed, fell back to UEFI BootNext {target.UefiBootNum.Value:X4}.");
                    }
                    else
                    {
                        errorMessage = GetCommandError(setRes, LocalizationManager.T("ErrorUefiBootSet"));
                        ProtectedConfigStore.WriteAuditLog($"Failed to set bootsequence for {targetIdentifier}: {errorMessage}");
                        return false;
                    }
                }

                ProtectedConfigStore.RecordLastBootAttempt(targetIdentifier, target.DisplayName);
                ProtectedConfigStore.WriteAuditLog($"Scheduled one-time bootsequence to {targetIdentifier} ({target.DisplayName}).");
                return TriggerReboot(forceCloseApps, out errorMessage);
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                ProtectedConfigStore.WriteAuditLog($"BootToTarget exception: {ex.Message}");
                return false;
            }
        }

        public static int CleanupCreatedEntries(out List<string> errors)
        {
            errors = new List<string>();
            BootSettings settings = ProtectedConfigStore.LoadSettings();
            int removed = 0;

            // List the firmware entries once, not once per created entry.
            var existing = new HashSet<string>(
                EnumerateBcdFirmwareEntries().Select(e => e.Identifier),
                StringComparer.OrdinalIgnoreCase);

            foreach (string guid in settings.CreatedEntries.ToList())
            {
                if (!StrictGuidRegex.IsMatch(guid))
                {
                    ProtectedConfigStore.RemoveCreatedEntryRecord(guid);
                    continue;
                }

                CommandResult res = RunSystemCommand(SystemPaths.BcdEditExe, "/delete", guid);
                // 0 = deleted; an entry that was already gone also counts as removed.
                if (res.ExitCode == 0 || !existing.Contains(guid))
                {
                    ProtectedConfigStore.RemoveCreatedEntryRecord(guid);
                    removed++;
                }
                else
                {
                    errors.Add($"{guid}: {GetCommandError(res, "Delete failed")}");
                }
            }

            return removed;
        }

        internal static bool IsValidBcdIdentifier(string identifier)
        {
            return StrictGuidRegex.IsMatch(identifier ?? string.Empty) ||
                   string.Equals(identifier, "{bootmgr}", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsSafeEfiPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;

            string normalized = path.Replace('/', '\\').Trim();
            if (!normalized.StartsWith(@"\EFI\", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!normalized.EndsWith(".efi", StringComparison.OrdinalIgnoreCase))
                return false;
            if (normalized.IndexOfAny(new[] { '"', '&', '|', ';', '<', '>', '`', '\r', '\n' }) >= 0)
                return false;
            if (normalized.Split('\\').Any(seg => seg == ".." || seg == "."))
                return false;

            return true;
        }

        internal static string SanitizeDescription(string rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName))
                return "BootToOS Target";

            var sb = new StringBuilder();
            foreach (char c in rawName.Trim())
            {
                if (!char.IsControl(c) && c != '"' && c != '<' && c != '>' && c != '&' && c != '|')
                    sb.Append(c);
            }

            string clean = sb.ToString().Trim();
            if (clean.Length > 48)
                clean = clean.Substring(0, 48).Trim();
            return string.IsNullOrWhiteSpace(clean) ? "BootToOS Target" : clean;
        }

        private static string? TryCreateFirmwareEntry(BootTarget target, out string? errorMessage)
        {
            errorMessage = null;
            string safeDesc = SanitizeDescription(target.DisplayName);

            // The copy of {bootmgr} keeps Windows' EFI partition as its device. Without the loader's own partition
            // the new entry would point at the wrong disk, so do not create one at all.
            if (string.IsNullOrWhiteSpace(target.KernelDevicePath) ||
                !target.KernelDevicePath.StartsWith(@"\Device\HarddiskVolume", StringComparison.OrdinalIgnoreCase))
            {
                errorMessage = LocalizationManager.T("ErrorUnknownLoaderPartition");
                return null;
            }

            // Remember the firmware boot order (read from UEFI itself, so it works in every Windows language)
            // to put the user's default back if creating the entry moves something else to the front.
            ushort[]? orderBefore = UefiNvramReader.ReadBootOrder();

            CommandResult copyResult = RunSystemCommand(
                SystemPaths.BcdEditExe,
                "/copy",
                "{bootmgr}",
                "/d",
                safeDesc);

            if (copyResult.ExitCode != 0)
            {
                errorMessage = GetCommandError(copyResult, "bcdedit /copy {bootmgr} failed.");
                return null;
            }

            string? newId = ExtractIdentifier(copyResult.StandardOutput + Environment.NewLine + copyResult.StandardError);
            if (newId == null || !StrictGuidRegex.IsMatch(newId))
            {
                errorMessage = "Could not extract new firmware GUID from bcdedit /copy output.";
                return null;
            }

            try
            {
                CommandResult devRes = RunSystemCommand(
                    SystemPaths.BcdEditExe,
                    "/set",
                    newId,
                    "device",
                    $"partition={target.KernelDevicePath}");

                if (devRes.ExitCode != 0)
                {
                    errorMessage = GetCommandError(devRes, "Failed to set target EFI partition device.");
                    RunSystemCommand(SystemPaths.BcdEditExe, "/delete", newId);
                    return null;
                }

                CommandResult pathRes = RunSystemCommand(
                    SystemPaths.BcdEditExe,
                    "/set",
                    newId,
                    "path",
                    target.EfiPath);

                if (pathRes.ExitCode != 0)
                {
                    errorMessage = GetCommandError(pathRes, "Failed to set EFI path on created entry.");
                    RunSystemCommand(SystemPaths.BcdEditExe, "/delete", newId);
                    return null;
                }

                FirmwareEntry? verified = EnumerateBcdFirmwareEntries()
                    .FirstOrDefault(e => string.Equals(e.Identifier, newId, StringComparison.OrdinalIgnoreCase));

                if (verified == null || !string.Equals(NormalizePath(verified.Path), NormalizePath(target.EfiPath), StringComparison.OrdinalIgnoreCase))
                {
                    errorMessage = "Created UEFI entry verification failed.";
                    RunSystemCommand(SystemPaths.BcdEditExe, "/delete", newId);
                    return null;
                }

                // Put the user's default back if creating the entry moved another option to the front.
                ushort[]? restored = UefiNvramReader.ComputeRestoredBootOrder(orderBefore, UefiNvramReader.ReadBootOrder());
                if (restored != null)
                {
                    bool ok = UefiNvramReader.TryWriteBootOrder(restored);
                    ProtectedConfigStore.WriteAuditLog(ok
                        ? $"Restored the UEFI boot order after creating {newId}."
                        : $"Could not restore the UEFI boot order after creating {newId}.");
                }

                ProtectedConfigStore.RecordCreatedEntry(newId);
                ProtectedConfigStore.WriteAuditLog($"Created verified firmware entry {newId} -> {target.EfiPath}");
                return newId;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                RunSystemCommand(SystemPaths.BcdEditExe, "/delete", newId);
                return null;
            }
        }

        private static bool TriggerReboot(bool forceCloseApps, out string? errorMessage)
        {
            errorMessage = null;
            string args = forceCloseApps ? "/r /f /t 0" : "/r /t 0";
            var psi = new ProcessStartInfo
            {
                FileName = SystemPaths.ShutdownExe,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            try
            {
                using Process? proc = Process.Start(psi);
                if (proc == null)
                {
                    errorMessage = LocalizationManager.T("ErrorRebootFailed");
                    ProtectedConfigStore.WriteAuditLog("shutdown.exe could not be started.");
                    return false;
                }

                // shutdown.exe returns almost immediately; a non-zero exit code means the restart was refused
                // (e.g. another shutdown is already in progress). If it is still running, assume success.
                if (proc.WaitForExit(5_000) && proc.ExitCode != 0)
                {
                    errorMessage = LocalizationManager.Format("ErrorRebootFailedCode", proc.ExitCode);
                    ProtectedConfigStore.WriteAuditLog($"shutdown.exe {args} failed with exit code {proc.ExitCode}.");
                    return false;
                }
            }
            catch (Exception ex)
            {
                errorMessage = LocalizationManager.T("ErrorRebootFailed") + Environment.NewLine + ex.Message;
                ProtectedConfigStore.WriteAuditLog($"shutdown.exe could not be started: {ex.Message}");
                return false;
            }

            ProtectedConfigStore.WriteAuditLog($"Triggered shutdown.exe {args}");
            return true;
        }

        private static void ExportRotatedBcdBackup()
        {
            try
            {
                ProtectedConfigStore.EnsureDataDirectory();
                AclHelper.EnsureAdminOnlyDirectory(ProtectedConfigStore.BackupDirectory);

                // Milliseconds plus a short random part: two backups in the same second must not overwrite each other.
                string backupPath = Path.Combine(
                    ProtectedConfigStore.BackupDirectory,
                    $"BCD_Backup_{DateTime.UtcNow:yyyyMMdd_HHmmss_fff}_{Guid.NewGuid().ToString("N")[..6]}.bcd");

                if (AclHelper.HasAnyReparsePointInPath(backupPath))
                {
                    ProtectedConfigStore.WriteAuditLog("BCD backup skipped: the backup folder contains a link.");
                }
                else
                {
                    CommandResult export = RunSystemCommand(SystemPaths.BcdEditExe, "/export", backupPath);
                    if (export.ExitCode != 0)
                        ProtectedConfigStore.WriteAuditLog($"BCD backup failed: {GetCommandError(export, "bcdedit /export failed")}");
                }

                // Keep only the newest 3 backups.
                var files = new DirectoryInfo(ProtectedConfigStore.BackupDirectory)
                    .GetFiles("BCD_Backup_*.bcd")
                    .OrderByDescending(f => f.CreationTimeUtc)
                    .Skip(3)
                    .ToList();

                foreach (FileInfo old in files)
                {
                    try { old.Delete(); } catch { }
                }
            }
            catch (Exception ex)
            {
                // Backup rotation failure should not mask the primary operation, but it is logged.
                ProtectedConfigStore.WriteAuditLog($"BCD backup error: {ex.Message}");
            }
        }

        internal static IReadOnlyList<FirmwareEntry> ParseFirmwareEntries(string firmwareOutput)
        {
            var entries = new List<FirmwareEntry>();
            string[] blocks = Regex.Split(firmwareOutput ?? string.Empty, @"(?:\r?\n){2,}");

            foreach (string block in blocks)
            {
                string[] lines = block.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);

                // The identifier is always the first "key  value" row of a block whose value is a {…} token.
                // Its key is translated on non-English Windows ("Bezeichner", …), so only the value is used.
                // A block's other rows can mention other entries (for example {fwbootmgr}'s displayorder lists
                // {bootmgr}), so the identifier must never be searched for in the whole block.
                string identifier = string.Empty;
                foreach (string line in lines)
                {
                    Match kv = Regex.Match(line, @"^\s*\S.*?(?:\t+|\s{2,})(?<value>\{[^\s{}]+\})\s*$");
                    if (kv.Success)
                    {
                        identifier = NormalizeIdentifier(kv.Groups["value"].Value);
                        break;
                    }
                    if (Regex.IsMatch(line, @"^\s*\S.*?(?:\t+|\s{2,})\S"))
                        break; // first row has no {…} value: not an entry block
                }
                if (string.IsNullOrEmpty(identifier))
                    continue;

                var rows = new List<(int LineIndex, string Key, string Value)>();
                string path = string.Empty;
                string device = string.Empty;
                int pathLineIndex = -1;

                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    Match kvMatch = Regex.Match(line, @"^\s*(?<key>\S.*?)(?:\t+|\s{2,})(?<value>\S.*?)\s*$");
                    if (kvMatch.Success)
                    {
                        string k = kvMatch.Groups["key"].Value.Trim();
                        string v = kvMatch.Groups["value"].Value.Trim();
                        if (!string.IsNullOrWhiteSpace(v))
                            rows.Add((i, k, v));
                    }

                    Match pathMatch = EfiPathRegex.Match(line);
                    if (pathMatch.Success && string.IsNullOrEmpty(path))
                    {
                        path = pathMatch.Value.TrimEnd(',', ';');
                        pathLineIndex = i;
                    }

                    if (string.IsNullOrEmpty(device) &&
                        (line.IndexOf("partition=", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         line.IndexOf(@"\Device\HarddiskVolume", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         line.IndexOf(@"\??\Volume{", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        Match deviceMatch = Regex.Match(
                            line,
                            @"(?:partition\s*=\s*)?(?<dev>\\Device\\HarddiskVolume[^\s,;]*|\\\?\?\\Volume\{[^}\s]+\}|[A-Za-z]:)",
                            RegexOptions.IgnoreCase);
                        if (deviceMatch.Success)
                            device = deviceMatch.Groups["dev"].Value.Trim();
                    }
                }

                string description = string.Empty;
                foreach ((int lineIndex, string key, string value) in rows)
                {
                    if (string.Equals(key, "description", StringComparison.OrdinalIgnoreCase))
                    {
                        description = value;
                        break;
                    }
                }

                if (string.IsNullOrEmpty(description))
                {
                    // On non-English Windows the "description" key is translated. Take the first plain-text value
                    // that is not the identifier, a path, a device, a locale or a number (the order of rows
                    // differs between Windows versions, so the description may come before or after the path).
                    foreach ((int lineIndex, _, string value) in rows)
                    {
                        if (lineIndex == pathLineIndex ||
                            value.StartsWith("{", StringComparison.Ordinal) ||
                            Regex.IsMatch(value, @"^[a-z]{2,3}-[A-Za-z]{2,4}$") ||
                            Regex.IsMatch(value, @"^\d+$") ||
                            string.Equals(value, "unknown", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(value, "boot", StringComparison.OrdinalIgnoreCase) ||
                            GuidSearchRegex.IsMatch(value) ||
                            EfiPathRegex.IsMatch(value) ||
                            value.StartsWith("partition=", StringComparison.OrdinalIgnoreCase) ||
                            value.IndexOf(@"\Device\HarddiskVolume", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            value.IndexOf(@"\??\Volume{", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            continue;
                        }

                        description = value;
                        break;
                    }
                }

                entries.Add(new FirmwareEntry
                {
                    Identifier = identifier,
                    Path = path,
                    Device = device,
                    Description = description
                });
            }

            return entries;
        }

        private static IReadOnlyList<FirmwareEntry> EnumerateBcdFirmwareEntries()
        {
            CommandResult result = RunSystemCommand(SystemPaths.BcdEditExe, "/enum", "firmware", "/v");
            if (result.ExitCode != 0)
                return Array.Empty<FirmwareEntry>();

            return ParseFirmwareEntries(result.StandardOutput);
        }

        private static bool IsBootableFirmwareEntry(FirmwareEntry entry)
        {
            if (string.Equals(entry.Identifier, "{fwbootmgr}", StringComparison.OrdinalIgnoreCase))
                return false;
            if (string.IsNullOrWhiteSpace(entry.Path) && string.IsNullOrWhiteSpace(entry.Description))
                return false;
            return !string.IsNullOrWhiteSpace(entry.Path);
        }

        /// <summary>
        /// Finds the UEFI BootXXXX option behind a bcdedit firmware entry. On PCs with several EFI partitions the same
        /// path (for example \EFI\BOOT\BOOTX64.EFI) can exist on each disk, so an option is only matched when it is not
        /// already taken by another entry and, when both sides know their partition, it is the same partition.
        /// </summary>
        internal static UefiLoadOption? FindMatchingNvramOption(
            IReadOnlyList<UefiLoadOption> options,
            FirmwareEntry bcd,
            ISet<ushort> alreadyMatched,
            IReadOnlyDictionary<Guid, DiscoveredEfiLoader> espByPartGuid)
        {
            string bcdPathNorm = NormalizePath(bcd.Path);
            if (string.IsNullOrEmpty(bcdPathNorm))
                return null;

            bool PartitionAgrees(UefiLoadOption o)
            {
                if (string.IsNullOrWhiteSpace(bcd.Device) || o.PartitionGuid == Guid.Empty)
                    return true; // nothing to compare
                if (!espByPartGuid.TryGetValue(o.PartitionGuid, out DiscoveredEfiLoader? esp) ||
                    string.IsNullOrWhiteSpace(esp.KernelDevicePath))
                    return true; // partition not mounted/known; cannot tell
                return string.Equals(esp.KernelDevicePath.TrimEnd('\\'), bcd.Device.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            }

            List<UefiLoadOption> candidates = options
                .Where(o => !alreadyMatched.Contains(o.BootNum) &&
                            string.Equals(NormalizePath(o.FilePath), bcdPathNorm, StringComparison.OrdinalIgnoreCase) &&
                            PartitionAgrees(o))
                .ToList();

            return candidates.FirstOrDefault(o =>
                       string.Equals(o.Description.Trim(), bcd.Description.Trim(), StringComparison.OrdinalIgnoreCase))
                   ?? candidates.FirstOrDefault();
        }

        /// <summary>
        /// Whether a target already in the list points at the same partition as a loader found on disk.
        /// When the target's partition is unknown, it only counts as the same when there is a single EFI partition.
        /// </summary>
        internal static bool IsSamePartition(BootTarget target, DiscoveredEfiLoader loader, int fixedEspCount)
        {
            if (target.PartitionGuid != Guid.Empty && loader.PartitionGuid != Guid.Empty)
                return target.PartitionGuid == loader.PartitionGuid;

            string device = !string.IsNullOrWhiteSpace(target.KernelDevicePath) ? target.KernelDevicePath : target.DeviceString;
            if (!string.IsNullOrWhiteSpace(device) && !string.IsNullOrWhiteSpace(loader.KernelDevicePath))
                return string.Equals(device.TrimEnd('\\'), loader.KernelDevicePath.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

            return fixedEspCount <= 1;
        }

        private static string BuildDedupeKey(Guid partGuid, string device, string efiPath, string fallback)
        {
            string normPath = NormalizePath(efiPath);
            if (partGuid != Guid.Empty && !string.IsNullOrEmpty(normPath))
                return $"{partGuid:N}|{normPath}";
            if (!string.IsNullOrEmpty(device) && !string.IsNullOrEmpty(normPath))
                return $"{device}|{normPath}";
            return !string.IsNullOrEmpty(normPath) ? normPath : fallback;
        }

        private static string NormalizePath(string? path)
        {
            return (path ?? string.Empty).Replace('/', '\\').Trim();
        }

        /// <summary>Well-known names stay as written ({bootmgr}); GUIDs get a consistent lower-case form.</summary>
        private static string NormalizeIdentifier(string token)
        {
            Match g = GuidSearchRegex.Match(token);
            return g.Success && token.Length == 38 ? "{" + g.Groups["guid"].Value.ToLowerInvariant() + "}" : token.ToLowerInvariant();
        }

        private static string? ExtractIdentifier(string output)
        {
            Match m = GuidSearchRegex.Match(output ?? string.Empty);
            return m.Success ? "{" + m.Groups["guid"].Value + "}" : null;
        }

        private static bool? ReadSecureBootState()
        {
            try
            {
                using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", false);
                object? val = key?.GetValue("UEFISecureBootEnabled");
                if (val == null)
                    return null;
                return Convert.ToInt32(val) == 1;
            }
            catch
            {
                return null;
            }
        }

        private static bool? ReadFastStartupState()
        {
            try
            {
                using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power", false);
                object? val = key?.GetValue("HiberbootEnabled");
                if (val == null)
                    return null;
                return Convert.ToInt32(val) == 1;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Reads BitLocker protection for the OS drive through WMI (Win32_EncryptableVolume.ProtectionStatus),
        /// which works regardless of the Windows display language.
        /// Returns true when protection is on (a firmware change may trigger the recovery-key prompt),
        /// false when off or suspended, and null when unknown (e.g. BitLocker feature not installed).
        /// </summary>
        private static bool? ReadBitLockerStatus()
        {
            try
            {
                string osDrive = Path.GetPathRoot(Environment.SystemDirectory)?.TrimEnd('\\') ?? "C:";
                if (osDrive.Length != 2 || osDrive[1] != ':' || !char.IsLetter(osDrive[0]))
                    return null;

                var scope = new ManagementScope(@"\\.\root\CIMV2\Security\MicrosoftVolumeEncryption");
                scope.Connect();

                var query = new ObjectQuery($"SELECT ProtectionStatus FROM Win32_EncryptableVolume WHERE DriveLetter = '{osDrive}'");
                using var searcher = new ManagementObjectSearcher(scope, query);
                using ManagementObjectCollection results = searcher.Get();

                foreach (ManagementBaseObject volume in results)
                {
                    using (volume)
                    {
                        return ParseBitLockerProtectionStatus(volume["ProtectionStatus"]);
                    }
                }

                return null;
            }
            catch
            {
                // Namespace missing (BitLocker not available on this edition) or access denied.
                return null;
            }
        }

        /// <summary>Maps Win32_EncryptableVolume.ProtectionStatus: 0 = off, 1 = on, 2 = unknown.</summary>
        internal static bool? ParseBitLockerProtectionStatus(object? protectionStatus)
        {
            if (protectionStatus == null)
                return null;

            try
            {
                return Convert.ToUInt32(protectionStatus) switch
                {
                    0 => false,
                    1 => true,
                    _ => null
                };
            }
            catch
            {
                return null;
            }
        }

        internal static CommandResult RunSystemCommand(string fullExePath, params string[] arguments)
        {
            var standardOutput = new StringBuilder();
            var standardError = new StringBuilder();
            var outputLock = new object();

            var startInfo = new ProcessStartInfo
            {
                FileName = fullExePath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            foreach (string arg in arguments)
                startInfo.ArgumentList.Add(arg);

            using var process = new Process { StartInfo = startInfo };
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data == null) return;
                lock (outputLock) standardOutput.AppendLine(e.Data);
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data == null) return;
                lock (outputLock) standardError.AppendLine(e.Data);
            };

            if (!process.Start())
                throw new InvalidOperationException($"Failed to start {fullExePath}.");

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            int exitCode;
            if (process.WaitForExit(15_000))
            {
                // With async output redirection, the timed overload can return before all
                // OutputDataReceived/ErrorDataReceived events have run. The parameterless overload
                // waits for the output streams to be fully drained.
                process.WaitForExit();
                exitCode = process.ExitCode;
            }
            else
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                ProtectedConfigStore.WriteAuditLog($"{Path.GetFileName(fullExePath)} timed out and was terminated.");
                exitCode = -1;
            }

            string stdout, stderr;
            lock (outputLock)
            {
                stdout = standardOutput.ToString();
                stderr = standardError.ToString();
            }

            return new CommandResult
            {
                ExitCode = exitCode,
                StandardOutput = stdout,
                StandardError = stderr
            };
        }

        private static string GetCommandError(CommandResult result, string fallback)
        {
            if (!string.IsNullOrWhiteSpace(result.StandardError))
                return result.StandardError.Trim();
            if (!string.IsNullOrWhiteSpace(result.StandardOutput))
                return result.StandardOutput.Trim();
            return fallback;
        }
    }
}
