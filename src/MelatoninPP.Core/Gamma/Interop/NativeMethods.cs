namespace MelatoninPP.Core.Gamma.Interop;

using System.Runtime.InteropServices;
using MelatoninPP.Core.Gamma;

/// <summary>Managed mirror of Win32's GAMMARAMP: 3×256 ushorts laid out
/// inline, for the SetDeviceGammaRamp / GetDeviceGammaRamp P/Invokes.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NativeGammaRamp
{
    [MarshalAs(UnmanagedType.ByValArray, SizeConst = GammaRampSize)]
    public ushort[] Data;

    public const int GammaRampSize = 3 * 256;

    public static NativeGammaRamp FromManaged(ushort[] data)
    {
        if (data is null || data.Length != GammaRampSize)
            throw new ArgumentException($"Expected {GammaRampSize} entries.", nameof(data));
        return new NativeGammaRamp { Data = data };
    }
}

/// <summary>Raw Win32 interop for GDI monitor handle and gamma APIs.</summary>
internal static class NativeMethods
{
    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(
        IntPtr hdc, IntPtr clipRect,
        MonitorEnumProc proc, IntPtr lParam);

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);

    // Per-monitor DC creation from the device name returned by GetMonitorInfoW.
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateDCW")]
    private static extern IntPtr CreateDCW(string? driver, string device, string? output, IntPtr initData);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool SetDeviceGammaRamp(IntPtr hdc, ref NativeGammaRamp ramp);

    [DllImport("gdi32.dll")]
    private static extern bool GetDeviceGammaRamp(IntPtr hdc, ref NativeGammaRamp ramp);

    // ---- friendly wrappers over the raw imports -----------------------------

    internal static bool EnumMonitors(Func<IntPtr, bool> visit)
    {
        var thunk = new MonitorEnumProc((monitor, _, _, _) => visit(monitor));
        return EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, thunk, IntPtr.Zero);
    }

    internal static (string DeviceName, bool IsPrimary) GetMonitorName(IntPtr monitor)
    {
        var mi = new MonitorInfo();
        mi.Size = Marshal.SizeOf<MonitorInfo>();
        if (GetMonitorInfoW(monitor, ref mi))
        {
            return (mi.Device, (mi.Flags & 1) != 0); // MONITORINFOF_PRIMARY
        }
        return (string.Empty, false);
    }

    internal static IntPtr OpenMonitorDc(string devicePath) =>
        CreateDCW(null, devicePath, null, IntPtr.Zero);

    internal static void CloseDc(IntPtr hdc) => DeleteDC(hdc);

    internal static bool SetDeviceGammaRampManaged(IntPtr hdc, ushort[] data)
    {
        var native = NativeGammaRamp.FromManaged(data);
        return SetDeviceGammaRamp(hdc, ref native);
    }

    internal static GammaRamp? TryGetGamma(IntPtr hdc)
    {
        var native = new NativeGammaRamp { Data = new ushort[NativeGammaRamp.GammaRampSize] };
        return GetDeviceGammaRamp(hdc, ref native)
            ? new GammaRamp(native.Data)
            : null;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct MonitorInfo
    {
        public int Size;
        public RECT Monitor;
        public RECT Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT
    {
        public int Left, Top, Right, Bottom;
    }
}
