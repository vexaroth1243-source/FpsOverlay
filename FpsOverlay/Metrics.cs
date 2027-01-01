using System.Globalization;
using System.Windows.Media;

namespace FpsOverlay;

public static class Fmt
{
    /// <summary>Ekranda Türkçe ondalık virgül kullanılır (65,8).</summary>
    public static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");
}

/// <param name="Max">Halka/grafik üst sınırı. 0 ise veriye göre otomatik hesaplanır.</param>
public record MetricDef(string Key, string Group, string Title, string Unit, string Format, double Max, Color Accent);

/// <summary>Sıcaklık uyarısı ortak mantığı (kart ve gösterge aynı kuralı kullanır).</summary>
public static class Alerts
{
    /// <summary>Uyarı bir kez açılınca değer eşiğin bu kadar altına inmeden kapanmaz (titreşimi önler).</summary>
    public const double Hysteresis = 3;

    public static readonly Color Hot = Color.FromRgb(0xFF, 0x45, 0x3A);
    public static readonly Color HotText = Color.FromRgb(0xFF, 0x8A, 0x80);

    public static bool Next(bool wasHot, double? value, double? limit)
    {
        if (value is not { } v || limit is not { } t) return false;
        return wasHot ? v > t - Hysteresis : v >= t;
    }
}

public static class Metrics
{
    public const string GFps = "FPS", GCpu = "CPU", GGpu = "GPU", GRam = "RAM";

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    public static readonly MetricDef[] All =
    {
        new("fps",       GFps, "Kare hızı",        "FPS", "0",    0,   C("#3FCF5B")),
        new("frametime", GFps, "Çerçeve zamanı",   "ms",  "0.0",  0,   C("#3FCF5B")),
        new("fps1",      GFps, "%1 düşük FPS",     "FPS", "0",    0,   C("#3FCF5B")),

        new("cpu_load",  GCpu, "Kullanım",         "%",   "0",    100, C("#FF6A3D")),
        new("cpu_temp",  GCpu, "CPU sıcaklığı",    "°C",  "0.0",  100, C("#FF6A3D")),
        new("cpu_clock", GCpu, "CPU hızı",         "GHz", "0.00", 0,   C("#FF6A3D")),

        new("gpu_load",  GGpu, "Kullanım",         "%",   "0",    100, C("#FDAA3D")),
        new("gpu_power", GGpu, "Toplam kart gücü", "W",   "0",    0,   C("#FDAA3D")),
        new("gpu_temp",  GGpu, "GPU sıcaklığı",    "°C",  "0",    110, C("#FDAA3D")),
        new("gpu_vram",  GGpu, "GPU belleği",      "GB",  "0.0",  0,   C("#FDAA3D")),

        new("ram_used",  GRam, "Kullanım",         "GB",  "0.0",  0,   C("#B4B9C6")),
    };

    public static IEnumerable<MetricDef> InGroup(string group) => All.Where(m => m.Group == group);
}
