using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using BootToOS.Interop;

namespace BootToOS.Boot
{
    internal sealed class DiscoveredEfiLoader
    {
        public string DisplayName { get; init; } = string.Empty;
        public string EfiPath { get; init; } = string.Empty;
        public Guid PartitionGuid { get; init; }
        public string VolumeGuidPath { get; init; } = string.Empty;
        public string KernelDevicePath { get; init; } = string.Empty;
        public OsCategory Category { get; init; }
        public int Priority { get; init; }
    }

    /// <summary>
    /// Enumerates all non-removable GPT EFI System Partitions across all disks and scans valid UEFI OS loaders.
    /// </summary>
    internal static class EspScanner
    {
        public static readonly Guid PartitionSystemGuid = new("c12a7328-f81f-11d2-ba4b-00a0c93ec93b");
        private const uint DriveFixed = 3;
        private const uint StorageBusTypeUsb = 7;

        private static readonly HashSet<string> IgnoredToolFileNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "mmx64.efi",
            "mmaa64.efi",
            "mokmanager.efi",
            "fbx64.efi",
            "fbaa64.efi",
            "fwupdx64.efi",
            "fwupdaa64.efi",
            "bootmgr.efi",
            "memtest.efi",
            "memtest86.efi"
        };

        private static readonly string[] IgnoredSubdirectories =
        {
            "drivers",
            "drivers_x64",
            "drivers_aa64",
            "tools",
            "tools_x64",
            "tools_aa64",
            "fonts",
            "icons",
            "themes"
        };

        public static IReadOnlyList<EspVolumeInfo> EnumerateFixedEspVolumes()
        {
            var espVolumes = new List<EspVolumeInfo>();
            var volumeName = new StringBuilder(512);

            IntPtr findHandle = NativeMethods.FindFirstVolumeW(volumeName, (uint)volumeName.Capacity);
            if (findHandle == NativeMethods.INVALID_HANDLE_VALUE)
                return espVolumes;

            try
            {
                do
                {
                    string volPath = volumeName.ToString();
                    if (TryInspectFixedEspVolume(volPath, out EspVolumeInfo? info) && info != null)
                        espVolumes.Add(info);

                    volumeName.Clear();
                }
                while (NativeMethods.FindNextVolumeW(findHandle, volumeName, (uint)volumeName.Capacity));
            }
            finally
            {
                NativeMethods.FindVolumeClose(findHandle);
            }

            return espVolumes;
        }

