using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using FpsOverlay.Monitors;

namespace FpsOverlay;

public partial class OverlayWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x20;
    private const int WS_EX_TOOLWINDOW = 0x80;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WM_HOTKEY = 0x0312;
    private const int HOTKEY_ID = 1;
    private const uint MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_NOREPEAT = 0x4000;
    private const uint VK_F10 = 0x79;

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int value);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private static readonly SolidColorBrush Green = Frozen("#46D36A");
    private static readonly SolidColorBrush Yellow = Frozen("#FDAA3D");
    private static readonly SolidColorBrush Red = Frozen("#FF5A4F");
    private static readonly SolidColorBrush Gray = Frozen("#8B949E");

    // Sıcaklık değerleri: eşik aşılınca yumuşakça kırmızıya kayar (CPU ve GPU ayrı ayrı)
    private static readonly Color NormalText = Color.FromRgb(0xE6, 0xED, 0xF3);
    private readonly SolidColorBrush _cpuTempBrush = new(NormalText);
    private readonly SolidColorBrush _gpuTempBrush = new(NormalText);
    private bool _cpuHot, _gpuHot;

    private readonly Settings _s;
    private readonly SamplingService _svc;
    private IntPtr _hwnd;

    /// <summary>Kısayol tuşuyla tıklama geçirme değişince kontrol panelini bilgilendirir.</summary>
    public event Action? ClickThroughToggled;
    /// <summary>Gösterge fareyle sürüklenip konum değişince tetiklenir.</summary>
    public event Action? PositionChanged;

    public OverlayWindow(Settings settings, SamplingService service)
    {
        _s = settings;
        _svc = service;
        InitializeComponent();

        _svc.Updated += Render;
        Loaded += (_, _) => ApplySettings();
        Closed += (_, _) =>
        {
            _svc.Updated -= Render;
            UnregisterHotKey(_hwnd, HOTKEY_ID);
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;

        // Görev çubuğu/Alt+Tab'da görünmesin, odağı çalmasın
        int ex = GetWindowLong(_hwnd, GWL_EXSTYLE);
        SetWindowLong(_hwnd, GWL_EXSTYLE, ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);

        RegisterHotKey(_hwnd, HOTKEY_ID, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, VK_F10);
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
        {
            ToggleClickThrough();
            handled = true;
        }
        return IntPtr.Zero;
    }

    /// <summary>Kontrol panelinden bir ayar değişince çağrılır; anında uygulanır.</summary>
    public void ApplySettings()
    {
        Opacity = _s.Opacity;
        ScaleT.ScaleX = ScaleT.ScaleY = _s.Scale;
        SetClickThrough(_s.ClickThrough);
        ApplyLayout();

        if (_s.EffPosition == "custom")
        {
            Left = _s.EffLeft;
            Top = _s.EffTop;
        }
        else
        {
            Snap(_s.EffPosition);
        }
        Render();
    }

    private static string N(double v, string f) => v.ToString(f, Fmt.Tr);
    private static string Pct(double? v) => v is { } x ? N(x, "0") + "%" : "--";
    private static string Temp(double? v) => v is { } x ? N(x, "0") + "°C" : "--";

    private void Render()
    {
        // FPS satırı
        var fp = new List<string>();
        Brush fpsBrush = Gray;
        if (_s.IsOn("fps") || _s.IsOn("frametime") || _s.IsOn("fps1"))
        {
            if (!_svc.FpsAvailable)
            {
                fp.Add("FPS yok");
            }
            else
            {
                double? fps = _svc.Get("fps");
                if (_s.IsOn("fps")) fp.Add(fps is { } a ? "FPS " + N(a, "0") : "FPS --");
                if (_s.IsOn("frametime")) fp.Add(_svc.Get("frametime") is { } b ? N(b, "0.0") + "ms" : "--ms");
                if (_s.IsOn("fps1")) fp.Add(_svc.Get("fps1") is { } c ? "1% " + N(c, "0") : "1% --");
                if (fps is { } d) fpsBrush = d >= 55 ? Green : d >= 30 ? Yellow : Red;
            }
        }

        // CPU satırı (sıcaklık parçası uyarıda kırmızıya döner)
        var cp = new List<(string Text, Brush? Hot)>();
        if (_s.IsOn("cpu_load")) cp.Add((Pct(_svc.Get("cpu_load")), null));
        double? cpuTemp = _s.IsOn("cpu_temp") ? _svc.Get("cpu_temp") : null;
        if (_s.IsOn("cpu_temp")) cp.Add((Temp(cpuTemp), _cpuTempBrush));
        if (_s.IsOn("cpu_clock")) cp.Add((_svc.Get("cpu_clock") is { } ck ? N(ck, "0.0") + "GHz" : "--", null));
        UpdateHot(ref _cpuHot, _cpuTempBrush, Alerts.Next(_cpuHot, cpuTemp, _s.WarnFor("cpu_temp")));

        // GPU satırı
        var gp = new List<(string Text, Brush? Hot)>();
        if (_s.IsOn("gpu_load")) gp.Add((Pct(_svc.Get("gpu_load")), null));
        double? gpuTemp = _s.IsOn("gpu_temp") ? _svc.Get("gpu_temp") : null;
        if (_s.IsOn("gpu_temp")) gp.Add((Temp(gpuTemp), _gpuTempBrush));
        if (_s.IsOn("gpu_power")) gp.Add((_svc.Get("gpu_power") is { } w ? N(w, "0") + "W" : "--", null));
        if (_s.IsOn("gpu_vram")) gp.Add((_svc.Get("gpu_vram") is { } vr ? "VRAM " + N(vr, "0.0") + "G" : "VRAM --", null));
        UpdateHot(ref _gpuHot, _gpuTempBrush, Alerts.Next(_gpuHot, gpuTemp, _s.WarnFor("gpu_temp")));

        // RAM satırı
        string? ram = null;
        if (_s.IsOn("ram_used"))
        {
            double? used = _svc.Get("ram_used");
            double? total = _svc.RamTotalGb;
            ram = used is { } u
                ? "RAM " + N(u, "0.0") + (total is { } t ? "/" + N(t, "0") : "") + "G"
                : "RAM --";
        }

        SetLine(FpsText, fp.Count > 0 ? string.Join("  ", fp) : null);
        FpsText.Foreground = fpsBrush;
        RenderGraph(fpsBrush);
        SetRuns(CpuText, "CPU ", cp);
        SetRuns(GpuText, "GPU ", gp);
        SetLine(RamText, ram);

        // Hiçbir değer seçilmediyse küçük bir ipucu göster
        if (fp.Count == 0 && cp.Count == 0 && gp.Count == 0 && ram == null)
        {
            SetLine(FpsText, "Değer seçilmedi");
            FpsText.Foreground = Gray;
        }
    }

    /// <summary>"Dikey liste" ya da "yatay şerit" düzenini uygular.</summary>
    private void ApplyLayout()
    {
        bool strip = _s.OverlayLayout == "strip";
        Root.Orientation = strip ? Orientation.Horizontal : Orientation.Vertical;

        // Şeritte satırlar yan yana dizilir; sondaki boşluk kenar boşluğuyla dengelenir
        var gap = strip ? new Thickness(0, 0, 16, 0) : new Thickness(0);
        foreach (var tb in new[] { FpsText, CpuText, GpuText, RamText }) tb.Margin = gap;
        Root.Margin = strip ? new Thickness(0, 0, -16, 0) : new Thickness(0);
        FpsText.VerticalAlignment = VerticalAlignment.Center;
        GraphHost.Margin = strip ? new Thickness(0, 0, 16, 0) : new Thickness(0, 6, 0, 0);
        GraphHost.VerticalAlignment = VerticalAlignment.Center;
    }

    /// <summary>Son ~30 sn kare süresini (ms) küçük bir çizgi olarak çizer.</summary>
    private void RenderGraph(Brush lineBrush)
    {
        var vals = _s.OverlayGraph && _svc.FpsAvailable
            ? _svc.History("frametime").Where(v => v.HasValue).Select(v => v.GetValueOrDefault()).ToList()
            : new List<double>();

        if (vals.Count < 2)
        {
            GraphHost.Visibility = Visibility.Collapsed;
            return;
        }
        GraphHost.Visibility = Visibility.Visible;

        int n = Math.Min(vals.Count, 60);
        var slice = vals.GetRange(vals.Count - n, n);
        double w = GraphHost.Width, h = GraphHost.Height;
        double top = Math.Clamp(slice.Max() * 1.15, 25, 120);   // en az 25 ms: küçük dalgalanma abartılmasın

        var pts = new PointCollection(n);
        for (int i = 0; i < n; i++)
        {
            double y = h - 1 - Math.Min(slice[i], top) / top * (h - 2);
            pts.Add(new Point(i * w / (n - 1), y));
        }
        FtLine.Points = pts;
        FtLine.Stroke = lineBrush;
    }

    /// <summary>Eşik aşılınca/altına inince sıcaklık rengini yumuşakça kaydırır.</summary>
    private static void UpdateHot(ref bool state, SolidColorBrush brush, bool hot)
    {
        if (hot == state) return;
        state = hot;
        brush.BeginAnimation(SolidColorBrush.ColorProperty,
            new ColorAnimation(hot ? Alerts.Hot : NormalText, TimeSpan.FromMilliseconds(350)));
    }

    /// <summary>Parçaları iki boşlukla birleştirip yazar; sıcaklık parçası kendi (animasyonlu) fırçasını kullanır.</summary>
    private static void SetRuns(TextBlock tb, string prefix, List<(string Text, Brush? Hot)> parts)
    {
        if (parts.Count == 0)
        {
            tb.Visibility = Visibility.Collapsed;
            return;
        }
        tb.Visibility = Visibility.Visible;

        // Metin değişmediyse parçaları yeniden kurma (renk animasyonu fırçadan zaten akıyor)
        string key = prefix + string.Join("|", parts.Select(p => p.Text));
        if ((tb.Tag as string) == key) return;
        tb.Tag = key;

        tb.Inlines.Clear();
        tb.Inlines.Add(new Run(prefix));
        for (int i = 0; i < parts.Count; i++)
        {
            if (i > 0) tb.Inlines.Add(new Run("  "));
            var run = new Run(parts[i].Text);
            if (parts[i].Hot != null) run.Foreground = parts[i].Hot;
            tb.Inlines.Add(run);
        }
    }

    private static void SetLine(TextBlock tb, string? text)
    {
        tb.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
        if (text != null) tb.Text = text;
    }

    private static SolidColorBrush Frozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    // --- Konum ---
    private void Snap(string code)
    {
        if (code.Length != 2) return;
        const double m = 8;
        var wa = SystemParameters.WorkArea;
        char v = code[0], h = code[1];   // v: T/M/B  h: L/C/R

        Left = h == 'L' ? wa.Left + m
             : h == 'R' ? wa.Right - ActualWidth - m
             : wa.Left + (wa.Width - ActualWidth) / 2;
        Top = v == 'T' ? wa.Top + m
            : v == 'B' ? wa.Bottom - ActualHeight - m
            : wa.Top + (wa.Height - ActualHeight) / 2;
    }

    // Satırlar değişince pencere boyutu değişir; yaslı konumu korumak için yeniden yasla
    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_s.EffPosition != "custom") Snap(_s.EffPosition);
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        double l = Left, t = Top;
        DragMove();
        if (Math.Abs(Left - l) > 1 || Math.Abs(Top - t) > 1)
        {
            _s.EffPosition = "custom";
            _s.EffLeft = Left;
            _s.EffTop = Top;
            _s.Save();
            PositionChanged?.Invoke();
        }
    }

    // --- Tıklamayı geçirme ---
    private void SetClickThrough(bool on)
    {
        if (_hwnd == IntPtr.Zero) return;
        int ex = GetWindowLong(_hwnd, GWL_EXSTYLE);
        ex = on ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT;
        SetWindowLong(_hwnd, GWL_EXSTYLE, ex);
    }

    private void ToggleClickThrough()
    {
        _s.ClickThrough = !_s.ClickThrough;
        SetClickThrough(_s.ClickThrough);
        _s.Save();
        ClickThroughToggled?.Invoke();
    }

    private void ClickThrough_Click(object sender, RoutedEventArgs e) => ToggleClickThrough();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
