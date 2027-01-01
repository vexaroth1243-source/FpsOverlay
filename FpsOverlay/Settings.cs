using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FpsOverlay;

/// <summary>Bir oyuna özel gösterge ayarları (konum ve görünecek değerler).</summary>
public class GameProfile
{
    public string Position { get; set; } = "TL";
    public double CustomLeft { get; set; }
    public double CustomTop { get; set; }
    public Dictionary<string, bool> Overlay { get; set; } = new();
}

/// <summary>Bir oyuna özel izleme seçenekleri. Boş (varsayılan) kayıtlar saklanmaz.</summary>
public class GameOptions
{
    /// <summary>Doğruysa bu oyun izlenmez: oturumu ve istatistiği kaydedilmez.</summary>
    public bool Ignore { get; set; }

    /// <summary>Bu oyun için CPU sıcaklık uyarı eşiği; null: genel eşik.</summary>
    public double? CpuTempWarn { get; set; }

    /// <summary>Bu oyun için GPU sıcaklık uyarı eşiği; null: genel eşik.</summary>
    public double? GpuTempWarn { get; set; }

    [JsonIgnore] public bool IsDefault => !Ignore && CpuTempWarn == null && GpuTempWarn == null;
}

/// <summary>Kullanıcı ayarları. %AppData%\FpsOverlay\settings.json içinde saklanır.</summary>
public class Settings
{
    // Göstergede görünecek metrikler (anahtarlar Metrics.cs içinde)
    public Dictionary<string, bool> Overlay { get; set; } = new()
    {
        ["fps"] = true,
        ["cpu_load"] = true,
        ["cpu_temp"] = true,
        ["gpu_load"] = true,
        ["gpu_temp"] = true,
        ["gpu_vram"] = true,
        ["ram_used"] = true
    };

    // Oyun profili etkinse değerler/konum profilden okunur ve profile yazılır; değilse genel ayarlar kullanılır.
    private Dictionary<string, bool> CurrentOverlay => ActiveProfile?.Overlay ?? Overlay;

    public bool IsOn(string key) => CurrentOverlay.TryGetValue(key, out var on) && on;
    public void SetOn(string key, bool on) => CurrentOverlay[key] = on;

    // Örnekleme aralıkları (saniye)
    public double FpsIntervalSec { get; set; } = 0.5;
    public double HwIntervalSec { get; set; } = 1.0;

    // Konum: TL TC TR / ML MC MR / BL BC BR veya "custom" (elle sürüklenmiş)
    public string Position { get; set; } = "TL";
    public double CustomLeft { get; set; }
    public double CustomTop { get; set; }

    // --- Oyun profilleri ---
    /// <summary>Süreç adına (küçük harf) göre oyun profilleri.</summary>
    public Dictionary<string, GameProfile> Profiles { get; set; } = new();

    /// <summary>Kullanıcının oyun kütüphanesine eklediği oyunlar: süreç adı (küçük harf) -> görünen ad.</summary>
    public Dictionary<string, string> Games { get; set; } = new();

    /// <summary>Kullanıcının kütüphaneden kaldırdığı oyunlar (süreç adı, küçük harf). "Yeni oyunları ekle" bunları geri eklemez.</summary>
    public List<string> RemovedGames { get; set; } = new();

    /// <summary>Oyunu kütüphaneye ekler (ve "kaldırılanlar" listesinden çıkarır).</summary>
    public void AddToLibrary(string key, string displayName, string? exePath)
    {
        Games[key] = displayName;
        if (!string.IsNullOrEmpty(exePath)) GamePaths[key] = exePath;
        RemovedGames.RemoveAll(x => x == key);
    }

    /// <summary>Oyunu kütüphaneden kaldırır; yolu, profili ve oyun seçenekleri de silinir. Otomatik eklemeyle geri gelmez.</summary>
    public void RemoveFromLibrary(string key)
    {
        Games.Remove(key);
        GamePaths.Remove(key);
        Profiles.Remove(key);
        GameOpts.Remove(key);
        if (!RemovedGames.Contains(key)) RemovedGames.Add(key);
    }

    public bool WasRemoved(string key) => RemovedGames.Contains(key);

    /// <summary>Oyunların .exe yolu (süreç adı, küçük harf -> tam yol). Oyun sayfasında "Oyunu başlat" için kullanılır.</summary>
    public Dictionary<string, string> GamePaths { get; set; } = new();

