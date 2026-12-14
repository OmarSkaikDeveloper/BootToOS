using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using BootToOS.Interop;

namespace BootToOS.Boot
{
    internal sealed class UefiLoadOption
    {
        public ushort BootNum { get; init; }
        public uint Attributes { get; init; }
        public string Description { get; init; } = string.Empty;
        public Guid PartitionGuid { get; init; }
        public string FilePath { get; init; } = string.Empty;
    }

    /// <summary>
    /// Reads UEFI BootOrder and BootXXXX binary NVRAM structures natively (independent of Windows display language).
    /// </summary>
    internal static class UefiNvramReader
    {
        public const string EfiGlobalVariableGuid = "{8BE4DF61-93CA-11D2-AA0D-00E098032B8C}";

        public static bool IsUefiFirmware()
        {
            if (NativeMethods.GetFirmwareType(out var fwType))
                return fwType == NativeMethods.FIRMWARE_TYPE.FirmwareTypeUefi;

            return false;
        }

        public static bool TryEnableSystemEnvironmentPrivilege()
        {
            if (!NativeMethods.OpenProcessToken(
                NativeMethods.GetCurrentProcess(),
                NativeMethods.TOKEN_ADJUST_PRIVILEGES | NativeMethods.TOKEN_QUERY,
                out IntPtr hToken))
            {
                return false;
            }

            try
            {
                if (!NativeMethods.LookupPrivilegeValueW(null, "SeSystemEnvironmentPrivilege", out var luid))
                    return false;

                var tp = new NativeMethods.TOKEN_PRIVILEGES
                {
                    PrivilegeCount = 1,
                    Privileges = new NativeMethods.LUID_AND_ATTRIBUTES
                    {
                        Luid = luid,
                        Attributes = NativeMethods.SE_PRIVILEGE_ENABLED
                    }
                };

                if (!NativeMethods.AdjustTokenPrivileges(hToken, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero))
                    return false;

                return Marshal.GetLastWin32Error() == 0;
            }
            finally
            {
                NativeMethods.CloseHandle(hToken);
            }
        }

        public static IReadOnlyList<UefiLoadOption> ReadBootOptions()
        {
            var results = new List<UefiLoadOption>();
            if (!TryEnableSystemEnvironmentPrivilege())
                return results;

            byte[]? orderBytes = ReadFirmwareVariable("BootOrder", EfiGlobalVariableGuid);
            if (orderBytes == null || orderBytes.Length < 2)
                return results;

            for (int i = 0; i + 1 < orderBytes.Length; i += 2)
            {
                ushort bootNum = BitConverter.ToUInt16(orderBytes, i);
                byte[]? optionBytes = ReadFirmwareVariable($"Boot{bootNum:X4}", EfiGlobalVariableGuid);
                if (optionBytes == null)
                    continue;

                UefiLoadOption? parsed = ParseLoadOption(bootNum, optionBytes);
                if (parsed != null)
                    results.Add(parsed);
            }

            return results;
        }

        public static bool TrySetBootNext(ushort bootNum)
        {
            if (!TryEnableSystemEnvironmentPrivilege())
                return false;

            byte[] data = BitConverter.GetBytes(bootNum);
            return NativeMethods.SetFirmwareEnvironmentVariableW(
                "BootNext",
                EfiGlobalVariableGuid,
                data,
                (uint)data.Length);
        }

        internal static UefiLoadOption? ParseLoadOption(ushort bootNum, byte[] data)
        {
            if (data == null || data.Length < 8)
                return null;

            uint attributes = BitConverter.ToUInt32(data, 0);
            ushort filePathListLength = BitConverter.ToUInt16(data, 4);

            // Find UTF-16 null terminator for Description starting at byte 6.
            int descStart = 6;
            int descEnd = -1;
            for (int i = descStart; i + 1 < data.Length; i += 2)
            {
                if (data[i] == 0 && data[i + 1] == 0)
                {
                    descEnd = i;
                    break;
                }
            }

            if (descEnd < descStart)
                return null;

            string description = Encoding.Unicode.GetString(data, descStart, descEnd - descStart).Trim();
            int dpStart = descEnd + 2;
            int dpLimit = Math.Min(data.Length, dpStart + filePathListLength);

            Guid partitionGuid = Guid.Empty;
            var pathSegments = new List<string>();

            int offset = dpStart;
            while (offset + 4 <= dpLimit)
            {
                byte type = data[offset];
                byte subType = data[offset + 1];
                ushort length = BitConverter.ToUInt16(data, offset + 2);

                if (length < 4 || offset + length > dpLimit)
                    break;

                // End of Hardware Device Path
                if (type == 0x7F && subType == 0xFF)
                    break;

                // Media Device Path (Type 4)
                if (type == 4)
                {
                    // SubType 1: Hard Drive (42 bytes)
                    if (subType == 1 && length >= 42)
                    {
                        byte signatureType = data[offset + 41];
                        if (signatureType == 2) // GPT GUID
                        {
                            byte[] guidBytes = new byte[16];
                            Array.Copy(data, offset + 24, guidBytes, 0, 16);
                            partitionGuid = new Guid(guidBytes);
                        }
                    }
                    // SubType 4: File Path
                    else if (subType == 4 && length > 4)
                    {
                        string seg = Encoding.Unicode.GetString(data, offset + 4, length - 4)
                            .TrimEnd('\0')
                            .Trim();
                        if (!string.IsNullOrWhiteSpace(seg))
                            pathSegments.Add(seg);
                    }
                }

                offset += length;
            }

            string combinedPath = string.Join("", pathSegments);
            if (!string.IsNullOrEmpty(combinedPath) && !combinedPath.StartsWith("\\"))
                combinedPath = "\\" + combinedPath;

            return new UefiLoadOption
            {
                BootNum = bootNum,
                Attributes = attributes,
                Description = description,
                PartitionGuid = partitionGuid,
                FilePath = combinedPath
            };
        }

        private static byte[]? ReadFirmwareVariable(string name, string guid)
        {
            byte[] buffer = new byte[4096];
            uint len = NativeMethods.GetFirmwareEnvironmentVariableW(name, guid, buffer, (uint)buffer.Length);
            if (len == 0)
            {
                int err = Marshal.GetLastWin32Error();
                if (err == NativeMethods.ERROR_INSUFFICIENT_BUFFER)
                {
                    buffer = new byte[32768];
                    len = NativeMethods.GetFirmwareEnvironmentVariableW(name, guid, buffer, (uint)buffer.Length);
                }
            }

            if (len == 0)
                return null;

            byte[] exact = new byte[len];
            Array.Copy(buffer, exact, len);
            return exact;
        }
    }
}
