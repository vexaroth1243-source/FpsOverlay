using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace FpsOverlay.Monitors;

public record FpsResult(double Fps, double FrameTimeMs, double? Low1Fps, string Process);

/// <summary>
/// PresentMon mantığıyla çalışır: ETW üzerinden DXGI Present olaylarını dinler.
/// FPS, sayaç/saniye yerine her karenin gerçek zaman damgasından hesaplanır;
/// böylece zamanlayıcı kayması FPS değerini bozmaz. Yönetici hakkı gerekir.
/// </summary>
public sealed class FpsMonitor : IDisposable
{
    private static readonly Guid DxgiProvider = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private const int PresentStartId = 42;
    private const double KeepMs = 10_000;      // %1 düşük için tutulan geçmiş
    private const double StaleSeconds = 2.5;   // bu kadar süredir kare gelmeyen akış yok sayılır

    private sealed class Chain
    {
        public readonly object Lock = new();
        public readonly List<double> Times = new();   // ETW zaman damgaları (ms)
        public long LastArrival = Stopwatch.GetTimestamp();
    }

    private sealed record Candidate(int Pid, double[] Times);

    private readonly ConcurrentDictionary<(int Pid, ulong Chain), Chain> _chains = new();
    private readonly ConcurrentDictionary<int, string> _names = new();
    private readonly ConcurrentDictionary<string, FrameStats> _stats = new();   // süreç adı (küçük harf) -> kare süreleri
    private readonly int _selfPid = Environment.ProcessId;
    private TraceEventSession? _session;

    public bool Available { get; private set; }
    public string? Error { get; private set; }

    public void Start()
    {
        try
        {
            _session = new TraceEventSession("FpsOverlaySession") { StopOnDispose = true };
            _session.EnableProvider(DxgiProvider, TraceEventLevel.Informational, ulong.MaxValue);
            _session.Source.Dynamic.All += OnEvent;

            var t = new Thread(() =>
            {
                try { _session.Source.Process(); } catch { /* oturum kapandı */ }
            })
            { IsBackground = true, Name = "FpsEtw" };
            t.Start();
            Available = true;
        }
        catch (Exception ex)
        {
            Available = false;
            Error = ex.Message;
        }
    }

    private void OnEvent(TraceEvent e)
    {
        if ((int)e.ID != PresentStartId) return;

        uint flags = 0;
        ulong chain = 0;
        try
        {
            if (e.PayloadByName("Flags") is { } f) flags = Convert.ToUInt32(f);
            if (e.PayloadByName("pSwapChain") is { } p)
                chain = p switch { ulong u => u, long l => unchecked((ulong)l), _ => Convert.ToUInt64(p) };
        }
        catch { /* alan adı farklıysa swapchain ayrımı yapılmaz */ }

        if ((flags & 0x1) != 0) return;   // DXGI_PRESENT_TEST gerçek bir kare değildir

        var c = _chains.GetOrAdd((e.ProcessID, chain), _ => new Chain());
        double delta = double.NaN;   // bu akışta önceki kareden bu yana geçen süre
        lock (c.Lock)
        {
            double now = e.TimeStampRelativeMSec;
            if (c.Times.Count > 0) delta = now - c.Times[^1];
            c.Times.Add(now);
            c.LastArrival = Stopwatch.GetTimestamp();

            if ((c.Times.Count & 63) == 0)
            {
                double newest = c.Times[^1];
                int cut = 0;
                while (cut < c.Times.Count && newest - c.Times[cut] > KeepMs) cut++;
                if (cut > 0) c.Times.RemoveRange(0, cut);
            }
        }

        // Oturum özeti için kare süresini sürecin istatistiğine ekle (1 sn'den uzun boşluklar kare sayılmaz)
        if (delta > 0 && delta < 1000) StatsFor(e.ProcessID)?.Add(delta);
    }

    private FrameStats? StatsFor(int pid)
    {
        if (pid == 0 || pid == _selfPid) return null;
        string name = NameOf(pid);
        if (name == "?" || name.Equals("dwm", StringComparison.OrdinalIgnoreCase)) return null;
        return _stats.GetOrAdd(name.ToLowerInvariant(), _ => new FrameStats());
    }

