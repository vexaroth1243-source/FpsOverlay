using System.IO;
using System.Text;
using System.Text.Json;

namespace FpsOverlay.Monitors;

/// <summary>
/// Oturumun zaman çizgisi: oturum en çok 120 eşit dilime bölünür, her dilimin ortalaması saklanır.
/// Değer yoksa -1. Sıcaklık ve yük okunamadıysa ilgili dizi boş kalır.
/// </summary>
public class SessionTimeline
{
    /// <summary>Bir dilimin süresi (sn).</summary>
    public double StepSec { get; set; } = 1;

    public int[] Fps { get; set; } = Array.Empty<int>();
    /// <summary>Dilim içindeki en düşük FPS örneği (takılmaları göstermek için).</summary>
    public int[] FpsMin { get; set; } = Array.Empty<int>();
    public int[] CpuTemp { get; set; } = Array.Empty<int>();
    public int[] GpuTemp { get; set; } = Array.Empty<int>();
    public int[] CpuLoad { get; set; } = Array.Empty<int>();
    public int[] GpuLoad { get; set; } = Array.Empty<int>();

    [System.Text.Json.Serialization.JsonIgnore]
    public int Count => Fps?.Length ?? 0;
}

/// <summary>Bir oyun oturumunun özeti. sessions.json içinde saklanır.</summary>
public class SessionSummary
{
    public string Game { get; set; } = "";
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public double DurationSec { get; set; }

    public double? AvgFps { get; set; }
    public double? MinFps { get; set; }
    public double? Low1Fps { get; set; }

    public double? AvgCpuLoad { get; set; }
    public double? AvgGpuLoad { get; set; }
    public double? MaxCpuTemp { get; set; }
    public double? MaxGpuTemp { get; set; }
    public double? MaxGpuPowerW { get; set; }
    public double? MaxVramGb { get; set; }

    /// <summary>Oturum boyunca FPS / sıcaklık / yük çizgisi. Eski kayıtlarda null.</summary>
    public SessionTimeline? Timeline { get; set; }
}

/// <summary>Zaman damgalı örnekleri biriktirip eşit dilimlere indirger.</summary>
internal sealed class SeriesBuffer
{
    private readonly List<float> _t = new();
    private readonly List<float> _v = new();

    public bool Any => _t.Count > 0;

    public void Add(double t, double v)
    {
        _t.Add((float)t);
        _v.Add((float)v);
    }

    public void Clear()
    {
        _t.Clear();
        _v.Clear();
    }

    /// <summary>n dilime böler; her dilim için ortalama (ya da en düşük) değer, örnek yoksa -1. Hiç örnek yoksa boş dizi.</summary>
    public int[] Bucket(int n, double step, bool min = false)
    {
        if (_t.Count == 0 || n <= 0 || step <= 0) return Array.Empty<int>();

        var acc = new double[n];
        var cnt = new int[n];
        for (int i = 0; i < _t.Count; i++)
        {
            int b = Math.Clamp((int)(_t[i] / step), 0, n - 1);
            if (min) acc[b] = cnt[b] == 0 ? _v[i] : Math.Min(acc[b], _v[i]);
            else acc[b] += _v[i];
            cnt[b]++;
        }

        var res = new int[n];
        for (int b = 0; b < n; b++)
            res[b] = cnt[b] == 0 ? -1 : (int)Math.Round(min ? acc[b] : acc[b] / cnt[b]);
        return res;
    }
}

/// <summary>Çalışan oturumun sayaçlarını tutar; bitince <see cref="SessionSummary"/> üretir.</summary>
public sealed class SessionTracker
{
    private const int TimelinePoints = 120;
    private readonly SeriesBuffer _tFps = new(), _tCpuTemp = new(), _tGpuTemp = new(), _tCpuLoad = new(), _tGpuLoad = new();

    /// <summary>Varsayılan: bundan kısa oturumlar (kısa açılıp kapanma, test) özetlenmez. Ayarlardan değiştirilebilir.</summary>
    public const double MinDurationSec = 60;
    private const int MinFpsSamples = 20;

