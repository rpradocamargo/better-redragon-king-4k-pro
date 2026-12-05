using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Threading;
using BetterRedragonKing4KPro.Hid;

namespace BetterRedragonKing4KPro.Core
{
    public abstract class Observable : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        protected void Raise([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        protected void RaiseAll() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value; Raise(name); return true;
        }
    }

    public sealed class RelayCommand : ICommand
    {
        private readonly Action<object> _run;
        public RelayCommand(Action<object> run) { _run = run; }
        public event EventHandler CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object p) => true;
        public void Execute(object p) => _run(p);
    }

    public sealed class Option : Observable
    {
        private bool _enabled = true;
        public object Value { get; set; }
        public string Label { get; set; }
        public string Hint { get; set; }
        public bool IsEnabled { get => _enabled; set => Set(ref _enabled, value); }
    }

    public sealed class StageVm : Observable
    {
        private int _dpi; private bool _active, _enabled;
        public int Index { get; set; }
        public string Number => (Index + 1).ToString();
        public int Dpi { get => _dpi; set { if (Set(ref _dpi, value)) Raise(nameof(DpiText)); } }
        public string DpiText => _dpi.ToString("N0");
        public bool IsActive { get => _active; set => Set(ref _active, value); }
        public bool IsEnabled { get => _enabled; set => Set(ref _enabled, value); }
    }

    public sealed class ButtonRowVm : Observable
    {
        private readonly Action<ButtonRowVm, string> _changed;
        private string _action;
        internal bool Syncing;
        public ButtonRowVm(Action<ButtonRowVm, string> changed) { _changed = changed; }
        public int Index { get; set; }
        public string Name { get; set; }
        public string Glyph { get; set; }
        public string Action
        {
            get => _action;
            set { if (Set(ref _action, value) && !Syncing && value != null) _changed(this, value); }
        }
    }

    public sealed class MainViewModel : Observable
    {
        private readonly DeviceService _svc;
        private readonly AppSettings _settings;
        private readonly DispatcherTimer _dpiTimer, _debounceTimer;
        private Snapshot _snap;
        private bool _syncing;

        public event Action<string, bool> Toast;

        public MainViewModel(DeviceService svc, AppSettings settings)
        {
            _svc = svc; _settings = settings;
            _dpiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            _dpiTimer.Tick += (s, e) => { _dpiTimer.Stop(); CommitStageDpi(); };
            _debounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _debounceTimer.Tick += (s, e) => { _debounceTimer.Stop(); CommitDebounce(); };

            for (int i = 0; i < M916Device.MaxStages; i++) Stages.Add(new StageVm { Index = i, Dpi = 800 });
            StageCountOptions = Enumerable.Range(1, 8).Select(i => new Option { Value = i, Label = i.ToString() }).ToList();
            PollingOptions = M916Device.PollingRates.Select(r => new Option { Value = r, Label = r >= 1000 ? (r / 1000) + "K" : r.ToString(), Hint = r + " Hz" }).ToList();
            LiftOffOptions = new List<Option>
            {
                new Option { Value = "Low", Label = "Low", Hint = "≈ 0.7 mm" },
                new Option { Value = "Medium", Label = "Medium", Hint = "≈ 1 mm" },
                new Option { Value = "High", Label = "High", Hint = "≈ 2 mm" },
            };
            SleepOptions = new List<Option>
            {
                new Option { Value = 1, Label = "10 s" }, new Option { Value = 3, Label = "30 s" }, new Option { Value = 6, Label = "1 min" },
                new Option { Value = 12, Label = "2 min" }, new Option { Value = 30, Label = "5 min" }, new Option { Value = 60, Label = "10 min" },
                new Option { Value = 180, Label = "30 min" },
            };
            ThresholdOptions = new[] { 10, 15, 20, 30 }.Select(v => new Option { Value = v, Label = v + "%" }).ToList();
            IntervalOptions = new List<Option>
            {
                new Option { Value = 30, Label = "30 s" }, new Option { Value = 60, Label = "1 min" },
                new Option { Value = 120, Label = "2 min" }, new Option { Value = 300, Label = "5 min" },
            };
            ActionOptions = M916Device.ButtonActions.Select(a => a.Label).ToList();
            string[] glyphs = { "L", "R", "M", "B", "F", "D" };
            string[] names = { "Left button", "Right button", "Wheel click", "Side · back", "Side · forward", "DPI button" };
            for (int i = 0; i < names.Length; i++) Buttons.Add(new ButtonRowVm(OnButtonChanged) { Index = i, Name = names[i], Glyph = glyphs[i] });

            SetActiveStageCommand = new RelayCommand(p => SetActiveStage());
            PresetCommand = new RelayCommand(p => { if (int.TryParse(p?.ToString(), out var v)) EditDpi = v; });
            NudgeCommand = new RelayCommand(p => { if (int.TryParse(p?.ToString(), out var v)) EditDpi = EditDpi + v; });
            RefreshCommand = new RelayCommand(p => _svc.RequestPoll(full: true));
            OpenUrlCommand = new RelayCommand(p => { try { System.Diagnostics.Process.Start(p.ToString()); } catch { } });
            NavCommand = new RelayCommand(p => Page = p?.ToString());
        }

        // ------------------------------------------------------------------ navigation
        private string _page = "overview";
        public string Page
        {
            get => _page;
            set { if (Set(ref _page, value)) { Raise(nameof(IsOverview)); Raise(nameof(IsPerformance)); Raise(nameof(IsButtons)); Raise(nameof(IsAdvanced)); Raise(nameof(IsSettings)); Raise(nameof(PageTitle)); Raise(nameof(PageSubtitle)); } }
        }
        public bool IsOverview { get => _page == "overview"; set { if (value) Page = "overview"; } }
        public bool IsPerformance { get => _page == "performance"; set { if (value) Page = "performance"; } }
        public bool IsButtons { get => _page == "buttons"; set { if (value) Page = "buttons"; } }
        public bool IsAdvanced { get => _page == "advanced"; set { if (value) Page = "advanced"; } }
        public bool IsSettings { get => _page == "settings"; set { if (value) Page = "settings"; } }
        public string PageTitle => _page == "performance" ? "Performance" : _page == "buttons" ? "Buttons" : _page == "advanced" ? "Advanced" : _page == "settings" ? "Settings" : "Overview";
        public string PageSubtitle =>
            _page == "performance" ? "DPI stages, polling rate and lift-off distance — saved straight to the mouse's onboard memory." :
            _page == "buttons" ? "Remap the six buttons. Changes are written to the mouse and work on any PC." :
            _page == "advanced" ? "Sensor and switch tuning. Every change is read back from the mouse to confirm it stuck." :
            _page == "settings" ? "How Better Redragon behaves on this PC." :
            "Live status read directly from your mouse over native HID.";

        public ICommand SetActiveStageCommand { get; }
        public ICommand PresetCommand { get; }
        public ICommand NudgeCommand { get; }
        public ICommand RefreshCommand { get; }
        public ICommand OpenUrlCommand { get; }
        public ICommand NavCommand { get; }

        // ------------------------------------------------------------------ status
        public LinkStatus Status => _snap?.Status ?? LinkStatus.Searching;
        public bool IsOnline => Status == LinkStatus.Online;
        public bool HasState => _snap?.State != null;
        public bool CanEdit => IsOnline && HasState;
        public bool ShowNoDevice => !IsOnline;
        public string NoDeviceTitle =>
            Status == LinkStatus.Asleep ? "Your mouse is asleep" :
            Status == LinkStatus.Searching ? "Looking for your mouse…" : "Connect your K1ng M916 Pro 4K";
        public string NoDeviceHint =>
            Status == LinkStatus.Asleep ? "The receiver is connected. Move the mouse or click a button to wake it — values below are the last ones read." :
            "Plug in the USB-C cable or the 2.4 GHz receiver. It shows up here on its own.";
        public string StatusText =>
            Status == LinkStatus.Online ? "Connected" : Status == LinkStatus.Asleep ? "Asleep" : Status == LinkStatus.Disconnected ? "Not connected" : "Searching…";
        public string StatusColor => ThemeManager.IsDark
            ? (Status == LinkStatus.Online ? "#5EE38A" : Status == LinkStatus.Asleep ? "#FCE100" : "#FF99A4")
            : (Status == LinkStatus.Online ? "#0F7B3F" : Status == LinkStatus.Asleep ? "#9D5D00" : "#C42B1C");
        public string Message => _snap?.Message;
        private ConnectionKind? Conn => _snap?.Connection ?? _snap?.State?.Connection;
        public bool HasConnection => Conn.HasValue;
        public bool IsWireless => Conn == ConnectionKind.Wireless;
        public string ConnectionText => !HasConnection ? "—" : IsWireless ? "2.4 GHz receiver" : "USB cable";
        public string ConnectionShort => !HasConnection ? "—" : IsWireless ? "2.4 GHz" : "Wired";
        public string ConnectionGlyph => !HasConnection ? "" : IsWireless ? "" : "";
        public string VidPid => !HasConnection ? "—" : $"0x3554 / 0x{(IsWireless ? M916Device.WirelessPid : M916Device.WiredPid):X4}";
        public string LastSeenText
        {
            get
            {
                DateTime t = _snap != null && _snap.LastSeen != default ? _snap.LastSeen
                    : _settings.LastBatteryTicks > 0 ? new DateTime(_settings.LastBatteryTicks) : default;
                if (t == default) return "—";
                var ago = DateTime.Now - t;
                if (ago.TotalSeconds < 15) return "just now";
                if (ago.TotalMinutes < 1) return $"{(int)ago.TotalSeconds}s ago";
                if (ago.TotalHours < 1) return $"{(int)ago.TotalMinutes} min ago";
                if (ago.TotalDays < 1) return t.ToString("HH:mm");
                return t.ToString("dd MMM HH:mm");
            }
        }

        /// <summary>Live value, or the last value seen (persisted) while the mouse sleeps.</summary>
        public int? BatteryPercent => _snap?.State?.BatteryPercent ?? (_settings.LastBattery >= 0 ? _settings.LastBattery : (int?)null);
        public bool BatteryIsLive => IsOnline && _snap?.State?.BatteryPercent != null;
        public string BatteryText => BatteryPercent.HasValue ? BatteryPercent + "%" : "—";
        public double BatteryFraction => (BatteryPercent ?? 0) / 100.0;
        public bool Charging => IsOnline && _snap?.State?.Charging == true;
        public string BatteryStateText => !BatteryPercent.HasValue ? "Unknown" : !BatteryIsLive ? "Last known" : Charging ? "Charging" : IsWireless ? "On battery" : "Discharging";
        public string BatteryColor
        {
            get
            {
                if (ThemeManager.IsDark) { var c = TrayIcon.LevelColor(BatteryPercent, Charging); return $"#{c.R:X2}{c.G:X2}{c.B:X2}"; }
                int? p = BatteryPercent;
                return Charging ? "#0F7B3F" : !p.HasValue ? "#8A8A8A" : p <= 15 ? "#C42B1C" : p <= 30 ? "#9D5D00" : "#0F7B3F";
            }
        }

        public int Dpi => _snap?.State?.Dpi ?? 0;
        public string DpiText => HasState ? Dpi.ToString("N0") : "—";
        public string PollingText => HasState ? (_snap.State.PollingHz).ToString("N0") + " Hz" : "—";
        public string MaxPollingText => HasState ? "up to " + _snap.State.MaxPollingHz.ToString("N0") + " Hz on this link" : "";
        public string LiftOffText => _snap?.State?.LiftOff ?? "—";
        public string FirmwareText => !HasState ? "—" : (_snap.State.MouseFirmware ?? "unavailable") + (IsWireless && _snap.State.DongleFirmware != null ? " · receiver " + _snap.State.DongleFirmware : "");
        public string StageSummary => HasState ? $"Stage {_snap.State.ActiveStage + 1} of {_snap.State.StageCount}" : "";
        public string DebounceText => HasState && _snap.State.DebounceMs.HasValue ? _snap.State.DebounceMs + " ms" : "—";
        public string SleepText => SleepOptions.FirstOrDefault(o => Equals(o.Value, SleepUnits))?.Label ?? "—";

        // ------------------------------------------------------------------ performance
        public ObservableCollection<StageVm> Stages { get; } = new ObservableCollection<StageVm>();
        public List<Option> StageCountOptions { get; }
        public List<Option> PollingOptions { get; }
        public List<Option> LiftOffOptions { get; }
        public List<Option> SleepOptions { get; }
        public List<Option> ThresholdOptions { get; }
        public List<Option> IntervalOptions { get; }
        public List<string> ActionOptions { get; }
        public ObservableCollection<ButtonRowVm> Buttons { get; } = new ObservableCollection<ButtonRowVm>();

        private int _stageCount = 1;
        public int StageCount
        {
            get => _stageCount;
            set
            {
                if (!Set(ref _stageCount, value)) return;
                UpdateStageFlags();
                if (_syncing) return;
                int v = value;
                Write(d => d.SetStageCount(v), s => { s.StageCount = v; if (s.ActiveStage >= v) s.ActiveStage = v - 1; }, $"{v} DPI stage{(v == 1 ? "" : "s")} enabled");
            }
        }

        private int _selectedStage;
        public int SelectedStage
        {
            get => _selectedStage;
            set
            {
                if (value < 0) return;
                if (_dpiTimer.IsEnabled) { _dpiTimer.Stop(); CommitStageDpi(); }
                if (Set(ref _selectedStage, value))
                {
                    _editDpi = Stages[value].Dpi;
                    Raise(nameof(EditDpi)); Raise(nameof(EditDpiText)); Raise(nameof(SelectedIsActive)); Raise(nameof(SelectedStageLabel));
                }
            }
        }
        public string SelectedStageLabel => $"Stage {_selectedStage + 1}";
        public bool SelectedIsActive => HasState && _snap.State.ActiveStage == _selectedStage;

        private double _editDpi = 800;
        public double EditDpi
        {
            get => _editDpi;
            set
            {
                double v = Math.Round(Math.Max(M916Device.MinDpi, Math.Min(M916Device.MaxDpi, value)) / 50.0) * 50;
                if (!Set(ref _editDpi, v)) return;
                Raise(nameof(EditDpiText));
                if (_syncing) return;
                Stages[_selectedStage].Dpi = (int)v;
                _dpiTimer.Stop(); _dpiTimer.Start();
            }
        }
        public string EditDpiText
        {
            get => ((int)_editDpi).ToString();
            set { if (int.TryParse(new string((value ?? "").Where(char.IsDigit).ToArray()), out var v)) EditDpi = v; else Raise(); }
        }

        private void CommitStageDpi()
        {
            int stage = _selectedStage, dpi = (int)_editDpi;
            if (!HasState || _snap.State.Stages[stage] == dpi) return;
            Write(d => d.SetStageDpi(stage, dpi), s => s.Stages[stage] = dpi, $"Stage {stage + 1} set to {dpi:N0} DPI");
        }

        private void SetActiveStage()
        {
            int stage = _selectedStage;
            if (stage >= _stageCount) { Toast?.Invoke($"Stage {stage + 1} is disabled — raise the stage count first.", true); return; }
            Write(d => d.SetActiveStage(stage), s => s.ActiveStage = stage, $"Stage {stage + 1} is now active");
        }

        private int _pollingHz;
        public int PollingHz
        {
            get => _pollingHz;
            set
            {
                if (!Set(ref _pollingHz, value) || _syncing || value == 0) return;
                int v = value;
                Write(d => d.SetPollingRate(v), s => s.PollingHz = v, $"Polling rate set to {v:N0} Hz");
            }
        }

        private string _liftOff;
        public string LiftOff
        {
            get => _liftOff;
            set
            {
                if (!Set(ref _liftOff, value) || _syncing || value == null) return;
                string v = value;
                Write(d => d.SetLiftOff(v), s => s.LiftOff = v, $"Lift-off distance set to {v}");
            }
        }

        // ------------------------------------------------------------------ advanced
        private double _debounce;
        public double Debounce
        {
            get => _debounce;
            set { if (Set(ref _debounce, Math.Round(value))) { Raise(nameof(DebounceLabel)); if (!_syncing) { _debounceTimer.Stop(); _debounceTimer.Start(); } } }
        }
        public string DebounceLabel => $"{(int)_debounce} ms";
        private void CommitDebounce()
        {
            int v = (int)_debounce;
            Write(d => d.SetDebounce(v), s => s.DebounceMs = v, $"Debounce set to {v} ms");
        }

        private bool _motionSync, _angleSnap, _ripple, _perf;
        public bool MotionSync { get => _motionSync; set { if (Set(ref _motionSync, value) && !_syncing) { var v = value; Write(d => d.SetMotionSync(v), s => s.MotionSync = v, $"Motion Sync {(v ? "on" : "off")}"); } } }
        public bool AngleSnapping { get => _angleSnap; set { if (Set(ref _angleSnap, value) && !_syncing) { var v = value; Write(d => d.SetAngleSnapping(v), s => s.AngleSnapping = v, $"Angle snapping {(v ? "on" : "off")}"); } } }
        public bool RippleControl { get => _ripple; set { if (Set(ref _ripple, value) && !_syncing) { var v = value; Write(d => d.SetRippleControl(v), s => s.RippleControl = v, $"Ripple control {(v ? "on" : "off")}"); } } }
        public bool PerformanceMode { get => _perf; set { if (Set(ref _perf, value) && !_syncing) { var v = value; Write(d => d.SetPerformanceMode(v), s => s.PerformanceMode = v, $"High-performance mode {(v ? "on" : "off")}"); } } }

        private int _sleepUnits;
        public int SleepUnits
        {
            get => _sleepUnits;
            set
            {
                if (!Set(ref _sleepUnits, value) || _syncing || value == 0) return;
                int v = value; string label = SleepOptions.FirstOrDefault(o => Equals(o.Value, v))?.Label;
                Write(d => d.SetSleepTimeout(v), s => s.SleepUnits = v, $"Sleep after {label} idle");
            }
        }

        private void OnButtonChanged(ButtonRowVm row, string action)
        {
            if (_syncing) return;
            int i = row.Index;
            Write(d => d.SetButton(i, action), s => s.Buttons[i] = action, $"{row.Name} → {action}");
        }

        // ------------------------------------------------------------------ app settings
        public bool StartWithWindows
        {
            get { try { return AppSettings.StartWithWindows; } catch { return false; } }
            set { try { AppSettings.StartWithWindows = value; } catch (Exception ex) { Toast?.Invoke(ex.Message, true); } Raise(); }
        }
        public bool LowBatteryAlert { get => _settings.LowBatteryAlert; set { _settings.LowBatteryAlert = value; _settings.Save(); Raise(); } }
        public int LowBatteryThreshold { get => _settings.LowBatteryThreshold; set { _settings.LowBatteryThreshold = value; _settings.Save(); Raise(); } }
        public bool ChargedAlert { get => _settings.ChargedAlert; set { _settings.ChargedAlert = value; _settings.Save(); Raise(); } }
        public bool TrayShowsPercent { get => _settings.TrayShowsPercent; set { _settings.TrayShowsPercent = value; _settings.Save(); Raise(); TrayStyleChanged?.Invoke(); } }
        public int BackgroundInterval
        {
            get => _settings.BackgroundIntervalSeconds;
            set { _settings.BackgroundIntervalSeconds = value; _svc.BackgroundIntervalSeconds = value; _settings.Save(); Raise(); }
        }
        public event Action TrayStyleChanged;

        public List<Option> ThemeOptions { get; } = new List<Option>
        {
            new Option { Value = "System", Label = "System" },
            new Option { Value = "Light", Label = "Light" },
            new Option { Value = "Dark", Label = "Dark" },
        };
        public string Theme
        {
            get => ThemeManager.Mode.ToString();
            set
            {
                var mode = ThemeManager.Parse(value);
                _settings.Theme = mode.ToString(); _settings.Save();
                ThemeManager.Apply(mode);
                Raise();
            }
        }
        /// <summary>Theme switched (by the user or by Windows): re-evaluate the colours computed in code.</summary>
        public void OnThemeChanged() { Raise(nameof(StatusColor)); Raise(nameof(BatteryColor)); Raise(nameof(HeaderHintColor)); Raise(nameof(Theme)); }

        public string DonateUrl => "https://www.paypal.com/donate/?hosted_button_id=7V8NP5HAPYMB6";
        public string Version => "v" + typeof(MainViewModel).Assembly.GetName().Version.ToString(3);

        // ------------------------------------------------------------------ sync
        public void Apply(Snapshot snap)
        {
            _snap = snap;
            var st = snap?.State;
            _syncing = true;
            try
            {
                if (st != null)
                {
                    _stageCount = st.StageCount;
                    for (int i = 0; i < Stages.Count; i++)
                    {
                        if (!(_dpiTimer.IsEnabled && i == _selectedStage)) Stages[i].Dpi = st.Stages[i];
                        Stages[i].IsActive = i == st.ActiveStage;
                    }
                    UpdateStageFlags();
                    if (!_dpiTimer.IsEnabled) _editDpi = st.Stages[_selectedStage];
                    _pollingHz = st.PollingHz;
                    foreach (var o in PollingOptions) o.IsEnabled = (int)o.Value <= st.MaxPollingHz;
                    _liftOff = st.LiftOff;
                    if (!_debounceTimer.IsEnabled) _debounce = st.DebounceMs ?? 0;
                    _motionSync = st.MotionSync; _angleSnap = st.AngleSnapping; _ripple = st.RippleControl; _perf = st.PerformanceMode;
                    _sleepUnits = st.SleepUnits ?? 0;
                    foreach (var b in Buttons) { b.Syncing = true; b.Action = st.Buttons[b.Index]; b.Syncing = false; }
                }
                RaiseAll();
            }
            finally { _syncing = false; }
        }

        private void UpdateStageFlags()
        {
            foreach (var s in Stages) s.IsEnabled = s.Index < _stageCount;
        }

        private int _pendingWrites;
        public bool IsSaving => _pendingWrites > 0;

        private async void Write(Action<M916Device> op, Action<MouseState> apply, string ok)
        {
            _pendingWrites++; RaiseHeader();
            string err;
            try { err = await _svc.Apply(op, apply); }
            finally { _pendingWrites--; RaiseHeader(); }
            Toast?.Invoke(err == null ? ok : "Couldn't save that. " + err, err != null);
        }

        private void RaiseHeader() { Raise(nameof(IsSaving)); Raise(nameof(HeaderHint)); Raise(nameof(ShowHeaderHint)); }

        /// <summary>One calm line in the page header: what's happening right now, only when it matters.</summary>
        public string HeaderHint =>
            IsSaving ? "Saving to the mouse…" :
            Status == LinkStatus.Asleep ? "Mouse is asleep. Move it to wake it" :
            Status == LinkStatus.Disconnected ? "Plug in the cable or the 2.4 GHz receiver" :
            Status == LinkStatus.Searching ? "Looking for your mouse…" : null;
        public bool ShowHeaderHint => HeaderHint != null;
        public string HeaderHintColor => IsSaving ? (ThemeManager.IsDark ? "#9DFFFFFF" : "#8A000000") : StatusColor;
        public string MaxPollingShort => HasState ? "max " + _snap.State.MaxPollingHz.ToString("N0") + " Hz" : "";
        public string MouseFirmwareText => HasState ? (_snap.State.MouseFirmware ?? "—") : "—";
        public string ReceiverFirmwareText => HasState && IsWireless ? (_snap.State.DongleFirmware ?? "—") : "—";
    }
}
