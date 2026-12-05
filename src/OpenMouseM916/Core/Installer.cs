using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace OpenMouseM916.Core
{
    /// <summary>
    /// Per-user, no-admin "install": the single exe copies itself to %LOCALAPPDATA%\Programs\OpenMouseM916,
    /// adds a Start-menu shortcut, an Apps &amp; features entry and the sign-in autostart.
    /// Running a newer download later simply replaces the installed copy.
    /// </summary>
    public static class Installer
    {
        public const string AppName = "OpenMouse M916";
        private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenMouseM916";

        public static string InstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "OpenMouseM916");
        public static string InstalledExe => Path.Combine(InstallDir, "OpenMouseM916.exe");
        private static string ShortcutPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk");

        public static bool IsRunningInstalled => string.Equals(Path.GetFullPath(AppSettings.ExePath), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase);

        /// <summary>Copies this exe into place and registers it. Returns the installed exe path.</summary>
        public static string Install()
        {
            Directory.CreateDirectory(InstallDir);
            string src = AppSettings.ExePath;
            CopyWithRetry(src, InstalledExe);
            string cfg = src + ".config";
            if (File.Exists(cfg)) CopyWithRetry(cfg, InstalledExe + ".config");

            TryCreateShortcut(ShortcutPath, InstalledExe);
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
                {
                    var ver = typeof(Installer).Assembly.GetName().Version.ToString(3);
                    k.SetValue("DisplayName", AppName);
                    k.SetValue("DisplayVersion", ver);
                    k.SetValue("Publisher", "OpenMouse (open source)");
                    k.SetValue("DisplayIcon", InstalledExe);
                    k.SetValue("InstallLocation", InstallDir);
                    k.SetValue("UninstallString", $"\"{InstalledExe}\" --uninstall");
                    k.SetValue("URLInfoAbout", "https://github.com/rpradocamargo/openmouse-m916-desktop");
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
