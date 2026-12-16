using System;
using System.Collections.Generic;
using System.Linq;

namespace BootToOS.Boot
{
    /// <summary>
    /// Decides which boot targets are "extra" and hidden by default:
    /// <list type="bullet">
    /// <item>Disk default (fallback) loaders, <c>\EFI\BOOT\BOOTX64.EFI</c>. Firmware adds these automatically for each
    /// disk (often named after the disk model). They start whatever loader was copied there, usually a duplicate of
    /// another entry in the list.</item>
    /// <item>Loaders found on an EFI partition that have no entry in the UEFI boot menu. These are often files left
    /// behind by an old install.</item>
    /// </list>
    /// The current Windows and the pinned entry are never hidden, and if hiding would leave no other system to boot,
    /// nothing is hidden.
    /// </summary>
    internal static class TargetVisibility
    {
        internal static bool IsFallbackLoader(BootTarget target)
        {
            string path = (target.EfiPath ?? string.Empty).Replace('/', '\\');
            return path.IndexOf(@"\EFI\BOOT\", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal static bool IsExtra(BootTarget target) =>
            !target.IsCurrentWindows && (IsFallbackLoader(target) || !target.IsRegisteredInUefi);

        /// <param name="hiddenCount">How many targets were left out (0 when <paramref name="showAll"/> is true).</param>
        /// <param name="extraCount">How many extra targets exist, whether shown or not.</param>
        internal static List<BootTarget> Filter(
            IEnumerable<BootTarget> targets,
            bool showAll,
            string? pinnedId,
            out int hiddenCount,
            out int extraCount)
        {
            List<BootTarget> all = targets.ToList();

            bool Keep(BootTarget t) =>
                !IsExtra(t) ||
                (!string.IsNullOrWhiteSpace(pinnedId) && string.Equals(t.Id, pinnedId, StringComparison.OrdinalIgnoreCase));

            List<BootTarget> kept = all.Where(Keep).ToList();

            // Never hide the only way to reach another system.
            if (!kept.Any(t => !t.IsCurrentWindows))
            {
                hiddenCount = 0;
                extraCount = 0;
                return all;
            }

            extraCount = all.Count - kept.Count;
            if (showAll)
            {
                hiddenCount = 0;
                return all;
            }

            hiddenCount = extraCount;
            return kept;
        }
    }
}
