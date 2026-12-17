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

        /// <summary>Reads the firmware boot order (BootOrder), or null when it cannot be read.</summary>
        public static ushort[]? ReadBootOrder()
        {
            if (!TryEnableSystemEnvironmentPrivilege())
                return null;

            byte[]? orderBytes = ReadFirmwareVariable("BootOrder", EfiGlobalVariableGuid);
            if (orderBytes == null || orderBytes.Length < 2)
                return null;

            var order = new ushort[orderBytes.Length / 2];
            for (int i = 0; i < order.Length; i++)
                order[i] = BitConverter.ToUInt16(orderBytes, i * 2);
            return order;
        }

        public static bool TryWriteBootOrder(IReadOnlyList<ushort> order)
        {
            if (order.Count == 0 || !TryEnableSystemEnvironmentPrivilege())
                return false;

            byte[] data = new byte[order.Count * 2];
            for (int i = 0; i < order.Count; i++)
                BitConverter.GetBytes(order[i]).CopyTo(data, i * 2);

            return NativeMethods.SetFirmwareEnvironmentVariableW("BootOrder", EfiGlobalVariableGuid, data, (uint)data.Length);
        }

        /// <summary>
        /// When creating an entry moved a different option to the front of the boot order (so the PC would start
        /// something else by default), returns the old order with any new options added at the end.
        /// Returns null when the first entry did not change and nothing needs restoring.
        /// </summary>
        internal static ushort[]? ComputeRestoredBootOrder(IReadOnlyList<ushort>? before, IReadOnlyList<ushort>? after)
        {
            if (before == null || after == null || before.Count == 0 || after.Count == 0)
                return null;
            if (before[0] == after[0])
                return null;

            var restored = new List<ushort>(before);
            foreach (ushort num in after)
            {
                if (!restored.Contains(num))
                    restored.Add(num);
            }
            return restored.ToArray();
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

                // End node: 0xFF ends the whole path, 0x01 ends this instance. Only the first instance is used;
                // reading on would glue the next instance's file path onto this one.
                if (type == 0x7F)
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

            string combinedPath = CombinePathSegments(pathSegments);

            return new UefiLoadOption
            {
                BootNum = bootNum,
                Attributes = attributes,
                Description = description,
                PartitionGuid = partitionGuid,
                FilePath = combinedPath
            };
        }

        /// <summary>
        /// Joins File Path nodes into one path. Firmware may split a path into several nodes
        /// (\EFI\ubuntu + grubx64.efi), with or without separators, so a "\" is put between them
        /// and doubled separators are collapsed.
        /// </summary>
        internal static string CombinePathSegments(IEnumerable<string> segments)
        {
            string joined = string.Join("\\", segments).Replace('/', '\\');
            while (joined.Contains("\\\\"))
                joined = joined.Replace("\\\\", "\\");
            if (joined.Length > 0 && joined[0] != '\\')
                joined = "\\" + joined;
            return joined;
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
