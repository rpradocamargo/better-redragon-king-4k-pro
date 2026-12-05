using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterRedragonKing4KPro.Hid;
using ConnectionKind = BetterRedragonKing4KPro.Hid.ConnectionKind;

namespace BetterRedragonKing4KPro.Core
{
    public enum LinkStatus { Searching, Disconnected, Asleep, Online }

    /// <summary>Immutable view of the mouse handed to the UI.</summary>
    public sealed class Snapshot
    {
        public LinkStatus Status;
        public ConnectionKind? Connection; // known as soon as the receiver/cable answers, even if the mouse sleeps
        public MouseState State;      // last known values (may be stale while asleep)
        public string Message;
        public DateTime LastSeen;
    }

    /// <summary>
    /// Owns the HID connection on one dedicated worker thread so every exchange is serialized,
    /// polls the battery in the background and applies setting changes.
    /// </summary>
    public sealed class DeviceService : IDisposable
    {
        private readonly BlockingCollection<Action> _queue = new BlockingCollection<Action>();
        private readonly Thread _worker;
        private readonly Timer _timer;
        private M916Device _device;
        private MouseState _state;
        private LinkStatus _status = LinkStatus.Searching;
        private string _message = "Looking for the mouse…";
        private DateTime _lastSeen;
        private bool _needFullRead = true;
        private volatile bool _fastPolling;
        private int _pollPending;

        public event Action<Snapshot> Changed;
        public Snapshot Current { get; private set; } = new Snapshot { Status = LinkStatus.Searching, Message = "Looking for the mouse…" };
        public int BackgroundIntervalSeconds { get; set; } = 60;

        public DeviceService()
        {
            _worker = new Thread(Loop) { IsBackground = true, Name = "M916 HID" };
            _worker.Start();
            _timer = new Timer(_ => RequestPoll(), null, 0, Timeout.Infinite);
        }

        /// <summary>Window visible → refresh more often.</summary>
        public bool FastPolling
        {
            get => _fastPolling;
            set { _fastPolling = value; if (value) RequestPoll(full: true); }
        }

        public void RequestPoll(bool full = false)
        {
            if (full) _queue.Add(() => _needFullRead = true);
            if (Interlocked.Exchange(ref _pollPending, 1) == 1) return;
            _queue.Add(() => { Interlocked.Exchange(ref _pollPending, 0); Poll(); });
        }

        /// <summary>Hardware changed (WM_DEVICECHANGE): re-evaluate which interface to use.</summary>
        public void OnDevicesChanged()
        {
            _queue.Add(() =>
            {
                var ifaces = SafeFind();
                if (_device != null)
                {
                    var preferred = ifaces.FirstOrDefault();
                    if (preferred == null || preferred.Path != _device.Path) DropDevice();
                }
                _needFullRead = true;
                Poll();
            });
        }

        /// <summary>Runs a write on the worker thread. Returns null on success or an error message.</summary>
        public Task<string> Apply(Action<M916Device> op, Action<MouseState> onSuccess)
        {
            var tcs = new TaskCompletionSource<string>();
            _queue.Add(() =>
            {
                try
                {
                    if (_device == null) Connect();
                    if (_device == null) { tcs.SetResult("The mouse is not connected."); return; }
                    op(_device);
                    if (_state != null) { _state = Clone(_state); onSuccess?.Invoke(_state); }
                    _status = LinkStatus.Online; _lastSeen = DateTime.Now; _message = null;
                    Publish();
                    tcs.SetResult(null);
                }
                catch (Exception ex)
                {
                    Trace.WriteLine("[M916] write failed: " + ex);
                    HandleError(ex);
                    tcs.SetResult(ex.Message);
                    _needFullRead = true;
                    TryFullRead();
                }
            });
            return tcs.Task;
        }

        // ------------------------------------------------------------------ worker

        private void Loop()
        {
            foreach (var work in _queue.GetConsumingEnumerable())
            {
                try { work(); }
                catch (Exception ex) { Trace.WriteLine("[M916] worker: " + ex); }
            }
        }

        private void Poll()
        {
            try
            {
                if (_device == null) Connect();
                if (_device != null)
                {
                    if (_needFullRead || _status != LinkStatus.Online) TryFullRead();
                    else
                    {
                        var (pct, chg) = _device.ReadBattery();
                        _state = Clone(_state);
                        _state.BatteryPercent = pct ?? _state.BatteryPercent;
                        _state.Charging = chg;
                        _status = LinkStatus.Online; _lastSeen = DateTime.Now; _message = null;
                        Publish();
                    }
                }
            }
            catch (Exception ex) { HandleError(ex); }
            finally { ScheduleNext(); }
        }

        private void TryFullRead()
        {
            if (_device == null) return;
            try
            {
                _state = _device.ReadState();
                _needFullRead = false;
                _status = LinkStatus.Online; _lastSeen = DateTime.Now; _message = null;
                Publish();
            }
            catch (Exception ex) { HandleError(ex); }
        }

        private void Connect()
        {
            _device = M916Device.OpenFirst(out string err);
            if (_device == null)
            {
                _status = LinkStatus.Disconnected; _message = err;
                Publish();
                return;
            }
            _needFullRead = true;
        }

        private void HandleError(Exception ex)
        {
            if (ex is MouseOfflineException)
            {
                // Receiver is there but the mouse sleeps: keep the handle, show last known values.
                _status = LinkStatus.Asleep; _message = ex.Message; _needFullRead = true;
            }
            else if (ex is InvalidOperationException || ex is ArgumentException)
            {
                // The mouse answered but refused/kept a value: the link itself is fine.
                _message = ex.Message;
            }
            else
            {
                DropDevice();
                _status = LinkStatus.Disconnected; _message = ex.Message;
            }
            Publish();
        }

        private void DropDevice()
        {
            try { _device?.Dispose(); } catch { }
            _device = null;
        }

        private void ScheduleNext()
        {
            int seconds;
            switch (_status)
            {
                case LinkStatus.Online: seconds = _fastPolling ? 10 : Math.Max(15, BackgroundIntervalSeconds); break;
                // Asking the receiver whether the mouse is awake is a local query: cheap, so notice wake-ups quickly.
                case LinkStatus.Asleep: seconds = _fastPolling ? 3 : 6; break;
                default: seconds = _fastPolling ? 3 : 10; break;
            }
            try { _timer.Change(seconds * 1000, Timeout.Infinite); } catch (ObjectDisposedException) { }
        }

        private static System.Collections.Generic.List<HidDeviceInfo> SafeFind()
        {
            try { return M916Device.FindInterfaces(); } catch { return new System.Collections.Generic.List<HidDeviceInfo>(); }
        }

        private void Publish()
        {
            var snap = new Snapshot
            {
                Status = _status, State = _state, Message = _message, LastSeen = _lastSeen,
                Connection = _device?.Connection ?? (_status == LinkStatus.Disconnected ? (ConnectionKind?)null : _state?.Connection),
            };
            Current = snap;
            Changed?.Invoke(snap);
        }

        private static MouseState Clone(MouseState s)
        {
            if (s == null) return null;
            var c = (MouseState)typeof(MouseState).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(s, null);
            c.Stages = (int[])s.Stages.Clone();
            c.Buttons = (string[])s.Buttons.Clone();
            return c;
        }

        public void Dispose()
        {
            _timer.Dispose();
            _queue.CompleteAdding();
            _worker.Join(1500);
            DropDevice();
        }
    }
}
