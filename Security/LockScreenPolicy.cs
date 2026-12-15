using System.Collections.Generic;
using System.Linq;
using BootToOS.Boot;

namespace BootToOS.Security
{
    /// <summary>
    /// Rules for what the Lock Screen dialog may do. Anyone standing in front of a locked PC can open it,
    /// so it always requires the BootToOS PIN and only offers boot entries that already exist.
    /// </summary>
    internal static class LockScreenPolicy
    {
        /// <summary>
        /// The Lock Screen never runs without a readable PIN: a missing or unreadable PIN keeps it locked.
        /// </summary>
        public static bool CanUnlockWithPin(PinState state) => state == PinState.Set;

        /// <summary>
        /// Only entries already registered in UEFI firmware, never the running Windows,
        /// and never loaders that would need a new firmware entry created from the Lock Screen.
        /// </summary>
        public static List<BootTarget> FilterTargets(IEnumerable<BootTarget> allTargets)
        {
            return allTargets
                .Where(t => t.IsRegisteredInUefi && !t.IsCurrentWindows)
                .ToList();
        }

        /// <summary>
        /// Open window titles (which can contain e-mail subjects or file names) are shown only after the PIN was entered.
        /// </summary>
        public static bool CanShowOpenApps(bool settingEnabled, bool pinVerified) => settingEnabled && pinVerified;
    }
}
