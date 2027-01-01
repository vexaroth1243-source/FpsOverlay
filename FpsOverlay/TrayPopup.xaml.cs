using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using FpsOverlay.Monitors;

namespace FpsOverlay;

/// <summary>
/// Tepsi simgesine sağ tıklayınca açılan küçük cam pencere.
/// Ana pencerenin arka plan moduna (cam / gradyan / düz / görsel) uyar ve
/// katman (gösterge) ayarlarını doğrudan değiştirmeyi sağlar.
/// </summary>
public partial class TrayPopup : Window
{
    private static readonly SolidColorBrush GreenBrush = MakeFrozen(Color.FromRgb(0x36, 0xB6, 0x4F));
    private static readonly SolidColorBrush RedBrush = MakeFrozen(Color.FromRgb(0xE5, 0x48, 0x3E));
    private static readonly SolidColorBrush GrayBrush = MakeFrozen(Color.FromRgb(0x6E, 0x76, 0x81));
    private static readonly SolidColorBrush SolidBg = MakeFrozen(Color.FromRgb(0x0F, 0x11, 0x14));

    private readonly ControlWindow _owner;
    private readonly Settings _s;
    private bool _loading = true;
    private bool _closed;
    private long _shownAt = Environment.TickCount64;
    private IntPtr _hwnd;
    private readonly DispatcherTimer _liveTimer;

    public TrayPopup(ControlWindow owner)
    {
        InitializeComponent();
        _owner = owner;
        _s = owner.Settings;

        LoadUi();
        RefreshState();
        _owner.OverlayStateChanged += RefreshState;
        _loading = false;

        // Canlı FPS: pencere açıkken yarım saniyede bir yenilenir, kapanınca durur
        _liveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _liveTimer.Tick += (_, _) => UpdateLive();
        _liveTimer.Start();
        UpdateLive();

        // Boyutu önceden ölçüp imlecin yanına yerleştir; pencere görünürken zıplamasın
        Surface.Measure(new Size(Width, double.PositiveInfinity));
        PositionNearCursor(Surface.DesiredSize.Height);
    }

    private static SolidColorBrush MakeFrozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    // --- Yerleşim ve arka plan ---
    private void PositionNearCursor(double height)
    {
        var cursor = System.Windows.Forms.Cursor.Position;                       // piksel
        var work = System.Windows.Forms.Screen.FromPoint(cursor).WorkingArea;    // piksel
        var dpi = VisualTreeHelper.GetDpi(Surface);
        double sx = dpi.DpiScaleX, sy = dpi.DpiScaleY;

        double left = work.Left / sx, top = work.Top / sy;
        double right = work.Right / sx, bottom = work.Bottom / sy;
        double cx = cursor.X / sx, cy = cursor.Y / sy;
        const double margin = 12;

        // Yatayda imlecin ortasına, dikeyde imlecin üstüne; çalışma alanının içinde kal
        Left = Math.Clamp(cx - Width / 2, left + margin, Math.Max(left + margin, right - Width - margin));
        Top = Math.Clamp(cy - height - margin, top + margin, Math.Max(top + margin, bottom - height - margin));
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        Backdrop.Prepare(_hwnd, roundCorners: true);
        ApplyBackground();
    }

