using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace OtoEkranKayit;

/// <summary>
/// Adım paketlerini (adimlar.md + shots) "teslim klasörüne" kopyalar. Teslim klasörü genellikle
/// Google Drive masaüstü uygulamasının eşitlediği bir klasördür; Claude paketleri oradan okur.
/// Ayrıca bir "envanter" (hangi bilgisayardan, hangi gün, hangi görev, kaç olay) çıkarır.
/// </summary>
internal static class Packages
{
    public const string DoneMarker = ".teslim";
    static readonly object Gate = new();

    static readonly JsonSerializerOptions JsonIndented = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string MachineDir(AppSettings s) =>
        Path.Combine(s.DeliveryFolder, Paths.PcFolderName(s));

    public static bool DeliveryConfigured(AppSettings s) => !string.IsNullOrWhiteSpace(s.DeliveryFolder);

    /// <summary>
    /// Teslim klasörü boşsa ve Google Drive bulunduysa Drive içindeki teslim klasörünü ayara yazar.
    /// Değişiklik olduysa true döner (çağıran kaydeder).
    /// </summary>
    public static bool TryAutoDrive(AppSettings s)
    {
        if (!s.DeliveryAutoDrive || DeliveryConfigured(s)) return false;
        var p = Paths.DriveDeliveryPath();
        if (p == null) return false;
        s.DeliveryFolder = p;
        Log.Info("Google Drive bulundu, teslim klasörü ayarlandı: " + p);
        return true;
    }

    /// <summary>Kapanmış oturumları, videoları teslim eder; envanteri günceller. Hatalar günlüğe yazılır.</summary>
    public static void Run(AppSettings s)
    {
        lock (Gate)
        {
            try
            {
                if (DeliveryConfigured(s))
                {
                    Directory.CreateDirectory(MachineDir(s));
                    WriteReadme(s);
                    int n = DeliverPending(s);
                    if (s.DeliverVideos) DeliverVideos(s);
                    if (n > 0 || !File.Exists(Path.Combine(MachineDir(s), "envanter.md"))) WriteInventory(s);
                    WriteStatus(s, n > 0);
                }
                CleanupOld(s);
                EnforceSizeCap(s);
            }
            catch (Exception ex)
            {
                Log.Warn("Paket teslimi hatası: " + ex.Message);
            }
        }
    }

    static IEnumerable<string> ClosedSessionFolders(AppSettings s)
    {
        var root = Paths.StepsRoot(s);
        if (!Directory.Exists(root)) yield break;
        foreach (var day in Directory.GetDirectories(root))
        {
            foreach (var sess in Directory.GetDirectories(day))
            {
                if (File.Exists(Path.Combine(sess, "oturum.json"))) yield return sess;
            }
        }
    }

    static int DeliverPending(AppSettings s)
    {
        int count = 0;
        foreach (var sess in ClosedSessionFolders(s).ToList())
        {
            if (File.Exists(Path.Combine(sess, DoneMarker))) continue;
            try
            {
                string day = Path.GetFileName(Path.GetDirectoryName(sess)!);
                string dest = Path.Combine(MachineDir(s), day, Path.GetFileName(sess));
                CopyDir(sess, dest);
                File.WriteAllText(Path.Combine(sess, DoneMarker), DateTime.Now.ToString("s"));
                count++;
                Log.Info("Adım paketi teslim edildi: " + dest);
            }
            catch (Exception ex)
            {
                Log.Warn($"Paket teslim edilemedi ({Path.GetFileName(sess)}): {ex.Message}");
            }
        }
        return count;
    }

