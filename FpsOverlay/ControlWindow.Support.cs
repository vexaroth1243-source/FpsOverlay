using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace FpsOverlay;

/// <summary>Sorun bildirmeyi kolaylaştırır: hata günlüğünü açar, tek tıkla destek bilgisini panoya kopyalar.</summary>
public partial class ControlWindow
{
    private void OpenErrorLog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string file = App.LogPath;
            string dir = Path.GetDirectoryName(file)!;
            Directory.CreateDirectory(dir);
            // Dosya varsa Explorer'da seçili göster; yoksa klasörü aç
            string args = File.Exists(file) ? $"/select,\"{file}\"" : $"\"{dir}\"";
            Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
            if (!File.Exists(file)) ShowToast("Hata günlüğü yok: henüz hata kaydedilmemiş.");
        }
        catch (Exception ex)
        {
            ShowToast("Klasör açılamadı: " + ex.Message);
        }
    }

    private void CopySupport_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("FPS Overlay destek bilgisi");
            sb.AppendLine("Sürüm: " + (typeof(App).Assembly.GetName().Version?.ToString(3) ?? "?"));
            sb.AppendLine("Windows: " + RuntimeInformation.OSDescription + " (" + RuntimeInformation.OSArchitecture + ")");
            sb.AppendLine(".NET: " + RuntimeInformation.FrameworkDescription);
            sb.AppendLine("Monitör Hz: " + DisplayInfo.RefreshHz(_hwnd) + (_s.LiquidHz >= 30 ? " (elle girilen: " + _s.LiquidHz + ")" : ""));
            sb.AppendLine("Sıvı cam: " + (_liquidOn ? "açık" : "kapalı") + (_liquidError != null ? " · hata: " + _liquidError : ""));
            if (_cap != null)
                sb.AppendLine($"Yakalama: {_cap.Method} · {_cap.Fps:0} kare/sn · {_cap.GrabMs:0.0} ms{_cap.Note}");
            sb.AppendLine($"Yakalama ayarı: {_s.LiquidCapture} · duraklat(oyun): {_s.LiquidPauseInGame} · arkadayken yavaşlat: {_s.LiquidSlowWhenInactive}");
            sb.AppendLine($"Cam: ön ayar {_s.LiquidPreset} · bükme {_s.LiquidBend:0.00} · kalınlık {_s.LiquidThickness:0.00} · ayrışma {_s.LiquidDisp:0.00} · kenar {_s.LiquidRim:0.00} · ovallik {_s.LiquidRound:0.00} · ton {_s.GlassDensity:0.00}");

            string tail = App.ReadLogTail(40);
            sb.AppendLine();
            sb.AppendLine(tail.Length == 0 ? "Hata günlüğü: boş" : "Hata günlüğü (son satırlar):");
            if (tail.Length > 0) sb.AppendLine(tail);

            System.Windows.Clipboard.SetText(sb.ToString());
            ShowToast("Destek bilgisi panoya kopyalandı\nSorun bildirirken yapıştır");
        }
        catch (Exception ex)
        {
            ShowToast("Kopyalanamadı: " + ex.Message);
        }
    }
}
