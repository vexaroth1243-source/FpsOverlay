using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace FpsOverlay.Monitors;

/// <summary>Taramada bulunan bir oyun.</summary>
public sealed class FoundGame
{
    /// <summary>Görünen ad (ör. "Cyberpunk 2077").</summary>
    public string Name { get; init; } = "";

    /// <summary>Süreç adı (.exe uzantısız). Ölçüm ve kütüphane bununla eşleşir.</summary>
    public string Process { get; init; } = "";

    /// <summary>Kaynak: Steam, Epic, GOG, Ubisoft, EA, Masaüstü, Başlat menüsü, Klasör.</summary>
    public string Source { get; set; } = "";

    /// <summary>Exe'nin tam yolu (bilgi amaçlı).</summary>
    public string ExePath { get; init; } = "";

    /// <summary>Başlatıcıdan (Steam/Epic/GOG...) geldiyse true; kesin oyundur. Klasör tahmini false.</summary>
    public bool Certain { get; init; }
}

/// <summary>
/// Bilgisayardaki oyunları bulur: Steam, Epic, GOG, Ubisoft Connect, EA app kayıtları,
/// masaüstü / başlat menüsü kısayolları ve tüm sürücülerdeki yaygın oyun klasörleri.
/// Arka plan iş parçacığında çalıştırılmalıdır.
/// </summary>
public static class GameScanner
{
    // Oyun exe'si sayılmayacak dosya adı parçaları
    private static readonly string[] BadExeParts =
    {
        "unins", "uninst", "setup", "install", "redist", "vcredist", "vc_redist", "dxsetup", "dotnet",
        "crashhandler", "crashreport", "crashpad", "unitycrash", "bugreport", "errorreporter",
        "easyanticheat", "eac_", "beclient", "battleye", "launcher_helper", "cefsubprocess",
        "webhelper", "updater", "patcher", "config", "benchmark", "support", "cleanup", "helper",
        "notification_helper", "oalinst", "physx", "7z", "ue4prereq", "ueprereq", "dxwebsetup", "wmplayer"
    };

    // Klasör taramasında bu klasörlere hiç girilmez
    private static readonly string[] SkipDirs =
    {
        "windows", "$recycle.bin", "system volume information", "programdata", "appdata", "node_modules",
        "_commonredist", "redist", "redistributables", "directx", "vcredist", "__installer", "installer",
        "engine", "crashreportclient", "mono", "monobleedingedge", "il2cpp", "d3d12", "bin_support"
    };

    // Oyun klasörü olabilecek ortak adlar (her sürücünün kökünde ve Program Files içinde aranır)
    private static readonly string[] GameRootNames =
    {
        "Games", "Game", "Oyunlar", "Oyun", "SteamLibrary", "Steam Library", "XboxGames", "Epic Games",
        "GOG Games", "GOG Galaxy\\Games", "Ubisoft Game Launcher\\games", "EA Games", "Riot Games",
        "Battle.net", "Origin Games", "Program Files\\Epic Games", "Program Files (x86)\\Steam\\steamapps\\common",
        "Program Files\\Steam\\steamapps\\common", "Program Files (x86)\\GOG Galaxy\\Games",
        "Program Files (x86)\\Ubisoft\\Ubisoft Game Launcher\\games", "Program Files\\EA Games",
        "Program Files (x86)\\Origin Games", "Program Files\\Ubisoft\\Ubisoft Game Launcher\\games"
    };

    // Uninstall kaydında "oyun" izi veren yayıncı/başlatıcı yolları
    private static readonly string[] GameHints =
    {
        "\\steamapps\\", "\\epic games\\", "\\gog galaxy\\games\\", "\\gog games\\", "\\ubisoft game launcher\\games\\",
        "\\ea games\\", "\\origin games\\", "\\xboxgames\\", "\\riot games\\", "\\games\\", "\\oyunlar\\"
    };

    /// <summary>Tüm kaynakları tarar; aynı süreç adı bir kez döner. İptal edilirse o ana kadar bulunanları verir.</summary>
    public static List<FoundGame> Scan(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var all = new List<FoundGame>();

        void Run(string label, Func<IEnumerable<FoundGame>> source)
        {
            if (ct.IsCancellationRequested) return;
            progress?.Report(label);
            try { all.AddRange(source()); }
            catch (Exception exc) { App.LogError("Oyun taraması: kaynak okunamadı", exc); /* o kaynak okunamadı: diğerlerine devam */ }
        }

        Run("Steam taranıyor…", ScanSteam);
        Run("Epic Games taranıyor…", ScanEpic);
        Run("GOG taranıyor…", ScanGog);
        Run("Ubisoft Connect taranıyor…", ScanUbisoft);
        Run("EA app taranıyor…", ScanEa);
        Run("Masaüstü ve Başlat menüsü taranıyor…", ScanShortcuts);
        Run("Kurulu programlar taranıyor…", ScanUninstallEntries);
        Run("Oyun klasörleri taranıyor…", () => ScanFolders(ct));

        // Aynı süreç adı: kesin kaynaklı (başlatıcı) olan kazanır; sonra ilk bulunan
        var result = new Dictionary<string, FoundGame>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in all.OrderByDescending(x => x.Certain))
        {
            if (string.IsNullOrWhiteSpace(g.Process) || SamplingService.IsNotGame(g.Process)) continue;
            result.TryAdd(g.Process, g);
        }

