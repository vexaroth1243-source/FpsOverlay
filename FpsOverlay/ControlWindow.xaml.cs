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

public partial class ControlWindow : Window
{
    private static readonly SolidColorBrush GreenBrush = new(Color.FromRgb(0x36, 0xB6, 0x4F));
    private static readonly SolidColorBrush RedBrush = new(Color.FromRgb(0xE5, 0x48, 0x3E));
    private static SolidColorBrush AccentBrush => Accent.Brush;   // vurgu rengi değişince anında yenilenir
    private static readonly SolidColorBrush GrayBrush = new(Color.FromRgb(0x6E, 0x76, 0x81));
    private static readonly SolidColorBrush SubBrush = new(Color.FromRgb(0x9A, 0xA0, 0xA6));

    private readonly Settings _s = Settings.Load();
    private readonly SamplingService _svc;
    private readonly Dictionary<string, MetricCard> _cards = new();
    private TextBlock? _fpsSub, _ramSub;
    private OverlayWindow? _overlay;
    private bool _loading = true;
    private int _revealIndex;

    public ControlWindow()
    {
        InitializeComponent();

        // Küçük ya da yüksek ölçekli ekranda pencere çalışma alanından büyük olmasın
        var work = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, work.Width);
        MinHeight = Math.Min(MinHeight, work.Height);
        Width = Math.Min(Width, work.Width);
        Height = Math.Min(Height, work.Height);
        _svc = new SamplingService(_s);

        _fpsSub = AddGroup(LeftCol, Metrics.GFps, "FPS", "Çalışan oyun bekleniyor");
        var cpuSub = AddGroup(MidCol, Metrics.GCpu, "CPU", _svc.CpuName);
        _ = cpuSub;
        AddGroup(LeftCol, Metrics.GGpu, "GPU", _svc.GpuName);
        _ramSub = AddGroup(MidCol, Metrics.GRam, "Sistem belleği", "");

        foreach (var (key, card) in _cards) card.SetOverlayOn(_s.IsOn(key));

        FpsSlider.Value = _s.FpsIntervalSec;
        HwSlider.Value = _s.HwIntervalSec;
        OpacitySlider.Value = _s.Opacity;
        ScaleSlider.Value = _s.Scale;
        TempWarnSwitch.IsChecked = _s.TempWarnEnabled;
        CpuWarnSlider.Value = _s.CpuTempWarn;
        GpuWarnSlider.Value = _s.GpuTempWarn;
        ClickThroughSwitch.IsChecked = _s.ClickThrough;
        LayoutVertical.IsChecked = _s.OverlayLayout != "strip";
        LayoutStrip.IsChecked = _s.OverlayLayout == "strip";
        GraphSwitch.IsChecked = _s.OverlayGraph;
        UpdateLabels();
        SelectPositionRadio();
        RefreshGroupSwitches();
        UpdateLogUi();
        UpdateRunningUi();

        BuildAccentRow();
        LoadSettingsUi();
        InitHotkey();
        _svc.GameChanged += OnGameChanged;
        _svc.SessionEnded += OnSessionEnded;
        UpdateProfileUi();
        ShowSession();
        AboutVersion.Text = "Sürüm " + (typeof(App).Assembly.GetName().Version?.ToString(3) ?? "1.0.0");
        Topmost = _s.AlwaysOnTop;

        _svc.Updated += OnUpdated;
        OnUpdated();
        _loading = false;

        // Sistem tepsisi simgesi (sağ alttaki gizli simgeler okunda görünür)
        try { _tray = new TrayService(this); }
        catch (Exception exc) { App.LogError("Sistem tepsisi kurulamadı", exc); _tray = null; }   // tepsi kurulamazsa normal pencere gibi çalış

        // Windows kapanırken/oturum kapanırken "tepsiye in" davranışı engel olmasın
        Application.Current.SessionEnding += (_, _) => _exiting = true;

        // Windows ile başlarken ("--tray") pencere açılmadan tepside başla
        bool startHidden = App.StartHidden && _tray != null;
        if (startHidden)
        {
            ShowInTaskbar = false;
            WindowState = WindowState.Minimized;
        }