    /// <summary>Bir sürecin kare süresi istatistiğini sıfırlar (yeni oturum başlarken).</summary>
    public void ResetStats(string process)
    {
        if (_stats.TryGetValue(process.ToLowerInvariant(), out var st)) st.Reset();
    }

    /// <summary>Son sıfırlamadan bu yana ortalama ve %1 düşük FPS; veri yoksa null.</summary>
    public FrameSummary? GetStats(string process) =>
        _stats.TryGetValue(process.ToLowerInvariant(), out var st) ? st.Snapshot() : null;

    /// <summary>Son <paramref name="windowMs"/> milisaniyedeki karelerden FPS ve kare süresini hesaplar.</summary>
    /// <param name="preferProcess">
    /// Oyun sürerken o oyunun süreç adı. Ön plandaki pencere oyun değilse (alt-tab ile tarayıcıya geçildi vb.)
    /// ölçüm oyunda kalır; yoksa FPS kartı tarayıcının kare hızını gösterirdi.
    /// </param>
    /// <param name="isNonGame">Süreç adı için "oyun olmayan uygulama" mı (kütüphanedeki oyunlar hariç)?</param>
    public FpsResult? Sample(double windowMs, string? preferProcess = null, Func<string, bool>? isNonGame = null)
    {
        if (!Available) return null;

        long now = Stopwatch.GetTimestamp();
        int fg = ForegroundPid();
        var candidates = new List<Candidate>();

        foreach (var kv in _chains)
        {
            double age = (now - kv.Value.LastArrival) / (double)Stopwatch.Frequency;
            if (age > 30) { _chains.TryRemove(kv.Key, out _); continue; }
            if (age > StaleSeconds) continue;

            int pid = kv.Key.Pid;
            if (pid == _selfPid || pid == 0) continue;
            if (NameOf(pid).Equals("dwm", StringComparison.OrdinalIgnoreCase)) continue;

            double[] copy;
            lock (kv.Value.Lock) copy = kv.Value.Times.ToArray();
            if (copy.Length >= 2) candidates.Add(new Candidate(pid, copy));
        }
        if (candidates.Count == 0) return null;

        // Ön plandaki pencerenin süreci öncelikli; yoksa en çok kare üreten akış
        var pick = candidates.Where(c => c.Pid == fg).OrderByDescending(c => c.Times.Length).FirstOrDefault();

        // Ön plan boş ya da oyun olmayan bir uygulamaysa ve etkin oyun hâlâ kare üretiyorsa onu ölç
        if (preferProcess != null && (pick == null || (isNonGame?.Invoke(NameOf(pick.Pid)) ?? false)))
        {
            var game = candidates
                .Where(c => NameOf(c.Pid).Equals(preferProcess, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(c => c.Times.Length)
                .FirstOrDefault();
            if (game != null) pick = game;
        }

        pick ??= candidates.OrderByDescending(c => c.Times.Length).First();

        var t = pick.Times;
        int n = t.Length;
        double last = t[n - 1];

        int i0 = n - 1;
        while (i0 > 0 && last - t[i0 - 1] <= windowMs) i0--;
        int frames = n - i0;
        if (frames < 2) return null;

        double span = last - t[i0];
        if (span <= 0) return null;

        double fps = (frames - 1) * 1000.0 / span;
        double frameTime = span / (frames - 1);

        // %1 düşük FPS: son 10 saniyedeki kare sürelerinin %99'luk dilimi
        double? low1 = null;
        int m = n - 1;
        if (m >= 30)
        {
            var deltas = new double[m];
            for (int i = 0; i < m; i++) deltas[i] = t[i + 1] - t[i];
            Array.Sort(deltas);
            int idx = Math.Min(m - 1, (int)Math.Ceiling(0.99 * m) - 1);
            if (deltas[idx] > 0) low1 = 1000.0 / deltas[idx];
        }

        return new FpsResult(fps, frameTime, low1, NameOf(pick.Pid));
    }

    private string NameOf(int pid) => _names.GetOrAdd(pid, p =>
    {
        try { return Process.GetProcessById(p).ProcessName; }
        catch { return "?"; }
    });

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    private static int ForegroundPid()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
        return (int)pid;
    }

    public void Dispose() => _session?.Dispose();
}