    // Etkin süre: ölçüm tikleri arasındaki gerçek süre. Tikler arasında MaxGapSec'ten uzun boşluk
    // (uyku, askıya alma, uygulamanın donması) varsa o boşluk süreye sayılmaz.
    private const double MaxGapSec = 15;
    private DateTime _lastTouch;
    private double _activeSec;

    private string? _game;
    private DateTime _start;
    private int _fpsN;
    private double _fpsSum, _fpsMin;
    private double _cpuSum, _gpuSum;
    private int _cpuN, _gpuN;
    private double? _cpuTempMax, _gpuTempMax, _powerMax, _vramMax;

    public bool Active => _game != null;

    public void Begin(string game)
    {
        _game = game;
        _start = DateTime.Now;
        _fpsN = 0;
        _fpsSum = 0;
        _fpsMin = double.MaxValue;
        _cpuSum = _gpuSum = 0;
        _cpuN = _gpuN = 0;
        _cpuTempMax = _gpuTempMax = _powerMax = _vramMax = null;

        _lastTouch = DateTime.UtcNow;
        _activeSec = 0;
        ClearTimeline();
    }

    private void Touch()
    {
        var now = DateTime.UtcNow;
        double d = (now - _lastTouch).TotalSeconds;
        _lastTouch = now;
        if (d <= 0) return;                       // saat geriye alındıysa say(ma)
        _activeSec += d <= MaxGapSec ? d : 1;     // uzun boşluk = uyku: 1 sn say
    }

    /// <summary>Oturumu kaydetmeden bırakır (oyun izlemeden çıkarıldığında).</summary>
    public void Cancel()
    {
        _game = null;
        ClearTimeline();
        SessionStore.ClearPending();
    }

    private void ClearTimeline()
    {
        _tFps.Clear();
        _tCpuTemp.Clear();
        _tGpuTemp.Clear();
        _tCpuLoad.Clear();
        _tGpuLoad.Clear();
    }

    public void AddFps(double fps)
    {
        if (_game == null) return;
        Touch();
        _fpsN++;
        _fpsSum += fps;
        if (fps < _fpsMin) _fpsMin = fps;
        _tFps.Add(_activeSec, fps);
    }

    public void AddHw(double? cpuLoad, double? cpuTemp, double? gpuLoad, double? gpuTemp, double? vramGb, double? powerW)
    {
        if (_game == null) return;
        Touch();
        double t = _activeSec;
        if (cpuTemp is { } ct) _tCpuTemp.Add(t, ct);
        if (gpuTemp is { } gt) _tGpuTemp.Add(t, gt);
        if (cpuLoad is { } cl0) _tCpuLoad.Add(t, cl0);
        if (gpuLoad is { } gl0) _tGpuLoad.Add(t, gl0);

        if (cpuLoad is { } cl) { _cpuSum += cl; _cpuN++; }
        if (gpuLoad is { } gl) { _gpuSum += gl; _gpuN++; }
        _cpuTempMax = Max(_cpuTempMax, cpuTemp);
        _gpuTempMax = Max(_gpuTempMax, gpuTemp);
        _powerMax = Max(_powerMax, powerW);
        _vramMax = Max(_vramMax, vramGb);
    }

    private static double? Max(double? a, double? b) =>
        b is not { } v ? a : a is { } u ? Math.Max(u, v) : v;

    /// <summary>
    /// Oturumu bitirir. Çok kısaysa ya da yeterli FPS verisi yoksa null döner.
    /// <paramref name="frames"/> gerçek kare sürelerinden hesaplanan ortalama ve %1 düşük FPS'tir.
    /// </summary>
    public SessionSummary? Finish(FrameSummary? frames, double minDurationSec = MinDurationSec)
    {
        string? game = _game;
        _game = null;
        if (game == null) return null;

        Touch();
        var summary = Build(game, frames, minDurationSec);
        ClearTimeline();
        SessionStore.ClearPending();   // normal bitti: kurtarma kaydına gerek kalmadı
        return summary;
    }

