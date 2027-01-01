using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using FpsOverlay.Monitors;

namespace FpsOverlay;

public partial class MetricCard : UserControl
{
    private static readonly Color MutedColor = Color.FromRgb(0x6B, 0x70, 0x76);
    private static readonly SolidColorBrush Gray = Frozen(Color.FromRgb(0x9A, 0xA0, 0xA6));

    private readonly SolidColorBrush _accent;                 // "+" düğmesi için sabit vurgu rengi
    private readonly SolidColorBrush _live;                   // çizgi/halka/nokta: uyarıda kırmızıya kayar
    private readonly SolidColorBrush _valueBrush = new(MutedColor);
    private readonly GradientStop _fillTop, _fillBottom;
    private bool _hasValue, _alertOn, _skeleton;
    private readonly long _born = Environment.TickCount64;   // iskelet yalnızca ilk saniyelerde gösterilir
    private double _lastSweep = -1;
    private double?[] _hist = Array.Empty<double?>();
    private double _max = 1;

    public MetricDef Def { get; }

    /// <summary>"+" düğmesine basılınca tetiklenir; parametre metrik anahtarıdır.</summary>
    public event Action<string>? OverlayToggled;

    // Halka doluluğu (0..1). Animasyonla yumuşakça değişir.
    public static readonly DependencyProperty RingFractionProperty =
        DependencyProperty.Register(nameof(RingFraction), typeof(double), typeof(MetricCard),
            new PropertyMetadata(0.0, (d, e) => ((MetricCard)d).DrawRing((double)e.NewValue)));

    public double RingFraction
    {
        get => (double)GetValue(RingFractionProperty);
        set => SetValue(RingFractionProperty, value);
    }

    // Ekranda gösterilen sayı. Yeni değere akarak geçer (anlık atlamaz).
    public static readonly DependencyProperty DisplayValueProperty =
        DependencyProperty.Register(nameof(DisplayValue), typeof(double), typeof(MetricCard),
            new PropertyMetadata(0.0, (d, e) => ((MetricCard)d).UpdateValueText((double)e.NewValue)));

    public double DisplayValue
    {
        get => (double)GetValue(DisplayValueProperty);
        set => SetValue(DisplayValueProperty, value);
    }

    // Uyarı düzeyi (0 = normal, 1 = tam kırmızı). Animasyonla yumuşakça değişir.
    public static readonly DependencyProperty AlertProperty =
        DependencyProperty.Register(nameof(Alert), typeof(double), typeof(MetricCard),
            new PropertyMetadata(0.0, (d, e) => ((MetricCard)d).ApplyAlert((double)e.NewValue)));

    public double Alert
    {
        get => (double)GetValue(AlertProperty);
        set => SetValue(AlertProperty, value);
    }

    public MetricCard(MetricDef def)
    {
        InitializeComponent();
        Def = def;
        TitleText.Text = def.Title;
        UnitText.Text = def.Unit;

        _accent = Frozen(def.Accent);
        _live = new SolidColorBrush(def.Accent);

        // Alta doğru sönen yumuşak dolgu (uyarıda renk değişebilsin diye dondurulmaz)
        var fill = new LinearGradientBrush(
            Color.FromArgb(0x80, def.Accent.R, def.Accent.G, def.Accent.B),
            Color.FromArgb(0x06, def.Accent.R, def.Accent.G, def.Accent.B), 90);
        _fillTop = fill.GradientStops[0];
        _fillBottom = fill.GradientStops[1];
        AreaPath.Fill = fill;

        LinePath.Stroke = _live;
        RingFg.Stroke = _live;
        LastDot.Fill = _live;
        HoverDot.Fill = _live;
        RingBg.Data = Arc(23, 23, 19, 135, 270);
        ValueText.Foreground = _valueBrush;
        SetOverlayOn(false);
    }

    public void SetOverlayOn(bool on)
    {
        PlusButton.Content = on ? "✓" : "+";
        PlusButton.Foreground = on ? _accent : Gray;
        PlusButton.ToolTip = on ? "Göstergeden kaldır" : "Göstergede göster";
    }

