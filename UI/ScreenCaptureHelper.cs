using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BootToOS.UI
{
    internal static class ScreenCaptureHelper
    {
        /// <summary>
        /// Allows PrintScreen to work even when BootToOS is focused as an elevated window
        /// (Windows UIPI blocks medium-integrity screenshot hooks when an admin window has focus).
        /// </summary>
        public static bool HandlePrintScreenKey(Window window, KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key != Key.Snapshot)
                return false;

            e.Handled = true;
            try
            {
                Process.Start(new ProcessStartInfo("ms-screenclip:")
                {
                    UseShellExecute = true
                });
                return true;
            }
            catch
            {
                return CopyWindowToClipboard(window);
            }
        }

        private static bool CopyWindowToClipboard(Window window)
        {
            try
            {
                if (window.ActualWidth <= 0 || window.ActualHeight <= 0)
                    return false;

                DpiScale dpi = VisualTreeHelper.GetDpi(window);
                int pixelWidth = Math.Max(1, (int)Math.Ceiling(window.ActualWidth * dpi.DpiScaleX));
                int pixelHeight = Math.Max(1, (int)Math.Ceiling(window.ActualHeight * dpi.DpiScaleY));

                var rtb = new RenderTargetBitmap(
                    pixelWidth,
                    pixelHeight,
                    dpi.PixelsPerInchX,
                    dpi.PixelsPerInchY,
                    PixelFormats.Pbgra32);

                rtb.Render(window);
                Clipboard.SetImage(rtb);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
