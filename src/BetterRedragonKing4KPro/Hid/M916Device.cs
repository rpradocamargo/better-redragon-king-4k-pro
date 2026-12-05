using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace BetterRedragonKing4KPro.Hid
{
    public enum ConnectionKind { Wired, Wireless }

    public sealed class DeviceInfo
    {
        public byte Cid, Mid, Type, DongleType;
        public int MaxPollingHz;
    }

    /// <summary>Everything we decode from the mouse in one pass.</summary>
    public sealed class MouseState
    {
        public ConnectionKind Connection;
        public bool Online;
        public int? BatteryPercent;
        public bool Charging;
        public int PollingHz;
        public int MaxPollingHz;
        public int StageCount;
        public int ActiveStage;
        public int[] Stages = new int[M916Device.MaxStages];
        public string LiftOff;
        public int? DebounceMs;
        public bool MotionSync, AngleSnapping, RippleControl, PerformanceMode;
        public int? SleepUnits; // 10-second units
        public string[] Buttons = new string[M916Device.ButtonNames.Length];
        public string MouseFirmware, DongleFirmware;
        public int? SignalBars;
        public DeviceInfo Info;
        public int Dpi => Stages[Math.Max(0, Math.Min(ActiveStage, MaxStages - 1))];
        private const int MaxStages = M916Device.MaxStages;
    }

    public sealed class MouseOfflineException : Exception
    {
        public MouseOfflineException() : base("The mouse is asleep or out of range. Move it or click a button.") { }
    }

    /// <summary>
    /// Redragon K1ng M916 Pro 4K (VID 0x3554, PID 0xF54D wired / 0xF54F 2.4 GHz dongle).
    /// It speaks the Pulsar/VGN "report 8" 16-byte protocol on collection 0xFF02:0x0002,
    /// ported from the hardware-verified OpenMouse WebHID driver.
    /// </summary>
    public sealed class M916Device : IDisposable
    {
        public const ushort VendorId = 0x3554;
        public const ushort WiredPid = 0xF54D;
        public const ushort WirelessPid = 0xF54F;
        public const int MaxStages = 8;
        public const int MinDpi = 50, MaxDpi = 26000, DpiStep = 50;
        public static readonly int[] PollingRates = { 125, 250, 500, 1000, 2000, 4000 };
        public static readonly int[] SleepOptions = { 1, 3, 6, 12, 30, 60, 180 };
        public static readonly string[] LiftOffOptions = { "Low", "Medium", "High" };
        public static readonly string[] ButtonNames = { "Left", "Right", "Middle", "Back", "Forward", "DPI" };

        public sealed class ButtonAction
        {
            public string Label; public byte Cls; public ushort Param;
            public ButtonAction(string l, byte c, ushort p) { Label = l; Cls = c; Param = p; }
        }

        public static readonly ButtonAction[] ButtonActions =
        {
            new ButtonAction("Left Click", 1, 0x0100),
            new ButtonAction("Right Click", 1, 0x0200),
            new ButtonAction("Middle Click", 1, 0x0400),
            new ButtonAction("Backward", 1, 0x0800),
            new ButtonAction("Forward", 1, 0x1000),
            new ButtonAction("DPI Loop", 2, 0x0100),
            new ButtonAction("DPI+", 2, 0x0200),
            new ButtonAction("DPI-", 2, 0x0300),
            new ButtonAction("Disable", 0, 0x0000),
        };

        private const byte ReportId = 0x08;
        private const int PacketLength = 16;
        private const int ExchangeTimeoutMs = 1200;

        private static class Cmd
        {
            public const byte EncryptionData = 0x01, DeviceOnline = 0x03, BatteryLevel = 0x04, WriteFlash = 0x07, ReadFlash = 0x08,
                ReadVersion = 0x12, DongleVersion = 0x1D, Rssi = 0x2B;
        }

        private static class Flash
        {
            public const int ReportRate = 0, StageCount = 2, CurrentStage = 4, LiftOff = 10, DpiValues = 12, KeyFunction = 96,
                Debounce = 169, MotionSync = 171, SleepTime = 173, AngleSnapping = 175, Ripple = 177, Performance = 181, PerformanceTime = 183;
        }

        private readonly HidConnection _conn;
        public ConnectionKind Connection { get; }
        public DeviceInfo Info { get; private set; }
        public string Path => _conn.Info.Path;

        private M916Device(HidConnection conn)
        {
            _conn = conn;
            Connection = conn.Info.ProductId == WirelessPid ? ConnectionKind.Wireless : ConnectionKind.Wired;
        }

        public static List<HidDeviceInfo> FindInterfaces() =>
            HidNative.Enumerate((v, p) => v == VendorId && (p == WiredPid || p == WirelessPid))
                .Where(d => d.UsagePage == 0xFF02 && d.Usage == 0x0002 && d.OutputReportLength >= PacketLength + 1)
                // Prefer the cable: when plugged in, the mouse talks over USB directly.
                .OrderBy(d => d.ProductId == WiredPid ? 0 : 1)
                .ToList();

        /// <summary>Opens the first interface that answers the identification handshake.</summary>
        public static M916Device OpenFirst(out string error)
        {
            error = "Mouse not found. Plug in the cable or the 2.4 GHz receiver.";
            foreach (var info in FindInterfaces())
            {
                HidConnection conn = null;
                try
                {
                    conn = HidConnection.Open(info);
                    var dev = new M916Device(conn);
                    dev.Identify();
                    return dev;
                }
                catch (Exception ex)
                {
                    conn?.Dispose();
                    error = ex.Message;
                    Trace.WriteLine($"[M916] {info}: {ex.Message}");
                }
            }
            return null;
        }

        public DeviceInfo Identify()
        {
            var challenge = new byte[8];
            var rnd = new Random();
            for (int i = 0; i < 4; i++) challenge[i] = (byte)rnd.Next(256);
            var r = Query(Cmd.EncryptionData, challenge);
            AssertAccepted(r, "identification");
            int type = r[11];
            int max;
            switch (type) { case 1: max = 4000; break; case 3: case 5: max = 8000; break; case 4: max = 2000; break; default: max = 1000; break; }
            // The wired path reports type 0/2 (1000 Hz); the 4K dongle reports 4000 Hz.
            if (Connection == ConnectionKind.Wired) max = Math.Min(max, 1000);
            max = Math.Min(max, 4000);
            Info = new DeviceInfo { Cid = r[9], Mid = r[10], Type = r[11], DongleType = r[12], MaxPollingHz = max };
            return Info;
        }

        // ------------------------------------------------------------------ high level

        public MouseState ReadState()
        {
            var s = new MouseState { Connection = Connection, MaxPollingHz = Info?.MaxPollingHz ?? 1000, Info = Info };
            WithDeviceControl(() =>
            {
                s.Online = true;
                var f = ReadFlash(0, Flash.PerformanceTime + 2);
                var bat = Query(Cmd.BatteryLevel);
                if (bat[1] == 0 && bat[5] <= 100) { s.BatteryPercent = bat[5]; s.Charging = bat[6] == 1; }
                s.MouseFirmware = VersionOrNull("Mouse", TryQuery(Cmd.ReadVersion));
                s.DongleFirmware = Connection == ConnectionKind.Wireless ? VersionOrNull("Receiver", TryQuery(Cmd.DongleVersion)) : null;
                var rssi = Connection == ConnectionKind.Wireless ? TryQuery(Cmd.Rssi) : null;
                if (rssi != null && rssi[1] == 0) s.SignalBars = Math.Min((int)rssi[5], 4);

                s.PollingHz = DecodePolling(f[Flash.ReportRate]);
                s.StageCount = Clamp(f[Flash.StageCount], 1, MaxStages);
                s.ActiveStage = Clamp(f[Flash.CurrentStage], 0, MaxStages - 1);
                for (int i = 0; i < MaxStages; i++)
                    s.Stages[i] = DecodeDpi(f, Flash.DpiValues + i * 4) ?? 800;
                s.LiftOff = DecodeLiftOff(f[Flash.LiftOff]);
                s.DebounceMs = f[Flash.Debounce] <= 15 ? f[Flash.Debounce] : (int?)null;
                s.MotionSync = f[Flash.MotionSync] == 1;
                s.AngleSnapping = f[Flash.AngleSnapping] == 1;
                s.RippleControl = f[Flash.Ripple] == 1;
                s.PerformanceMode = f[Flash.Performance] == 1;
                s.SleepUnits = f[Flash.SleepTime];
                for (int i = 0; i < ButtonNames.Length; i++)
                    s.Buttons[i] = DecodeButton(f, Flash.KeyFunction + i * 4);
            });
            return s;
        }

        /// <summary>Cheap periodic read: battery + charging only.</summary>
        public (int? percent, bool charging) ReadBattery()
        {
            (int?, bool) result = (null, false);
            WithDeviceControl(() =>
            {
                var bat = Query(Cmd.BatteryLevel);
                AssertAccepted(bat, "battery query");
                result = (bat[5] <= 100 ? bat[5] : (int?)null, bat[6] == 1);
            });
            return result;
        }

        public int SetPollingRate(int hz)
        {
            if (hz > (Info?.MaxPollingHz ?? 1000)) throw new InvalidOperationException($"This connection supports at most {Info?.MaxPollingHz ?? 1000} Hz.");
            byte enc = EncodePolling(hz);
            WithDeviceControl(() => WriteCheckedByte(Flash.ReportRate, enc));
            // A wireless link re-syncs after a rate change; give it a moment before confirming.
            Exception last = null;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                Thread.Sleep(attempt == 0 ? 120 : 250);
                try
                {
                    int got = 0;
                    WithDeviceControl(() => got = DecodePolling(ReadFlash(Flash.ReportRate, 2)[0]));
                    if (got == hz) return got;
                    last = new InvalidOperationException($"The mouse kept {got} Hz instead of {hz} Hz.");
                }
                catch (Exception ex) { last = ex; }
            }
            throw last ?? new InvalidOperationException("Could not confirm the polling rate.");
        }

        public int SetStageDpi(int stage, int dpi)
        {
            if (stage < 0 || stage >= MaxStages) throw new ArgumentOutOfRangeException(nameof(stage));
            var bytes = EncodeDpi(dpi);
            int addr = Flash.DpiValues + stage * 4;
            int result = 0;
            WithDeviceControl(() =>
            {
                WriteFlash(addr, bytes);
                var got = DecodeDpi(ReadFlash(addr, 4), 0);
                if (got != dpi) throw new InvalidOperationException($"The mouse kept {got?.ToString() ?? "an unknown value"} instead of {dpi} DPI.");
                result = got.Value;
            });
            return result;
        }

        public void SetStageCount(int count) => SetVerifiedByte(Flash.StageCount, (byte)Clamp(count, 1, MaxStages), "DPI stage count");
        public void SetActiveStage(int index) => SetVerifiedByte(Flash.CurrentStage, (byte)Clamp(index, 0, MaxStages - 1), "active DPI stage");

        public void SetLiftOff(string lod)
        {
            byte v = lod == "Low" ? (byte)3 : lod == "Medium" ? (byte)1 : lod == "High" ? (byte)2 : throw new ArgumentException(lod);
            SetVerifiedByte(Flash.LiftOff, v, "lift-off distance");
        }

        public void SetDebounce(int ms) => SetVerifiedByte(Flash.Debounce, (byte)Clamp(ms, 0, 15), "debounce time");
        public void SetMotionSync(bool on) => SetVerifiedByte(Flash.MotionSync, on ? (byte)1 : (byte)0, "Motion Sync");
        public void SetAngleSnapping(bool on) => SetVerifiedByte(Flash.AngleSnapping, on ? (byte)1 : (byte)0, "angle snapping");
        public void SetRippleControl(bool on) => SetVerifiedByte(Flash.Ripple, on ? (byte)1 : (byte)0, "ripple control");
        public void SetPerformanceMode(bool on) => SetVerifiedByte(Flash.Performance, on ? (byte)1 : (byte)0, "performance mode");

        public void SetSleepTimeout(int units)
        {
            if (!SleepOptions.Contains(units)) throw new ArgumentException("Unsupported sleep timeout.");
            WithDeviceControl(() =>
            {
                WriteCheckedByte(Flash.SleepTime, (byte)units);
                WriteCheckedByte(Flash.PerformanceTime, (byte)units);
                if (ReadFlash(Flash.SleepTime, 2)[0] != units) throw new InvalidOperationException("The mouse did not confirm the sleep timeout.");
            });
        }

        public void SetButton(int index, string actionLabel)
        {
            var action = ButtonActions.FirstOrDefault(a => a.Label == actionLabel) ?? throw new ArgumentException("Unknown action " + actionLabel);
            WithDeviceControl(() =>
            {
                var all = ReadFlash(Flash.KeyFunction, ButtonNames.Length * 4);
                var enc = EncodeButton(action);
                Buffer.BlockCopy(enc, 0, all, index * 4, 4);
                bool hasLeft = Enumerable.Range(0, ButtonNames.Length).Any(i => DecodeButton(all, i * 4) == "Left Click");
                if (!hasLeft) throw new InvalidOperationException("Keep at least one button as Left Click.");
                int addr = Flash.KeyFunction + index * 4;
                WriteFlash(addr, enc);
                var got = DecodeButton(ReadFlash(addr, 4), 0);
                if (got != action.Label) throw new InvalidOperationException($"The mouse kept {got} instead of {action.Label}.");
            });
        }

        // ------------------------------------------------------------------ codecs

        public static int DecodePolling(byte e) => e == 0 ? 0 : e >= 16 ? e / 16 * 2000 : 1000 / e;
        public static byte EncodePolling(int hz) =>
            !PollingRates.Contains(hz) ? throw new ArgumentException($"{hz} Hz is not supported") : hz <= 1000 ? (byte)(1000 / hz) : (byte)(hz / 2000 * 16);

        /// <summary>VGN/0x3554 flat 50-DPI-step encoding: [lo, lo, hi&lt;&lt;2|hi&lt;&lt;6, checksum].</summary>
        public static byte[] EncodeDpi(int dpi)
        {
            if (dpi < MinDpi || dpi > MaxDpi || dpi % DpiStep != 0) throw new ArgumentException($"DPI must be {MinDpi}–{MaxDpi} in {DpiStep} steps.");
            int raw = dpi / 50 - 1;
            byte lo = (byte)(raw & 0xFF);
            int hi = (raw >> 8) & 3;
            byte b2 = (byte)((hi << 2) | (hi << 6));
            return new[] { lo, lo, b2, (byte)((0x55 - lo - lo - b2) & 0xFF) };
        }

        public static int? DecodeDpi(byte[] d, int o)
        {
            if (d.Length < o + 4) return null;
            byte lo = d[o], dup = d[o + 1], b2 = d[o + 2], ck = d[o + 3];
            if (lo != dup || ((lo + dup + b2 + ck) & 0xFF) != 0x55) return null;
            return ((((b2 >> 2) & 3) << 8) + lo + 1) * 50;
        }

        public static string DecodeLiftOff(byte v) => v == 3 ? "Low" : v == 1 ? "Medium" : v == 2 ? "High" : null;

        private static byte DataChecksum(params byte[] d) { int s = 0; foreach (var b in d) s += b; return (byte)((0x55 - (s & 0xFF)) & 0xFF); }

        private static byte[] EncodeButton(ButtonAction a)
        {
            byte c = a.Cls, p1 = (byte)(a.Param >> 8), p2 = (byte)(a.Param & 0xFF);
            return new[] { c, p1, p2, DataChecksum(c, p1, p2) };
        }

        private static string DecodeButton(byte[] d, int o)
        {
            if (d.Length < o + 4) return "Custom";
            byte cls = d[o]; ushort param = (ushort)((d[o + 1] << 8) | d[o + 2]);
            return ButtonActions.FirstOrDefault(a => a.Cls == cls && a.Param == param)?.Label ?? "Custom";
        }

        private static string VersionOrNull(string label, byte[] r) => r == null || r[1] != 0 ? null : $"v{r[5]}.{r[6]:x2}";

        private static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;

        // ------------------------------------------------------------------ transport

        private void SetVerifiedByte(int addr, byte value, string what)
        {
            WithDeviceControl(() =>
            {
                WriteCheckedByte(addr, value);
                if (ReadFlash(addr, 2)[0] != value) throw new InvalidOperationException($"The mouse did not confirm the {what}.");
            });
        }

        private void WithDeviceControl(Action op)
        {
            SetDeviceOnline(true);
            try { op(); }
            finally { try { SetDeviceOnline(false); } catch { /* best effort */ } }
        }

        private void SetDeviceOnline(bool enabled)
        {
            byte[] r = null;
            for (int i = 0; i < 20; i++)
            {
                var p = new byte[PacketLength];
                p[0] = Cmd.DeviceOnline;
                p[5] = (byte)(enabled ? 1 : 0);
                r = Exchange(p);
                AssertAccepted(r, enabled ? "host-control entry" : "host-control exit");
                if (r[9] != 1) break;
                Thread.Sleep(10);
            }
            if (r == null || r[9] == 1) throw new InvalidOperationException("The receiver stayed busy.");
            if (enabled && r[5] != 1) throw new MouseOfflineException();
        }

        private byte[] ReadFlash(int address, int length)
        {
            var result = new byte[length];
            for (int off = 0; off < length; off += 10)
            {
                int count = Math.Min(10, length - off);
                var p = new byte[PacketLength];
                p[0] = Cmd.ReadFlash;
                int a = address + off;
                p[2] = (byte)(a >> 8); p[3] = (byte)(a & 0xFF); p[4] = (byte)count;
                var r = Exchange(p);
                AssertAccepted(r, "configuration read");
                Buffer.BlockCopy(r, 5, result, off, count);
            }
            return result;
        }

        private void WriteFlash(int address, byte[] data)
        {
            for (int off = 0; off < data.Length; off += 10)
            {
                int count = Math.Min(10, data.Length - off);
                var p = new byte[PacketLength];
                p[0] = Cmd.WriteFlash;
                int a = address + off;
                p[2] = (byte)(a >> 8); p[3] = (byte)(a & 0xFF); p[4] = (byte)count;
                Buffer.BlockCopy(data, off, p, 5, count);
                AssertAccepted(Exchange(p), "configuration write");
            }
        }

        private void WriteCheckedByte(int address, byte value) => WriteFlash(address, new[] { value, (byte)((0x55 - value) & 0xFF) });

        private byte[] Query(byte command, byte[] parameters = null)
        {
            parameters = parameters ?? new byte[0];
            var p = new byte[PacketLength];
            p[0] = command;
            p[4] = (byte)parameters.Length;
            Buffer.BlockCopy(parameters, 0, p, 5, parameters.Length);
            return Exchange(p);
        }

        private byte[] TryQuery(byte command) { try { return Query(command); } catch (TimeoutException) { return null; } }

        private byte[] Exchange(byte[] packet)
        {
            int sum = ReportId;
            for (int i = 0; i < PacketLength - 1; i++) sum += packet[i];
            packet[PacketLength - 1] = (byte)((0x55 - (sum & 0xFF)) & 0xFF);

            var frame = new byte[PacketLength + 1];
            frame[0] = ReportId;
            Buffer.BlockCopy(packet, 0, frame, 1, PacketLength);
            _conn.Flush();
            _conn.Write(frame);

            var sw = Stopwatch.StartNew();
            while (true)
            {
                int remaining = ExchangeTimeoutMs - (int)sw.ElapsedMilliseconds;
                if (remaining <= 0) throw new TimeoutException($"The mouse did not answer command 0x{packet[0]:X2}.");
                var buf = _conn.Read(remaining);
                if (buf == null || buf.Length < 2) continue;
                if (buf[0] != ReportId) continue;
                if (buf[1] != packet[0]) continue;
                var resp = new byte[PacketLength];
                Buffer.BlockCopy(buf, 1, resp, 0, Math.Min(PacketLength, buf.Length - 1));
                return resp;
            }
        }

        private static void AssertAccepted(byte[] r, string op)
        {
            if (r[1] != 0) throw new InvalidOperationException($"The mouse rejected the {op} (status {r[1]}).");
        }

        public void Dispose() => _conn.Dispose();
    }
}
