using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FpsOverlay;

/// <summary>
/// Oyunun .exe dosyasındaki simgeyi okur (ağ gerekmez). Büyük boyut (256) denenir, olmazsa küçüğe düşülür.
/// Sonuçlar bellekte saklanır; simge bulunamazsa null döner ve arayüz harfli kutu gösterir.
/// </summary>
public static class GameIcon
{
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIcons(string file, int index, int cx, int cy,
        IntPtr[] icons, int[] ids, uint count, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    /// <summary>Dosyanın simgesi; dosya yoksa ya da simge okunamazsa null.</summary>
    public static ImageSource? Get(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (Cache.TryGetValue(path, out var hit)) return hit;

        ImageSource? icon = null;
        try
        {
            if (File.Exists(path)) icon = Extract(path);
        }
        catch { /* simge okunamadı: harfli kutuya düş */ }

        Cache[path] = icon;
        return icon;
    }

    private static ImageSource? Extract(string path)
    {
        foreach (int size in new[] { 256, 128, 64, 48 })
        {
            var handles = new IntPtr[1];
            var ids = new int[1];
            uint n = PrivateExtractIcons(path, 0, size, size, handles, ids, 1, 0);
            if (n == 0 || n == uint.MaxValue || handles[0] == IntPtr.Zero) continue;

            try
            {
                var src = Imaging.CreateBitmapSourceFromHIcon(handles[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally
            {
                DestroyIcon(handles[0]);
            }
        }

        // Son çare: sistemin ilişkilendirdiği (32 px) simge
        using var assoc = System.Drawing.Icon.ExtractAssociatedIcon(path);
        if (assoc == null) return null;
        var fallback = Imaging.CreateBitmapSourceFromHIcon(assoc.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        fallback.Freeze();
        return fallback;
    }
}