        private static bool TryInspectFixedEspVolume(string volumeGuidPath, out EspVolumeInfo? info)
        {
            info = null;
            if (string.IsNullOrWhiteSpace(volumeGuidPath))
                return false;

            if (NativeMethods.GetDriveTypeW(volumeGuidPath) != DriveFixed)
                return false;

            string deviceOpenPath = volumeGuidPath.TrimEnd('\\');
            IntPtr hVolume = NativeMethods.CreateFileW(
                deviceOpenPath,
                0,
                NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE,
                IntPtr.Zero,
                NativeMethods.OPEN_EXISTING,
                0,
                IntPtr.Zero);

            if (hVolume == NativeMethods.INVALID_HANDLE_VALUE)
                return false;

            try
            {
                if (IsUsbOrRemovableStorage(hVolume))
                    return false;

                if (!TryGetGptPartitionInfo(hVolume, out Guid partitionType, out Guid partitionId, out uint partitionNumber))
                    return false;

                if (partitionType != PartitionSystemGuid)
                    return false;

                string dosVolumeName = deviceOpenPath.StartsWith(@"\\?\", StringComparison.Ordinal)
                    ? deviceOpenPath.Substring(4)
                    : deviceOpenPath;

                var kernelPathBuf = new StringBuilder(512);
                uint len = NativeMethods.QueryDosDeviceW(dosVolumeName, kernelPathBuf, (uint)kernelPathBuf.Capacity);
                string kernelPath = len > 0 ? kernelPathBuf.ToString().Split('\0')[0] : string.Empty;

                info = new EspVolumeInfo
                {
                    VolumeGuidPath = volumeGuidPath.EndsWith("\\", StringComparison.Ordinal) ? volumeGuidPath : volumeGuidPath + "\\",
                    KernelDevicePath = kernelPath,
                    PartitionGuid = partitionId,
                    PartitionNumber = partitionNumber
                };
                return true;
            }
            finally
            {
                NativeMethods.CloseHandle(hVolume);
            }
        }

        private static bool IsUsbOrRemovableStorage(IntPtr hVolume)
        {
            var query = new NativeMethods.STORAGE_PROPERTY_QUERY
            {
                PropertyId = 0,
                QueryType = 0
            };

            int querySize = Marshal.SizeOf<NativeMethods.STORAGE_PROPERTY_QUERY>();
            int outSize = 1024;
            IntPtr inPtr = Marshal.AllocHGlobal(querySize);
            IntPtr outPtr = Marshal.AllocHGlobal(outSize);

            try
            {
                Marshal.StructureToPtr(query, inPtr, false);
                if (!NativeMethods.DeviceIoControl(
                    hVolume,
                    NativeMethods.IOCTL_STORAGE_QUERY_PROPERTY,
                    inPtr,
                    (uint)querySize,
                    outPtr,
                    (uint)outSize,
                    out _,
                    IntPtr.Zero))
                {
                    return false;
                }

                var desc = Marshal.PtrToStructure<NativeMethods.STORAGE_DEVICE_DESCRIPTOR>(outPtr);
                return desc.RemovableMedia || desc.BusType == StorageBusTypeUsb;
            }
            finally
            {
                Marshal.FreeHGlobal(inPtr);
                Marshal.FreeHGlobal(outPtr);
            }
        }

        private static bool TryGetGptPartitionInfo(
            IntPtr hVolume,
            out Guid partitionType,
            out Guid partitionId,
            out uint partitionNumber)
        {
            partitionType = Guid.Empty;
            partitionId = Guid.Empty;
            partitionNumber = 0;

            int outSize = Marshal.SizeOf<NativeMethods.PARTITION_INFORMATION_EX>() + 64;
            IntPtr outPtr = Marshal.AllocHGlobal(outSize);
            try
            {
                if (!NativeMethods.DeviceIoControl(
                    hVolume,
                    NativeMethods.IOCTL_DISK_GET_PARTITION_INFO_EX,
                    IntPtr.Zero,
                    0,
                    outPtr,
                    (uint)outSize,
                    out _,
                    IntPtr.Zero))
                {
                    return false;
                }

                var info = Marshal.PtrToStructure<NativeMethods.PARTITION_INFORMATION_EX>(outPtr);
                if (info.PartitionStyle != NativeMethods.PARTITION_STYLE.PARTITION_STYLE_GPT)
                    return false;

                partitionType = info.Gpt.PartitionType;
                partitionId = info.Gpt.PartitionId;
                partitionNumber = info.PartitionNumber;
                return true;
            }
            finally
            {
                Marshal.FreeHGlobal(outPtr);
            }
        }

        public static IReadOnlyList<DiscoveredEfiLoader> ScanFixedEsps(out int fixedEspCount)
        {
            IReadOnlyList<EspVolumeInfo> volumes = EnumerateFixedEspVolumes();
            fixedEspCount = volumes.Count;

            var loaders = new List<DiscoveredEfiLoader>();
            foreach (EspVolumeInfo vol in volumes)
            {
                string efiRoot = Path.Combine(vol.VolumeGuidPath, "EFI");
                if (!Directory.Exists(efiRoot))
                    continue;

                ScanDirectory(vol, vol.VolumeGuidPath, efiRoot, depth: 0, loaders);
            }

            return loaders;
        }

        private static void ScanDirectory(
            EspVolumeInfo vol,
            string rootPath,
            string currentDir,
            int depth,
            List<DiscoveredEfiLoader> loaders)
        {
            if (depth > 3)
                return;

            try
            {
                var dirInfo = new DirectoryInfo(currentDir);
                if ((dirInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                    return;

                foreach (string file in Directory.GetFiles(currentDir, "*.efi"))
                {
                    string fileName = Path.GetFileName(file);
                    if (IsIgnoredHelperBinary(fileName))
                        continue;

                    PeValidationResult pe = PeValidator.ValidateFile(file);
                    if (!pe.IsValidEfiApplication || !pe.MatchesHostArchitecture)
                        continue;

                    string relative = "\\" + Path.GetRelativePath(rootPath, file).Replace('/', '\\');
                    (string displayName, OsCategory category, int priority) = ClassifyLoader(relative, string.Empty);

                    loaders.Add(new DiscoveredEfiLoader
                    {
                        DisplayName = displayName,
                        EfiPath = relative,
                        PartitionGuid = vol.PartitionGuid,
                        VolumeGuidPath = vol.VolumeGuidPath,
                        KernelDevicePath = vol.KernelDevicePath,
                        Category = category,
                        Priority = priority
                    });
                }

                foreach (string subDir in Directory.GetDirectories(currentDir))
                {
                    string dirName = Path.GetFileName(subDir);
                    if (IgnoredSubdirectories.Any(s => string.Equals(s, dirName, StringComparison.OrdinalIgnoreCase)))
                        continue;

                    ScanDirectory(vol, rootPath, subDir, depth + 1, loaders);
                }
            }
            catch
            {
                // Skip inaccessible directories cleanly.
            }
        }

        internal static bool IsIgnoredHelperBinary(string fileName)
        {
            if (IgnoredToolFileNames.Contains(fileName))
                return true;

            string lower = fileName.ToLowerInvariant();
            return lower.Contains("gptsync") ||
                   lower.Contains("shell") ||
                   lower.Contains("memtest") ||
                   lower.StartsWith("fwupd");
        }

        internal static (string DisplayName, OsCategory Category, int Priority) ClassifyLoader(
            string efiPath,
            string? existingDescription)
        {
            string pathLower = (efiPath ?? string.Empty).Replace('/', '\\').ToLowerInvariant();
            string descLower = (existingDescription ?? string.Empty).ToLowerInvariant();

            if (pathLower.Contains(@"\efi\fydeos\") || descLower.Contains("fyde"))
                return (ChooseName(existingDescription, "FydeOS"), OsCategory.FydeOS, 0);

            if (pathLower.Contains(@"\efi\refind\") || descLower.Contains("refind"))
                return (ChooseName(existingDescription, "rEFInd Boot Manager"), OsCategory.Refind, 1);

            if (pathLower.Contains(@"\efi\steamos\") || pathLower.Contains(@"\efi\bazzite\") ||
                descLower.Contains("steamos") || descLower.Contains("bazzite"))
                return (ChooseName(existingDescription, "SteamOS"), OsCategory.SteamOS, 2);

            if (pathLower.Contains(@"\efi\oc\") || pathLower.Contains(@"\efi\clover\") || descLower.Contains("opencore") || descLower.Contains("clover"))
                return (ChooseName(existingDescription, "OpenCore / macOS"), OsCategory.MacOS, 3);

            if (pathLower.Contains(@"\efi\microsoft\") || descLower.Contains("windows boot manager"))
                return (ChooseName(existingDescription, "Windows Boot Manager"), OsCategory.Windows, 90);

            if (pathLower.Contains(@"\efi\ubuntu\") || descLower.Contains("ubuntu"))
                return (ChooseName(existingDescription, "Ubuntu"), OsCategory.Linux, 4);
            if (pathLower.Contains(@"\efi\fedora\") || descLower.Contains("fedora"))
                return (ChooseName(existingDescription, "Fedora"), OsCategory.Linux, 4);
            if (pathLower.Contains(@"\efi\debian\") || descLower.Contains("debian"))
                return (ChooseName(existingDescription, "Debian"), OsCategory.Linux, 4);
            if (pathLower.Contains(@"\efi\arch\") || pathLower.Contains("grub") || pathLower.Contains("systemd-boot") || descLower.Contains("linux"))
            {
                string folderName = ExtractEfiFolderName(efiPath);
                return (ChooseName(existingDescription, string.IsNullOrEmpty(folderName) ? "Linux" : folderName), OsCategory.Linux, 5);
            }

            if (pathLower.Contains(@"\efi\boot\"))
            {
                string label = string.IsNullOrWhiteSpace(existingDescription)
                    ? "UEFI Default Loader (BOOT)"
                    : $"{existingDescription.Trim()} (UEFI Fallback)";
                return (label, OsCategory.Other, 20);
            }

            string fallbackFolder = ExtractEfiFolderName(efiPath);
            return (ChooseName(existingDescription, string.IsNullOrEmpty(fallbackFolder) ? "UEFI OS" : fallbackFolder), OsCategory.Other, 10);
        }

        private static string ChooseName(string? existingDescription, string fallback)
        {
            return string.IsNullOrWhiteSpace(existingDescription) ? fallback : existingDescription.Trim();
        }

        private static string ExtractEfiFolderName(string? efiPath)
        {
            if (string.IsNullOrWhiteSpace(efiPath))
                return string.Empty;

            string[] parts = efiPath.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && string.Equals(parts[0], "EFI", StringComparison.OrdinalIgnoreCase))
            {
                string folder = parts[1];
                return char.ToUpperInvariant(folder[0]) + folder.Substring(1);
            }

            return string.Empty;
        }
    }
}
