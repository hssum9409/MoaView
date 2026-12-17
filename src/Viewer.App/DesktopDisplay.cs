using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Viewer.App;

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct DesktopBounds(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
}

internal sealed record DesktopDisplay(DesktopBounds Bounds, DesktopBounds Work, string Device, int Dpi,
    int Bits, bool Primary, bool AdvancedSupported, bool AdvancedEnabled, bool HdrActive, string Profile)
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Output
    {
        internal DesktopBounds Bounds, Work;
        internal int Primary, Dpi, Bits, Supported, Enabled, Hdr;
        internal float MaxLuminance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string Device;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] internal string Profile;
    }

    [DllImport("MoaDisplay", CallingConvention = CallingConvention.Cdecl)]
    private static extern int moa_monitor(nint monitor, int index, out Output result);
    [DllImport("user32")]
    private static extern nint MonitorFromWindow(nint window, uint flags);
    public static nint Nearest(nint window) => MonitorFromWindow(window, 2);

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public DesktopBounds Bounds, Work;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public int ReservedX, ReservedY, MaxWidth, MaxHeight, MaxX, MaxY, MinTrackX, MinTrackY, MaxTrackX, MaxTrackY;
    }

    [DllImport("user32", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    // WM_GETMINMAXINFO uses physical pixels and monitor-relative offsets. Leave
    // the tracking limits to WPF, and bypass this for immersive fullscreen.
    internal static void SetMaximizedBounds(nint window, nint parameter)
    {
        var output = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (parameter == 0 || !GetMonitorInfo(Nearest(window), ref output)) return;
        var sizing = Marshal.PtrToStructure<MinMaxInfo>(parameter);
        sizing.MaxX = output.Work.Left - output.Bounds.Left;
        sizing.MaxY = output.Work.Top - output.Bounds.Top;
        sizing.MaxWidth = output.Work.Width;
        sizing.MaxHeight = output.Work.Height;
        Marshal.StructureToPtr(sizing, parameter, false);
    }

    internal static DesktopDisplay? Query(nint monitor, int index = -1)
    {
        try
        {
            if (moa_monitor(monitor, index, out var o) == 0) return null;
            return new(o.Bounds, o.Work, o.Device, o.Dpi, o.Bits, o.Primary != 0,
                o.Supported != 0, o.Enabled != 0, o.Hdr != 0, o.Profile);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return null;
        }
    }

    public string Label => Device.Replace(@"\\.\DISPLAY", "화면 ") + (Primary ? " (주)" : "") +
        $" · {Bounds.Width} × {Bounds.Height}\n{Dpi * 100 / 96}%" +
        (Bits > 0 ? $" · {Bits}비트" : "") + (HdrActive ? " · HDR" : " · SDR");

    // On Advanced Color desktops Windows owns the display transform for SDR content.
    // A device-specific ICC transform here would apply the monitor correction twice.
    public bool NeedsProfile => !AdvancedEnabled && !HdrActive && Path.IsPathFullyQualified(Profile)
        && !Path.GetFileName(Profile).Equals("sRGB Color Space Profile.icm", StringComparison.OrdinalIgnoreCase);

    public static BitmapSource? ToProfile(BitmapSource image, string path)
    {
        try
        {
            var destination = new ColorContext(new Uri(path, UriKind.Absolute));
            var converted = new ColorConvertedBitmap(image, new ColorContext(PixelFormats.Bgra32), destination, PixelFormats.Bgra32);
            // Materialize on this thread so WIC work never runs during WPF composition.
            var result = new CachedBitmap(converted, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            result.Freeze();
            return result;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException or
            FormatException or COMException or UnauthorizedAccessException or ArgumentException or OverflowException)
        {
            return null;
        }
    }
}
