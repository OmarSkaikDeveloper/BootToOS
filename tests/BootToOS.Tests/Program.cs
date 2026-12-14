using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using BootToOS.Boot;
using BootToOS.Localization;
using BootToOS.Security;

namespace BootToOS.Tests
{
    internal static class Program
    {
        private static int _passed;
        private static int _failed;

        public static int Main()
        {
            Console.WriteLine("Running BootToOS unit tests (read-only/in-memory, zero system changes)...");

            RunTest("PinSecurity_HashAndVerify", TestPinSecurity);
            RunTest("PinSecurity_LockoutCurve", TestLockoutCurve);
            RunTest("PeValidator_ValidAndInvalidEfiBinaries", TestPeValidator);
            RunTest("UefiNvramReader_ParseBinaryLoadOption", TestUefiLoadOptionParser);
            RunTest("EspScanner_ClassifyAndFilterHelpers", TestEspClassification);
            RunTest("BootManager_BcdParserAndValidation", TestBootManagerParsingAndSafety);
            RunTest("AclHelper_TrailingSeparatorAndReparseGuard", TestAclHelpers);
            RunTest("Localization_EnglishArabicParity", TestLocalizationParity);

            Console.WriteLine();
            Console.WriteLine($"Tests complete: {_passed} passed, {_failed} failed.");
            return _failed == 0 ? 0 : 1;
        }