    /// <summary>
    /// Süren oturumun şimdiye kadarki özeti (oturum bitmez). Çökme ya da elektrik kesilmesine karşı
    /// periyodik olarak diske yazılır; çok kısaysa null.
    /// </summary>
    public SessionSummary? Snapshot(FrameSummary? frames, double minDurationSec = MinDurationSec)
    {
        if (_game == null) return null;
        Touch();
        return Build(_game, frames, minDurationSec);
    }

    private SessionSummary? Build(string game, FrameSummary? frames, double minDurationSec)
    {
        var end = DateTime.Now;
        double dur = _activeSec;
        if (dur < minDurationSec || _fpsN < MinFpsSamples) return null;

        // Zaman çizgisi: etkin süreyi en çok 120 dilime böl
        double span = Math.Max(1, _activeSec);
        double step = Math.Max(1.0, span / TimelinePoints);
        int n = Math.Max(1, (int)Math.Ceiling(span / step));
        var timeline = new SessionTimeline
        {
            StepSec = step,
            Fps = _tFps.Bucket(n, step),
            FpsMin = _tFps.Bucket(n, step, min: true),
            CpuTemp = _tCpuTemp.Bucket(n, step),
            GpuTemp = _tGpuTemp.Bucket(n, step),
            CpuLoad = _tCpuLoad.Bucket(n, step),
            GpuLoad = _tGpuLoad.Bucket(n, step)
        };

        return new SessionSummary
        {
            Game = game,
            Start = _start,
            End = end,
            DurationSec = dur,
            AvgFps = frames?.AvgFps ?? _fpsSum / _fpsN,   // kare verisi yoksa örnek ortalaması
            MinFps = _fpsMin == double.MaxValue ? null : _fpsMin,
            Low1Fps = frames?.Low1Fps,
            AvgCpuLoad = _cpuN > 0 ? _cpuSum / _cpuN : null,
            AvgGpuLoad = _gpuN > 0 ? _gpuSum / _gpuN : null,
            MaxCpuTemp = _cpuTempMax,
            MaxGpuTemp = _gpuTempMax,
            MaxGpuPowerW = _powerMax,
            MaxVramGb = _vramMax,
            Timeline = timeline
        };
    }
}

/// <summary>Son oturumları %AppData%\FpsOverlay\sessions.json içinde tutar.</summary>
public static class SessionStore
{
    public const int MaxCount = 60;

    private static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FpsOverlay");

    private static string FilePath => Path.Combine(Dir, "sessions.json");

    /// <summary>Süren oturumun periyodik yedeği; normal bitişte silinir, çökmeden sonra açılışta kurtarılır.</summary>
    private static string PendingPath => Path.Combine(Dir, "pending-session.json");

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>Kayıtlı oturumlar, en yenisi başta.</summary>
    public static List<SessionSummary> Load() =>
        SafeIO.ReadJson<List<SessionSummary>>(FilePath) ?? new();

    public static void Add(SessionSummary s)
    {
        try
        {
            var list = Load();
            list.Insert(0, s);
            if (list.Count > MaxCount) list.RemoveRange(MaxCount, list.Count - MaxCount);
            SafeIO.WriteAtomic(FilePath, JsonSerializer.Serialize(list, Indented));
        }
        catch (Exception exc) { App.LogError("Oturum dosyası yazılamadı", exc); /* yazılamadıysa sessizce geç */ }
    }

    public static void SavePending(SessionSummary s)
    {
        try { SafeIO.WriteAtomic(PendingPath, JsonSerializer.Serialize(s)); }
        catch (Exception exc) { App.LogError("Oturum yedeği yazılamadı", exc); /* yedek yazılamadıysa oyun etkilenmesin */ }
    }

    public static void ClearPending() => SafeIO.DeleteWithBackup(PendingPath);

