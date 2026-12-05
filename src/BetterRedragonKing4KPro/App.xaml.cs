using System;
using System.Linq;
using System.Runtime;
using System.Threading;
using System.Windows;
using System.Windows.Forms;
using BetterRedragonKing4KPro.Core;
using BetterRedragonKing4KPro.Views;
using Application = System.Windows.Application;

namespace BetterRedragonKing4KPro
{
    public partial class App : Application
    {
        private const string MutexName = "BetterRedragonKing4KPro.SingleInstance";
        private const string ShowEventName = "BetterRedragonKing4KPro.ShowWindow";
        private const string QuitEventName = "BetterRedragonKing4KPro.Quit";

        private Mutex _mutex;
        private EventWaitHandle _showEvent, _quitEvent;
        private DeviceService _service;
        private TrayIcon _tray;
        private AppSettings _settings;
        private MainViewModel _vm;
        private MainWindow _window;
        private TrayFlyout _flyout;
        private DateTime _flyoutClosedAt;

        // battery alert state
        private bool _lowAlerted, _fullAlerted;
        private bool? _wasCharging;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            // The UI is English: keep number formatting consistent with it (3,100 DPI, 1,000 Hz).
            var en = System.Globalization.CultureInfo.GetCultureInfo("en-US");
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = en;
            Thread.CurrentThread.CurrentCulture = en;
            System.Windows.FrameworkElement.LanguageProperty.OverrideMetadata(typeof(System.Windows.FrameworkElement),
                new System.Windows.FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage(en.IetfLanguageTag)));
            bool Has(string flag) => e.Args.Any(a => a.Equals("--" + flag, StringComparison.OrdinalIgnoreCase) || a.Equals("/" + flag, StringComparison.OrdinalIgnoreCase));
            // Store build: Windows installs and removes the package, and starts it at sign-in through its StartupTask.
            bool packaged = Packaging.IsPackaged;
            bool startInTray = Has("tray") || Packaging.LaunchedAtStartup();
            bool screenshot = Has("screenshot");
            bool shouldInstall = !packaged && !Has("portable") && !screenshot && !Has("uninstall") && !Installer.IsRunningInstalled;

            _mutex = new Mutex(true, MutexName, out bool first);
            if (!first && (shouldInstall || Has("uninstall")))
            {
                // A new download (or the uninstaller) while the app runs: ask the running copy to quit, then take over.
                try { using (var ev = EventWaitHandle.OpenExisting(QuitEventName)) ev.Set(); } catch { }
                try { first = _mutex.WaitOne(TimeSpan.FromSeconds(6)); } catch (AbandonedMutexException) { first = true; }
            }
            if (!first && !screenshot)
            {
                // Already running: ask that instance to show its window.
                try { using (var ev = EventWaitHandle.OpenExisting(ShowEventName)) ev.Set(); } catch { }
                Shutdown();
                return;
            }

