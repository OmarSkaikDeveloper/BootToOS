using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Text;
using BootToOS.Boot;
using BootToOS.Localization;
using BootToOS.Security;
using Microsoft.Win32;

namespace BootToOS.UI
{
    /// <summary>
    /// Builds and opens "report a problem" / "report a security issue" links.
    /// Bug reports go to a pre-filled GitHub issue form; security reports go to GitHub's private advisory form.
    /// Never call this from the Winlogon (lock-screen) process: opening a browser there would run it as SYSTEM.
    /// </summary>
    internal static class FeedbackReporter
    {
        public const string RepositoryUrl = "https://github.com/OmarSkaikDeveloper/BootToOS";
        public const string SecurityAdvisoryUrl = RepositoryUrl + "/security/advisories/new";

        // Keep the pre-filled URL well below GitHub's URL length limit.
        private const int MaxSystemDetailsLength = 1500;

        public static string AppVersion
        {
            get
            {
                string? informational = Assembly.GetExecutingAssembly()
                    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                if (string.IsNullOrWhiteSpace(informational))
                    return Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown";

                int plus = informational.IndexOf('+');
                return plus > 0 ? informational.Substring(0, plus) : informational;
            }
        }

        /// <summary>
        /// Collects non-personal system details (no user names, computer names or window titles).
        /// </summary>
        public static string CollectSystemDetails(FirmwareCompatibilityReport? report, IReadOnlyList<BootTarget>? targets)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"BootToOS version: {AppVersion}");
            sb.AppendLine($"Windows: {ReadWindowsVersion()}");
            sb.AppendLine($"Device: {ReadDeviceModel()}");
            sb.AppendLine($"UI language: {LocalizationManager.CurrentLanguage}");

            if (report != null)
            {
                sb.AppendLine($"Firmware: {report.FirmwareLabel} ({report.Architecture})");
                sb.AppendLine($"Secure Boot: {FormatTriState(report.SecureBootEnabled)}");
                sb.AppendLine($"BitLocker: {FormatTriState(report.BitLockerActive)}");
                sb.AppendLine($"Fast Startup: {FormatTriState(report.FastStartupEnabled)}");
                sb.AppendLine($"Fixed EFI partitions: {report.FixedEspCount}");
                sb.AppendLine($"Lock-screen service: {(report.ServiceInstalled ? (report.ServiceRunning ? "running" : "stopped") : "not installed")}");
            }

            if (targets != null)
            {
                sb.AppendLine($"Boot targets found: {targets.Count}");
                foreach (BootTarget t in targets.Take(12))
                {
                    string source = t.IsRegisteredInUefi ? "UEFI" : "disk";
                    sb.AppendLine($"- {t.DisplayName} [{t.Category}, {source}] {t.EfiPath}");
                }
            }

            string text = sb.ToString().TrimEnd();
            return text.Length > MaxSystemDetailsLength ? text.Substring(0, MaxSystemDetailsLength) : text;
        }

        /// <summary>
        /// GitHub issue-form URL with the "system" field (see .github/ISSUE_TEMPLATE/bug_report.yml) pre-filled.
        /// </summary>
        public static string BuildBugReportUrl(string systemDetails)
        {
            return $"{RepositoryUrl}/issues/new?template=bug_report.yml&system={Uri.EscapeDataString(systemDetails ?? string.Empty)}";
        }

        /// <summary>
        /// Opens a GitHub URL in the user's default browser. Launched through explorer.exe so the browser
        /// does not inherit this app's administrator token.
        /// </summary>
        public static bool TryOpen(string url)
        {
            if (!url.StartsWith(RepositoryUrl + "/", StringComparison.OrdinalIgnoreCase))
                return false;

            // Hard stop: never open a browser as SYSTEM (service / lock-screen listener).
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
            {
                if (identity.IsSystem)
                    return false;
            }

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = SystemPaths.ExplorerExe,
                    UseShellExecute = false
                };
                psi.ArgumentList.Add(url);
                Process.Start(psi)?.Dispose();
                return true;
            }
            catch (Exception ex)
            {
                ProtectedConfigStore.WriteAuditLog($"Failed to open feedback link: {ex.Message}");
                return false;
            }
        }

        private static string FormatTriState(bool? value) => value switch
        {
            true => "on",
            false => "off",
            null => "unknown"
        };

        private static string ReadWindowsVersion()
        {
            try
            {
                using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", false);
                string product = key?.GetValue("ProductName") as string ?? "Windows";
                string display = key?.GetValue("DisplayVersion") as string ?? string.Empty;
                string build = key?.GetValue("CurrentBuild") as string ?? Environment.OSVersion.Version.Build.ToString();
                object? ubr = key?.GetValue("UBR");

                // ProductName still says "Windows 10" on Windows 11; builds >= 22000 are Windows 11.
                if (int.TryParse(build, out int buildNum) && buildNum >= 22000)
                    product = product.Replace("Windows 10", "Windows 11");

                return $"{product} {display} (build {build}{(ubr != null ? "." + ubr : string.Empty)})".Replace("  ", " ");
            }
            catch
            {
                return Environment.OSVersion.VersionString;
            }
        }

        private static string ReadDeviceModel()
        {
            try
            {
                using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS", false);
                string maker = (key?.GetValue("SystemManufacturer") as string ?? string.Empty).Trim();
                string model = (key?.GetValue("SystemProductName") as string ?? string.Empty).Trim();
                string result = $"{maker} {model}".Trim();
                return string.IsNullOrEmpty(result) ? "unknown" : result;
            }
            catch
            {
                return "unknown";
            }
        }
    }
}
