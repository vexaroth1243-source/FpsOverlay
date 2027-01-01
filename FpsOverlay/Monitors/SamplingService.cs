using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Threading;

namespace FpsOverlay.Monitors;

/// <summary>
/// Tüm ölçümlerin tek kaynağı. İki zamanlayıcı çalışır (FPS ve donanım),
/// geçmişi tutar, isteğe bağlı CSV kaydı yapar. Arayüz ve gösterge buradan okur.
/// </summary>
public sealed class SamplingService : IDisposable
{
    public const int HistoryLen = 90;

    private readonly Settings _s;
    private readonly HardwareMonitor _hw = new();
    private readonly FpsMonitor _fps = new();
    private readonly DispatcherTimer _fpsTimer = new();
    private readonly DispatcherTimer _hwTimer = new();
    private readonly Dictionary<string, List<double?>> _hist = new();
    private readonly Dictionary<string, double?> _latest = new();
    private bool _busy, _disposed;
    private StreamWriter? _log;
    private readonly SessionTracker _session = new();
    private long _lastProcCheck;

    // Tarayıcı, sohbet, başlatıcı gibi oyun olmayan uygulamalar oyun/oturum sayılmaz
    private static readonly HashSet<string> NotGames = new(StringComparer.OrdinalIgnoreCase)
    {
        // Tarayıcılar ve web görünümleri
        "chrome", "msedge", "firefox", "opera", "opera_gx", "brave", "vivaldi", "iexplore", "msedgewebview2",
        // Windows kabuğu ve sistem uygulamaları
        "explorer", "dwm", "taskmgr", "searchhost", "searchapp", "startmenuexperiencehost", "shellexperiencehost",
        "applicationframehost", "textinputhost", "widgets", "systemsettings", "lockapp", "snippingtool",
        "screenclippinghost", "calculatorapp", "mediaplayer", "microsoft.media.player", "video.ui", "wmplayer",
        "windowsterminal", "wt", "openconsole", "conhost", "cmd", "powershell", "pwsh",
        // Sohbet ve iletişim
        "discord", "spotify", "teams", "ms-teams", "msteams", "slack", "telegram", "whatsapp", "zoom",
        // Oyun başlatıcıları ve mağazalar
        "steam", "steamwebhelper", "gameoverlayui", "epicgameslauncher", "epicwebhelper", "galaxyclient",
        "battle.net", "origin", "eadesktop", "ealauncher", "upc", "ubisoftconnect", "uplaywebcore",
        "riotclientservices", "riotclientux", "riotclientuxrender", "xboxpcapp", "gamebar", "gamebarftserver",
        "gamebarpresencewriter", "playnite.desktopapp", "playnite.fullscreenapp",
        // Canlı duvar kâğıdı, sürücü ve izleme yazılımları (sürekli kare üretirler)
        "wallpaper32", "wallpaper64", "webwallpaper32", "lively",
        "nvidia overlay", "nvidia share", "nvcontainer", "nvsphelper64", "radeonsoftware", "amdrssrcext", "cncmd",
        "msiafterburner", "rtss", "rtsshookloader",
        // Medya, yayın, uzaktan erişim
        "vlc", "mpc-hc64", "potplayer64", "obs64", "obs32", "anydesk", "teamviewer", "parsecd", "sunshine", "moonlight",
        // Geliştirme ve ofis
        "code", "devenv", "idea64", "pycharm64", "rider64", "webstorm64", "clion64", "studio64", "sublime_text",
        "notepad", "notepad++", "mspaint", "winword", "excel", "powerpnt", "obsidian", "notion", "figma", "postman",
        "photoshop", "illustrator", "afterfx"
    };

    /// <summary>Oyun olmayan uygulama mı (tarayıcı, sohbet, başlatıcı...)?</summary>
    public static bool IsNotGame(string processName) => NotGames.Contains(processName);

    public event Action? Updated;

    /// <summary>Ölçülen oyun değişince (yeni oyun başladı / oyun kapandı) tetiklenir.</summary>
    public event Action? GameChanged;

    /// <summary>Bir oyun oturumu bitip özeti çıkınca tetiklenir.</summary>
    public event Action<SessionSummary>? SessionEnded;

    /// <summary>Şu an ölçülen oyunun süreç adı (küçük harf); oyun yoksa null.</summary>
    public string? ActiveGame { get; private set; }

    public string CpuName => _hw.CpuName;
    public string GpuName => _hw.GpuName;
    public double? RamTotalGb { get; private set; }
    public double? VramTotalGb { get; private set; }
    public string? FpsProcess { get; private set; }
    public bool FpsAvailable => _fps.Available;
    public string? FpsError => _fps.Error;
    public bool SensorsAvailable => _hw.SensorsAvailable;
    public bool Logging => _log != null;
    public string? LogPath { get; private set; }

