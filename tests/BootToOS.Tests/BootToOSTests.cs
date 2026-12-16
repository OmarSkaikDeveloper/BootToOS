using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using BootToOS.Boot;
using BootToOS.Localization;
using BootToOS.Security;
using BootToOS.UI;
using Xunit;

namespace BootToOS.Tests
{
    // All tests are read-only / in-memory and make zero system changes.

    public class PinSecurityTests
    {
        [Fact]
        public void HashAndVerify()
        {
            (string hash, string salt) = PinSecurity.HashPin("2580#Boot");
            Assert.False(string.IsNullOrWhiteSpace(hash));
            Assert.False(string.IsNullOrWhiteSpace(salt));
            Assert.True(PinSecurity.VerifyPin("2580#Boot", hash, salt), "Correct PIN should verify.");
            Assert.False(PinSecurity.VerifyPin("2581#Boot", hash, salt), "Wrong PIN should fail.");
            Assert.False(PinSecurity.VerifyPin("", hash, salt), "Empty PIN should fail.");
        }

        [Fact]
        public void ShortPinThrows()
        {
            Assert.Throws<ArgumentException>(() => PinSecurity.HashPin("123"));
            Assert.Throws<ArgumentException>(() => PinSecurity.HashPin("12345"));
        }

        [Theory]
        [InlineData(null, false)]
        [InlineData("", false)]
        [InlineData("1234", false)]
        [InlineData("12345", false)]
        [InlineData("123456", true)]
        public void NewPinNeedsSixCharacters(string? pin, bool expected)
        {
            Assert.Equal(expected, PinSecurity.IsAcceptableNewPin(pin));
        }

        [Fact]
        public void OldFourDigitPinStillVerifies()
        {
            // Simulates a PIN stored by an older version that allowed 4 characters.
            byte[] salt = new byte[PinSecurity.SaltSizeBytes];
            byte[] hash = System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(
                "1234", salt, PinSecurity.Iterations,
                System.Security.Cryptography.HashAlgorithmName.SHA256, PinSecurity.HashSizeBytes);

            Assert.True(PinSecurity.VerifyPin("1234", Convert.ToBase64String(hash), Convert.ToBase64String(salt)));
        }
    }

    public class LockScreenPolicyTests
    {
        [Theory]
        [InlineData((int)PinState.Set, true)]
        [InlineData((int)PinState.NotSet, false)]
        [InlineData((int)PinState.Unreadable, false)]
        public void LockScreenFailsClosedWithoutReadablePin(int state, bool expected)
        {
            Assert.Equal(expected, LockScreenPolicy.CanUnlockWithPin((PinState)state));
        }

        [Fact]
        public void OnlyRegisteredNonWindowsTargetsAreOffered()
        {
            var targets = new[]
            {
                new BootTarget { Id = "windows", IsRegisteredInUefi = true, IsCurrentWindows = true },
                new BootTarget { Id = "fydeos", IsRegisteredInUefi = true },
                new BootTarget { Id = "esp:unregistered", IsRegisteredInUefi = false }
            };

            List<BootTarget> offered = LockScreenPolicy.FilterTargets(targets);

            Assert.Single(offered);
            Assert.Equal("fydeos", offered[0].Id);
        }

        [Fact]
        public void NoFallbackToWindowsWhenNothingElseIsRegistered()
        {
            var targets = new[]
            {
                new BootTarget { Id = "windows", IsRegisteredInUefi = true, IsCurrentWindows = true },
                new BootTarget { Id = "esp:unregistered", IsRegisteredInUefi = false }
            };

            Assert.Empty(LockScreenPolicy.FilterTargets(targets));
        }

        // The list from the user's PC: Windows + FydeOS, plus the disk's default loader and an old rEFInd folder.
        private static BootTarget[] DualBootWithExtras() => new[]
        {
            new BootTarget { Id = "fydeos", EfiPath = @"\EFI\fydeos\bootx64.efi", IsRegisteredInUefi = true },
            new BootTarget { Id = "disk", EfiPath = @"\efi\boot\bootx64.efi", IsRegisteredInUefi = true },
            new BootTarget { Id = "refind", EfiPath = @"\EFI\refind\refind_x64.efi", IsRegisteredInUefi = false },
            new BootTarget { Id = "windows", EfiPath = @"\EFI\Microsoft\Boot\bootmgfw.efi", IsRegisteredInUefi = true, IsCurrentWindows = true }
        };

