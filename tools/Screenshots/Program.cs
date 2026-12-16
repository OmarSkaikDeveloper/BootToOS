using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BootToOS;
using BootToOS.Boot;
using BootToOS.Localization;
using BootToOS.UI;

namespace BootToOS.Screenshots
{
    /// <summary>
    /// Renders the real BootToOS windows with sample data to PNG files. See README.md next to this file.
    /// </summary>
    internal static class Program
    {
        private const double Scale = 2.0; // render at 2x so the images stay sharp on high-DPI screens

        [STAThread]
        private static int Main(string[] args)
        {
            string outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "docs/screenshots");
            Directory.CreateDirectory(outDir);

            WindowSizing.Enabled = false; // same image size on every screen

            var app = new App(isWinlogonListener: false);
            app.InitializeComponent(); // loads the shared theme from App.xaml

            foreach (string lang in new[] { "en", "ar" })
            {
                LocalizationManager.ForcedLanguage = lang;
                LocalizationManager.Initialize();

                RenderMain(Path.Combine(outDir, $"main-{lang}.png"));
                RenderSettings(Path.Combine(outDir, $"settings-{lang}.png"), tab: 0);
                RenderSettings(Path.Combine(outDir, $"compatibility-{lang}.png"), tab: 1);
                RenderLockScreen(Path.Combine(outDir, $"lockscreen-pin-{lang}.png"), unlocked: false);
                RenderLockScreen(Path.Combine(outDir, $"lockscreen-list-{lang}.png"), unlocked: true);
            }

            Console.WriteLine($"Screenshots written to {outDir}");
            return 0;
        }

        private static IReadOnlyList<BootTarget> SampleTargets() => new List<BootTarget>
        {
            new() { Id = "{fyde}", Identifier = "{fyde}", DisplayName = "FydeOS", EfiPath = @"\EFI\fydeos\bootx64.efi",
                    Category = OsCategory.FydeOS, IsRegisteredInUefi = true },
            new() { Id = "{ubuntu}", Identifier = "{ubuntu}", DisplayName = "Ubuntu", EfiPath = @"\EFI\ubuntu\shimx64.efi",
                    Category = OsCategory.Linux, IsRegisteredInUefi = true },
            new() { Id = "esp:refind", DisplayName = "rEFInd Boot Manager", EfiPath = @"\EFI\refind\refind_x64.efi",
                    Category = OsCategory.Refind, IsRegisteredInUefi = false },
            new() { Id = "{bootmgr}", Identifier = "{bootmgr}", DisplayName = "Windows Boot Manager",
                    EfiPath = @"\EFI\Microsoft\Boot\bootmgfw.efi", Category = OsCategory.Windows,
                    IsRegisteredInUefi = true, IsCurrentWindows = true }
        };

        private static FirmwareCompatibilityReport SampleReport() => new()
        {
            IsUefi = true,
            FirmwareLabel = "UEFI",
            Architecture = "X64",
            SecureBootEnabled = false,
            BitLockerActive = false,
            FastStartupEnabled = false,
            FixedEspCount = 1,
            ServiceInstalled = true,
            ServiceRunning = true,
            LastBootTargetName = "FydeOS",
            LastBootAttemptUtc = "2026-12-14 22:43 UTC"
        };

        private static void RenderMain(string path)
        {
            var window = new MainWindow();
            window.ShowState(SampleReport(), lockScreenServiceOn: true, pinnedEntryId: "{fyde}", SampleTargets());
            SaveWindow(window, path);
        }

        private static void RenderSettings(string path, int tab)
        {
            var window = new SettingsWindow(SampleTargets(), tab);
            window.ShowDiagnostics(SampleReport(), installed: true, running: true);
            window.EnableLockScreenCheck.IsChecked = true;
            window.PinStatusText.Text = LocalizationManager.T("PinConfigured");
            window.ShowAppsCheck.IsChecked = false;
            window.ForceCloseCheck.IsChecked = false;
            SaveWindow(window, path);
        }

        private static void RenderLockScreen(string path, bool unlocked)
        {
            var window = new ConfirmBootWindow();
            // Outside the real sign-in screen the PIN cannot be read, so hide that message and show the PIN prompt.
            window.InlineErrorBanner.Visibility = Visibility.Collapsed;
            window.PinGatePanel.Visibility = Visibility.Visible;
            window.PinInputBox.IsEnabled = true;
            window.UnlockPinButton.IsEnabled = true;

            if (unlocked)
            {
                var registered = new List<BootTarget>();
                foreach (BootTarget t in SampleTargets())
                {
                    if (t.IsRegisteredInUefi && !t.IsCurrentWindows)
                        registered.Add(t);
                }
                window.ShowTargetList(registered);
                window.PrivacyNoticeBox.Visibility = Visibility.Collapsed;
            }

            // Put focus where a real user would have it, so no focus ring shows on Cancel.
            window.Loaded += (_, _) =>
            {
                if (unlocked)
                    window.OsTargetsList.Focus();
                else
                    window.PinInputBox.Focus();
            };

            BitmapSource dialog = RenderWindow(window);
            window.Close();
            SavePng(OnBackdrop(dialog), path);
        }

        private static void SaveWindow(Window window, string path)
        {
            BitmapSource bitmap = RenderWindow(window);
            window.Close();
            SavePng(bitmap, path);
        }

        private static BitmapSource RenderWindow(Window window)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -20000;
            window.Top = -20000;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();
            Pump();
            window.UpdateLayout();
            Pump();

            int w = (int)Math.Ceiling(window.ActualWidth * Scale);
            int h = (int)Math.Ceiling(window.ActualHeight * Scale);
            var rtb = new RenderTargetBitmap(w, h, 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
            rtb.Render(window);
            return rtb;
        }

        /// <summary>Draws the Lock-Screen dialog centred on a plain dark gradient.</summary>
        private static BitmapSource OnBackdrop(BitmapSource dialog)
        {
            double pad = 56 * Scale;
            double width = dialog.PixelWidth + pad * 2;
            double height = dialog.PixelHeight + pad * 2;

            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                var gradient = new LinearGradientBrush(
                    Color.FromRgb(0x10, 0x23, 0x2B), Color.FromRgb(0x1B, 0x1A, 0x33), new Point(0, 0), new Point(1, 1));
                dc.DrawRectangle(gradient, null, new Rect(0, 0, width, height));
                dc.DrawImage(dialog, new Rect(pad, pad, dialog.PixelWidth, dialog.PixelHeight));
            }

            var rtb = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);
            return rtb;
        }

        private static void SavePng(BitmapSource bitmap, string path)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using FileStream stream = File.Create(path);
            encoder.Save(stream);
            Console.WriteLine($"  {Path.GetFileName(path)}  {bitmap.PixelWidth}x{bitmap.PixelHeight}");
        }

        private static void Pump()
        {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
        }
    }
}
