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

/// <summary>Oyunlar sekmesi: kütüphane, oyun sayfası, yol, tarama ve oyun profilleri.</summary>
public partial class ControlWindow
{
    // --- Oyun kütüphanesi ---
    private string? _openGame;              // ayrıntısı açık oyunun süreç adı; null: liste görünümü
    private SessionSummary? _openSession;   // oyun sayfasından açılan oturum ayrıntısı
    private CompareSubject? _cmpA, _cmpB;   // ikisi de doluysa karşılaştırma sayfası açık
    private bool CompareOpen => _cmpA != null && _cmpB != null;

    /// <summary>Şu an görünen sayfa: liste, oyun, oturum ayrıntısı ya da karşılaştırma.</summary>
    private Panel CurrentGamesView() =>
        CompareOpen ? CompareView
        : _openSession != null ? SessionDetailView
        : _openGame != null ? GameDetailView
        : GamesListView;

    /// <summary>Açık görünümdeki (liste ya da ayrıntı) kartları sırayla kayarak gösterir.</summary>
    private void RevealGamesView()
    {
        var view = CurrentGamesView();
        int i = 0;
        foreach (UIElement child in view.Children)
        {
            if (child.Visibility != Visibility.Visible) continue;
            if (ReferenceEquals(child, GameCards))
            {
                foreach (UIElement card in GameCards.Children)
                    Reveal(card, 50 + 60 * Math.Min(i++, 8), 380, 14);
                continue;
            }
            Reveal(child, 50 + 60 * Math.Min(i++, 8), 380, 14);
        }
    }

    /// <summary>Liste ya da ayrıntı görünümüne geçer (null: liste) ve kartları sırayla gösterir.</summary>
    private void NavigateGames(string? game)
    {
        _openGame = game;
        _openSession = null;
        _cmpA = _cmpB = null;
        ResetPicks();
        ShowGamesPage();
    }

    /// <summary>Sayfayı yeniden kurar, en üste kaydırır ve kartları sırayla gösterir.</summary>
    private void ShowGamesPage()
    {
        RefreshGamesUi();
        RightScroll.ScrollToVerticalOffset(0);   // yeni sayfa en üstten başlasın
        RevealGamesView();
    }

    /// <summary>Açık görünümü yeniden çizer (animasyonsuz). Oturum bitince / oyun değişince de çağrılır.</summary>
    private void RefreshGamesUi()
    {
        if (_openGame != null && !_s.Games.ContainsKey(_openGame)) _openGame = null;   // oyun silinmişse listeye dön
        if (_openGame == null) _openSession = null;
        if (_openSession != null && !_sessions.Contains(_openSession)) _openSession = null;   // oturum silinmişse oyuna dön
        UpdatePageLayout();

        bool cmp = CompareOpen;
        GamesListView.Visibility = !cmp && _openGame == null ? Visibility.Visible : Visibility.Collapsed;
        GameDetailView.Visibility = !cmp && _openGame != null && _openSession == null ? Visibility.Visible : Visibility.Collapsed;
        SessionDetailView.Visibility = !cmp && _openSession != null ? Visibility.Visible : Visibility.Collapsed;
        CompareView.Visibility = cmp ? Visibility.Visible : Visibility.Collapsed;

        // Görünmeyen kod-kurulumlu sayfaları boşalt (eski grafikler arkada kalmasın)
        if (!cmp) CompareView.Children.Clear();
        if (cmp || _openSession == null) SessionDetailView.Children.Clear();

        if (cmp) BuildCompare();
        else if (_openSession != null) BuildSessionDetail(_openSession);
        else if (_openGame == null) BuildGameList();
        else BuildGameDetail(_openGame);
    }

