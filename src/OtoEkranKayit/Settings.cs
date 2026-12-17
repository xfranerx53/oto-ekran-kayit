using System.Text.Json;

namespace OtoEkranKayit;

internal sealed class AppSettings
{
    // --- Genel ---
    /// <summary>Bu bilgisayarın okunaklı adı (örn. "Genel Muhasebeci"). Teslim klasörü adında ve paket başlıklarında görünür.</summary>
    public string PcLabel { get; set; } = "";
    /// <summary>Ana şalter. Kapalıyken hiçbir şey kaydedilmez: video (otomatik/elle) ve adım kaydı (tıklama, yazılan, ekran görüntüsü).</summary>
    public bool RecordingEnabled { get; set; } = true;
    public bool AutoRecordEnabled { get; set; } = true;
    /// <summary>Çalışma saatleri: açıksa kayıt yalnızca seçili gün ve saat aralığında alınır (dışında video ve adım kaydı durur).</summary>
    public bool ScheduleEnabled { get; set; } = false;
    /// <summary>Seçili günler (bit maskesi): bit 0 = Pazar, 1 = Pazartesi … 6 = Cumartesi (DayOfWeek sırası). Varsayılan Pazartesi–Cuma.</summary>
    public int ScheduleDays { get; set; } = 0b0111110;
    /// <summary>Başlangıç, günün dakikası (08:00 = 480).</summary>
    public int ScheduleStartMin { get; set; } = 8 * 60;
    /// <summary>Bitiş, günün dakikası (18:00 = 1080). Başlangıçtan küçükse gece yarısını aşar; eşitse gün boyu.</summary>
    public int ScheduleEndMin { get; set; } = 18 * 60;
    public int IdleSeconds { get; set; } = 60;
    public int MovementThresholdPx { get; set; } = 5;
    public bool CountClicks { get; set; } = true;
    public bool CountKeyboard { get; set; } = true;
    public bool StartWithWindows { get; set; } = true;
    public bool HotkeysEnabled { get; set; } = true;
    public bool ShowNotifications { get; set; } = false;
    public bool CheckUpdates { get; set; } = true;
    public bool AutoInstallUpdates { get; set; } = true;

    // --- Kayıt ---
    /// <summary>"" = ana monitör, "ALL" = tüm monitörler, aksi halde Screen.DeviceName</summary>
    public string Monitor { get; set; } = "";
    public int Fps { get; set; } = 10;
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

    // --- Öğrenme (adım kaydı) ---
    public bool LearningEnabled { get; set; } = true;
    public bool CaptureTyping { get; set; } = true;
    public bool PromptTaskName { get; set; } = false;
    /// <summary>0 = kapalı, 1 = akıllı (önerilen), 2 = ayrıntılı</summary>
    public int ShotMode { get; set; } = 1;
    public int ShotMaxWidth { get; set; } = 1280;
    public int ShotQuality { get; set; } = 50;
    public int ShotMaxPerSession { get; set; } = 600;
    public int SessionMaxMinutes { get; set; } = 45;
    public int StepKeepDays { get; set; } = 14;
    /// <summary>Yerel adım klasörünün üst sınırı (MB); aşılırsa en eski kapanmış oturumlar silinir.</summary>
    public int StepMaxMB { get; set; } = 2048;
    /// <summary>Teslim klasörü (ör. Google Drive'da eşitlenen klasör). Boşsa yalnızca yerelde tutulur.</summary>
    public string DeliveryFolder { get; set; } = "";
    public bool DeliverVideos { get; set; } = false;
    /// <summary>Teslim klasörü boşsa ve Google Drive masaüstü uygulaması bulunursa Drive içindeki "OtoEkranKayit-Teslim" klasörü kendiliğinden kullanılır.</summary>
    public bool DeliveryAutoDrive { get; set; } = true;
    public List<string> RecentTasks { get; set; } = new();
    /// <summary>Öğrenme modunda hiç izlenmeyecek uygulamalar (işlem adı, .exe olmadan). Oyunlar vb.</summary>
    public List<string> ExcludedApps { get; set; } = new() { "RelicCardinal", "Wow", "WowClassic", "Wow-64" };
    /// <summary>Okunamayan tam ekran uygulamayı (oyun gibi) otomatik atla.</summary>
    public bool AutoSkipGames { get; set; } = true;

    // --- İç durum ---
    public int SettingsVersion { get; set; } = 0;
    public string LastAutoUpdateTag { get; set; } = "";
    public int AutoUpdateAttempts { get; set; } = 0;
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
                    s.Migrate();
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
        d.Migrate();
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

