using System;
using System.IO;
using System.Runtime.InteropServices;

namespace BootToOS.Boot
{
    internal readonly record struct PeValidationResult(
        bool IsValidEfiApplication,
        ushort Machine,
        ushort Subsystem,
        bool MatchesHostArchitecture);

    /// <summary>
    /// Validates PE/COFF headers of .efi files to confirm they are genuine UEFI applications matching the host architecture.
    /// </summary>
    internal static class PeValidator
    {
        public const ushort ImageFileMachineI386 = 0x014C;
        public const ushort ImageFileMachineAmd64 = 0x8664;
        public const ushort ImageFileMachineArm64 = 0xAA64;
        public const ushort ImageSubsystemEfiApplication = 10;

        public static PeValidationResult ValidateFile(string filePath)
        {
            try
            {
                using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                return ValidateStream(stream, RuntimeInformation.OSArchitecture);
            }
            catch
            {
                return new PeValidationResult(false, 0, 0, false);
            }
        }

        public static PeValidationResult ValidateStream(Stream stream, Architecture hostArch)
        {
            if (!stream.CanRead || !stream.CanSeek || stream.Length < 0x100)
                return new PeValidationResult(false, 0, 0, false);

            using var reader = new BinaryReader(stream, System.Text.Encoding.ASCII, leaveOpen: true);
            stream.Position = 0;

            ushort mz = reader.ReadUInt16();
            if (mz != 0x5A4D) // 'MZ'
                return new PeValidationResult(false, 0, 0, false);

            stream.Position = 0x3C;
            int peOffset = reader.ReadInt32();
            if (peOffset < 0x40 || peOffset > stream.Length - 24 - 96 || peOffset > 1024 * 1024)
                return new PeValidationResult(false, 0, 0, false);

            stream.Position = peOffset;
            uint peSig = reader.ReadUInt32();
            if (peSig != 0x00004550) // "PE\0\0"
                return new PeValidationResult(false, 0, 0, false);

            ushort machine = reader.ReadUInt16();
            reader.ReadUInt16(); // NumberOfSections
            reader.ReadUInt32(); // TimeDateStamp
            reader.ReadUInt32(); // PointerToSymbolTable
            reader.ReadUInt32(); // NumberOfSymbols
            ushort sizeOfOptionalHeader = reader.ReadUInt16();
            reader.ReadUInt16(); // Characteristics

            if (sizeOfOptionalHeader < 72 || stream.Position + sizeOfOptionalHeader > stream.Length)
                return new PeValidationResult(false, machine, 0, false);

            long optionalStart = stream.Position;
            ushort magic = reader.ReadUInt16();
            if (magic != 0x010B && magic != 0x020B) // PE32 or PE32+
                return new PeValidationResult(false, machine, 0, false);

            // Subsystem is at offset 68 in both PE32 and PE32+ Optional Headers.
            stream.Position = optionalStart + 68;
            ushort subsystem = reader.ReadUInt16();

            bool isEfiApp = subsystem == ImageSubsystemEfiApplication;
            bool matchesArch = hostArch switch
            {
                Architecture.X64 => machine == ImageFileMachineAmd64,
                Architecture.Arm64 => machine == ImageFileMachineArm64,
                Architecture.X86 => machine == ImageFileMachineI386,
                _ => false
            };

            return new PeValidationResult(isEfiApp, machine, subsystem, matchesArch);
        }
    }
}
