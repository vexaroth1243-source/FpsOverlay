using System.IO;
using System.Text;
using System.Windows;

namespace FpsOverlay;

public partial class App : Application
{
    private const string ShowSignalName = "FpsOverlay.ShowSignal";

    private static Mutex? _mutex;
    private EventWaitHandle? _showSignal;

    /// <summary>Windows ile başlarken "--tray" verilir: pencere açılmadan tepside başlar.</summary>
    public static bool StartHidden { get; private set; }

    /// <summary>Açılışta WPF'ye verilen kare hızı sınırı (Hz). Daha yükseği için uygulama yeniden başlamalı.</summary>
    public static int FrameCap { get; private set; } = 60;

    // --- Hata günlüğü: %AppData%\FpsOverlay\hata.log ---
    private static readonly string LogFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FpsOverlay", "hata.log");
    /// <summary>Hata günlüğünün tam yolu (ayarlardan açılır).</summary>
    public static string LogPath => LogFile;

    /// <summary>Günlüğün son satırları (destek bilgisi için). Dosya yoksa boş döner.</summary>
    public static string ReadLogTail(int maxLines)
    {
        try
        {
            if (!File.Exists(LogFile)) return "";
            var lines = File.ReadAllLines(LogFile);
            return string.Join(Environment.NewLine, lines.Skip(Math.Max(0, lines.Length - maxLines)));
        }
        catch { return ""; }
    }

    private static string _lastError = "";
    private static long _lastErrorAt;

    /// <summary>Hatayı günlüğe yazar. Aynı hata 30 sn içinde tekrarlanırsa (ör. her tikte) yazılmaz.</summary>
    public static void LogError(string where, Exception? ex)
    {
        try
        {
            string text = ex?.ToString() ?? "(ayrıntı yok)";
            long now = Environment.TickCount64;
            if (text == _lastError && now - _lastErrorAt < 30_000) return;
            _lastError = text;
            _lastErrorAt = now;

            Directory.CreateDirectory(Path.GetDirectoryName(LogFile)!);
            // Dosya şişmesin: 512 KB'ı geçince başa dön
            if (File.Exists(LogFile) && new FileInfo(LogFile).Length > 512 * 1024) File.Delete(LogFile);
            File.AppendAllText(LogFile,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {where}{Environment.NewLine}{text}{Environment.NewLine}{Environment.NewLine}",
                new UTF8Encoding(true));
        }
        catch { /* günlük yazılamadıysa uygulamayı düşürme */ }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        // WPF varsayılan olarak 60 kare/sn ile çizer; 144/200 Hz monitörde sıvı cam takılır.
        // Sınırı en yüksek monitör hızına çıkar (arayüz değişmediği sürece WPF zaten çizim yapmaz, ek yük çıkmaz).
        try
        {
            System.Windows.Media.Animation.Timeline.DesiredFrameRateProperty.OverrideMetadata(
                typeof(System.Windows.Media.Animation.Timeline),
                new FrameworkPropertyMetadata(FrameCap = Math.Max(DisplayInfo.MaxRefreshHz(), Math.Clamp(Settings.Load().LiquidHz, 0, 500))));
        }
        catch (Exception ex) { LogError("Kare hızı sınırı ayarlanamadı", ex); }

        // Yakalanmamış hatalar: günlüğe yaz. Arayüz hatasında uygulama çalışmaya devam eder.
        DispatcherUnhandledException += (_, args) =>
        {
            LogError("Arayüz hatası", args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            LogError("Ölümcül hata", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogError("Arka plan görevi hatası", args.Exception);
            args.SetObserved();
        };

        // Vurgu rengi pencereler açılmadan önce uygulanır (kaynaklar hazır olsun)
        try { Accent.Apply(Settings.Load().AccentColor); } catch { Accent.Apply(null); }

        StartHidden = e.Args.Any(a => string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase));

        // Aynı anda tek kopya çalışsın (FPS ölçüm oturumu çakışmasın)
        _mutex = new Mutex(true, "FpsOverlay.SingleInstance", out bool created);
        if (!created)
        {
            // Zaten çalışıyor (büyük olasılıkla tepside): çalışan kopyadan pencereyi göstermesini iste
            try
            {
                using var ev = EventWaitHandle.OpenExisting(ShowSignalName);
                ev.Set();
            }
            catch { /* sinyal verilemezse sessizce kapan */ }
            Shutdown();
            return;
        }

        // İkinci kopyadan gelen "pencereyi göster" sinyalini dinle
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName);
        var listener = new Thread(() =>
        {
            while (_showSignal.WaitOne())
            {
                Dispatcher.BeginInvoke(new Action(() => (MainWindow as ControlWindow)?.ShowMainWindow()));
            }
        })
        { IsBackground = true };
        listener.Start();

        base.OnStartup(e);

        // Uygulama başka klasöre taşındıysa (ör. yeni kurulum yolu) "Windows ile başlat" görevi yeni yolu göstersin
        Task.Run(() =>
        {
            try { if (StartupTask.IsEnabled()) StartupTask.SetEnabled(true, out _); }
            catch { /* görev yenilenemese de uygulama çalışır */ }
        });
    }
}
