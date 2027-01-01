# FpsOverlay

Oyun veya normal kullanım sırasında performansı izleyen bir Windows uygulaması: kartlı bir kontrol paneli ve köşede duran küçük bir gösterge.

## Kurulum

**Hazır paketle (önerilen, .NET veya SDK gerekmez):**
1. `FpsOverlay_vSÜRÜM.zip` dosyasını bir klasöre ayıkla.
2. `Kur.bat` dosyasına çift tıkla. Uygulama `%LocalAppData%\FpsOverlay` klasörüne kurulur, masaüstüne ve Başlat menüsüne **FPS Overlay** kısayolu gelir, Ayarlar > Uygulamalar listesine de eklenir.
3. Kaldırmak için Başlat menüsünden **FPS Overlay kaldır**'ı ya da Ayarlar > Uygulamalar'ı kullan (`Kaldir.bat` Windows ile başlat görevini, kısayolları ve kurulum klasörünü siler).

Uygulama dijital imzalı değildir; Windows SmartScreen uyarırsa *Ek bilgi > Yine de çalıştır* de. Uygulama yönetici izni ister (donanım sensörleri ve FPS ölçümü için gerekli).

**Kaynaktan derlemek (geliştirici):**
- `build.bat`: derler, kurar ve kısayol koyar (.NET SDK yoksa winget ile kurar).
- `release.bat`: derleyip dağıtılacak paketi `dist\FpsOverlay_vSÜRÜM.zip` olarak hazırlar (exe + Kur.bat + Kaldir.bat + OKUBENI.txt). Sürüm numarası `FpsOverlay.csproj` içindeki `<Version>` değerinden gelir.

## Kullanım

**İzleme sekmesi:** her metrik için halka, büyük rakam ve geçmiş grafiği. Kartlardaki `+` düğmesi o değeri göstergeye ekler/çıkarır. Sağda örnekleme aralıkları, grup anahtarları, CSV günlük kaydı ve sensör raporu var.

**Katman sekmesi:** göstergeyi başlat/durdur, **hazır görünüm** (Minimal: yalnızca FPS · Standart: FPS, CPU, GPU, VRAM, RAM · Detaylı: tüm değerler + kare süresi grafiği), **düzen** (dikey liste ya da ekranın kenarına yaslanan yatay şerit), isteğe bağlı **kare süresi grafiği**, 9 noktalı konum seçici (sürükleyerek de taşınır), saydamlık, boyut, tıklamayı geçirme (`Ctrl+Shift+F10`). Hazır görünüm seçince değerler kartlardaki `+` ile yine tek tek ayarlanabilir; oyun profili açıksa değişiklik o oyunun profiline yazılır (düzen ve grafik tüm oyunlar için ortaktır).

**Komut paleti (`Ctrl+K`):** ana pencere açıkken yazdıkça filtrelenen kısa komut listesi: göstergeyi aç/kapat, sekmeye git, hazır görünüm, düzen, vurgu rengi, bir oyunun sayfasını aç, tepsiye in, çıkış. Yukarı/aşağı ile seç, `Enter` çalıştırır, `Esc` kapatır.

Ayarlar `%AppData%\FpsOverlay\settings.json` içinde saklanır.

## Görünüm (cam tema)

Arayüz buzlu cam stilindedir: pencerenin arkasındaki masaüstü Windows akrilik efektiyle bulanık görünür, her bölüm ayrı cam kutudur, vurgu rengi varsayılan olarak turuncudur (**Ayarlar > Vurgu rengi** ile mavi, yeşil, mor, pembe ya da camgöbeği yapılabilir; düğmeler, anahtarlar, kaydırıcılar, seçili menü hapı anında, uygulamayı yeniden açmadan yeni renge geçer (menü hapı, logo, ışık lekesi, seçili kartlar dahil). FPS yeşil / CPU turuncu / GPU amber / RAM gri kart renkleri veri rengidir ve değişmez). Efekt Windows ayarlarında *Kişiselleştirme > Renkler > Saydamlık efektleri* açıkken çalışır; kapalıysa veya desteklenmiyorsa koyu yedek arka plan kullanılır.

