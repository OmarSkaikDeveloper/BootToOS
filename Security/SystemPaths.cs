using System;
using System.IO;

namespace BootToOS.Security
{
    /// <summary>
    /// Resolves trusted Windows system tool paths under System32 to avoid PATH hijacking.
    /// </summary>
    internal static class SystemPaths
    {
        private static string SystemDir => Environment.GetFolderPath(Environment.SpecialFolder.System);

        public static string BcdEditExe => Path.Combine(SystemDir, "bcdedit.exe");
        public static string MountVolExe => Path.Combine(SystemDir, "mountvol.exe");
        public static string ShutdownExe => Path.Combine(SystemDir, "shutdown.exe");
        public static string ScExe => Path.Combine(SystemDir, "sc.exe");
        public static string ManageBdeExe => Path.Combine(SystemDir, "manage-bde.exe");
        public static string ExplorerExe => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "explorer.exe");
    }
}
