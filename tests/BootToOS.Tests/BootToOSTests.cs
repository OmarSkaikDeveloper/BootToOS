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
        [InlineData(15, 900)]
        [InlineData(20, 3600)]
        [InlineData(500, 3600)]
        public void LockoutCurve(int attempts, int expectedSeconds)
        {
            Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), PinSecurity.GetLockoutDuration(attempts));
        }

        [Fact]
        public void PinLengthLimits()
        {
            Assert.False(PinSecurity.IsAcceptableNewPin("12345"));
            Assert.True(PinSecurity.IsAcceptableNewPin("123456"));
            Assert.True(PinSecurity.IsAcceptableNewPin(new string('7', PinSecurity.MaxPinLength)));
            Assert.False(PinSecurity.IsAcceptableNewPin(new string('7', PinSecurity.MaxPinLength + 1)));
        }
    }

    public class AuditLogTests
    {
        [Fact]
        public void LineBreaksCannotForgeLogLines()
        {
            string forged = "FydeOS\r\n[2026-01-01 00:00:00Z] Installed and started BootToOSService";
            string clean = ProtectedConfigStore.SanitizeLogMessage(forged);
            Assert.DoesNotContain("\n", clean);
            Assert.DoesNotContain("\r", clean);
            Assert.Contains("FydeOS | [2026-01-01", clean);
        }

        [Fact]
        public void OtherControlCharactersAreReplaced()
        {
            Assert.Equal("a b c", ProtectedConfigStore.SanitizeLogMessage("a\u0007b" + (char)0x2028 + "c"));
            Assert.Equal(string.Empty, ProtectedConfigStore.SanitizeLogMessage(null));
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

        private static byte[] BuildLoadOption(string description, params (byte Type, byte SubType, byte[] Data)[] nodes)
        {
            using var dp = new MemoryStream();
            foreach (var (type, subType, data) in nodes)
            {
                dp.WriteByte(type);
                dp.WriteByte(subType);
                dp.Write(BitConverter.GetBytes((ushort)(4 + data.Length)));
                dp.Write(data);
            }
            byte[] dpBytes = dp.ToArray();

            using var opt = new MemoryStream();
            opt.Write(BitConverter.GetBytes((uint)1));
            opt.Write(BitConverter.GetBytes((ushort)dpBytes.Length));
            opt.Write(Encoding.Unicode.GetBytes(description + "\0"));
            opt.Write(dpBytes);
            return opt.ToArray();
        }

        private static (byte, byte, byte[]) FileNode(string path) => (4, 4, Encoding.Unicode.GetBytes(path + "\0"));

        [Fact]
        public void SplitFilePathIsJoinedWithSeparator()
        {
            byte[] option = BuildLoadOption("ubuntu",
                FileNode(@"\EFI\ubuntu"),
                FileNode("grubx64.efi"),
                ((byte)0x7F, (byte)0xFF, Array.Empty<byte>()));

            Assert.Equal(@"\EFI\ubuntu\grubx64.efi", UefiNvramReader.ParseLoadOption(1, option)!.FilePath);
        }

        [Fact]
        public void OnlyTheFirstPathInstanceIsUsed()
        {
            byte[] option = BuildLoadOption("multi",
                FileNode(@"\EFI\first\a.efi"),
                ((byte)0x7F, (byte)0x01, Array.Empty<byte>()), // end of this instance
                FileNode(@"\EFI\second\b.efi"),
                ((byte)0x7F, (byte)0xFF, Array.Empty<byte>()));

            Assert.Equal(@"\EFI\first\a.efi", UefiNvramReader.ParseLoadOption(1, option)!.FilePath);
        }

        [Fact]
        public void TruncatedOptionsAreRejected()
        {
            Assert.Null(UefiNvramReader.ParseLoadOption(1, new byte[7]));
            // Description without its UTF-16 terminator.
            byte[] noTerminator = new byte[10];
            noTerminator[6] = (byte)'A';
            noTerminator[8] = (byte)'B';
            Assert.Null(UefiNvramReader.ParseLoadOption(1, noTerminator));
        }

        [Theory]
        [InlineData(new[] { @"\EFI\ubuntu", "grubx64.efi" }, @"\EFI\ubuntu\grubx64.efi")]
        [InlineData(new[] { @"\EFI\ubuntu\", @"\grubx64.efi" }, @"\EFI\ubuntu\grubx64.efi")]
        [InlineData(new[] { "EFI/BOOT/BOOTX64.EFI" }, @"\EFI\BOOT\BOOTX64.EFI")]
        public void CombinePathSegments(string[] segments, string expected)
        {
            Assert.Equal(expected, UefiNvramReader.CombinePathSegments(segments));
        }

        [Fact]
        public void BootOrderIsRestoredWhenTheFirstEntryChanged()
        {
            ushort[] before = { 0x0001, 0x0002 };
            ushort[] after = { 0x0005, 0x0001, 0x0002 };
            Assert.Equal(new ushort[] { 0x0001, 0x0002, 0x0005 }, UefiNvramReader.ComputeRestoredBootOrder(before, after));
        }

        [Fact]
        public void BootOrderIsLeftAloneWhenTheFirstEntryIsTheSame()
        {
            Assert.Null(UefiNvramReader.ComputeRestoredBootOrder(new ushort[] { 1, 2 }, new ushort[] { 1, 2, 5 }));
            Assert.Null(UefiNvramReader.ComputeRestoredBootOrder(null, new ushort[] { 1 }));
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
            Assert.Equal(OsCategory.SteamOS, EspScanner.ClassifyLoader(@"\EFI\bazzite\shimx64.efi", "").Category);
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
            // {fwbootmgr}'s displayorder mentions {bootmgr}; the block must still be read as {fwbootmgr}.
            Assert.Equal("{fwbootmgr}", entries[0].Identifier);
            Assert.Equal("{bootmgr}", entries[1].Identifier);
            Assert.Equal("Windows Boot Manager", entries[1].Description);
            Assert.Equal("{11111111-2222-3333-4444-555555555555}", entries[2].Identifier);
            Assert.Equal(@"\EFI\fydeos\bootx64.efi", entries[2].Path);
            Assert.Equal(@"\Device\HarddiskVolume5", entries[2].Device);
            Assert.Equal("FydeOS", entries[2].Description);
        }

        [Fact]
        public void ParseGermanFirmwareEntriesWithDescriptionBeforePath()
        {
            // German Windows translates the keys, and the description can come before the path.
            string sampleBcd = """
                Start-Manager für Firmware
                --------------------------
                Bezeichner              {a5a30fa2-3d06-4e9f-b5f4-a01df9d1fcba}
                displayorder            {9dea862c-5cdd-4e70-acc1-f32b344d4795}
                                        {11111111-2222-3333-4444-555555555555}
                Timeout                 2

                Firmwareanwendung (101fffff)
                ----------------------------
                Bezeichner              {11111111-2222-3333-4444-555555555555}
                Beschreibung            FydeOS
                Gerät                   partition=\Device\HarddiskVolume5
                Pfad                    \EFI\fydeos\bootx64.efi
                """;

            IReadOnlyList<FirmwareEntry> entries = BootManager.ParseFirmwareEntries(sampleBcd);
            Assert.Equal(2, entries.Count);
            Assert.Equal("{a5a30fa2-3d06-4e9f-b5f4-a01df9d1fcba}", entries[0].Identifier);
            Assert.Equal("{11111111-2222-3333-4444-555555555555}", entries[1].Identifier);
            Assert.Equal("FydeOS", entries[1].Description);
            Assert.Equal(@"\EFI\fydeos\bootx64.efi", entries[1].Path);
            Assert.Equal(@"\Device\HarddiskVolume5", entries[1].Device);
        }

        [Fact]
        public void NvramMatchSkipsTakenOptionsAndOtherPartitions()
        {
            Guid espA = Guid.NewGuid();
            Guid espB = Guid.NewGuid();
            var esps = new Dictionary<Guid, DiscoveredEfiLoader>
            {
                [espA] = new() { PartitionGuid = espA, KernelDevicePath = @"\Device\HarddiskVolume1" },
                [espB] = new() { PartitionGuid = espB, KernelDevicePath = @"\Device\HarddiskVolume7" }
            };
            var options = new List<UefiLoadOption>
            {
                new() { BootNum = 1, FilePath = @"\EFI\BOOT\BOOTX64.EFI", PartitionGuid = espA, Description = "Disk A" },
                new() { BootNum = 2, FilePath = @"\EFI\BOOT\BOOTX64.EFI", PartitionGuid = espB, Description = "Disk B" }
            };
            var bcdOnDiskB = new FirmwareEntry { Path = @"\EFI\BOOT\BOOTX64.EFI", Device = @"\Device\HarddiskVolume7", Description = "x" };

            Assert.Equal((ushort)2, BootManager.FindMatchingNvramOption(options, bcdOnDiskB, new HashSet<ushort>(), esps)!.BootNum);

            var bcdUnknownDisk = new FirmwareEntry { Path = @"\EFI\BOOT\BOOTX64.EFI", Description = "x" };
            Assert.Equal((ushort)2, BootManager.FindMatchingNvramOption(options, bcdUnknownDisk, new HashSet<ushort> { 1 }, esps)!.BootNum);
            Assert.Null(BootManager.FindMatchingNvramOption(options, bcdUnknownDisk, new HashSet<ushort> { 1, 2 }, esps));
        }

        [Fact]
        public void LoaderOnAnotherDiskIsNotTreatedAsRegistered()
        {
            var registered = new BootTarget { EfiPath = @"\EFI\BOOT\BOOTX64.EFI", DeviceString = @"\Device\HarddiskVolume1" };
            var onOtherDisk = new DiscoveredEfiLoader { EfiPath = @"\EFI\BOOT\BOOTX64.EFI", KernelDevicePath = @"\Device\HarddiskVolume7" };
            var onSameDisk = new DiscoveredEfiLoader { EfiPath = @"\EFI\BOOT\BOOTX64.EFI", KernelDevicePath = @"\Device\HarddiskVolume1" };

            Assert.False(BootManager.IsSamePartition(registered, onOtherDisk, fixedEspCount: 2));
            Assert.True(BootManager.IsSamePartition(registered, onSameDisk, fixedEspCount: 2));

            var unknown = new BootTarget { EfiPath = @"\EFI\BOOT\BOOTX64.EFI" };
            Assert.True(BootManager.IsSamePartition(unknown, onOtherDisk, fixedEspCount: 1));
            Assert.False(BootManager.IsSamePartition(unknown, onOtherDisk, fixedEspCount: 2));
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

        [Fact]
        public void FoldersAboveProgramFilesAreProtected()
        {
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            Assert.True(AclHelper.IsAncestorProtected(programFiles, out string r1), r1);
            Assert.True(AclHelper.IsAncestorProtected(Path.GetPathRoot(programFiles)!, out string r2), r2);
        }

        [Fact]
        public void UserProfileFolderIsNotASafeAncestor()
        {
            // Owned by the user, who could rename it and put another folder in its place.
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Assert.False(AclHelper.IsAncestorProtected(profile, out _));
        }
    }

    public class SessionInspectorTests
    {
        [Fact]
        public void OurOwnProcessIsNotLogonUI()
        {
            // Name checks alone are not enough; this process is neither System32\LogonUI.exe nor SYSTEM.
            Assert.False(SessionInspector.IsGenuineLogonUI(Environment.ProcessId));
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
