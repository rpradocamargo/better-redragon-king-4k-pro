using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace BetterRedragonKing4KPro.Core
{
    /// <summary>Notification-area icon that draws the live battery level.</summary>
    public sealed class TrayIcon : IDisposable
    {
        private readonly NotifyIcon _icon;
        private readonly DeviceChangeWindow _devWindow;
        private IntPtr _hIcon;
        private string _lastKey;

        public event Action LeftClick;
        public event Action DoubleClick;
        public event Action OpenRequested;
        public event Action RefreshRequested;
        public event Action QuitRequested;
        public event Action DevicesChanged;
        public event Action DonateRequested;

        private ContextMenuStrip _menu;

        /// <summary>Matches the right-click menu to the app theme.</summary>
        public void SetDark(bool dark)
        {
            if (_menu == null) return;
            _menu.Renderer = new MenuRenderer(dark);
            foreach (ToolStripItem i in _menu.Items) i.ForeColor = dark ? Color.FromArgb(255, 255, 255) : Color.FromArgb(27, 27, 27);
        }

        public TrayIcon()
        {
            _icon = new NotifyIcon { Text = "Better Redragon King 4K Pro", Visible = false };
            var menu = new ContextMenuStrip { Renderer = new MenuRenderer(true), ShowImageMargin = false, ShowCheckMargin = true, Font = new Font("Segoe UI", 9.5f) };
            menu.Items.Add("Open Better Redragon", null, (s, e) => OpenRequested?.Invoke());
            menu.Items.Add("Refresh now", null, (s, e) => RefreshRequested?.Invoke());
            var autostart = new ToolStripMenuItem("Start with Windows") { CheckOnClick = true };
            autostart.Click += (s, e) => { try { AppSettings.StartWithWindows = autostart.Checked; } catch { } };
            menu.Items.Add(autostart);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Donate…", null, (s, e) => DonateRequested?.Invoke());
            menu.Items.Add("Quit", null, (s, e) => QuitRequested?.Invoke());
            menu.Opening += (s, e) => autostart.Checked = AppSettings.StartWithWindows;
            foreach (ToolStripItem i in menu.Items) i.Padding = new Padding(6, 5, 6, 5);
            _menu = menu;
            _icon.ContextMenuStrip = menu;

            _icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) LeftClick?.Invoke(); };
            _icon.MouseDoubleClick += (s, e) => { if (e.Button == MouseButtons.Left) DoubleClick?.Invoke(); };

            _devWindow = new DeviceChangeWindow(() => DevicesChanged?.Invoke());
            Update(null, false);
            _icon.Visible = true;
        }

        public void ShowNotification(string title, string text, ToolTipIcon kind = ToolTipIcon.Info) =>
            _icon.ShowBalloonTip(5000, title, text, kind);

        /// <summary>Redraws the icon. percent null = unknown; dim = asleep/disconnected.</summary>
        public void Update(Snapshot snap, bool showPercent, int? lastKnown = null)
        {
            var status = snap?.Status ?? LinkStatus.Searching;
            int? pct = snap?.State?.BatteryPercent ?? lastKnown;
            bool charging = status == LinkStatus.Online && snap?.State?.Charging == true;
            bool dim = status != LinkStatus.Online;
            bool lightTaskbar = IsLightTaskbar();

            string key = $"{pct}|{charging}|{dim}|{showPercent}|{lightTaskbar}|{status}";
            string tip;
            switch (status)
            {
                case LinkStatus.Online:
                    var conn = (snap.Connection ?? snap.State?.Connection) == Hid.ConnectionKind.Wireless ? "2.4 GHz" : "USB cable";
                    tip = $"M916 Pro 4K · {(pct.HasValue ? pct + "%" : "—")}{(charging ? " ⚡ charging" : "")} · {conn}";
                    break;
                case LinkStatus.Asleep: tip = $"M916 Pro 4K · asleep{(pct.HasValue ? $" · last {pct}%" : "")}"; break;
                case LinkStatus.Disconnected: tip = "M916 Pro 4K · not connected"; break;
                default: tip = "Better Redragon · searching…"; break;
            }
            _icon.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
            if (key == _lastKey) return;
            _lastKey = key;

            int size = Math.Max(16, GetSystemMetrics(49 /*SM_CXSMICON*/));
            using (var bmp = Draw(size, pct, charging, dim, showPercent, lightTaskbar, status))
            {
                var h = bmp.GetHicon();
                _icon.Icon = Icon.FromHandle(h);
                if (_hIcon != IntPtr.Zero) DestroyIcon(_hIcon);
                _hIcon = h;
            }
        }

        private static Bitmap Draw(int s, int? pct, bool charging, bool dim, bool showPercent, bool light, LinkStatus status)
        {
            var bmp = new Bitmap(s, s);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);
                float u = s / 16f;
                Color outline = light ? Color.FromArgb(dim ? 120 : 230, 20, 20, 24) : Color.FromArgb(dim ? 130 : 240, 245, 246, 248);
                Color fill = LevelColor(pct, charging);
                if (dim) fill = Color.FromArgb(110, fill);

                if (showPercent && pct.HasValue && status == LinkStatus.Online)
                {
                    string txt = Math.Min(100, pct.Value).ToString();
                    float em = txt.Length >= 3 ? 7.4f : txt.Length == 2 ? 9.6f : 11f;
                    using (var f = new Font("Segoe UI", em * u, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var br = new SolidBrush(fill))
                    {
                        var sz = g.MeasureString(txt, f, PointF.Empty, StringFormat.GenericTypographic);
                        g.DrawString(txt, f, br, (s - sz.Width) / 2f, (s - sz.Height) / 2f - 0.5f * u, StringFormat.GenericTypographic);
                    }
                    if (charging) using (var br = new SolidBrush(fill)) g.FillRectangle(br, 2 * u, 14.5f * u, 12 * u, 1.3f * u);
                    return bmp;
                }

                // Battery body (horizontal), tip on the right.
                var body = new RectangleF(0.75f * u, 4f * u, 13f * u, 8f * u);
                using (var pen = new Pen(outline, 1.35f * u))
                using (var path = Rounded(body, 2.2f * u))
                    g.DrawPath(pen, path);
                using (var tipBrush = new SolidBrush(outline))
                    g.FillRectangle(tipBrush, 14.15f * u, 6.4f * u, 1.45f * u, 3.2f * u);

                if (pct.HasValue)
                {
                    float inner = body.Width - 2.6f * u;
                    float w = Math.Max(1.2f * u, inner * Math.Min(100, pct.Value) / 100f);
                    var fr = new RectangleF(body.X + 1.3f * u, body.Y + 1.3f * u, w, body.Height - 2.6f * u);
                    using (var br = new SolidBrush(fill))
                    using (var p = Rounded(fr, 1f * u))
                        g.FillPath(br, p);
                }
                else
                {
                    using (var pen = new Pen(outline, 1.2f * u))
                        g.DrawLine(pen, 4.5f * u, 8f * u, 10.5f * u, 8f * u);
                }

                if (charging)
                {
                    // Lightning bolt with a dark stroke so it reads on any fill.
                    var bolt = new[]
                    {
                        new PointF(8.6f*u, 2.2f*u), new PointF(4.6f*u, 8.8f*u), new PointF(7.6f*u, 8.8f*u),
                        new PointF(6.6f*u, 13.8f*u), new PointF(11f*u, 6.9f*u), new PointF(7.9f*u, 6.9f*u),
                    };
                    using (var pen = new Pen(light ? Color.White : Color.FromArgb(20, 22, 26), 1.6f * u) { LineJoin = LineJoin.Round })
                        g.DrawPolygon(pen, bolt);
                    using (var br = new SolidBrush(light ? Color.FromArgb(20, 20, 24) : Color.White))
                        g.FillPolygon(br, bolt);
                }
                else if (status == LinkStatus.Asleep)
                {
                    using (var f = new Font("Segoe UI", 7f * u, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var br = new SolidBrush(outline))
                        g.DrawString("z", f, br, 10.2f * u, -1.6f * u);
                }
            }
            return bmp;
        }

        public static Color LevelColor(int? pct, bool charging)
        {
            if (charging) return Color.FromArgb(94, 227, 138);
            if (!pct.HasValue) return Color.FromArgb(140, 144, 152);
            if (pct <= 15) return Color.FromArgb(255, 92, 92);
            if (pct <= 30) return Color.FromArgb(255, 184, 76);
            return Color.FromArgb(94, 227, 138);
        }

        private static GraphicsPath Rounded(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private static bool IsLightTaskbar()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return k?.GetValue("SystemUsesLightTheme") is int v && v == 1;
            }
            catch { return false; }
        }

        public void Dispose()
        {
            _icon.Visible = false;
            _icon.Dispose();
            _devWindow.DestroyHandle();
            if (_hIcon != IntPtr.Zero) DestroyIcon(_hIcon);
        }

        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int i);

        /// <summary>Hidden top-level window: receives WM_DEVICECHANGE broadcasts (plug/unplug).</summary>
        private sealed class DeviceChangeWindow : NativeWindow
        {
            private readonly Action _changed;
            private readonly Timer _debounce = new Timer { Interval = 600 };
            public DeviceChangeWindow(Action changed)
            {
                _changed = changed;
                _debounce.Tick += (s, e) => { _debounce.Stop(); _changed(); };
                CreateHandle(new CreateParams { Caption = "BetterRedragonKing4KPro.DeviceWatcher" });
            }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x0219 /*WM_DEVICECHANGE*/) { _debounce.Stop(); _debounce.Start(); }
                else if (m.Msg == 0x001A /*WM_SETTINGCHANGE*/) { /* theme changes picked up on next draw */ }
                base.WndProc(ref m);
            }
        }

        private sealed class MenuRenderer : ToolStripProfessionalRenderer
        {
            private readonly bool _dark;
            public MenuRenderer(bool dark) : base(new MenuColors(dark)) { _dark = dark; RoundedEdges = true; }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = _dark ? Color.FromArgb(255, 255, 255) : Color.FromArgb(27, 27, 27);
                base.OnRenderItemText(e);
            }
            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
                var r = e.ImageRectangle;
                using (var pen = new Pen(_dark ? Color.FromArgb(94, 227, 138) : Color.FromArgb(15, 123, 63), 2f))
                    g.DrawLines(pen, new[] { new PointF(r.Left + 3, r.Top + r.Height / 2f), new PointF(r.Left + r.Width / 2.4f, r.Bottom - 4), new PointF(r.Right - 3, r.Top + 4) });
            }
        }

        private sealed class MenuColors : ProfessionalColorTable
        {
            private readonly Color Bg, Hover, Border;
            public MenuColors(bool dark)
            {
                Bg = dark ? Color.FromArgb(44, 44, 44) : Color.FromArgb(249, 249, 249);
                Hover = dark ? Color.FromArgb(56, 56, 56) : Color.FromArgb(234, 234, 234);
                Border = dark ? Color.FromArgb(61, 61, 61) : Color.FromArgb(224, 224, 224);
            }
            public override Color ToolStripDropDownBackground => Bg;
            public override Color ImageMarginGradientBegin => Bg;
            public override Color ImageMarginGradientMiddle => Bg;
            public override Color ImageMarginGradientEnd => Bg;
            public override Color MenuBorder => Border;
            public override Color MenuItemBorder => Hover;
            public override Color MenuItemSelected => Hover;
            public override Color MenuItemSelectedGradientBegin => Hover;
            public override Color MenuItemSelectedGradientEnd => Hover;
            public override Color SeparatorDark => Border;
            public override Color SeparatorLight => Border;
            public override Color CheckBackground => Bg;
            public override Color CheckSelectedBackground => Hover;
            public override Color CheckPressedBackground => Hover;
        }
    }
}