    /// <summary>1.0 → 1.1: öğrenme modu için daha uygun varsayılanlar (yalnızca bir kez).</summary>
    void Migrate()
    {
        if (SettingsVersion < 2)
        {
            if (SettingsVersion == 1 || FirstRunDone)
            {
                if (IdleSeconds == 60) IdleSeconds = 180;
                if (Fps == 15) Fps = 10;
                CountKeyboard = true;
            }
            SettingsVersion = 2;
        }
        if (SettingsVersion < 3)
        {
            // 1.2: ekran görüntüleri daha az yer kaplasın
            if (ShotMaxWidth == 1600) ShotMaxWidth = 1440;
            if (ShotQuality == 60) ShotQuality = 55;
            if (ShotMaxPerSession == 1200) ShotMaxPerSession = 600;
            if (StepKeepDays == 30) StepKeepDays = 14;
            SettingsVersion = 3;
        }
        if (SettingsVersion < 4)
        {
            // 1.3: akıllı ekran görüntüsü kipi
            if (ShotMaxWidth == 1440) ShotMaxWidth = 1280;
            if (ShotQuality == 55) ShotQuality = 50;
            SettingsVersion = 4;
        }
        if (SettingsVersion < 5)
        {
            // 1.4: hariç tutulan uygulamalar listesi (varsayılan tohum zaten alan başlangıç değeri)
            ExcludedApps ??= new();
            SettingsVersion = 5;
        }
        if (SettingsVersion < 6)
        {
            // 1.5: yalnızca kayıt alsın; görev adı sorusu kapalı, hareketsizlik süresi 60 sn
            // (kullanıcının kendi verdiği süreye dokunulmaz, yalnızca eski varsayılan 180 değiştirilir)
            if (IdleSeconds == 180) IdleSeconds = 60;
            PromptTaskName = false;
            SettingsVersion = 6;
        }
        if (SettingsVersion < 7)
        {
            // 1.7: ana şalter. Eskiden Ctrl+Alt+P ile "kapatan" kullanıcı her şeyin durmasını bekliyordu
            if (!AutoRecordEnabled)
            {
                RecordingEnabled = false;
                AutoRecordEnabled = true;
            }
            SettingsVersion = 7;
        }
    }

    static bool DayOn(int mask, DayOfWeek d) => (mask & (1 << (int)d)) != 0;

    /// <summary>Çalışma saatleri açıksa şu an aralığın içinde miyiz? Kapalıysa her zaman true.</summary>
    public bool InSchedule(DateTime now)
    {
        if (!ScheduleEnabled) return true;
        int m = now.Hour * 60 + now.Minute;
        int a = ScheduleStartMin, b = ScheduleEndMin;
        if (a == b) return DayOn(ScheduleDays, now.DayOfWeek);
        if (a < b) return DayOn(ScheduleDays, now.DayOfWeek) && m >= a && m < b;
        // gece yarısını aşan aralık: sabah kısmı bir önceki günün vardiyasına aittir
        return (m >= a && DayOn(ScheduleDays, now.DayOfWeek))
            || (m < b && DayOn(ScheduleDays, now.AddDays(-1).DayOfWeek));
    }

    /// <summary>Ana şalter açık VE çalışma saati içinde: kayıt almaya izin var mı?</summary>
    public bool IsRecordingNow(DateTime now) => RecordingEnabled && InSchedule(now);
    public bool IsRecordingNow() => IsRecordingNow(DateTime.Now);

    /// <summary>Bir sonraki kayıt penceresinin başlangıcı (arayüz metni için); bulunamazsa null.</summary>
    public DateTime? NextScheduleStart(DateTime now)
    {
        if (!ScheduleEnabled || ScheduleDays == 0) return null;
        for (int i = 0; i <= 7; i++)
        {
            var d = now.Date.AddDays(i);
            if (!DayOn(ScheduleDays, d.DayOfWeek)) continue;
            var t = d.AddMinutes(ScheduleStartMin);
            if (t > now) return t;
        }
        return null;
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
        ScheduleDays &= 0b1111111;
        ScheduleStartMin = Math.Clamp(ScheduleStartMin, 0, 1439);
        ScheduleEndMin = Math.Clamp(ScheduleEndMin, 0, 1439);
        ShotMode = Math.Clamp(ShotMode, 0, 2);
        ShotMaxWidth = Math.Clamp(ShotMaxWidth, 640, 3840);
        ShotQuality = Math.Clamp(ShotQuality, 30, 95);
        ShotMaxPerSession = Math.Clamp(ShotMaxPerSession, 50, 10000);
        SessionMaxMinutes = Math.Clamp(SessionMaxMinutes, 5, 600);
        StepKeepDays = Math.Clamp(StepKeepDays, 1, 3650);
        StepMaxMB = Math.Clamp(StepMaxMB, 100, 1000000);
        DeliveryFolder = (DeliveryFolder ?? "").Trim();
        PcLabel = new string((PcLabel ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (PcLabel.Length > 40) PcLabel = PcLabel[..40].TrimEnd();
        RecentTasks ??= new();
        ExcludedApps ??= new();
        ExcludedApps = ExcludedApps.Select(a => (a ?? "").Trim()).Where(a => a.Length > 0)
            .Select(a => a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? a[..^4] : a)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (string.IsNullOrWhiteSpace(OutputFolder)) OutputFolder = Paths.DefaultOutputFolder;
        Monitor ??= "";
        AudioDevice ??= "";
        Encoder = Encoder switch { "auto" or "x264" or "nvenc" or "qsv" or "amf" => Encoder, _ => "auto" };
    }
}