    /// <param name="warnAt">Sıcaklık uyarı eşiği; null ise bu kart için uyarı yok.</param>
    public void SetData(double? value, double?[] history, double max, double? warnAt = null)
    {
        _hist = history;
        _max = max > 0 ? max : 1;

        if (value is { } v)
        {
            if (!_hasValue)
            {
                // İlk değer (ya da sensör geri geldi): animasyonsuz göster
                _hasValue = true;
                SetSkeleton(false);
                BeginAnimation(DisplayValueProperty, null);
                DisplayValue = v;
                UpdateValueText(v);
                UpdateValueColor();
            }
            else if (Math.Abs(DisplayValue - v) > 1e-6)
            {
                // Sayı yeni değere akar. 30 kare/sn yeter: metin her karede yeniden çizilmesin.
                var count = new DoubleAnimation(v, TimeSpan.FromMilliseconds(380))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                Timeline.SetDesiredFrameRate(count, 30);
                BeginAnimation(DisplayValueProperty, count);
            }

            var anim = new DoubleAnimation(Math.Clamp(v / _max, 0, 1), TimeSpan.FromMilliseconds(500))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            BeginAnimation(RingFractionProperty, anim);
        }
        else
        {
            _hasValue = false;
            BeginAnimation(DisplayValueProperty, null);
            ValueText.Text = "Yok";   // sensör okunamıyorsa sahte değer gösterme
            SetSkeleton(Environment.TickCount64 - _born < 4500);   // ilk anlarda "yükleniyor" görünümü; sonra "Yok"
            UpdateValueColor();
            BeginAnimation(RingFractionProperty, null);
            RingFraction = 0;
            _lastSweep = -1;
            RingFg.Data = Geometry.Empty;
        }

        SetAlert(Alerts.Next(_alertOn, value, warnAt));
        DrawGraph();
    }