**Düzen ve animasyonlar:** sol menü, orta alan ve sağ panel ayrı cam panellerdir. Menü öğeleri ikon ve ismiyle panelin içinde kalır; seçili öğenin arkasında turuncu hap belirir. Grafikler yumuşak eğridir; üstüne fareyi getirince o andaki değer baloncukta görünür. Kartlar açılışta sırayla belirir; değer gelene kadar (ilk birkaç saniye) kartlarda soluk, nabız atan bir iskelet görünür, sensör gerçekten okunamıyorsa sonra **Yok** yazar.  halkalar yumuşakça dolar, anahtarlar animasyonludur. Sekme değiştirince sağ paneldeki kartlar da tek tek, sırayla kayarak girer.

## Kısayol tuşu

**Ayarlar > Kısayol** bölümünden göstergeyi oyundan çıkmadan açıp kapatan genel bir tuş kombinasyonu atanır (varsayılan `Ctrl+Shift+F9`). Kutuya tıkla, yeni kombinasyona bas; iptal için `Esc`, kapatmak için **Kaldır**.

- Uygulama tepsideyken ve oyun öndeyken de çalışır; tuş oyuna gitmez.
- En az bir değiştirici tuş (Ctrl, Alt, Shift, Win) gerekir.
- Başka bir program aynı kombinasyonu kullanıyorsa uygulama bunu söyler ve eski kısayol korunur.
- `Ctrl+Shift+F10` tıklamayı geçirme için ayrılmıştır.

## Oyunlar

Sol menüdeki **Oyunlar** sekmesi bir oyun kütüphanesidir.

- **Oyun ekle:** düğmeye basınca çalışan uygulamalar listelenir (tarayıcı, Discord, Steam gibi oyun olmayanlar hariç); oyunu seç. Oyun listede yoksa **Dosyadan seç (.exe)** ile oyunun exe dosyası gösterilir.
- **Bilgisayarı tara:** düğmeye basınca bilgisayardaki oyunlar otomatik bulunur: Steam (tüm kütüphane klasörleri), Epic Games, GOG, Ubisoft Connect, EA app, masaüstü ve Başlat menüsü kısayolları, kurulu programlar ve tüm sürücülerdeki `Games`, `Oyunlar`, `SteamLibrary`, `XboxGames` gibi klasörler. Bulunanlar listelenir; istediklerini işaretleyip **Seçilenleri ekle**'ye basarsın. Başlatıcıdan gelenler baştan işaretlidir, klasör/masaüstü tahminleri «olası» yazar ve işaretsiz gelir. Her oyun için ana exe otomatik seçilir (Unreal oyunlarında `-Shipping.exe`, diğerlerinde en büyük uygun exe). Zaten listedeki oyunlar tekrar gösterilmez; tarama sırasında düğme *Taramayı durdur* olur.
- **Oyun listesi:** **Ayarlar > Veri > Ayarları sıfırla** oyun listeni, oyun profillerini ve istatistikleri silmez, yalnızca ayarları varsayılana döndürür. Listeden kaldırdığın oyunun yolu, profili ve oyun seçenekleri silinir; «Algılanan yeni oyunları ekle» açık olsa bile o oyun kendiliğinden geri eklenmez (elle ya da taramayla yeniden ekleyebilirsin). «Oyun ekle» listesinde önce şu an kare üreten uygulama gelir, en fazla 20 uygulama gösterilir.
- **Oyun ayarları:** «Yalnızca listemdeki oyunları izle», «Algılanan yeni oyunları listeye ekle», «Göstergeyi yalnızca oyundayken göster», ve en kısa oturum süresi **Oyunlar** sekmesindeki *Oyun ayarları* bölümündedir; liste sıralaması (Son / Ad / Süre / FPS) aynı sekmede ayrı bir kutudadır.
- **Oyun kartları:** her kartta oyunun adı, toplam süresi, oturum sayısı ve ortalama FPS'i görünür; oynanan oyunda "Şu an oynanıyor" yazar. Kartlar son oynanana göre sıralanır.
- **Oyun ayrıntısı:** karta tıklayınca toplam süre, oturum sayısı, son oynama, ortalama FPS, ortalama %1 düşük FPS, en düşük FPS, ortalama CPU/GPU kullanımı, en yüksek sıcaklık, GPU gücü ve VRAM görünür. Aynı sayfada oyunun profili açılıp kapatılır, son 10 oturum listelenir, istatistikler sıfırlanır ve oyun listeden kaldırılır.

Ortalamalar oturum süresine göre ağırlıklıdır (uzun oturum daha çok sayılır). İstatistikler kütüphaneye eklenmemiş oyunlar için de arka planda toplanır (`%AppData%\FpsOverlay\games.json`); oyunu sonradan eklersen geçmişi hazır gelir. Elle eklediğin bir uygulama, oyun olmayanlar listesinde olsa bile oyun sayılır.

