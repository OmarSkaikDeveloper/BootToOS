using System;

namespace BootToOS.Boot
{
    internal enum OsCategory
    {
        FydeOS,
        Refind,
        Linux,
        SteamOS,
        MacOS,
        Windows,
        Other
    }

    internal sealed class BootTarget
    {
        public string Id { get; init; } = string.Empty;
        public string Identifier { get; init; } = string.Empty;
        public ushort? UefiBootNum { get; init; }
        public string DisplayName { get; init; } = string.Empty;
        public string EfiPath { get; init; } = string.Empty;
        public string DeviceString { get; init; } = string.Empty;
        public Guid PartitionGuid { get; init; }
        public string VolumeGuidPath { get; init; } = string.Empty;
        public string KernelDevicePath { get; init; } = string.Empty;
        public bool IsRegisteredInUefi { get; init; }
        public bool IsCurrentWindows { get; init; }
        public bool IsCreatedByBootToOS { get; init; }
        public OsCategory Category { get; init; }
        public int Priority { get; init; }

        public string SourceSummary => !string.IsNullOrWhiteSpace(EfiPath)
            ? EfiPath
            : DeviceString;
    }

    internal sealed class EspVolumeInfo
    {
        public string VolumeGuidPath { get; init; } = string.Empty; // \\?\Volume{...}\
        public string KernelDevicePath { get; init; } = string.Empty; // \Device\HarddiskVolumeX
        public Guid PartitionGuid { get; init; }
        public uint PartitionNumber { get; init; }
    }

    internal sealed class FirmwareCompatibilityReport
    {
        public bool IsUefi { get; init; }
        public string FirmwareLabel { get; init; } = string.Empty;
        public string Architecture { get; init; } = string.Empty;
        public bool? SecureBootEnabled { get; init; }
        public bool? BitLockerActive { get; init; }
        public bool? FastStartupEnabled { get; init; }
        public int FixedEspCount { get; init; }
        public bool ServiceInstalled { get; init; }
        public bool ServiceRunning { get; init; }
        public string LastBootTargetName { get; init; } = string.Empty;
        public string LastBootAttemptUtc { get; init; } = string.Empty;
    }

    internal sealed class OpenAppInfo
    {
        public string ProcessName { get; init; } = string.Empty;
        public string DisplayName { get; init; } = string.Empty;
        public string WindowTitle { get; init; } = string.Empty;
    }
}