            if (Has("uninstall") && !packaged)
            {
                Installer.Uninstall();
                System.Windows.MessageBox.Show("Better Redragon King 4K Pro Software was removed. Your mouse keeps every setting in its own memory.", Installer.AppName,
                    MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            if (shouldInstall)
            {
                try
                {
                    bool fresh = !System.IO.File.Exists(Installer.InstalledExe);
                    string exe = Installer.Install();
                    if (fresh || AppSettings.AutostartRegistered) AppSettings.SetStartWithWindows(true, exe);
                    _mutex.ReleaseMutex();
                    _mutex.Dispose(); _mutex = null;
                    System.Diagnostics.Process.Start(exe, startInTray ? "--tray" : "--welcome");
                    Shutdown();
                    return;
                }
                catch (Exception ex)
                {
                    // Couldn't install (locked folder, policy…): just run from where we are.
                    System.Diagnostics.Trace.WriteLine("[M916] install failed: " + ex.Message);
                }
            }

            _settings = AppSettings.Load();
            _settings.FirstRunDone = true;

            _service = new DeviceService { BackgroundIntervalSeconds = _settings.BackgroundIntervalSeconds };
            _vm = new MainViewModel(_service, _settings);
            _vm.TrayStyleChanged += () => _tray.Update(_service.Current, _settings.TrayShowsPercent, LastKnownBattery);

            // Theme: saved choice (default = follow Windows). --theme light|dark overrides it for screenshots.
            int th = Array.FindIndex(e.Args, a => a.Equals("--theme", StringComparison.OrdinalIgnoreCase));
            ThemeManager.Changed += () => { _vm.OnThemeChanged(); _tray?.SetDark(ThemeManager.IsDark); };
            ThemeManager.Apply(th >= 0 && th + 1 < e.Args.Length ? ThemeManager.Parse(e.Args[th + 1]) : ThemeManager.Parse(_settings.Theme));

            _tray = new TrayIcon();
            _tray.SetDark(ThemeManager.IsDark);
            _tray.DonateRequested += () => { try { System.Diagnostics.Process.Start(_vm.DonateUrl); } catch { } };
            _tray.LeftClick += ToggleFlyout;
            _tray.DoubleClick += ShowMainWindow;
            _tray.OpenRequested += ShowMainWindow;
            _tray.RefreshRequested += () => _service.RequestPoll(full: true);
            _tray.QuitRequested += Quit;
            _tray.DevicesChanged += () => _service.OnDevicesChanged();

            _service.Changed += snap => Dispatcher.BeginInvoke(new Action(() => OnSnapshot(snap)));

            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            var waiter = new Thread(() =>
            {
                while (true)
                {
                    try { _showEvent.WaitOne(); } catch { return; }
                    Dispatcher.BeginInvoke(new Action(ShowMainWindow));
                }
            }) { IsBackground = true, Name = "single-instance" };
            waiter.Start();

            _quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName);
            new Thread(() =>
            {
                try { _quitEvent.WaitOne(); } catch { return; }
                Dispatcher.BeginInvoke(new Action(Quit));
            }) { IsBackground = true, Name = "quit-listener" }.Start();

            if (Has("welcome"))
                _tray.ShowNotification("Better Redragon is ready", "Installed for your account and set to start with Windows. Find it in the tray next to the clock.");

            int sc = Array.FindIndex(e.Args, a => a.Equals("--shot-scale", StringComparison.OrdinalIgnoreCase));
            if (sc >= 0 && sc + 1 < e.Args.Length && double.TryParse(e.Args[sc + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var k) && k > 0) _shotScale = k;
            int shot = Array.FindIndex(e.Args, a => a.Equals("--screenshot", StringComparison.OrdinalIgnoreCase));
            if (shot >= 0 && shot + 1 < e.Args.Length) { CaptureScreenshots(e.Args[shot + 1]); return; }

            if (!startInTray) ShowMainWindow();
            else
            {
                // Tray-only start: hand start-up memory back once the first read is done.
                var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
                t.Tick += (s, a) => { t.Stop(); if (_window == null) Trim(); };
                t.Start();
            }
        }

        /// <summary>Developer aid: renders every page + the tray flyout to PNGs, then exits.</summary>
        private void CaptureScreenshots(string dir)
        {
            System.IO.Directory.CreateDirectory(dir);
            Views.MainWindow.PageAnimations = false;
            ShowMainWindow();
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                foreach (var page in new[] { "overview", "performance", "buttons", "advanced", "settings" })
                {
                    _vm.Page = page;
                    Render((System.Windows.FrameworkElement)_window.Content, System.IO.Path.Combine(dir, page + ".png"));
                }
                _vm.Page = "overview";
                _flyout = new TrayFlyout(_vm);
                _flyout.ShowNearTray();
                var t2 = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
                t2.Tick += (s2, e2) =>
                {
                    t2.Stop();
                    Render((System.Windows.FrameworkElement)_flyout.Content, System.IO.Path.Combine(dir, "tray-flyout.png"));
                    Quit();
                };
                t2.Start();
            };
            timer.Start();
        }

        private double _shotScale = 1; // --shot-scale 2 renders Store-size (2x) screenshots