### Oturum zaman çizgisi
Oyun sayfasında **Son oturumlar** listesinden bir oturuma tıklayınca o oturumun sayfası açılır: oturum raporu, FPS / sıcaklık / kullanım çizgisi (grafiğin üzerine gelince o andaki değerler görünür) ve değerlendirme. Oturum yaklaşık 120 dilime bölünüp her dilimin ortalaması `sessions.json` içinde saklanır; FPS grafiğinde dilimdeki en düşük FPS de ince çizgiyle gösterilir. Bu özellikten önce kaydedilmiş oturumlarda çizgi yoktur, yalnızca özet değerleri görünür. Saklanan oturum sayısı 60'tır. Oturum sayfasında *Önceki / Sonraki* ile aynı oyunun oturumları arasında gezilir.

### Karşılaştırma
- **İki oturum:** oyun sayfasında *Son oturumlar > Karşılaştır*'a bas, iki oturum seç; ya da oturum sayfasında *Öncekiyle karşılaştır*. A (eski) ve B (yeni) yan yana değer tablosu, fark sütunu, ortak zaman çizgisi ve kısa özet gösterilir.
- **İki oyun:** oyun listesinde *İki oyunu karşılaştır*'a bas, ölçümü olan iki oyun seç. Oyunlar toplam değerlerine göre karşılaştırılır (zaman çizgisi yoktur).

### Oyun başına ayarlar
Oyun sayfasındaki **Bu oyun için izleme** kartı:
- **Bu oyunu izleme:** oyunun ölçümü, oturumu ve istatistiği kaydedilmez; oyun listede kalır. Çalışan bir oyun için açılırsa o anki oturum kaydedilmeden bırakılır.
- **Özel sıcaklık uyarı eşiği:** bu oyun çalışırken kartlar ve gösterge oyuna özel CPU/GPU eşiğiyle kırmızıya döner; rapor ve yorumlar da bu eşiği kullanır. Genel sıcaklık uyarısı kapalıysa eşikler uygulanmaz. Ayarlar `settings.json` içinde `GameOpts` altındadır.

### Kapak görseli
Oyun sayfasının başlığında ve listedeki kartlarda oyunun `.exe` simgesi gösterilir (internet gerekmez). Oyunun yolu bilinmiyorsa ya da simge okunamazsa oyunun baş harfi görünür; yol, oyun bir kez çalışırken ya da tarama/dosya seçimiyle eklenince öğrenilir.

## Oyun profilleri

Her oyun için ayrı **gösterge konumu** ve **görünecek değerler** saklanabilir. Oyun, FPS ölçümünün izlediği süreçtir; tarayıcı, Discord, Steam gibi oyun olmayan uygulamalar sayılmaz.

1. Oyunu aç, uygulamada **Katman > Oyun profili** kartından *Bu oyun için ayrı konum ve değerler*'i aç. Şu anki ayarlar o oyun için kopyalanır.
2. Bundan sonra konumu sürükleyerek, 9 noktalı seçiciyle veya kartlardaki `+` ile yaptığın değişiklikler yalnızca o oyunun profiline yazılır.
3. Oyun açılınca profil kendiliğinden uygulanır; oyun kapanınca genel ayarlara dönülür.

Profiller `settings.json` içinde `Profiles` altında tutulur. Kartın altındaki listeden profil silinir. Profili olmayan oyunlar genel ayarları kullanır. Saydamlık ve boyut tüm oyunlar için ortaktır.

Oyun, süreci kapanana ya da başka bir oyun başlayana kadar etkin kalır; menü, yükleme ekranı veya alt-tab sırasında kare gelmemesi profili bozmaz.

## Oturum özeti

Bir oyun kapanınca (veya başka bir oyuna geçilince) oturumun özeti çıkar ve **İzleme > Oyun oturumu** kartında görünür. Tepsiden kısa bir bildirim de gelir; bildirime tıklayınca ana pencere açılır (kapatmak için *Ayarlar > Oyun bitince oturum özeti göster*).

| Değer | Nasıl hesaplanır |
|---|---|
| Ortalama FPS | Oturumdaki tüm kare sürelerinin ortalamasından (1000 / ortalama kare süresi) |
| %1 düşük FPS | Tüm kare sürelerinin %99'luk dilimi |
| En düşük FPS | En düşük 1 saniyelik FPS değeri |
| Ort. kullanım | CPU ve GPU yükünün oturum ortalaması |
| En yüksek sıcaklık, GPU gücü, VRAM | Oturum boyunca görülen en yüksek değer |

