using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using FpsOverlay.Monitors;

namespace FpsOverlay;

/// <summary>
/// Oyunlar sekmesinin ek sayfaları: oturum zaman çizgisi, karşılaştırma, oyun başına ayarlar ve kapak görseli.
/// Sayfalar kodla kurulur; XAML'de yalnızca boş kapsayıcılar vardır.
/// </summary>
public partial class ControlWindow
{
    // ---------- Ortak türler ve renkler ----------
    /// <summary>Karşılaştırmanın bir tarafı: tek oturum ya da bir oyunun tüm oturumlarının toplamı.</summary>
    private sealed record CompareSubject(string Title, string Sub, GameRecord Rec, SessionTimeline? Timeline);

    private sealed record ChartSpec(List<ChartSeries> Series, string Unit, double? Min, double? Max,
                                    bool FloorMin, double? Guide, string GuideText);

    private static readonly Color CpuColor = Color.FromRgb(0x8A, 0xB4, 0xF8);
    private static readonly Color GpuColor = Color.FromRgb(0xFF, 0x6A, 0x3D);
    private static readonly Color ColA = Color.FromRgb(0x8A, 0xB4, 0xF8);
    private static readonly Color ColB = Color.FromRgb(0xFF, 0x6A, 0x3D);

    private static readonly Brush SoftBg = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
    private static readonly Brush HoverBg = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
    private static Brush PickedBg => Accent.Tint30;   // vurgu rengi değişince anında yenilenir

    // Seçim modları ve grafik sekmesi
    private bool _pickSessMode, _pickGameMode;
    private readonly List<SessionSummary> _pickSessions = new();
    private readonly List<string> _pickGames = new();
    private string _chartTab = "fps";

    private void ResetPicks()
    {
        _pickSessMode = _pickGameMode = false;
        _pickSessions.Clear();
        _pickGames.Clear();
    }

