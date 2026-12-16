using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace BootToOS.UI
{
    /// <summary>
    /// Gentler mouse-wheel scrolling for every ScrollViewer in the app.
    /// WPF scrolls 48 units per wheel notch by default, which jumps too far in short windows.
    /// </summary>
    internal static class WheelScrolling
    {
        /// <summary>Units scrolled per wheel notch (WPF default: 48).</summary>
        internal const double PixelsPerNotch = 28;

        private const double NotchDelta = 120; // Mouse.MouseWheelDeltaForOneLine

        private static bool _registered;

        internal static void Register()
        {
            if (_registered)
                return;
            _registered = true;

            EventManager.RegisterClassHandler(
                typeof(ScrollViewer), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(OnPreviewMouseWheel));
        }

        private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (e.Handled || sender is not ScrollViewer viewer)
                return;

            // The event tunnels from the outer ScrollViewer inwards. Only the innermost viewer that can
            // still move in this direction scrolls, so a list inside a page scrolls before the page does.
            ScrollViewer? target = FindTarget(e.OriginalSource as DependencyObject, e.Delta);
            if (!ReferenceEquals(target, viewer))
                return;

            double offset = viewer.VerticalOffset - e.Delta / NotchDelta * PixelsPerNotch;
            viewer.ScrollToVerticalOffset(Math.Max(0, Math.Min(viewer.ScrollableHeight, offset)));
            e.Handled = true;
        }

        private static ScrollViewer? FindTarget(DependencyObject? source, int delta)
        {
            for (DependencyObject? node = source; node != null; node = Parent(node))
            {
                if (node is ScrollViewer viewer && CanScroll(viewer, delta))
                    return viewer;
            }
            return null;
        }

        private static bool CanScroll(ScrollViewer viewer, int delta)
        {
            if (viewer.ScrollableHeight <= 0 || viewer.VerticalScrollBarVisibility == ScrollBarVisibility.Disabled)
                return false;
            return delta > 0 ? viewer.VerticalOffset > 0 : viewer.VerticalOffset < viewer.ScrollableHeight;
        }

        private static DependencyObject? Parent(DependencyObject node) =>
            node is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
    }
}
