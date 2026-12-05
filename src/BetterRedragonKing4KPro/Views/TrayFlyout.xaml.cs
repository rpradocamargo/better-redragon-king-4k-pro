using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Media.Animation;
using BetterRedragonKing4KPro.Core;

namespace BetterRedragonKing4KPro.Views
{
    public partial class TrayFlyout : Window
    {
        private readonly MainViewModel _vm;
        private bool _closing;

        public event Action OpenRequested;
        public event Action QuitRequested;

        public TrayFlyout(MainViewModel vm)
        {
            InitializeComponent();
            _vm = vm;
            DataContext = vm;
            vm.PropertyChanged += OnVmChanged;
            Deactivated += (s, e) => SafeClose();
            KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Escape) SafeClose(); };
            Closed += (s, e) => vm.PropertyChanged -= OnVmChanged;
            Loaded += (s, e) => UpdateBar();
            BatteryFill.SizeChanged += (s, e) => { };
            ((FrameworkElement)BatteryFill.Parent).SizeChanged += (s, e) => UpdateBar();
        }

        private void OnVmChanged(object s, PropertyChangedEventArgs e)
        {
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(MainViewModel.BatteryFraction)) UpdateBar();
        }

        private void UpdateBar()
        {
            var host = (FrameworkElement)BatteryFill.Parent;
            BatteryFill.Width = Math.Max(0, host.ActualWidth * _vm.BatteryFraction);
        }

        /// <summary>Places the flyout above the notification area of the screen holding the cursor.</summary>
        public void ShowNearTray()
        {
            Opacity = 0;
            Show();
            var cursor = Control.MousePosition;
            var screen = Screen.FromPoint(cursor);
            var src = PresentationSource.FromVisual(this);
            double sx = src?.CompositionTarget.TransformToDevice.M11 ?? 1, sy = src?.CompositionTarget.TransformToDevice.M22 ?? 1;
            var wa = screen.WorkingArea; var b = screen.Bounds;
            double w = ActualWidth, h = ActualHeight;
            double left, top;
            if (wa.Bottom < b.Bottom) { left = wa.Right / sx - w; top = wa.Bottom / sy - h; }          // taskbar bottom
            else if (wa.Top > b.Top) { left = wa.Right / sx - w; top = wa.Top / sy; }                  // taskbar top
            else if (wa.Left > b.Left) { left = wa.Left / sx; top = wa.Bottom / sy - h; }              // taskbar left
            else { left = wa.Right / sx - w; top = wa.Bottom / sy - h; }                                // right / auto-hide
            Left = left; Top = top;
            Activate();

            SlideIn.Y = 14;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
            SlideIn.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        }

        private void SafeClose()
        {
            if (_closing) return;
            _closing = true;
            Dispatcher.BeginInvoke(new Action(() => { try { Close(); } catch { } }));
        }

        private void OnOpen(object s, RoutedEventArgs e) { _vm.Page = "overview"; OpenRequested?.Invoke(); }
        private void OnSettings(object s, RoutedEventArgs e) { _vm.Page = "settings"; OpenRequested?.Invoke(); }
        private void OnClose(object s, RoutedEventArgs e) => SafeClose();
        private void OnQuit(object s, RoutedEventArgs e) => QuitRequested?.Invoke();
    }
}
