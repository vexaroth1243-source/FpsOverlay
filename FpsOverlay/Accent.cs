using System.Windows;
using System.Windows.Media;

namespace FpsOverlay;

/// <summary>
/// Uygulamanın vurgu rengi (düğmeler, anahtarlar, seçili menü, kaydırıcı...). Renk değişince
/// "AccentBrush", "AccentColor..." kaynakları güncellenir; DynamicResource kullanan her yer anında yenilenir.
/// Metrik grup renkleri (FPS yeşil, CPU turuncu...) veri rengidir ve bundan etkilenmez.
/// </summary>
public static class Accent
{
    public const string DefaultHex = "#FF6A3D";

    public static readonly (string Name, string Hex)[] Presets =
    {
        ("Turuncu", "#FF6A3D"),
        ("Mavi", "#3D8BFF"),
        ("Yeşil", "#2FBF71"),
        ("Mor", "#9B6BFF"),
        ("Pembe", "#FF5C93"),
        ("Camgöbeği", "#1FB9CC"),
    };

    // Fırçalar her renk değişiminde YENİDEN oluşturulur (ve eskiler, dondurulmamışsa, yerinde güncellenir).
    // Kaynak anahtarına yeni nesne yazmak DynamicResource kullanan her yeri kesin yeniler; bir fırça bir yerde
    // dondurulmuş olsa bile renk değişimi takılmaz.
    /// <summary>Vurgu fırçası (kodla kurulan öğeler de bunu kullanır).</summary>
    public static SolidColorBrush Brush { get; private set; } = new(Color.FromRgb(0xFF, 0x6A, 0x3D));

    public static Color Current { get; private set; } = Color.FromRgb(0xFF, 0x6A, 0x3D);

    /// <summary>Açıktan vurguya çapraz gradyan (menü hapı, logo kutusu).</summary>
    public static LinearGradientBrush GradientBrush { get; private set; } = MakeGradient(Color.FromRgb(0xFF, 0x6A, 0x3D));

    /// <summary>Vurgunun şeffaf tonları (seçili kart arka planları).</summary>
    public static SolidColorBrush Tint26 { get; private set; } = new(Color.FromArgb(0x26, 0xFF, 0x6A, 0x3D));
    public static SolidColorBrush Tint30 { get; private set; } = new(Color.FromArgb(0x30, 0xFF, 0x6A, 0x3D));

    /// <summary>Renk uygulandıktan sonra tetiklenir (kodla kurulmuş arayüz parçalarını yenilemek için).</summary>
    public static event Action? Changed;

    private static LinearGradientBrush MakeGradient(Color c) => new(
        new GradientStopCollection { new GradientStop(Lighten(c, 0.28), 0), new GradientStop(c, 1) })
    { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };

    public static string CurrentHex => $"#{Current.R:X2}{Current.G:X2}{Current.B:X2}";

    public static Color WithAlpha(byte a) => Color.FromArgb(a, Current.R, Current.G, Current.B);

    private static Color Parse(string? hex)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(hex) && ColorConverter.ConvertFromString(hex) is Color c)
                return Color.FromRgb(c.R, c.G, c.B);
        }
        catch { /* geçersiz metin: varsayılan renk */ }
        return Color.FromRgb(0xFF, 0x6A, 0x3D);
    }

    private static Color Lighten(Color c, double t) => Color.FromRgb(
        (byte)Math.Round(c.R + (255 - c.R) * t),
        (byte)Math.Round(c.G + (255 - c.G) * t),
        (byte)Math.Round(c.B + (255 - c.B) * t));

    /// <summary>Rengi uygular ve uygulama kaynaklarını günceller. Pencereler açılmadan önce de çağrılabilir.</summary>
    public static void Apply(string? hex)
    {
        Current = Parse(hex);

        // Eski nesneleri (dondurulmamışsa) yerinde güncelle: onları doğrudan tutan öğeler de yenilensin
        Touch(Brush, Current);
        Touch(Tint26, WithAlpha(0x26));
        Touch(Tint30, WithAlpha(0x30));
        try
        {
            if (!GradientBrush.IsFrozen && GradientBrush.GradientStops.Count == 2)
            {
                GradientBrush.GradientStops[0].Color = Lighten(Current, 0.28);
                GradientBrush.GradientStops[1].Color = Current;
            }
        }
        catch (Exception exc) { App.LogError("Vurgu gradyanı güncellenemedi", exc); }

        // Kaynaklara her seferinde TAZE nesneler yaz: DynamicResource kullanan her yer yeniden okur
        Brush = new SolidColorBrush(Current);
        GradientBrush = MakeGradient(Current);
        Tint26 = new SolidColorBrush(WithAlpha(0x26));
        Tint30 = new SolidColorBrush(WithAlpha(0x30));

        var res = Application.Current?.Resources;
        if (res != null)
        {
            res["AccentBrush"] = Brush;
            res["AccentGradientBrush"] = GradientBrush;
            res["AccentColor"] = Current;
            res["AccentColorLight"] = Lighten(Current, 0.28);
            res["AccentColor66"] = WithAlpha(0x66);
            res["AccentColor00"] = WithAlpha(0x00);
            res["AccentBrush26"] = Tint26;
        }

        try { Changed?.Invoke(); }
        catch (Exception exc) { App.LogError("Vurgu rengi yenileme", exc); }
    }

    private static void Touch(SolidColorBrush b, Color c)
    {
        try { if (!b.IsFrozen) b.Color = c; }
        catch (Exception exc) { App.LogError("Vurgu fırçası güncellenemedi", exc); }
    }
}
