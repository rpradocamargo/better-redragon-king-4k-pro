using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace BetterRedragonKing4KPro.Core
{
    /// <summary>
    /// The same exe ships two ways: as a self-installing download from GitHub, and inside an MSIX package
    /// from the Microsoft Store. Inside the package Windows owns install, update and uninstall, and
    /// "start with Windows" goes through the package's StartupTask instead of the HKCU Run key.
    /// </summary>
    public static class Packaging
    {
        public const string StartupTaskId = "BetterRedragonStartup";

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetCurrentPackageFullName(ref int length, System.Text.StringBuilder name);

        private static bool? _packaged;
        public static bool IsPackaged
        {
            get
            {
                if (_packaged == null)
                {
                    try
                    {
                        int len = 0;
                        // 15700 = APPMODEL_ERROR_NO_PACKAGE; 122 = buffer too small, i.e. we have a package name.
                        _packaged = GetCurrentPackageFullName(ref len, null) == 122;
                    }
                    catch { _packaged = false; } // Windows 7/8: no packages
                }
                return _packaged.Value;
            }
        }

        /// <summary>True when Windows started us at sign-in through the StartupTask.</summary>
        public static bool LaunchedAtStartup()
        {
            if (!IsPackaged) return false;
            try
            {
                var args = Windows.ApplicationModel.AppInstance.GetActivatedEventArgs();
                return args?.Kind == Windows.ApplicationModel.Activation.ActivationKind.StartupTask;
            }
            catch { return false; }
        }

        private static Windows.ApplicationModel.StartupTask Task() =>
            Run(() => Windows.ApplicationModel.StartupTask.GetAsync(StartupTaskId).AsTask());

        public static bool StartupEnabled
        {
            get
            {
                var s = Task().State;
                return s == Windows.ApplicationModel.StartupTaskState.Enabled || s == Windows.ApplicationModel.StartupTaskState.EnabledByPolicy;
            }
        }

        public static void SetStartup(bool enabled)
        {
            var t = Task();
            if (!enabled) { t.Disable(); return; }
            var s = Run(() => t.RequestEnableAsync().AsTask());
            if (s == Windows.ApplicationModel.StartupTaskState.DisabledByUser)
                throw new InvalidOperationException("Windows has startup turned off for this app. Turn it on in Settings > Apps > Startup.");
            if (s == Windows.ApplicationModel.StartupTaskState.DisabledByPolicy)
                throw new InvalidOperationException("Your organization's policy blocks startup apps.");
        }

        // WinRT async calls complete on the thread pool, so waiting here can't deadlock the UI thread.
        private static T Run<T>(Func<Task<T>> f) => System.Threading.Tasks.Task.Run(f).GetAwaiter().GetResult();
    }
}
