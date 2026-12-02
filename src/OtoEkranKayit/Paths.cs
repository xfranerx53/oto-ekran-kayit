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