        return result.Values
            .OrderByDescending(x => x.Certain)
            .ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    // ------------------------------------------------------------------ Steam

    private static IEnumerable<FoundGame> ScanSteam()
    {
        var libraries = new List<string>();

        string? steamPath = null;
        foreach (var (hive, sub, val) in new[]
        {
            (Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
            (Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath")
        })
        {
            try
            {
                using var k = hive.OpenSubKey(sub);
                if (k?.GetValue(val) is string s && Directory.Exists(s)) { steamPath = s; break; }
            }
            catch (Exception exc) { App.LogError("Oyun taraması", exc); }
        }

        if (steamPath != null)
        {
            libraries.Add(Path.Combine(steamPath, "steamapps"));

            // libraryfolders.vdf içindeki "path" satırları (diğer sürücülerdeki kütüphaneler)
            string vdf = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf))
            {
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                {
                    string p = m.Groups[1].Value.Replace("\\\\", "\\");
                    libraries.Add(Path.Combine(p, "steamapps"));
                }
            }
        }

        foreach (var lib in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(lib)) continue;
            foreach (var acf in Directory.EnumerateFiles(lib, "appmanifest_*.acf"))
            {
                string text;
                try { text = File.ReadAllText(acf); } catch { continue; }

                string? name = Vdf(text, "name");
                string? dir = Vdf(text, "installdir");
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(dir)) continue;
                if (IsSteamTool(name)) continue;

                string full = Path.Combine(lib, "common", dir);
                var exe = FindMainExe(full);
                if (exe == null) continue;

                yield return Make(name, exe, "Steam", certain: true);
            }
        }
    }

    private static string? Vdf(string text, string key)
    {
        var m = Regex.Match(text, "\"" + key + "\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    // Steam'in oyun olmayan kurulumları (Proton, runtime, SDK...)
    private static bool IsSteamTool(string name) =>
        name.StartsWith("Steamworks", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Steam Linux Runtime", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Proton", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Redistributable", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Dedicated Server", StringComparison.OrdinalIgnoreCase)
        || name.Contains(" SDK", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Wallpaper Engine", StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------- Epic

    private static IEnumerable<FoundGame> ScanEpic()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(dir)) yield break;

        foreach (var file in Directory.EnumerateFiles(dir, "*.item"))
        {
            string? name = null, install = null, launch = null;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var r = doc.RootElement;
                name = Str(r, "DisplayName");
                install = Str(r, "InstallLocation");
                launch = Str(r, "LaunchExecutable");
                // DLC ve eklentiler "AppName" farklı ama "MainGameAppName" ile ana oyuna bağlanır; ana oyunu al
                if (r.TryGetProperty("MainGameAppName", out var mg) && r.TryGetProperty("AppName", out var an)
                    && mg.GetString() != an.GetString()) continue;
            }
            catch { continue; }

            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(install)) continue;

            string? exe = null;
            if (!string.IsNullOrWhiteSpace(launch))
            {
                string p = Path.Combine(install, launch);
                if (File.Exists(p)) exe = p;
            }
            exe ??= FindMainExe(install);
            if (exe == null) continue;

            yield return Make(name!, exe, "Epic", certain: true);
        }
    }

    private static string? Str(JsonElement e, string prop) =>
        e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    // -------------------------------------------------------------------- GOG

    private static IEnumerable<FoundGame> ScanGog()
    {
        using var root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games")
                         ?? Registry.LocalMachine.OpenSubKey(@"SOFTWARE\GOG.com\Games");
        if (root == null) yield break;

        foreach (var id in root.GetSubKeyNames())
        {
            using var k = root.OpenSubKey(id);
            if (k == null) continue;
            string? name = k.GetValue("gameName") as string;
            string? path = k.GetValue("path") as string;
            string? exe = k.GetValue("exe") as string;
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path)) continue;

            string? main = !string.IsNullOrWhiteSpace(exe) && File.Exists(exe) ? exe : FindMainExe(path);
            if (main == null) continue;
            yield return Make(name!, main, "GOG", certain: true);
        }
    }

    // ---------------------------------------------------------------- Ubisoft

    private static IEnumerable<FoundGame> ScanUbisoft()
    {
        using var root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs")
                         ?? Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Ubisoft\Launcher\Installs");
        if (root == null) yield break;

        foreach (var id in root.GetSubKeyNames())
        {
            using var k = root.OpenSubKey(id);
            if (k?.GetValue("InstallDir") is not string dir || !Directory.Exists(dir)) continue;

            var exe = FindMainExe(dir);
            if (exe == null) continue;
            string name = new DirectoryInfo(dir.TrimEnd('\\', '/')).Name;
            yield return Make(name, exe, "Ubisoft", certain: true);
        }
    }

    // --------------------------------------------------------------------- EA

    private static IEnumerable<FoundGame> ScanEa()
    {
        foreach (var path in new[] { @"SOFTWARE\WOW6432Node\EA Games", @"SOFTWARE\EA Games" })
        {
            using var root = Registry.LocalMachine.OpenSubKey(path);
            if (root == null) continue;

            foreach (var sub in root.GetSubKeyNames())
            {
                using var k = root.OpenSubKey(sub);
                string? dir = k?.GetValue("Install Dir") as string;
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;

                var exe = FindMainExe(dir);
                if (exe == null) continue;
                yield return Make(sub, exe, "EA", certain: true);
            }
        }
    }

    // ------------------------------------------------------ Masaüstü / Başlat

    private static IEnumerable<FoundGame> ScanShortcuts()
    {
        var places = new List<(string Dir, string Label)>
        {
            (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Masaüstü"),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "Masaüstü"),
            (Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Başlat menüsü"),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Başlat menüsü")
        };

        foreach (var (dir, label) in places)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;

            // Başlat menüsünde çok kısayol var: 3 seviye derine in, yalnız .lnk
            var files = EnumerateFilesSafe(dir, "*.lnk", maxDepth: 3);
            foreach (var lnk in files)
            {
                string? target = ResolveShortcut(lnk);
                if (string.IsNullOrWhiteSpace(target)
                    || !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    || !File.Exists(target)) continue;

                string exeName = Path.GetFileNameWithoutExtension(target);
                if (IsBadExe(exeName) || SamplingService.IsNotGame(exeName)) continue;

                // Başlat menüsünden yalnız oyun yoluna benzeyenleri al; masaüstünde yol şartı gevşek
                bool inGamePath = LooksLikeGamePath(target);
                bool bigEnough = new FileInfo(target).Length > 10_000_000;
                if (label == "Başlat menüsü" ? !inGamePath : !(inGamePath || (bigEnough && !IsSystemPath(target))))
                    continue;

                string name = Path.GetFileNameWithoutExtension(lnk);
                yield return Make(name, target, label, certain: inGamePath);
            }

            // Masaüstündeki Steam .url kısayolları: steam://rungameid/<id>
            if (label == "Masaüstü")
            {
                foreach (var url in EnumerateFilesSafe(dir, "*.url", maxDepth: 1))
                {
                    string? exe = ResolveUrlIcon(url);
                    if (exe == null) continue;
                    string name = Path.GetFileNameWithoutExtension(url);
                    string proc = Path.GetFileNameWithoutExtension(exe);
                    if (IsBadExe(proc)) continue;
                    yield return Make(name, exe, "Masaüstü", certain: true);
                }
            }
        }
    }

    /// <summary>.lnk hedefini WScript.Shell ile çözer (ek paket gerekmez).</summary>
    private static string? ResolveShortcut(string lnk)
    {
        try
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return null;
            dynamic shell = Activator.CreateInstance(t)!;
            try
            {
                dynamic sc = shell.CreateShortcut(lnk);
                string? target = sc.TargetPath;
                return string.IsNullOrWhiteSpace(target) ? null : target;
            }
            finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject((object)shell); }
        }
        catch { return null; }
    }

    /// <summary>Steam/Epic .url kısayolunun IconFile satırı oyunun exe'sini gösterir.</summary>
    private static string? ResolveUrlIcon(string url)
    {
        try
        {
            foreach (var line in File.ReadLines(url))
            {
                if (!line.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase)) continue;
                string p = line["IconFile=".Length..].Trim();
                if (p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(p)) return p;
            }
        }
        catch { }
        return null;
    }

    // ------------------------------------------------- Kurulu programlar (Uninstall)

    private static IEnumerable<FoundGame> ScanUninstallEntries()
    {
        var roots = new (RegistryKey Hive, string Path)[]
        {
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")
        };

        foreach (var (hive, path) in roots)
        {
            using var root = hive.OpenSubKey(path);
            if (root == null) continue;

            foreach (var sub in root.GetSubKeyNames())
            {
                using var k = root.OpenSubKey(sub);
                string? name = k?.GetValue("DisplayName") as string;
                string? loc = k?.GetValue("InstallLocation") as string;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(loc)) continue;

                loc = loc.Trim().Trim('"');
                if (!Directory.Exists(loc) || !LooksLikeGamePath(loc + "\\") || IsSystemPath(loc)) continue;

                var exe = FindMainExe(loc);
                if (exe == null) continue;
                yield return Make(name, exe, "Kurulu programlar", certain: true);
            }
        }
    }

    // -------------------------------------------------------- Klasör taraması

    private static IEnumerable<FoundGame> ScanFolders(CancellationToken ct)
    {
        var roots = new List<string>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
            foreach (var name in GameRootNames)
            {
                string p = Path.Combine(drive.RootDirectory.FullName, name);
                if (Directory.Exists(p)) roots.Add(p);
            }
        }

        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string[] subs;
            try { subs = Directory.GetDirectories(root); }
            catch { continue; }

            foreach (var dir in subs)
            {
                if (ct.IsCancellationRequested) yield break;
                string folder = Path.GetFileName(dir);
                if (SkipDirs.Contains(folder, StringComparer.OrdinalIgnoreCase)) continue;

                var exe = FindMainExe(dir);
                if (exe == null) continue;
                yield return Make(folder, exe, "Klasör", certain: false);
            }
        }
    }

    // ---------------------------------------------------------------- Yardımcılar

    private static FoundGame Make(string name, string exePath, string source, bool certain) => new()
    {
        Name = CleanName(name),
        Process = Path.GetFileNameWithoutExtension(exePath),
        Source = source,
        ExePath = exePath,
        Certain = certain
    };

    private static string CleanName(string n)
    {
        n = n.Trim();
        // Kısayol adlarındaki " - Kısayol" gibi ekleri at
        n = Regex.Replace(n, @"\s*-\s*(Kısayol|Shortcut)$", "", RegexOptions.IgnoreCase);
        return n.Length == 0 ? "Bilinmeyen oyun" : n;
    }

    private static bool IsBadExe(string nameNoExt)
    {
        string n = nameNoExt.ToLowerInvariant();
        foreach (var bad in BadExeParts)
            if (n.Contains(bad)) return true;
        return false;
    }

    private static bool LooksLikeGamePath(string path)
    {
        string p = path.ToLowerInvariant();
        foreach (var hint in GameHints)
            if (p.Contains(hint)) return true;
        return false;
    }

    private static bool IsSystemPath(string path)
    {
        string p = path.ToLowerInvariant();
        return p.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows).ToLowerInvariant())
            || p.Contains("\\windowsapps\\microsoft.")
            || p.Contains("\\microsoft office")
            || p.Contains("\\common files\\");
    }

    /// <summary>
    /// Bir oyun klasöründeki ana exe'yi seçer. Önce "-Shipping.exe" (Unreal oyunlarının gerçek süreci),
    /// yoksa en büyük uygun exe. 4 seviyeye kadar iner; yükleyici/çökme raporlayıcı vb. atlanır.
    /// </summary>
    internal static string? FindMainExe(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return null;

        string? best = null;
        long bestSize = 0;
        string? shipping = null;
        long shippingSize = 0;

        foreach (var exe in EnumerateFilesSafe(dir, "*.exe", maxDepth: 4, skipDirs: true))
        {
            string name = Path.GetFileNameWithoutExtension(exe);
            if (IsBadExe(name)) continue;

            long size;
            try { size = new FileInfo(exe).Length; } catch { continue; }
            if (size < 300_000) continue;   // çok küçük: büyük ihtimalle yardımcı program

            if (name.EndsWith("-Shipping", StringComparison.OrdinalIgnoreCase) && size > shippingSize)
            {
                shipping = exe;
                shippingSize = size;
            }
            if (size > bestSize)
            {
                best = exe;
                bestSize = size;
            }
        }

        return shipping ?? best;
    }

    /// <summary>İzin hatalarını yutarak, derinlik sınırlı dosya sayımı.</summary>
    private static IEnumerable<string> EnumerateFilesSafe(string dir, string pattern, int maxDepth, bool skipDirs = false)
    {
        var stack = new Stack<(string Path, int Depth)>();
        stack.Push((dir, 0));

        while (stack.Count > 0)
        {
            var (cur, depth) = stack.Pop();

            string[] files = Array.Empty<string>();
            try { files = Directory.GetFiles(cur, pattern); } catch { }
            foreach (var f in files) yield return f;

            if (depth >= maxDepth) continue;

            string[] subs = Array.Empty<string>();
            try { subs = Directory.GetDirectories(cur); } catch { }
            foreach (var s in subs)
            {
                if (skipDirs && SkipDirs.Contains(Path.GetFileName(s), StringComparer.OrdinalIgnoreCase)) continue;
                stack.Push((s, depth + 1));
            }
        }
    }
}