    /// <summary>
    /// Önceki çalışma oyun sürerken çöktüyse ya da bilgisayar aniden kapandıysa, son yedekteki oturumu
    /// kayda ekler. Uygulama açılırken, yeni oturum başlamadan önce çağrılır; sonra oturum listesini döndürür.
    /// </summary>
    public static List<SessionSummary> LoadWithRecovery()
    {
        try
        {
            if (SafeIO.AnyExists(PendingPath))
            {
                var s = SafeIO.ReadJson<SessionSummary>(PendingPath);
                ClearPending();
                if (s != null && !string.IsNullOrWhiteSpace(s.Game) && s.DurationSec > 0)
                {
                    GameStore.Record(s);   // önce toplamlar, sonra liste (çift sayılmasın)
                    Add(s);
                }
            }
        }
        catch (Exception exc) { App.LogError("Oturum kurtarma başarısız", exc); /* kurtarılamadıysa normal aç */ }
        return Load();
    }

    public static void Clear()
    {
        SafeIO.DeleteWithBackup(FilePath);
        ClearPending();
    }

    /// <summary>Bir oyunun kayıtlı oturumlarını siler.</summary>
    public static void RemoveGame(string game)
    {
        try
        {
            var list = Load();
            if (list.RemoveAll(x => x.Game == game) == 0) return;
            SafeIO.WriteAtomic(FilePath, JsonSerializer.Serialize(list, Indented));
        }
        catch (Exception exc) { App.LogError("Oturum dosyası yazılamadı", exc); /* yazılamadıysa sessizce geç */ }
    }
}

/// <summary>Bir oyunun tüm oturumlarının toplamı. Ortalamalar süre ağırlıklıdır.</summary>
public class GameRecord
{
    public int Sessions { get; set; }
    public double TotalSec { get; set; }
    public DateTime LastPlayed { get; set; }

    // Süre ağırlıklı ortalamalar için toplamlar (değer x süre ve süre)
    public double FpsSum { get; set; }
    public double FpsSec { get; set; }
    public double LowSum { get; set; }
    public double LowSec { get; set; }
    public double CpuLoadSum { get; set; }
    public double CpuLoadSec { get; set; }
    public double GpuLoadSum { get; set; }
    public double GpuLoadSec { get; set; }

    public double? MinFps { get; set; }
    public double? MaxCpuTemp { get; set; }
    public double? MaxGpuTemp { get; set; }
    public double? MaxGpuPowerW { get; set; }
    public double? MaxVramGb { get; set; }

    private static double? Ratio(double sum, double sec) => sec > 0 ? sum / sec : (double?)null;
    private static double? Hi(double? a, double? b) => b is not { } v ? a : a is { } u ? Math.Max(u, v) : v;
    private static double? Lo(double? a, double? b) => b is not { } v ? a : a is { } u ? Math.Min(u, v) : v;

    public double? AvgFps() => Ratio(FpsSum, FpsSec);
    public double? AvgLow1Fps() => Ratio(LowSum, LowSec);
    public double? AvgCpuLoad() => Ratio(CpuLoadSum, CpuLoadSec);
    public double? AvgGpuLoad() => Ratio(GpuLoadSum, GpuLoadSec);

    /// <summary>Biten bir oturumu toplamlara ekler.</summary>
    public void Apply(SessionSummary s)
    {
        Sessions++;
        TotalSec += s.DurationSec;
        LastPlayed = s.End;

        if (s.AvgFps is { } a) { FpsSum += a * s.DurationSec; FpsSec += s.DurationSec; }
        if (s.Low1Fps is { } l) { LowSum += l * s.DurationSec; LowSec += s.DurationSec; }
        if (s.AvgCpuLoad is { } c) { CpuLoadSum += c * s.DurationSec; CpuLoadSec += s.DurationSec; }
        if (s.AvgGpuLoad is { } g) { GpuLoadSum += g * s.DurationSec; GpuLoadSec += s.DurationSec; }

        MinFps = Lo(MinFps, s.MinFps);
        MaxCpuTemp = Hi(MaxCpuTemp, s.MaxCpuTemp);
        MaxGpuTemp = Hi(MaxGpuTemp, s.MaxGpuTemp);
        MaxGpuPowerW = Hi(MaxGpuPowerW, s.MaxGpuPowerW);
        MaxVramGb = Hi(MaxVramGb, s.MaxVramGb);
    }
}

