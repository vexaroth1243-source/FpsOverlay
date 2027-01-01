using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using LibreHardwareMonitor.Hardware;

namespace FpsOverlay.Monitors;

public record HwSnapshot(
    double? CpuLoad, double? CpuTemp, double? CpuClockGhz,
    double? GpuLoad, double? GpuTemp, double? VramUsedGb, double? VramTotalGb, double? GpuPowerW,
    double? RamUsedGb, double? RamTotalGb);

/// <summary>
/// Kaynaklar:
///  - CPU kullanımı: Windows "Processor Utility" sayacı (Görev Yöneticisi ile aynı), yoksa LibreHardwareMonitor
///  - RAM: Windows GlobalMemoryStatusEx (Görev Yöneticisi "Kullanımda" ile aynı)
///  - Sıcaklık, saat hızı, GPU yükü/gücü/VRAM: LibreHardwareMonitor sensörleri
/// Sensör okunamazsa değer null olur; uydurma sıfır gösterilmez.
/// </summary>
public sealed class HardwareMonitor : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    private readonly object _gate = new();
    private readonly Computer _pc = new() { IsCpuEnabled = true, IsGpuEnabled = true };
    private PerformanceCounter? _cpuUtil;

    public bool SensorsAvailable { get; }
    public string CpuName { get; } = "CPU";
    public string GpuName { get; } = "GPU";

    public HardwareMonitor()
    {
        try { _pc.Open(); SensorsAvailable = true; }
        catch (Exception exc) { App.LogError("Donanım sensörleri açılamadı", exc); SensorsAvailable = false; }

        try
        {
            _cpuUtil = new PerformanceCounter("Processor Information", "% Processor Utility", "_Total");
            _cpuUtil.NextValue();   // ilk okuma her zaman 0'dır, at
        }
        catch (Exception exc) { App.LogError("CPU kullanım sayacı açılamadı", exc); _cpuUtil = null; }

        try
        {
            var all = Hardware();
            CpuName = all.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu)?.Name ?? "CPU";
            GpuName = PickGpu(all)?.Name ?? "GPU";
        }
        catch { /* isimler kozmetik */ }
    }

    private List<IHardware> Hardware() => _pc.Hardware.SelectMany(Flatten).ToList();

    private static IEnumerable<IHardware> Flatten(IHardware hw)
    {
        yield return hw;
        foreach (var sub in hw.SubHardware)
            foreach (var x in Flatten(sub))
                yield return x;
    }

    private static IHardware? PickGpu(List<IHardware> all) =>
        all.FirstOrDefault(h => h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd)
        ?? all.FirstOrDefault(h => h.HardwareType == HardwareType.GpuIntel);

    private static double? V(ISensor? s) => s?.Value is { } v ? (double?)v : null;

    private static double? PickByName(List<ISensor> sensors, params string[] names)
    {
        foreach (var n in names)
        {
            var s = sensors.FirstOrDefault(x => x.Name == n);
            if (s?.Value != null) return s.Value;
        }
        return null;
    }

    public HwSnapshot Read()
    {
        double? lhmLoad = null, cpuTemp = null, cpuClock = null;
        double? gpuLoad = null, gpuTemp = null, vram = null, vramTotal = null, gpuPower = null;

        lock (_gate)
        {
            if (SensorsAvailable)
            {
                var all = Hardware();
                foreach (var hw in all) hw.Update();

                var cpu = all.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
                if (cpu != null)
                {
                    lhmLoad = V(cpu.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Load && s.Name == "CPU Total"));

                    var temps = cpu.Sensors.Where(s => s.SensorType == SensorType.Temperature && s.Value.HasValue).ToList();
                    cpuTemp = PickByName(temps, "CPU Package", "Core (Tctl/Tdie)", "Core (Tdie)", "Core Average", "CPU Cores")
                              ?? (temps.Count > 0 ? temps.Max(t => (double?)t.Value) : null);

                    var clocks = cpu.Sensors
                        .Where(s => s.SensorType == SensorType.Clock && s.Name.StartsWith("Core #") && s.Value.HasValue)
                        .ToList();
                    if (clocks.Count > 0) cpuClock = clocks.Average(c => (double)c.Value!.Value) / 1000.0;
                }

                var gpu = PickGpu(all);
                if (gpu != null)
                {
                    gpuLoad = V(gpu.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Load && s.Name == "GPU Core"));

                    gpuTemp = V(gpu.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature && s.Name == "GPU Core"))
                              ?? V(gpu.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature));

                    var powers = gpu.Sensors.Where(s => s.SensorType == SensorType.Power && s.Value.HasValue).ToList();
                    gpuPower = PickByName(powers, "GPU Package", "GPU Power", "GPU Total Board Power")
                               ?? V(powers.FirstOrDefault());

                    var small = gpu.Sensors.Where(s => s.SensorType == SensorType.SmallData && s.Value.HasValue).ToList();
                    vram = PickByName(small, "GPU Memory Used", "D3D Dedicated Memory Used") / 1024.0;
                    vramTotal = PickByName(small, "GPU Memory Total", "D3D Dedicated Memory Total") / 1024.0;
                }
            }
        }

        var (ramUsed, ramTotal) = ReadRam();
        return new HwSnapshot(ReadUtility() ?? lhmLoad, cpuTemp, cpuClock,
            gpuLoad, gpuTemp, vram, vramTotal, gpuPower, ramUsed, ramTotal);
    }

    private double? ReadUtility()
    {
        try
        {
            if (_cpuUtil == null) return null;
            return Math.Clamp((double)_cpuUtil.NextValue(), 0, 100);
        }
        catch (Exception exc) { App.LogError("Sensör okuma", exc); return null; }
    }

    private static (double? Used, double? Total) ReadRam()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref m)) return (null, null);
        const double gib = 1024.0 * 1024 * 1024;
        return ((m.ullTotalPhys - m.ullAvailPhys) / gib, m.ullTotalPhys / gib);
    }

    /// <summary>Tüm sensörlerin ham değerlerini metin olarak döker (doğrulama için).</summary>
    public string Report()
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        string F(float? v) => v.HasValue ? v.Value.ToString("0.##", inv) : "yok";

        sb.AppendLine("FPS Overlay sensör raporu");
        sb.AppendLine($"Tarih: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Windows: {Environment.OSVersion}");
        sb.AppendLine($"LibreHardwareMonitor açıldı: {(SensorsAvailable ? "evet" : "hayır")}");
        sb.AppendLine($"CPU kullanım sayacı (Processor Utility): {(_cpuUtil != null ? "var" : "yok, LHM kullanılıyor")}");

        var (used, total) = ReadRam();
        sb.AppendLine($"RAM (GlobalMemoryStatusEx): kullanılan={used?.ToString("0.00", inv) ?? "yok"} GB, toplam={total?.ToString("0.00", inv) ?? "yok"} GB");
        sb.AppendLine();

        lock (_gate)
        {
            if (SensorsAvailable)
            {
                var all = Hardware();
                foreach (var hw in all) hw.Update();
                foreach (var hw in all)
                {
                    sb.AppendLine($"[{hw.HardwareType}] {hw.Name}");
                    foreach (var s in hw.Sensors.OrderBy(x => x.SensorType).ThenBy(x => x.Name))
                        sb.AppendLine($"   {s.SensorType,-12} {s.Name,-34} değer={F(s.Value)}  min={F(s.Min)}  max={F(s.Max)}");
                    sb.AppendLine();
                }
            }
        }
        return sb.ToString();
    }

    public void Dispose()
    {
        try { _cpuUtil?.Dispose(); } catch { }
        try { _pc.Close(); } catch { }
    }
}
