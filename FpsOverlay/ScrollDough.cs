using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;

namespace FpsOverlay;

/// <summary>
/// Kaydırma çubuğuna "hamur" efekti ve ek davranışlar verir:
///  - kaydırırken arka kısım kısalır, kütle ön uca toplanıp orası şişer (şişme kaydırma hızına bağlı),
///  - kaydırma bırakılınca yaylanarak eski haline döner,
///  - hızlı kaydırırken çubuk parlar ve vurgu rengine kayar,
///  - kaydırmıyorken çubuk yavaşça kaybolur, kaydırınca / üzerine gelince geri gelir,
///  - çubuğun boş kısmına tıklayınca içerik oraya yumuşakça kayar.
/// Theme.xaml içindeki ScrollBar stili bunu otomatik açar; çubuğun şekli
/// ScrollThumb şablonundaki "Blob" adlı Path'e çizilir.
/// </summary>
public static class ScrollDough
{
    public static readonly DependencyProperty EnabledProperty =
        DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(ScrollDough),
            new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool v) => d.SetValue(EnabledProperty, v);

    // Animasyonun sürdüğü değer: 0 = normal çubuk, 1 = tam "toplanmış" hamur
    private static readonly DependencyProperty SquishProperty =
        DependencyProperty.RegisterAttached("Squish", typeof(double), typeof(ScrollDough),
            new PropertyMetadata(0.0, OnSquishChanged));

    // +1: aşağı kaydırılıyor (ön uç altta), -1: yukarı (ön uç üstte)
    private static readonly DependencyProperty DirectionProperty =
        DependencyProperty.RegisterAttached("Direction", typeof(double), typeof(ScrollDough),
            new PropertyMetadata(1.0));

    private static readonly DependencyProperty HookedProperty =
        DependencyProperty.RegisterAttached("Hooked", typeof(bool), typeof(ScrollDough),
            new PropertyMetadata(false));

    private static readonly DependencyProperty LastTickProperty =
        DependencyProperty.RegisterAttached("LastTick", typeof(long), typeof(ScrollDough),
            new PropertyMetadata(0L));

    private static readonly DependencyProperty SpeedProperty =
        DependencyProperty.RegisterAttached("Speed", typeof(double), typeof(ScrollDough),
            new PropertyMetadata(0.0));

    private static readonly DependencyProperty HideTimerProperty =
        DependencyProperty.RegisterAttached("HideTimer", typeof(DispatcherTimer), typeof(ScrollDough),
            new PropertyMetadata(null));

    private static readonly DependencyProperty BrushProperty =
        DependencyProperty.RegisterAttached("Brush", typeof(SolidColorBrush), typeof(ScrollDough),
            new PropertyMetadata(null));

    // ---- Ayarlar -------------------------------------------------------
    // Şişme (kaydırma hızına bağlı)
    private const double FullSpeed = 600;     // bu hızda (çubuğun piksel/sn hareketi) şişme %100 olur
    private const double MinSwell = 0.08;     // çok yavaş kaydırmada bile görünen en az şişme (0-1)
    private const double SpeedCurve = 0.8;    // <1: yavaşta da belirgin, >1: sadece hızlıda belirgin

    // Şekil
    private const double RestWidth = 3.5;     // normal çubuk kalınlığı (px)
    private const double TailShrink = 0.34;   // arkadan en çok ne kadar kısalsın (boyun oranı)
    private const double TailThin = 0.30;     // kuyruk ucu en çok ne kadar incelsin
    private const double HeadSwell = 0.95;    // ön uç, çubuk alanının ne kadarına kadar şişsin

    // Renk: hızlı kaydırırken beyazdan vurgu rengine kayma
    private const double AccentMix = 0.85;    // 0 = renk değişmesin, 1 = tam turuncu
    private const byte AccentR = 0xFF, AccentG = 0x6A, AccentB = 0x3D;

    // Otomatik gizlenme
    private const int HideDelayMs = 1200;     // kaydırma bitince çubuk kaç ms sonra kaybolsun
    private const int FadeInMs = 120;
    private const int FadeOutMs = 450;
    // --------------------------------------------------------------------

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollBar sb) return;
        sb.ValueChanged -= OnValueChanged;
        sb.Loaded -= OnLoaded;
        sb.MouseEnter -= OnBarMouse;
        sb.MouseLeave -= OnBarMouse;
        sb.IsVisibleChanged -= OnVisibleChanged;
        sb.PreviewMouseLeftButtonDown -= OnBarClick;
        if ((bool)e.NewValue)
        {
            sb.ValueChanged += OnValueChanged;
            sb.Loaded += OnLoaded;
            sb.MouseEnter += OnBarMouse;
            sb.MouseLeave += OnBarMouse;
            sb.IsVisibleChanged += OnVisibleChanged;
            sb.PreviewMouseLeftButtonDown += OnBarClick;
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        var sb = (ScrollBar)sender;
        var thumb = FindThumb(sb);
        if (thumb != null && !(bool)sb.GetValue(HookedProperty))
        {
            sb.SetValue(HookedProperty, true);
            thumb.SizeChanged += (_, _) => Redraw(sb);
            thumb.MouseEnter += (_, _) => Redraw(sb);
            thumb.MouseLeave += (_, _) => Redraw(sb);
            thumb.DragStarted += (_, _) => Redraw(sb);
            thumb.DragCompleted += (_, _) => Redraw(sb);
        }
        Redraw(sb);
        ShowBar(sb);
    }

    private static void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if ((bool)e.NewValue) ShowBar((ScrollBar)sender);
    }

    private static void OnBarMouse(object sender, MouseEventArgs e) => ShowBar((ScrollBar)sender);

    private static Thumb? FindThumb(ScrollBar sb)
    {
        sb.ApplyTemplate();
        return (sb.Template?.FindName("PART_Track", sb) as Track)?.Thumb;
    }

    private static Path? FindBlob(Thumb thumb)
    {
        thumb.ApplyTemplate();
        return thumb.Template?.FindName("Blob", thumb) as Path;
    }

    // ---- Otomatik gizlenme ---------------------------------------------

    private static void ShowBar(ScrollBar sb)
    {
        if (sb.Opacity < 0.999)
            sb.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(1, TimeSpan.FromMilliseconds(FadeInMs)));

        var timer = (DispatcherTimer?)sb.GetValue(HideTimerProperty);
        if (timer == null)
        {
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(HideDelayMs) };
            timer.Tick += (_, _) =>
            {
                // Üzerindeyken ya da sürüklerken gizleme; zamanlayıcı çalışmaya devam eder
                if (sb.IsMouseOver || (FindThumb(sb)?.IsDragging ?? false)) return;
                timer.Stop();
                sb.BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(0, TimeSpan.FromMilliseconds(FadeOutMs)));
            };
            sb.SetValue(HideTimerProperty, timer);
        }
        timer.Stop();
        timer.Start();
    }

    // ---- Çubuğa tıklayınca yumuşak kayma ----------------------------------

    private static void OnBarClick(object sender, MouseButtonEventArgs e)
    {
        var sb = (ScrollBar)sender;
        var thumb = FindThumb(sb);
        if (thumb == null || thumb.IsMouseOver) return;               // çubuğun kendisi: normal sürükleme
        if (sb.TemplatedParent is not ScrollViewer sv) return;
        double travel = sb.ActualHeight - thumb.ActualHeight;
        if (travel <= 0) return;

        // Tıklanan yere çubuğun ortası gelecek şekilde hedef konumu bul
        double y = e.GetPosition(sb).Y;
        double ratio = Math.Clamp((y - thumb.ActualHeight / 2) / travel, 0, 1);
        SmoothScroll.ScrollTo(sv, ratio * sv.ScrollableHeight);
        e.Handled = true;
    }

    // ---- Hamur efekti ----------------------------------------------------

    private static void OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        var sb = (ScrollBar)sender;
        var thumb = FindThumb(sb);
        if (thumb == null || sb.ActualHeight <= 0) return;

        ShowBar(sb);

        double delta = e.NewValue - e.OldValue;
        double range = sb.Maximum - sb.Minimum;
        if (Math.Abs(delta) < 0.01 || range <= 0) return;

        // Çubuğun ekranda kat ettiği mesafe (piksel)
        double travelPx = Math.Abs(delta) * Math.Max(sb.ActualHeight - thumb.ActualHeight, 1) / range;

        // Kaydırma hızı (piksel/sn): iki olay arasındaki süreye göre, ani sıçramaları yumuşatarak
        long now = Environment.TickCount64;
        long last = (long)sb.GetValue(LastTickProperty);
        double dt = Math.Max(now - last, 8) / 1000.0;
        sb.SetValue(LastTickProperty, now);
        double instant = travelPx / dt;
        double prev = (double)sb.GetValue(SpeedProperty);
        // Kısa süre önce de kaydırılıyorduysa eski hızla harmanla, bir süre durduysa sıfırdan başla
        double speed = (now - last) < 150 ? prev * 0.5 + instant * 0.5 : instant;
        sb.SetValue(SpeedProperty, speed);

        // Hız yüzdesi: 0 = durgun, 1 = FullSpeed ve üstü
        double pct = Math.Clamp(speed / FullSpeed, 0, 1);
        double swell = MinSwell + (1 - MinSwell) * Math.Pow(pct, SpeedCurve);

        sb.SetValue(DirectionProperty, delta > 0 ? 1.0 : -1.0);

        var anim = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(swell, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(80)),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(swell, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(170))));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(950)),
            new ElasticEase { EasingMode = EasingMode.EaseOut, Oscillations = 1, Springiness = 5 }));

        sb.BeginAnimation(SquishProperty, anim);
    }

    private static void OnSquishChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ScrollBar sb) Redraw(sb);
    }

    private static byte Mix(double a, double b, double t) => (byte)Math.Clamp(a + (b - a) * t, 0, 255);

    /// <summary>Çubuğu, o anki hamur değerine göre damla biçiminde ve renkte çizer.</summary>
    private static void Redraw(ScrollBar sb)
    {
        var thumb = FindThumb(sb);
        if (thumb == null) return;
        var blob = FindBlob(thumb);
        double W = thumb.ActualWidth, H = thumb.ActualHeight;
        if (blob == null || W <= 0 || H <= 0) return;

        // Yaylanırken hafifçe ters yöne taşabilir (jöle hissi)
        double k = Math.Clamp((double)sb.GetValue(SquishProperty), -0.2, 1.0);
        double dir = (double)sb.GetValue(DirectionProperty);

        // ---- Renk: durum (normal / üzerinde / sürükleniyor) + hız parlaması ----
        var brush = (SolidColorBrush?)sb.GetValue(BrushProperty);
        if (brush == null)
        {
            brush = new SolidColorBrush();
            sb.SetValue(BrushProperty, brush);
        }
        if (!ReferenceEquals(blob.Fill, brush)) blob.Fill = brush;

        double heat = Math.Clamp(k, 0, 1);
        double baseAlpha = thumb.IsDragging ? 0x99 : thumb.IsMouseOver ? 0x70 : 0x3D;
        double alpha = baseAlpha + (0xE0 - baseAlpha) * heat * 0.8;
        double mix = heat * AccentMix;
        brush.Color = Color.FromArgb((byte)alpha, Mix(255, AccentR, mix), Mix(255, AccentG, mix), Mix(255, AccentB, mix));

        // ---- Şekil ----
        double cx = W / 2;
        double tailHalf = RestWidth / 2 * (1 - TailThin * k);
        double headHalf = RestWidth / 2 + (W / 2 - RestWidth / 2) * HeadSwell * k;
        headHalf = Math.Max(headHalf, 0.5);
        tailHalf = Math.Max(tailHalf, 0.5);

        // Arka uç kısalır (ön uç yerinde kalır); y, "ön uç altta" varsayımıyla hesaplanır
        double yTail = Math.Max(0, k) * TailShrink * H;
        double yHead = H;
        // Kısalma sonrası çubuk en az iki başlık yarıçapı kadar kalmalı
        if (yHead - yTail < (tailHalf + headHalf) * 2 + 1)
            yTail = Math.Max(0, yHead - ((tailHalf + headHalf) * 2 + 1));

        // Ön uç üstteyse (yukarı kaydırma) şekli dikeyde aynala
        double Y(double y) => dir > 0 ? y : H - y;
        var sweep = dir > 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise;

        double topY = yTail + tailHalf;       // kuyruk başlığının merkezi
        double botY = yHead - headHalf;       // ön uç başlığının merkezi
        double span = botY - topY;

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(cx - tailHalf, Y(topY)), true, true);
            // Kuyruk başlığı
            ctx.ArcTo(new Point(cx + tailHalf, Y(topY)), new Size(tailHalf, tailHalf), 0, false, sweep, true, false);
            // Sağ kenar: ince kuyruktan şişkin ön uca yumuşak geçiş
            ctx.BezierTo(new Point(cx + tailHalf, Y(topY + span * 0.55)),
                         new Point(cx + headHalf, Y(botY - span * 0.45)),
                         new Point(cx + headHalf, Y(botY)), true, false);
            // Ön uç başlığı
            ctx.ArcTo(new Point(cx - headHalf, Y(botY)), new Size(headHalf, headHalf), 0, false, sweep, true, false);
            // Sol kenar
            ctx.BezierTo(new Point(cx - headHalf, Y(botY - span * 0.45)),
                         new Point(cx - tailHalf, Y(topY + span * 0.55)),
                         new Point(cx - tailHalf, Y(topY)), true, false);
        }
        geo.Freeze();
        blob.Data = geo;
    }
}
