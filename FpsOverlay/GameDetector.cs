using System.Runtime.InteropServices;

namespace FpsOverlay;

/// <summary>
/// Tam ekran bir uygulama / oyun çalışıyor mu? Windows'un kendi "bildirim durumu" bilgisinden okunur
/// (oyunlar için "rahatsız etme" kararında kullanılan aynı kaynak): hem özel tam ekran hem kenarlıksız tam ekran yakalanır.
/// </summary>
internal static class GameDetector
{
    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    // 1: ekran koruyucu/kilit  2: tam ekran uygulama  3: tam ekran Direct3D (oyun)  4: sunum modu
    public static bool IsFullscreenAppRunning()
    {
        try
        {
            return SHQueryUserNotificationState(out int s) == 0 && s is 1 or 2 or 3 or 4;
        }
        catch { return false; }
    }
}
