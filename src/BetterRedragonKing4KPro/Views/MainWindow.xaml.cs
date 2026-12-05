using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;
using BetterRedragonKing4KPro.Core;

namespace BetterRedragonKing4KPro.Views
{
    public partial class MainWindow : Window
    {
        /// <summary>Off in screenshot mode, where pages are captured the instant they switch.</summary>
        public static bool PageAnimations { get; set; } = true;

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
            if (e.PropertyName == nameof(MainViewModel.Page)) AnimatePageIn();
        }

        /// <summary>New page settles in: a short fade with a 6 px rise, eased out. Skipped when Windows animations are off.</summary>
        private void AnimatePageIn()
        {
            PageScroller.ScrollToTop();
            if (!SystemParameters.ClientAreaAnimation || !PageAnimations) return;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            PageHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
            PageShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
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

        /// <summary>Windows 11: themed frame and rounded corners.</summary>
        private void ApplyWindowEffects() => ThemeManager.ApplyFrame(this);
    }
}
