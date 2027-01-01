using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace FpsOverlay;

/// <summary>
/// Genel (global) kısayol tuşu. Ayrı, görünmez bir mesaj penceresi kullanır; böylece ana pencere
/// tepsideyken ve oyun öndeyken de çalışır. Kısayol "Ctrl+Shift+F9" gibi metin olarak saklanır.
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const int HotkeyId = 0x4F01;
    private const int ErrorHotkeyAlreadyRegistered = 1409;
    private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8, MOD_NOREPEAT = 0x4000;
    private static readonly IntPtr HwndMessage = new(-3);   // yalnızca mesaj alan pencere

    /// <summary>Tıklamayı geçirme kısayolu (OverlayWindow) için ayrılmış kombinasyon.</summary>
    public const string Reserved = "Ctrl+Shift+F10";

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private HwndSource? _source;
    private bool _registered;

    /// <summary>Kısayola basıldığında (arayüz iş parçacığında) tetiklenir.</summary>
    public event Action? Pressed;

    public HotkeyService()
    {
        var p = new HwndSourceParameters("FpsOverlay.Hotkey")
        {
            ParentWindow = HwndMessage,
            WindowStyle = 0,
            Width = 0,
            Height = 0
        };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            Pressed?.Invoke();
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// Kısayolu kaydeder (öncekini kaldırır). Boş metin kısayolu kapatır.
    /// Başarısızsa false döner ve <paramref name="error"/> kullanıcıya gösterilecek nedeni içerir.
    /// </summary>
    public bool Register(string? text, out string error)
    {
        error = "";
        Unregister();
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (_source == null) { error = "Kısayol servisi kullanılamıyor."; return false; }

        if (!TryParse(text, out uint mods, out uint vk))
        {
            error = "Kısayol okunamadı.";
            return false;
        }

        if (string.Equals(Normalize(text), Reserved, StringComparison.OrdinalIgnoreCase))
        {
            error = $"{Reserved} tıklamayı geçirme için ayrılmış. Başka bir kombinasyon seç.";
            return false;
        }

        if (!RegisterHotKey(_source.Handle, HotkeyId, mods | MOD_NOREPEAT, vk))
        {
            int code = Marshal.GetLastWin32Error();
            error = code == ErrorHotkeyAlreadyRegistered
                ? "Bu kombinasyon başka bir program tarafından kullanılıyor. Başka bir kombinasyon seç."
                : "Kısayol kaydedilemedi (hata " + code + ").";
            return false;
        }

        _registered = true;
        return true;
    }

    /// <summary>Kısayolu geçici olarak devre dışı bırakır (yeni kısayol yakalanırken gerekir).</summary>
    public void Unregister()
    {
        if (_registered && _source != null) UnregisterHotKey(_source.Handle, HotkeyId);
        _registered = false;
    }

    // --- Metin <-> tuş dönüşümü ---

    /// <summary>"Ctrl+Shift+F9" gibi metni değiştirici bayrakları ve sanal tuş koduna çevirir.</summary>
    public static bool TryParse(string? text, out uint mods, out uint vk)
    {
        mods = 0;
        vk = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2) return false;   // en az bir değiştirici + bir tuş

        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "ctrl": mods |= MOD_CONTROL; break;
                case "alt": mods |= MOD_ALT; break;
                case "shift": mods |= MOD_SHIFT; break;
                case "win": mods |= MOD_WIN; break;
                default: return false;
            }
        }

        string keyName = parts[^1];
        Key key;
        if (keyName.Length == 1 && char.IsDigit(keyName[0]))
            key = Key.D0 + (keyName[0] - '0');
        else if (!Enum.TryParse(keyName, true, out key) || key == Key.None)
            return false;

        int v = KeyInterop.VirtualKeyFromKey(key);
        if (v == 0) return false;
        vk = (uint)v;
        return mods != 0;
    }

    /// <summary>Değiştirici + tuştan okunur metni üretir ("Ctrl+Shift+F9").</summary>
    public static string Format(ModifierKeys mods, Key key)
    {
        var parts = new List<string>();
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        bool isDigit = key >= Key.D0 && key <= Key.D9;
        parts.Add(isDigit ? ((char)('0' + (key - Key.D0))).ToString() : key.ToString());
        return string.Join("+", parts);
    }

    /// <summary>Kaydedilmiş metni standart biçime getirir (karşılaştırma için).</summary>
    public static string Normalize(string text)
    {
        if (!TryParse(text, out uint mods, out uint vk)) return text;
        var key = KeyInterop.KeyFromVirtualKey((int)vk);
        var m = ModifierKeys.None;
        if ((mods & MOD_CONTROL) != 0) m |= ModifierKeys.Control;
        if ((mods & MOD_ALT) != 0) m |= ModifierKeys.Alt;
        if ((mods & MOD_SHIFT) != 0) m |= ModifierKeys.Shift;
        if ((mods & MOD_WIN) != 0) m |= ModifierKeys.Windows;
        return Format(m, key);
    }

    public void Dispose()
    {
        Unregister();
        _source?.RemoveHook(WndProc);
        _source?.Dispose();
        _source = null;
    }
}