        [Fact]
        public void ExtraEntriesAreHiddenByDefault()
        {
            List<BootTarget> shown = TargetVisibility.Filter(DualBootWithExtras(), showAll: false, pinnedId: null,
                out int hidden, out int extra);

            Assert.Equal(new[] { "fydeos", "windows" }, shown.Select(t => t.Id));
            Assert.Equal(2, hidden);
            Assert.Equal(2, extra);
        }

        [Fact]
        public void ShowAllShowsEverything()
        {
            List<BootTarget> shown = TargetVisibility.Filter(DualBootWithExtras(), showAll: true, pinnedId: null,
                out int hidden, out int extra);

            Assert.Equal(4, shown.Count);
            Assert.Equal(0, hidden);
            Assert.Equal(2, extra);
        }

        [Fact]
        public void PinnedEntryIsNeverHidden()
        {
            List<BootTarget> shown = TargetVisibility.Filter(DualBootWithExtras(), showAll: false, pinnedId: "REFIND",
                out int hidden, out _);

            Assert.Contains(shown, t => t.Id == "refind");
            Assert.Equal(1, hidden);
        }

        [Fact]
        public void NothingIsHiddenWhenItWouldLeaveOnlyWindows()
        {
            var targets = new[]
            {
                new BootTarget { Id = "disk", EfiPath = @"\EFI\BOOT\BOOTX64.EFI", IsRegisteredInUefi = true },
                new BootTarget { Id = "windows", IsRegisteredInUefi = true, IsCurrentWindows = true }
            };

            List<BootTarget> shown = TargetVisibility.Filter(targets, showAll: false, pinnedId: null,
                out int hidden, out int extra);

            Assert.Equal(2, shown.Count);
            Assert.Equal(0, hidden);
            Assert.Equal(0, extra);
        }

        [Theory]
        [InlineData(@"\EFI\BOOT\BOOTX64.EFI", true)]
        [InlineData(@"/efi/boot/bootx64.efi", true)]
        [InlineData(@"\EFI\fydeos\bootx64.efi", false)]
        [InlineData(@"\EFI\Microsoft\Boot\bootmgfw.efi", false)]
        public void DetectsDiskDefaultLoader(string path, bool expected)
        {
            Assert.Equal(expected, TargetVisibility.IsFallbackLoader(new BootTarget { EfiPath = path }));
        }

        [Theory]
        [InlineData(false, false, false)]
        [InlineData(false, true, false)]
        [InlineData(true, false, false)]
        [InlineData(true, true, true)]
        public void OpenAppsShownOnlyAfterPin(bool settingEnabled, bool pinVerified, bool expected)
        {
            Assert.Equal(expected, LockScreenPolicy.CanShowOpenApps(settingEnabled, pinVerified));
        }

