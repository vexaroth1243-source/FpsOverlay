using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;

namespace FpsOverlay;

/// <summary>Pencerenin arkasını bulanıklaştıran Windows akrilik (cam) efekti yardımcıları.</summary>
internal static class Backdrop
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Margins { public int Left, Right, Top, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy { public int AccentState, AccentFlags, GradientColor, AnimationId; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinCompAttrData { public int Attribute; public IntPtr Data; public int SizeOfData; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins m);

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WinCompAttrData data);

    /// <summary>Pencereyi cam efektine hazırlar (koyu tema, saydam zemin, isteğe bağlı yuvarlak köşe).</summary>
    public static void Prepare(IntPtr hwnd, bool roundCorners = false)
    {
        try
        {
            var src = HwndSource.FromHwnd(hwnd);
            if (src?.CompositionTarget != null)
                src.CompositionTarget.BackgroundColor = Colors.Transparent;

            var m = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(hwnd, ref m);

            int dark = 1;
            DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));          // koyu başlık/çerçeve

            if (roundCorners)
            {
                int round = 2;                                               // DWMWCP_ROUND (Windows 11)
                DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
            }
        }
        catch { /* eski Windows'ta sessizce geç */ }
    }

    /// <summary>
    /// Pencerenin etrafındaki ince Windows çerçeve çizgisini (DWM kenarlığı) gizler/geri getirir (Windows 11+).
    /// Sıvı camda masaüstü pencerenin her yerinde görünür; bu çizgi cam görüntüsünü bozar.
    /// </summary>
    public static void HideBorder(IntPtr hwnd, bool hide)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            int color = hide ? unchecked((int)0xFFFFFFFE)   // DWMWA_COLOR_NONE
                             : unchecked((int)0xFFFFFFFF);  // DWMWA_COLOR_DEFAULT
            DwmSetWindowAttribute(hwnd, 34, ref color, sizeof(int));   // DWMWA_BORDER_COLOR
        }
        catch { /* Windows 10'da böyle bir çizgi yok; sessizce geç */ }
    }

    /// <summary>Akrilik cam efektini açar/kapatır. Açma başarısızsa false döner.</summary>
    public static bool Set(IntPtr hwnd, bool on)
    {
        if (hwnd == IntPtr.Zero) return false;
        try
        {
            if (on)
            {
                int acrylic = 3;   // DWMSBT_TRANSIENTWINDOW (Windows 11 22H2+)
                if (DwmSetWindowAttribute(hwnd, 38, ref acrylic, sizeof(int)) == 0) return true;
                return SetAccent(hwnd, 4, unchecked((int)0x99141110));   // Windows 10: ACRYLIC_BLURBEHIND
            }

            int none = 1;          // DWMSBT_NONE
            DwmSetWindowAttribute(hwnd, 38, ref none, sizeof(int));
            SetAccent(hwnd, 0, 0); // ACCENT_DISABLED
            return true;
        }
        catch { return false; }
    }

    private static bool SetAccent(IntPtr hwnd, int state, int color)
    {
        var accent = new AccentPolicy { AccentState = state, AccentFlags = 2, GradientColor = color };
        int size = Marshal.SizeOf(accent);
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new WinCompAttrData { Attribute = 19, Data = ptr, SizeOfData = size };
            return SetWindowCompositionAttribute(hwnd, ref data) != 0;
        }
        finally { Marshal.FreeHGlobal(ptr); }
    }
}
