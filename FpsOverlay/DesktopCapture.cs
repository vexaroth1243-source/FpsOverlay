using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;

namespace FpsOverlay;

/// <summary>
/// Pencerenin arkasındaki masaüstünü (pencerenin kendisi hariç) GDI ile yakalar.
/// Yakalamadan çıkarma için SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE) kullanılır (Windows 10 2004+).
/// </summary>
internal sealed class DesktopCapture : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct BmpHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPels, YPels;
        public uint ClrUsed, ClrImportant;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BmpHeader bi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);

    private const uint SrcCopy = 0x00CC0020, CaptureBlt = 0x40000000;
    private const uint ExcludeFromCapture = 0x11;

    /// <summary>Pencereyi ekran yakalamasından çıkarır/geri alır. Desteklenmiyorsa false.</summary>
    public static bool SetExcluded(IntPtr hwnd, bool excluded)
    {
        if (hwnd == IntPtr.Zero) return false;
        try { return SetWindowDisplayAffinity(hwnd, excluded ? ExcludeFromCapture : 0); }
        catch { return false; }
    }

    private IntPtr _dc, _bmp, _old, _bits;
    private int _w, _h;

    private void Free()
    {
        if (_dc != IntPtr.Zero)
        {
            if (_old != IntPtr.Zero) SelectObject(_dc, _old);
            DeleteDC(_dc);
        }
        if (_bmp != IntPtr.Zero) DeleteObject(_bmp);
        _dc = _bmp = _old = _bits = IntPtr.Zero;
        _w = _h = 0;
    }

    private bool Ensure(int w, int h)
    {
        if (_dc != IntPtr.Zero && _w == w && _h == h) return true;
        Free();

        IntPtr screen = GetDC(IntPtr.Zero);
        try
        {
            _dc = CreateCompatibleDC(screen);
            var bi = new BmpHeader
            {
                Size = (uint)Marshal.SizeOf<BmpHeader>(),
                Width = w,
                Height = -h,          // üstten alta
                Planes = 1,
                BitCount = 32
            };
            _bmp = CreateDIBSection(screen, ref bi, 0, out _bits, IntPtr.Zero, 0);
            if (_dc == IntPtr.Zero || _bmp == IntPtr.Zero || _bits == IntPtr.Zero) { Free(); return false; }
            _old = SelectObject(_dc, _bmp);
            _w = w;
            _h = h;
            return true;
        }
        finally { ReleaseDC(IntPtr.Zero, screen); }
    }

    /// <summary>Ekranın (x,y) noktasından w×h pikseli kendi belleğine alır ve bellek adresini döndürür (başarısızsa 0).</summary>
    public IntPtr Grab(int x, int y, int w, int h)
    {
        if (w < 1 || h < 1 || !Ensure(w, h)) return IntPtr.Zero;
        IntPtr screen = GetDC(IntPtr.Zero);
        try { return BitBlt(_dc, 0, 0, w, h, screen, x, y, SrcCopy | CaptureBlt) ? _bits : IntPtr.Zero; }
        finally { ReleaseDC(IntPtr.Zero, screen); }
    }

    /// <summary>Ekranın (x,y) noktasından w×h pikseli hedef bitmap'e (Bgr32) kopyalar.</summary>
    public bool Grab(int x, int y, int w, int h, WriteableBitmap target)
    {
        if (w < 1 || h < 1 || target.PixelWidth != w || target.PixelHeight != h) return false;
        if (!Ensure(w, h)) return false;

        IntPtr screen = GetDC(IntPtr.Zero);
        try
        {
            if (!BitBlt(_dc, 0, 0, w, h, screen, x, y, SrcCopy | CaptureBlt)) return false;
        }
        finally { ReleaseDC(IntPtr.Zero, screen); }

        target.WritePixels(new Int32Rect(0, 0, w, h), _bits, w * h * 4, w * 4);
        return true;
    }

    public void Dispose() => Free();
}
