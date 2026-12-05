using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using BetterRedragonKing4KPro.Core;

namespace BetterRedragonKing4KPro.Views
{
    public partial class MainWindow : Window
    {
        private readonly MainViewModel _vm;
        private readonly DispatcherTimer _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.6) };

        public MainWindow(MainViewModel vm)
        {
            InitializeComponent();
            _vm = vm;
            DataContext = vm;
            vm.PropertyChanged += OnVmChanged;
            Closed += (s, e) => vm.PropertyChanged -= OnVmChanged;
            ((FrameworkElement)MiniBattery.Parent).SizeChanged += (s, e) => UpdateMiniBattery();
            StateChanged += (s, e) => OnStateChanged();
            _toastTimer.Tick += (s, e) => { _toastTimer.Stop(); HideToast(); };
            SourceInitialized += (s, e) => ApplyWindowEffects();
        }

        private void OnVmChanged(object s, PropertyChangedEventArgs e)
        {
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(MainViewModel.BatteryFraction)) UpdateMiniBattery();
        }

        private void UpdateMiniBattery()
        {
            var host = (FrameworkElement)MiniBattery.Parent;
            MiniBattery.Width = Math.Max(0, host.ActualWidth * _vm.BatteryFraction);
        }

        // ------------------------------------------------------------------ toast
        public void ShowToast(string text, bool error)
        {
            ToastText.Text = text;
            ToastIcon.Text = error ? "" : "";
            ToastIcon.Foreground = (Brush)FindResource(error ? "Danger" : "Accent");
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
            ToastShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
            _toastTimer.Stop();
            _toastTimer.Interval = TimeSpan.FromSeconds(error ? 5 : 2.4);
            _toastTimer.Start();
        }

        private void HideToast() => Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(260)));

        // ------------------------------------------------------------------ chrome
        private void OnMinimize(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        private void OnMaximize(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        private void OnCloseToTray(object s, RoutedEventArgs e) => Close(); // App keeps running in the tray

        private void OnStateChanged()
        {
            // A maximized WindowChrome window overhangs the screen by the resize border.
            RootGrid.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
            MaxButton.Content = WindowState == WindowState.Maximized ? "" : "";
        }

        private void OnDpiBoxKey(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                DpiBox.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty)?.UpdateSource();
                DpiBox.SelectAll();
            }
        }

        /// <summary>Windows 11: dark frame, rounded corners and Mica-tinted backdrop where available.</summary>
        private void ApplyWindowEffects()
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                int on = 1;
                DwmSetWindowAttribute(hwnd, 20 /*DWMWA_USE_IMMERSIVE_DARK_MODE*/, ref on, sizeof(int));
                int round = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(hwnd, 33 /*DWMWA_WINDOW_CORNER_PREFERENCE*/, ref round, sizeof(int));
                int border = 0x002C2725; // COLORREF (BGR) of #25272C
                DwmSetWindowAttribute(hwnd, 34 /*DWMWA_BORDER_COLOR*/, ref border, sizeof(int));
            }
            catch { /* older Windows: plain frame */ }
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    }
}