    /// <summary>Ana pencerenin seçili arka plan moduyla aynısını uygular.</summary>
    private void ApplyBackground()
    {
        string mode = _s.BackgroundMode;
        if (mode == "liquid") mode = "gradient";   // sıvı cam yalnızca ana pencerede
        ImageSource? img = mode == "image" ? _owner.BackgroundImage : null;
        if (mode == "image" && img == null) mode = "gradient";

        bool wantGlass = mode == "glass";
        bool glass = wantGlass && Backdrop.Set(_hwnd, true);
        if (!glass) Backdrop.Set(_hwnd, false);
        if (wantGlass && !glass) mode = "gradient";

        Background = glass ? Brushes.Transparent : SolidBg;
        SceneBase.Visibility = glass ? Visibility.Collapsed : Visibility.Visible;
        DefaultScene.Visibility = mode == "gradient" ? Visibility.Visible : Visibility.Collapsed;
        BgImageHost.Visibility = mode == "image" ? Visibility.Visible : Visibility.Collapsed;

        if (img != null)
        {
            BgImage.Source = img;
            BgBlur.Radius = _s.BgBlur;
            BgDim.Opacity = _s.BgDim;
        }
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _shownAt = Environment.TickCount64;
        Activate();

        // Yumuşak giriş: hafifçe belirip yukarı kayar
        Card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)));
        CardShift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(240))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
    }

    // --- Kapanma ---
    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (_closed) return;

        if (Environment.TickCount64 - _shownAt > 300)
        {
            Close();
            return;
        }

        // Açılış anındaki odak oynaşması olabilir: biraz bekle, hâlâ aktif değilse kapat
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!_closed && !IsActive) Close();
        };
        timer.Start();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _liveTimer.Stop();
        _owner.OverlayStateChanged -= RefreshState;
        base.OnClosed(e);

        // Ana penceredeki kontroller de yaptığımız değişiklikleri göstersin
        try { _owner.SyncFromSettings(); }
        catch { /* uygulama kapanırken sorun değil */ }
    }

    private static readonly SolidColorBrush FpsGreen = MakeFrozen(Color.FromRgb(0x46, 0xD3, 0x6A));
    private static readonly SolidColorBrush FpsYellow = MakeFrozen(Color.FromRgb(0xFD, 0xAA, 0x3D));
    private static readonly SolidColorBrush FpsRed = MakeFrozen(Color.FromRgb(0xFF, 0x5A, 0x4F));

    /// <summary>Başlıktaki canlı FPS kutusunu günceller (oyun yoksa gizler).</summary>
    private void UpdateLive()
    {
        if (_closed) return;
        double? fps = _owner.LiveFps;
        if (fps is not { } v)
        {
            LivePill.Visibility = Visibility.Collapsed;
            return;
        }

        LivePill.Visibility = Visibility.Visible;
        LiveFpsText.Text = v.ToString("0", Fmt.Tr);
        LiveFpsText.Foreground = v >= 55 ? FpsGreen : v >= 30 ? FpsYellow : FpsRed;
        LiveGameText.Text = _owner.LiveFpsProcess ?? "FPS";
    }

    // --- Arayüz durumu ---
    private void LoadUi()
    {
        foreach (var rb in PositionGrid.Children.OfType<RadioButton>())
            rb.IsChecked = (string)rb.Tag == _s.EffPosition;

        OpacitySlider.Value = _s.Opacity;
        ScaleSlider.Value = _s.Scale;
        OpacityValue.Text = $"{_s.Opacity * 100:0}%";
        ScaleValue.Text = $"{_s.Scale * 100:0}%";

        foreach (var cb in new[] { GrpFps, GrpCpu, GrpGpu, GrpRam })
            cb.IsChecked = Metrics.InGroup((string)cb.Tag).Any(m => _s.IsOn(m.Key));

        ClickThroughSwitch.IsChecked = _s.ClickThrough;
    }

    private void RefreshState()
    {
        bool running = _owner.OverlayRunning;
        ToggleButton.Content = running ? "■  Göstergeyi durdur" : "▶  Göstergeyi başlat";
        ToggleButton.Background = running ? RedBrush : GreenBrush;
        StatusDot.Fill = running ? GreenBrush : GrayBrush;
        StatusText.Text = running ? "Gösterge çalışıyor" : "Gösterge kapalı";
        MainButton.Content = _owner.MainWindowVisible ? "Ana pencereyi gizle" : "Ana pencereyi göster";
    }

    // --- Olaylar ---
    private void Toggle_Click(object sender, RoutedEventArgs e)
    {
        _owner.ToggleOverlay();
        RefreshState();
    }

    private void Position_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _s.EffPosition = (string)((RadioButton)sender).Tag;
        _owner.OverlaySettingsChanged();
    }

    private void Opacity_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _s.Opacity = e.NewValue;
        OpacityValue.Text = $"{_s.Opacity * 100:0}%";
        _owner.OverlaySettingsChanged();
    }

    private void Scale_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _s.Scale = e.NewValue;
        ScaleValue.Text = $"{_s.Scale * 100:0}%";
        _owner.OverlaySettingsChanged();
    }

    private void Group_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var cb = (CheckBox)sender;
        bool on = cb.IsChecked == true;
        foreach (var def in Metrics.InGroup((string)cb.Tag))
            _s.SetOn(def.Key, on);
        _owner.OverlaySettingsChanged();
    }

    private void ClickThrough_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _s.ClickThrough = ClickThroughSwitch.IsChecked == true;
        _owner.OverlaySettingsChanged();
    }

    private void Main_Click(object sender, RoutedEventArgs e)
    {
        Close();
        _owner.ToggleMainWindow();
    }

    private void Shot_Click(object sender, RoutedEventArgs e)
    {
        Close();
        _owner.ScreenshotFromTray();
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        Close();
        _owner.ExitApplication();
    }
}