        private void Render(System.Windows.FrameworkElement el, string path)
        {
            el.UpdateLayout();
            Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render);
            var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(el);
            var m = el.Margin;
            double cw = el.ActualWidth + m.Left + m.Right, ch = el.ActualHeight + m.Top + m.Bottom;
            int w = (int)Math.Ceiling(cw * dpi.DpiScaleX * _shotScale), h = (int)Math.Ceiling(ch * dpi.DpiScaleY * _shotScale);
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, dpi.PixelsPerInchX * _shotScale, dpi.PixelsPerInchY * _shotScale, System.Windows.Media.PixelFormats.Pbgra32);
            var dv = new System.Windows.Media.DrawingVisual();
            using (var dc = dv.RenderOpen())
                dc.DrawRectangle((m.Left > 0 ? new System.Windows.Media.VisualBrush(el) : new System.Windows.Media.VisualBrush(el) { Viewbox = new System.Windows.Rect(0, 0, el.ActualWidth, el.ActualHeight), ViewboxUnits = System.Windows.Media.BrushMappingMode.Absolute }), null, new System.Windows.Rect(m.Left, m.Top, el.ActualWidth, el.ActualHeight));
            rtb.Render(dv);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using (var fs = System.IO.File.Create(path)) enc.Save(fs);
        }

        private int? LastKnownBattery => _settings.LastBattery >= 0 ? _settings.LastBattery : (int?)null;

        private void OnSnapshot(Snapshot snap)
        {
            // Persist the last battery reading so the tray has something useful while the mouse sleeps / after reboot.
            var live = snap?.Status == LinkStatus.Online ? snap.State?.BatteryPercent : null;
            if (live.HasValue && (live.Value != _settings.LastBattery || DateTime.Now.Ticks - _settings.LastBatteryTicks > TimeSpan.TicksPerMinute * 10))
            {
                _settings.LastBattery = live.Value;
                _settings.LastBatteryTicks = DateTime.Now.Ticks;
                _settings.Save();
            }
            else if (live.HasValue) _settings.LastBatteryTicks = DateTime.Now.Ticks;
            _tray.Update(snap, _settings.TrayShowsPercent, LastKnownBattery);
            _vm.Apply(snap);
            BatteryAlerts(snap);
        }

        private void BatteryAlerts(Snapshot snap)
        {
            var st = snap?.State;
            if (snap?.Status != LinkStatus.Online || st?.BatteryPercent == null) return;
            int pct = st.BatteryPercent.Value;

            if (st.Charging) _lowAlerted = false;
            if (!st.Charging && pct > _settings.LowBatteryThreshold + 5) _lowAlerted = false;
            if (_settings.LowBatteryAlert && !st.Charging && pct <= _settings.LowBatteryThreshold && !_lowAlerted)
            {
                _lowAlerted = true;
                _tray.ShowNotification("Mouse battery low", $"Your M916 Pro 4K is at {pct}%. Plug in the cable to charge.", ToolTipIcon.Warning);
            }

            if (!st.Charging || pct < 95) _fullAlerted = false;
            if (_settings.ChargedAlert && st.Charging && pct >= 100 && !_fullAlerted && _wasCharging == true)
            {
                _fullAlerted = true;
                _tray.ShowNotification("Mouse fully charged", "Your M916 Pro 4K is at 100%.", ToolTipIcon.Info);
            }
            _wasCharging = st.Charging;
        }

        private void ToggleFlyout()
        {
            if (_flyout != null && _flyout.IsVisible) { _flyout.Close(); return; }
            // A click on the tray icon deactivates (closes) the flyout first; don't reopen it immediately.
            if ((DateTime.Now - _flyoutClosedAt).TotalMilliseconds < 250) return;
            _flyout = new TrayFlyout(_vm);
            _flyout.OpenRequested += () => { _flyout?.Close(); ShowMainWindow(); };
            _flyout.QuitRequested += Quit;
            _flyout.Closed += (s, e) => { _flyoutClosedAt = DateTime.Now; _flyout = null; _service.FastPolling = _window != null; Trim(); };
            _service.FastPolling = true;
            _flyout.ShowNearTray();
        }

        private void ShowMainWindow()
        {
            if (_window == null)
            {
                _window = new MainWindow(_vm);
                _window.Closed += (s, e) =>
                {
                    _window = null;
                    _service.FastPolling = _flyout != null;
                    if (!_settings.TrayHintShown && !_quitting)
                    {
                        _settings.TrayHintShown = true; _settings.Save();
                        _tray.ShowNotification("Still running in the tray", "Better Redragon keeps watching your battery. Right-click the tray icon to quit.");
                    }
                    Trim();
                };
                _vm.Toast += _window.ShowToast;
                _window.Closed += (s, e) => _vm.Toast -= ((MainWindow)s).ShowToast;
            }
            _service.FastPolling = true;
            _vm.Apply(_service.Current);
            _window.Show();
            if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
            _window.Activate();
        }

        /// <summary>Closing the window keeps us in the tray; give the memory back to the OS.</summary>
        private static void Trim()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect();
            try { SetProcessWorkingSetSize(System.Diagnostics.Process.GetCurrentProcess().Handle, (IntPtr)(-1), (IntPtr)(-1)); } catch { }
        }

        private bool _quitting;

        private void Quit()
        {
            if (_quitting) return;
            _quitting = true;
            _flyout?.Close();
            _window?.Close();
            _tray?.Dispose();
            _service?.Dispose();
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { _mutex?.ReleaseMutex(); } catch { }
            base.OnExit(e);
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);
    }
}
