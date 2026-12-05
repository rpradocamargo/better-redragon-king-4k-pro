using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

namespace BetterRedragonKing4KPro.Core
{
    /// <summary>Tiny key=value settings file in %APPDATA%\BetterRedragonKing4KPro.</summary>
    public sealed class AppSettings
    {
        private static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BetterRedragonKing4KPro");
        private static readonly string FilePath = Path.Combine(Dir, "settings.ini");
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunName = "BetterRedragonKing4KPro";

        public bool LowBatteryAlert { get; set; } = true;
        public int LowBatteryThreshold { get; set; } = 20;
        public bool ChargedAlert { get; set; } = true;
        public bool TrayShowsPercent { get; set; } = false;
        public int BackgroundIntervalSeconds { get; set; } = 60;
        public bool FirstRunDone { get; set; }
        public bool TrayHintShown { get; set; }
        public int LastBattery { get; set; } = -1;
        public long LastBatteryTicks { get; set; }
        public string Theme { get; set; } = "System";

        public static AppSettings Load()
        {
            var s = new AppSettings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in File.ReadAllLines(FilePath))
                {
                    int i = line.IndexOf('=');
                    if (i > 0) d[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                }
                s.LowBatteryAlert = Bool(d, nameof(LowBatteryAlert), s.LowBatteryAlert);
                s.LowBatteryThreshold = Int(d, nameof(LowBatteryThreshold), s.LowBatteryThreshold);
                s.ChargedAlert = Bool(d, nameof(ChargedAlert), s.ChargedAlert);
                s.TrayShowsPercent = Bool(d, nameof(TrayShowsPercent), s.TrayShowsPercent);
                s.BackgroundIntervalSeconds = Int(d, nameof(BackgroundIntervalSeconds), s.BackgroundIntervalSeconds);
                s.FirstRunDone = Bool(d, nameof(FirstRunDone), s.FirstRunDone);
                s.TrayHintShown = Bool(d, nameof(TrayHintShown), s.TrayHintShown);
                s.LastBattery = Int(d, nameof(LastBattery), s.LastBattery);
                s.LastBatteryTicks = d.TryGetValue(nameof(LastBatteryTicks), out var t) && long.TryParse(t, out var tl) ? tl : 0;
                if (d.TryGetValue(nameof(Theme), out var th)) s.Theme = th;
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllLines(FilePath, new[]
                {
                    $"{nameof(LowBatteryAlert)}={LowBatteryAlert}",
                    $"{nameof(LowBatteryThreshold)}={LowBatteryThreshold}",
                    $"{nameof(ChargedAlert)}={ChargedAlert}",
                    $"{nameof(TrayShowsPercent)}={TrayShowsPercent}",
                    $"{nameof(BackgroundIntervalSeconds)}={BackgroundIntervalSeconds}",
                    $"{nameof(FirstRunDone)}={FirstRunDone}",
                    $"{nameof(TrayHintShown)}={TrayHintShown}",
                    $"{nameof(LastBattery)}={LastBattery}",
                    $"{nameof(LastBatteryTicks)}={LastBatteryTicks}",
                    $"{nameof(Theme)}={Theme}",
                });
            }
            catch { }
        }

        private static bool Bool(Dictionary<string, string> d, string k, bool def) => d.TryGetValue(k, out var v) && bool.TryParse(v, out var b) ? b : def;
        private static int Int(Dictionary<string, string> d, string k, int def) => d.TryGetValue(k, out var v) && int.TryParse(v, out var n) ? n : def;

        // ------------------------------------------------------------------ autostart (HKCU Run, no admin)

        public static bool StartWithWindows
        {
            get
            {
                if (Packaging.IsPackaged) return Packaging.StartupEnabled;
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k?.GetValue(RunName) is string v && v.IndexOf(ExePath, StringComparison.OrdinalIgnoreCase) >= 0;
            }
            set { if (Packaging.IsPackaged) Packaging.SetStartup(value); else SetStartWithWindows(value, ExePath); }
        }

        public static void SetStartWithWindows(bool enabled, string exe)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (enabled) k.SetValue(RunName, $"\"{exe}\" --tray");
                else k.DeleteValue(RunName, false);
            }
        }

        public static bool AutostartRegistered
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k?.GetValue(RunName) != null; }
        }

        public static string ExePath => System.Reflection.Assembly.GetExecutingAssembly().Location;
    }
}
