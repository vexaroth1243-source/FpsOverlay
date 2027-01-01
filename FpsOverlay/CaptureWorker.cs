using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;

namespace FpsOverlay;

/// <summary>
/// Masaüstü yakalamayı arayüz iş parçacığının DIŞINDA yapar. İki yöntem:
/// DXGI (GPU, hızlı) ve GDI (uyumlu, yavaş). "auto": önce DXGI, olmazsa GDI.
/// Arayüz yalnızca en son hazır kareyi bitmap'e kopyalar.
/// </summary>
internal sealed class CaptureWorker : IDisposable
{
    [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")]
    private static extern void CopyMemory(IntPtr dst, IntPtr src, UIntPtr bytes);

    private readonly Thread _thread;
    private readonly DesktopCapture _gdi = new();
    private DxgiCapture? _dx;
    private readonly object _lock = new();
    private volatile bool _run = true;

    private int _x, _y, _w, _h, _hz = 60, _div = 1;
    private string _mode = "auto";
    private bool _dxFailed;
    private IntPtr _shared, _back;           // ön (UI okur) ve arka (yakalama yazar) tampon; kopya yerine yer değiştirir
    private int _sharedW, _sharedH, _sharedCap, _backCap;
    private volatile bool _paused;
    private long _frame;

    // durum (arayüzde gösterilir)
    private volatile string _method = "-";
    private volatile string _note = "";
    private double _fps, _ms;

    /// <summary>Doğruysa hiç yakalama yapılmaz (pencere gizli/küçük, ekran görüntüsü anı...). GPU/CPU yükü sıfırlanır.</summary>
    public bool Paused { get => _paused; set => _paused = value; }

    /// <summary>Yeni kare yayımlandı (yakalama iş parçacığında çağrılır; sakin masaüstünde hiç tetiklenmez).</summary>
    public event Action? FrameReady;

    public string Method => _method;
    public string Note => _note;
    public double Fps { get { lock (_lock) return _fps; } }
    public double GrabMs { get { lock (_lock) return _ms; } }

    public CaptureWorker()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "LiquidCapture", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    /// <param name="div">Çözünürlük bölen: 1 = tam, 2 = yarı (¼ piksel, çok daha az yük).</param>
    public void SetTarget(int x, int y, int w, int h, int hz, int div = 1)
    {
        lock (_lock) { _x = x; _y = y; _w = w; _h = h; _hz = Math.Clamp(hz, 30, 500); _div = Math.Clamp(div, 1, 4); }
    }

    /// <summary>src (BGRA, srcStride bayt/satır) görüntüsünü div×div kutu ortalamasıyla dw×dh'ye küçültüp dst'ye yazar.</summary>
    internal static unsafe void BoxDownscale(IntPtr src, int srcStride, int dw, int dh, int div, IntPtr dst)
    {
        byte* s = (byte*)src;
        byte* d = (byte*)dst;
        int area = div * div;
        for (int y = 0; y < dh; y++)
        {
            for (int x = 0; x < dw; x++)
            {
                int b = 0, g = 0, r = 0;
                for (int yy = 0; yy < div; yy++)
                {
                    byte* p = s + (long)(y * div + yy) * srcStride + (long)x * div * 4;
                    for (int xx = 0; xx < div; xx++, p += 4) { b += p[0]; g += p[1]; r += p[2]; }
                }
                *d++ = (byte)(b / area);
                *d++ = (byte)(g / area);
                *d++ = (byte)(r / area);
                *d++ = 255;
            }
        }
    }

    /// <summary>"auto", "dxgi" veya "gdi".</summary>
    public void SetMode(string mode)
    {
        lock (_lock)
        {
            _mode = mode is "dxgi" or "gdi" ? mode : "auto";
            _dxFailed = false;     // yeniden denensin
            _note = "";
        }
    }

    private void EnsureBack(int bytes)
    {
        if (_back != IntPtr.Zero && _backCap >= bytes) return;
        if (_back != IntPtr.Zero) Marshal.FreeHGlobal(_back);
        _back = Marshal.AllocHGlobal(bytes);
        _backCap = bytes;
    }

    /// <summary>Arka tamponu ön tampon yapar (bellek kopyası yok).</summary>
    private void PublishSwap(int w, int h)
    {
        lock (_lock)
        {
            (_shared, _back) = (_back, _shared);
            (_sharedCap, _backCap) = (_backCap, _sharedCap);
            _sharedW = w;
            _sharedH = h;
            _frame++;
        }
    }

    private void Publish(IntPtr bits, int w, int h)
    {
        lock (_lock)
        {
            int bytes = w * h * 4;
            if (_shared == IntPtr.Zero || _sharedCap < bytes)
            {
                if (_shared != IntPtr.Zero) Marshal.FreeHGlobal(_shared);
                _shared = Marshal.AllocHGlobal(bytes);
                _sharedCap = bytes;
            }
            CopyMemory(_shared, bits, (UIntPtr)(uint)bytes);
            _sharedW = w;
            _sharedH = h;
            _frame++;
        }
    }

    private void Loop()
    {
        var clock = Stopwatch.StartNew();
        double next = 0, statStart = 0, grabAcc = 0;
        int statFrames = 0;
        int lx = int.MinValue, ly = 0, lw = 0, lh = 0, ld = 1;

        while (_run)
        {
            int x, y, w, h, hz, div; string mode; bool dxFailed;
            lock (_lock) { x = _x; y = _y; w = _w; h = _h; hz = _hz; div = _div; mode = _mode; dxFailed = _dxFailed; }
            int dw = Math.Max(8, w / div), dh = Math.Max(8, h / div);
            if (w < 8 || h < 8) { Thread.Sleep(4); continue; }
            if (_paused)
            {
                if (_dx != null) { _dx.Dispose(); _dx = null; }   // duraklarken ekran kartı kaynağını bırak
                Thread.Sleep(40);
                continue;
            }

            bool useDx = mode != "gdi" && !dxFailed;
            double t0 = clock.Elapsed.TotalMilliseconds;
            bool got = false;

            try
            {
                if (useDx)
                {
                    _dx ??= new DxgiCapture();
                    if (t0 < next)
                    {
                        double wait = next - t0;
                        if (wait > 1.5) Thread.Sleep((int)(wait - 1)); else Thread.Yield();
                        continue;
                    }
                    bool changed = x != lx || y != ly || w != lw || h != lh || div != ld;
                    EnsureBack(dw * dh * 4);
                    var r = _dx.Grab(x, y, w, h, changed, 2, div, _back);
                    if (r == DxgiCapture.Result.Failed)
                    {
                        lock (_lock)
                        {
                            _dxFailed = true;
                            _note = " (DXGI açılamadı: " + (_dx.Error ?? "bilinmeyen") + " → GDI)";
                        }
                        App.LogError("DXGI yakalama açılamadı, GDI'ye geçildi", new InvalidOperationException(_dx.Error ?? "bilinmeyen"));
                        _dx.Dispose();
                        _dx = null;
                        continue;
                    }
                    _method = "DXGI";
                    if (r == DxgiCapture.Result.Frame)
                    {
                        lx = x; ly = y; lw = w; lh = h; ld = div;
                        PublishSwap(dw, dh);
                        FrameReady?.Invoke();
                        next = Math.Max(next + 1000.0 / hz, t0);   // hedef hızı aşma: gereksiz kopya ve çizim yok
                        got = true;
                    }
                    else if (changed) { lx = x; ly = y; lw = w; lh = h; ld = div; }
                }
                else
                {
                    _method = "GDI";
                    if (t0 < next)
                    {
                        double wait = next - t0;
                        if (wait > 1.5) Thread.Sleep((int)(wait - 1)); else Thread.Yield();
                        continue;
                    }
                    next = Math.Max(next + 1000.0 / hz, t0);
                    IntPtr bits = _gdi.Grab(x, y, w, h);
                    if (bits == IntPtr.Zero) { Thread.Sleep(2); continue; }
                    if (div > 1)
                    {
                        EnsureBack(dw * dh * 4);
                        BoxDownscale(bits, w * 4, dw, dh, div, _back);
                        PublishSwap(dw, dh);
                    }
                    else Publish(bits, w, h);
                    FrameReady?.Invoke();
                    got = true;
                }
            }
            catch { Thread.Sleep(5); }

            double now = clock.Elapsed.TotalMilliseconds;
            if (got) { statFrames++; grabAcc += now - t0; }
            if (now - statStart >= 1000)
            {
                lock (_lock)
                {
                    _fps = statFrames * 1000.0 / (now - statStart);
                    _ms = statFrames > 0 ? grabAcc / statFrames : 0;
                }
                statStart = now; statFrames = 0; grabAcc = 0;
            }
        }
    }

    public bool TryCopyTo(WriteableBitmap bmp, ref long lastFrame)
    {
        lock (_lock)
        {
            if (_frame == lastFrame || _shared == IntPtr.Zero) return false;
            if (_sharedW != bmp.PixelWidth || _sharedH != bmp.PixelHeight) return false;

            bmp.Lock();
            try
            {
                int rowBytes = _sharedW * 4;
                if (bmp.BackBufferStride == rowBytes)
                    CopyMemory(bmp.BackBuffer, _shared, (UIntPtr)(uint)(rowBytes * _sharedH));
                else
                    for (int r = 0; r < _sharedH; r++)
                        CopyMemory(bmp.BackBuffer + r * bmp.BackBufferStride, _shared + r * rowBytes, (UIntPtr)(uint)rowBytes);
                bmp.AddDirtyRect(new Int32Rect(0, 0, _sharedW, _sharedH));
            }
            finally { bmp.Unlock(); }

            lastFrame = _frame;
            return true;
        }
    }

    public void Dispose()
    {
        _run = false;
        try { _thread.Join(800); } catch { }
        lock (_lock)
        {
            if (_shared != IntPtr.Zero) { Marshal.FreeHGlobal(_shared); _shared = IntPtr.Zero; }
            if (_back != IntPtr.Zero) { Marshal.FreeHGlobal(_back); _back = IntPtr.Zero; }
        }
        try { _dx?.Dispose(); } catch { }
        _gdi.Dispose();
    }
}