    /// <summary>Şu an ölçülen oyunun süreç adı (küçük harf). Kaydedilmez, çalışırken güncellenir.</summary>
    [JsonIgnore] public string? ActiveGame { get; private set; }

    /// <summary>Etkin oyunun profili; yoksa null (genel ayarlar geçerli).</summary>
    [JsonIgnore]
    public GameProfile? ActiveProfile =>
        ActiveGame != null && Profiles.TryGetValue(ActiveGame, out var p) ? p : null;

    public static string GameKey(string name) => name.Trim().ToLowerInvariant();

    public void SetActiveGame(string? name) =>
        ActiveGame = string.IsNullOrWhiteSpace(name) ? null : GameKey(name);

    /// <summary>Etkin oyun için profil açar; mevcut genel konum ve değerler kopyalanır.</summary>
    public bool EnableProfileForActiveGame() => ActiveGame is { } g && EnableProfile(g);

    /// <summary>Verilen oyun için profil açar (oyun çalışmıyor olsa da); genel konum ve değerler kopyalanır.</summary>
    public bool EnableProfile(string game)
    {
        string g = GameKey(game);
        if (g.Length == 0) return false;
        if (Profiles.ContainsKey(g)) return true;
        Profiles[g] = new GameProfile
        {
            Position = Position,
            CustomLeft = CustomLeft,
            CustomTop = CustomTop,
            Overlay = new Dictionary<string, bool>(Overlay)
        };
        return true;
    }

    public void RemoveProfile(string game) => Profiles.Remove(GameKey(game));

    // Etkin konum: profil varsa profilin, yoksa genel
    [JsonIgnore]
    public string EffPosition
    {
        get => ActiveProfile?.Position ?? Position;
        set { if (ActiveProfile is { } p) p.Position = value; else Position = value; }
    }

    [JsonIgnore]
    public double EffLeft
    {
        get => ActiveProfile?.CustomLeft ?? CustomLeft;
        set { if (ActiveProfile is { } p) p.CustomLeft = value; else CustomLeft = value; }
    }

    [JsonIgnore]
    public double EffTop
    {
        get => ActiveProfile?.CustomTop ?? CustomTop;
        set { if (ActiveProfile is { } p) p.CustomTop = value; else CustomTop = value; }
    }

    // Görünüm
    public double Opacity { get; set; } = 1.0;
    public double Scale { get; set; } = 1.0;
    public bool ClickThrough { get; set; } = false;

    // Uygulama görünümü
    /// <summary>Vurgu rengi ("#RRGGBB"). Bkz. Accent.Presets.</summary>
    public string AccentColor { get; set; } = "#FF6A3D";

    /// <summary>glass (cam) | gradient (gradyan) | solid (düz) | image (görsel)</summary>
    public string BackgroundMode { get; set; } = "glass";
    public string BackgroundImagePath { get; set; } = "";
    public string BackgroundImageName { get; set; } = "";
    public double BgBlur { get; set; } = 32;          // görsel bulanıklığı (0-60)
    public double BgDim { get; set; } = 0.55;         // görsel karartma (0-0.9)
    public double GlassDensity { get; set; } = 0.4;   // panel cam yoğunluğu (0-1)
    public double LiquidBend { get; set; } = 0.55;    // sıvı cam: masaüstünü bükme gücü (0-1)
    public double LiquidRound { get; set; } = 0.55;   // sıvı cam: panel ovalliği (0-1)
    public double LiquidThickness { get; set; } = 0.5;   // sıvı cam: cam kalınlığı / kırılan kenar genişliği (0-1)
    public double LiquidDisp { get; set; } = 0.5;        // sıvı cam: renk ayrışması (0-1)
    public double LiquidRim { get; set; } = 0.5;         // sıvı cam: kenar ışığı (0-1)
    public bool LiquidPauseInGame { get; set; } = true;        // sıvı cam: tam ekran oyun/uygulama varken yakalamayı durdur
    public bool LiquidSlowWhenInactive { get; set; } = true;   // sıvı cam: pencere arkadayken 30 kare/sn
    public double LiquidFrost { get; set; } = 0.0;        // sıvı cam: buğu / gerçek bulanıklık (0-1)
    public double LiquidMouse { get; set; } = 0.5;        // sıvı cam: fareyi izleyen ışık (0 = kapalı)
    public bool LiquidHalfRes { get; set; } = false;      // sıvı cam: yakalamayı yarı çözünürlükte yap (daha az yük)
    public string LiquidCustom { get; set; } = "";       // sıvı cam: kullanıcının kaydettiği ön ayar (virgüllü sayılar)
    public int LiquidPreset { get; set; } = 0;                 // sıvı cam: seçili ön ayar (-1 = özel)
    public string LiquidCapture { get; set; } = "auto";   // sıvı cam yakalama: auto | dxgi | gdi
    public int LiquidHz { get; set; } = 0;            // sıvı cam: elle girilen monitör Hz (0 = otomatik)

