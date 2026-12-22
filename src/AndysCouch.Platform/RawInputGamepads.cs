using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AndysCouch.Core;

namespace AndysCouch.Platform;

/// <summary>
/// Reads non-Xbox controllers (PlayStation, Switch Pro, 8BitDo, generic pads), over Bluetooth or USB,
/// through Windows Raw Input. It keeps working while another app is in front, which the newer
/// Windows.Gaming.Input API doesn't. Xbox controllers are skipped here because XInput already reads them.
/// Call <see cref="Register"/> once with the window handle and pass WM_INPUT / WM_INPUT_DEVICE_CHANGE to <see cref="Handle"/>.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class RawInputGamepads : IDisposable
{
    public const int WM_INPUT = 0x00FF;
    public const int WM_INPUT_DEVICE_CHANGE = 0x00FE;

    const uint RIDEV_INPUTSINK = 0x00000100, RIDEV_DEVNOTIFY = 0x00002000;
    const uint RID_INPUT = 0x10000003;
    const uint RIDI_PREPARSEDDATA = 0x20000005, RIDI_DEVICENAME = 0x20000007, RIDI_DEVICEINFO = 0x2000000b;
    const uint RIM_TYPEHID = 2;
    const int GIDC_ARRIVAL = 1, GIDC_REMOVAL = 2;
    const int HIDP_STATUS_SUCCESS = 0x00110000;
    const int HidP_Input = 0;

    readonly object _lock = new();
    readonly Dictionary<IntPtr, Device> _devices = new();
    IntPtr _buffer = IntPtr.Zero;
    int _bufferSize;
    // Reused for every report: a controller can send a thousand a second.
    byte[] _report = [];
    readonly ushort[] _usages = new ushort[64];
    readonly List<int> _buttons = new();

    sealed class Device
    {
        public bool Ignore;
        public ushort Vendor, Product;
        public IntPtr Preparsed;
        public PadState State;
        public HatInfo? Hat;
        public AxisInfo? X, Y;
    }

    sealed record HatInfo(int Min, int Max);
    sealed record AxisInfo(int Min, int Max, int BitSize);

    /// <summary>Starts listening for gamepads and joysticks. Returns false if Windows refused.</summary>
    public bool Register(IntPtr hwnd)
    {
        var devices = new[]
        {
            new RAWINPUTDEVICE { usUsagePage = 0x01, usUsage = 0x05, dwFlags = RIDEV_INPUTSINK | RIDEV_DEVNOTIFY, hwndTarget = hwnd }, // gamepad
            new RAWINPUTDEVICE { usUsagePage = 0x01, usUsage = 0x04, dwFlags = RIDEV_INPUTSINK | RIDEV_DEVNOTIFY, hwndTarget = hwnd }, // joystick
        };
        return RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
    }

    /// <summary>All non-Xbox controllers combined.</summary>
    public PadState Current
    {
        get
        {
            lock (_lock)
            {
                var s = new PadState();
                foreach (var d in _devices.Values) s = s.Or(d.State);
                return s;
            }
        }
    }

    /// <summary>Whether any controller this class reads is plugged in. Windows announces them all after <see cref="Register"/>.</summary>
    public bool AnyConnected
    {
        get
        {
            lock (_lock)
            {
                foreach (var d in _devices.Values)
                    if (!d.Ignore) return true;
                return false;
            }
        }
    }

    /// <summary>Feed window messages here. Never marks them handled, so Windows still does its own cleanup.</summary>
    public void Handle(int msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (msg == WM_INPUT) OnInput(lParam);
            else if (msg == WM_INPUT_DEVICE_CHANGE && wParam.ToInt32() == GIDC_ARRIVAL) GetDevice(lParam);
            else if (msg == WM_INPUT_DEVICE_CHANGE && wParam.ToInt32() == GIDC_REMOVAL) Remove(lParam);
        }
        catch (Exception) { /* a bad report must never take the couch down */ }
    }

    void OnInput(IntPtr hRawInput)
    {
        uint headerSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
        uint size = 0;
        GetRawInputData(hRawInput, RID_INPUT, IntPtr.Zero, ref size, headerSize);
        if (size == 0) return;
        EnsureBuffer((int)size);
        if (GetRawInputData(hRawInput, RID_INPUT, _buffer, ref size, headerSize) == unchecked((uint)-1)) return;

        var header = Marshal.PtrToStructure<RAWINPUTHEADER>(_buffer);
        if (header.dwType != RIM_TYPEHID) return;

        var device = GetDevice(header.hDevice);
        if (device.Ignore) return;

        int sizeHid = Marshal.ReadInt32(_buffer, (int)headerSize);
        int count = Marshal.ReadInt32(_buffer, (int)headerSize + 4);
        if (sizeHid <= 0 || count <= 0) return;

        if (_report.Length != sizeHid) _report = new byte[sizeHid];
        var report = _report;
        int dataStart = (int)headerSize + 8;
        PadState? latest = null;
        for (int i = 0; i < count; i++)
        {
            Marshal.Copy(_buffer + dataStart + i * sizeHid, report, 0, sizeHid);
            var parsed = HidPadParser.IsKnown(device.Vendor, device.Product)
                ? HidPadParser.Parse(device.Vendor, device.Product, report)
                : ParseGeneric(device, report);
            if (parsed is not null) latest = parsed;
        }
        if (latest is not null)
            lock (_lock) device.State = latest.Value;
    }

    Device GetDevice(IntPtr handle)
    {
        lock (_lock)
            if (_devices.TryGetValue(handle, out var known)) return known;

        var d = new Device();
        var name = GetDeviceName(handle) ?? "";
        // "IG_" marks the HID side of an XInput (Xbox-style) controller: XInput already reads it.
        if (name.Contains("IG_", StringComparison.OrdinalIgnoreCase)) d.Ignore = true;

        var info = GetVendorProduct(handle);
        if (info is null) d.Ignore = true;
        else
        {
            (d.Vendor, d.Product) = info.Value;
            if (d.Vendor == HidPadParser.MicrosoftVendor) d.Ignore = true;
        }

        if (!d.Ignore && !HidPadParser.IsKnown(d.Vendor, d.Product))
        {
            d.Preparsed = GetPreparsedData(handle);
            if (d.Preparsed == IntPtr.Zero) d.Ignore = true;
            else ReadCaps(d);
        }

        lock (_lock) _devices[handle] = d;
        return d;
    }

    void Remove(IntPtr handle)
    {
        lock (_lock)
        {
            if (!_devices.Remove(handle, out var d)) return;
            if (d.Preparsed != IntPtr.Zero) Marshal.FreeHGlobal(d.Preparsed);
        }
    }

    // ---------------------------------------------------------------- generic HID gamepads

    PadState? ParseGeneric(Device d, byte[] report)
    {
        uint length = (uint)_usages.Length;
        _buttons.Clear();
        if (HidP_GetUsages(HidP_Input, 0x09, 0, _usages, ref length, d.Preparsed, report, (uint)report.Length) == HIDP_STATUS_SUCCESS)
            for (int i = 0; i < length; i++) _buttons.Add(_usages[i]);
        else
            return null; // not an input report for this collection

        int? hat = null;
        if (d.Hat is not null && HidP_GetUsageValue(HidP_Input, 0x01, 0, 0x39, out var hv, d.Preparsed, report, (uint)report.Length) == HIDP_STATUS_SUCCESS)
        {
            int v = (int)hv - d.Hat.Min;
            if (v >= 0 && v <= 7 && (int)hv <= d.Hat.Max) hat = v;
        }

        return HidPadParser.FromGeneric(_buttons, hat, Axis(d, d.X, 0x30, report), Axis(d, d.Y, 0x31, report));
    }

    static double? Axis(Device d, AxisInfo? a, ushort usage, byte[] report)
    {
        if (a is null || a.Max <= a.Min) return null;
        if (HidP_GetUsageValue(HidP_Input, 0x01, 0, usage, out var raw, d.Preparsed, report, (uint)report.Length) != HIDP_STATUS_SUCCESS)
            return null;
        long v = raw;
        if (a.Min < 0 && a.BitSize is > 0 and < 32 && (v & (1L << (a.BitSize - 1))) != 0)
            v -= 1L << a.BitSize; // sign-extend
        return (v - a.Min) / (double)(a.Max - a.Min) * 2 - 1;
    }

    static void ReadCaps(Device d)
    {
        if (HidP_GetCaps(d.Preparsed, out var caps) != HIDP_STATUS_SUCCESS || caps.NumberInputValueCaps == 0) return;
        const int capSize = 72; // sizeof(HIDP_VALUE_CAPS)
        ushort n = caps.NumberInputValueCaps;
        var buf = Marshal.AllocHGlobal(capSize * n);
        try
        {
            if (HidP_GetValueCaps(HidP_Input, buf, ref n, d.Preparsed) != HIDP_STATUS_SUCCESS) return;
            for (int i = 0; i < n; i++)
            {
                var p = buf + i * capSize;
                ushort page = (ushort)Marshal.ReadInt16(p, 0);
                bool isRange = Marshal.ReadByte(p, 12) != 0;
                ushort bitSize = (ushort)Marshal.ReadInt16(p, 18);
                int min = Marshal.ReadInt32(p, 40), max = Marshal.ReadInt32(p, 44);
                ushort usageMin = (ushort)Marshal.ReadInt16(p, 56);
                ushort usageMax = isRange ? (ushort)Marshal.ReadInt16(p, 58) : usageMin;
                if (page != 0x01) continue;
                // Some devices declare an unsigned maximum that overflows to a negative number.
                if (max < min && bitSize is > 0 and < 32) max = (int)((1L << bitSize) - 1);

                bool Has(ushort u) => u >= usageMin && u <= usageMax;
                if (Has(0x39)) d.Hat = new HatInfo(min, max);
                if (Has(0x30)) d.X = new AxisInfo(min, max, bitSize);
                if (Has(0x31)) d.Y = new AxisInfo(min, max, bitSize);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    // ---------------------------------------------------------------- device info

    static string? GetDeviceName(IntPtr handle)
    {
        uint chars = 0;
        GetRawInputDeviceInfo(handle, RIDI_DEVICENAME, IntPtr.Zero, ref chars);
        if (chars == 0) return null;
        var buf = Marshal.AllocHGlobal((int)chars * 2);
        try
        {
            return GetRawInputDeviceInfo(handle, RIDI_DEVICENAME, buf, ref chars) == unchecked((uint)-1)
                ? null : Marshal.PtrToStringUni(buf);
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    static (ushort vendor, ushort product)? GetVendorProduct(IntPtr handle)
    {
        const int size = 32; // sizeof(RID_DEVICE_INFO)
        uint cb = size;
        var buf = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.WriteInt32(buf, 0, size);
            if (GetRawInputDeviceInfo(handle, RIDI_DEVICEINFO, buf, ref cb) == unchecked((uint)-1)) return null;
            if ((uint)Marshal.ReadInt32(buf, 4) != RIM_TYPEHID) return null;
            return ((ushort)Marshal.ReadInt32(buf, 8), (ushort)Marshal.ReadInt32(buf, 12));
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    static IntPtr GetPreparsedData(IntPtr handle)
    {
        uint size = 0;
        GetRawInputDeviceInfo(handle, RIDI_PREPARSEDDATA, IntPtr.Zero, ref size);
        if (size == 0) return IntPtr.Zero;
        var buf = Marshal.AllocHGlobal((int)size);
        if (GetRawInputDeviceInfo(handle, RIDI_PREPARSEDDATA, buf, ref size) == unchecked((uint)-1))
        {
            Marshal.FreeHGlobal(buf);
            return IntPtr.Zero;
        }
        return buf;
    }

    void EnsureBuffer(int size)
    {
        if (size <= _bufferSize) return;
        if (_buffer != IntPtr.Zero) Marshal.FreeHGlobal(_buffer);
        _bufferSize = Math.Max(size, 1024);
        _buffer = Marshal.AllocHGlobal(_bufferSize);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var d in _devices.Values)
                if (d.Preparsed != IntPtr.Zero) Marshal.FreeHGlobal(d.Preparsed);
            _devices.Clear();
        }
        if (_buffer != IntPtr.Zero) Marshal.FreeHGlobal(_buffer);
        _buffer = IntPtr.Zero;
        _bufferSize = 0;
    }

    // ---------------------------------------------------------------- Win32

    [StructLayout(LayoutKind.Sequential)]
    struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public uint dwFlags;
        public IntPtr hwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RAWINPUTHEADER
    {
        public uint dwType;
        public uint dwSize;
        public IntPtr hDevice;
        public IntPtr wParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct HIDP_CAPS
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices;
        public ushort NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);

    [DllImport("user32.dll")]
    static extern uint GetRawInputData(IntPtr hRawInput, uint command, IntPtr data, ref uint size, uint headerSize);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, IntPtr data, ref uint size);

    [DllImport("hid.dll")]
    static extern int HidP_GetCaps(IntPtr preparsed, out HIDP_CAPS caps);

    [DllImport("hid.dll")]
    static extern int HidP_GetValueCaps(int reportType, IntPtr valueCaps, ref ushort length, IntPtr preparsed);

    [DllImport("hid.dll")]
    static extern int HidP_GetUsages(int reportType, ushort usagePage, ushort linkCollection,
        [Out] ushort[] usageList, ref uint usageLength, IntPtr preparsed, byte[] report, uint reportLength);

    [DllImport("hid.dll")]
    static extern int HidP_GetUsageValue(int reportType, ushort usagePage, ushort linkCollection, ushort usage,
        out uint value, IntPtr preparsed, byte[] report, uint reportLength);
}
