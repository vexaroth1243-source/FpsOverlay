using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Diagnostics;
using System.Windows.Threading;

namespace FpsOverlay;

/// <summary>
/// "Sıvı cam" modu: pencerenin arkasındaki GERÇEK masaüstü yakalanır (pencere kendini yakalamadan çıkarılır),
/// uygulamanın kendi arka planı gösterilmez; yalnızca oval cam paneller o görüntüyü kenarlarında büker.
/// Panellerin dışında masaüstü olduğu gibi görünür, yani pencere o bölgelerde şeffaf gibi durur.
/// Bükme gücü ve ovallik ayarlardan değiştirilir.
/// </summary>
public partial class ControlWindow
{
    private bool _liquidOn;
    private double _liquidW, _liquidH;
    private string? _liquidError;
    private readonly Point4D[] _liquidRects = new Point4D[4];

    private CaptureWorker? _cap;
    private long _capFrame;
    private WriteableBitmap? _capBmp;
    private Image? _capImage;
    private readonly Stopwatch _capClock = Stopwatch.StartNew();
    private double _lastHzCheckMs;
    private int _capHz = 60;
    private bool _metricsDirty = true;
    private bool _gameHold;
    private int _capX, _capY, _capW, _capH;
    private double _lastMetricsMs;
    private bool _renderHooked;

