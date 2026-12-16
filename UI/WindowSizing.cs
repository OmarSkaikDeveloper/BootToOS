using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace BootToOS.UI
{
    /// <summary>
    /// Keeps a window's height within the visible work area of its screen (the screen without the taskbar),
    /// so small or low-resolution screens never hide part of a window behind the taskbar.
    /// The window content scrolls when it does not fit.
    /// </summary>
    internal static class WindowSizing
    {
        /// <summary>Share of the work-area height a window may use.</summary>
        internal const double MaxScreenShare = 0.9;

        /// <summary>Turned off only by the screenshot tool, so images do not depend on the screen they are made on.</summary>
        internal static bool Enabled { get; set; } = true;

        internal static void FitToScreen(Window window)
        {
            window.SourceInitialized += (_, _) => Apply(window);
        }

        private static void Apply(Window window)
        {
            if (!Enabled)
                return;

            if (!TryGetWorkArea(window, out Rect workArea) || workArea.Height <= 0)
                return;

            double limit = Math.Floor(workArea.Height * MaxScreenShare);
            if (double.IsNaN(window.MaxHeight) || window.MaxHeight > limit)
                window.MaxHeight = limit;

            if (window.SizeToContent is SizeToContent.Height or SizeToContent.WidthAndHeight)
                return; // the window grows with its content up to MaxHeight

            if (!double.IsNaN(window.Height) && window.Height > limit)
                window.Height = limit;
        }

        /// <summary>Work area (in WPF units) of the screen the window will appear on.</summary>
        private static bool TryGetWorkArea(Window window, out Rect workArea)
        {
            workArea = Rect.Empty;

            IntPtr monitor;
            IntPtr ownerHandle = window.Owner != null ? new WindowInteropHelper(window.Owner).Handle : IntPtr.Zero;
            if (ownerHandle != IntPtr.Zero)
            {
                monitor = MonitorFromWindow(ownerHandle, MONITOR_DEFAULTTONEAREST);
            }
            else if (GetCursorPos(out POINT cursor))
            {
                monitor = MonitorFromPoint(cursor, MONITOR_DEFAULTTONEAREST);
            }
            else
            {
                monitor = MonitorFromWindow(new WindowInteropHelper(window).Handle, MONITOR_DEFAULTTONEAREST);
            }

            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
                return false;

            Matrix toWpf = Matrix.Identity;
            if (PresentationSource.FromVisual(window)?.CompositionTarget is { } target)
                toWpf = target.TransformFromDevice;

            Point topLeft = toWpf.Transform(new Point(info.rcWork.Left, info.rcWork.Top));
            Point bottomRight = toWpf.Transform(new Point(info.rcWork.Right, info.rcWork.Bottom));
            workArea = new Rect(topLeft, bottomRight);
            return true;
        }

        private const uint MONITOR_DEFAULTTONEAREST = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
    }
}
