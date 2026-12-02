using System.Text.Json;

namespace OtoEkranKayit;

internal sealed class AppSettings
{
    // --- Genel ---
    public bool AutoRecordEnabled { get; set; } = true;
    public int IdleSeconds { get; set; } = 60;
    public int MovementThresholdPx { get; set; } = 5;
    public bool CountClicks { get; set; } = true;
    public bool CountKeyboard { get; set; } = false;
    public bool StartWithWindows { get; set; } = true;
    public bool HotkeysEnabled { get; set; } = true;
    public bool ShowNotifications { get; set; } = false;
    public bool CheckUpdates { get; set; } = true;

    // --- Kayıt ---
    /// <summary>"" = ana monitör, "ALL" = tüm monitörler, aksi halde Screen.DeviceName</summary>
    public string Monitor { get; set; } = "";
    public int Fps { get; set; } = 15;
    /// <summary>0 = düşük, 1 = orta, 2 = yüksek</summary>
    public int Quality { get; set; } = 1;
    public int ScalePercent { get; set; } = 100;
    public bool DrawCursor { get; set; } = true;
    /// <summary>auto | x264 | nvenc | qsv | amf</summary>
    public string Encoder { get; set; } = "auto";
    /// <summary>"" = ses kapalı, aksi halde DirectShow mikrofon adı</summary>
    public string AudioDevice { get; set; } = "";
    public int SegmentMinutes { get; set; } = 30;

    // --- Depolama ---
    public string OutputFolder { get; set; } = Paths.DefaultOutputFolder;
    public int DeleteAfterDays { get; set; } = 0;
    public int MaxFolderGB { get; set; } = 0;
    public int MinFreeGB { get; set; } = 2;
    public int MinClipSeconds { get; set; } = 5;

    // --- İç durum ---
    public string DetectedEncoder { get; set; } = "";
    public bool FirstRunDone { get; set; } = false;
    public DateTime LastUpdateCheck { get; set; } = DateTime.MinValue;

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(Paths.SettingsFile))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Paths.SettingsFile));
                if (s != null)
                {
                    s.Validate();
                    return s;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Ayarlar okunamadı, varsayılanlar kullanılıyor", ex);
        }

        var d = new AppSettings();
        d.Validate();
        return d;
    }

    public void Save()
    {
        try
        {
            Validate();
            Directory.CreateDirectory(Paths.DataDir);
            var tmp = Paths.SettingsFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, Paths.SettingsFile, true);
        }
        catch (Exception ex)
        {
            Log.Error("Ayarlar kaydedilemedi", ex);
        }
    }

    public AppSettings Clone() => JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this))!;

    public void Validate()
    {
        IdleSeconds = Math.Clamp(IdleSeconds, 5, 3600);
        MovementThresholdPx = Math.Clamp(MovementThresholdPx, 1, 200);
        Fps = Math.Clamp(Fps, 1, 60);
        Quality = Math.Clamp(Quality, 0, 2);
        ScalePercent = Math.Clamp(ScalePercent, 25, 100);
        SegmentMinutes = Math.Clamp(SegmentMinutes, 0, 600);
        DeleteAfterDays = Math.Clamp(DeleteAfterDays, 0, 36500);
        MaxFolderGB = Math.Clamp(MaxFolderGB, 0, 100000);
        MinFreeGB = Math.Clamp(MinFreeGB, 0, 10000);
        MinClipSeconds = Math.Clamp(MinClipSeconds, 0, 3600);
        if (string.IsNullOrWhiteSpace(OutputFolder)) OutputFolder = Paths.DefaultOutputFolder;
        Monitor ??= "";
        AudioDevice ??= "";
        Encoder = Encoder switch { "auto" or "x264" or "nvenc" or "qsv" or "amf" => Encoder, _ => "auto" };
    }
}
