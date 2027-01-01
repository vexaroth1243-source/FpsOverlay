using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FpsOverlay;

/// <summary>
/// ScrollViewer için:
///  - yumuşak (ataletli) fare tekerleği kaydırması,
///  - en alta/üste gelince içeriğin lastik gibi esneyip geri dönmesi.
/// Kullanım: &lt;ScrollViewer local:SmoothScroll.Enabled="True"&gt;
/// </summary>
public static class SmoothScroll
{
    public static readonly DependencyProperty EnabledProperty =
        DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(SmoothScroll),
            new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool v) => d.SetValue(EnabledProperty, v);

    // ---- Ayarlar -------------------------------------------------------
    private const double WheelStep = 0.55;      // tekerlek 1 çentik (120) kaç piksel kaydırsın: 120*0.55 = 66 px
    private const double EaseRate = 11;        // yüksek = daha çevik, düşük = daha kaygan/ataletli
    private const double MaxOver = 16;         // kenarda içerik en çok kaç piksel esnesin
    private const double PushPerNotch = 5;     // kenara her çentik itişte esneme miktarı
    private const int ReleaseDelayMs = 90;     // itiş bittikten kaç ms sonra lastik geri dönsün
    // --------------------------------------------------------------------

    private sealed class State
    {
        public double Target, Pos;
        public double Over, OverTarget;        // lastik esnemesi (piksel): şimdiki ve hedef
        public long LastPushTick;
        public bool Active;
        public TranslateTransform? Shift;
    }

    private static readonly DependencyProperty StateProperty =
        DependencyProperty.RegisterAttached("State", typeof(State), typeof(SmoothScroll),
            new PropertyMetadata(null));

    private static readonly List<ScrollViewer> Active = new();
    private static bool _rendering;
    private static long _lastTimestamp;

    private static State GetState(ScrollViewer sv)
    {
        var s = (State?)sv.GetValue(StateProperty);
        if (s == null)
        {
            s = new State();
            sv.SetValue(StateProperty, s);
        }
        return s;
    }

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer sv) return;
        sv.PreviewMouseWheel -= OnWheel;
        sv.ScrollChanged -= OnScrollChanged;
        if ((bool)e.NewValue)
        {
            sv.PreviewMouseWheel += OnWheel;
            sv.ScrollChanged += OnScrollChanged;
        }
    }

    private static void OnWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        var sv = (ScrollViewer)sender;
        double max = sv.ScrollableHeight;
        if (max <= 0) return; // kaydırılacak bir şey yok, olay normal akışına devam etsin

        var st = GetState(sv);
        if (!st.Active) st.Pos = st.Target = sv.VerticalOffset;

        double raw = st.Target - e.Delta * WheelStep;
        double clamped = Math.Clamp(raw, 0, max);

        // Zaten kenardayız ve tekerlek hâlâ itiyor: içeriği lastik gibi esnet
        if (raw != clamped && Math.Abs(st.Pos - clamped) < 2)
        {
            double push = Math.Min(Math.Abs(e.Delta) / 120.0, 3) * PushPerNotch;
            // Alta itince içerik yukarı (-), üste itince aşağı (+) esner
            st.OverTarget = Math.Clamp(st.OverTarget + (raw > clamped ? -push : push), -MaxOver, MaxOver);
            st.LastPushTick = Environment.TickCount64;
        }

        st.Target = clamped;
        e.Handled = true;
        Start(sv, st);
    }

    /// <summary>İçeriği verilen konuma yumuşakça kaydırır (ör. çubuğa tıklayınca).</summary>
    public static void ScrollTo(ScrollViewer sv, double offset)
    {
        var st = GetState(sv);
        if (!st.Active) st.Pos = sv.VerticalOffset;
        st.Target = Math.Clamp(offset, 0, sv.ScrollableHeight);
        Start(sv, st);
    }

    // Çubuk sürükleme, klavye vb. ile konum bizim dışımızda değişirse hedefi eşitle
    private static void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        var sv = (ScrollViewer)sender;
        var st = GetState(sv);
        if (!st.Active) st.Pos = st.Target = sv.VerticalOffset;
    }

    private static void Start(ScrollViewer sv, State st)
    {
        if (!st.Active)
        {
            st.Active = true;
            Active.Add(sv);
        }
        if (!_rendering)
        {
            _rendering = true;
            _lastTimestamp = Stopwatch.GetTimestamp();
            CompositionTarget.Rendering += OnFrame;
        }
    }

    private static void OnFrame(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        double dt = Math.Clamp((now - _lastTimestamp) / (double)Stopwatch.Frequency, 0.001, 0.05);
        _lastTimestamp = now;

        foreach (var sv in Active.ToArray())
        {
            var st = GetState(sv);

            // Kaydırma mesafesi değiştiyse (içerik küçüldü vb.) hedefi sınırla
            st.Target = Math.Clamp(st.Target, 0, Math.Max(sv.ScrollableHeight, 0));

            // Konum: hedefe doğru yumuşak yaklaş
            st.Pos += (st.Target - st.Pos) * (1 - Math.Exp(-dt * EaseRate));
            if (Math.Abs(st.Target - st.Pos) < 0.25) st.Pos = st.Target;
            sv.ScrollToVerticalOffset(st.Pos);

            // Lastik: itiş bitince bırak, geri dön
            if (st.OverTarget != 0 && Environment.TickCount64 - st.LastPushTick > ReleaseDelayMs)
                st.OverTarget = 0;
            double rate = st.OverTarget == 0 ? 10 : 26;
            st.Over += (st.OverTarget - st.Over) * (1 - Math.Exp(-dt * rate));
            if (st.OverTarget == 0 && Math.Abs(st.Over) < 0.05) st.Over = 0;
            ApplyShift(sv, st);

            if (st.Pos == st.Target && st.Over == 0 && st.OverTarget == 0)
            {
                st.Active = false;
                Active.Remove(sv);
            }
        }

        if (Active.Count == 0)
        {
            CompositionTarget.Rendering -= OnFrame;
            _rendering = false;
        }
    }

    private static void ApplyShift(ScrollViewer sv, State st)
    {
        if (sv.Content is not FrameworkElement content) return;
        if (st.Shift == null)
        {
            st.Shift = new TranslateTransform();
            content.RenderTransform = st.Shift;
        }
        st.Shift.Y = st.Over;
    }
}
