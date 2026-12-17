using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace BootToOS.Security
{
    /// <summary>
    /// Enforces strict NTFS ACLs and validates directory safety against symlink/junction and unprivileged write attacks.
    /// </summary>
    internal static class AclHelper
    {
        private static readonly SecurityIdentifier SystemSid = new(WellKnownSidType.LocalSystemSid, null);
        private static readonly SecurityIdentifier AdminsSid = new(WellKnownSidType.BuiltinAdministratorsSid, null);
        private static readonly SecurityIdentifier UsersSid = new(WellKnownSidType.BuiltinUsersSid, null);
        private static readonly SecurityIdentifier? TrustedInstallerSid = TryCreateTrustedInstallerSid();

        private static SecurityIdentifier? TryCreateTrustedInstallerSid()
        {
            try
            {
                return new SecurityIdentifier("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Creates a directory (if missing), verifies it is not a reparse point, and restricts NTFS access to SYSTEM and Administrators only.
        /// </summary>
        public static void EnsureAdminOnlyDirectory(string directoryPath)
        {
            string fullPath = Path.GetFullPath(directoryPath);
            ThrowIfReparsePoint(fullPath);

            var dirInfo = Directory.CreateDirectory(fullPath);
            ThrowIfReparsePoint(dirInfo.FullName);

            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.SetOwner(AdminsSid);
            security.AddAccessRule(new FileSystemAccessRule(
                SystemSid,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(
                AdminsSid,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));

            dirInfo.SetAccessControl(security);
            ResetChildrenToInherit(dirInfo.FullName);
        }

        /// <summary>
        /// Like <see cref="EnsureAdminOnlyDirectory"/>, but standard users keep read and execute access.
        /// Used for the program folder, so Explorer and the Start menu can still show and start the app.
        /// </summary>
        public static void EnsureAdminWritableProgramDirectory(string directoryPath)
        {
            string fullPath = Path.GetFullPath(directoryPath);
            ThrowIfReparsePoint(fullPath);

            var dirInfo = Directory.CreateDirectory(fullPath);
            ThrowIfReparsePoint(dirInfo.FullName);

            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.SetOwner(AdminsSid);
            const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            security.AddAccessRule(new FileSystemAccessRule(SystemSid, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(AdminsSid, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(UsersSid, FileSystemRights.ReadAndExecute, inherit, PropagationFlags.None, AccessControlType.Allow));

            dirInfo.SetAccessControl(security);
            ResetChildrenToInherit(dirInfo.FullName);
        }

        /// <summary>
        /// Makes every file and folder below <paramref name="directoryPath"/> owned by Administrators and inherit the
        /// folder's permissions, so items created there earlier by another user cannot keep their own access rules.
        /// Links (junctions, symbolic links) found inside are removed without following them.
        /// </summary>
        private static void ResetChildrenToInherit(string directoryPath)
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(directoryPath))
            {
                FileAttributes attrs = File.GetAttributes(entry);
                bool isDirectory = (attrs & FileAttributes.Directory) != 0;

                if ((attrs & FileAttributes.ReparsePoint) != 0)
                {
                    // Deleting a link removes only the link, never the target.
                    if (isDirectory)
                        Directory.Delete(entry, recursive: false);
                    else
                        File.Delete(entry);
                    continue;
                }

                if (isDirectory)
                {
                    var info = new DirectoryInfo(entry);
                    var sec = new DirectorySecurity();
                    sec.SetOwner(AdminsSid);
                    sec.SetAccessRuleProtection(isProtected: false, preserveInheritance: false);
                    info.SetAccessControl(sec);
                    ResetChildrenToInherit(entry);
                }
                else
                {
                    var info = new FileInfo(entry);
                    var sec = new FileSecurity();
                    sec.SetOwner(AdminsSid);
                    sec.SetAccessRuleProtection(isProtected: false, preserveInheritance: false);
                    info.SetAccessControl(sec);
                }
            }
        }

        /// <summary>
        /// Verifies that a file path is not inside a reparse-point chain and cannot be written/modified by non-admin identities.
        /// Every folder above it is checked too: a user who can rename or re-permission any of them could swap the file.
        /// </summary>
        public static bool IsPathAdminProtected(string filePath, out string reason)
        {
            reason = string.Empty;
            if (string.IsNullOrWhiteSpace(filePath))
            {
                reason = "Path is empty.";
                return false;
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(filePath);
            }
            catch (Exception ex)
            {
                reason = ex.Message;
                return false;
            }

            string? dirPath = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(dirPath) || !Directory.Exists(dirPath))
            {
                reason = "Parent directory does not exist.";
                return false;
            }

            if (HasAnyReparsePointInPath(fullPath))
            {
                reason = "Path traverses a junction or symbolic link.";
                return false;
            }

            if (!IsDirectoryWriteProtected(dirPath, out reason))
                return false;

            if (File.Exists(fullPath) && !IsFileWriteProtected(fullPath, out reason))
                return false;

            for (string? ancestor = Path.GetDirectoryName(dirPath);
                 !string.IsNullOrEmpty(ancestor);
                 ancestor = Path.GetDirectoryName(ancestor))
            {
                if (!IsAncestorProtected(ancestor, out reason))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// A folder above the protected one is safe when no untrusted account owns it or can delete/rename it,
        /// delete or rename items inside it, or change its permissions. Creating new items (as standard users may
        /// in C:\) is fine: it cannot replace an existing folder.
        /// </summary>
        internal static bool IsAncestorProtected(string directoryPath, out string reason)
        {
            const uint GenericAll = 0x10000000;
            const FileSystemRights Dangerous =
                FileSystemRights.Delete |
                FileSystemRights.DeleteSubdirectoriesAndFiles |
                FileSystemRights.ChangePermissions |
                FileSystemRights.TakeOwnership;

            try
            {
                DirectorySecurity security = new DirectoryInfo(directoryPath)
                    .GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);

                if (HasNullDacl(security))
                {
                    reason = $"'{directoryPath}' has no access list (everyone has full access).";
                    return false;
                }

                if (security.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier ownerSid || !IsTrustedAdminSid(ownerSid))
                {
                    reason = $"'{directoryPath}' is owned by an untrusted account.";
                    return false;
                }

                foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                {
                    if (rule.AccessControlType != AccessControlType.Allow ||
                        (rule.PropagationFlags & PropagationFlags.InheritOnly) != 0)
                        continue;

                    uint raw = unchecked((uint)rule.FileSystemRights);
                    bool dangerous = (rule.FileSystemRights & Dangerous) != 0 || (raw & GenericAll) != 0;
                    if (!dangerous)
                        continue;

                    if (rule.IdentityReference is not SecurityIdentifier sid || !IsTrustedAdminSid(sid))
                    {
                        reason = $"An untrusted account can rename or re-permission '{directoryPath}'.";
                        return false;
                    }
                }

                reason = string.Empty;
                return true;
            }
            catch (Exception ex)
            {
                reason = ex.Message;
                return false;
            }
        }

        /// <summary>A NULL access list means everyone has full access (unlike an empty list, which allows nothing).</summary>
        private static bool HasNullDacl(FileSystemSecurity security)
        {
            var descriptor = new RawSecurityDescriptor(security.GetSecurityDescriptorBinaryForm(), 0);
            return descriptor.DiscretionaryAcl == null;
        }

        public static bool IsDirectoryWriteProtected(string directoryPath, out string reason)
        {
            reason = string.Empty;
            try
            {
                var security = new DirectoryInfo(directoryPath).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
                return HasOnlyTrustedWriteAccess(security, out reason);
            }
            catch (Exception ex)
            {
                reason = ex.Message;
                return false;
            }
        }

        public static bool IsFileWriteProtected(string filePath, out string reason)
        {
            reason = string.Empty;
            try
            {
                var security = new FileInfo(filePath).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
                return HasOnlyTrustedWriteAccess(security, out reason);
            }
            catch (Exception ex)
            {
                reason = ex.Message;
                return false;
            }
        }

        private static bool HasOnlyTrustedWriteAccess(FileSystemSecurity security, out string reason)
        {
            reason = string.Empty;
            const uint GenericAll = 0x10000000;
            const uint GenericWrite = 0x40000000;
            const FileSystemRights WriteOrModifyRights =
                FileSystemRights.WriteData |
                FileSystemRights.AppendData |
                FileSystemRights.WriteExtendedAttributes |
                FileSystemRights.WriteAttributes |
                FileSystemRights.Delete |
                FileSystemRights.DeleteSubdirectoriesAndFiles |
                FileSystemRights.ChangePermissions |
                FileSystemRights.TakeOwnership;

            if (security.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier ownerSid || !IsTrustedAdminSid(ownerSid))
            {
                reason = "File or directory owner is not a trusted administrator/system account.";
                return false;
            }

            if (HasNullDacl(security))
            {
                reason = "File or directory has no access list (everyone has full access).";
                return false;
            }

            AuthorizationRuleCollection rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier));
            foreach (FileSystemAccessRule rule in rules)
            {
                if (rule.AccessControlType != AccessControlType.Allow)
                    continue;

                if ((rule.PropagationFlags & PropagationFlags.InheritOnly) != 0)
                    continue;

                uint rawRights = unchecked((uint)rule.FileSystemRights);
                bool hasWrite = (rule.FileSystemRights & WriteOrModifyRights) != 0 ||
                                (rawRights & (GenericAll | GenericWrite)) != 0;
                if (!hasWrite)
                    continue;

                if (rule.IdentityReference is not SecurityIdentifier sid)
                {
                    reason = "Unresolved identity holds write permissions.";
                    return false;
                }

                if (!IsTrustedAdminSid(sid))
                {
                    reason = $"Untrusted principal '{sid.Value}' has write/modify permissions.";
                    return false;
                }
            }

            return true;
        }

        private static bool IsTrustedAdminSid(SecurityIdentifier sid)
        {
            return sid.Equals(SystemSid) ||
                   sid.Equals(AdminsSid) ||
                   (TrustedInstallerSid != null && sid.Equals(TrustedInstallerSid));
        }

        public static string EnsureTrailingSeparator(string directoryPath)
        {
            string full = Path.GetFullPath(directoryPath);
            return Path.EndsInDirectorySeparator(full) ? full : full + Path.DirectorySeparatorChar;
        }

        public static void ThrowIfReparsePoint(string path)
        {
            if (HasAnyReparsePointInPath(path))
                throw new UnauthorizedAccessException($"Unsafe reparse point detected in path: {path}");
        }

        public static bool HasAnyReparsePointInPath(string path)
        {
            try
            {
                string current = Path.GetFullPath(path);
                while (!string.IsNullOrEmpty(current))
                {
                    if (Directory.Exists(current) || File.Exists(current))
                    {
                        FileAttributes attrs = File.GetAttributes(current);
                        if ((attrs & FileAttributes.ReparsePoint) != 0)
                            return true;
                    }

                    string? parent = Path.GetDirectoryName(current);
                    if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
                        break;
                    current = parent;
                }
            }
            catch
            {
                return true;
            }

            return false;
        }
    }
}
