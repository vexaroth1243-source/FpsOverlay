using System.Runtime.InteropServices;

namespace FpsOverlay;

/// <summary>
/// PrtSc ve Win+Shift+S tuşlarını (kırpma aracı) gözler; tuşu ENGELLEMEZ, yalnızca haber verir.
/// Sıvı camda pencere yakalamadan çıkarıldığı için ekran görüntüsünde görünmez; bu tuşlara basılınca
/// pencere kısa süre yakalamaya geri açılır.
/// </summary>
internal sealed class ScreenshotKeyHook : IDisposable
{
    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);

    private const int WhKeyboardLl = 13, WmKeyDown = 0x100, WmSysKeyDown = 0x104;
    private const int VkSnapshot = 0x2C, VkS = 0x53, VkShift = 0x10, VkLWin = 0x5B, VkRWin = 0x5C;

    private IntPtr _hook;
    private HookProc? _proc;   // temsilci toplanmasın diye alanda tutulur

    /// <summary>Ekran görüntüsü tuşuna basıldı (tuş sistemde işlenmeden hemen önce, arayüz iş parçacığında).</summary>
    public event Action? Triggered;

    public bool Installed => _hook != IntPtr.Zero;

    public void Install()
    {
        if (_hook != IntPtr.Zero) return;
        _proc = Proc;
        _hook = SetWindowsHookEx(WhKeyboardLl, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) _proc = null;
    }

    private IntPtr Proc(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && (wParam == (IntPtr)WmKeyDown || wParam == (IntPtr)WmSysKeyDown))
        {
            int vk = Marshal.ReadInt32(lParam);
            bool snap = vk == VkSnapshot;
            bool snip = vk == VkS && GetAsyncKeyState(VkShift) < 0 && (GetAsyncKeyState(VkLWin) < 0 || GetAsyncKeyState(VkRWin) < 0);
            if (snap || snip)
            {
                try { Triggered?.Invoke(); } catch { /* tuş akışı bozulmasın */ }
            }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) { UnhookWindowsHookEx(_hook); _hook = IntPtr.Zero; }
        _proc = null;
    }
}