        Loaded += (_, _) =>
        {
            if (startHidden)
            {
                Hide();
                ShowInTaskbar = true;
                WindowState = WindowState.Normal;
            }
            if (_s.AutoStartOverlay && _overlay == null) StartOverlay();
        };
    }

    // --- Genel ayarlar ---
    private async void RefreshStartupState()
    {
        bool on = await Task.Run(StartupTask.IsEnabled);
        bool old = _loading;
        _loading = true;
        StartupSwitch.IsChecked = on;
        _loading = old;
    }

    private async void Startup_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool on = StartupSwitch.IsChecked == true;

        StartupSwitch.IsEnabled = false;
        string error = "";
        bool ok = await Task.Run(() => StartupTask.SetEnabled(on, out error));
        StartupSwitch.IsEnabled = true;

        if (ok)
        {
            StartupNote.Text = on ? "Açıldı: oturum açınca onay istemeden otomatik başlar."
                                  : "Kapatıldı: oturum açınca başlamaz.";
        }
        else
        {
            bool old = _loading;
            _loading = true;
            StartupSwitch.IsChecked = !on;   // başarısızsa eski haline döndür
            _loading = old;
            StartupNote.Text = "Değiştirilemedi: " + error;
        }
    }

    private void AutoOverlay_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _s.AutoStartOverlay = AutoOverlaySwitch.IsChecked == true;
        _s.Save();
    }

    private void Topmost_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _s.AlwaysOnTop = TopmostSwitch.IsChecked == true;
        Topmost = _s.AlwaysOnTop;
        _s.Save();
    }

    private void CloseToTray_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _s.CloseToTray = CloseToTraySwitch.IsChecked == true;
        _s.Save();
    }

    // --- Kısayol tuşu (göstergeyi aç / kapat) ---
    private HotkeyService? _hotkey;
    private bool _capturingHotkey;

    private void InitHotkey()
    {
        try
        {
            _hotkey = new HotkeyService();
            _hotkey.Pressed += () => ToggleOverlay();
            if (!_hotkey.Register(_s.ToggleHotkey, out var err)) HotkeyNote.Text = err;
        }
        catch
        {
            _hotkey = null;
            HotkeyNote.Text = "Kısayol servisi başlatılamadı.";
        }
        UpdateHotkeyUi();
    }

    private void UpdateHotkeyUi()
    {
        HotkeyButton.Content = _capturingHotkey ? "Tuşlara bas…"
            : string.IsNullOrEmpty(_s.ToggleHotkey) ? "Atanmadı"
            : _s.ToggleHotkey;
    }

    /// <summary>Ayarlar sıfırlanınca / dışarıdan değişince kayıtlı kısayolu yeniden uygular.</summary>
    private void ReapplyHotkey()
    {
        _capturingHotkey = false;
        if (_hotkey != null && !_hotkey.Register(_s.ToggleHotkey, out var err)) HotkeyNote.Text = err;
        UpdateHotkeyUi();
    }

    private void HotkeyButton_Click(object sender, RoutedEventArgs e)
    {
        if (_hotkey == null || _capturingHotkey) return;
        _capturingHotkey = true;
        _hotkey.Unregister();   // mevcut kısayol yeni tuşun yakalanmasını engellemesin
        HotkeyNote.Text = "Ctrl, Alt veya Shift ile birlikte bir tuşa bas. İptal için Esc.";
        UpdateHotkeyUi();
    }

    private void HotkeyButton_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_capturingHotkey) EndHotkeyCapture(null, "İptal edildi.");
    }

    private void HotkeyClear_Click(object sender, RoutedEventArgs e)
    {
        _capturingHotkey = false;
        _s.ToggleHotkey = "";
        _hotkey?.Register("", out _);
        _s.Save();
        HotkeyNote.Text = "Kısayol kapatıldı.";
        UpdateHotkeyUi();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Ctrl+K: komut paleti (kısayol yakalanırken açılmaz)
        if (!_capturingHotkey && e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            ShowPalette();
            return;
        }

        if (!_capturingHotkey) return;
        e.Handled = true;

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin
            or Key.None or Key.ImeProcessed or Key.DeadCharProcessed)
            return;   // yalnızca değiştirici basılı: asıl tuşu bekle

        if (key == Key.Escape)
        {
            EndHotkeyCapture(null, "İptal edildi.");
            return;
        }

        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.None)
        {
            HotkeyNote.Text = "Tek başına tuş olmaz: Ctrl, Alt veya Shift ile birlikte bas.";
            return;
        }

        EndHotkeyCapture(HotkeyService.Format(mods, key), "");
    }

    /// <summary>Yakalamayı bitirir. newText null ise (iptal) eski kısayol geri yüklenir.</summary>
    private void EndHotkeyCapture(string? newText, string cancelNote)
    {
        _capturingHotkey = false;
        if (_hotkey == null) { UpdateHotkeyUi(); return; }

        if (newText == null)
        {
            HotkeyNote.Text = _hotkey.Register(_s.ToggleHotkey, out var restoreErr) ? cancelNote : restoreErr;
        }
        else if (_hotkey.Register(newText, out var err))
        {
            _s.ToggleHotkey = newText;
            _s.Save();
            HotkeyNote.Text = "Atandı. Oyundayken bu tuşlar göstergeyi açıp kapatır.";
        }
        else
        {
            HotkeyNote.Text = err;
            _hotkey.Register(_s.ToggleHotkey, out _);   // yeni olmadı: eskisine dön
        }
        UpdateHotkeyUi();
    }

    // --- Kartlar ---
    private TextBlock AddGroup(Panel parent, string group, string title, string subtitle)
    {
        var sub = new TextBlock
        {
            Text = subtitle,
            Foreground = SubBrush,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0)
        };
        var titleText = new TextBlock
        {
            Text = title,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        var accent = Metrics.InGroup(group).First().Accent;
        var dot = new System.Windows.Shapes.Ellipse
        {
            Width = 9,
            Height = 9,
            Fill = new SolidColorBrush(accent),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(dot);
        row.Children.Add(titleText);
        row.Children.Add(sub);

        var head = new Border
        {
            Background = (Brush)FindResource("TileBrush"),
            BorderBrush = (Brush)FindResource("TileBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Height = 46,
            Padding = new Thickness(16, 0, 16, 0),
            Margin = new Thickness(0, 0, 0, 8),
            Child = row
        };

        var box = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        box.Children.Add(head);

        foreach (var def in Metrics.InGroup(group))
        {
            var card = new MetricCard(def);
            card.OverlayToggled += Card_OverlayToggled;
            _cards[def.Key] = card;
            box.Children.Add(card);
        }
        parent.Children.Add(box);
        Reveal(box, 60 * _revealIndex++);   // kartlar sırayla yumuşakça belirir
        return sub;
    }

    private void OnUpdated()
    {
        if (!IsVisible && !_loading) return;   // tepsideyken arayüzü boşuna güncelleme

        foreach (var (key, card) in _cards)
            card.SetData(_svc.Get(key), _svc.History(key), _svc.MaxFor(card.Def), _s.WarnFor(key));

        if (_ramSub != null && _svc.RamTotalGb is { } total)
            _ramSub.Text = total.ToString("0.#", Fmt.Tr) + " GB";

        if (_fpsSub != null)
        {
            _fpsSub.Text = !_svc.FpsAvailable ? "FPS ölçümü kullanılamıyor"
                         : _svc.FpsProcess is { } p ? "Ölçülen oyun: " + p
                         : "Çalışan oyun bekleniyor";
        }
        UpdateRunningUi();
    }

    private void Card_OverlayToggled(string key)
    {
        _s.SetOn(key, !_s.IsOn(key));
        _cards[key].SetOverlayOn(_s.IsOn(key));
        RefreshGroupSwitches();
        Apply();
    }

    // --- Sekmeler ---
    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        PlayNavTrail(sender as RadioButton);
        UIElement panel;
        string title;
        if (TabSettings.IsChecked == true)
        {
            panel = SettingsPanel;
            title = "Ayarlar";
            RefreshStartupState();
        }
        else if (TabGames.IsChecked == true)
        {
            panel = GamesPanel;
            title = "Oyunlar";
            RefreshGamesUi();
        }
        else if (TabOverlay.IsChecked == true)
        {
            panel = OverlayPanel;
            title = "Katman ayarları";
        }
        else
        {
            panel = MonitorPanel;
            title = "İzleme ayarları";
        }

        MonitorPanel.Visibility = panel == MonitorPanel ? Visibility.Visible : Visibility.Collapsed;
        OverlayPanel.Visibility = panel == OverlayPanel ? Visibility.Visible : Visibility.Collapsed;
        GamesPanel.Visibility = panel == GamesPanel ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = panel == SettingsPanel ? Visibility.Visible : Visibility.Collapsed;
        PanelTitle.Text = title;
        UpdatePageLayout();   // oyun sayfası açıksa geniş düzen, değilse normal

        // Başlık hemen, kartlar arkasından sırayla kayarak girer
        Reveal(PanelTitle, 0, 260, 8);
        if (panel == GamesPanel) RevealGamesView();
        else RevealChildren((Panel)panel, startMs: 50, stepMs: 60);
    }

    /// <summary>Paneldeki görünür kartları sırayla (kademeli gecikmeyle) kayarak gösterir.</summary>
    private static void RevealChildren(Panel panel, int startMs, int stepMs)
    {
        int i = 0;
        foreach (UIElement child in panel.Children)
        {
            if (child.Visibility != Visibility.Visible) continue;
            Reveal(child, startMs + stepMs * Math.Min(i++, 8), 380, 14);   // uzun listede bekleme çok uzamasın
        }
    }

    /// <summary>Öğeyi hafifçe aşağıdan yukarı kayarak ve belirginleşerek gösterir.</summary>
    private static void Reveal(UIElement el, int delayMs, int durationMs = 420, double dy = 16)
    {
        // Önceki animasyonu temizle; gecikme süresince öğe görünmez kalsın (yanıp sönmeyi önler)
        el.BeginAnimation(UIElement.OpacityProperty, null);
        el.Opacity = 0;

        var shift = new TranslateTransform(0, dy);
        el.RenderTransform = shift;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var begin = TimeSpan.FromMilliseconds(delayMs);
        var dur = TimeSpan.FromMilliseconds(durationMs);

        var fade = new DoubleAnimation(0, 1, dur) { BeginTime = begin, EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            // Aynı öğede yeni bir geçiş başlamışsa ona dokunma
            if (!ReferenceEquals(el.RenderTransform, shift)) return;
            el.BeginAnimation(UIElement.OpacityProperty, null);
            el.Opacity = 1;
            el.RenderTransform = Transform.Identity;
        };

        el.BeginAnimation(UIElement.OpacityProperty, fade);
        shift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(dy, 0, dur) { BeginTime = begin, EasingFunction = ease });
    }

    // --- Günlük kaydı ---
    private void Log_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_svc.Logging)
            {
                _svc.StopLogging();
                LogNote.Text = "Kayıt durduruldu. Dosya: " + _svc.LogPath;
            }
            else
            {
                LogNote.Text = "Kaydediliyor: " + _svc.StartLogging();
            }
        }
        catch (Exception ex)
        {
            LogNote.Text = "Kayıt başlatılamadı: " + ex.Message;
        }
        UpdateLogUi();
    }

    private void UpdateLogUi()
    {
        LogButton.Content = _svc.Logging ? "Kaydı durdur" : "Günlük kaydını başlat";
        LogButton.Background = _svc.Logging ? RedBrush : AccentBrush;
    }

    // --- Örnekleme aralıkları ---
    private void FpsInterval_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _s.FpsIntervalSec = e.NewValue;
        UpdateLabels();
        _svc.ApplyIntervals();
        _s.Save();
    }

    private void HwInterval_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _s.HwIntervalSec = e.NewValue;
        UpdateLabels();
        _svc.ApplyIntervals();
        _s.Save();
    }

    // --- Sıcaklık uyarısı ---
    private void TempWarn_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _s.TempWarnEnabled = TempWarnSwitch.IsChecked == true;
        UpdateLabels();
        OnUpdated();   // kartlar yeni eşiği hemen uygulasın
        Apply();
    }

    private void CpuWarn_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _s.CpuTempWarn = e.NewValue;
        UpdateLabels();
        OnUpdated();
        Apply();
    }

    private void GpuWarn_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _s.GpuTempWarn = e.NewValue;
        UpdateLabels();
        OnUpdated();
        Apply();
    }

    // --- Grup anahtarları ---
    private IEnumerable<CheckBox> GroupSwitches() => new[] { GrpFps, GrpCpu, GrpGpu, GrpRam };

    private void RefreshGroupSwitches()
    {
        bool old = _loading;
        _loading = true;
        foreach (var cb in GroupSwitches())
            cb.IsChecked = Metrics.InGroup((string)cb.Tag).Any(m => _s.IsOn(m.Key));
        _loading = old;
    }

    private void Group_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var cb = (CheckBox)sender;
        bool on = cb.IsChecked == true;
        foreach (var def in Metrics.InGroup((string)cb.Tag))
        {
            _s.SetOn(def.Key, on);
            _cards[def.Key].SetOverlayOn(on);
        }
        Apply();
    }

    // --- Sensör raporu ---
    private void Report_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ReportNote.Text = "Masaüstüne kaydedildi: " + _svc.SaveSensorReport();
        }
        catch (Exception ex)
        {
            ReportNote.Text = "Rapor kaydedilemedi: " + ex.Message;
        }
    }

    // --- Komut paleti (Ctrl+K) ---
    private CommandPalette? _palette;

    public void ShowPalette()
    {
        if (_palette != null) return;   // zaten açık
        if (!IsVisible) ShowMainWindow();

        var items = new List<CommandPalette.Item>
        {
            new(_overlay != null ? "Göstergeyi durdur" : "Göstergeyi başlat", "Gösterge", ToggleOverlay),
            new("İzleme sekmesi", "Sekme", () => TabMonitor.IsChecked = true),
            new("Katman sekmesi", "Sekme", () => TabOverlay.IsChecked = true),
            new("Oyunlar sekmesi", "Sekme", () => TabGames.IsChecked = true),
            new("Ayarlar sekmesi", "Sekme", () => TabSettings.IsChecked = true),
            new("Hazır görünüm: Minimal", "Gösterge · yalnızca FPS", () => ApplyPreset("minimal")),
            new("Hazır görünüm: Standart", "Gösterge · FPS, CPU, GPU, RAM", () => ApplyPreset("standard")),
            new("Hazır görünüm: Detaylı", "Gösterge · hepsi + grafik", () => ApplyPreset("detailed")),
            new("Gösterge düzeni: Yatay şerit", "Gösterge", () => SetOverlayLayout("strip")),
            new("Gösterge düzeni: Dikey liste", "Gösterge", () => SetOverlayLayout("vertical")),
            new(_s.OverlayGraph ? "Kare süresi grafiğini kapat" : "Kare süresi grafiğini aç", "Gösterge",
                () => { _s.OverlayGraph = !_s.OverlayGraph; RefreshUiFromSettings(); Apply(); }),
            new("Pencereyi tepsiye indir", "Pencere", HideToTray),
            new("Çıkış", "Uygulamayı kapat", ExitApplication),
        };

        foreach (var (name, hex) in Accent.Presets)
        {
            string h = hex;
            items.Add(new($"Vurgu rengi: {name}", "Ayarlar", () => SetAccent(h)));
        }

        foreach (var (key, name) in _s.Games.OrderBy(kv => kv.Value, StringComparer.CurrentCultureIgnoreCase))
        {
            string k = key;
            items.Add(new($"Oyun: {name}", "Oyunlar", () => OpenGamePage(k)));
        }

        var palette = new CommandPalette(this, items);
        palette.Closed += (_, _) => _palette = null;
        _palette = palette;
        palette.Show();
    }

    private void SetOverlayLayout(string layout)
    {
        _s.OverlayLayout = layout;
        RefreshUiFromSettings();
        Apply();
    }

    /// <summary>Oyunlar sekmesine geçip verilen oyunun sayfasını açar.</summary>
    private void OpenGamePage(string key)
    {
        TabGames.IsChecked = true;
        NavigateGames(key);
    }

    // --- Hazır görünümler ve düzen ---
    private void Preset_Click(object sender, RoutedEventArgs e) => ApplyPreset((string)((Button)sender).Tag);

    /// <summary>Hazır gösterge görünümünü uygular (minimal | standard | detailed). Komut paleti de kullanır.</summary>
    public void ApplyPreset(string preset)
    {
        _s.ApplyOverlayPreset(preset);
        RefreshUiFromSettings();
        Apply();
    }

    private void Layout_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _s.OverlayLayout = (string)((RadioButton)sender).Tag;
        Apply();
    }

    private void Graph_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _s.OverlayGraph = GraphSwitch.IsChecked == true;
        Apply();
    }

    // --- Gösterge başlat / durdur ---
    private void StartStop_Click(object sender, RoutedEventArgs e)
    {
        if (_overlay != null)
        {
            _overlay.Close();
            return;
        }
        StartOverlay();
    }

    private void StartOverlay()
    {
        try
        {
            var overlay = new OverlayWindow(_s, _svc);
            overlay.Closed += (_, _) =>
            {
                _overlay = null;
                UpdateRunningUi();
            };
            overlay.ClickThroughToggled += () =>
            {
                _loading = true;
                ClickThroughSwitch.IsChecked = _s.ClickThrough;
                _loading = false;
            };
            overlay.PositionChanged += SelectPositionRadio;

            _overlay = overlay;
            overlay.Show();
            ApplyOverlayVisibility();   // "yalnızca oyundayken" açıksa ve oyun yoksa hemen gizle
        }
        catch (Exception ex)
        {
            _overlay = null;
            MessageBox.Show("Gösterge başlatılamadı:\n\n" + ex.Message, "FPS Overlay",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        UpdateRunningUi();
    }

    private void UpdateRunningUi()
    {
        bool running = _overlay != null;
        StartStopButton.Content = running ? "■  Göstergeyi durdur" : "▶  Göstergeyi başlat";
        StartStopButton.Background = running ? RedBrush : GreenBrush;
        StatusDot.Fill = running ? GreenBrush : GrayBrush;
        StatusText.Text = running ? "Gösterge çalışıyor" : "Gösterge kapalı";

        string? err = !_svc.FpsAvailable ? (_svc.FpsError ?? "bilinmeyen hata") : null;
        StatusNote.Visibility = err != null ? Visibility.Visible : Visibility.Collapsed;
        StatusNote.Text = err != null ? "FPS ölçümü başlatılamadı: " + err : "";

        if (running != _lastRunning)
        {
            _lastRunning = running;
            OverlayStateChanged?.Invoke();   // tepsi simgesi ve popup güncellensin
        }
    }

    // --- Konum ---
    private void Position_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _s.EffPosition = (string)((RadioButton)sender).Tag;
        Apply();
    }

    private void SelectPositionRadio()
    {
        bool old = _loading;
        _loading = true;
        foreach (var rb in PositionGrid.Children.OfType<RadioButton>())
            rb.IsChecked = (string)rb.Tag == _s.EffPosition;
        _loading = old;
    }

    // --- Görünüm ---
    private void ClickThrough_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _s.ClickThrough = ClickThroughSwitch.IsChecked == true;
        Apply();
    }

    private void Opacity_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _s.Opacity = e.NewValue;
        UpdateLabels();
        Apply();
    }

    private void Scale_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _s.Scale = e.NewValue;
        UpdateLabels();
        Apply();
    }

    private void UpdateLabels()
    {
        OpacityValue.Text = $"{_s.Opacity * 100:0}%";
        ScaleValue.Text = $"{_s.Scale * 100:0}%";
        FpsIntervalValue.Text = _s.FpsIntervalSec.ToString("0.00", Fmt.Tr) + " sn";
        HwIntervalValue.Text = _s.HwIntervalSec.ToString("0.0", Fmt.Tr) + " sn";
        CpuWarnValue.Text = _s.CpuTempWarn.ToString("0", Fmt.Tr) + " °C";
        GpuWarnValue.Text = _s.GpuTempWarn.ToString("0", Fmt.Tr) + " °C";
        CpuWarnSlider.IsEnabled = GpuWarnSlider.IsEnabled = _s.TempWarnEnabled;
    }

    private void Apply()
    {
        _s.Save();
        _overlay?.ApplySettings();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        // X'e basınca tamamen kapanmak yerine tepsiye in (ayardan kapatılabilir)
        if (!_exiting && _s.CloseToTray && _tray != null)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        _s.Save();
        _overlay?.Close();
        _svc.Updated -= OnUpdated;
        _scanCts?.Cancel();
        _svc.GameChanged -= OnGameChanged;
        _svc.SessionEnded -= OnSessionEnded;
        _svc.Dispose();
        _hotkey?.Dispose();
        _tray?.Dispose();
    }

    // --- Sistem tepsisi ile bağlantı ---
    private TrayService? _tray;
    private bool _exiting;
    private bool _lastRunning;
    private bool _trayHintShown;

    public Settings Settings => _s;
    public bool OverlayRunning => _overlay != null;

    /// <summary>Anlık FPS (tepsi penceresi gösterir); ölçüm yoksa null.</summary>
    public double? LiveFps => _svc.Get("fps");
    public string? LiveFpsProcess => _svc.FpsProcess;
    public bool MainWindowVisible => IsVisible && WindowState != WindowState.Minimized;
    public ImageSource? BackgroundImage => BgImage.Source;

    /// <summary>Gösterge başladığında/durduğunda tetiklenir.</summary>
    public event Action? OverlayStateChanged;

    public void ToggleOverlay()
    {
        if (_overlay != null) _overlay.Close();
        else StartOverlay();
    }

    /// <summary>Tepsi penceresi bir katman ayarını değiştirince: kaydet ve göstergeye uygula.</summary>
    public void OverlaySettingsChanged() => Apply();

    /// <summary>Ayarlar dışarıdan değişti: ana penceredeki tüm kontrolleri yeniden oku.</summary>
    public void SyncFromSettings()
    {
        RefreshUiFromSettings();
        Apply();
    }

    public void ShowMainWindow()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;               // öne getir
        Topmost = _s.AlwaysOnTop;
        OnUpdated();
    }

    public void HideToTray()
    {
        Hide();
        if (!_trayHintShown && _tray != null)
        {
            _trayHintShown = true;
            _tray.ShowHint("FPS Overlay arka planda çalışıyor",
                "Simgeye tıklayarak pencereyi açabilir, sağ tıklayarak hızlı ayarlara ulaşabilirsin.");
        }
    }

    public void ToggleMainWindow()
    {
        if (MainWindowVisible) HideToTray();
        else ShowMainWindow();
    }

    public void ExitApplication()
    {
        _exiting = true;
        Close();
    }

    /// <summary>Ayar nesnesindeki değerleri arayüz kontrollerine yazar (olay tetiklemeden).</summary>
    private void RefreshUiFromSettings()
    {
        bool old = _loading;
        _loading = true;
        FpsSlider.Value = _s.FpsIntervalSec;
        HwSlider.Value = _s.HwIntervalSec;
        OpacitySlider.Value = _s.Opacity;
        ScaleSlider.Value = _s.Scale;
        TempWarnSwitch.IsChecked = _s.TempWarnEnabled;
        CpuWarnSlider.Value = _s.CpuTempWarn;
        GpuWarnSlider.Value = _s.GpuTempWarn;
        ClickThroughSwitch.IsChecked = _s.ClickThrough;
        LayoutVertical.IsChecked = _s.OverlayLayout != "strip";
        LayoutStrip.IsChecked = _s.OverlayLayout == "strip";
        GraphSwitch.IsChecked = _s.OverlayGraph;
        foreach (var (key, card) in _cards) card.SetOverlayOn(_s.IsOn(key));
        _loading = old;

        UpdateLabels();
        SelectPositionRadio();
        RefreshGroupSwitches();
        LoadSettingsUi();
        Topmost = _s.AlwaysOnTop;
    }
}