Kare süreleri 0,25 ms'lik kutularda sayılır; saatlerce oyunda bile bellek kullanımı sabit kalır. 1 dakikadan kısa oturumlar özetlenmez. Son 60 oturum `%AppData%\FpsOverlay\sessions.json` içinde saklanır; kartta **Önceki / Sonraki** ile gezilir, **Kopyala** özeti panoya alır. Uygulama oyun sürerken kapatılırsa o oturum da sessizce kaydedilir. Oyun sürerken her dakika oturumun yedeği alınır (`pending-session.json`); uygulama çökerse ya da bilgisayar aniden kapanırsa bir sonraki açılışta oturum kayda eklenir. Bilgisayar uykuya alınırsa ya da uygulama 15 sn'den uzun donarsa o boşluk oyun süresine sayılmaz.

**Veri güvenliği ve hata günlüğü.** `settings.json`, `games.json` ve `sessions.json` önce geçici dosyaya yazılıp sonra yerine geçirilir; bir önceki sürüm `.bak` olarak kalır. Dosya bozulursa yedek okunur, yedek de bozuksa bozuk kopya `.bozuk` adıyla saklanır. Yakalanmamış hatalar `%AppData%\FpsOverlay\hata.log` dosyasına yazılır (arayüz hatalarında uygulama çalışmaya devam eder).

## Simge ve sistem tepsisi

- **Uygulama simgesi** (`app.ico`): gece laciverti bir kare üzerinde, web sitesiyle aynı dili konuşan cyan çentikli gösterge halkası; ucunda amber ve turuncu sinyal çentiği ve ortada ibre. Derlenince masaüstündeki `FpsOverlay.exe`, görev çubuğu ve pencere simgesi olarak kullanılır. İkonu yeniden üretmek için `tools/make_icon.py` (Python, Pillow ve numpy gerekir): `python tools/make_icon.py <çıktı klasörü>`.
- **Tepsi simgesi:** uygulama açılınca sağ alttaki gizli simgeler okunda (^) görünür; oradan görev çubuğuna sürükleyerek sabitleyebilirsin.
  - **Sol tık:** ana pencereyi aç / gizle.
  - **Sağ tık:** küçük cam pencere. Başlıkta oyun varken canlı FPS (renkli) görünür. Göstergeyi başlat/durdur, konum, saydamlık, boyut, görünecek gruplar, tıklamayı geçir, ana pencereyi göster/gizle ve Çıkış. Pencere ana uygulamanın arka plan moduna (cam, gradyan, düz, görsel) uyar; dışına tıklayınca veya Esc ile kapanır.
