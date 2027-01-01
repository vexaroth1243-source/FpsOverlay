namespace FpsOverlay;

/// <summary>
/// Sistem tepsisi simgesi. Windows'ta yeni simgeler önce sağ alttaki "gizli simgeler" okunun
/// içinde görünür; oradan görev çubuğuna sürüklenip sabitlenebilir.
///   Sol tık  : ana pencereyi aç / gizle
///   Sağ tık  : hızlı ayarlar penceresi (TrayPopup)
/// </summary>
public sealed class TrayService : IDisposable
{
    private readonly ControlWindow _owner;
    private readonly System.Windows.Forms.NotifyIcon _icon;
    private TrayPopup? _popup;
    private long _lastToggle;

    public TrayService(ControlWindow owner)
    {
        _owner = owner;
        _icon = new System.Windows.Forms.NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "FPS Overlay",
            Visible = true
        };
        _icon.MouseUp += OnMouseUp;
        _icon.BalloonTipClicked += (_, _) =>
        {
            try { _owner.ShowMainWindow(); }   // bildirime tıklayınca (ör. oturum özeti) ana pencere açılsın
            catch { /* pencere açılamadıysa önemli değil */ }
        };
        _owner.OverlayStateChanged += UpdateTooltip;
        UpdateTooltip();
    }

    private void UpdateTooltip()
    {
        // NotifyIcon.Text en fazla 63 karakter
        _icon.Text = _owner.OverlayRunning
            ? "FPS Overlay · Gösterge çalışıyor"
            : "FPS Overlay · Gösterge kapalı";
    }

    private void OnMouseUp(object? sender, System.Windows.Forms.MouseEventArgs e)
    {
        try
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Left)
            {
                // Çift tıklamada iki kez tetiklenip pencere yanıp sönmesin
                long now = Environment.TickCount64;
                if (now - _lastToggle < 400) return;
                _lastToggle = now;

                _popup?.Close();
                _owner.ToggleMainWindow();
            }
            else if (e.Button == System.Windows.Forms.MouseButtons.Right)
            {
                ShowPopup();
            }
        }
        catch (Exception ex)
        {
            ShowHint("FPS Overlay", "Tepsi menüsü açılamadı: " + ex.Message);
        }
    }

    private void ShowPopup()
    {
        if (_popup != null)
        {
            _popup.Close();   // açıkken tekrar sağ tık: kapat
            return;
        }

        var popup = new TrayPopup(_owner);
        popup.Closed += (_, _) =>
        {
            if (ReferenceEquals(_popup, popup)) _popup = null;
        };
        _popup = popup;
        popup.Show();
    }

    public void ShowHint(string title, string text)
    {
        try { _icon.ShowBalloonTip(4000, title, text, System.Windows.Forms.ToolTipIcon.Info); }
        catch { /* bildirim gösterilemezse önemli değil */ }
    }

    private static System.Drawing.Icon LoadIcon()
    {
        try
        {
            var info = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/app.ico"));
            using var stream = info.Stream;
            // Tepsi boyutuna (DPI'a göre 16/20/24...) en uygun çerçeveyi seç
            return new System.Drawing.Icon(stream, System.Windows.Forms.SystemInformation.SmallIconSize);
        }
        catch
        {
            return System.Drawing.SystemIcons.Application;
        }
    }

    public void Dispose()
    {
        _owner.OverlayStateChanged -= UpdateTooltip;
        try { _popup?.Close(); } catch { }
        _icon.Visible = false;   // simge, uygulama kapanınca tepside hayalet olarak kalmasın
        _icon.Dispose();
    }
}
