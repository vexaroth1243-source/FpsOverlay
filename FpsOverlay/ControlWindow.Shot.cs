using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FpsOverlay;

/// <summary>
/// Sıvı camda pencere ekran yakalamasından çıkarıldığı için PrtSc / kırpma aracı onu göremez.
/// Çözüm: ekran görüntüsü tuşuna basılınca yakalama durdurulur (son kare ekranda donar), pencere birkaç saniye
/// yakalamaya açılır, sonra tekrar çıkarılır. Ayrıca başlık çubuğundaki kamera düğmesi pencereyi doğrudan PNG kaydeder.
/// </summary>
public partial class ControlWindow
{
    private ScreenshotKeyHook? _shotHook;
    private bool _shotHold;
    private DispatcherTimer? _shotTimer;
    private DispatcherTimer? _toastTimer;

    private void InstallShotHook(bool on)
    {
        if (on)
        {
            if (_shotHook == null)
            {
                _shotHook = new ScreenshotKeyHook();
                _shotHook.Triggered += OnShotKey;
            }
            _shotHook.Install();
        }
        else
        {
            _shotHook?.Dispose();
            _shotHook = null;
            EndShotHold(immediate: true);
        }
    }

    private void OnShotKey()
    {
        if (!_liquidOn) return;
        bool first = !_shotHold;
        BeginShotHold(4000);
        // Tuş sistemde işlenmeden önce Windows'un yeni durumu (pencere görünür) uygulaması için kısa bekleme
        if (first) Thread.Sleep(40);
    }

    private void BeginShotHold(int ms)
    {
        if (!_liquidOn) return;
        _shotHold = true;
        if (_cap != null) _cap.Paused = true;
        DesktopCapture.SetExcluded(_hwnd, false);

        _shotTimer ??= new DispatcherTimer();
        _shotTimer.Stop();
        _shotTimer.Interval = TimeSpan.FromMilliseconds(ms);
        _shotTimer.Tick -= OnShotTimer;
        _shotTimer.Tick += OnShotTimer;
        _shotTimer.Start();
    }

    private void OnShotTimer(object? sender, EventArgs e)
    {
        _shotTimer?.Stop();
        EndShotHold(immediate: false);
    }

    private void EndShotHold(bool immediate)
    {
        _shotTimer?.Stop();
        if (!_shotHold) return;
        if (_liquidOn) DesktopCapture.SetExcluded(_hwnd, true);

        if (immediate) { _shotHold = false; return; }
        // pencerenin yeniden gizlenmesi için kısa süre sonra yakalamayı sürdür (kendi görüntüsünü yakalamasın)
        _ = Dispatcher.InvokeAsync(async () =>
        {
            await Task.Delay(150);
            _shotHold = false;
        });
    }

    /// <summary>Tepsi menüsünden: pencere gizliyse önce açılır, sonra ekran görüntüsü alınır.</summary>
    public async void ScreenshotFromTray()
    {
        try
        {
            ShowMainWindow();
            await Task.Delay(700);   // pencerenin açılıp çizilmesi için
            Shot_Click(this, new RoutedEventArgs());
        }
        catch (Exception ex) { App.LogError("Tepsiden ekran görüntüsü", ex); }
    }

    /// <summary>Kamera düğmesi: pencereyi olduğu gibi (cam efektiyle) PNG olarak kaydeder ve panoya koyar.</summary>
    private async void Shot_Click(object sender, RoutedEventArgs e)
    {
        bool liquid = _liquidOn;
        try
        {
            if (liquid) BeginShotHold(2500);
            await Task.Delay(liquid ? 160 : 30);   // pencerenin yakalamaya açılması için birkaç kare

            var src = PresentationSource.FromVisual(this);
            if (src?.CompositionTarget == null) throw new InvalidOperationException("pencere hazır değil");
            var m = src.CompositionTarget.TransformToDevice;
            var o = PointToScreen(new System.Windows.Point(0, 0));
            int w = (int)Math.Round(ActualWidth * m.M11), h = (int)Math.Round(ActualHeight * m.M22);

            BitmapSource bmp;
            using (var cap = new DesktopCapture())
            {
                IntPtr bits = cap.Grab((int)Math.Round(o.X), (int)Math.Round(o.Y), w, h);
                if (bits == IntPtr.Zero) throw new InvalidOperationException("ekran alınamadı");
                var tmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, bits, w * h * 4, w * 4);
                tmp.Freeze();
                bmp = tmp;
            }

            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "FpsOverlay");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, $"FpsOverlay_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.png");
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = File.Create(file)) enc.Save(fs);

            try { System.Windows.Clipboard.SetImage(bmp); } catch { /* pano o an başka uygulamada kilitli olabilir */ }
            ShowToast("Ekran görüntüsü kaydedildi · panoya kopyalandı\nResimler\\FpsOverlay");
        }
        catch (Exception ex)
        {
            ShowToast("Ekran görüntüsü alınamadı: " + ex.Message);
        }
        finally
        {
            if (liquid) { _shotTimer?.Stop(); EndShotHold(immediate: false); }
        }
    }

    private void ShowToast(string text)
    {
        ToastText.Text = text;
        Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));

        _toastTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2800) };
        _toastTimer.Stop();
        _toastTimer.Tick -= OnToastTimer;
        _toastTimer.Tick += OnToastTimer;
        _toastTimer.Start();
    }

    private void OnToastTimer(object? sender, EventArgs e)
    {
        _toastTimer?.Stop();
        Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(420)));
    }
}
