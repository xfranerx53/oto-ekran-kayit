using System.Reflection;

namespace OtoEkranKayit;

internal static class Paths
{
    public const string AppName = "OtoEkranKayıt";
    public const string RepoOwner = "xfranerx53";
    public const string RepoName = "oto-ekran-kayit";
    public const string FilePrefix = "Kayit_";
    public const string RecExt = ".rec.mp4";

    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OtoEkranKayit");

    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string LogDir => Path.Combine(DataDir, "logs");

    public static string Ffmpeg => Path.Combine(AppContext.BaseDirectory, "ffmpeg", "ffmpeg.exe");

    public static string DefaultOutputFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "OtoEkranKayit");

    /// <summary>Adım kayıtlarının (öğrenme paketleri) yerel klasörü.</summary>
    public static string StepsRoot(AppSettings s) => Path.Combine(s.OutputFolder, "Gorevler");

    public static string SafeName(string? name, int max = 40)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var bad = Path.GetInvalidFileNameChars();
        var sb = new System.Text.StringBuilder();
        foreach (var ch in name.Trim())
            sb.Append(Array.IndexOf(bad, ch) >= 0 || char.IsControl(ch) ? '_' : ch);
        var r = sb.ToString().Trim(' ', '.', '_');
        if (r.Length > max) r = r[..max].TrimEnd(' ', '.', '_');
        return r;
    }

    /// <summary>Teslim klasöründeki bu bilgisayarın klasör adı: "Etiket (BİLGİSAYAR-ADI)"; etiket yoksa yalnızca bilgisayar adı.</summary>
    public static string PcFolderName(AppSettings s)
    {
        string machine = SafeName(Environment.MachineName, 40);
        string label = SafeName(s.PcLabel, 30);
        return label.Length == 0 ? machine : $"{label} ({machine})";
    }

    /// <summary>Başlıklarda gösterilen ad: "Etiket (BİLGİSAYAR-ADI)" veya yalnızca bilgisayar adı.</summary>
    public static string PcDisplayName(AppSettings s) =>
        string.IsNullOrWhiteSpace(s.PcLabel) ? Environment.MachineName : $"{s.PcLabel.Trim()} ({Environment.MachineName})";

    public const string DriveDeliveryFolderName = "OtoEkranKayit-Teslim";

    /// <summary>
    /// Google Drive masaüstü uygulamasının eşitlediği "Drive'ım" klasörünü bulur (yoksa null).
    /// Hem akış (G: gibi sürücü harfi) hem eşleme (kullanıcı klasörü) kipine bakar.
    /// </summary>
    public static string? FindGoogleDrive()
    {
        try
        {
            string[] names = { "My Drive", "Drive'ım", "Drive\u2019ım" };
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (var n in names.Append("Google Drive"))
            {
                try
                {
                    var p = Path.Combine(home, n);
                    if (Directory.Exists(p)) return p;
                }
                catch { }
            }

            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
                    if (!d.IsReady) continue;
                    string root = d.RootDirectory.FullName;
                    foreach (var n in names)
                    {
                        var p = Path.Combine(root, n);
                        if (Directory.Exists(p)) return p;
                    }
                    // Dile göre değişen "Drive'ım" adı: sürücü etiketi "Google Drive" ise kökteki ilk gerçek klasör
                    if ((d.VolumeLabel ?? "").Contains("Google Drive", StringComparison.OrdinalIgnoreCase))
                    {
                        var dir = Directory.GetDirectories(root)
                            .Where(x => { var b = Path.GetFileName(x); return !b.StartsWith('.') && !b.StartsWith('$'); })
                            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                        if (dir != null) return dir;
                    }
                }
                catch { }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Google Drive aranırken hata: " + ex.Message);
        }
        return null;
    }

    /// <summary>Drive bulunduysa teslim için önerilen klasör (Drive'ım\OtoEkranKayit-Teslim), yoksa null.</summary>
    public static string? DriveDeliveryPath()
    {
        var d = FindGoogleDrive();
        return d == null ? null : Path.Combine(d, DriveDeliveryFolderName);
    }

    public static string Version
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v == null ? "1.0.0" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }
}

internal static class Log
{
    static readonly object Gate = new();

    public static void Info(string msg) => Write("INFO", msg);
    public static void Warn(string msg) => Write("WARN", msg);

    public static void Error(string msg, Exception? ex = null) =>
        Write("ERROR", ex == null ? msg : $"{msg} :: {ex}");

    static void Write(string level, string msg)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Paths.LogDir);
                var file = Path.Combine(Paths.LogDir, $"app-{DateTime.Now:yyyyMMdd}.log");
                File.AppendAllText(file, $"{DateTime.Now:HH:mm:ss.fff} [{level}] {msg}{Environment.NewLine}");
            }
        }
        catch
        {
            // günlük yazılamıyorsa uygulama yine de çalışmaya devam eder
        }
    }

    public static void CleanOld(int keepDays = 14)
    {
        try
        {
            if (!Directory.Exists(Paths.LogDir)) return;
            foreach (var f in Directory.GetFiles(Paths.LogDir, "app-*.log"))
            {
                if (File.GetLastWriteTime(f) < DateTime.Now.AddDays(-keepDays))
                    File.Delete(f);
            }
        }
        catch
        {
        }
    }
}
