using System.IO;
using Xunit;

namespace FpsOverlay.Tests;

public class SafeIOTests : IDisposable
{
    public record Data(string Name = "", int N = 0);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "fpso_test_" + Guid.NewGuid().ToString("N"));
    private string P => Path.Combine(_dir, "a.json");

    public SafeIOTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void WriteThenRead_RoundTrips()
    {
        SafeIO.WriteAtomic(P, "{\"Name\":\"x\",\"N\":3}");
        var d = SafeIO.ReadJson<Data>(P);
        Assert.Equal("x", d!.Name);
        Assert.Equal(3, d.N);
    }

    [Fact]
    public void CorruptMain_FallsBackToBackup()
    {
        SafeIO.WriteAtomic(P, "{\"Name\":\"eski\",\"N\":1}");
        SafeIO.WriteAtomic(P, "{\"Name\":\"yeni\",\"N\":2}");   // eskisi .bak olur
        File.WriteAllText(P, "{bozuk");
        var d = SafeIO.ReadJson<Data>(P);
        Assert.Equal("eski", d!.Name);
    }

    [Fact]
    public void BothCorrupt_ReturnsNull_AndKeepsBozukCopy()
    {
        File.WriteAllText(P, "{bozuk");
        File.WriteAllText(P + ".bak", "yine bozuk");
        Assert.Null(SafeIO.ReadJson<Data>(P));
        Assert.True(File.Exists(P + ".bozuk"));
    }

    [Fact]
    public void Missing_ReturnsNull_AnyExistsFalse()
    {
        Assert.Null(SafeIO.ReadJson<Data>(P));
        Assert.False(SafeIO.AnyExists(P));
    }
}