    public SamplingService(Settings settings)
    {
        _s = settings;
        foreach (var m in Metrics.All)
        {
            _hist[m.Key] = new List<double?>();
            _latest[m.Key] = null;
        }

        _fps.Start();
        ApplyIntervals();
        _fpsTimer.Tick += (_, _) => FpsTick();
        _hwTimer.Tick += (_, _) => HwTick();
        _fpsTimer.Start();
        _hwTimer.Start();
        HwTick();   // ilk değerleri beklemeden getir
    }

    public void ApplyIntervals()
    {
        _fpsTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(_s.FpsIntervalSec, 0.25, 2));
        _hwTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(_s.HwIntervalSec, 0.5, 5));
    }

    public double? Get(string key) => _latest.TryGetValue(key, out var v) ? v : null;
    public double?[] History(string key) => _hist[key].ToArray();

    /// <summary>Halka ve grafik için üst sınır.</summary>
    public double MaxFor(MetricDef m)
    {
        if (m.Max > 0) return m.Max;
        if (m.Key == "ram_used" && RamTotalGb is > 0) return RamTotalGb.Value;
        if (m.Key == "gpu_vram" && VramTotalGb is > 0) return VramTotalGb.Value;

        double peak = _hist[m.Key].Where(x => x.HasValue).Select(x => x!.Value).DefaultIfEmpty(0).Max();
        double floor = m.Key switch
        {
            "fps" or "fps1" => 60,
            "frametime" => 16.7,
            "cpu_clock" => 5,
            "gpu_power" => 100,
            "gpu_vram" => 8,
            _ => 1
        };
        return Math.Max(floor, peak * 1.2);
    }

    private void Push(string key, double? value)
    {
        var list = _hist[key];
        list.Add(value);
        if (list.Count > HistoryLen) list.RemoveAt(0);
        _latest[key] = value;
    }

    private void FpsTick()
    {
        if (_disposed) return;
        try
        {
            // Pencere en az 1 sn: az karede (düşük FPS) de kararlı ve doğru sonuç verir
            var r = _fps.Sample(Math.Max(1000, _s.FpsIntervalSec * 1000), ActiveGame, IsNonGameProcess);
            Push("fps", r?.Fps);
            Push("frametime", r?.FrameTimeMs);
            Push("fps1", r?.Low1Fps);
            FpsProcess = r?.Process;
            TrackGame(r);
            Updated?.Invoke();
        }
        catch (Exception exc) { App.LogError("Örnekleme hesabı", exc); /* tek bir hesap hatası uygulamayı düşürmesin */ }
    }

    private async void HwTick()
    {
        if (_busy || _disposed) return;
        _busy = true;
        try
        {
            var snap = await Task.Run(() => _hw.Read());
            if (_disposed) return;

            RamTotalGb = snap.RamTotalGb;
            VramTotalGb = snap.VramTotalGb;
            Push("cpu_load", snap.CpuLoad);
            Push("cpu_temp", snap.CpuTemp);
            Push("cpu_clock", snap.CpuClockGhz);
            Push("gpu_load", snap.GpuLoad);
            Push("gpu_power", snap.GpuPowerW);
            Push("gpu_temp", snap.GpuTemp);
            Push("gpu_vram", snap.VramUsedGb);
            Push("ram_used", snap.RamUsedGb);

            _session.AddHw(snap.CpuLoad, snap.CpuTemp, snap.GpuLoad, snap.GpuTemp, snap.VramUsedGb, snap.GpuPowerW);
            WriteLog();
            Updated?.Invoke();
        }
        catch (Exception exc) { App.LogError("Sensör okuma", exc); /* sensör okuma hatası: bir sonraki turda tekrar dene */ }
        finally { _busy = false; }
    }

    // --- Oyun algılama ve oturumlar ---
    /// <summary>
    /// Ölçülen süreci oyun olarak izler. Oyun, süreç kapanana ya da başka bir oyun başlayana kadar etkin kalır;
    /// menü, yükleme ekranı veya alt-tab sırasında kare gelmemesi oyunu bitirmez.
    /// </summary>
    private void TrackGame(FpsResult? r)
    {
        string? name = r?.Process;
        bool inLibrary = name != null && _s.Games.ContainsKey(Settings.GameKey(name));

        // Kütüphaneye elle eklenen uygulama, listede olsa bile oyun sayılır
        bool isGame = name != null && name != "?" && (!NotGames.Contains(name) || inLibrary);

        // "Yalnızca listemdeki oyunları izle" açıksa kütüphane dışı süreçler oyun sayılmaz
        if (isGame && _s.TrackOnlyLibrary && !inLibrary) isGame = false;

        // Oyun sayfasından "Bu oyunu izleme" denmişse: ölçülmez, çalışan oturum varsa kaydedilmeden bırakılır
        if (isGame && _s.IsIgnored(name))
        {
            if (Settings.GameKey(name!) == ActiveGame)
            {
                _session.Cancel();
                ActiveGame = null;
                GameChanged?.Invoke();
            }
            isGame = false;
        }

        if (isGame)
        {
            string key = Settings.GameKey(name!);
            if (key != ActiveGame)
            {
                EndSession();                 // önceki oyunun oturumu bitti
                ActiveGame = key;
                _fps.ResetStats(key);         // kare süresi sayaçları yeni oturum için sıfırdan
                _session.Begin(key);
                _lastCheckpoint = Environment.TickCount64;
                GameChanged?.Invoke();
            }
            _session.AddFps(r!.Fps);

            if (Environment.TickCount64 - _lastCheckpoint >= CheckpointMs)
            {
                _lastCheckpoint = Environment.TickCount64;
                Checkpoint();
            }
            return;
        }

        // Oyun verisi yok: süreç hâlâ çalışıyorsa bekle, kapandıysa oturumu bitir (3 sn'de bir kontrol)
        if (ActiveGame == null) return;
        long now = Environment.TickCount64;
        if (now - _lastProcCheck < 3000) return;
        _lastProcCheck = now;

        if (!IsRunning(ActiveGame))
        {
            EndSession();
            ActiveGame = null;
            GameChanged?.Invoke();
        }
    }

    private static bool IsRunning(string processName)
    {
        try
        {
            var list = Process.GetProcessesByName(processName);
            bool any = list.Length > 0;
            foreach (var p in list) p.Dispose();
            return any;
        }
        catch { return true; }   // kontrol edilemezse oturumu bozma
    }

    /// <summary>Oyun olmayan uygulama mı? Kütüphaneye eklenmiş olanlar oyun sayılır.</summary>
    private bool IsNonGameProcess(string name) =>
        NotGames.Contains(name) && !_s.Games.ContainsKey(Settings.GameKey(name));

    // Süren oturumun yedeği: çökme ya da ani kapanmada oturum kaybolmasın
    private const long CheckpointMs = 60_000;
    private long _lastCheckpoint;

    private void Checkpoint()
    {
        if (ActiveGame == null || !_session.Active) return;
        if (_session.Snapshot(_fps.GetStats(ActiveGame), MinSessionSec) is { } snap)
            SessionStore.SavePending(snap);
    }

    private double MinSessionSec => Math.Clamp(_s.MinSessionMinutes, 1, 30) * 60.0;

    private void EndSession()
    {
        if (!_session.Active || ActiveGame == null) return;
        var summary = _session.Finish(_fps.GetStats(ActiveGame), MinSessionSec);
        if (summary == null) return;   // çok kısa veya veri yok

        GameStore.Record(summary);    // önce oyun toplamları (ilk açılışta geçmişten kurulurken çift sayılmasın)
        SessionStore.Add(summary);
        SessionEnded?.Invoke(summary);
    }

    // --- CSV kaydı ---
    public string StartLogging()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "FpsOverlay", "Kayitlar");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"kayit_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.csv");

        _log = new StreamWriter(path, false, new UTF8Encoding(true)) { AutoFlush = true };
        _log.WriteLine("zaman;" + string.Join(";", Metrics.All.Select(m => $"{m.Key} ({m.Unit})")));
        LogPath = path;
        return path;
    }

    public void StopLogging()
    {
        try { _log?.Dispose(); } catch { }
        _log = null;
    }

    private void WriteLog()
    {
        if (_log == null) return;
        try
        {
            var cells = Metrics.All.Select(m => Get(m.Key) is { } v ? v.ToString("0.###", Fmt.Tr) : "");
            _log.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)
                           + ";" + string.Join(";", cells));
        }
        catch (Exception exc) { App.LogError("CSV günlük yazma", exc); StopLogging(); }
    }

    // --- Doğrulama raporu ---
    public string SaveSensorReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"FPS ölçümü: {(_fps.Available ? "çalışıyor" : "kullanılamıyor: " + _fps.Error)}");
        sb.AppendLine($"Ölçülen süreç: {FpsProcess ?? "yok"}");
        sb.AppendLine();
        sb.Append(_hw.Report());

        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "fpsoverlay-sensor-raporu.txt");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        return path;
    }

    public void Dispose()
    {
        _disposed = true;
        try
        {
            // Uygulama kapanırken süren oturum kaybolmasın: sessizce kaydet
            if (_session.Active && ActiveGame != null)
                if (_session.Finish(_fps.GetStats(ActiveGame), MinSessionSec) is { } last)
                {
                    GameStore.Record(last);
                    SessionStore.Add(last);
                }
        }
        catch { /* kapanırken sorun çıkarma */ }
        _fpsTimer.Stop();
        _hwTimer.Stop();
        StopLogging();
        _fps.Dispose();
        _hw.Dispose();
    }
}