- Pencereyi **X ile kapatınca** uygulama tepsiye iner ve arka planda çalışmaya devam eder (Ayarlar > Genel'den kapatılabilir). Tamamen çıkmak için tepsi penceresindeki **Çıkış**.
- Uygulama tepsideyken masaüstü simgesine tekrar tıklarsan yeni kopya açılmaz, çalışan kopyanın penceresi öne gelir.
- **Windows ile başlat** açıksa uygulama oturum açılışında pencere açmadan doğrudan tepside başlar.

## Ayarlar

Sol menünün altındaki **Ayarlar** sekmesinden:

- **Vurgu rengi:** 6 hazır renk; seçince uygulama genelinde anında uygulanır, `settings.json` içinde `AccentColor` olarak saklanır.
- **Arka plan:** Cam (masaüstünü bulanıklaştıran akrilik), Gradyan, Düz, kendi görselin veya **Sıvı cam**: uygulamanın kendi arka planı kalkar; pencerenin arkasındaki gerçek masaüstü yakalanır ve üç oval cam panel onu kenarlarında bükerek gösterir (renk ayrışması ve kenar ışığıyla). Panel dışında masaüstü olduğu gibi görünür. Ayarlardan *Bükme gücü* ve *Ovallik* değiştirilir, *Cam yoğunluğu* camın koyuluğunu belirler. Pencere kendini yakalamadan çıkarılır (Windows 10 sürüm 2004+), bu yüzden bu modda ekran görüntüsü/kayıtta görünmez. Efekt ekran kartında çalışır ve `d3dcompiler_47.dll` ile derlenir; olmazsa Ayarlar'da neden yazar, ayrıntı `%TEMP%\fpsoverlay-sivi-cam-hata.txt` dosyasına kaydedilir ve gradyan gösterilir. Tepsi penceresi gradyan kullanır.
- **Genel:** Windows ile başlat (Görev Zamanlayıcı görevi olarak, yönetici izniyle onay istemeden), açılışta göstergeyi başlat, pencereyi her zaman üstte tut.
- **Veri:** kayıt klasörünü aç, tüm ayarları sıfırla.

Cam efekti Windows'ta *Kişiselleştirme > Renkler > Saydamlık efektleri* açıkken çalışır; kapalıysa veya desteklenmiyorsa gradyan arka plana düşülür.

## Ölçüm doğruluğu

| Değer | Kaynak |
|---|---|
| FPS, kare süresi | ETW (DXGI Present) olaylarının gerçek zaman damgaları; son 1 sn penceresi |
| %1 düşük FPS | Son 10 sn kare sürelerinin %99'luk dilimi |
| CPU kullanımı | Windows "Processor Utility" sayacı (Görev Yöneticisi ile aynı) |
| RAM | Windows GlobalMemoryStatusEx (Görev Yöneticisi "Kullanımda" ile aynı) |
| Sıcaklık, saat, GPU yükü/gücü/VRAM | LibreHardwareMonitor sensörleri |

Bir sensör okunamazsa kartta **Yok** yazar, uydurma değer gösterilmez. Şüphe olursa **İzleme → Sensör raporunu kaydet** ile masaüstüne ham sensör dökümü alınır.

## Bilinen sınırlar

- FPS, uygulamanın ekrana gönderdiği kareleri sayar. Sürücü düzeyinde kare üretimi (ör. AFMF) ek kareleri göstermez.
- Oyun **tam ekran (exclusive)** modundaysa gösterge görünmez. "Kenarlıksız pencere" modunu kullan.
- Saf Vulkan/OpenGL oyunlarında FPS görünmeyebilir (DXGI dışı).
- Sensör desteği donanıma ve sürücüye göre değişir.
- Anti-cheat'li çevrimiçi oyunlarda sensör sürücüsü yükleyen programlar sorun çıkarabilir. Önce çevrimdışı dene.

## Yapı

- `ControlWindow` / `MetricCard`: kontrol paneli ve kartlar
- `OverlayWindow`: köşedeki gösterge (dikey / yatay şerit, kare süresi çizgisi)
- `Accent.cs`: vurgu rengi (canlı değişen kaynaklar)
- `CommandPalette.cs`: `Ctrl+K` komut paleti
- `Monitors/SamplingService.cs`: ölçüm zamanlayıcıları, geçmiş, CSV kaydı
- `Monitors/FpsMonitor.cs`: ETW ile kare zamanlaması ve oturum için kare süresi sayaçları
- `Monitors/GameScanner.cs`: bilgisayardaki oyunları tarayan sistem (Steam/Epic/GOG/Ubisoft/EA, kısayollar, klasörler)
- `SafeIO.cs`: JSON dosyalarını geçici dosya + yedekle güvenli yazma/okuma
- `Monitors/SessionTracker.cs`: oturum özeti, `sessions.json` kaydı ve metin biçimleri
- `Monitors/SessionTracker.cs` içinde ayrıca `GameStore`: oyun başına toplamlar (`games.json`)
- `HotkeyService.cs`: genel kısayol tuşu
- `Monitors/HardwareMonitor.cs`: CPU/GPU/RAM okuma
- `Metrics.cs`, `Settings.cs` (oyun profilleri dahil)

## Geliştirici notları

- **Hata günlüğü:** `%AppData%\FpsOverlay\hata.log`. Ayar/oturum dosyası yazma, sensör açma ve tarama gibi sessiz geçilen hatalar da buraya düşer (aynı hata 30 sn içinde tekrar yazılmaz, dosya 512 KB'ı geçince sıfırlanır).
- **Testler:** `dotnet test FpsOverlay.Tests` (xUnit). `FrameStats` (ortalama / %1 düşük FPS) ve `SafeIO` (atomik yazma, yedekten kurtarma) kapsanır.
- **Kod yapısı:** `ControlWindow` kısmi sınıflara bölünmüştür: `.xaml.cs` (iskelet, kartlar, sekmeler, gösterge), `.Appearance.cs` (arka plan, vurgu rengi, cam ön ayarları), `.Games.cs` (oyunlar), `.Sessions.cs` (oturum özeti, veri), `.NavTrail.cs` (menü ışık izi), `.Views.cs`, `.Liquid.cs`, `.Shot.cs`, `.Support.cs`.