    private void BuildGameList()
    {
        GameCards.Children.Clear();
        var items = _s.Games
            .Select(kv => (Key: kv.Key, Name: kv.Value, Rec: GameStore.Get(kv.Key)))
            .ToList();

        IEnumerable<(string Key, string Name, GameRecord? Rec)> sorted = _s.GameSort switch
        {
            "name" => items.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase),
            "time" => items.OrderByDescending(x => x.Rec?.TotalSec ?? 0)
                           .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase),
            "fps" => items.OrderByDescending(x => x.Rec?.AvgFps() ?? -1)
                          .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase),
            _ => items.OrderByDescending(x => x.Rec?.LastPlayed ?? DateTime.MinValue)
                      .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
        };

        foreach (var x in sorted)
            GameCards.Children.Add(MakeGameCard(x.Key, x.Name, x.Rec));

        GamesEmpty.Visibility = _s.Games.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        GameSortTile.Visibility = _s.Games.Count >= 2 ? Visibility.Visible : Visibility.Collapsed;   // tek oyunu sıralamak anlamsız
        UpdateGamePickUi();
    }

    // --- Oyunlar ayarları ---
    private void GameSort_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _s.GameSort = (string)((RadioButton)sender).Tag;
        _s.Save();
        BuildGameList();
    }

    private void MinSession_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _s.MinSessionMinutes = int.Parse((string)((RadioButton)sender).Tag, Fmt.Tr);
        _s.Save();
    }

    private void GameSetting_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _s.TrackOnlyLibrary = TrackOnlySwitch.IsChecked == true;
        _s.AutoAddGames = AutoAddSwitch.IsChecked == true;
        _s.OverlayOnlyInGame = OverlayOnlyInGameSwitch.IsChecked == true;
        _s.Save();
        UpdateGameSettingsUi();
        ApplyOverlayVisibility();
    }

    /// <summary>"Yalnızca listemdeki oyunlar" açıkken otomatik ekleme anlamsız; anahtarı pasif yap.</summary>
    private void UpdateGameSettingsUi() => AutoAddSwitch.IsEnabled = !_s.TrackOnlyLibrary;

    /// <summary>"Göstergeyi yalnızca oyundayken göster" açıksa oyun yokken göstergeyi gizler, oyun varken gösterir.</summary>
    private void ApplyOverlayVisibility()
    {
        if (_overlay == null) return;
        bool show = !_s.OverlayOnlyInGame || _s.ActiveGame != null;
        if (show && !_overlay.IsVisible) _overlay.Show();
        else if (!show && _overlay.IsVisible) _overlay.Hide();
    }

    private void GamesResetAll_Click(object sender, RoutedEventArgs e)
    {
        var ok = MessageBox.Show(this, "Tüm oyunların istatistikleri ve oturum geçmişi silinsin mi?\n\nOyun listen ve profiller silinmez.",
                                 "FPS Overlay", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ok != MessageBoxResult.Yes) return;

        GameStore.ResetAll();
        SessionStore.Clear();
        _sessions.Clear();
        _sessionIdx = 0;
        ShowSession();
        RefreshGamesUi();
    }

    private UIElement MakeGameCard(string key, string name, GameRecord? rec)
    {
        bool playing = _s.ActiveGame == key;
        bool hasData = rec is { Sessions: > 0 };
        var card = new Border { Style = (Style)FindResource("Tile"), Cursor = Cursors.Hand };

        // Karşılaştırma için seçim modu: seçili kart vurgulanır, ölçümü olmayan oyun soluk kalır
        if (_pickGameMode && _pickGames.Contains(key))
        {
            card.BorderBrush = AccentBrush;
            card.Background = Accent.Tint26;   // ortak fırça: renk değişince anında yenilenir
        }
        else if (_pickGameMode && !hasData)
        {
            card.Opacity = 0.45;
        }

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        string sub = hasData
            ? SessionFormat.Duration(rec!.TotalSec) + " · " + rec.Sessions.ToString(Fmt.Tr) + " oturum"
            : "Henüz oturum yok";
        if (_s.IsIgnored(key)) sub = hasData ? "İzlenmiyor · " + sub : "İzlenmiyor";
        if (playing) sub = "● Şu an oynanıyor";

        var cover = CoverTile(key, name, 46);
        cover.Margin = new Thickness(0, 0, 14, 0);
        grid.Children.Add(cover);

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock
        {
            Text = name,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        left.Children.Add(new TextBlock
        {
            Text = sub,
            FontSize = 11,
            Foreground = playing ? AccentBrush : SubBrush,
            Margin = new Thickness(0, 2, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        Grid.SetColumn(left, 1);
        grid.Children.Add(left);

        if (rec?.AvgFps() is { } avg)
        {
            var right = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            right.Children.Add(new TextBlock
            {
                Text = avg.ToString("0", Fmt.Tr),
                FontSize = 22,
                FontWeight = FontWeights.Bold,
                Foreground = AccentBrush,
                HorizontalAlignment = HorizontalAlignment.Right
            });
            right.Children.Add(new TextBlock
            {
                Text = "ort. FPS",
                FontSize = 10,
                Foreground = SubBrush,
                HorizontalAlignment = HorizontalAlignment.Right
            });
            Grid.SetColumn(right, 2);
            grid.Children.Add(right);
        }

        card.Child = grid;
        card.MouseLeftButtonUp += (_, _) =>
        {
            if (_pickGameMode) PickGame(key);
            else NavigateGames(key);
        };
        return card;
    }

    // --- Oyun sayfası ---
    private static readonly SolidColorBrush ToneWarn = new(Color.FromRgb(0xFF, 0xC9, 0x40));
    private static readonly SolidColorBrush ToneBad = new(Color.FromRgb(0xFF, 0x45, 0x3A));
    private static readonly SolidColorBrush ToneInfo = new(Color.FromRgb(0x8A, 0xB4, 0xF8));

    private static SolidColorBrush ToneBrush(Tone t) => t switch
    {
        Tone.Good => GreenBrush,
        Tone.Warn => ToneWarn,
        Tone.Bad => ToneBad,
        _ => ToneInfo
    };

    /// <summary>Oyun sayfası açıkken orta panel gizlenir ve sayfa iki sütunu kaplar; liste/diğer sekmelerde eski düzen.</summary>
    private void UpdatePageLayout()
    {
        bool wide = TabGames.IsChecked == true && (_openGame != null || CompareOpen);
        MetricsPanel.Visibility = wide ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetColumn(RightPanel, wide ? 1 : 2);
        Grid.SetColumnSpan(RightPanel, wide ? 2 : 1);
        PanelTitle.Visibility = wide ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string FpsText(double v) => v < 100 ? v.ToString("0.0", Fmt.Tr) : v.ToString("0", Fmt.Tr);

    private static string Ago(DateTime t)
    {
        int days = (DateTime.Now.Date - t.Date).Days;
        if (days <= 0) return "Bugün";
        if (days == 1) return "Dün";
        if (days < 30) return days.ToString(Fmt.Tr) + " gün önce";
        if (days < 365) return (days / 30).ToString(Fmt.Tr) + " ay önce";
        return (days / 365).ToString(Fmt.Tr) + " yıl önce";
    }

    private static TextBlock BigText(string text, Brush? brush = null, double size = 26) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = FontWeights.Bold,
        Foreground = brush ?? Brushes.White,
        HorizontalAlignment = HorizontalAlignment.Center,
        TextAlignment = TextAlignment.Center,
        TextWrapping = TextWrapping.Wrap
    };

    /// <summary>Rapor kutusu: üstte küçük başlık, ortada ana değer, altta isteğe bağlı çubuk ve açıklama.</summary>
    private Border StatTile(string label, FrameworkElement body, string? sub = null,
                            FrameworkElement? extra = null, bool last = false)
    {
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11,
            Foreground = SubBrush,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        body.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Add(body);
        if (extra != null) panel.Children.Add(extra);
        if (sub != null)
        {
            panel.Children.Add(new TextBlock
            {
                Text = sub,
                FontSize = 11,
                Foreground = SubBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0)
            });
        }
        return new Border
        {
            Style = (Style)FindResource("Tile"),
            Margin = new Thickness(0, 0, last ? 0 : 10, 10),
            Child = panel
        };
    }

    private static FrameworkElement GradeBody(Grade g)
    {
        string glyph = g.Tone switch { Tone.Good => "✓", Tone.Bad => "✕", Tone.Warn => "!", _ => "–" };
        var badge = new Border
        {
            Width = 28,
            Height = 28,
            CornerRadius = new CornerRadius(14),
            Background = ToneBrush(g.Tone),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = glyph,
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x14, 0x16, 0x1A)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(badge);
        row.Children.Add(new TextBlock
        {
            Text = g.Text,
            FontSize = 22,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        return row;
    }

    /// <summary>İnce yükleme çubuğu (0-100).</summary>
    private static FrameworkElement LoadBar(double percent)
    {
        double p = Math.Clamp(percent, 0, 100);
        var grid = new Grid { Height = 6, Margin = new Thickness(6, 10, 6, 0) };
        grid.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)) });

        var fill = new Grid();
        fill.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(p, 0.01), GridUnitType.Star) });
        fill.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(100 - p, 0.01), GridUnitType.Star) });
        fill.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = AccentBrush });
        grid.Children.Add(fill);
        return grid;
    }

    private static UIElement InsightRow(Insight ins)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        grid.Children.Add(new Border
        {
            Width = 10,
            Height = 10,
            CornerRadius = new CornerRadius(5),
            Background = ToneBrush(ins.Tone),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(2, 5, 12, 0)
        });

        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = ins.Title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
        text.Children.Add(new TextBlock
        {
            Text = ins.Text,
            FontSize = 12,
            Foreground = SubBrush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0)
        });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        return grid;
    }

    private void BuildGameDetail(string key)
    {
        string name = _s.Games.TryGetValue(key, out var n) ? n : key;
        bool playing = _s.ActiveGame == key;
        var mine = _sessions.Where(x => x.Game == key).ToList();   // en yenisi başta
        var rec = GameStore.Get(key);
        var r = rec is { Sessions: > 0 } ? rec : null;

        if (playing) TryRememberPath(key);
        string? path = GamePath(key);

        // Üst bilgi
        GameTitle.Text = name;
        GameLivePill.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
        GameSub.Text = path ?? (key + ".exe");
        GameSub.ToolTip = path;
        FillCover(name, path);
        GameLaunchButton.Visibility = path != null && !playing ? Visibility.Visible : Visibility.Collapsed;
        GameFolderButton.Visibility = path != null ? Visibility.Visible : Visibility.Collapsed;

        // Özet kutuları
        GameLastOpened.Text = playing ? "Şimdi" : r != null ? Ago(r.LastPlayed) : "—";
        double week = mine.Where(x => x.Start >= DateTime.Now.AddDays(-7)).Sum(x => x.DurationSec);
        GameWeek.Text = week > 0 ? SessionFormat.Duration(week) : "Yok";
        GameLastSession.Text = mine.Count > 0 ? SessionFormat.Duration(mine[0].DurationSec) : "—";
        GameTotal.Text = r != null ? SessionFormat.Duration(r.TotalSec) : "—";

        // Rapor
        GameReportGrid.Children.Clear();
        GameLoadGrid.Children.Clear();
        GameInsights.Children.Clear();
        var showReport = r != null ? Visibility.Visible : Visibility.Collapsed;
        GameReportHeader.Visibility = showReport;
        GameReportGrid.Visibility = showReport;
        GameLoadGrid.Visibility = showReport;
        GameInsightTile.Visibility = showReport;
        GameEmptyTile.Visibility = r != null ? Visibility.Collapsed : Visibility.Visible;

        if (r == null)
        {
            GameEmptyText.Text = playing
                ? $"Şu an oynanıyor. Oyunu kapattığında (en az {_s.MinSessionMinutes} dakikalık oturum) performans raporu, yorumlar ve grafik burada görünür."
                : $"Henüz ölçüm yok. Bu oyunu oynayıp kapattığında (en az {_s.MinSessionMinutes} dakikalık oturum) performans raporu, yorumlar ve FPS grafiği burada görünür.";
        }
        else
        {
            GameReportDate.Text = r.LastPlayed.ToString("dd.MM.yyyy HH:mm", Fmt.Tr)
                + "  ·  " + r.Sessions.ToString(Fmt.Tr) + " oturumun ortalaması";

            FillReport(GameReportGrid, GameLoadGrid, r, key);

            // Yorumlar
            foreach (var ins in GameReport.Build(r, _s.CpuWarnFor(key), _s.GpuWarnFor(key), _s.TempWarnEnabled, _svc.VramTotalGb, mine))
                GameInsights.Children.Add(InsightRow(ins));
        }

        BuildFpsChart(mine);

        // Son oturumlar (tıklanınca zaman çizgisi açılır)
        BuildRecentRows(mine);

        // Bu oyun için izleme ayarları
        UpdateGameOptsUi(key);

        // Profil
        bool hasProfile = _s.Profiles.ContainsKey(key);
        bool old = _loading;
        _loading = true;
        GameProfileSwitch.IsChecked = hasProfile;
        _loading = old;
        GameProfileNote.Text = hasProfile
            ? "Oyun açılınca bu oyuna özel konum ve değerler uygulanır. Değiştirmek için oyun çalışırken Katman sekmesinden ayarla."
            : "Kapalı: genel ayarlar kullanılıyor. Açarsan şu anki konum ve değerler bu oyun için kopyalanır.";
    }

    /// <summary>Son 15 oturumun ortalama FPS'ini çubuk grafikle gösterir (en yeni sağda).</summary>
    private void BuildFpsChart(List<SessionSummary> mine)
    {
        GameChart.Children.Clear();
        GameChart.ColumnDefinitions.Clear();

        var list = mine.Where(x => x.AvgFps != null).Take(15).Reverse().ToList();
        if (list.Count < 2)
        {
            GameChartNote.Text = "Grafik için en az 2 oturum gerekir.";
            return;
        }

        double max = list.Max(x => x.AvgFps!.Value);
        if (max <= 0) return;

        for (int i = 0; i < list.Count; i++)
        {
            var s = list[i];
            GameChart.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var bar = new Border
            {
                Height = Math.Max(4, 84 * s.AvgFps!.Value / max),
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(2, 0, 2, 0),
                CornerRadius = new CornerRadius(4, 4, 2, 2),
                Background = AccentBrush,
                Opacity = i == list.Count - 1 ? 1.0 : 0.45,   // en yeni oturum belirgin
                ToolTip = s.Start.ToString("dd.MM.yyyy HH:mm", Fmt.Tr) + "\n"
                          + "ort. " + FpsText(s.AvgFps.Value) + " FPS · " + SessionFormat.Duration(s.DurationSec)
            };
            Grid.SetColumn(bar, i);
            GameChart.Children.Add(bar);
        }
        GameChartNote.Text = $"Son {list.Count} oturumun ortalama FPS'i, en yenisi sağda. En yüksek {FpsText(max)}.";
    }

    // --- Oyun yolu: "Oyunu başlat" ve "Klasörü aç" için ---
    private string? GamePath(string key) =>
        _s.GamePaths.TryGetValue(key, out var p) && System.IO.File.Exists(p) ? p : null;

    /// <summary>Oyun şu an çalışıyorsa .exe yolunu süreçten öğrenip saklar.</summary>
    private void TryRememberPath(string key)
    {
        if (GamePath(key) != null) return;
        try
        {
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(key))
            {
                try
                {
                    string? file = p.MainModule?.FileName;
                    if (!string.IsNullOrEmpty(file))
                    {
                        _s.GamePaths[key] = file;
                        _s.Save();
                        return;
                    }
                }
                catch { /* bu sürecin yoluna erişilemedi */ }
                finally { p.Dispose(); }
            }
        }
        catch { /* süreç listesi okunamadı */ }
    }

    private void GameLaunch_Click(object sender, RoutedEventArgs e)
    {
        if (_openGame is not { } key || GamePath(key) is not { } path) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path)
            {
                UseShellExecute = true,
                WorkingDirectory = System.IO.Path.GetDirectoryName(path) ?? ""
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Oyun başlatılamadı:\n\n" + ex.Message, "FPS Overlay",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void GameFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_openGame is not { } key || GamePath(key) is not { } path) return;
        try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\""); }
        catch { /* klasör açılamadı */ }
    }

    private void GameBack_Click(object sender, RoutedEventArgs e) => NavigateGames(null);

    private void GameProfile_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || _openGame is not { } key) return;
        if (GameProfileSwitch.IsChecked == true) _s.EnableProfile(key);
        else _s.RemoveProfile(key);

        RefreshUiFromSettings();   // oyun şu an çalışıyorsa etkin konum ve değerler değişir
        Apply();
        UpdateProfileUi();
        BuildGameDetail(key);
    }

    private void GameReset_Click(object sender, RoutedEventArgs e)
    {
        if (_openGame is not { } key) return;
        var ok = MessageBox.Show(this, "Bu oyunun tüm istatistikleri silinsin mi?", "FPS Overlay",
                                 MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ok != MessageBoxResult.Yes) return;

        GameStore.Reset(key);
        SessionStore.RemoveGame(key);              // diskteki oturum geçmişinden de sil (yeniden açılınca geri gelmesin)
        _sessions.RemoveAll(x => x.Game == key);   // ekrandaki oturum listesinden de çıkar
        ResetPicks();
        _sessionIdx = 0;
        ShowSession();
        BuildGameDetail(key);
    }

    private void GameRemove_Click(object sender, RoutedEventArgs e)
    {
        if (_openGame is not { } key) return;
        _s.RemoveFromLibrary(key);   // yol, profil ve oyun seçenekleri de silinir; otomatik eklemeyle geri gelmez
        _s.Save();
        NavigateGames(null);
    }

    // Oyun ekleme: çalışan uygulamalardan seç ya da .exe göster
    private void AddGame_Click(object sender, RoutedEventArgs e)
    {
        if (AddGamePanel.Visibility == Visibility.Visible)
        {
            AddGamePanel.Visibility = Visibility.Collapsed;
            return;
        }
        FillRunningList();
        AddGameNote.Text = "Oyunu açtıysan listede görünür. Görünmüyorsa .exe dosyasını göster.";
        AddGamePanel.Visibility = Visibility.Visible;
    }

    private readonly Dictionary<string, string> _runningPaths = new(StringComparer.OrdinalIgnoreCase);

    private void FillRunningList()
    {
        RunningList.Children.Clear();
        _runningPaths.Clear();

        // Pencereli çalışan uygulamalar (ad -> pencere başlığı); tarayıcı vb. ve zaten ekli olanlar hariç
        var found = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in System.Diagnostics.Process.GetProcesses())
        {
            try
            {
                if (p.Id != Environment.ProcessId
                    && p.MainWindowHandle != IntPtr.Zero
                    && !SamplingService.IsNotGame(p.ProcessName)
                    && !_s.Games.ContainsKey(FpsOverlay.Settings.GameKey(p.ProcessName)))
                {
                    found.TryAdd(p.ProcessName, p.MainWindowTitle);
                    try
                    {
                        if (p.MainModule?.FileName is { Length: > 0 } file) _runningPaths.TryAdd(p.ProcessName, file);
                    }
                    catch { /* yolu okunamadı: oyun yine eklenebilir */ }
                }
            }
            catch { /* erişilemeyen süreci atla */ }
            finally { p.Dispose(); }
        }

        // Önce şu an kare üreten (oynanan) uygulama, sonra alfabetik; çok uzamasın
        const int ShowMax = 20;
        var ordered = found
            .OrderByDescending(kv => string.Equals(kv.Key, _svc.FpsProcess, StringComparison.OrdinalIgnoreCase)
                                     || FpsOverlay.Settings.GameKey(kv.Key) == _svc.ActiveGame)
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var (name, title) in ordered.Take(ShowMax))
        {
            var btn = new Button
            {
                Style = (Style)FindResource("BigButton"),
                Content = name,
                Height = 34,
                FontSize = 12,
                Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
                Margin = new Thickness(0, 0, 0, 4),
                ToolTip = string.IsNullOrWhiteSpace(title) ? name : title
            };
            string captured = name;
            btn.Click += (_, _) => AddGame(captured, _runningPaths.GetValueOrDefault(captured));
            RunningList.Children.Add(btn);
        }

        if (found.Count > ShowMax)
        {
            RunningList.Children.Add(new TextBlock
            {
                Text = $"… ve {found.Count - ShowMax} uygulama daha. Oyun burada yoksa .exe dosyasını göster ya da «Bilgisayarı tara»yı kullan.",
                FontSize = 12,
                Foreground = SubBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 2, 0, 8)
            });
        }

        if (found.Count == 0)
        {
            RunningList.Children.Add(new TextBlock
            {
                Text = "Çalışan uygulama bulunamadı.",
                FontSize = 12,
                Foreground = SubBrush,
                Margin = new Thickness(2, 0, 0, 8)
            });
        }
    }

    private void AddGameFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Oyunun .exe dosyasını seç",
            Filter = "Uygulama (*.exe)|*.exe|Tüm dosyalar|*.*"
        };
        if (dlg.ShowDialog(this) != true) return;
        AddGame(System.IO.Path.GetFileNameWithoutExtension(dlg.FileName), dlg.FileName);
    }

    private void AddGame(string processName, string? exePath = null)
    {
        string key = FpsOverlay.Settings.GameKey(processName);
        if (key.Length == 0) return;

        if (_s.Games.ContainsKey(key))
        {
            AddGameNote.Text = processName + " zaten listede.";
            return;
        }

        _s.AddToLibrary(key, processName, exePath);
        _s.Save();
        AddGamePanel.Visibility = Visibility.Collapsed;
        RefreshGamesUi();
    }

    // --- Bilgisayar taraması ---
    private CancellationTokenSource? _scanCts;
    private readonly List<(CheckBox Box, FoundGame Game)> _scanRows = new();

    private async void ScanGames_Click(object sender, RoutedEventArgs e)
    {
        // Tarama sürerken düğme "durdur" olur
        if (_scanCts != null)
        {
            _scanCts.Cancel();
            return;
        }

        var cts = _scanCts = new CancellationTokenSource();
        var ct = cts.Token;

        ScanButton.Content = "Taramayı durdur";
        ScanPanel.Visibility = Visibility.Visible;
        ScanList.Children.Clear();
        _scanRows.Clear();
        ScanActions.Visibility = Visibility.Collapsed;
        ScanStatus.Text = "Taranıyor…";

        var progress = new Progress<string>(msg => ScanStatus.Text = msg);
        List<FoundGame> found;
        try
        {
            found = await Task.Run(() => GameScanner.Scan(progress, ct));
        }
        catch (Exception ex)
        {
            found = new List<FoundGame>();
            ScanStatus.Text = "Tarama tamamlanamadı: " + ex.Message;
            _scanCts = null;
            ScanButton.Content = "Bilgisayarı tara";
            return;
        }

        bool cancelled = ct.IsCancellationRequested;
        cts.Dispose();
        _scanCts = null;
        ScanButton.Content = "Bilgisayarı tara";

        // Zaten kütüphanede olanları listeleme
        var fresh = found.Where(g => !_s.Games.ContainsKey(FpsOverlay.Settings.GameKey(g.Process))).ToList();
        int already = found.Count - fresh.Count;

        if (fresh.Count == 0)
        {
            ScanStatus.Text = (cancelled ? "Tarama durduruldu. " : "")
                + (found.Count == 0
                    ? "Oyun bulunamadı. Oyunların başka bir yerdeyse «Dosyadan seç (.exe)» ile ekleyebilirsin."
                    : $"Yeni oyun yok; bulunan {already} oyun zaten listende.");
            return;
        }

        ScanStatus.Text = (cancelled ? "Tarama durduruldu. " : "")
            + $"{fresh.Count} yeni oyun bulundu" + (already > 0 ? $" ({already} tanesi zaten listende)." : ".")
            + " Eklemek istediklerini işaretle. «olası» yazanlar tahmindir, emin olmadıklarını işaretlemeden bırak.";

        foreach (var g in fresh)
        {
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = g.Name, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock
            {
                Text = g.Source + " · " + g.Process + ".exe" + (g.Certain ? "" : " · olası"),
                FontSize = 11,
                Foreground = SubBrush,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var box = new CheckBox
            {
                Content = text,
                IsChecked = g.Certain,
                ToolTip = g.ExePath
            };
            box.Checked += (_, _) => UpdateScanAddLabel();
            box.Unchecked += (_, _) => UpdateScanAddLabel();
            ScanList.Children.Add(box);
            _scanRows.Add((box, g));
        }

        ScanActions.Visibility = Visibility.Visible;
        UpdateScanAddLabel();
    }

    private void UpdateScanAddLabel()
    {
        int n = _scanRows.Count(r => r.Box.IsChecked == true);
        ScanAddButton.Content = n > 0 ? $"Seçilenleri ekle ({n})" : "Seçilenleri ekle";
        ScanAddButton.IsEnabled = n > 0;
    }

    private void ScanToggleAll_Click(object sender, RoutedEventArgs e)
    {
        bool anyOff = _scanRows.Any(r => r.Box.IsChecked != true);
        foreach (var (box, _) in _scanRows) box.IsChecked = anyOff;
    }

    private void ScanAddSelected_Click(object sender, RoutedEventArgs e)
    {
        int added = 0;
        foreach (var (box, g) in _scanRows)
        {
            if (box.IsChecked != true) continue;
            string key = FpsOverlay.Settings.GameKey(g.Process);
            if (key.Length == 0 || _s.Games.ContainsKey(key)) continue;
            _s.AddToLibrary(key, g.Name, g.ExePath);
            added++;
        }

        if (added == 0) return;

        _s.Save();
        _scanRows.Clear();
        ScanList.Children.Clear();
        ScanActions.Visibility = Visibility.Collapsed;
        ScanPanel.Visibility = Visibility.Collapsed;
        AddGamePanel.Visibility = Visibility.Collapsed;
        RefreshGamesUi();
    }

    // --- Oyun profilleri ---
    private static readonly SolidColorBrush DeleteBrush = new(Color.FromArgb(0x33, 0xFF, 0x5A, 0x4F));

    /// <summary>Ölçülen oyun değişti: o oyunun profili varsa uygula, yoksa genel ayarlara dön.</summary>
    private void OnGameChanged()
    {
        _s.SetActiveGame(_svc.ActiveGame);
        AutoAddActiveGame();
        RefreshUiFromSettings();
        _overlay?.ApplySettings();
        ApplyOverlayVisibility();
        UpdateProfileUi();
        if (GamesPanel.Visibility == Visibility.Visible) RefreshGamesUi();   // "şu an oynanıyor" işareti
    }

    /// <summary>"Yeni oyunları listeye ekle" açıksa algılanan oyunu kütüphaneye ekler.</summary>
    private void AutoAddActiveGame()
    {
        if (!_s.AutoAddGames || _s.TrackOnlyLibrary || _svc.ActiveGame is not { } key) return;
        if (_s.Games.ContainsKey(key) || _s.WasRemoved(key)) return;

        // Görünen ad: ölçülen sürecin gerçek yazımı (küçük harf anahtar değil)
        string display = _svc.FpsProcess is { } p && FpsOverlay.Settings.GameKey(p) == key ? p : key;
        _s.AddToLibrary(key, display, null);
        TryRememberPath(key);
        _s.Save();
    }

    private void UpdateProfileUi()
    {
        bool old = _loading;
        _loading = true;

        string? game = _s.ActiveGame;
        bool has = _s.ActiveProfile != null;

        ProfileGame.Text = game == null ? "Şu an algılanan oyun yok" : "Algılanan oyun: " + game;
        ProfileSwitch.IsEnabled = game != null;
        ProfileSwitch.IsChecked = has;
        ProfileNote.Text = game == null
            ? "Bir oyun çalışırken buradan o oyuna özel konum ve değer seçimi açabilirsin."
            : has
                ? "Konum ve gösterilen değerler bu oyuna özel kaydediliyor; oyun açılınca kendiliğinden uygulanır."
                : "Kapalı: genel ayarlar kullanılıyor. Açarsan şu anki konum ve değerler bu oyun için kopyalanır.";

        ProfileList.Children.Clear();
        foreach (var key in _s.Profiles.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
            ProfileList.Children.Add(MakeProfileRow(key, key == game));
        ProfileList.Visibility = _s.Profiles.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        _loading = old;
    }

    private UIElement MakeProfileRow(string game, bool active)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(new TextBlock
        {
            Text = active ? game + "  ·  etkin" : game,
            FontSize = 12,
            Foreground = active ? AccentBrush : SubBrush,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        var del = new Button
        {
            Style = (Style)FindResource("BigButton"),
            Content = "Sil",
            Height = 26,
            Width = 54,
            FontSize = 11,
            Background = DeleteBrush
        };
        del.Click += (_, _) =>
        {
            _s.RemoveProfile(game);
            RefreshUiFromSettings();
            Apply();
            UpdateProfileUi();
        };
        Grid.SetColumn(del, 1);
        grid.Children.Add(del);
        return grid;
    }

    private void Profile_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (ProfileSwitch.IsChecked == true) _s.EnableProfileForActiveGame();
        else if (_s.ActiveGame is { } g) _s.RemoveProfile(g);

        RefreshUiFromSettings();   // etkin konum ve değerler değişmiş olabilir
        Apply();
        UpdateProfileUi();
    }
}