        [Theory]
        [InlineData(1, 0)]
        [InlineData(4, 0)]
        [InlineData(5, 30)]
        [InlineData(8, 120)]
        [InlineData(10, 300)]
        public void LockoutCurve(int attempts, int expectedSeconds)
        {
            Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), PinSecurity.GetLockoutDuration(attempts));
        }
    }

    public class PeValidatorTests
    {
        [Fact]
        public void ValidX64EfiApplication()
        {
            byte[] validX64 = BuildSyntheticPe(PeValidator.ImageFileMachineAmd64, PeValidator.ImageSubsystemEfiApplication);
            using var ms = new MemoryStream(validX64);

            PeValidationResult res = PeValidator.ValidateStream(ms, Architecture.X64);
            Assert.True(res.IsValidEfiApplication && res.MatchesHostArchitecture, "Valid x64 EFI app should pass on x64.");

            ms.Position = 0;
            PeValidationResult wrongArch = PeValidator.ValidateStream(ms, Architecture.Arm64);
            Assert.True(wrongArch.IsValidEfiApplication && !wrongArch.MatchesHostArchitecture, "x64 EFI should not match Arm64 host.");
        }

        [Fact]
        public void UefiDriverRejected()
        {
            byte[] driverPe = BuildSyntheticPe(PeValidator.ImageFileMachineAmd64, 11); // EFI_BOOT_SERVICE_DRIVER
            using var ms = new MemoryStream(driverPe);
            Assert.False(PeValidator.ValidateStream(ms, Architecture.X64).IsValidEfiApplication);
        }

        [Fact]
        public void NonPeRejected()
        {
            using var ms = new MemoryStream(Encoding.ASCII.GetBytes("NOT_A_PE_FILE_AT_ALL_000000000000000000"));
            Assert.False(PeValidator.ValidateStream(ms, Architecture.X64).IsValidEfiApplication);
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

            BitConverter.GetBytes(machine).CopyTo(buf, peOffset + 4);
            BitConverter.GetBytes((ushort)112).CopyTo(buf, peOffset + 20);

            int optStart = peOffset + 24;
            BitConverter.GetBytes((ushort)0x020B).CopyTo(buf, optStart); // PE32+
            BitConverter.GetBytes(subsystem).CopyTo(buf, optStart + 68);
            return buf;
        }
    }

    public class UefiNvramReaderTests
    {
        [Fact]
        public void ParseBinaryLoadOption()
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
            dp.Write(expectedPartGuid.ToByteArray()); // Signature
            dp.WriteByte(2); // GPT
            dp.WriteByte(2); // SignatureType = GPT GUID

            // Media FilePath Device Path (Type 4, SubType 4)
            byte[] pathBytes = Encoding.Unicode.GetBytes(efiPath + "\0");
            dp.WriteByte(4);
            dp.WriteByte(4);
            dp.Write(BitConverter.GetBytes((ushort)(4 + pathBytes.Length)));
            dp.Write(pathBytes);

            // End of Device Path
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
            Assert.NotNull(parsed);
            Assert.Equal((ushort)0x0003, parsed!.BootNum);
            Assert.Equal(desc, parsed.Description);
            Assert.Equal(expectedPartGuid, parsed.PartitionGuid);
            Assert.Equal(efiPath, parsed.FilePath, ignoreCase: true);
        }
    }

    public class EspScannerTests
    {
        [Theory]
        [InlineData("mmx64.efi", true)]
        [InlineData("fwupdx64.efi", true)]
        [InlineData("bootx64.efi", false)]
        public void IgnoredHelperBinaries(string fileName, bool ignored)
        {
            Assert.Equal(ignored, EspScanner.IsIgnoredHelperBinary(fileName));
        }

        [Fact]
        public void ClassifyLoaders()
        {
            var fyde = EspScanner.ClassifyLoader(@"\EFI\fydeos\bootx64.efi", "");
            Assert.Equal(OsCategory.FydeOS, fyde.Category);
            Assert.Equal("FydeOS", fyde.DisplayName);

            Assert.Equal(OsCategory.SteamOS, EspScanner.ClassifyLoader(@"\EFI\steamos\steamcl.efi", "").Category);
            Assert.Equal(OsCategory.Linux, EspScanner.ClassifyLoader(@"\EFI\ubuntu\shimx64.efi", "ubuntu").Category);
        }
    }

    public class BootManagerTests
    {
        [Fact]
        public void ParseFirmwareEntries()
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
            Assert.Equal(3, entries.Count);
            Assert.Equal("{11111111-2222-3333-4444-555555555555}", entries[2].Identifier);
            Assert.Equal(@"\EFI\fydeos\bootx64.efi", entries[2].Path);
            Assert.Equal(@"\Device\HarddiskVolume5", entries[2].Device);
            Assert.Equal("FydeOS", entries[2].Description);
        }

        [Fact]
        public void IdentifierAndPathValidation()
        {
            Assert.True(BootManager.IsValidBcdIdentifier("{11111111-2222-3333-4444-555555555555}"));
            Assert.False(BootManager.IsValidBcdIdentifier("{1111} & calc.exe"));
            Assert.True(BootManager.IsSafeEfiPath(@"\EFI\fydeos\bootx64.efi"));
            Assert.False(BootManager.IsSafeEfiPath(@"\EFI\fydeos\..\..\Windows\System32\cmd.exe"));
            Assert.False(BootManager.IsSafeEfiPath(@"\EFI\fydeos\boot.efi & calc"));
            Assert.Equal("FydeOS  calc test", BootManager.SanitizeDescription("FydeOS & calc \"test\""));
        }

        [Theory]
        [InlineData(0u, false)]
        [InlineData(1u, true)]
        [InlineData(2u, null)]
        public void ParseBitLockerProtectionStatus(uint status, bool? expected)
        {
            Assert.Equal(expected, BootManager.ParseBitLockerProtectionStatus(status));
        }

        [Fact]
        public void ParseBitLockerProtectionStatus_Null()
        {
            Assert.Null(BootManager.ParseBitLockerProtectionStatus(null));
        }

        [Fact]
        public void RunSystemCommandCapturesAllOutput()
        {
            // cmd.exe /c echo is harmless; verifies that output is fully drained before returning.
            string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            BootManager.CommandResult res = BootManager.RunSystemCommand(cmd, "/c", "for /L %i in (1,1,300) do @echo line%i");
            Assert.Equal(0, res.ExitCode);
            Assert.Contains("line300", res.StandardOutput);
        }
    }

    public class AclHelperTests
    {
        [Fact]
        public void TrailingSeparator()
        {
            Assert.EndsWith("\\", AclHelper.EnsureTrailingSeparator(@"C:\Program Files\BootToOS"));
        }

        [Fact]
        public void System32IsProtectedAndTempIsNot()
        {
            Assert.False(AclHelper.HasAnyReparsePointInPath(Environment.SystemDirectory));
            Assert.True(AclHelper.IsPathAdminProtected(SystemPaths.BcdEditExe, out string sysReason), sysReason);

            string userTemp = Path.Combine(Path.GetTempPath(), "BootToOS_AclTest_" + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(userTemp, "test");
            try
            {
                Assert.False(AclHelper.IsPathAdminProtected(userTemp, out _), "User temp file must NOT be treated as admin-protected.");
            }
            finally
            {
                try { File.Delete(userTemp); } catch { }
            }
        }
    }

    public class LocalizationTests
    {
        [Fact]
        public void EnglishAndArabicDiffer()
        {
            LocalizationManager.Initialize("en");
            string enTitle = LocalizationManager.T("WindowTitleMain");
            LocalizationManager.Initialize("ar");
            string arTitle = LocalizationManager.T("WindowTitleMain");

            Assert.False(string.IsNullOrWhiteSpace(enTitle));
            Assert.False(string.IsNullOrWhiteSpace(arTitle));
            Assert.NotEqual(enTitle, arTitle);
        }

        [Fact]
        public void EveryKeyHasBothTranslations()
        {
            Dictionary<string, string> en = ReadTable("English");
            Dictionary<string, string> ar = ReadTable("Arabic");

            Assert.Empty(en.Keys.Except(ar.Keys));
            Assert.Empty(ar.Keys.Except(en.Keys));
        }

        private static Dictionary<string, string> ReadTable(string fieldName)
        {
            FieldInfo? field = typeof(LocalizationManager).GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(field);
            return (Dictionary<string, string>)field!.GetValue(null)!;
        }
    }

    public class FeedbackReporterTests
    {
        [Fact]
        public void BugReportUrlPrefillsSystemField()
        {
            string url = FeedbackReporter.BuildBugReportUrl("BootToOS version: 2.0.0\nSecure Boot: on & more");
            Assert.StartsWith(FeedbackReporter.RepositoryUrl + "/issues/new?template=bug_report.yml&system=", url);
            Assert.DoesNotContain("\n", url);
            Assert.DoesNotContain(" & ", url);
            Assert.Contains("%26", url); // '&' must be escaped
        }

        [Fact]
        public void SystemDetailsAreBounded()
        {
            var targets = new List<BootTarget>();
            for (int i = 0; i < 50; i++)
                targets.Add(new BootTarget { DisplayName = new string('x', 100), EfiPath = @"\EFI\x\bootx64.efi" });

            string details = FeedbackReporter.CollectSystemDetails(null, targets);
            Assert.Contains("BootToOS version:", details);
            Assert.True(details.Length <= 1500);
        }

        [Fact]
        public void OnlyRepositoryLinksAreOpened()
        {
            Assert.False(FeedbackReporter.TryOpen("file:///C:/Windows/System32/cmd.exe"));
            Assert.False(FeedbackReporter.TryOpen("C:\\Windows\\System32\\cmd.exe"));
            Assert.False(FeedbackReporter.TryOpen("mailto:someone@example.com"));
            Assert.False(FeedbackReporter.TryOpen("https://example.com/"));
        }
    }
}
