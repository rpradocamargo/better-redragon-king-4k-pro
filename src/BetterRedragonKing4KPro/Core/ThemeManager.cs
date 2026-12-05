using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace BetterRedragonKing4KPro.Core
{
    public enum ThemeMode { System, Light, Dark }

    /// <summary>
    /// Light / dark palette switching (follows Windows by default) and the Windows 11 window backdrop.
    /// </summary>
    public static class ThemeManager
    {
        public static ThemeMode Mode { get; private set; } = ThemeMode.System;
        public static bool IsDark { get; private set; } = true;
        public static event Action Changed;

        private static bool _hooked;

        public static void Apply(ThemeMode mode)
        {
            Mode = mode;
            if (!_hooked)
            {
                _hooked = true;
                SystemEvents.UserPreferenceChanged += (s, e) =>
                {
                    if (Mode == ThemeMode.System && (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.VisualStyle))
                        Application.Current?.Dispatcher.BeginInvoke(new Action(() => Refresh()));
                };
            }
            Refresh(force: true);
        }

        private static void Refresh(bool force = false)
        {
            bool dark = Mode == ThemeMode.Dark || (Mode == ThemeMode.System && SystemPrefersDark());
            if (!force && dark == IsDark) return;
            IsDark = dark;
            var app = Application.Current;
            if (app == null) return;
            var dicts = app.Resources.MergedDictionaries;
            var palette = new ResourceDictionary { Source = new Uri($"pack://application:,,,/Themes/{(dark ? "Dark" : "Light")}.xaml") };
            if (dicts.Count > 0) dicts[0] = palette; else dicts.Insert(0, palette);
            foreach (Window w in app.Windows) ApplyFrame(w);
            Changed?.Invoke();
        }

        public static bool SystemPrefersDark()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return !(k?.GetValue("AppsUseLightTheme") is int v && v == 1);
            }
            catch { return true; }
        }

        public static ThemeMode Parse(string s) =>
            Enum.TryParse(s, true, out ThemeMode m) ? m : ThemeMode.System;

        // ------------------------------------------------------------------ window frame

        /// <summary>Light/dark window frame (border, snap previews) and Windows 11 rounded corners.</summary>
        public static void ApplyFrame(Window w)
        {
            try
            {
                var hwnd = new WindowInteropHelper(w).Handle;
                if (hwnd == IntPtr.Zero) return;
                int dark = IsDark ? 1 : 0;
                DwmSetWindowAttribute(hwnd, 20 /*DWMWA_USE_IMMERSIVE_DARK_MODE*/, ref dark, sizeof(int));
                if (w.WindowStyle != WindowStyle.None)
                {
                    int round = 2; // DWMWCP_ROUND
                    DwmSetWindowAttribute(hwnd, 33 /*DWMWA_WINDOW_CORNER_PREFERENCE*/, ref round, sizeof(int));
                }
            }
            catch { /* older Windows: plain frame */ }
        }

        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    }
}
