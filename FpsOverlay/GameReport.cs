using FpsOverlay.Monitors;

namespace FpsOverlay;

/// <summary>Bir değerlendirmenin iyi/kötü düzeyi; arayüzde renge çevrilir.</summary>
public enum Tone { Good, Info, Warn, Bad }

public record Grade(string Text, Tone Tone);

/// <summary>Oyun sayfasındaki yorum satırı: kısa başlık ve açıklama.</summary>
public record Insight(Tone Tone, string Title, string Text);

/// <summary>
/// Bir oyunun toplanmış ölçümlerinden performans derecesi ve okunabilir yorumlar üretir.
/// Yorumlar kural tabanlıdır (eşikler aşağıda); ölçülen değerlerin dışında tahmin yürütmez.
/// </summary>
public static class GameReport
{
    private static string N(double v, string f = "0") => v.ToString(f, Fmt.Tr);

    /// <summary>
    /// Ortalama FPS ve %1 düşük FPS'e göre genel derece.
    /// Mükemmel: ort ≥ 90 ve %1 düşük ≥ 60 · İyi: ort ≥ 57 ve %1 düşük ≥ 40 · Sınırda: ort ≥ 40 · Zayıf: altı.
    /// 57: 60 Hz V-Sync / FPS sınırında ortalama 59,x çıkar; bu akıcı oyun "sınırda" sayılmasın.
    /// %1 düşük değeri yoksa yalnızca ortalamaya bakılır.
    /// </summary>
    public static Grade Rate(double? avg, double? low1)
    {
        if (avg is not { } a) return new Grade("Veri yok", Tone.Info);

        bool Meets(double avgMin, double lowMin) => a >= avgMin && (low1 is not { } l || l >= lowMin);

        if (Meets(90, 60)) return new Grade("Mükemmel", Tone.Good);
        if (Meets(57, 40)) return new Grade("İyi", Tone.Good);
        if (a >= 40) return new Grade("Sınırda", Tone.Warn);
        return new Grade("Zayıf", Tone.Bad);
    }

