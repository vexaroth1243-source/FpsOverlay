namespace FpsOverlay.Monitors;

/// <summary>Oturum boyunca tüm kare sürelerinin özeti.</summary>
public record FrameSummary(long Frames, double? AvgFps, double? Low1Fps);

/// <summary>
/// Kare sürelerini 0,25 ms'lik kutularda sayar (0-250 ms). Bellek sabit kalır; saatlerce oyunda bile
/// ortalama ve %1 düşük FPS gerçek kare sürelerinden hesaplanır.
/// </summary>
public sealed class FrameStats
{
    private const double BucketMs = 0.25;
    private const int Buckets = 1000;
    private readonly object _lock = new();
    private readonly long[] _hist = new long[Buckets + 1];
    private long _count;
    private double _sumMs;

    public void Add(double ms)
    {
        int i = Math.Min(Buckets, (int)(ms / BucketMs));
        lock (_lock)
        {
            _hist[i]++;
            _count++;
            _sumMs += ms;
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            Array.Clear(_hist);
            _count = 0;
            _sumMs = 0;
        }
    }

    public FrameSummary Snapshot()
    {
        lock (_lock)
        {
            if (_count < 30 || _sumMs <= 0) return new FrameSummary(_count, null, null);

            double avg = 1000.0 / (_sumMs / _count);   // ortalama kare süresinden ortalama FPS

            // %1 düşük: kare sürelerinin %99'luk dilimi
            long target = (long)Math.Ceiling(0.99 * _count);
            long cum = 0;
            int idx = Buckets;
            for (int i = 0; i <= Buckets; i++)
            {
                cum += _hist[i];
                if (cum >= target) { idx = i; break; }
            }
            double ms = (idx + 0.5) * BucketMs;
            return new FrameSummary(_count, avg, 1000.0 / ms);
        }
    }
}
