using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace BetterRedragonKing4KPro.Core
{
    /// <summary>
    /// Per-user, no-admin "install": the single exe copies itself to %LOCALAPPDATA%\Programs\BetterRedragonKing4KPro,
    /// adds a Start-menu shortcut, an Apps &amp; features entry and the sign-in autostart.
    /// Running a newer download later simply replaces the installed copy.
    /// </summary>
    public static class Installer
    {
        public const string AppName = "Better Redragon King Pro 4K";
        private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\BetterRedragonKing4KPro";

        public static string InstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "BetterRedragonKing4KPro");
        public static string InstalledExe => Path.Combine(InstallDir, "BetterRedragonKing4KPro.exe");
        private static string ShortcutPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk");

        public static bool IsRunningInstalled => string.Equals(Path.GetFullPath(AppSettings.ExePath), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase);

        /// <summary>Copies this exe into place and registers it. Returns the installed exe path.</summary>
        public static string Install()
        {
            RemoveLegacyOpenMouse();
            Directory.CreateDirectory(InstallDir);
            string src = AppSettings.ExePath;
            CopyWithRetry(src, InstalledExe);
            string cfg = src + ".config";
            if (File.Exists(cfg)) CopyWithRetry(cfg, InstalledExe + ".config");

            // Older versions used other names: drop their shortcuts.
            foreach (var old in new[] { "Better Redragon King 4K Pro Software.lnk", "Better Redragon King Pro 4K Software.lnk" })
                try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), old)); } catch { }
            TryCreateShortcut(ShortcutPath, InstalledExe);
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
                {
                    var ver = typeof(Installer).Assembly.GetName().Version.ToString(3);
                    k.SetValue("DisplayName", AppName);
                    k.SetValue("DisplayVersion", ver);
                    k.SetValue("Publisher", "Better Redragon (open source)");
                    k.SetValue("DisplayIcon", InstalledExe);
                    k.SetValue("InstallLocation", InstallDir);
                    k.SetValue("UninstallString", $"\"{InstalledExe}\" --uninstall");
                    k.SetValue("URLInfoAbout", "https://github.com/rpradocamargo/better-redragon-king-pro-4k");
                    k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    k.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord);
                }
            }
            catch { }
            return InstalledExe;
        }

        public static void Uninstall()
        {
            try { AppSettings.StartWithWindows = false; } catch { }
            try { File.Delete(ShortcutPath); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
            // The exe can't delete itself while running: let cmd do it once we exit.
            try
            {
                Process.Start(new ProcessStartInfo("cmd.exe", $"/c timeout /t 2 /nobreak >nul & rmdir /s /q \"{InstallDir}\"")
                { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
            }
            catch { }
        }

        /// <summary>v1.0.0 shipped as "OpenMouse M916": stop it, carry its settings over, and remove it.</summary>
        private static void RemoveLegacyOpenMouse()
        {
            const string legacy = "Open" + "MouseM916"; // kept split so renames never touch it
            try
            {
                using (var ev = System.Threading.EventWaitHandle.OpenExisting(legacy + ".Quit")) ev.Set();
                System.Threading.Thread.Sleep(1500);
            }
            catch { /* not running */ }
            foreach (var p in Process.GetProcessesByName(legacy)) { try { p.Kill(); p.WaitForExit(2000); } catch { } }

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string oldSettings = Path.Combine(appData, legacy, "settings.ini");
            string newSettings = Path.Combine(appData, "BetterRedragonKing4KPro", "settings.ini");
            try
            {
                if (File.Exists(oldSettings) && !File.Exists(newSettings))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(newSettings));
                    File.Copy(oldSettings, newSettings);
                }
                if (File.Exists(oldSettings)) Directory.Delete(Path.GetDirectoryName(oldSettings), true);
            }
            catch { }

            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                    k?.DeleteValue(legacy, false);
            }
            catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + legacy, false); } catch { }
            try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Open" + "Mouse M916.lnk")); } catch { }
            string oldDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", legacy);
            for (int i = 0; i < 10 && Directory.Exists(oldDir); i++)
            {
                try { Directory.Delete(oldDir, true); } catch { System.Threading.Thread.Sleep(300); }
            }
        }

        private static void CopyWithRetry(string from, string to)
        {
            if (string.Equals(Path.GetFullPath(from), Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase)) return;
            for (int i = 0; ; i++)
            {
                try { File.Copy(from, to, true); return; }
                catch (IOException) when (i < 20) { System.Threading.Thread.Sleep(250); }
            }
        }

        private static void TryCreateShortcut(string lnk, string target)
        {
            try
            {
                var shellType = Type.GetTypeFromProgID("WScript.Shell");
                dynamic shell = Activator.CreateInstance(shellType);
                dynamic sc = shell.CreateShortcut(lnk);
                sc.TargetPath = target;
                sc.WorkingDirectory = Path.GetDirectoryName(target);
                sc.IconLocation = target + ",0";
                sc.Description = "Control and battery for the Redragon K1ng M916 Pro 4K";
                sc.Save();
            }
            catch { }
        }
    }
}
