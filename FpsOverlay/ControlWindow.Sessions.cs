using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using FpsOverlay.Monitors;

namespace FpsOverlay;

/// <summary>Oturum özeti ve veri (günlük klasörü, ayarları sıfırlama).</summary>
public partial class ControlWindow
{
    // --- Oyun oturumu özeti ---
    private readonly List<SessionSummary> _sessions = SessionStore.LoadWithRecovery();
    private int _sessionIdx;

    private void OnSessionEnded(SessionSummary s)
    {
        _sessions.Insert(0, s);
        if (_sessions.Count > SessionStore.MaxCount) _sessions.RemoveAt(_sessions.Count - 1);
        _sessionIdx = 0;
        ShowSession();
        if (GamesPanel.Visibility == Visibility.Visible) RefreshGamesUi();   // yeni toplamlar

        if (_s.SessionSummaryEnabled)
            _tray?.ShowHint("Oturum özeti · " + s.Game, SessionFormat.Brief(s));
    }

    private void ShowSession()
    {
        SessionRows.Children.Clear();

        if (_sessions.Count == 0)
        {
            SessionTitle.Text = "Henüz oturum yok";
            SessionSub.Visibility = Visibility.Collapsed;
            SessionNote.Text = "Bir oyun kapanınca ortalama, en düşük ve %1 düşük FPS ile en yüksek sıcaklık burada görünür. "
                             + "1 dakikadan kısa oturumlar kaydedilmez.";
            SessionNote.Visibility = Visibility.Visible;
            SessionButtons.Visibility = Visibility.Collapsed;
            return;
        }

        _sessionIdx = Math.Clamp(_sessionIdx, 0, _sessions.Count - 1);
        var s = _sessions[_sessionIdx];

        SessionTitle.Text = s.Game;
        SessionSub.Text = $"{s.Start:dd.MM.yyyy HH:mm}  ·  {_sessionIdx + 1} / {_sessions.Count}";
        SessionSub.Visibility = Visibility.Visible;
        foreach (var (label, value) in SessionFormat.Rows(s))
            SessionRows.Children.Add(MakeSessionRow(label, value));

        SessionNote.Visibility = Visibility.Collapsed;
        SessionButtons.Visibility = Visibility.Visible;
        SessPrev.IsEnabled = _sessionIdx < _sessions.Count - 1;   // önceki = daha eski
        SessNext.IsEnabled = _sessionIdx > 0;
    }

    private UIElement MakeSessionRow(string label, string value)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 5) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        grid.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12,
            Foreground = SubBrush,
            VerticalAlignment = VerticalAlignment.Center
        });

        var val = new TextBlock
        {
            Text = value,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            TextAlignment = TextAlignment.Right,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(12, 0, 0, 0)
        };
        Grid.SetColumn(val, 1);
        grid.Children.Add(val);
        return grid;
    }

    private void SessPrev_Click(object sender, RoutedEventArgs e)
    {
        _sessionIdx++;
        ShowSession();
    }

    private void SessNext_Click(object sender, RoutedEventArgs e)
    {
        _sessionIdx--;
        ShowSession();
    }

    private void SessCopy_Click(object sender, RoutedEventArgs e)
    {
        if (_sessions.Count == 0) return;
        try
        {
            Clipboard.SetText(SessionFormat.Text(_sessions[Math.Clamp(_sessionIdx, 0, _sessions.Count - 1)]));
            SessionNote.Text = "Özet panoya kopyalandı.";
        }
        catch
        {
            SessionNote.Text = "Panoya kopyalanamadı.";   // pano başka bir uygulamada kilitli olabilir
        }
        SessionNote.Visibility = Visibility.Visible;
    }

    private void SessionSwitch_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _s.SessionSummaryEnabled = SessionSwitch.IsChecked == true;
        _s.Save();
    }

    // --- Veri ---
    private void OpenLogs_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "FpsOverlay", "Kayitlar");
            System.IO.Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            DataNote.Text = "Klasör açılamadı: " + ex.Message;
        }
    }

    private void ResetSettings_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this,
            "Ayarlar varsayılana döndürülsün mü?\n\nOyun listen, oyun profillerin ve istatistiklerin silinmez.", "FPS Overlay",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        _s.ResetToDefaults();
        _s.Save();

        RefreshUiFromSettings();
        ReapplyHotkey();
        HotkeyNote.Text = "Varsayılan kısayol geri yüklendi.";
        _openGame = null;
        _openSession = null;
        _cmpA = _cmpB = null;
        ResetPicks();
        RefreshGamesUi();
        _svc.ApplyIntervals();
        ApplyBackground();
        Apply();
        DataNote.Text = "Ayarlar varsayılana döndürüldü. Oyun listen ve istatistiklerin korundu.";
    }
}
