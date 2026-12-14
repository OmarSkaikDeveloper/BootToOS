using System.Collections.Generic;
using System.Windows.Input;
using BootToOS.Interop;

namespace BootToOS.UI
{
    internal static class HotkeyFormatter
    {
        public static string Format(uint modifiers, uint virtualKey)
        {
            var parts = new List<string>();
            if ((modifiers & NativeMethods.MOD_CONTROL) != 0) parts.Add("Ctrl");
            if ((modifiers & NativeMethods.MOD_SHIFT) != 0) parts.Add("Shift");
            if ((modifiers & NativeMethods.MOD_ALT) != 0) parts.Add("Alt");
            if ((modifiers & NativeMethods.MOD_WIN) != 0) parts.Add("Win");

            Key wpfKey = KeyInterop.KeyFromVirtualKey((int)virtualKey);
            parts.Add(wpfKey != Key.None ? wpfKey.ToString() : $"0x{virtualKey:X2}");
            return string.Join(" + ", parts);
        }

        public static bool TryExtractFromKeyEvent(KeyEventArgs e, out uint modifiers, out uint virtualKey)
        {
            modifiers = 0;
            virtualKey = 0;

            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (IsModifierKey(key))
                return false;

            ModifierKeys mods = Keyboard.Modifiers;
            if ((mods & ModifierKeys.Control) != 0) modifiers |= NativeMethods.MOD_CONTROL;
            if ((mods & ModifierKeys.Shift) != 0) modifiers |= NativeMethods.MOD_SHIFT;
            if ((mods & ModifierKeys.Alt) != 0) modifiers |= NativeMethods.MOD_ALT;

            // Require at least one modifier key so normal typing isn't captured as a global hotkey.
            if (modifiers == 0)
                return false;

            int vk = KeyInterop.VirtualKeyFromKey(key);
            if (vk <= 0)
                return false;

            virtualKey = (uint)vk;
            return true;
        }

        private static bool IsModifierKey(Key key)
        {
            return key == Key.LeftCtrl || key == Key.RightCtrl ||
                   key == Key.LeftShift || key == Key.RightShift ||
                   key == Key.LeftAlt || key == Key.RightAlt ||
                   key == Key.LWin || key == Key.RWin;
        }
    }
}