        private static void RunTest(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine($"  [FAIL] {name}: {ex.Message}");
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        private static void TestPinSecurity()
        {
            (string hash, string salt) = PinSecurity.HashPin("2580#Boot");
            Assert(!string.IsNullOrWhiteSpace(hash) && !string.IsNullOrWhiteSpace(salt), "Hash and salt should be generated.");
            Assert(PinSecurity.VerifyPin("2580#Boot", hash, salt), "Correct PIN should verify.");
            Assert(!PinSecurity.VerifyPin("2581#Boot", hash, salt), "Wrong PIN should fail.");
            Assert(!PinSecurity.VerifyPin("", hash, salt), "Empty PIN should fail.");

            bool threwShort = false;
            try { PinSecurity.HashPin("123"); } catch (ArgumentException) { threwShort = true; }
            Assert(threwShort, "PIN shorter than 4 chars should throw.");
        }

        private static void TestLockoutCurve()
        {
            Assert(PinSecurity.GetLockoutDuration(1) == TimeSpan.Zero, "Attempt 1 should have no lockout.");
            Assert(PinSecurity.GetLockoutDuration(4) == TimeSpan.Zero, "Attempt 4 should have no lockout.");
            Assert(PinSecurity.GetLockoutDuration(5) == TimeSpan.FromSeconds(30), "Attempt 5 should trigger 30s lockout.");
            Assert(PinSecurity.GetLockoutDuration(8) == TimeSpan.FromMinutes(2), "Attempt 8 should trigger 2m lockout.");
            Assert(PinSecurity.GetLockoutDuration(10) == TimeSpan.FromMinutes(5), "Attempt 10 should trigger 5m lockout.");
        }

        private static void TestPeValidator()
        {
            byte[] validX64 = BuildSyntheticPe(PeValidator.ImageFileMachineAmd64, PeValidator.ImageSubsystemEfiApplication);
            using (var ms = new MemoryStream(validX64))
            {
                PeValidationResult res = PeValidator.ValidateStream(ms, Architecture.X64);
                Assert(res.IsValidEfiApplication && res.MatchesHostArchitecture, "Valid x64 EFI app should pass on x64.");
                ms.Position = 0;
                PeValidationResult wrongArch = PeValidator.ValidateStream(ms, Architecture.Arm64);
                Assert(wrongArch.IsValidEfiApplication && !wrongArch.MatchesHostArchitecture, "x64 EFI should not match Arm64 host.");
            }

            byte[] driverPe = BuildSyntheticPe(PeValidator.ImageFileMachineAmd64, 11); // EFI_BOOT_SERVICE_DRIVER
            using (var ms = new MemoryStream(driverPe))
            {
                PeValidationResult res = PeValidator.ValidateStream(ms, Architecture.X64);
                Assert(!res.IsValidEfiApplication, "UEFI driver (subsystem 11) must be rejected.");
            }

            using (var badStream = new MemoryStream(Encoding.ASCII.GetBytes("NOT_A_PE_FILE_AT_ALL_000000000000000000")))
            {
                PeValidationResult res = PeValidator.ValidateStream(badStream, Architecture.X64);
                Assert(!res.IsValidEfiApplication, "Non-MZ file must be rejected.");
            }
        }

        private static byte[] BuildSyntheticPe(ushort machine, ushort subsystem)
        {
            byte[] buf = new byte[512];
            buf[0] = (byte)'M';
            buf[1] = (byte)'Z';
            int peOffset = 0x80;
            BitConverter.GetBytes(peOffset).CopyTo(buf, 0x3C);

            buf[peOffset] = (byte)'P';
            buf[peOffset + 1] = (byte)'E';
            buf[peOffset + 2] = 0;
            buf[peOffset + 3] = 0;

            BitConverter.GetBytes(machine).CopyTo(buf, peOffset + 4);
            ushort optSize = 112;
            BitConverter.GetBytes(optSize).CopyTo(buf, peOffset + 20);

            int optStart = peOffset + 24;
            BitConverter.GetBytes((ushort)0x020B).CopyTo(buf, optStart); // PE32+
            BitConverter.GetBytes(subsystem).CopyTo(buf, optStart + 68);
            return buf;
        }

        private static void TestUefiLoadOptionParser()
        {
            Guid expectedPartGuid = Guid.Parse("11223344-5566-7788-99aa-bbccddeeff00");
            string desc = "FydeOS فيدي";
            string efiPath = @"\EFI\fydeos\bootx64.efi";

            using var dp = new MemoryStream();
            // Media HardDrive Device Path (Type 4, SubType 1, Length 42)
            dp.WriteByte(4);
            dp.WriteByte(1);
            dp.Write(BitConverter.GetBytes((ushort)42));
            dp.Write(BitConverter.GetBytes((uint)1)); // PartitionNumber
            dp.Write(new byte[16]); // Start + Size
            dp.Write(expectedPartGuid.ToByteArray()); // Signature (offset 24..40)
            dp.WriteByte(2); // MBR/GPT format = 2 (EFI)
            dp.WriteByte(2); // SignatureType = 2 (GPT GUID)

            // Media FilePath Device Path (Type 4, SubType 4)
            byte[] pathBytes = Encoding.Unicode.GetBytes(efiPath + "\0");
            ushort fpLen = (ushort)(4 + pathBytes.Length);
            dp.WriteByte(4);
            dp.WriteByte(4);
            dp.Write(BitConverter.GetBytes(fpLen));
            dp.Write(pathBytes);

            // End of Device Path (0x7F, 0xFF, 4)
            dp.WriteByte(0x7F);
            dp.WriteByte(0xFF);
            dp.Write(BitConverter.GetBytes((ushort)4));

            byte[] dpBytes = dp.ToArray();
            using var opt = new MemoryStream();
            opt.Write(BitConverter.GetBytes((uint)1)); // LOAD_OPTION_ACTIVE
            opt.Write(BitConverter.GetBytes((ushort)dpBytes.Length));
            opt.Write(Encoding.Unicode.GetBytes(desc + "\0"));
            opt.Write(dpBytes);

            UefiLoadOption? parsed = UefiNvramReader.ParseLoadOption(0x0003, opt.ToArray());
            Assert(parsed != null, "LoadOption should parse.");
            Assert(parsed!.BootNum == 0x0003, "BootNum mismatch.");
            Assert(parsed.Description == desc, $"Unicode description mismatch: {parsed.Description}");
            Assert(parsed.PartitionGuid == expectedPartGuid, "GPT Partition GUID mismatch.");
            Assert(string.Equals(parsed.FilePath, efiPath, StringComparison.OrdinalIgnoreCase), $"FilePath mismatch: {parsed.FilePath}");
        }

        private static void TestEspClassification()
        {
            Assert(EspScanner.IsIgnoredHelperBinary("mmx64.efi"), "mmx64.efi must be ignored.");
            Assert(EspScanner.IsIgnoredHelperBinary("fwupdx64.efi"), "fwupdx64.efi must be ignored.");
            Assert(!EspScanner.IsIgnoredHelperBinary("bootx64.efi"), "bootx64.efi should not be ignored.");

            var fyde = EspScanner.ClassifyLoader(@"\EFI\fydeos\bootx64.efi", "");
            Assert(fyde.Category == OsCategory.FydeOS && fyde.DisplayName == "FydeOS", "Should classify FydeOS.");

            var steam = EspScanner.ClassifyLoader(@"\EFI\steamos\steamcl.efi", "");
            Assert(steam.Category == OsCategory.SteamOS, "Should classify SteamOS.");

            var ubuntu = EspScanner.ClassifyLoader(@"\EFI\ubuntu\shimx64.efi", "ubuntu");
            Assert(ubuntu.Category == OsCategory.Linux, "Should classify Ubuntu as Linux.");
        }

        private static void TestBootManagerParsingAndSafety()
        {
            string sampleBcd = """
                Firmware Boot Manager
                ---------------------
                identifier              {fwbootmgr}
                displayorder            {bootmgr}
                                        {11111111-2222-3333-4444-555555555555}

                Windows Boot Manager
                --------------------
                identifier              {bootmgr}
                device                  partition=\Device\HarddiskVolume1
                path                    \EFI\Microsoft\Boot\bootmgfw.efi
                description             Windows Boot Manager

                Firmware Application (101fffff)
                -------------------------------
                identifier              {11111111-2222-3333-4444-555555555555}
                device                  partition=\Device\HarddiskVolume5
                path                    \EFI\fydeos\bootx64.efi
                description             FydeOS
                """;

            IReadOnlyList<FirmwareEntry> entries = BootManager.ParseFirmwareEntries(sampleBcd);
            Assert(entries.Count == 3, $"Expected 3 entries, got {entries.Count}");
            Assert(entries[2].Identifier == "{11111111-2222-3333-4444-555555555555}", "GUID mismatch.");
            Assert(entries[2].Path == @"\EFI\fydeos\bootx64.efi", "EFI path mismatch.");
            Assert(entries[2].Device == @"\Device\HarddiskVolume5", $"Device mismatch: {entries[2].Device}");
            Assert(entries[2].Description == "FydeOS", "Description mismatch.");

            Assert(BootManager.IsValidBcdIdentifier("{11111111-2222-3333-4444-555555555555}"), "Valid GUID should pass.");
            Assert(!BootManager.IsValidBcdIdentifier("{1111} & calc.exe"), "Injected GUID must fail.");
            Assert(BootManager.IsSafeEfiPath(@"\EFI\fydeos\bootx64.efi"), "Valid EFI path should pass.");
            Assert(!BootManager.IsSafeEfiPath(@"\EFI\fydeos\..\..\Windows\System32\cmd.exe"), "Path traversal must fail.");
            Assert(!BootManager.IsSafeEfiPath(@"\EFI\fydeos\boot.efi & calc"), "Command char in EFI path must fail.");
            Assert(BootManager.SanitizeDescription("FydeOS & calc \"test\"") == "FydeOS  calc test", "Description sanitization mismatch.");
        }

        private static void TestAclHelpers()
        {
            string withSep = AclHelper.EnsureTrailingSeparator(@"C:\Program Files\BootToOS");
            Assert(withSep.EndsWith("\\"), "Must end with trailing separator.");
            Assert(!AclHelper.HasAnyReparsePointInPath(Environment.SystemDirectory), "System32 should not be flagged as reparse point.");
            Assert(AclHelper.IsPathAdminProtected(SystemPaths.BcdEditExe, out string sysReason), $"System32 bcdedit should be admin-protected: {sysReason}");
            string userTemp = Path.Combine(Path.GetTempPath(), "BootToOS_AclTest_" + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(userTemp, "test");
            try
            {
                Assert(!AclHelper.IsPathAdminProtected(userTemp, out _), "User temp file must NOT be treated as admin-protected.");
            }
            finally
            {
                try { File.Delete(userTemp); } catch { }
            }
        }

        private static void TestLocalizationParity()
        {
            LocalizationManager.Initialize("en");
            string enTitle = LocalizationManager.T("WindowTitleMain");
            LocalizationManager.Initialize("ar");
            string arTitle = LocalizationManager.T("WindowTitleMain");
            Assert(!string.IsNullOrWhiteSpace(enTitle) && !string.IsNullOrWhiteSpace(arTitle) && enTitle != arTitle,
                "EN and AR translations must both exist and differ.");
        }
    }
}
