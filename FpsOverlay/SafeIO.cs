using System.IO;
using System.Text.Json;

namespace FpsOverlay;

/// <summary>
/// JSON dosyalarını güvenli yazar/okur. Yazarken önce geçici dosyaya yazılır, sonra eskisinin yerine geçirilir;
/// böylece yazma sırasında çökme ya da elektrik kesilmesi dosyayı yarım bırakmaz. Önceki sürüm ".bak" olarak kalır.
/// </summary>
internal static class SafeIO
{
    public static void WriteAtomic(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        if (File.Exists(path)) File.Replace(tmp, path, path + ".bak", true);
        else File.Move(tmp, path);
    }

    /// <summary>
    /// Önce asıl dosyayı, okunamazsa ".bak" yedeğini dener. İkisi de okunamazsa bozuk dosya ".bozuk" adıyla
    /// saklanır (üzerine yazılıp kaybolmasın) ve null döner. Dosya hiç yoksa da null döner.
    /// </summary>
    public static T? ReadJson<T>(string path) where T : class
    {
        foreach (var p in new[] { path, path + ".bak" })
        {
            try
            {
                if (!File.Exists(p)) continue;
                var v = JsonSerializer.Deserialize<T>(File.ReadAllText(p));
                if (v != null) return v;
            }
            catch { /* bu kopya okunamadı: sıradakini dene */ }
        }

        try { if (File.Exists(path)) File.Copy(path, path + ".bozuk", true); }
        catch { /* kopyalanamadıysa önemli değil */ }
        return null;
    }

    /// <summary>Asıl dosya ya da yedeği var mı? (Var ama okunamıyorsa bozuk demektir.)</summary>
    public static bool AnyExists(string path) => File.Exists(path) || File.Exists(path + ".bak");

    public static void DeleteWithBackup(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
        try { if (File.Exists(path + ".bak")) File.Delete(path + ".bak"); } catch { }
    }
}
