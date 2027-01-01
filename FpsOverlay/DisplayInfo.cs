using System.Runtime.InteropServices;

namespace FpsOverlay;

/// <summary>Monitörün gerçek yenileme hızını (Hz) okur; sıvı camın yakalama hızı buna göre ayarlanır.</summary>
internal static class DisplayInfo
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int Size;
        public Rect Monitor, Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public short SpecVersion, DriverVersion, Size, DriverExtra;
        public int Fields, PositionX, PositionY, DisplayOrientation, DisplayFixedOutput;
        public short Color, Duplex, YResolution, TTOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public short LogPixels;
        public int BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, DisplayFrequency;
        public int IcmMethod, IcmIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }

    private delegate bool MonitorEnumProc(IntPtr mon, IntPtr dc, ref Rect r, IntPtr data);

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr mon, ref MonitorInfoEx info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettings(string? device, int mode, ref DevMode dm);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnumProc proc, IntPtr data);

    private const uint MonitorDefaultToPrimary = 1, MonitorDefaultToNearest = 2;

    private static int HzOf(IntPtr monitor)
    {
        try
        {
            var mi = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
            if (!GetMonitorInfo(monitor, ref mi)) return 0;
            var dm = new DevMode { Size = (short)Marshal.SizeOf<DevMode>() };
            if (!EnumDisplaySettings(mi.Device, -1, ref dm)) return 0;   // -1: şu anki ayar
            return dm.DisplayFrequency;
        }
        catch { return 0; }
    }

    /// <summary>Pencerenin bulunduğu monitörün Hz değeri (30-360 arası; okunamazsa 60).</summary>
    public static int RefreshHz(IntPtr hwnd)
    {
        IntPtr mon = MonitorFromWindow(hwnd, hwnd == IntPtr.Zero ? MonitorDefaultToPrimary : MonitorDefaultToNearest);
        return Clamp(HzOf(mon));
    }

    /// <summary>Bağlı tüm monitörlerin en yükseği (WPF'nin kare hızı sınırı için).</summary>
    public static int MaxRefreshHz()
    {
        int max = 0;
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr dc, ref Rect r, IntPtr d) =>
            {
                max = Math.Max(max, HzOf(m));
                return true;
            }, IntPtr.Zero);
        }
        catch { /* 60'a düşer */ }
        return Clamp(max);
    }

    private static int Clamp(int hz) => hz < 30 ? 60 : Math.Min(hz, 360);   // 0/1 = "varsayılan" donanım değeri
}