    /// <param name="recent">Bu oyunun oturumları, en yenisi başta.</param>
    /// <param name="singleSession">Tek bir oturumun yorumu: oturumlar arası karşılaştırma ve "veri az" notu eklenmez.</param>
    public static List<Insight> Build(GameRecord r, double cpuWarn, double gpuWarn, bool warnEnabled,
                                      double? vramTotalGb, List<SessionSummary> recent, bool singleSession = false)
    {
        var list = new List<Insight>();
        double? avg = r.AvgFps(), low1 = r.AvgLow1Fps(), cpu = r.AvgCpuLoad(), gpu = r.AvgGpuLoad();

        // 1) Akıcılık
        if (avg is { } a)
        {
            if (a >= 120)
                list.Add(new(Tone.Good, "Çok akıcı", $"Ortalama {N(a)} FPS: yüksek yenileme hızlı bir monitörde bile rahat çalışıyor."));
            else if (a >= 90)
                list.Add(new(Tone.Good, "Akıcı", $"Ortalama {N(a)} FPS: 60 FPS hedefinin rahatça üzerinde."));
            else if (a >= 60)
                list.Add(new(Tone.Good, "Rahat oynanıyor", $"Ortalama {N(a)} FPS: 60 FPS hedefini karşılıyor."));
            else if (a >= 57)
                list.Add(new(Tone.Good, "60 FPS'e çok yakın",
                    $"Ortalama {N(a)} FPS: 60 FPS sınırında akıcı. V-Sync ya da oyun içi FPS sınırı 60'ta tutuyor olabilir."));
            else if (a >= 50)
                list.Add(new(Tone.Warn, "60 FPS'in hemen altında",
                    $"Ortalama {N(a)} FPS. Grafik ayarlarını bir kademe düşürmek ya da FSR/DLSS gibi ölçekleme açmak 60 FPS'i yakalatabilir."));
            else if (a >= 30)
                list.Add(new(Tone.Warn, "Akıcılık sınırda",
                    $"Ortalama {N(a)} FPS. Çözünürlüğü düşürmek, ölçekleme (FSR/DLSS) açmak ya da gölge ve efekt ayarlarını azaltmak belirgin fark yaratır."));
            else
                list.Add(new(Tone.Bad, "Kare hızı düşük",
                    $"Ortalama {N(a)} FPS: oyun akıcı çalışmıyor. Önce çözünürlüğü ve genel kalite ayarını düşürmeyi dene."));
        }

        // 2) Tutarlılık: %1 düşük FPS ortalamaya ne kadar yakın?
        if (avg is { } av && low1 is { } lo && av > 0)
        {
            double ratio = lo / av;
            if (ratio >= 0.75)
                list.Add(new(Tone.Good, "Kare süreleri tutarlı",
                    $"%1 düşük FPS {N(lo)}, ortalamanın %{N(ratio * 100)}'i: belirgin takılma beklenmiyor."));
            else if (ratio >= 0.5)
                list.Add(new(Tone.Warn, "Hafif dalgalanma",
                    $"%1 düşük FPS {N(lo)} (ortalamanın %{N(ratio * 100)}'i): ara sıra küçük takılmalar hissedilebilir."));
            else
                list.Add(new(Tone.Bad, "Belirgin takılma",
                    $"%1 düşük FPS {N(lo)}, ortalamanın yarısından az. Arka planda çalışan programlar, yetersiz bellek/VRAM ya da sürücü kaynaklı olabilir."));
        }

        // 3) Darboğaz: CPU ve GPU yükü birlikte okunur
        if (cpu is { } c && gpu is { } g)
        {
            if (g >= 90 && c < 85)
                list.Add(new(Tone.Info, "Ekran kartı sınırlıyor",
                    $"GPU yükü %{N(g)}: kare hızını ekran kartı belirliyor. Daha fazla FPS için çözünürlüğü ya da ağır efektleri (gölge, ışık, yansıma) düşür."));
            else if (c >= 80 && g < 75)
                list.Add(new(Tone.Warn, "İşlemci darboğazı olası",
                    $"CPU yükü %{N(c)} iken GPU %{N(g)}: ekran kartı tam kullanılamıyor. Kalabalık sahneleri ve görüş mesafesini azaltmak FPS'i artırabilir."));
            else if (g < 70 && avg is { } fa && fa < 100)
                list.Add(new(Tone.Info, "Ekran kartı tam yüklenmiyor",
                    $"GPU yükü %{N(g)}: kare hızı ekran kartından çok oyun motoruna, tek çekirdeğe bağlı işlemci yüküne ya da bir FPS sınırına bağlı olabilir. Toplam CPU yükü ({N(c)}%) çekirdek başına yükü göstermez."));
            else
                list.Add(new(Tone.Good, "Yük dengeli", $"CPU %{N(c)}, GPU %{N(g)}: belirgin bir darboğaz görünmüyor."));
        }

        // 4) Sıcaklık
        double? ct = r.MaxCpuTemp, gt = r.MaxGpuTemp;
        if (ct != null || gt != null)
        {
            string both = string.Join(" · ", new[]
            {
                ct is { } x ? "CPU " + N(x) + "°C" : null,
                gt is { } y ? "GPU " + N(y) + "°C" : null
            }.Where(s => s != null));

            bool over = warnEnabled && ((ct ?? 0) >= cpuWarn || (gt ?? 0) >= gpuWarn);
            bool near = warnEnabled && ((ct ?? 0) >= cpuWarn - 8 || (gt ?? 0) >= gpuWarn - 8);

            if (over)
                list.Add(new(Tone.Bad, "Yüksek sıcaklık",
                    $"En yüksek {both}: uyarı eşiğini aştı. Kasa havalandırmasını, toz durumunu ve fan eğrisini kontrol et; aşırı ısınma performansı düşürebilir."));
            else if (near)
                list.Add(new(Tone.Warn, "Sıcaklıklar sınıra yakın", $"En yüksek {both}: uyarı eşiğine yaklaşıyor."));
            else
                list.Add(new(Tone.Good, "Sıcaklıklar normal", $"En yüksek {both}."));
        }

        // 5) VRAM
        if (r.MaxVramGb is { } vr && vramTotalGb is { } vt && vt > 0 && vr >= vt * 0.92)
            list.Add(new(Tone.Warn, "Video belleği dolmak üzere",
                $"En yüksek VRAM {N(vr, "0.0")} / {N(vt, "0.0")} GB. Doku kalitesini bir kademe düşürmek takılmaları azaltabilir."));

        // 6) Son oturum önceki oturumlara göre
        var withFps = recent.Where(s => s.AvgFps != null).ToList();
        if (!singleSession && withFps.Count >= 3)
        {
            double latest = withFps[0].AvgFps!.Value;
            double before = withFps.Skip(1).Average(s => s.AvgFps!.Value);
            if (before > 0 && latest < before * 0.9)
                list.Add(new(Tone.Warn, "Son oturumda FPS düştü",
                    $"Son oturum ortalaması {N(latest)} FPS, öncekilerin ortalaması {N(before)} FPS. Sürücü ya da oyun güncellemesi, arka plan yükü ya da ısınma etkili olabilir."));
            else if (before > 0 && latest > before * 1.1)
                list.Add(new(Tone.Good, "Son oturumda FPS arttı",
                    $"Son oturum ortalaması {N(latest)} FPS, öncekilerin ortalaması {N(before)} FPS."));
        }

        // 7) Veri güveni
        if (!singleSession && r.TotalSec < 600)
            list.Add(new(Tone.Info, "Veri az",
                $"Toplam yalnızca {SessionFormat.Duration(r.TotalSec)} ölçüldü. Daha uzun oynadıkça yorumlar kesinleşir."));

        return list;
    }
}