    // ---------- Küçük yapı taşları ----------
    private static TextBlock Tb(string text, double size, Brush? fg = null, bool bold = false) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = fg ?? Brushes.White,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal
    };

    private TextBlock HintText(string text, Thickness? margin = null)
    {
        var t = new TextBlock { Text = text, Style = (Style)FindResource("Hint") };
        if (margin is { } m) t.Margin = m;
        return t;
    }

    private TextBlock SectionText(string text) => new() { Text = text, Style = (Style)FindResource("Section") };

    private Border Tile(Thickness? pad = null) => new()
    {
        Style = (Style)FindResource("Tile"),
        Padding = pad ?? new Thickness(16)
    };

    private Button Btn(string text, double width, double height, Brush bg, RoutedEventHandler click, double fontSize = 12)
    {
        var b = new Button
        {
            Style = (Style)FindResource("BigButton"),
            Content = text,
            Width = width,
            Height = height,
            FontSize = fontSize,
            Background = bg
        };
        b.Click += click;
        return b;
    }

    private static string Initial(string name)
    {
        string t = name.Trim();
        return t.Length > 0 ? t.Substring(0, 1).ToUpper(Fmt.Tr) : "?";
    }

    private static string N0(double v) => v.ToString("0", Fmt.Tr);

    private static UIElement LegendItem(string name, Color c)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 4) };
        row.Children.Add(new Border
        {
            Width = 9,
            Height = 9,
            CornerRadius = new CornerRadius(5),
            Background = new SolidColorBrush(c),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 7, 0)
        });
        row.Children.Add(Tb(name, 12, SubBrush));
        return row;
    }

    // ---------- Kapak görseli ----------
    /// <summary>Küçük kapak kutusu (liste kartları için): .exe simgesi, yoksa oyunun baş harfi.</summary>
    private Border CoverTile(string key, string name, double size)
    {
        var box = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size * 0.26),
            Background = new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center
        };

        var icon = GameIcon.Get(GamePath(key));
        if (icon != null)
        {
            var img = new Image { Source = icon, Stretch = Stretch.Uniform, Margin = new Thickness(size * 0.12) };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            box.Child = img;
        }
        else
        {
            box.Child = new TextBlock
            {
                Text = Initial(name),
                FontSize = size * 0.46,
                FontWeight = FontWeights.Bold,
                Foreground = AccentBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }
        return box;
    }

    /// <summary>Oyun sayfasının üst bilgisindeki büyük kapak.</summary>
    private void FillCover(string name, string? path)
    {
        var icon = GameIcon.Get(path);
        GameCoverImage.Source = icon;
        GameCoverImage.Visibility = icon != null ? Visibility.Visible : Visibility.Collapsed;
        GameCoverLetter.Text = Initial(name);
        GameCoverLetter.Visibility = icon == null ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- Rapor kutuları (oyun sayfası ve oturum sayfası ortak) ----------
    /// <summary>Derece, FPS, yük ve sıcaklık kutularını doldurur. <paramref name="r"/> bir oyunun toplamı ya da tek oturum olabilir.</summary>
    private void FillReport(UniformGrid top, UniformGrid load, GameRecord r, string key)
    {
        double cw = _s.CpuWarnFor(key), gw = _s.GpuWarnFor(key);
        double? avg = r.AvgFps(), low1 = r.AvgLow1Fps(), min = r.MinFps;

        // 1. satır: derece ve FPS değerleri
        top.Children.Add(StatTile("Performans derecesi", GradeBody(GameReport.Rate(avg, low1))));
        top.Children.Add(StatTile("Ortalama FPS",
            BigText(avg.HasValue ? FpsText(avg.Value) : "—"),
            min.HasValue ? "en düşük " + FpsText(min.Value) : null));

        string? ratio = avg is > 0 && low1.HasValue
            ? "ortalamanın %" + (low1.Value / avg.Value * 100).ToString("0", Fmt.Tr) + "'i"
            : null;
        top.Children.Add(StatTile("%1 düşük FPS",
            BigText(low1.HasValue ? FpsText(low1.Value) : "—"), ratio));
        top.Children.Add(StatTile("En kötü kare süresi",
            BigText(low1 is > 0 ? (1000.0 / low1.Value).ToString("0.0", Fmt.Tr) + " ms" : "—"),
            "en yavaş %1 kareler", last: true));

        // 2. satır: donanım yükü ve sıcaklık
        double? cl = r.AvgCpuLoad(), gl = r.AvgGpuLoad();
        load.Children.Add(StatTile("CPU yükü",
            BigText(cl.HasValue ? "%" + cl.Value.ToString("0", Fmt.Tr) : "—"),
            extra: cl.HasValue ? LoadBar(cl.Value) : null));
        load.Children.Add(StatTile("GPU yükü",
            BigText(gl.HasValue ? "%" + gl.Value.ToString("0", Fmt.Tr) : "—"),
            extra: gl.HasValue ? LoadBar(gl.Value) : null));

        double? ct = r.MaxCpuTemp, gt = r.MaxGpuTemp;
        bool hot = _s.TempWarnEnabled && ((ct ?? 0) >= cw || (gt ?? 0) >= gw);
        string tempText = ct == null && gt == null
            ? "—"
            : "CPU " + (ct.HasValue ? ct.Value.ToString("0", Fmt.Tr) + "°" : "--")
              + " · GPU " + (gt.HasValue ? gt.Value.ToString("0", Fmt.Tr) + "°" : "--");
        string? warnNote = null;
        if (_s.TempWarnEnabled)
        {
            warnNote = "uyarı eşiği " + cw.ToString("0", Fmt.Tr) + "° / " + gw.ToString("0", Fmt.Tr) + "°";
            if (_s.OptsOf(key) is { } o && (o.CpuTempWarn != null || o.GpuTempWarn != null)) warnNote += " (bu oyuna özel)";
        }
        load.Children.Add(StatTile("En yüksek sıcaklık", BigText(tempText, hot ? ToneBad : null, 16), warnNote));

        load.Children.Add(StatTile("En yüksek GPU gücü",
            BigText(r.MaxGpuPowerW.HasValue ? r.MaxGpuPowerW.Value.ToString("0", Fmt.Tr) + " W" : "—"),
            r.MaxVramGb.HasValue ? "VRAM " + r.MaxVramGb.Value.ToString("0.0", Fmt.Tr) + " GB" : null,
            last: true));
    }

    // ---------- Son oturumlar (oyun sayfası) ----------
    private void BuildRecentRows(List<SessionSummary> mine)
    {
        _pickSessions.RemoveAll(x => !mine.Contains(x));

        GameRecentRows.Children.Clear();
        foreach (var s in mine.Take(10)) GameRecentRows.Children.Add(MakeRecentRow(s));

        GameRecentTile.Visibility = mine.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SessCompareButton.Visibility = mine.Count >= 2 ? Visibility.Visible : Visibility.Collapsed;
        SessCompareButton.Content = _pickSessMode ? "Vazgeç" : "⇄  Karşılaştır";
        SessPickHint.Visibility = _pickSessMode ? Visibility.Visible : Visibility.Collapsed;
        SessPickHint.Text = "Karşılaştırmak için iki oturum seç (" + _pickSessions.Count.ToString(Fmt.Tr) + "/2).";
    }

    private UIElement MakeRecentRow(SessionSummary s)
    {
        bool picked = _pickSessMode && _pickSessions.Contains(s);
        string fps = s.AvgFps is { } a ? "ort. " + a.ToString("0", Fmt.Tr) + " FPS" : "--";

        var inner = MakeSessionRow(s.Start.ToString("dd.MM HH:mm", Fmt.Tr),
                                   SessionFormat.Duration(s.DurationSec) + " · " + fps);
        if (inner is Grid g) g.Margin = new Thickness(0);

        var row = new Border
        {
            Child = inner,
            Padding = new Thickness(8, 7, 8, 7),
            Margin = new Thickness(-8, 0, -8, 2),
            CornerRadius = new CornerRadius(9),
            Cursor = Cursors.Hand,
            Background = picked ? PickedBg : Brushes.Transparent   // Transparent: boşluğa tıklayınca da algılansın
        };
        row.MouseEnter += (_, _) => { if (!picked) row.Background = HoverBg; };
        row.MouseLeave += (_, _) => { if (!picked) row.Background = Brushes.Transparent; };
        row.MouseLeftButtonUp += (_, _) =>
        {
            if (_pickSessMode) PickSession(s);
            else OpenSession(s);
        };
        return row;
    }

    private void OpenSession(SessionSummary s)
    {
        _openSession = s;
        ShowGamesPage();
    }

    private void SessCompare_Click(object sender, RoutedEventArgs e)
    {
        _pickSessMode = !_pickSessMode;
        _pickSessions.Clear();
        if (_openGame is { } key) BuildRecentRows(_sessions.Where(x => x.Game == key).ToList());
    }

    private void PickSession(SessionSummary s)
    {
        if (!_pickSessions.Remove(s)) _pickSessions.Add(s);

        if (_pickSessions.Count == 2)
        {
            var two = _pickSessions.OrderBy(x => x.Start).ToList();   // A: eski, B: yeni
            _pickSessMode = false;
            _pickSessions.Clear();
            OpenCompare(SubjectOf(two[0]), SubjectOf(two[1]));
            return;
        }
        if (_openGame is { } key) BuildRecentRows(_sessions.Where(x => x.Game == key).ToList());
    }

    // ---------- Oyun listesi: iki oyunu karşılaştır ----------
    private void UpdateGamePickUi()
    {
        int withData = _s.Games.Keys.Count(k => GameStore.Get(k) is { Sessions: > 0 });
        GameCompareTile.Visibility = withData >= 2 || _pickGameMode ? Visibility.Visible : Visibility.Collapsed;
        GameCompareButton.Content = _pickGameMode ? "Vazgeç" : "⇄  İki oyunu karşılaştır";
        GamePickHint.Visibility = _pickGameMode ? Visibility.Visible : Visibility.Collapsed;
        GamePickHint.Text = "Ölçümü olan iki oyun seç (" + _pickGames.Count.ToString(Fmt.Tr) + "/2).";
    }

    private void GameCompare_Click(object sender, RoutedEventArgs e)
    {
        _pickGameMode = !_pickGameMode;
        _pickGames.Clear();
        BuildGameList();
    }

    private void PickGame(string key)
    {
        if (GameStore.Get(key) is not { Sessions: > 0 }) return;   // ölçümü olmayan oyun karşılaştırılamaz
        if (!_pickGames.Remove(key)) _pickGames.Add(key);

        if (_pickGames.Count == 2)
        {
            string a = _pickGames[0], b = _pickGames[1];
            ResetPicks();
            OpenCompare(SubjectOfGame(a), SubjectOfGame(b));
            return;
        }
        BuildGameList();
    }

    private CompareSubject SubjectOf(SessionSummary s)
    {
        var rec = new GameRecord();
        rec.Apply(s);   // tek oturumun toplamı = oturumun kendisi
        string name = _s.Games.TryGetValue(s.Game, out var n) ? n : s.Game;
        return new CompareSubject(s.Start.ToString("dd.MM.yyyy HH:mm", Fmt.Tr),
                                  name + " · " + SessionFormat.Duration(s.DurationSec), rec, s.Timeline);
    }

    private CompareSubject SubjectOfGame(string key)
    {
        var rec = GameStore.Get(key) ?? new GameRecord();
        string name = _s.Games.TryGetValue(key, out var n) ? n : key;
        return new CompareSubject(name,
            "Tüm oturumlar · " + rec.Sessions.ToString(Fmt.Tr) + " oturum · " + SessionFormat.Duration(rec.TotalSec),
            rec, null);
    }

    private void OpenCompare(CompareSubject a, CompareSubject b)
    {
        _cmpA = a;
        _cmpB = b;
        ShowGamesPage();
    }

    // ---------- Oturum ayrıntısı ----------
    private void BuildSessionDetail(SessionSummary s)
    {
        var view = SessionDetailView.Children;
        view.Clear();

        string key = s.Game;
        string name = _s.Games.TryGetValue(key, out var gn) ? gn : key;
        var mine = _sessions.Where(x => x.Game == key).ToList();   // en yenisi başta
        int idx = mine.IndexOf(s);
        SessionSummary? older = idx >= 0 && idx + 1 < mine.Count ? mine[idx + 1] : null;
        SessionSummary? newer = idx > 0 ? mine[idx - 1] : null;

        var rec = new GameRecord();
        rec.Apply(s);
        double cw = _s.CpuWarnFor(key), gw = _s.GpuWarnFor(key);

        // Üst bilgi
        var head = Tile(new Thickness(22, 18, 22, 18));
        var hg = new Grid();
        hg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel();
        left.Children.Add(Btn("‹  " + name, 150, 30, SoftBg, (_, _) =>
        {
            _openSession = null;
            ShowGamesPage();
        }));
        var title = Tb(s.Start.ToString("d MMMM yyyy, HH:mm", Fmt.Tr), 26, null, true);
        title.Margin = new Thickness(0, 16, 0, 0);
        left.Children.Add(title);
        var sub = HintText(name + " · " + s.Start.ToString("HH:mm", Fmt.Tr) + " – " + s.End.ToString("HH:mm", Fmt.Tr)
                           + " · " + SessionFormat.Duration(s.DurationSec), new Thickness(1, 4, 0, 0));
        left.Children.Add(sub);
        hg.Children.Add(left);

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
        var bPrev = Btn("‹  Önceki", 90, 36, SoftBg, (_, _) => { if (older != null) { _openSession = older; ShowGamesPage(); } });
        var bNext = Btn("Sonraki  ›", 90, 36, SoftBg, (_, _) => { if (newer != null) { _openSession = newer; ShowGamesPage(); } });
        bNext.Margin = new Thickness(8, 0, 0, 0);
        if (older == null) { bPrev.IsEnabled = false; bPrev.Opacity = 0.4; }
        if (newer == null) { bNext.IsEnabled = false; bNext.Opacity = 0.4; }
        right.Children.Add(bPrev);
        right.Children.Add(bNext);
        if (older != null)
        {
            var bCmp = Btn("⇄  Öncekiyle karşılaştır", 188, 36, AccentBrush,
                           (_, _) => OpenCompare(SubjectOf(older), SubjectOf(s)));
            bCmp.Margin = new Thickness(8, 0, 0, 0);
            right.Children.Add(bCmp);
        }
        Grid.SetColumn(right, 1);
        hg.Children.Add(right);
        head.Child = hg;
        view.Add(head);

        // Rapor
        var reportTitle = Tb("Oturum raporu", 17, null, true);
        reportTitle.Margin = new Thickness(4, 6, 2, 10);
        view.Add(reportTitle);
        var top = new UniformGrid { Columns = 4 };
        var load = new UniformGrid { Columns = 4 };
        FillReport(top, load, rec, key);
        view.Add(top);
        view.Add(load);

        // Zaman çizgisi
        if (s.Timeline is { Count: > 1 } tl)
        {
            string stepText = tl.StepSec < 60
                ? Math.Round(tl.StepSec).ToString("0", Fmt.Tr) + " sn"
                : (tl.StepSec / 60).ToString("0.#", Fmt.Tr) + " dk";
            view.Add(BuildChartTile("ZAMAN ÇİZGİSİ",
                new[] { ("fps", "FPS"), ("temp", "Sıcaklık"), ("load", "Kullanım") },
                tag => SessionChartSpec(tl, tag),
                "Grafiğin üzerine gelince o andaki değerler görünür. Her nokta yaklaşık " + stepText + "lik ortalamadır."));
        }
        else
        {
            var note = Tile(new Thickness(22, 18, 22, 18));
            note.Child = HintText("Bu oturum, zaman çizgisi kaydı eklenmeden önce kaydedilmiş; yalnızca özet değerleri var. Bundan sonra biten oturumlarda çizgi görünür.");
            view.Add(note);
        }

        // Yorumlar
        var insights = GameReport.Build(rec, cw, gw, _s.TempWarnEnabled, _svc.VramTotalGb,
                                        new List<SessionSummary>(), singleSession: true);
        insights.AddRange(TimelineInsights(s));
        if (insights.Count > 0)
        {
            var tile = Tile();
            var sp = new StackPanel();
            sp.Children.Add(SectionText("DEĞERLENDİRME"));
            foreach (var ins in insights) sp.Children.Add(InsightRow(ins));
            sp.Children.Add(HintText("Yorumlar bu oturumun değerlerine bakan basit kurallarla üretilir; kesin teşhis değil, bakılacak yeri gösterir."));
            tile.Child = sp;
            view.Add(tile);
        }
    }

    /// <summary>Zaman çizgisinden çıkan ek yorumlar: FPS'in en çok düştüğü an ve sıcaklık zirvesi.</summary>
    private static List<Insight> TimelineInsights(SessionSummary s)
    {
        var list = new List<Insight>();
        if (s.Timeline is not { Count: >= 10 } t) return list;

        int lowIdx = -1, lowVal = int.MaxValue;
        for (int i = 0; i < t.Fps.Length; i++)
        {
            int v = t.Fps[i];
            if (v >= 0 && v < lowVal)
            {
                lowVal = v;
                lowIdx = i;
            }
        }
        if (lowIdx >= 0 && s.AvgFps is { } avg && lowVal < avg * 0.7)
            list.Add(new Insight(Tone.Info, "FPS en çok burada düştü",
                "Başlangıçtan " + SessionFormat.Duration(lowIdx * t.StepSec) + " sonra ortalama " + lowVal.ToString(Fmt.Tr)
                + " FPS'e indi (oturum ortalaması " + N0(avg) + "). O anda oyunda ne olduğunu hatırlamak nedeni bulmaya yardım eder."));

        // Sıcaklık zirvesi: GPU ve CPU'dan hangisi daha yüksekse onun zamanı
        (string Name, int[] Data)[] temps = { ("GPU", t.GpuTemp), ("CPU", t.CpuTemp) };
        string? bestName = null;
        int bestVal = int.MinValue, bestIdx = -1;
        foreach (var (tn, data) in temps)
            for (int i = 0; i < data.Length; i++)
                if (data[i] > bestVal)
                {
                    bestVal = data[i];
                    bestIdx = i;
                    bestName = tn;
                }
        if (bestName != null && bestVal > 0)
            list.Add(new Insight(Tone.Info, "Sıcaklık zirvesi",
                bestName + " başlangıçtan " + SessionFormat.Duration(bestIdx * t.StepSec) + " sonra " + bestVal.ToString(Fmt.Tr)
                + "°C ile en yüksek değerine çıktı."));

        return list;
    }

    private ChartSpec SessionChartSpec(SessionTimeline t, string tag)
    {
        double step = t.StepSec;

        if (tag == "temp")
        {
            var temps = new List<ChartSeries>();
            if (t.CpuTemp.Length > 0)
                temps.Add(new ChartSeries { Name = "CPU", Values = t.CpuTemp, StepSec = step, Color = CpuColor });
            if (t.GpuTemp.Length > 0)
                temps.Add(new ChartSeries { Name = "GPU", Values = t.GpuTemp, StepSec = step, Color = GpuColor });

            // Uyarı eşiği kılavuz çizgisi (verinin yakınındaysa)
            double? guide = null;
            string guideText = "";
            if (_s.TempWarnEnabled && temps.Count > 0 && _openSession is { } os)
            {
                bool useGpu = t.GpuTemp.Length > 0;
                double thr = useGpu ? _s.GpuWarnFor(os.Game) : _s.CpuWarnFor(os.Game);
                int hi = (useGpu ? t.GpuTemp : t.CpuTemp).Max();
                if (hi >= thr - 25)
                {
                    guide = thr;
                    guideText = (useGpu ? "GPU" : "CPU") + " uyarı eşiği " + N0(thr) + "°";
                }
            }
            return new ChartSpec(temps, "°C", null, null, true, guide, guideText);
        }

        if (tag == "load")
        {
            var loads = new List<ChartSeries>();
            if (t.CpuLoad.Length > 0)
                loads.Add(new ChartSeries { Name = "CPU", Values = t.CpuLoad, StepSec = step, Color = CpuColor });
            if (t.GpuLoad.Length > 0)
                loads.Add(new ChartSeries { Name = "GPU", Values = t.GpuLoad, StepSec = step, Color = GpuColor });
            return new ChartSpec(loads, "%", 0, 100, false, null, "");
        }

        var fps = new List<ChartSeries>
        {
            new ChartSeries { Name = "FPS", Values = t.Fps, StepSec = step, Color = GpuColor, Area = true, Thickness = 2.2 }
        };
        if (t.FpsMin.Length > 0)
            fps.Add(new ChartSeries { Name = "En düşük", Values = t.FpsMin, StepSec = step, Color = Colors.White, Opacity = 0.5, Thickness = 1 });
        int peak = t.Fps.Length > 0 ? t.Fps.Max() : 0;
        return new ChartSpec(fps, " FPS", 0, null, false, peak >= 45 ? 60.0 : (double?)null, "60 FPS");
    }

    /// <summary>Sekmeli çizgi grafik kutusu. Seçili sekme hatırlanır; sekme yoksa ilki açılır.</summary>
    private Border BuildChartTile(string title, (string Tag, string Label)[] tabs, Func<string, ChartSpec> spec, string note)
    {
        var chart = new TimelineChart { Height = 210, Margin = new Thickness(0, 12, 0, 0) };
        var legend = new WrapPanel { Margin = new Thickness(2, 10, 0, 0) };

        void Show(string which)
        {
            var sp = spec(which);
            chart.SetData(sp.Series, sp.Unit, sp.Min, sp.Max, sp.FloorMin, sp.Guide, sp.GuideText);
            legend.Children.Clear();
            foreach (var cs in sp.Series.Where(x => x.InTooltip && x.Values.Length > 0))
                legend.Children.Add(LegendItem(cs.Name, cs.Color));
        }

        string cur = tabs.Any(x => x.Tag == _chartTab) ? _chartTab : tabs[0].Tag;
        var seg = new UniformGrid { Columns = tabs.Length };
        string group = "charttab-" + Guid.NewGuid().ToString("N");   // her grafiğin sekmeleri kendi grubunda
        foreach (var (tabTag, tabLabel) in tabs)
        {
            var rb = new RadioButton
            {
                GroupName = group,
                Style = (Style)FindResource("SegStyle"),
                Content = tabLabel,
                Tag = tabTag,
                IsChecked = tabTag == cur
            };
            rb.Checked += (_, _) =>
            {
                _chartTab = tabTag;
                Show(tabTag);
            };
            seg.Children.Add(rb);
        }
        Show(cur);

        var tile = Tile(new Thickness(20, 16, 20, 14));
        var sp2 = new StackPanel();
        sp2.Children.Add(SectionText(title));
        sp2.Children.Add(seg);
        sp2.Children.Add(chart);
        sp2.Children.Add(legend);
        sp2.Children.Add(HintText(note, new Thickness(0, 2, 0, 0)));
        tile.Child = sp2;
        return tile;
    }

    // ---------- Karşılaştırma ----------
    private UIElement CompareChip(string letter, CompareSubject s, Color c, Thickness margin)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        grid.Children.Add(new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(c),
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = letter,
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x14, 0x16, 0x1A)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        });

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var t1 = Tb(s.Title, 14, null, true);
        t1.TextTrimming = TextTrimming.CharacterEllipsis;
        var t2 = Tb(s.Sub, 11, SubBrush);
        t2.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(t1);
        text.Children.Add(t2);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        return new Border
        {
            Child = grid,
            Padding = new Thickness(14, 10, 14, 10),
            Margin = margin,
            CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, c.R, c.G, c.B)),
            BorderThickness = new Thickness(1)
        };
    }

    private void BuildCompare()
    {
        var view = CompareView.Children;
        view.Clear();
        var a = _cmpA!;
        var b = _cmpB!;
        var ra = a.Rec;
        var rb = b.Rec;

        // Üst bilgi
        var head = Tile(new Thickness(22, 18, 22, 18));
        var hp = new StackPanel();
        hp.Children.Add(Btn("‹  Geri", 104, 30, SoftBg, (_, _) =>
        {
            _cmpA = _cmpB = null;
            ShowGamesPage();
        }));
        var title = Tb("Karşılaştırma", 26, null, true);
        title.Margin = new Thickness(0, 16, 0, 14);
        hp.Children.Add(title);
        var chips = new UniformGrid { Columns = 2 };
        chips.Children.Add(CompareChip("A", a, ColA, new Thickness(0, 0, 10, 0)));
        chips.Children.Add(CompareChip("B", b, ColB, new Thickness(0)));
        hp.Children.Add(chips);
        head.Child = hp;
        view.Add(head);

        // Değer tablosu
        var table = new Grid();
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });

        void Put(UIElement el, int row, int col)
        {
            if (el is FrameworkElement fe) fe.Margin = new Thickness(fe.Margin.Left, 6, fe.Margin.Right, 6);   // yatay boşluk korunur
            Grid.SetRow(el, row);
            Grid.SetColumn(el, col);
            table.Children.Add(el);
        }

        void AddRow(string label, string va, string vb, string diff, Brush diffBrush, Brush? vaBrush = null)
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            int r = table.RowDefinitions.Count - 1;
            Put(Tb(label, 12, SubBrush), r, 0);
            var ta = Tb(va, 13, vaBrush, true);
            ta.TextAlignment = TextAlignment.Right;
            ta.Margin = new Thickness(0, 0, 8, 0);
            Put(ta, r, 1);
            var tb = Tb(vb, 13, vaBrush, true);
            tb.TextAlignment = TextAlignment.Right;
            tb.Margin = new Thickness(0, 0, 8, 0);
            Put(tb, r, 2);
            var td = Tb(diff, 12, diffBrush, true);
            td.TextAlignment = TextAlignment.Right;
            Put(td, r, 3);
        }

        void Metric(string label, double? va, double? vb, Func<double, string> f, bool? higherBetter, string unit = "")
        {
            string sa = va.HasValue ? f(va.Value) + unit : "—";
            string sb = vb.HasValue ? f(vb.Value) + unit : "—";
            string diff = "—";
            Brush br = SubBrush;
            if (va is { } x && vb is { } y)
            {
                double d = y - x;
                double tol = Math.Max(Math.Abs(x) * 0.02, 0.05);
                if (Math.Abs(d) <= tol)
                {
                    diff = "≈ aynı";
                }
                else
                {
                    string sign = d > 0 ? "+" : "−";
                    string pct = Math.Abs(x) > 0.0001
                        ? "  (" + sign + Math.Abs(d / x * 100).ToString("0", Fmt.Tr) + "%)"
                        : "";
                    diff = sign + f(Math.Abs(d)) + unit + pct;
                    if (higherBetter is { } hb) br = (d > 0) == hb ? GreenBrush : ToneBad;
                }
            }
            AddRow(label, sa, sb, diff, br);
        }

        // Başlık satırı
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var hA = Tb("A", 12, new SolidColorBrush(ColA), true);
        hA.TextAlignment = TextAlignment.Right;
        hA.Margin = new Thickness(0, 0, 8, 4);
        Grid.SetColumn(hA, 1);
        table.Children.Add(hA);
        var hB = Tb("B", 12, new SolidColorBrush(ColB), true);
        hB.TextAlignment = TextAlignment.Right;
        hB.Margin = new Thickness(0, 0, 8, 4);
        Grid.SetColumn(hB, 2);
        table.Children.Add(hB);
        var hD = Tb("Fark (B − A)", 12, SubBrush, true);
        hD.TextAlignment = TextAlignment.Right;
        hD.Margin = new Thickness(0, 0, 0, 4);
        Grid.SetColumn(hD, 3);
        table.Children.Add(hD);

        AddRow("Performans derecesi", GameReport.Rate(ra.AvgFps(), ra.AvgLow1Fps()).Text,
               GameReport.Rate(rb.AvgFps(), rb.AvgLow1Fps()).Text, "", SubBrush);
        Metric("Ortalama FPS", ra.AvgFps(), rb.AvgFps(), FpsText, true);
        Metric("%1 düşük FPS", ra.AvgLow1Fps(), rb.AvgLow1Fps(), FpsText, true);
        Metric("En düşük FPS", ra.MinFps, rb.MinFps, FpsText, true);
        Metric("CPU yükü", ra.AvgCpuLoad(), rb.AvgCpuLoad(), N0, null, "%");
        Metric("GPU yükü", ra.AvgGpuLoad(), rb.AvgGpuLoad(), N0, null, "%");
        Metric("En yüksek CPU sıcaklığı", ra.MaxCpuTemp, rb.MaxCpuTemp, N0, false, "°C");
        Metric("En yüksek GPU sıcaklığı", ra.MaxGpuTemp, rb.MaxGpuTemp, N0, false, "°C");
        Metric("En yüksek GPU gücü", ra.MaxGpuPowerW, rb.MaxGpuPowerW, N0, null, " W");
        Metric("En yüksek VRAM", ra.MaxVramGb, rb.MaxVramGb, d => d.ToString("0.0", Fmt.Tr), null, " GB");
        AddRow("Süre", SessionFormat.Duration(ra.TotalSec), SessionFormat.Duration(rb.TotalSec), "", SubBrush);

        var tableTile = Tile(new Thickness(20, 16, 20, 12));
        var tp = new StackPanel();
        tp.Children.Add(SectionText("DEĞERLER"));
        tp.Children.Add(table);
        tp.Children.Add(HintText("Yeşil: B daha iyi, kırmızı: B daha kötü. Yük, güç ve VRAM iyi/kötü diye işaretlenmez; yalnızca farkı gösterilir.",
                                 new Thickness(0, 6, 0, 0)));
        tableTile.Child = tp;
        view.Add(tableTile);

        // Zaman çizgisi: iki taraf da oturumsa
        if (a.Timeline is { Count: > 1 } && b.Timeline is { Count: > 1 })
        {
            view.Add(BuildChartTile("ZAMAN ÇİZGİSİ",
                new[] { ("fps", "FPS"), ("gputemp", "GPU sıc."), ("cputemp", "CPU sıc."), ("gpuload", "GPU kul."), ("cpuload", "CPU kul.") },
                tag => CompareChartSpec(a, b, tag),
                "İki oturum başlangıçtan itibaren aynı zaman ekseninde çizilir. Grafiğin üzerine gelince o andaki değerler görünür."));
        }
        else
        {
            var note = Tile(new Thickness(22, 16, 22, 16));
            note.Child = HintText(a.Timeline == null && b.Timeline == null
                ? "Oyunlar toplam değerlerine göre karşılaştırıldı. Zaman çizgisi grafiği iki oturum karşılaştırılırken görünür."
                : "Zaman çizgisi grafiği için iki oturumun da çizgi kaydı olmalı; eski oturumlarda yok.");
            view.Add(note);
        }

        // Özet
        var sum = CompareSummary(ra, rb);
        var sumTile = Tile();
        var sp = new StackPanel();
        sp.Children.Add(SectionText("ÖZET"));
        foreach (var ins in sum) sp.Children.Add(InsightRow(ins));
        sumTile.Child = sp;
        view.Add(sumTile);
    }

    private ChartSpec CompareChartSpec(CompareSubject a, CompareSubject b, string tag)
    {
        Func<SessionTimeline, int[]> pick;
        string unit;
        double? min = null, max = null;
        bool floor = false;

        switch (tag)
        {
            case "gputemp": pick = t => t.GpuTemp; unit = "°C"; floor = true; break;
            case "cputemp": pick = t => t.CpuTemp; unit = "°C"; floor = true; break;
            case "gpuload": pick = t => t.GpuLoad; unit = "%"; min = 0; max = 100; break;
            case "cpuload": pick = t => t.CpuLoad; unit = "%"; min = 0; max = 100; break;
            default: pick = t => t.Fps; unit = " FPS"; min = 0; break;
        }

        var list = new List<ChartSeries>();
        if (a.Timeline != null)
            list.Add(new ChartSeries { Name = "A · " + a.Title, Values = pick(a.Timeline), StepSec = a.Timeline.StepSec, Color = ColA, Thickness = 2, Opacity = 0.95 });
        if (b.Timeline != null)
            list.Add(new ChartSeries { Name = "B · " + b.Title, Values = pick(b.Timeline), StepSec = b.Timeline.StepSec, Color = ColB, Thickness = 2.2, Area = tag == "fps" });

        double? guide = null;
        string guideText = "";
        if (tag == "fps" && list.Any(x => x.Values.Length > 0 && x.Values.Max() >= 45))
        {
            guide = 60;
            guideText = "60 FPS";
        }
        return new ChartSpec(list, unit, min, max, floor, guide, guideText);
    }

    /// <summary>İki tarafın farkını kısa cümlelerle özetler; B'nin A'ya göre durumu esas alınır.</summary>
    private static List<Insight> CompareSummary(GameRecord ra, GameRecord rb)
    {
        var list = new List<Insight>();

        if (ra.AvgFps() is { } fa && rb.AvgFps() is { } fb && fa > 0)
        {
            double pct = (fb / fa - 1) * 100;
            if (Math.Abs(pct) < 3)
                list.Add(new Insight(Tone.Info, "Ortalama FPS aynı",
                    "A " + FpsText(fa) + ", B " + FpsText(fb) + ": fark %3'ten az."));
            else
                list.Add(new Insight(pct > 0 ? Tone.Good : Tone.Warn,
                    pct > 0 ? "B daha akıcı" : "A daha akıcı",
                    "Ortalama FPS " + FpsText(fa) + " → " + FpsText(fb) + " (%" + Math.Abs(pct).ToString("0", Fmt.Tr)
                    + (pct > 0 ? " artış)." : " düşüş).")));
        }

        if (ra.AvgLow1Fps() is { } la && rb.AvgLow1Fps() is { } lb && la > 0)
        {
            double pct = (lb / la - 1) * 100;
            if (Math.Abs(pct) >= 5)
                list.Add(new Insight(pct > 0 ? Tone.Good : Tone.Warn,
                    pct > 0 ? "B'de takılma daha az" : "B'de takılma daha fazla",
                    "%1 düşük FPS " + FpsText(la) + " → " + FpsText(lb) + ". Bu değer ne kadar yüksekse kare süreleri o kadar tutarlıdır."));
        }

        (double? A, double? B, string Name)[] temps =
        {
            (ra.MaxGpuTemp, rb.MaxGpuTemp, "GPU"),
            (ra.MaxCpuTemp, rb.MaxCpuTemp, "CPU")
        };
        foreach (var (ta, tb, name) in temps)
        {
            if (ta is not { } x || tb is not { } y) continue;
            double d = y - x;
            if (Math.Abs(d) < 3) continue;
            list.Add(new Insight(d > 0 ? Tone.Warn : Tone.Good,
                d > 0 ? "B'de " + name + " daha sıcak" : "B'de " + name + " daha serin",
                name + " en yüksek sıcaklık " + N0(x) + "° → " + N0(y) + "° (" + (d > 0 ? "+" : "−") + N0(Math.Abs(d)) + "°C)."));
        }

        if (ra.AvgGpuLoad() is { } ga && rb.AvgGpuLoad() is { } gb && Math.Abs(gb - ga) >= 8)
            list.Add(new Insight(Tone.Info, "GPU yükü değişmiş",
                "GPU yükü %" + N0(ga) + " → %" + N0(gb) + ". Çözünürlük, kalite ayarı ya da oyunun sahnesi farklı olabilir."));

        if (list.Count == 0)
            list.Add(new Insight(Tone.Info, "Belirgin fark yok", "İki tarafın değerleri birbirine çok yakın."));
        return list;
    }

    // ---------- Oyun başına izleme ayarları ----------
    private static void SetSlider(Slider s, double v)
    {
        if (Math.Abs(s.Value - v) > 0.01) s.Value = v;
    }

    private void UpdateGameOptsUi(string key)
    {
        var o = _s.OptsOf(key);
        bool ignored = o?.Ignore == true;
        bool custom = o?.CpuTempWarn != null || o?.GpuTempWarn != null;
        double cw = _s.CpuWarnFor(key), gw = _s.GpuWarnFor(key);

        bool old = _loading;
        _loading = true;
        GameIgnoreSwitch.IsChecked = ignored;
        GameWarnSwitch.IsChecked = custom;
        SetSlider(GameCpuWarnSlider, cw);
        SetSlider(GameGpuWarnSlider, gw);
        _loading = old;

        GameWarnPanel.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
        GameCpuWarnValue.Text = N0(cw) + " °C";
        GameGpuWarnValue.Text = N0(gw) + " °C";

        GameIgnoreNote.Text = ignored
            ? "Bu oyun izlenmiyor: ölçüm, oturum ve istatistik kaydedilmez. Daha önce kaydedilenler silinmez."
            : "Açıkken bu oyunun FPS ölçümü, oturumu ve istatistiği kaydedilmez. Oyun listede kalır.";

        GameWarnNote.Text = !_s.TempWarnEnabled
            ? "Genel sıcaklık uyarısı kapalı; açılana kadar eşikler uygulanmaz."
            : custom
                ? "Bu oyun çalışırken kartlar ve gösterge bu eşiklerle kırmızıya döner."
                : "Kapalı: genel eşikler kullanılıyor (" + N0(_s.CpuTempWarn) + "° / " + N0(_s.GpuTempWarn) + "°).";
    }

    private void GameOpt_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || _openGame is not { } key) return;

        var o = _s.OptsFor(key);
        o.Ignore = GameIgnoreSwitch.IsChecked == true;
        if (GameWarnSwitch.IsChecked == true)
        {
            o.CpuTempWarn ??= _s.CpuTempWarn;   // açılırken genel eşikten başla
            o.GpuTempWarn ??= _s.GpuTempWarn;
        }
        else
        {
            o.CpuTempWarn = null;
            o.GpuTempWarn = null;
        }
        AfterGameOptChange(key);
    }

    private void GameCpuWarn_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading || _openGame is not { } key) return;
        _s.OptsFor(key).CpuTempWarn = e.NewValue;
        AfterGameOptChange(key);
    }

    private void GameGpuWarn_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading || _openGame is not { } key) return;
        _s.OptsFor(key).GpuTempWarn = e.NewValue;
        AfterGameOptChange(key);
    }

    private void AfterGameOptChange(string key)
    {
        _s.CleanOpts(key);
        _s.Save();
        BuildGameDetail(key);   // rapor ve yorumlar yeni eşiğe göre yenilenir
        OnUpdated();            // oyun çalışıyorsa kartlar yeni eşiği hemen uygular
        Apply();
    }
}