    /// <summary>Değer beklenirken soluk, nabız atan iskelet ve grafikte süzülen ışık gösterir.</summary>
    private void SetSkeleton(bool on)
    {
        if (on == _skeleton) return;
        _skeleton = on;

        ValueSkeleton.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        ValueText.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        Shimmer.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

        if (on)
        {
            ValueSkeleton.BeginAnimation(OpacityProperty, new DoubleAnimation(0.45, 1, TimeSpan.FromMilliseconds(800))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
            ShimmerShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-1, 1, TimeSpan.FromMilliseconds(1400))
            {
                RepeatBehavior = RepeatBehavior.Forever
            });
        }
        else
        {
            ValueSkeleton.BeginAnimation(OpacityProperty, null);
            ShimmerShift.BeginAnimation(TranslateTransform.XProperty, null);
        }
    }

    private void UpdateValueText(double v)
    {
        string t = v.ToString(Def.Format, Fmt.Tr);
        if (t != ValueText.Text) ValueText.Text = t;   // yazı değişmediyse yeniden çizdirme
    }

    private void UpdateValueColor() =>
        _valueBrush.Color = _hasValue ? Lerp(Colors.White, Alerts.HotText, Alert) : MutedColor;

    private void SetAlert(bool on)
    {
        if (on == _alertOn) return;
        _alertOn = on;
        BeginAnimation(AlertProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(450))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        });
    }

    private void ApplyAlert(double a)
    {
        Color c = Lerp(Def.Accent, Alerts.Hot, a);
        _live.Color = c;
        _fillTop.Color = Color.FromArgb(0x80, c.R, c.G, c.B);
        _fillBottom.Color = Color.FromArgb(0x06, c.R, c.G, c.B);
        AlertGlow.Opacity = a;
        UpdateValueColor();
    }

    private static Color Lerp(Color x, Color y, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromRgb((byte)(x.R + (y.R - x.R) * t),
                             (byte)(x.G + (y.G - x.G) * t),
                             (byte)(x.B + (y.B - x.B) * t));
    }

    private void Plus_Click(object sender, RoutedEventArgs e) => OverlayToggled?.Invoke(Def.Key);
    private void Graph_SizeChanged(object sender, SizeChangedEventArgs e) => DrawGraph();

    private void DrawRing(double fraction)
    {
        double sweep = 270 * fraction;
        if (Math.Abs(sweep - _lastSweep) < 0.2) return;   // gözle görülmeyen farkta geometriyi yeniden kurma
        _lastSweep = sweep;
        RingFg.Data = Arc(23, 23, 19, 135, sweep);
    }

    // --- Grafik ---
    private const double PadRight = 6;

    private static double Step(double w) => (w - PadRight) / (SamplingService.HistoryLen - 1);

    private double YOf(double v, double h) => h - 6 - Math.Clamp(v / _max, 0, 1) * (h - 16);

    private void DrawGraph()
    {
        double w = GraphCanvas.ActualWidth, h = GraphCanvas.ActualHeight;
        if (w < 8 || h < 20 || _hist.Length == 0)
        {
            AreaPath.Data = Geometry.Empty;
            LinePath.Data = Geometry.Empty;
            LastDot.Visibility = Visibility.Collapsed;
            return;
        }

        double step = Step(w);
        int offset = SamplingService.HistoryLen - _hist.Length;   // en yeni örnek sağda

        var area = new StreamGeometry();
        var line = new StreamGeometry();
        var pts = new List<Point>();

        using (var ca = area.Open())
        using (var cl = line.Open())
        {
            int i = 0;
            while (i < _hist.Length)
            {
                if (_hist[i] is null) { i++; continue; }   // boşluklar çizilmez

                pts.Clear();
                while (i < _hist.Length && _hist[i] is { } val)
                {
                    pts.Add(new Point((offset + i) * step, YOf(val, h)));
                    i++;
                }

                ca.BeginFigure(new Point(pts[0].X, h), true, true);
                ca.LineTo(pts[0], true, false);
                cl.BeginFigure(pts[0], false, false);

                // Catmull-Rom → Bezier: noktalardan geçen yumuşak eğri
                for (int k = 0; k < pts.Count - 1; k++)
                {
                    Point p0 = pts[Math.Max(k - 1, 0)], p1 = pts[k], p2 = pts[k + 1],
                          p3 = pts[Math.Min(k + 2, pts.Count - 1)];
                    var c1 = new Point(p1.X + (p2.X - p0.X) / 6, Math.Clamp(p1.Y + (p2.Y - p0.Y) / 6, 1, h));
                    var c2 = new Point(p2.X - (p3.X - p1.X) / 6, Math.Clamp(p2.Y - (p3.Y - p1.Y) / 6, 1, h));
                    ca.BezierTo(c1, c2, p2, true, true);
                    cl.BezierTo(c1, c2, p2, true, true);
                }
                ca.LineTo(new Point(pts[^1].X, h), true, false);
            }
        }
        area.Freeze();
        line.Freeze();
        AreaPath.Data = area;
        LinePath.Data = line;

        // Son örneğin üstünde küçük nokta
        if (_hist[^1] is { } last)
        {
            Canvas.SetLeft(LastDot, (offset + _hist.Length - 1) * step - 4);
            Canvas.SetTop(LastDot, YOf(last, h) - 4);
            LastDot.Visibility = Visibility.Visible;
        }
        else
        {
            LastDot.Visibility = Visibility.Collapsed;
        }
    }

    // --- Fare üstüne gelince değer baloncuğu ---
    private void Graph_MouseMove(object sender, MouseEventArgs e)
    {
        double w = GraphCanvas.ActualWidth, h = GraphCanvas.ActualHeight;
        if (_hist.Length == 0 || w < 8 || h < 20) { HideHover(); return; }

        double step = Step(w);
        int offset = SamplingService.HistoryLen - _hist.Length;
        int idx = (int)Math.Round(e.GetPosition(GraphCanvas).X / step) - offset;
        if (idx < 0 || idx >= _hist.Length || _hist[idx] is not { } v) { HideHover(); return; }

        double x = (offset + idx) * step, y = YOf(v, h);

        HoverLine.X1 = x; HoverLine.X2 = x;
        HoverLine.Y1 = 0; HoverLine.Y2 = h;
        Canvas.SetLeft(HoverDot, x - 5);
        Canvas.SetTop(HoverDot, y - 5);

        BubbleText.Text = v.ToString(Def.Format, Fmt.Tr) + " " + Def.Unit;
        Bubble.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double bw = Bubble.DesiredSize.Width, bh = Bubble.DesiredSize.Height;
        Canvas.SetLeft(Bubble, Math.Clamp(x - bw / 2, 2, Math.Max(2, w - bw - 2)));
        Canvas.SetTop(Bubble, y - bh - 10 >= 2 ? y - bh - 10 : y + 10);

        if (Bubble.Visibility != Visibility.Visible)
        {
            HoverLine.Visibility = Visibility.Visible;
            HoverDot.Visibility = Visibility.Visible;
            Bubble.Visibility = Visibility.Visible;
            Bubble.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
        }
    }

    private void Graph_MouseLeave(object sender, MouseEventArgs e) => HideHover();

    private void HideHover()
    {
        HoverLine.Visibility = Visibility.Collapsed;
        HoverDot.Visibility = Visibility.Collapsed;
        Bubble.Visibility = Visibility.Collapsed;
    }

    private static Geometry Arc(double cx, double cy, double r, double startDeg, double sweepDeg)
    {
        if (sweepDeg < 0.5) return Geometry.Empty;
        double a0 = startDeg * Math.PI / 180, a1 = (startDeg + sweepDeg) * Math.PI / 180;
        var p0 = new Point(cx + r * Math.Cos(a0), cy + r * Math.Sin(a0));
        var p1 = new Point(cx + r * Math.Cos(a1), cy + r * Math.Sin(a1));

        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(p0, false, false);
            c.ArcTo(p1, new Size(r, r), 0, sweepDeg > 180, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
