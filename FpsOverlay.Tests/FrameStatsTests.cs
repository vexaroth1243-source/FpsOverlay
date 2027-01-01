using FpsOverlay.Monitors;
using Xunit;

namespace FpsOverlay.Tests;

public class FrameStatsTests
{
    [Fact]
    public void TooFewFrames_ReturnsNull()
    {
        var s = new FrameStats();
        for (int i = 0; i < 29; i++) s.Add(16.0);
        var r = s.Snapshot();
        Assert.Equal(29, r.Frames);
        Assert.Null(r.AvgFps);
        Assert.Null(r.Low1Fps);
    }

    [Fact]
    public void ConstantFrameTime_GivesMatchingFps()
    {
        var s = new FrameStats();
        for (int i = 0; i < 1000; i++) s.Add(10.0);   // 100 FPS
        var r = s.Snapshot();
        Assert.Equal(100.0, r.AvgFps!.Value, 1);
        Assert.InRange(r.Low1Fps!.Value, 98.0, 100.0);   // kutu genişliği 0,25 ms: küçük sapma olur
    }

    [Fact]
    public void Low1_ReflectsSlowestOnePercent()
    {
        var s = new FrameStats();
        for (int i = 0; i < 980; i++) s.Add(10.0);
        for (int i = 0; i < 20; i++) s.Add(50.0);   // en yavaş %2 kare: 20 FPS
        var r = s.Snapshot();
        Assert.InRange(r.Low1Fps!.Value, 19.0, 21.0);
        Assert.True(r.AvgFps > r.Low1Fps);
    }

    [Fact]
    public void HugeFrameTime_DoesNotOverflowBuckets()
    {
        var s = new FrameStats();
        for (int i = 0; i < 100; i++) s.Add(10_000.0);   // 10 sn'lik takılma, 250 ms'den büyük
        var r = s.Snapshot();
        Assert.NotNull(r.Low1Fps);
        Assert.True(r.Low1Fps < 5);
    }

    [Fact]
    public void Reset_ClearsEverything()
    {
        var s = new FrameStats();
        for (int i = 0; i < 100; i++) s.Add(8.0);
        s.Reset();
        var r = s.Snapshot();
        Assert.Equal(0, r.Frames);
        Assert.Null(r.AvgFps);
    }
}
