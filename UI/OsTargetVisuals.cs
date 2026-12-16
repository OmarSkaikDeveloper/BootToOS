using System;
using System.Windows.Media;
using BootToOS.Boot;
using BootToOS.Localization;

namespace BootToOS.UI
{
    /// <summary>
    /// Colours and short labels shared by the OS lists in the main window and on the Lock Screen.
    /// </summary>
    internal static class OsTargetVisuals
    {
        private static readonly Brush FydeTile = Frozen(0x0E, 0x9F, 0xC9);
        private static readonly Brush LinuxTile = Frozen(0xD9, 0x7A, 0x1E);
        private static readonly Brush RefindTile = Frozen(0x7C, 0x5C, 0xE0);
        private static readonly Brush SteamTile = Frozen(0x1F, 0x5F, 0xB8);
        private static readonly Brush MacTile = Frozen(0x6B, 0x72, 0x80);
        private static readonly Brush WindowsTile = Frozen(0x43, 0x57, 0xA3);
        private static readonly Brush OtherTile = Frozen(0x47, 0x4E, 0x68);

        public static readonly Brush RegisteredForeground = Frozen(0x5E, 0xE0, 0xC0);
        public static readonly Brush RegisteredBackground = Frozen(0x1F, 0x1F, 0xC7, 0xA2);
        public static readonly Brush DiscoveredForeground = Frozen(0xFC, 0xD3, 0x4D);
        public static readonly Brush DiscoveredBackground = Frozen(0x1F, 0xFB, 0xBF, 0x24);
        public static readonly Brush CurrentForeground = Frozen(0xA9, 0xAF, 0xC6);
        public static readonly Brush CurrentBackground = Frozen(0x26, 0xA9, 0xAF, 0xC6);

        public static Brush TileBrush(OsCategory category) => category switch
        {
            OsCategory.FydeOS => FydeTile,
            OsCategory.Linux => LinuxTile,
            OsCategory.Refind => RefindTile,
            OsCategory.SteamOS => SteamTile,
            OsCategory.MacOS => MacTile,
            OsCategory.Windows => WindowsTile,
            _ => OtherTile
        };

        /// <summary>First letter or digit of the name, shown inside the coloured tile.</summary>
        public static string Monogram(string displayName)
        {
            foreach (char c in displayName ?? string.Empty)
            {
                if (char.IsLetterOrDigit(c))
                    return char.ToUpperInvariant(c).ToString();
            }
            return "?";
        }

        public static (string Text, Brush Foreground, Brush Background) Badge(BootTarget target)
        {
            if (target.IsCurrentWindows)
                return (LocalizationManager.T("BadgeCurrentOs"), CurrentForeground, CurrentBackground);
            if (TargetVisibility.IsFallbackLoader(target))
                return (LocalizationManager.T("BadgeFallback"), CurrentForeground, CurrentBackground);
            if (target.IsRegisteredInUefi)
                return (LocalizationManager.T("BadgeRegistered"), RegisteredForeground, RegisteredBackground);
            return (LocalizationManager.T("BadgeDiscovered"), DiscoveredForeground, DiscoveredBackground);
        }

        private static Brush Frozen(byte r, byte g, byte b) => Frozen(0xFF, r, g, b);

        private static Brush Frozen(byte a, byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }
    }
}
