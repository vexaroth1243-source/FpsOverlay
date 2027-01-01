using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace FpsOverlay;

/// <summary>
/// Sol menüde sekme değişince eski öğeden yenisine süzülen parlak iz ("Glow Trail").
/// Tek bir küçük öğe, 0→1 giden tek bir sayıyla çizilir; iz bitince gizlenir, boşta hiç yük yoktur.
/// </summary>
public partial class ControlWindow
{
    private static readonly DependencyProperty NavTrailTProperty = DependencyProperty.Register(
        "NavTrailT", typeof(double), typeof(ControlWindow),
        new PropertyMetadata(0.0, (d, e) => ((ControlWindow)d).UpdateNavTrail((double)e.NewValue)));

    private RadioButton? _navPrev;
    private double _trailFromY, _trailToY, _trailH;
    private bool _trailDown;
    private int _trailId;

    private static double EaseOut(double x)
    {
        x = Math.Clamp(x, 0, 1);
        double u = 1 - x;
        return 1 - u * u * u;
    }

    private static Color ResColor(string key, Color fallback) =>
        Application.Current.TryFindResource(key) is Color c ? c : fallback;

    private void PlayNavTrail(RadioButton? to)
    {
        var from = _navPrev ?? TabMonitor;
        _navPrev = to;
        if (to == null || from == to) return;
        if (!from.IsLoaded || !to.IsLoaded || NavTrail.Parent is not FrameworkElement host) return;

        try
        {
            double yA = from.TransformToVisual(host).Transform(new Point(0, 0)).Y;
            double yB = to.TransformToVisual(host).Transform(new Point(0, 0)).Y;
            if (Math.Abs(yB - yA) < 1) return;

            _trailFromY = yA;
            _trailToY = yB;
            _trailH = from.ActualHeight;
            _trailDown = yB > yA;

            var c = ResColor("AccentColor", Colors.Orange);
            var l = ResColor("AccentColorLight", Colors.White);
            var tail = Color.FromArgb(0, c.R, c.G, c.B);
            var mid = Color.FromArgb(150, c.R, c.G, c.B);
            var head = Color.FromArgb(235, l.R, l.G, l.B);

            // Baş (parlak uç) hareket yönünde: aşağı giderken altta, yukarı giderken üstte
            var br = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            if (_trailDown)
            {
                br.GradientStops.Add(new GradientStop(tail, 0));
                br.GradientStops.Add(new GradientStop(mid, 0.55));
                br.GradientStops.Add(new GradientStop(head, 1));
            }
            else
            {
                br.GradientStops.Add(new GradientStop(head, 0));
                br.GradientStops.Add(new GradientStop(mid, 0.45));
                br.GradientStops.Add(new GradientStop(tail, 1));
            }
            NavTrail.Background = br;
            NavTrail.Effect = new DropShadowEffect { Color = c, BlurRadius = 18, ShadowDepth = 0, Opacity = 0.9 };

            int id = ++_trailId;
            UpdateNavTrail(0);
            NavTrail.Visibility = Visibility.Visible;

            // Mesafe uzadıkça biraz uzun sürer (en fazla ~0,6 sn)
            double ms = Math.Clamp(380 + Math.Abs(yB - yA) * 0.35, 380, 600);
            var anim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms));
            anim.Completed += (_, _) =>
            {
                if (id == _trailId) NavTrail.Visibility = Visibility.Collapsed;
            };
            BeginAnimation(NavTrailTProperty, anim);
        }
        catch (Exception exc)
        {
            App.LogError("Menü izi", exc);
            NavTrail.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>t: 0..1. Baş hızlı varır, kuyruk biraz gecikmeyle arkasından gelir, sonda söner.</summary>
    private void UpdateNavTrail(double t)
    {
        if (NavTrail == null) return;

        double headT = EaseOut(t / 0.65);
        double tailT = EaseOut((t - 0.15) / 0.85);
        double d = _trailToY - _trailFromY;

        double top, bottom;
        if (_trailDown)
        {
            top = _trailFromY + d * tailT;
            bottom = _trailFromY + _trailH + d * headT;
        }
        else
        {
            top = _trailFromY + d * headT;
            bottom = _trailFromY + _trailH + d * tailT;
        }

        NavTrail.Margin = new Thickness(NavTrail.Margin.Left, top, 0, 0);
        NavTrail.Height = Math.Max(0, bottom - top);
        NavTrail.Opacity = t < 0.7 ? 1 : Math.Max(0, (1 - t) / 0.3);
    }
}
