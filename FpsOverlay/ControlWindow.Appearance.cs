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

/// <summary>Görünüm ayarları: pencere arka planı, ayarlar sekmesi, vurgu rengi ve hazır cam ön ayarları.</summary>
public partial class ControlWindow
{
    // --- Pencere arka planı (cam / gradyan / düz / görsel) ---
    private static readonly SolidColorBrush SolidBg = MakeFrozen(Color.FromRgb(0x0F, 0x11, 0x14));

    private static SolidColorBrush MakeFrozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private IntPtr _hwnd;
    private bool _glassSupported = true;
    private string? _loadedImage;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        Backdrop.Prepare(_hwnd, roundCorners: true);
        ApplyBackground();
    }

    /// <summary>Seçili arka plan türünü uygular.</summary>
    private void ApplyBackground()
    {
        string mode = _s.BackgroundMode;
        if (mode == "image" && !LoadImage()) mode = "gradient";   // görsel yoksa yedek

        // Sıvı cam: masaüstünü yakalayıp panellerde büker; uygulamanın kendi arka planı gösterilmez
        bool liquid = mode == "liquid" && SetLiquid(true);
        if (!liquid) SetLiquid(false);
        Backdrop.HideBorder(_hwnd, liquid);                       // sıvı camda pencere çerçeve çizgisi kalkar
        if (mode == "liquid" && !liquid) mode = "gradient";       // gölgelendirici yoksa yedek

        bool wantGlass = mode == "glass";
        bool glass = wantGlass && SetBackdrop(true);
        if (!glass) SetBackdrop(false);
        _glassSupported = !wantGlass || glass;
        if (wantGlass && !glass) mode = "gradient";               // cam desteklenmiyorsa yedek

        Background = glass ? Brushes.Transparent : SolidBg;
        SceneBase.Visibility = (glass || liquid) ? Visibility.Collapsed : Visibility.Visible;
        DefaultScene.Visibility = mode == "gradient" ? Visibility.Visible : Visibility.Collapsed;
        BgImageHost.Visibility = mode == "image" ? Visibility.Visible : Visibility.Collapsed;

        BgBlur.Radius = _s.BgBlur;
        BgDim.Opacity = _s.BgDim;
        ApplyGlassDensity();
        UpdateBgUi();
    }

    private void Drag_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { /* sürükleme sırasında bırakıldı */ }
        }
    }

    private void Max_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        // simge: büyükken iç içe iki kare
        MaxIcon.Data = Geometry.Parse(WindowState == WindowState.Maximized
            ? "M2,0 L10,0 L10,8 M0,2 L8,2 L8,10 L0,10 Z"
            : "M0,0 L10,0 L10,10 L0,10 Z");
    }

    private void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();   // Window_Closing tepsiye indirir

    private bool SetBackdrop(bool on) => Backdrop.Set(_hwnd, on);

    private bool LoadImage()
    {
        try
        {
            string path = _s.BackgroundImagePath;
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return false;
            if (_loadedImage == path && BgImage.Source != null) return true;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(path);
            bmp.DecodePixelWidth = 1600;                 // bellek tasarrufu
            bmp.CacheOption = BitmapCacheOption.OnLoad;  // dosyayı kilitleme
            bmp.EndInit();
            bmp.Freeze();

            BgImage.Source = bmp;
            _loadedImage = path;
            return true;
        }
        catch { return false; }   // bozuk görsel: yedeğe düş
    }

    /// <summary>Panellerin cam yoğunluğunu (opaklığını) ayarlar.</summary>
    private void ApplyGlassDensity()
    {
        try
        {
            if (Application.Current.Resources["GlassBrush"] is LinearGradientBrush b
                && !b.IsFrozen && b.GradientStops.Count == 2)
            {
                double dens = Math.Clamp(_s.GlassDensity, 0, 1);
                // Sıvı camda panel zemini neredeyse şeffaf kalır; koyuluğu efekt kendisi verir
                byte a1 = _liquidOn ? (byte)(8 + dens * 34) : (byte)(24 + dens * 176);
                byte a2 = (byte)(a1 * 0.86);
                b.GradientStops[0].Color = Color.FromArgb(a1, 0x31, 0x34, 0x3B);
                b.GradientStops[1].Color = Color.FromArgb(a2, 0x20, 0x22, 0x28);
            }
        }
        catch { /* fırça değiştirilemiyorsa varsayılan yoğunluk kalır */ }

        if (_liquidOn) ApplyLiquidParams();   // sıvı camda ton miktarı da yoğunluğa bağlı
    }

    // --- Ayarlar sekmesi ---
    private void LoadSettingsUi()
    {
        bool old = _loading;
        _loading = true;

        BgGlass.IsChecked = _s.BackgroundMode == "glass";
        BgGradient.IsChecked = _s.BackgroundMode == "gradient";
        BgSolid.IsChecked = _s.BackgroundMode == "solid";
        BgImg.IsChecked = _s.BackgroundMode == "image";
        BgLiquid.IsChecked = _s.BackgroundMode == "liquid";

        BgBlurSlider.Value = _s.BgBlur;
        BgDimSlider.Value = _s.BgDim;
        DensitySlider.Value = _s.GlassDensity;
        LiquidBendSlider.Value = _s.LiquidBend;
        LiquidRoundSlider.Value = _s.LiquidRound;
        LiquidThickSlider.Value = _s.LiquidThickness;
        LiquidDispSlider.Value = _s.LiquidDisp;
        LiquidRimSlider.Value = _s.LiquidRim;
        LiquidFrostSlider.Value = _s.LiquidFrost;
        LiquidMouseSlider.Value = _s.LiquidMouse;
        QualFull.IsChecked = !_s.LiquidHalfRes;
        QualHalf.IsChecked = _s.LiquidHalfRes;
        SyncHzUi();
        CapAuto.IsChecked = _s.LiquidCapture is not ("dxgi" or "gdi");
        CapDxgi.IsChecked = _s.LiquidCapture == "dxgi";
        CapGdi.IsChecked = _s.LiquidCapture == "gdi";
        LiquidSlowSwitch.IsChecked = _s.LiquidSlowWhenInactive;
        LiquidGameSwitch.IsChecked = _s.LiquidPauseInGame;
        SyncPresetUi();
        AutoOverlaySwitch.IsChecked = _s.AutoStartOverlay;
        TopmostSwitch.IsChecked = _s.AlwaysOnTop;
        CloseToTraySwitch.IsChecked = _s.CloseToTray;
        SessionSwitch.IsChecked = _s.SessionSummaryEnabled;

        // Oyunlar ayarları
        TrackOnlySwitch.IsChecked = _s.TrackOnlyLibrary;
        AutoAddSwitch.IsChecked = _s.AutoAddGames;
        OverlayOnlyInGameSwitch.IsChecked = _s.OverlayOnlyInGame;
        foreach (var rb in new[] { SortRecent, SortName, SortTime, SortFps })
            rb.IsChecked = (string)rb.Tag == _s.GameSort;
        foreach (var rb in new[] { MinSess1, MinSess2, MinSess5, MinSess10 })
            rb.IsChecked = (string)rb.Tag == _s.MinSessionMinutes.ToString(Fmt.Tr);

        _loading = old;
        UpdateGameSettingsUi();
        UpdateBgUi();
        UpdateSettingsLabels();

        // Ayarlar sıfırlanınca / dışarıdan değişince vurgu rengi de eşlensin
        if (!string.Equals(Accent.CurrentHex, _s.AccentColor, StringComparison.OrdinalIgnoreCase))
            Accent.Apply(_s.AccentColor);
        RefreshAccentLive();
        UpdateAccentRow();
    }

    // --- Vurgu rengi ---
    private void BuildAccentRow()
    {
        AccentRow.Children.Clear();
        foreach (var (name, hex) in Accent.Presets)
        {
            var dot = new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(16),
                Margin = new Thickness(0, 0, 10, 6),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
                BorderThickness = new Thickness(2.5),
                BorderBrush = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = name,
                Tag = hex
            };
            dot.MouseLeftButtonUp += (_, _) => SetAccent(hex);
            AccentRow.Children.Add(dot);
        }
    }

    private void UpdateAccentRow()
    {
        foreach (var child in AccentRow.Children.OfType<Border>())
        {
            bool on = string.Equals((string?)child.Tag, _s.AccentColor, StringComparison.OrdinalIgnoreCase);
            child.BorderBrush = on ? Brushes.White : Brushes.Transparent;
        }
    }

    /// <summary>Vurgu rengini değiştirir ve kaydeder (komut paletinden de çağrılır).</summary>
    public void SetAccent(string hex)
    {
        _s.AccentColor = hex;
        try { Accent.Apply(hex); }
        catch (Exception exc) { App.LogError("Vurgu rengi uygulanamadı", exc); }
        RefreshAccentLive();
        _s.Save();
        UpdateAccentRow();
    }

    /// <summary>
    /// Renk değişince ekrandaki her şeyi yeni renge geçirir: ışık lekesi, kodla kurulan parçalar ve
    /// DynamicResource ile bağlı tüm öğeler (kaynak değişimi bir yeri kaçırsa bile zorla yenilenir).
    /// </summary>
    private void RefreshAccentLive()
    {
        try
        {
            GlowStopA.Color = Accent.WithAlpha(0x66);
            GlowStopB.Color = Accent.WithAlpha(0x00);

            foreach (Window w in Application.Current.Windows)
                ReresolveDynamicResources(w);

            // Kodla kurulmuş, rengi o an kopyalayan parçalar
            UpdateLogUi();
            if (GamesPanel.Visibility == Visibility.Visible) RefreshGamesUi();
        }
        catch (Exception exc) { App.LogError("Vurgu rengi ekrana yansıtılamadı", exc); }
    }

    /// <summary>Görsel ağaçtaki DynamicResource ifadelerini yeniden okutur.</summary>
    private static void ReresolveDynamicResources(DependencyObject root)
    {
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var d = stack.Pop();

            var en = d.GetLocalValueEnumerator();
            var todo = new List<DependencyProperty>();
            while (en.MoveNext())
                if (en.Current.Value is System.Windows.Expression ex
                    && ex.GetType().Name == "ResourceReferenceExpression"   // yalnızca DynamicResource ifadeleri
                    && !en.Current.Property.ReadOnly)
                    todo.Add(en.Current.Property);
            foreach (var dp in todo) d.InvalidateProperty(dp);

            if (d is Visual or System.Windows.Media.Media3D.Visual3D)
            {
                int n = VisualTreeHelper.GetChildrenCount(d);
                for (int i = 0; i < n; i++) stack.Push(VisualTreeHelper.GetChild(d, i));
            }
        }
    }

    private void UpdateSettingsLabels()
    {
        BlurValue.Text = _s.BgBlur.ToString("0", Fmt.Tr);
        DimValue.Text = $"{_s.BgDim * 100:0}%";
        DensityValue.Text = $"{_s.GlassDensity * 100:0}%";
        LiquidBendValue.Text = $"{_s.LiquidBend * 100:0}%";
        LiquidRoundValue.Text = $"{_s.LiquidRound * 100:0}%";
        LiquidThickValue.Text = $"{_s.LiquidThickness * 100:0}%";
        LiquidDispValue.Text = $"{_s.LiquidDisp * 100:0}%";
        LiquidRimValue.Text = $"{_s.LiquidRim * 100:0}%";
        LiquidFrostValue.Text = $"{_s.LiquidFrost * 100:0}%";
        LiquidMouseValue.Text = _s.LiquidMouse < 0.01 ? "Kapalı" : $"{_s.LiquidMouse * 100:0}%";
    }

    private void UpdateBgUi()
    {
        bool hasImage = !string.IsNullOrEmpty(_s.BackgroundImagePath) && System.IO.File.Exists(_s.BackgroundImagePath);

        ImagePanel.Visibility = _s.BackgroundMode == "image" ? Visibility.Visible : Visibility.Collapsed;
        LiquidPanel.Visibility = _s.BackgroundMode == "liquid" ? Visibility.Visible : Visibility.Collapsed;
        ImageName.Text = hasImage
            ? "Seçili görsel: " + (string.IsNullOrEmpty(_s.BackgroundImageName) ? "arka plan" : _s.BackgroundImageName)
            : "Görsel seçilmedi";

        BgNote.Text = _s.BackgroundMode switch
        {
            "glass" => _glassSupported
                ? "Pencerenin arkasındaki masaüstü Windows akrilik efektiyle bulanık görünür."
                : "Cam efekti bu sistemde kullanılamıyor, gradyan gösteriliyor. Windows'ta Saydamlık efektleri açık olmalı.",
            "liquid" => _liquidOn
                ? "Uygulamanın arka planı kalkar; oval cam paneller pencerenin arkasındaki masaüstünü gerçekten büker. Pencere bu modda ekran kaydı ve ekran görüntülerinde görünmez."
                : "Sıvı cam başlatılamadı, gradyan gösteriliyor. Neden: " + (_liquidError ?? LiquidGlassEffect.Error ?? "bilinmiyor"),
            "gradient" => "Koyu zemin üzerinde yumuşak renkli ışıklar.",
            "solid" => "Düz koyu arka plan. En az kaynağı kullanır.",
            _ => hasImage
                ? "Görsel otomatik bulanıklaştırılır ve okunabilirlik için karartılır."
                : "Bir görsel seç; gradyan yedek olarak gösterilir."
        };
    }

    private void BgMode_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _s.BackgroundMode = (string)((RadioButton)sender).Tag;
        _s.Save();
        ApplyBackground();
    }

    private void PickImage_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Arka plan görseli seç",
            Filter = "Görseller|*.jpg;*.jpeg;*.png;*.bmp|Tüm dosyalar|*.*"
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            string dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FpsOverlay");
            System.IO.Directory.CreateDirectory(dir);

            // Seçilen dosyayı kopyala: orijinal taşınsa/silinse bile arka plan kalır
            string dest = System.IO.Path.Combine(dir,
                "background" + System.IO.Path.GetExtension(dlg.FileName).ToLowerInvariant());
            if (!string.Equals(System.IO.Path.GetFullPath(dlg.FileName), dest, StringComparison.OrdinalIgnoreCase))
                System.IO.File.Copy(dlg.FileName, dest, true);

            _s.BackgroundImagePath = dest;
            _s.BackgroundImageName = System.IO.Path.GetFileName(dlg.FileName);
            _loadedImage = null;   // yeniden yükle
            _s.Save();
            ApplyBackground();
        }
        catch (Exception ex)
        {
            BgNote.Text = "Görsel yüklenemedi: " + ex.Message;
        }
    }

    private void ClearImage_Click(object sender, RoutedEventArgs e)
    {
        try { if (System.IO.File.Exists(_s.BackgroundImagePath)) System.IO.File.Delete(_s.BackgroundImagePath); }
        catch { /* silinemese de ayardan kaldır */ }

        _s.BackgroundImagePath = "";
        _s.BackgroundImageName = "";
        _s.BackgroundMode = "glass";
        _loadedImage = null;
        BgImage.Source = null;
        _s.Save();

        LoadSettingsUi();
        ApplyBackground();
    }

    private void BgBlur_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _s.BgBlur = e.NewValue;
        BgBlur.Radius = e.NewValue;
        UpdateSettingsLabels();
        _s.Save();
    }

    private void BgDim_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _s.BgDim = e.NewValue;
        BgDim.Opacity = e.NewValue;
        UpdateSettingsLabels();
        _s.Save();
    }

    private void Density_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        ClearPresetSelection();
        _s.GlassDensity = e.NewValue;
        ApplyGlassDensity();
        UpdateSettingsLabels();
        _s.Save();
    }

    private void LiquidBend_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        ClearPresetSelection();
        _s.LiquidBend = e.NewValue;
        ApplyLiquidParams();
        UpdateSettingsLabels();
        _s.Save();
    }

    private void LiquidRound_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        ClearPresetSelection();
        _s.LiquidRound = e.NewValue;
        ApplyLiquidParams();
        UpdateSettingsLabels();
        _s.Save();
    }

    private void LiquidThick_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        ClearPresetSelection();
        _s.LiquidThickness = e.NewValue;
        ApplyLiquidParams(); UpdateSettingsLabels(); _s.Save();
    }

    private void LiquidDisp_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        ClearPresetSelection();
        _s.LiquidDisp = e.NewValue;
        ApplyLiquidParams(); UpdateSettingsLabels(); _s.Save();
    }

    private void LiquidRim_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        ClearPresetSelection();
        _s.LiquidRim = e.NewValue;
        ApplyLiquidParams(); UpdateSettingsLabels(); _s.Save();
    }

    private bool _hzSync;

    private void SyncHzUi()
    {
        _hzSync = true;
        string txt = _s.LiquidHz >= 30 ? _s.LiquidHz.ToString() : "";
        if (LiquidHzBox.Text != txt) LiquidHzBox.Text = txt;
        foreach (var c in HzChips.Children.OfType<RadioButton>())
            c.IsChecked = int.TryParse(c.Tag as string, out int t) && t == _s.LiquidHz;
        _hzSync = false;
    }

    private void ApplyHz(int hz)
    {
        _s.LiquidHz = hz;
        if (_liquidOn) { UpdateCapHz(); _lastHzCheckMs = _capClock.Elapsed.TotalMilliseconds; }
        LiquidHzHint.Text = hz > App.FrameCap
            ? $"Kaydedildi. WPF çizim sınırı {App.FrameCap} Hz; {hz} Hz tam etki için uygulamayı kapatıp yeniden aç."
            : hz > 0 ? $"{hz} Hz uygulanıyor." : "Otomatik: monitörden okunur. Listede yoksa kutuya kendin yaz (örn. 200).";
        _s.Save();
    }

    private void HzChip_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || _hzSync) return;
        if (sender is RadioButton rb && int.TryParse(rb.Tag as string, out int hz))
        {
            ApplyHz(hz);
            SyncHzUi();
        }
    }

    private void LiquidHz_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_loading || _hzSync) return;
        string t = LiquidHzBox.Text.Trim();
        int hz;
        if (t.Length == 0) hz = 0;
        else if (!int.TryParse(t, out hz) || hz < 30 || hz > 500) return;   // yazarken geçersiz ara değer: bekle
        ApplyHz(hz);
        SyncHzUi();
    }

    // ---- Hazır cam ön ayarları: bükme, kalınlık, renk ayrışması, kenar ışığı, ovallik, ton, buğu, fare ışığı ----
    private sealed record GlassPreset(double Bend, double Thick, double Disp, double Rim, double Round, double Dens, double Frost, double Mouse);

    private static readonly GlassPreset[] Presets =
    {
        new(0.55, 0.50, 0.50, 0.50, 0.55, 0.40, 0.00, 0.50),   // 0 Varsayılan
        new(0.35, 0.40, 0.20, 0.60, 0.50, 0.08, 0.00, 0.50),   // 1 Berrak: hafif kırılma, neredeyse şeffaf
        new(0.65, 0.60, 0.35, 0.85, 0.45, 0.18, 0.00, 0.60),   // 2 Buz: parlak kenar, keskin
        new(0.75, 0.65, 0.95, 0.80, 0.50, 0.10, 0.00, 0.50),   // 3 Kristal: güçlü renk ayrışması
        new(0.90, 0.85, 0.50, 0.50, 0.85, 0.12, 0.00, 0.50),   // 4 Sıvı: yoğun, çok oval
        new(0.70, 1.00, 0.30, 0.60, 0.40, 0.25, 0.00, 0.50),   // 5 Kalın: geniş kırılma bandı
        new(0.50, 0.55, 0.40, 0.35, 0.60, 0.70, 0.00, 0.40),   // 6 Gece: koyu ton
        new(0.40, 0.50, 0.15, 0.45, 0.60, 0.25, 0.80, 0.50),   // 7 Buğulu: buzlu cam
    };

    private const int CustomIndex = 8;   // 8 = Benim (kullanıcının kaydettiği)
    private const string ShareTag = "FPSGLASS1:";
    private bool _presetSync;

    private static string PresetToText(GlassPreset p) =>
        string.Join(",", new[] { p.Bend, p.Thick, p.Disp, p.Rim, p.Round, p.Dens, p.Frost, p.Mouse }
            .Select(v => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)));

    private static GlassPreset? TextToPreset(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();
        if (text.StartsWith(ShareTag, StringComparison.OrdinalIgnoreCase)) text = text[ShareTag.Length..];
        var parts = text.Split(',');
        if (parts.Length != 8) return null;
        var v = new double[8];
        for (int i = 0; i < 8; i++)
        {
            if (!double.TryParse(parts[i].Trim(), System.Globalization.NumberStyles.Float,
                                 System.Globalization.CultureInfo.InvariantCulture, out v[i])) return null;
            v[i] = Math.Clamp(v[i], 0, 1);
        }
        return new GlassPreset(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7]);
    }

    private GlassPreset CurrentGlass() =>
        new(_s.LiquidBend, _s.LiquidThickness, _s.LiquidDisp, _s.LiquidRim, _s.LiquidRound, _s.GlassDensity, _s.LiquidFrost, _s.LiquidMouse);

    private void SyncPresetUi()
    {
        _presetSync = true;
        foreach (var c in PresetChips.Children.OfType<RadioButton>())
            c.IsChecked = int.TryParse(c.Tag as string, out int t) && t == _s.LiquidPreset;
        _presetSync = false;
    }

    private void ClearPresetSelection()
    {
        if (_presetSync || _s.LiquidPreset == -1) return;
        _s.LiquidPreset = -1;
        SyncPresetUi();
    }

    /// <summary>Ön ayarı ayarlara ve kaydırıcılara uygular. presetIndex: seçili görünecek kutu (-1 = hiçbiri).</summary>
    private void ApplyGlass(GlassPreset p, int presetIndex)
    {
        _s.LiquidPreset = presetIndex;
        _s.LiquidBend = p.Bend;
        _s.LiquidThickness = p.Thick;
        _s.LiquidDisp = p.Disp;
        _s.LiquidRim = p.Rim;
        _s.LiquidRound = p.Round;
        _s.GlassDensity = p.Dens;
        _s.LiquidFrost = p.Frost;
        _s.LiquidMouse = p.Mouse;

        _loading = true;   // kaydırıcılar güncellenirken tek tek kaydetme
        LiquidBendSlider.Value = p.Bend;
        LiquidThickSlider.Value = p.Thick;
        LiquidDispSlider.Value = p.Disp;
        LiquidRimSlider.Value = p.Rim;
        LiquidRoundSlider.Value = p.Round;
        DensitySlider.Value = p.Dens;
        LiquidFrostSlider.Value = p.Frost;
        LiquidMouseSlider.Value = p.Mouse;
        _loading = false;

        ApplyGlassDensity();
        if (_liquidOn) { ApplyLiquidParams(); ApplyMouseOff(); }
        UpdateSettingsLabels();
        SyncPresetUi();
        _s.Save();
    }

    /// <summary>Fare ışığı kapatıldıysa efektteki ışığı hemen söndür.</summary>
    private void ApplyMouseOff()
    {
        if (_s.LiquidMouse < 0.01 && LiquidHost.Effect is LiquidGlassEffect fx) fx.Light = new Point4D(0, 0, 150, 0);
    }

    private void Preset_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || _presetSync) return;
        if (sender is not RadioButton rb || !int.TryParse(rb.Tag as string, out int i)) return;

        if (i == CustomIndex)
        {
            var mine = TextToPreset(_s.LiquidCustom);
            if (mine == null)
            {
                ShowToast("Henüz kaydedilmiş ön ayarın yok\nKaydırıcıları ayarlayıp «Kaydet»e bas");
                SyncPresetUi();   // seçimi eski haline döndür
                return;
            }
            ApplyGlass(mine, i);
            return;
        }
        if (i >= 0 && i < Presets.Length) ApplyGlass(Presets[i], i);
    }

    private void PresetSave_Click(object sender, RoutedEventArgs e)
    {
        _s.LiquidCustom = PresetToText(CurrentGlass());
        _s.LiquidPreset = CustomIndex;
        SyncPresetUi();
        _s.Save();
        ShowToast("Kaydedildi: «Benim» ön ayarı");
    }

    private void PresetCopy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Windows.Clipboard.SetText(ShareTag + PresetToText(CurrentGlass()));
            ShowToast("Ön ayar panoya kopyalandı\nBaşkasına gönderebilirsin");
        }
        catch (Exception ex) { ShowToast("Kopyalanamadı: " + ex.Message); }
    }

    private void PresetPaste_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var p = TextToPreset(System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : null);
            if (p == null) { ShowToast("Panoda geçerli bir cam ön ayarı yok"); return; }
            ApplyGlass(p, -1);
            ShowToast("Ön ayar uygulandı\n«Kaydet» ile Benim yuvasına yazabilirsin");
        }
        catch (Exception ex) { ShowToast("Yapıştırılamadı: " + ex.Message); }
    }

    private void PresetReset_Click(object sender, RoutedEventArgs e) => ApplyGlass(Presets[0], 0);

    private void LiquidFrost_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        ClearPresetSelection();
        _s.LiquidFrost = e.NewValue;
        ApplyLiquidParams(); UpdateSettingsLabels(); _s.Save();
    }

    private void LiquidMouse_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        ClearPresetSelection();
        _s.LiquidMouse = e.NewValue;
        ApplyMouseOff();
        UpdateSettingsLabels(); _s.Save();
    }

    private void LiquidQuality_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton rb) return;
        _s.LiquidHalfRes = rb.Tag as string == "2";
        _capBmp = null;           // yeni boyutta yeniden oluşturulur
        _metricsDirty = true;
        if (_liquidOn) CaptureDesktop();
        _s.Save();
    }

    private void LiquidGame_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _s.LiquidPauseInGame = LiquidGameSwitch.IsChecked == true;
        if (!_s.LiquidPauseInGame && _gameHold) { _gameHold = false; CaptureDesktop(); }
        _s.Save();
    }

    private void LiquidSlow_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _s.LiquidSlowWhenInactive = LiquidSlowSwitch.IsChecked == true;
        if (_liquidOn) UpdateCapHz();
        _s.Save();
    }

    private void LiquidCap_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton rb || rb.Tag is not string mode) return;
        _s.LiquidCapture = mode;
        _cap?.SetMode(mode);
        _s.Save();
    }
}