/// <summary>
/// Oyun başına toplamlar (%AppData%\FpsOverlay\games.json). Kütüphaneye eklenmemiş oyunlar da
/// sayılır; böylece sonradan eklenen oyunun geçmişi hazır olur.
/// </summary>
public static class GameStore
{
    private static Dictionary<string, GameRecord>? _cache;

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "FpsOverlay", "games.json");

    private static Dictionary<string, GameRecord> Cache => _cache ??= Load();

    private static Dictionary<string, GameRecord> Load()
    {
        var loaded = SafeIO.ReadJson<Dictionary<string, GameRecord>>(FilePath);
        if (loaded != null) return loaded;

        // Dosya hiç yoksa (ilk açılış): eski oturum geçmişinden toplamları kur (en eskiden yeniye).
        // Dosya var ama okunamıyorsa bozuktur: boş başla (bozuk kopya ".bozuk" adıyla saklandı).
        var seeded = new Dictionary<string, GameRecord>();
        if (SafeIO.AnyExists(FilePath)) return seeded;

        try
        {
            foreach (var s in SessionStore.Load().AsEnumerable().Reverse())
            {
                if (!seeded.TryGetValue(s.Game, out var r)) seeded[s.Game] = r = new GameRecord();
                r.Apply(s);
            }
        }
        catch (Exception exc) { App.LogError("Oturum geçmişi okunamadı", exc); /* geçmiş okunamadı: boş başla */ }
        return seeded;
    }

    public static GameRecord? Get(string game) =>
        Cache.TryGetValue(game.ToLowerInvariant(), out var r) ? r : null;

    /// <summary>Biten oturumu oyunun toplamlarına ekler. Oturum listesine eklenmeden ÖNCE çağrılmalı.</summary>
    public static void Record(SessionSummary s)
    {
        try
        {
            var all = Cache;
            if (!all.TryGetValue(s.Game, out var r)) all[s.Game] = r = new GameRecord();
            r.Apply(s);
            Save();
        }
        catch (Exception exc) { App.LogError("Oturum geçmişi kaydedilemedi", exc); /* kaydedilemese de oyun etkilenmesin */ }
    }

    /// <summary>Tüm oyunların istatistiklerini siler.</summary>
    public static void ResetAll()
    {
        Cache.Clear();
        Save();
    }

    /// <summary>Bir oyunun istatistiklerini siler.</summary>
    public static void Reset(string game)
    {
        Cache.Remove(game.ToLowerInvariant());
        Save();
    }

    private static void Save()
    {
        try
        {
            SafeIO.WriteAtomic(FilePath, JsonSerializer.Serialize(Cache, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception exc) { App.LogError("Oyun istatistiği kaydedilemedi", exc); /* yazılamadıysa sessizce geç */ }
    }
}

/// <summary>Oturum özetini ekranda ve bildirimde göstermek için metne çevirir.</summary>
public static class SessionFormat
{
    private static string N(double v, string f) => v.ToString(f, Fmt.Tr);

    public static string Duration(double sec)
    {
        int total = (int)Math.Round(sec);
        int h = total / 3600, m = total % 3600 / 60, s = total % 60;
        return h > 0 ? $"{h} sa {m} dk" : m > 0 ? $"{m} dk {s} sn" : $"{s} sn";
    }

    /// <summary>Ekranda gösterilecek (etiket, değer) satırları; verisi olmayan satır atlanır.</summary>
    public static List<(string Label, string Value)> Rows(SessionSummary s)
    {
        var rows = new List<(string, string)>
        {
            ("Süre", Duration(s.DurationSec))
        };
        if (s.AvgFps is { } avg) rows.Add(("Ortalama FPS", N(avg, "0")));
        if (s.MinFps is { } min) rows.Add(("En düşük FPS", N(min, "0")));
        if (s.Low1Fps is { } low) rows.Add(("%1 düşük FPS", N(low, "0")));

        if (s.AvgCpuLoad != null || s.AvgGpuLoad != null)
        {
            string cpu = s.AvgCpuLoad is { } c ? "%" + N(c, "0") : "--";
            string gpu = s.AvgGpuLoad is { } g ? "%" + N(g, "0") : "--";
            rows.Add(("Ort. kullanım", $"CPU {cpu} · GPU {gpu}"));
        }

        if (s.MaxCpuTemp != null || s.MaxGpuTemp != null)
        {
            string cpu = s.MaxCpuTemp is { } c ? N(c, "0") + "°C" : "--";
            string gpu = s.MaxGpuTemp is { } g ? N(g, "0") + "°C" : "--";
            rows.Add(("En yüksek sıcaklık", $"CPU {cpu} · GPU {gpu}"));
        }

        if (s.MaxGpuPowerW is { } w) rows.Add(("En yüksek GPU gücü", N(w, "0") + " W"));
        if (s.MaxVramGb is { } v) rows.Add(("En yüksek VRAM", N(v, "0.0") + " GB"));
        return rows;
    }

    /// <summary>Oyunun tüm oturumlarının toplam satırları; verisi olmayan satır atlanır.</summary>
    public static List<(string Label, string Value)> GameRows(GameRecord r)
    {
        var rows = new List<(string, string)>
        {
            ("Toplam süre", Duration(r.TotalSec)),
            ("Oturum sayısı", r.Sessions.ToString(Fmt.Tr)),
            ("Son oynama", r.LastPlayed.ToString("dd.MM.yyyy HH:mm", Fmt.Tr))
        };
        if (r.AvgFps() is { } avg) rows.Add(("Ortalama FPS", N(avg, "0")));
        if (r.AvgLow1Fps() is { } low) rows.Add(("Ort. %1 düşük FPS", N(low, "0")));
        if (r.MinFps is { } min) rows.Add(("En düşük FPS", N(min, "0")));

        double? cl = r.AvgCpuLoad(), gl = r.AvgGpuLoad();
        if (cl != null || gl != null)
        {
            string cpu = cl is { } c ? "%" + N(c, "0") : "--";
            string gpu = gl is { } g ? "%" + N(g, "0") : "--";
            rows.Add(("Ort. kullanım", $"CPU {cpu} · GPU {gpu}"));
        }

        if (r.MaxCpuTemp != null || r.MaxGpuTemp != null)
        {
            string cpu = r.MaxCpuTemp is { } c ? N(c, "0") + "°C" : "--";
            string gpu = r.MaxGpuTemp is { } g ? N(g, "0") + "°C" : "--";
            rows.Add(("En yüksek sıcaklık", $"CPU {cpu} · GPU {gpu}"));
        }

        if (r.MaxGpuPowerW is { } w) rows.Add(("En yüksek GPU gücü", N(w, "0") + " W"));
        if (r.MaxVramGb is { } v) rows.Add(("En yüksek VRAM", N(v, "0.0") + " GB"));
        return rows;
    }

    /// <summary>Tek satırlık kısa özet (tepsi bildirimi için).</summary>
    public static string Brief(SessionSummary s)
    {
        var parts = new List<string> { Duration(s.DurationSec) };
        if (s.AvgFps is { } avg) parts.Add("Ort. " + N(avg, "0") + " FPS");
        if (s.MinFps is { } min) parts.Add("En düşük " + N(min, "0"));
        if (s.Low1Fps is { } low) parts.Add("%1 düşük " + N(low, "0"));

        double? temp = s.MaxCpuTemp is { } c
            ? (s.MaxGpuTemp is { } g1 ? Math.Max(c, g1) : c)
            : s.MaxGpuTemp;
        if (temp is { } t) parts.Add("Maks. " + N(t, "0") + "°C");
        return string.Join(" · ", parts);
    }

    /// <summary>Panoya kopyalanacak çok satırlık metin.</summary>
    public static string Text(SessionSummary s)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{s.Game} · {s.Start:dd.MM.yyyy HH:mm}");
        foreach (var (label, value) in Rows(s)) sb.AppendLine($"{label}: {value}");
        return sb.ToString().TrimEnd();
    }
}