    /// <summary>Sıvı camı açar/kapatır. Açılamazsa false döner (neden _liquidError'da).</summary>
    private bool SetLiquid(bool on)
    {
        if (!on)
        {
            if (_liquidOn)
            {
                LayoutUpdated -= OnLiquidLayout;
                LocationChanged -= OnLiquidMoved;
                Activated -= OnLiquidActivation;
                PreviewMouseMove -= OnLiquidMouseMove;
                MouseLeave -= OnLiquidMouseLeave;
                IsVisibleChanged -= OnLiquidVisibleChanged;
                StateChanged -= OnLiquidVisibility;
                ContentGrid.CacheMode = null;
                Deactivated -= OnLiquidActivation;
                InstallShotHook(false);
                HookRendering(false);
                DesktopCapture.SetExcluded(_hwnd, false);
            }
            _liquidOn = false;
            LiquidHost.Effect = null;
            LiquidHost.Visibility = Visibility.Collapsed;
            if (_capImage != null) _capImage.Source = null;
            _capBmp = null;
            _cap?.Dispose();
            _cap = null;
            ResetPanelRadius();
            return true;
        }

        _liquidError = null;
        if (!LiquidGlassEffect.Available)
        {
            _liquidError = LiquidGlassEffect.Error;
            return false;
        }

        try
        {
            if (!_liquidOn && !DesktopCapture.SetExcluded(_hwnd, true))
            {
                _liquidError = "pencere ekran yakalamasından çıkarılamadı (Windows 10 sürüm 2004 veya üstü gerekir)";
                return false;
            }

            if (_capImage == null)
            {
                _capImage = new Image { Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(_capImage, BitmapScalingMode.NearestNeighbor);
                LiquidHost.Children.Add(_capImage);
            }

            LiquidHost.Effect = new LiquidGlassEffect();
            LiquidHost.Visibility = Visibility.Visible;

            if (!_liquidOn)
            {
                LayoutUpdated += OnLiquidLayout;
                LocationChanged += OnLiquidMoved;
                Activated += OnLiquidActivation;
                PreviewMouseMove += OnLiquidMouseMove;
                MouseLeave += OnLiquidMouseLeave;
                IsVisibleChanged += OnLiquidVisibleChanged;
                StateChanged += OnLiquidVisibility;
                Deactivated += OnLiquidActivation;
            }
            _liquidOn = true;

            // Paneller her karede yeniden çizilmesin: GPU'da önbelleğe alınır, yalnızca içerik değişince yenilenir
            ContentGrid.CacheMode = new BitmapCache(Math.Max(1.0, VisualTreeHelper.GetDpi(this).DpiScaleX));
            UpdateCapHz();
            InstallShotHook(true);
            _metricsDirty = true;
            HookRendering(true);

            ApplyLiquidParams();
            UpdateLiquidRects(true);
            CaptureDesktop();
            return true;
        }
        catch (Exception ex)
        {
            _liquidError = ex.Message.Trim();
            SetLiquid(false);
            return false;
        }
    }

    /// <summary>Kullanıcı Hz girdiyse o, girmediyse monitörden okunan değer.</summary>
    private int EffectiveHz() => _s.LiquidHz >= 30 ? Math.Min(_s.LiquidHz, 500) : DisplayInfo.RefreshHz(_hwnd);

    /// <summary>Etkin yakalama hızı: pencere arkadayken (ayar açıksa) en fazla 30, böylece CPU/GPU yükü düşer.</summary>
    private void UpdateCapHz()
    {
        int hz = EffectiveHz();
        if (_s.LiquidSlowWhenInactive && !IsActive) hz = Math.Min(hz, 30);
        _capHz = hz;
    }

    private Point _lastMouse;

    /// <summary>Fareyi izleyen ışık: yalnızca fare hareket ederken efekt yenilenir, durunca ek yük yok.</summary>
    private void OnLiquidMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_liquidOn || _s.LiquidMouse < 0.01 || LiquidHost.Effect is not LiquidGlassEffect fx) return;
        var pt = e.GetPosition(LiquidHost);
        if (Math.Abs(pt.X - _lastMouse.X) < 1.5 && Math.Abs(pt.Y - _lastMouse.Y) < 1.5 && fx.Light.W > 0) return;
        _lastMouse = pt;
        fx.Light = new Point4D(pt.X, pt.Y, 150, _s.LiquidMouse * 0.3);
    }

    private void OnLiquidMouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (LiquidHost.Effect is LiquidGlassEffect fx && fx.Light.W > 0) fx.Light = new Point4D(0, 0, 150, 0);
    }

    private void OnLiquidActivation(object? sender, EventArgs e) => UpdateCapHz();

    private DispatcherTimer? _statTimer;

    /// <summary>Ayarlardaki durum satırı: yöntem, gerçek yakalama hızı ve süresi (saniyede bir).</summary>
    private void UpdateCaptureStatus()
    {
        if (LiquidStatus == null) return;
        if (_cap == null || !_liquidOn) { LiquidStatus.Text = _gameHold ? "Tam ekran uygulama algılandı: yakalama duraklatıldı" : ""; return; }
        if (_gameHold) { LiquidStatus.Text = "Tam ekran uygulama algılandı: yakalama duraklatıldı (yük sıfır)"; return; }
        LiquidStatus.Text = $"Şu an: {_cap.Method} · {_cap.Fps:0} kare/sn · {_cap.GrabMs:0.0} ms{_cap.Note}";
    }

    /// <summary>
    /// Çizim artık sürekli bir döngüyle değil, YALNIZCA yeni kare geldiğinde yapılır: masaüstü sakinken
    /// arayüz iş parçacığı hiç uyanmaz (CPU/GPU boşta ~0). Saniyede bir zamanlayıcı yalnızca durum/Hz günceller.
    /// </summary>
    private void HookRendering(bool on)
    {
        if (on == _renderHooked) return;
        if (on)
        {
            _statTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _statTimer.Tick -= OnStatTick;
            _statTimer.Tick += OnStatTick;
            _statTimer.Start();
        }
        else
        {
            _statTimer?.Stop();
        }
        _renderHooked = on;
    }

    private int _uiPending;

    /// <summary>Yakalama iş parçacığından: yeni kare var. Arayüzde en fazla bir iş sıraya girer.</summary>
    private void OnWorkerFrame()
    {
        if (Interlocked.Exchange(ref _uiPending, 1) == 0)
            Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(UiPullFrame));
    }

    private void UiPullFrame()
    {
        _uiPending = 0;
        CaptureDesktop();
    }

    // gizlenince/küçülünce yakalamayı durdur, açılınca sürdür
    private void OnLiquidVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => CaptureDesktop();
    private void OnLiquidVisibility(object? sender, EventArgs e) => CaptureDesktop();

    private void OnStatTick(object? sender, EventArgs e)
    {
        UpdateCapHz();            // monitör/Hz değişimini yakala (saniyede bir)

        // Tam ekran oyun/uygulama başlayınca yakalamayı durdur: oyun sırasında GPU/CPU yükü sıfır
        bool game = _s.LiquidPauseInGame && GameDetector.IsFullscreenAppRunning();
        if (game != _gameHold)
        {
            _gameHold = game;
            CaptureDesktop();
        }
        UpdateCaptureStatus();
    }
    private void OnLiquidMoved(object? sender, EventArgs e) { _metricsDirty = true; CaptureDesktop(); }   // sürüklerken görüntü geride kalmasın
    private void OnLiquidLayout(object? sender, EventArgs e)
    {
        _metricsDirty = true;
        UpdateLiquidRects(false);
        if (_liquidOn && _capImage != null && (_capW != (int)Math.Round(LiquidHost.ActualWidth * VisualTreeHelper.GetDpi(this).DpiScaleX)
                                              || _capH != (int)Math.Round(LiquidHost.ActualHeight * VisualTreeHelper.GetDpi(this).DpiScaleY)))
            CaptureDesktop();   // yeniden boyutlandırma: yeni boyutu hemen bildir
    }

    /// <summary>
    /// Yakalama bölgesini ayrı iş parçacığına bildirir ve en son hazır kareyi bitmap'e alır.
    /// Asıl yakalama (BitBlt) burada yapılmaz, arayüzü bloklamaz.
    /// </summary>
    private void CaptureDesktop()
    {
        if (!_liquidOn || _capImage == null) return;

        // Pencere gizli / küçük: yakalamayı tamamen durdur (CPU, GPU ve bellek yükü sıfırlanır)
        if (!IsVisible || WindowState == WindowState.Minimized)
        {
            if (_cap != null) _cap.Paused = true;
            return;
        }
        if (_cap != null) _cap.Paused = _shotHold || _gameHold;
        if (_gameHold && _cap == null) return;   // oyun varken yeni yakalama başlatma

        try
        {
            double now = _capClock.Elapsed.TotalMilliseconds;
            if (_metricsDirty || now - _lastMetricsMs > 500) RefreshCaptureMetrics(now);
            int w = _capW, h = _capH;
            if (w < 8 || h < 8) return;
            int div = _s.LiquidHalfRes ? 2 : 1;
            int bw = Math.Max(8, w / div), bh = Math.Max(8, h / div);

            if (_cap == null) { _cap = new CaptureWorker(); _cap.SetMode(_s.LiquidCapture); _cap.FrameReady += OnWorkerFrame; }
            if (_capBmp == null || _capBmp.PixelWidth != bw || _capBmp.PixelHeight != bh)
            {
                _capBmp = new WriteableBitmap(bw, bh, 96, 96, PixelFormats.Bgr32, null);
                RenderOptions.SetBitmapScalingMode(_capImage, div > 1 ? BitmapScalingMode.Linear : BitmapScalingMode.NearestNeighbor);
                _capImage.Source = _capBmp;
                _capFrame = 0;
            }
            _cap.Paused = _shotHold || _gameHold;
            _cap.SetTarget(_capX, _capY, w, h, _capHz, div);
            _cap.TryCopyTo(_capBmp, ref _capFrame);
        }
        catch { /* bir kare atlanır; sonraki çizimde tekrar denenir */ }
    }

    /// <summary>Konum/boyut hesabı her karede değil, yalnızca pencere değişince (ve 0,5 sn'de bir) yapılır: çöp ve CPU tasarrufu.</summary>
    private void RefreshCaptureMetrics(double now)
    {
        _lastMetricsMs = now;
        _metricsDirty = false;
        var src = PresentationSource.FromVisual(LiquidHost);
        if (src?.CompositionTarget == null) { _capW = _capH = 0; return; }
        var m = src.CompositionTarget.TransformToDevice;
        _capW = (int)Math.Round(LiquidHost.ActualWidth * m.M11);
        _capH = (int)Math.Round(LiquidHost.ActualHeight * m.M22);
        var o = LiquidHost.PointToScreen(new Point(0, 0));
        _capX = (int)Math.Round(o.X);
        _capY = (int)Math.Round(o.Y);
    }

    /// <summary>Bükme gücü, ovallik ve ton miktarını ayarlardan günceller.</summary>
    private void ApplyLiquidParams()
    {
        if (LiquidHost.Effect is not LiquidGlassEffect fx) return;
        double dens = Math.Clamp(_s.GlassDensity, 0, 1);
        double bend = Math.Clamp(_s.LiquidBend, 0, 1);

        double thick = Math.Clamp(_s.LiquidThickness, 0, 1);
        double disp = Math.Clamp(_s.LiquidDisp, 0, 1);
        double rim = Math.Clamp(_s.LiquidRim, 0, 1);

        fx.Params = new Point4D(LiquidRadius(), 30 + thick * 80, 10 + bend * 130, disp * 0.30);   // köşe, kenar genişliği, kırılma, renk ayrışması
        fx.Tint = new Point4D(0.035, 0.03, 0.11, 0.04 + dens * 0.55);                              // koyu lacivert ton
        fx.Extra = new Point4D(0.015 + bend * 0.03, rim * 1.2, Math.Clamp(_s.LiquidFrost, 0, 1), 0);                              // iç yakınlaştırma, kenar ışığı
        ApplyPanelRadius();
    }

    private double LiquidRadius() => 14 + Math.Clamp(_s.LiquidRound, 0, 1) * 46;

    private FrameworkElement[] LiquidPanels => new FrameworkElement[] { NavPanel, MetricsPanel, RightPanel };

    /// <summary>Panel kenarlıklarını efektin köşe yarıçapıyla eşler (dar panelde hap biçimine kadar).</summary>
    private void ApplyPanelRadius()
    {
        double rad = LiquidRadius();
        foreach (var p in LiquidPanels)
        {
            if (p is not Border b || b.ActualWidth < 1) continue;
            b.BorderBrush = Brushes.Transparent;   // shader kendi kenar ışığını çiziyor; XAML çizgisi gereksiz
            b.CornerRadius = new CornerRadius(Math.Min(rad, Math.Min(b.ActualWidth, b.ActualHeight) / 2));
        }
    }

    private void ResetPanelRadius()
    {
        foreach (var p in LiquidPanels)
            if (p is Border b)
            {
                b.ClearValue(Border.CornerRadiusProperty);
                b.ClearValue(Border.BorderBrushProperty);
            }
    }

    /// <summary>Üç büyük panelin konumunu efekte bildirir; değişmediyse hiçbir şey yapmaz.</summary>
    private void UpdateLiquidRects(bool force)
    {
        if (!_liquidOn || LiquidHost.Effect is not LiquidGlassEffect fx) return;

        double w = LiquidHost.ActualWidth, h = LiquidHost.ActualHeight;
        if (w < 10 || h < 10) return;

        bool changed = force || w != _liquidW || h != _liquidH;
        var panels = LiquidPanels;
        var rects = new Point4D[4];

        try
        {
            for (int i = 0; i < panels.Length; i++)
            {
                var p = panels[i];
                if (p.IsVisible && p.ActualWidth >= 1)
                {
                    var o = p.TransformToAncestor(RootGrid).Transform(new Point(0, 0));
                    rects[i] = new Point4D(o.X, o.Y, p.ActualWidth, p.ActualHeight);
                }
                if (rects[i] != _liquidRects[i]) changed = true;
            }
        }
        catch { return; }   // pencere henüz tam kurulmadı: sonraki yerleşimde tekrar denenir

        if (!changed) return;

        Array.Copy(rects, _liquidRects, rects.Length);
        _liquidW = w;
        _liquidH = h;
        fx.Size = new Point(w, h);
        fx.SetRects(rects);
        ApplyPanelRadius();
    }
}
