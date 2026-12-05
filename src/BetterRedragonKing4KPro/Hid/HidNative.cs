using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace BetterRedragonKing4KPro.Hid
{
    /// <summary>One HID top-level collection as Windows exposes it (each has its own device path).</summary>
    public sealed class HidDeviceInfo
    {
        public string Path;
        public ushort VendorId;
        public ushort ProductId;
        public ushort UsagePage;
        public ushort Usage;
        public int InputReportLength;
        public int OutputReportLength;
        public int FeatureReportLength;
        public override string ToString() => $"{VendorId:X4}:{ProductId:X4} {UsagePage:X4}:{Usage:X4} in{InputReportLength} out{OutputReportLength}";
    }

    /// <summary>Thin Win32 HID wrapper: SetupAPI enumeration + overlapped ReadFile/WriteFile.</summary>
    public static class HidNative
    {
        public static List<HidDeviceInfo> Enumerate(Func<ushort, ushort, bool> filter)
        {
            var result = new List<HidDeviceInfo>();
            HidD_GetHidGuid(out Guid hidGuid);
            IntPtr set = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (set == INVALID_HANDLE_VALUE) return result;
            try
            {
                var ifData = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                for (uint i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, i, ref ifData); i++)
                {
                    string path = GetInterfacePath(set, ref ifData);
                    if (path == null) continue;
                    var info = Describe(path, filter);
                    if (info != null) result.Add(info);
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return result;
        }

        private static string GetInterfacePath(IntPtr set, ref SP_DEVICE_INTERFACE_DATA ifData)
        {
            SetupDiGetDeviceInterfaceDetail(set, ref ifData, IntPtr.Zero, 0, out int required, IntPtr.Zero);
            if (required <= 0) return null;
            IntPtr buf = Marshal.AllocHGlobal(required);
            try
            {
                Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                if (!SetupDiGetDeviceInterfaceDetail(set, ref ifData, buf, required, out _, IntPtr.Zero)) return null;
                return Marshal.PtrToStringUni(buf + 4);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        private static HidDeviceInfo Describe(string path, Func<ushort, ushort, bool> filter)
        {
            // Access 0 lets us query attributes even for collections Windows owns exclusively (mouse/keyboard).
            using (var h = CreateFile(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) return null;
                var attrs = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                if (!HidD_GetAttributes(h, ref attrs)) return null;
                if (filter != null && !filter(attrs.VendorID, attrs.ProductID)) return null;
                if (!HidD_GetPreparsedData(h, out IntPtr pre)) return null;
                try
                {
                    if (HidP_GetCaps(pre, out HIDP_CAPS caps) != HIDP_STATUS_SUCCESS) return null;
                    return new HidDeviceInfo
                    {
                        Path = path,
                        VendorId = attrs.VendorID,
                        ProductId = attrs.ProductID,
                        UsagePage = caps.UsagePage,
                        Usage = caps.Usage,
                        InputReportLength = caps.InputReportByteLength,
                        OutputReportLength = caps.OutputReportByteLength,
                        FeatureReportLength = caps.FeatureReportByteLength,
                    };
                }
                finally { HidD_FreePreparsedData(pre); }
            }
        }

        // ---------------------------------------------------------------- P/Invoke
        internal static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);
        internal const int DIGCF_PRESENT = 0x2, DIGCF_DEVICEINTERFACE = 0x10;
        internal const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000;
        internal const uint FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, OPEN_EXISTING = 3, FILE_FLAG_OVERLAPPED = 0x40000000;
        internal const int HIDP_STATUS_SUCCESS = 0x00110000;
        internal const int ERROR_IO_PENDING = 997;

        [StructLayout(LayoutKind.Sequential)]
        internal struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID; public ushort ProductID; public ushort VersionNumber; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct HIDP_CAPS
        {
            public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
                NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices,
                NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
        }

        [DllImport("hid.dll")] internal static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("hid.dll", SetLastError = true)] internal static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);
        [DllImport("hid.dll", SetLastError = true)] internal static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
        [DllImport("hid.dll")] internal static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")] internal static extern int HidP_GetCaps(IntPtr data, out HIDP_CAPS caps);
        [DllImport("hid.dll", SetLastError = true)] internal static extern bool HidD_FlushQueue(SafeFileHandle h);
        [DllImport("hid.dll", SetLastError = true)] internal static extern bool HidD_SetNumInputBuffers(SafeFileHandle h, int n);

        [DllImport("setupapi.dll", SetLastError = true)]
        internal static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr enumerator, IntPtr parent, int flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        internal static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid g, uint index, ref SP_DEVICE_INTERFACE_DATA data);
        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        internal static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int size, out int required, IntPtr devInfo);
        [DllImport("setupapi.dll")] internal static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        internal static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern bool WriteFile(SafeFileHandle h, byte[] buf, int len, IntPtr written, ref NativeOverlapped ov);
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern bool ReadFile(SafeFileHandle h, IntPtr buf, int len, IntPtr read, ref NativeOverlapped ov);
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern bool GetOverlappedResult(SafeFileHandle h, ref NativeOverlapped ov, out int transferred, bool wait);
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern bool CancelIoEx(SafeFileHandle h, ref NativeOverlapped ov);
    }

    /// <summary>An opened HID collection used for report I/O.</summary>
    public sealed class HidConnection : IDisposable
    {
        private readonly SafeFileHandle _handle;
        private readonly ManualResetEvent _event = new ManualResetEvent(false);
        private readonly IntPtr _readBuffer;
        public HidDeviceInfo Info { get; }

        private HidConnection(HidDeviceInfo info, SafeFileHandle handle)
        {
            Info = info;
            _handle = handle;
            _readBuffer = Marshal.AllocHGlobal(Math.Max(64, info.InputReportLength));
            HidNative.HidD_SetNumInputBuffers(handle, 64);
        }

        public static HidConnection Open(HidDeviceInfo info)
        {
            var h = HidNative.CreateFile(info.Path, HidNative.GENERIC_READ | HidNative.GENERIC_WRITE,
                HidNative.FILE_SHARE_READ | HidNative.FILE_SHARE_WRITE, IntPtr.Zero, HidNative.OPEN_EXISTING, HidNative.FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not open the mouse configuration interface");
            return new HidConnection(info, h);
        }

        public void Flush() => HidNative.HidD_FlushQueue(_handle);

        /// <summary>Writes an output report; data[0] must be the report id.</summary>
        public void Write(byte[] report, int timeoutMs = 1000)
        {
            var buf = new byte[Math.Max(report.Length, Info.OutputReportLength)];
            Buffer.BlockCopy(report, 0, buf, 0, report.Length);
            _event.Reset();
            var ov = new NativeOverlapped { EventHandle = _event.SafeWaitHandle.DangerousGetHandle() };
            if (!HidNative.WriteFile(_handle, buf, buf.Length, IntPtr.Zero, ref ov))
            {
                int err = Marshal.GetLastWin32Error();
                if (err != HidNative.ERROR_IO_PENDING) throw new Win32Exception(err, "HID write failed");
                if (!_event.WaitOne(timeoutMs))
                {
                    HidNative.CancelIoEx(_handle, ref ov);
                    HidNative.GetOverlappedResult(_handle, ref ov, out _, true);
                    throw new TimeoutException("HID write timed out");
                }
            }
            if (!HidNative.GetOverlappedResult(_handle, ref ov, out _, false))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "HID write failed");
        }

        /// <summary>Reads one input report (report id at [0]); null on timeout.</summary>
        public byte[] Read(int timeoutMs)
        {
            int len = Info.InputReportLength;
            _event.Reset();
            var ov = new NativeOverlapped { EventHandle = _event.SafeWaitHandle.DangerousGetHandle() };
            if (!HidNative.ReadFile(_handle, _readBuffer, len, IntPtr.Zero, ref ov))
            {
                int err = Marshal.GetLastWin32Error();
                if (err != HidNative.ERROR_IO_PENDING) throw new Win32Exception(err, "HID read failed");
                if (!_event.WaitOne(Math.Max(1, timeoutMs)))
                {
                    HidNative.CancelIoEx(_handle, ref ov);
                    HidNative.GetOverlappedResult(_handle, ref ov, out _, true);
                    return null;
                }
            }
            if (!HidNative.GetOverlappedResult(_handle, ref ov, out int n, false))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "HID read failed");
            var data = new byte[n];
            Marshal.Copy(_readBuffer, data, 0, n);
            return data;
        }

        public void Dispose()
        {
            _handle.Dispose();
            _event.Dispose();
            Marshal.FreeHGlobal(_readBuffer);
        }
    }
}
