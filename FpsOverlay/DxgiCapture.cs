using System.Runtime.InteropServices;
using SharpDX;
using D3D = SharpDX.Direct3D11;
using DXGI = SharpDX.DXGI;

namespace FpsOverlay;

/// <summary>
/// DXGI Desktop Duplication ile masaüstü yakalama: görüntü GPU'dan gelir, yalnızca pencerenin altındaki bölge
/// küçük bir yüzeye kopyalanıp okunur. GDI BitBlt'e göre kat kat hızlıdır (200 Hz'de bile yetişebilir).
/// Pencere WDA_EXCLUDEFROMCAPTURE ile yakalamadan çıkarıldığı için kendi görüntüsü karışmaz.
/// Başarısız olursa (HDR açık, erişim engeli, eski sürücü...) <see cref="Error"/> doldurulur ve çağıran GDI'ye döner.
/// </summary>
internal sealed class DxgiCapture : IDisposable
{
    public enum Result { Frame, NoChange, Failed }

    [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")]
    private static extern void CopyMemory(IntPtr dst, IntPtr src, UIntPtr bytes);

    private D3D.Device? _dev;
    private DXGI.OutputDuplication? _dup;
    private D3D.Texture2D? _full;       // son tam masaüstü karesi (GPU'da)
    private D3D.Texture2D? _staging;    // yakalanan bölge (CPU okuma)
    private int _ox, _oy, _ow, _oh;     // çıkışın masaüstü koordinatları
    private int _sw, _sh;
    private bool _haveFrame;
    private int _lostCount;

    public string? Error { get; private set; }

    private bool Build(int cx, int cy)
    {
        DisposeDup();
        try
        {
            using var factory = new DXGI.Factory1();
            foreach (var adapter in factory.Adapters1)
            {
                using (adapter)
                {
                    foreach (var output in adapter.Outputs)
                    {
                        using (output)
                        {
                            var b = output.Description.DesktopBounds;
                            if (cx < b.Left || cx >= b.Right || cy < b.Top || cy >= b.Bottom) continue;

                            _dev = new D3D.Device(adapter);
                            using var out1 = output.QueryInterface<DXGI.Output1>();
                            _dup = out1.DuplicateOutput(_dev);
                            _ox = b.Left; _oy = b.Top; _ow = b.Right - b.Left; _oh = b.Bottom - b.Top;
                            _haveFrame = false;
                            return true;
                        }
                    }
                }
            }
            Error = "pencerenin bulunduğu monitör bulunamadı";
        }
        catch (Exception ex)
        {
            Error = ex.Message.Trim();
        }
        DisposeDup();
        return false;
    }

    /// <summary>
    /// (x,y,w,h) ekran bölgesini alıp <paramref name="dest"/> belleğine (en az w*h*4 bayt, BGRA) yazar. Yeni görüntü yoksa NoChange.
    /// <paramref name="regionChanged"/>: konum/boyut değiştiyse masaüstü değişmese de yeniden kopyalanır.
    /// </summary>
    public Result Grab(int x, int y, int w, int h, bool regionChanged, int timeoutMs, int div, IntPtr dest)
    {
        try
        {
            int cx = x + w / 2, cy = y + h / 2;
            if (_dup == null || cx < _ox || cx >= _ox + _ow || cy < _oy || cy >= _oy + _oh)
            {
                if (!Build(cx, cy)) return Result.Failed;
                regionChanged = true;
            }

            var ctx = _dev!.ImmediateContext;
            bool newFrame = false;

            var r = _dup!.TryAcquireNextFrame(timeoutMs, out var info, out var res);
            if (r.Success)
            {
                try
                {
                    using (res)
                    using (var tex = res.QueryInterface<D3D.Texture2D>())
                    {
                        var d = tex.Description;
                        if (d.Format != DXGI.Format.B8G8R8A8_UNorm)
                        {
                            Error = "masaüstü biçimi desteklenmiyor (Windows HDR açık olabilir)";
                            return Result.Failed;
                        }
                        if (_full == null || _full.Description.Width != d.Width || _full.Description.Height != d.Height)
                        {
                            _full?.Dispose();
                            _full = new D3D.Texture2D(_dev, new D3D.Texture2DDescription
                            {
                                Width = d.Width, Height = d.Height, MipLevels = 1, ArraySize = 1,
                                Format = d.Format, SampleDescription = new DXGI.SampleDescription(1, 0),
                                Usage = D3D.ResourceUsage.Default, BindFlags = D3D.BindFlags.None,
                                CpuAccessFlags = D3D.CpuAccessFlags.None, OptionFlags = D3D.ResourceOptionFlags.None
                            });
                        }
                        if (info.LastPresentTime != 0 || !_haveFrame)   // yalnızca fare imleci değiştiyse atla
                        {
                            ctx.CopyResource(tex, _full);
                            _haveFrame = true;
                            newFrame = true;
                        }
                    }
                }
                finally { try { _dup.ReleaseFrame(); } catch { } }
                _lostCount = 0;
            }
            else if (r == DXGI.ResultCode.WaitTimeout)
            {
                // masaüstü değişmedi; eldeki kare geçerli
            }
            else if (r == DXGI.ResultCode.AccessLost)
            {
                DisposeDup();   // çözünürlük/ekran değişti: sonraki çağrıda yeniden kurulur
                if (++_lostCount > 20) { Error = "yakalama erişimi sürekli kayboluyor"; return Result.Failed; }
                return Result.NoChange;
            }
            else
            {
                Error = "DXGI hata kodu 0x" + r.Code.ToString("X8");
                return Result.Failed;
            }

            if (!_haveFrame || _full == null || (!newFrame && !regionChanged)) return Result.NoChange;

            int sx = x - _ox, sy = y - _oy;
            int left = Math.Max(0, sx), top = Math.Max(0, sy);
            int right = Math.Min(_ow, sx + w), bottom = Math.Min(_oh, sy + h);
            if (right <= left || bottom <= top) return Result.NoChange;

            if (_staging == null || _sw != w || _sh != h)
            {
                _staging?.Dispose();
                _staging = new D3D.Texture2D(_dev, new D3D.Texture2DDescription
                {
                    Width = w, Height = h, MipLevels = 1, ArraySize = 1,
                    Format = DXGI.Format.B8G8R8A8_UNorm, SampleDescription = new DXGI.SampleDescription(1, 0),
                    Usage = D3D.ResourceUsage.Staging, BindFlags = D3D.BindFlags.None,
                    CpuAccessFlags = D3D.CpuAccessFlags.Read, OptionFlags = D3D.ResourceOptionFlags.None
                });
                _sw = w; _sh = h;
            }

            ctx.CopySubresourceRegion(_full, 0, new D3D.ResourceRegion(left, top, 0, right, bottom, 1),
                                      _staging, 0, left - sx, top - sy);

            int need = w * h * 4;
            var box = ctx.MapSubresource(_staging, 0, D3D.MapMode.Read, D3D.MapFlags.None);
            try
            {
                int row = w * 4;
                if (div > 1)
                    CaptureWorker.BoxDownscale(box.DataPointer, box.RowPitch, Math.Max(8, w / div), Math.Max(8, h / div), div, dest);
                else if (box.RowPitch == row)
                    CopyMemory(dest, box.DataPointer, (UIntPtr)(uint)need);
                else
                    for (int i = 0; i < h; i++)
                        CopyMemory(dest + i * row, box.DataPointer + i * box.RowPitch, (UIntPtr)(uint)row);
            }
            finally { ctx.UnmapSubresource(_staging, 0); }

            return Result.Frame;
        }
        catch (Exception ex)
        {
            Error = ex.Message.Trim();
            return Result.Failed;
        }
    }

    private void DisposeDup()
    {
        try { _dup?.Dispose(); } catch { }
        try { _full?.Dispose(); } catch { }
        try { _staging?.Dispose(); } catch { }
        try { _dev?.Dispose(); } catch { }
        _dup = null; _full = null; _staging = null; _dev = null;
        _haveFrame = false; _sw = _sh = 0;
    }

    public void Dispose()
    {
        DisposeDup();
    }
}