    /// <summary>Gösterge düzeni: vertical (dikey liste) | strip (yatay şerit).</summary>
    public string OverlayLayout { get; set; } = "vertical";

    /// <summary>Göstergede kare süresi (frametime) çizgisi.</summary>
    public bool OverlayGraph { get; set; } = false;

    /// <summary>Hazır gösterge görünümü: minimal | standard | detailed. Etkin konum/değer kümesine (profil varsa profile) yazar.</summary>
    public void ApplyOverlayPreset(string preset)
    {
        var standard = new HashSet<string> { "fps", "cpu_load", "cpu_temp", "gpu_load", "gpu_temp", "gpu_vram", "ram_used" };
        foreach (var m in Metrics.All)
        {
            bool on = preset switch
            {
                "minimal" => m.Key == "fps",
                "detailed" => true,
                _ => standard.Contains(m.Key)
            };
            SetOn(m.Key, on);
        }
        OverlayGraph = preset == "detailed";
    }

    // Sıcaklık uyarısı: eşik aşılınca kart ve gösterge yumuşakça kırmızıya döner
    public bool TempWarnEnabled { get; set; } = true;
    public double CpuTempWarn { get; set; } = 85;
    public double GpuTempWarn { get; set; } = 85;

    /// <summary>Oyun başına seçenekler (süreç adı, küçük harf). Yalnızca varsayılandan farklı olanlar tutulur.</summary>
    public Dictionary<string, GameOptions> GameOpts { get; set; } = new();

    /// <summary>Oyunun seçenek kaydı; yoksa null.</summary>
    public GameOptions? OptsOf(string? game) =>
        game != null && GameOpts.TryGetValue(GameKey(game), out var o) ? o : null;

    /// <summary>Oyunun seçenek kaydını döndürür; yoksa oluşturur.</summary>
    public GameOptions OptsFor(string game)
    {
        string k = GameKey(game);
        if (!GameOpts.TryGetValue(k, out var o)) GameOpts[k] = o = new GameOptions();
        return o;
    }

    /// <summary>Varsayılana dönmüş oyun kayıtlarını siler (dosya şişmesin).</summary>
    public void CleanOpts(string game)
    {
        string k = GameKey(game);
        if (GameOpts.TryGetValue(k, out var o) && o.IsDefault) GameOpts.Remove(k);
    }

    public bool IsIgnored(string? game) => OptsOf(game)?.Ignore == true;

    /// <summary>Oyun için etkin CPU / GPU sıcaklık eşiği (oyuna özel varsa o, yoksa genel).</summary>
    public double CpuWarnFor(string? game) => OptsOf(game)?.CpuTempWarn ?? CpuTempWarn;
    public double GpuWarnFor(string? game) => OptsOf(game)?.GpuTempWarn ?? GpuTempWarn;

    /// <summary>Metrik için uyarı eşiği (çalışan oyunun özel eşiği dahil); uyarı kapalıysa ya da sıcaklık metriği değilse null.</summary>
    public double? WarnFor(string key)
    {
        if (!TempWarnEnabled) return null;
        if (key == "cpu_temp") return CpuWarnFor(ActiveGame);
        if (key == "gpu_temp") return GpuWarnFor(ActiveGame);
        return null;
    }

    // Genel
    public bool AutoStartOverlay { get; set; } = false;   // açılışta göstergeyi başlat
    public bool AlwaysOnTop { get; set; } = false;        // ana pencere her zaman üstte
    public bool CloseToTray { get; set; } = true;         // pencereyi kapatınca tepsiye in

    /// <summary>Göstergeyi oyundan çıkmadan açıp kapatan genel kısayol ("Ctrl+Shift+F9"). Boş: kapalı.</summary>
    public string ToggleHotkey { get; set; } = "Ctrl+Shift+F9";

