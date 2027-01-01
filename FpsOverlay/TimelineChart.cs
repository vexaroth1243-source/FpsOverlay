using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace FpsOverlay;

/// <summary>Zaman çizgisi grafiğindeki tek bir seri. Değer yoksa -1.</summary>
public sealed class ChartSeries
{
    public string Name { get; init; } = "";
    public int[] Values { get; init; } = Array.Empty<int>();

    /// <summary>Bir değerin kapladığı süre (sn).</summary>
    public double StepSec { get; init; } = 1;

    public Color Color { get; init; } = Colors.White;
    public double Thickness { get; init; } = 2;
    public double Opacity { get; init; } = 1;

    /// <summary>Çizginin altını yumuşak renkle doldur.</summary>
    public bool Area { get; init; }

    public bool Dashed { get; init; }

    /// <summary>Fareyle üzerine gelince değeri baloncukta göster.</summary>
    public bool InTooltip { get; init; } = true;
}

/// <summary>
/// Hafif çizgi grafik: ızgara, eksen yazıları, isteğe bağlı kılavuz çizgi ve fareyle üzerine gelince
/// değerleri gösteren dikey çizgi. Birden çok seri aynı zaman ekseninde çizilir (karşılaştırma için).
/// </summary>
public sealed class TimelineChart : FrameworkElement
{
    private const double PadL = 40, PadR = 8, PadT = 8, PadB = 22;
    private static readonly Typeface Face = new("Segoe UI");
    private static readonly Pen GridPen = MakePen(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
    private static readonly Brush LabelBrush = Frozen(Color.FromRgb(0x9A, 0xA0, 0xA6));

    private List<ChartSeries> _series = new();
    private string _unit = "";
    private double? _guide;
    private string _guideText = "";
    private double _yMin, _yMax = 1, _tick = 1, _spanSec;
    private double _hoverX = -1;

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Pen MakePen(Color c)
    {
        var p = new Pen(Frozen(c), 1);
        p.Freeze();
        return p;
    }

    /// <summary>
    /// Grafiği doldurur.
    /// <paramref name="min"/> / <paramref name="max"/>: sabit eksen sınırları (null: otomatik, alt sınır 0).
    /// <paramref name="floorMin"/>: alt sınır verinin en düşüğüne göre yukarı çekilir (sıcaklık gibi).
    /// <paramref name="guide"/>: yatay kılavuz çizgi (ör. 60 FPS ya da uyarı eşiği).
    /// </summary>
    public void SetData(IEnumerable<ChartSeries> series, string unit, double? min = null, double? max = null,
                        bool floorMin = false, double? guide = null, string guideText = "")
    {
        _series = series.Where(s => s.Values.Length > 0).ToList();
        _unit = unit;
        _guide = guide;
        _guideText = guideText;
        _hoverX = -1;

        _spanSec = _series.Count == 0 ? 0 : _series.Max(s => s.Values.Length * s.StepSec);

        double lo = double.MaxValue, hi = double.MinValue;
        foreach (var s in _series)
            foreach (int v in s.Values)
            {
                if (v < 0) continue;
                if (v < lo) lo = v;
                if (v > hi) hi = v;
            }

        if (hi < lo)
        {
            _series.Clear();   // hiç değer yok
            InvalidateVisual();
            return;
        }

        double top = Math.Max(hi, guide ?? double.MinValue);
        _yMin = min ?? (floorMin ? Math.Max(0, Math.Floor((Math.Min(lo, guide ?? lo) - 5) / 10) * 10) : 0);

        if (max is { } fixedMax)
        {
            _yMax = fixedMax;
        }
        else
        {
            double rawStep = NiceStep((top - _yMin) * 1.1 / 4);
            _yMax = _yMin + Math.Ceiling((top - _yMin) * 1.04 / rawStep) * rawStep;
        }
        if (_yMax <= _yMin) _yMax = _yMin + 1;
        _tick = NiceStep((_yMax - _yMin) / 4);

        InvalidateVisual();
    }

    private static double NiceStep(double raw)
    {
        if (raw <= 0) return 1;
        double p = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double f = raw / p;
        double n = f <= 1 ? 1 : f <= 2 ? 2 : f <= 2.5 ? 2.5 : f <= 5 ? 5 : 10;
        return n * p;
    }

    private static string Clock(double sec)
    {
        int s = (int)Math.Round(sec);
        int h = s / 3600, m = s % 3600 / 60, ss = s % 60;
        return h > 0
            ? h.ToString(CultureInfo.InvariantCulture) + ":" + m.ToString("00", CultureInfo.InvariantCulture) + ":" + ss.ToString("00", CultureInfo.InvariantCulture)
            : m.ToString(CultureInfo.InvariantCulture) + ":" + ss.ToString("00", CultureInfo.InvariantCulture);
    }

    private FormattedText Text(string s, double size, Brush brush, double dpi, FontWeight? weight = null) =>
        new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            weight is { } w ? new Typeface(Face.FontFamily, FontStyles.Normal, w, FontStretches.Normal) : Face,
            size, brush, dpi);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        _hoverX = e.GetPosition(this).X;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hoverX = -1;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, Math.Max(w, 0), Math.Max(h, 0)));   // fare olayları için
        if (w < 80 || h < 50) return;

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var plot = new Rect(PadL, PadT, w - PadL - PadR, h - PadT - PadB);

        if (_series.Count == 0)
        {
            var none = Text("Bu oturum için çizgi verisi yok", 12, LabelBrush, dpi);
            dc.DrawText(none, new Point((w - none.Width) / 2, (h - none.Height) / 2));
            return;
        }

        double Y(double v) => plot.Bottom - (v - _yMin) / (_yMax - _yMin) * plot.Height;
        double X(double t) => plot.Left + (_spanSec <= 0 ? 0 : t / _spanSec * plot.Width);

        // Yatay ızgara ve sol eksen değerleri
        for (double v = _yMin; v <= _yMax + _tick * 0.001; v += _tick)
        {
            double y = Y(v);
            dc.DrawLine(GridPen, new Point(plot.Left, y), new Point(plot.Right, y));
            var lbl = Text(v.ToString("0.##", CultureInfo.InvariantCulture), 10, LabelBrush, dpi);
            dc.DrawText(lbl, new Point(plot.Left - 6 - lbl.Width, y - lbl.Height / 2));
        }

        // Alt eksen: süre
        const int xTicks = 4;
        for (int i = 0; i <= xTicks; i++)
        {
            double t = _spanSec * i / xTicks;
            var lbl = Text(Clock(t), 10, LabelBrush, dpi);
            double x = X(t) - lbl.Width / 2;
            x = Math.Clamp(x, plot.Left - 4, plot.Right - lbl.Width + 4);
            dc.DrawText(lbl, new Point(x, plot.Bottom + 5));
        }

        // Kılavuz çizgi (ör. 60 FPS ya da sıcaklık eşiği)
        if (_guide is { } g && g >= _yMin && g <= _yMax)
        {
            var pen = new Pen(Frozen(Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF)), 1) { DashStyle = DashStyles.Dash };
            double gy = Y(g);
            dc.DrawLine(pen, new Point(plot.Left, gy), new Point(plot.Right, gy));
            if (_guideText.Length > 0)
            {
                var gl = Text(_guideText, 10, LabelBrush, dpi);
                dc.DrawText(gl, new Point(plot.Right - gl.Width - 2, gy - gl.Height - 1));
            }
        }

        // Seriler
        foreach (var s in _series)
        {
            var runs = Runs(s, X, Y);
            var c = s.Color;

            if (s.Area)
            {
                var area = new StreamGeometry();
                using (var ctx = area.Open())
                {
                    foreach (var run in runs)
                    {
                        if (run.Count < 2) continue;
                        ctx.BeginFigure(new Point(run[0].X, plot.Bottom), true, true);
                        ctx.LineTo(run[0], false, false);
                        ctx.PolyLineTo(run.Skip(1).ToList(), false, false);
                        ctx.LineTo(new Point(run[^1].X, plot.Bottom), false, false);
                    }
                }
                area.Freeze();
                var fill = new LinearGradientBrush(Color.FromArgb(0x50, c.R, c.G, c.B), Color.FromArgb(0x00, c.R, c.G, c.B), 90);
                fill.Freeze();
                dc.DrawGeometry(fill, null, area);
            }

            var brush = new SolidColorBrush(c) { Opacity = s.Opacity };
            brush.Freeze();
            var linePen = new Pen(brush, s.Thickness)
            {
                LineJoin = PenLineJoin.Round,
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            if (s.Dashed) linePen.DashStyle = DashStyles.Dash;
            linePen.Freeze();

            var line = new StreamGeometry();
            using (var ctx = line.Open())
            {
                foreach (var run in runs)
                {
                    if (run.Count < 2) continue;
                    ctx.BeginFigure(run[0], false, false);
                    ctx.PolyLineTo(run.Skip(1).ToList(), true, true);
                }
            }
            line.Freeze();
            dc.DrawGeometry(null, linePen, line);

            foreach (var run in runs)
                if (run.Count == 1) dc.DrawEllipse(brush, null, run[0], s.Thickness, s.Thickness);   // tek başına kalan nokta
        }

        DrawHover(dc, plot, dpi, X, Y);
    }

    /// <summary>Değeri olan ardışık noktaları parçalara ayırır (boşluklarda çizgi kopar).</summary>
    private static List<List<Point>> Runs(ChartSeries s, Func<double, double> x, Func<double, double> y)
    {
        var runs = new List<List<Point>>();
        List<Point>? cur = null;
        for (int i = 0; i < s.Values.Length; i++)
        {
            int v = s.Values[i];
            if (v < 0)
            {
                cur = null;
                continue;
            }
            if (cur == null)
            {
                cur = new List<Point>();
                runs.Add(cur);
            }
            cur.Add(new Point(x((i + 0.5) * s.StepSec), y(v)));
        }
        return runs;
    }

    private void DrawHover(DrawingContext dc, Rect plot, double dpi, Func<double, double> X, Func<double, double> Y)
    {
        if (_hoverX < plot.Left || _hoverX > plot.Right || _spanSec <= 0) return;

        double t = (_hoverX - plot.Left) / plot.Width * _spanSec;
        var rows = new List<(string Text, Color Color)>();
        var dots = new List<(Point P, Color C)>();

        foreach (var s in _series)
        {
            if (!s.InTooltip) continue;
            int idx = (int)(t / s.StepSec);
            if (idx < 0 || idx >= s.Values.Length || s.Values[idx] < 0) continue;
            rows.Add((s.Name + "  " + s.Values[idx].ToString(CultureInfo.InvariantCulture) + _unit, s.Color));
            dots.Add((new Point(X((idx + 0.5) * s.StepSec), Y(s.Values[idx])), s.Color));
        }
        if (rows.Count == 0) return;

        var vline = new Pen(Frozen(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)), 1);
        dc.DrawLine(vline, new Point(_hoverX, plot.Top), new Point(_hoverX, plot.Bottom));
        foreach (var (p, c) in dots)
            dc.DrawEllipse(Frozen(c), new Pen(Frozen(Color.FromRgb(0x14, 0x16, 0x1A)), 1.5), p, 3.5, 3.5);

        // Baloncuk
        var head = Text(Clock(t), 11, LabelBrush, dpi);
        var texts = rows.Select(r => Text(r.Text, 12, Brushes.White, dpi, FontWeights.SemiBold)).ToList();
        double bw = Math.Max(head.Width, texts.Max(x => x.Width + 14)) + 20;
        double bh = 10 + head.Height + texts.Sum(x => x.Height + 2) + 8;

        double bx = _hoverX + 14;
        if (bx + bw > plot.Right) bx = _hoverX - 14 - bw;
        bx = Math.Max(plot.Left, bx);
        double by = plot.Top + 4;

        dc.DrawRoundedRectangle(Frozen(Color.FromArgb(0xE8, 0x10, 0x12, 0x16)), MakePen(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
                                new Rect(bx, by, bw, bh), 8, 8);
        dc.DrawText(head, new Point(bx + 10, by + 6));

        double ty = by + 6 + head.Height + 2;
        for (int i = 0; i < texts.Count; i++)
        {
            dc.DrawEllipse(Frozen(rows[i].Color), null, new Point(bx + 14, ty + texts[i].Height / 2), 3, 3);
            dc.DrawText(texts[i], new Point(bx + 24, ty));
            ty += texts[i].Height + 2;
        }
    }
}