    static void CopyDir(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.GetFiles(src))
        {
            if (Path.GetFileName(f) == DoneMarker) continue;
            string target = Path.Combine(dst, Path.GetFileName(f));
            // oturum.json en son yazılsın: teslim klasöründe varsa paket eksiksiz demektir
            if (Path.GetFileName(f) == "oturum.json") continue;
            File.Copy(f, target, true);
        }
        foreach (var d in Directory.GetDirectories(src))
            CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
        var meta = Path.Combine(src, "oturum.json");
        if (File.Exists(meta)) File.Copy(meta, Path.Combine(dst, "oturum.json"), true);
    }

    // ------------------------------------------------------------------
    // Videolar
    // ------------------------------------------------------------------

    static string VideoListFile => Path.Combine(Paths.DataDir, "video-teslim.txt");

    static void DeliverVideos(AppSettings s)
    {
        if (!Directory.Exists(s.OutputFolder)) return;
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try { if (File.Exists(VideoListFile)) foreach (var l in File.ReadAllLines(VideoListFile)) done.Add(l.Trim()); } catch { }

        var dest = Path.Combine(MachineDir(s), "videolar");
        foreach (var f in Directory.GetFiles(s.OutputFolder, Paths.FilePrefix + "*.mp4"))
        {
            var name = Path.GetFileName(f);
            if (name.EndsWith(Paths.RecExt, StringComparison.OrdinalIgnoreCase)) continue;
            if (done.Contains(name)) continue;
            if ((DateTime.Now - File.GetLastWriteTime(f)).TotalSeconds < 90) continue; // henüz yazılıyor olabilir
            try
            {
                Directory.CreateDirectory(dest);
                File.Copy(f, Path.Combine(dest, name), true);
                File.AppendAllText(VideoListFile, name + Environment.NewLine);
                Log.Info("Video teslim edildi: " + name);
            }
            catch (Exception ex)
            {
                Log.Warn($"Video teslim edilemedi ({name}): {ex.Message}");
                break;
            }
        }
    }

    // ------------------------------------------------------------------
    // Envanter
    // ------------------------------------------------------------------

    static List<SessionInfo> ReadDelivered(AppSettings s)
    {
        var list = new List<SessionInfo>();
        var dir = MachineDir(s);
        if (!Directory.Exists(dir)) return list;
        foreach (var day in Directory.GetDirectories(dir))
        {
            foreach (var sess in Directory.GetDirectories(day))
            {
                var meta = Path.Combine(sess, "oturum.json");
                if (!File.Exists(meta)) continue;
                try
                {
                    var si = JsonSerializer.Deserialize<SessionInfo>(File.ReadAllText(meta));
                    if (si != null) list.Add(si);
                }
                catch { }
            }
        }
        return list.OrderBy(x => x.Start).ToList();
    }

    public static void WriteInventory(AppSettings s)
    {
        var all = ReadDelivered(s);
        var sb = new StringBuilder();
        sb.AppendLine($"# Envanter — {Paths.PcDisplayName(s)}");
        sb.AppendLine();
        sb.AppendLine($"Güncelleme: {DateTime.Now:yyyy-MM-dd HH:mm:ss} · Uygulama sürümü: {Paths.Version}");
        sb.AppendLine();
        sb.AppendLine($"Toplam: {all.Count} oturum, {all.Select(a => a.Date).Distinct().Count()} gün, " +
                      $"{all.Sum(a => a.Events)} olay, {all.Sum(a => a.Notes)} not.");
        sb.AppendLine();
        sb.AppendLine("Her oturum `<gün>/<saat>_<görev>/` klasöründedir; içinde `adimlar.md` (okunacak ana dosya), `adimlar.jsonl`, `oturum.json`, `shots/` bulunur.");
        sb.AppendLine();

        foreach (var g in all.GroupBy(a => a.Date).OrderByDescending(g => g.Key))
        {
            sb.AppendLine($"## {g.Key}");
            sb.AppendLine();
            sb.AppendLine("| Saat | Süre | Görev | Olay | Tık | Yazı | Not | Klasör |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|");
            foreach (var a in g.OrderBy(x => x.Start))
            {
                var dur = a.End - a.Start;
                string d = dur.TotalMinutes >= 1 ? $"{(int)dur.TotalMinutes} dk" : $"{(int)dur.TotalSeconds} sn";
                string task = string.IsNullOrEmpty(a.Task) ? "—" : a.Task.Replace("|", "/");
                sb.AppendLine($"| {a.Start:HH:mm} | {d} | {task} | {a.Events} | {a.Clicks} | {a.Typings} | {a.Notes} | `{g.Key}/{a.Folder}` |");
            }
            sb.AppendLine();
        }

        var tasks = all.Where(a => !string.IsNullOrEmpty(a.Task))
            .GroupBy(a => a.Task, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count()).ToList();
        if (tasks.Count > 0)
        {
            sb.AppendLine("## Görevlere göre özet");
            sb.AppendLine();
            foreach (var t in tasks)
                sb.AppendLine($"- **{t.Key}** — {t.Count()} oturum, {t.Sum(a => a.Events)} olay, {t.Sum(a => a.Notes)} not");
            sb.AppendLine();
        }

        var dir = MachineDir(s);
        File.WriteAllText(Path.Combine(dir, "envanter.md"), sb.ToString(), new UTF8Encoding(true));
        File.WriteAllText(Path.Combine(dir, "envanter.json"), JsonSerializer.Serialize(all, JsonIndented), new UTF8Encoding(false));
    }

    /// <summary>
    /// Bu bilgisayarın son durumunu (etiket, sürüm, son güncelleme, ayarlar) durum.json'a yazar; böylece hangi
    /// bilgisayarın yaşadığı ve doğru ayarda olduğu teslim klasöründen görülür. Gereksiz eşitleme olmasın diye
    /// yeni teslim yoksa en çok saatte bir yazılır.
    /// </summary>
    static void WriteStatus(AppSettings s, bool force)
    {
        try
        {
            var file = Path.Combine(MachineDir(s), "durum.json");
            if (!force && File.Exists(file) && (DateTime.Now - File.GetLastWriteTime(file)).TotalMinutes < 60) return;
            var st = new
            {
                Etiket = s.PcLabel,
                Bilgisayar = Environment.MachineName,
                Kullanici = Environment.UserName,
                Surum = Paths.Version,
                Guncelleme = DateTime.Now.ToString("s"),
                KayitAcik = s.RecordingEnabled,
                OtomatikKayit = s.AutoRecordEnabled,
                CalismaSaatleri = s.ScheduleEnabled
                    ? $"{s.ScheduleStartMin / 60:00}:{s.ScheduleStartMin % 60:00}-{s.ScheduleEndMin / 60:00}:{s.ScheduleEndMin % 60:00}, günler maskesi {s.ScheduleDays}"
                    : "kapalı (7/24)",
                AdimKaydi = s.LearningEnabled,
                HareketsizSaniye = s.IdleSeconds,
                VideoTeslimi = s.DeliverVideos,
                YereldekiOturum = LocalStats(s).Sessions,
            };
            File.WriteAllText(file, JsonSerializer.Serialize(st, JsonIndented), new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            Log.Warn("Durum dosyası yazılamadı: " + ex.Message);
        }
    }

    static void WriteReadme(AppSettings s)
    {
        var path = Path.Combine(MachineDir(s), "OKU-BENI.md");
        const string text = """
        # Bu klasör nedir?

        OtoEkranKayıt "öğrenme modu"nun çıktısıdır. Bir muhasebecinin bilgisayarında yapılan işler,
        bilgisayar tarafından adım adım yazıya ve ekran görüntülerine dökülmüştür; amaç Claude'un aynı işi
        aynı şekilde yapmayı öğrenmesidir.

        - Klasör adı `Etiket (BİLGİSAYAR-ADI)` biçimindedir: hangi bilgisayardan geldiğini gösterir
        - `durum.json` — bu bilgisayarın son durumu (etiket, uygulama sürümü, son güncelleme, ayarlar)
        - `envanter.md` — hangi gün hangi görev kaç olayla kaydedilmiş (önce buraya bakın)
        - `<gün>/<saat>_<görev>/adimlar.md` — olayların zaman sıralı listesi (TIK, YAZILDI, PENCERE, NOT, GÖREV)
        - `.../shots/NNNN.jpg` — aynı numaralı olayın ekran görüntüsü (tıklamada kırmızı halka = tıklanan yer)
        - `.../adimlar.jsonl` — aynı olaylar makine okunabilir biçimde
        - `.../oturum.json` — özet (süre, olay sayıları, aynı saatlerdeki video dosya adları)
        - `videolar/` — varsa ham ekran videoları

        Notlar ("NOT:") muhasebecinin yazdığı nedenlerdir: kural ve istisnalar en çok buradadır.
        "GÖREV:" satırı o andaki işin adıdır. Şifre alanlarına yazılanlar kaydedilmez.
        """;
        try
        {
            File.WriteAllText(path, text, new UTF8Encoding(true));
        }
        catch { }
    }

    // ------------------------------------------------------------------
    // Yerel temizlik
    // ------------------------------------------------------------------

    static void CleanupOld(AppSettings s)
    {
        var root = Paths.StepsRoot(s);
        if (!Directory.Exists(root)) return;
        var cutoff = DateTime.Now.AddDays(-s.StepKeepDays);
        bool needDelivered = DeliveryConfigured(s);
        foreach (var day in Directory.GetDirectories(root))
        {
            foreach (var sess in Directory.GetDirectories(day))
            {
                try
                {
                    if (!File.Exists(Path.Combine(sess, "oturum.json"))) continue;
                    if (needDelivered && !File.Exists(Path.Combine(sess, DoneMarker))) continue;
                    if (Directory.GetLastWriteTime(sess) >= cutoff) continue;
                    Directory.Delete(sess, true);
                    Log.Info("Eski adım paketi silindi: " + sess);
                }
                catch (Exception ex)
                {
                    Log.Warn("Eski adım paketi silinemedi: " + ex.Message);
                }
            }
            try { if (!Directory.EnumerateFileSystemEntries(day).Any()) Directory.Delete(day); } catch { }
        }
    }

    /// <summary>Yerel adım klasörü StepMaxMB'ı aşarsa en eski (teslim edilmiş/kapanmış) oturumları siler.</summary>
    static void EnforceSizeCap(AppSettings s)
    {
        var root = Paths.StepsRoot(s);
        if (!Directory.Exists(root)) return;
        long cap = (long)s.StepMaxMB * 1024 * 1024;
        long Size(string d) => new DirectoryInfo(d).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        long total = Size(root);
        if (total <= cap) return;

        bool needDelivered = DeliveryConfigured(s);
        var sessions = ClosedSessionFolders(s)
            .Where(d => !needDelivered || File.Exists(Path.Combine(d, DoneMarker)))
            .OrderBy(d => Directory.GetLastWriteTime(d)).ToList();
        foreach (var d in sessions)
        {
            if (total <= cap) break;
            try
            {
                long sz = Size(d);
                Directory.Delete(d, true);
                total -= sz;
                Log.Info("Boyut sınırı nedeniyle eski adım paketi silindi: " + d);
            }
            catch (Exception ex)
            {
                Log.Warn("Adım paketi silinemedi: " + ex.Message);
            }
        }
    }

    public static (int Sessions, long Bytes) LocalStats(AppSettings s)
    {
        try
        {
            var root = Paths.StepsRoot(s);
            if (!Directory.Exists(root)) return (0, 0);
            int n = ClosedSessionFolders(s).Count();
            long bytes = new DirectoryInfo(root).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
            return (n, bytes);
        }
        catch
        {
            return (0, 0);
        }
    }
}