    // --- Oyunlar ayarları ---
    /// <summary>Açıkken yalnızca kütüphanedeki oyunlar izlenir ve oturumları kaydedilir.</summary>
    public bool TrackOnlyLibrary { get; set; } = false;

    /// <summary>Algılanan yeni oyun kütüphaneye kendiliğinden eklenir.</summary>
    public bool AutoAddGames { get; set; } = false;

    /// <summary>Gösterge yalnızca oyun algılanmışken görünür.</summary>
    public bool OverlayOnlyInGame { get; set; } = false;

    /// <summary>Bundan kısa oyun oturumları kaydedilmez (dakika: 1, 2, 5, 10).</summary>
    public int MinSessionMinutes { get; set; } = 1;

    /// <summary>Oyun listesi sırası: recent (son oynanan) | name | time (toplam süre) | fps (ortalama FPS).</summary>
    public string GameSort { get; set; } = "recent";

    /// <summary>Oyun oturumu bitince tepsiden özet bildirimi göster.</summary>
    public bool SessionSummaryEnabled { get; set; } = true;

    /// <summary>Ayarları varsayılana döndürür. Oyun listesi, oyun profilleri ve oyun seçenekleri korunur.</summary>
    public void ResetToDefaults()
    {
        var d = new Settings();
        Overlay = d.Overlay;
        FpsIntervalSec = d.FpsIntervalSec;
        HwIntervalSec = d.HwIntervalSec;
        Position = d.Position;
        CustomLeft = d.CustomLeft;
        CustomTop = d.CustomTop;
        Opacity = d.Opacity;
        Scale = d.Scale;
        ClickThrough = d.ClickThrough;
        AccentColor = d.AccentColor;
        OverlayLayout = d.OverlayLayout;
        OverlayGraph = d.OverlayGraph;
        BackgroundMode = d.BackgroundMode;
        BackgroundImagePath = d.BackgroundImagePath;
        BackgroundImageName = d.BackgroundImageName;
        BgBlur = d.BgBlur;
        BgDim = d.BgDim;
        GlassDensity = d.GlassDensity;
        LiquidBend = d.LiquidBend;
        LiquidRound = d.LiquidRound;
        LiquidHz = d.LiquidHz;
        LiquidCapture = d.LiquidCapture;
        LiquidPreset = d.LiquidPreset;
        LiquidFrost = d.LiquidFrost;
        LiquidMouse = d.LiquidMouse;
        LiquidHalfRes = d.LiquidHalfRes;
        LiquidCustom = d.LiquidCustom;
        LiquidSlowWhenInactive = d.LiquidSlowWhenInactive;
        LiquidPauseInGame = d.LiquidPauseInGame;
        LiquidThickness = d.LiquidThickness;
        LiquidDisp = d.LiquidDisp;
        LiquidRim = d.LiquidRim;
        TempWarnEnabled = d.TempWarnEnabled;
        CpuTempWarn = d.CpuTempWarn;
        GpuTempWarn = d.GpuTempWarn;
        AutoStartOverlay = d.AutoStartOverlay;
        AlwaysOnTop = d.AlwaysOnTop;
        CloseToTray = d.CloseToTray;
        ToggleHotkey = d.ToggleHotkey;
        SessionSummaryEnabled = d.SessionSummaryEnabled;
        TrackOnlyLibrary = d.TrackOnlyLibrary;
        AutoAddGames = d.AutoAddGames;
        OverlayOnlyInGame = d.OverlayOnlyInGame;
        MinSessionMinutes = d.MinSessionMinutes;
        GameSort = d.GameSort;
        // Oyun kütüphanesi (Games, GamePaths, Profiles, GameOpts, RemovedGames) bilerek sıfırlanmaz:
        // bunlar ayar değil, kullanıcının eklediği veridir.
    }

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "FpsOverlay", "settings.json");

    public static Settings Load()
    {
        var loaded = SafeIO.ReadJson<Settings>(FilePath);
        if (loaded == null) return new Settings();

        loaded.Overlay ??= new();     // dosyada null yazılmışsa çökmesin
        loaded.Profiles ??= new();
        loaded.Games ??= new();
        loaded.GamePaths ??= new();
        loaded.GameOpts ??= new();
        loaded.RemovedGames ??= new();
        return loaded;
    }

    public void Save()
    {
        try
        {
            SafeIO.WriteAtomic(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception exc) { App.LogError("Ayarlar yazılamadı", exc); /* yazılamadıysa sessizce geç */ }
    }
}
