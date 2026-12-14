using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using BootToOS.Localization;
using BootToOS.Security;

namespace BootToOS.Service
{
    /// <summary>
    /// Installs, removes, and queries BootToOSService with strict NTFS ACL verification and legacy FydeOSBoot cleanup.
    /// </summary>
    internal static class ServiceInstaller
    {
        public const string ServiceName = "BootToOSService";
        private const string LegacyServiceName = "FydeOSBootService";

        public static string InstallDirectory => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "BootToOS");

        private static string LegacyInstallDir1 => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "FydeOS Boot");

        private static string LegacyInstallDir2 => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "FydeOSBoot");

        public static string InstalledExePath => Path.Combine(InstallDirectory, "BootToOS.exe");

        public static bool IsServiceInstalled()
        {
            try
            {
                (int exitCode, _) = RunSc($"query {ServiceName}");
                return exitCode == 0;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsServiceRunning()
        {
            try
            {
                (int exitCode, string output) = RunSc($"query {ServiceName}");
                if (exitCode != 0)
                    return false;

                return output.IndexOf("RUNNING", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       output.IndexOf(": 4", StringComparison.Ordinal) >= 0;
            }
            catch
            {
                return false;
            }
        }

        public static void Install(bool silent = false, bool inPlace = false, bool enableLockScreen = true)
        {
            try
            {
                CleanupLegacyServiceAndFiles();

                RunSc($"stop {ServiceName}");
                Thread.Sleep(600);
                KillProcessesInDirectory(inPlace ? Path.GetDirectoryName(Environment.ProcessPath) : InstallDirectory);
                RunSc($"delete {ServiceName}");
                Thread.Sleep(400);

                string serviceExePath;
                if (inPlace)
                {
                    serviceExePath = Environment.ProcessPath
                        ?? throw new InvalidOperationException("Cannot determine current executable path.");

                    if (!AclHelper.IsPathAdminProtected(serviceExePath, out string reason))
                    {
                        throw new UnauthorizedAccessException(
                            LocalizationManager.Format("ErrorUnsafeInstallPath", $"{serviceExePath} ({reason})"));
                    }
                }
                else
                {
                    string sourceDir = Path.GetFullPath(AppContext.BaseDirectory)
                        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    string targetDir = Path.GetFullPath(InstallDirectory)
                        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

                    AclHelper.EnsureAdminOnlyDirectory(targetDir);
                    if (!string.Equals(sourceDir, targetDir, StringComparison.OrdinalIgnoreCase))
                    {
                        CopyDirectory(sourceDir, targetDir);
                        AclHelper.EnsureAdminOnlyDirectory(targetDir);
                    }

                    serviceExePath = InstalledExePath;
                }

                if (!File.Exists(serviceExePath))
                    throw new FileNotFoundException("BootToOS.exe not found.", serviceExePath);

                BootSettings settings = ProtectedConfigStore.LoadSettings();
                settings.LockScreenEnabled = enableLockScreen;
                ProtectedConfigStore.SaveSettings(settings);

                string binPathArg = $"\\\"{serviceExePath}\\\" --service";
                var createResult = RunSc(
                    $"create {ServiceName} " +
                    $"binPath= \"{binPathArg}\" " +
                    $"start= auto " +
                    $"obj= LocalSystem " +
                    $"DisplayName= \"{LocalizationManager.T("ServiceDisplayName")}\"");

                if (createResult.ExitCode != 0)
                    throw new InvalidOperationException($"Failed to create service:\n{createResult.Output}");

                RunSc($"description {ServiceName} \"{LocalizationManager.T("ServiceDescription")}\"");
                RunSc($"failure {ServiceName} reset= 86400 actions= restart/5000/restart/5000/restart/10000");

                var startResult = RunSc($"start {ServiceName}");
                if (startResult.ExitCode != 0)
                    throw new InvalidOperationException($"Service created but failed to start:\n{startResult.Output}");

                ProtectedConfigStore.WriteAuditLog($"Installed and started {ServiceName} at '{serviceExePath}'.");

                if (!silent)
                {
                    MessageBox.Show(
                        $"BootToOS Service installed and started.\nPath: {serviceExePath}",
                        "BootToOS",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                ProtectedConfigStore.WriteAuditLog($"Service install failed: {ex.Message}");
                if (!silent)
                {
                    MessageBox.Show(ex.Message, "BootToOS", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                Environment.ExitCode = 1;
            }
        }

        public static void Uninstall(bool silent = false, bool serviceOnly = false)
        {
            try
            {
                CleanupLegacyServiceAndFiles();

                BootSettings settings = ProtectedConfigStore.LoadSettings();
                settings.LockScreenEnabled = false;
                ProtectedConfigStore.SaveSettings(settings);

                RunSc($"stop {ServiceName}");
                Thread.Sleep(600);
                KillProcessesInDirectory(serviceOnly ? Path.GetDirectoryName(Environment.ProcessPath) : InstallDirectory);

                var deleteResult = RunSc($"delete {ServiceName}");
                if (deleteResult.ExitCode != 0 && deleteResult.ExitCode != 1060)
                    throw new InvalidOperationException($"Failed to delete service:\n{deleteResult.Output}");

                if (!serviceOnly)
                {
                    string currentExe = Path.GetFullPath(Environment.ProcessPath ?? string.Empty);
                    DeleteDirectoryIfSafe(InstallDirectory, currentExe);
                }

                ProtectedConfigStore.WriteAuditLog($"Uninstalled {ServiceName} (serviceOnly={serviceOnly}).");

                if (!silent)
                {
                    MessageBox.Show(
                        "BootToOS Service stopped and removed.",
                        "BootToOS",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                ProtectedConfigStore.WriteAuditLog($"Service uninstall failed: {ex.Message}");
                if (!silent)
                {
                    MessageBox.Show(ex.Message, "BootToOS", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                Environment.ExitCode = 1;
            }
        }

        public static void CleanupLegacyServiceAndFiles()
        {
            try
            {
                RunSc($"stop {LegacyServiceName}");
                Thread.Sleep(400);
                KillProcessesByNameInDir("FydeOSBoot", LegacyInstallDir1);
                KillProcessesByNameInDir("FydeOSBoot", LegacyInstallDir2);
                RunSc($"delete {LegacyServiceName}");

                string currentExe = Path.GetFullPath(Environment.ProcessPath ?? string.Empty);
                DeleteDirectoryIfSafe(LegacyInstallDir1, currentExe);
                DeleteDirectoryIfSafe(LegacyInstallDir2, currentExe);
            }
            catch
            {
                // Best-effort legacy cleanup.
            }
        }

        private static void DeleteDirectoryIfSafe(string dirPath, string currentExeFull)
        {
            string dirWithSep = AclHelper.EnsureTrailingSeparator(dirPath);
            if (!currentExeFull.StartsWith(dirWithSep, StringComparison.OrdinalIgnoreCase) &&
                Directory.Exists(dirPath) &&
                !AclHelper.HasAnyReparsePointInPath(dirPath))
            {
                Directory.Delete(dirPath, recursive: true);
            }
        }

        private static void KillProcessesInDirectory(string? dirPath)
        {
            if (string.IsNullOrWhiteSpace(dirPath))
                return;

            KillProcessesByNameInDir("BootToOS", dirPath);
        }

        private static void KillProcessesByNameInDir(string processName, string dirPath)
        {
            int currentPid = Environment.ProcessId;
            string dirWithSep = AclHelper.EnsureTrailingSeparator(dirPath);

            foreach (Process proc in Process.GetProcessesByName(processName))
            {
                try
                {
                    if (proc.Id == currentPid)
                        continue;

                    string? path = proc.MainModule?.FileName;
                    if (string.IsNullOrEmpty(path))
                        continue;

                    string fullPath = Path.GetFullPath(path);
                    if (fullPath.StartsWith(dirWithSep, StringComparison.OrdinalIgnoreCase))
                    {
                        proc.Kill(entireProcessTree: true);
                        proc.WaitForExit(1500);
                    }
                }
                catch
                {
                    // Ignore inaccessible or already exited processes.
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }

        private static void CopyDirectory(string sourceDir, string targetDir)
        {
            Directory.CreateDirectory(targetDir);
            foreach (string file in Directory.GetFiles(sourceDir))
            {
                string fileName = Path.GetFileName(file);
                if (fileName.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase))
                    continue;
                File.Copy(file, Path.Combine(targetDir, fileName), overwrite: true);
            }

            foreach (string subDir in Directory.GetDirectories(sourceDir))
            {
                string dirName = Path.GetFileName(subDir);
                CopyDirectory(subDir, Path.Combine(targetDir, dirName));
            }
        }

        private static (int ExitCode, string Output) RunSc(string arguments)
        {
            var psi = new ProcessStartInfo
            {
                FileName = SystemPaths.ScExe,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using Process proc = Process.Start(psi) ?? throw new InvalidOperationException("Unable to start sc.exe");
            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(10_000);
            string combined = string.Join(Environment.NewLine, new[] { stdout.Trim(), stderr.Trim() }).Trim();
            return (proc.HasExited ? proc.ExitCode : -1, combined);
        }
    }
}
