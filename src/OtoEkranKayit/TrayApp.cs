using System.Diagnostics;
using Microsoft.Win32;

namespace OtoEkranKayit;

/// <summary>Sistem tepsisi uygulaması: etkinlik izleme, kayıt durum makinesi, menü.</summary>
internal sealed class TrayApp : ApplicationContext
{
    enum Mode { None, Auto, Manual }

    AppSettings _s;
    readonly ActivityMonitor _mon = new();
    readonly Recorder _rec = new();
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 100 };
    readonly System.Windows.Forms.Timer _housekeeping = new() { Interval = 10 * 60 * 1000 };
    readonly NotifyIcon _tray = new();
    readonly HotkeyWindow _hk = new();
    readonly StepRecorder _steps = new();
    readonly SynchronizationContext _sync;
    readonly Icon _iconIdle, _iconRec, _iconOff;

    ToolStripMenuItem _miStatus = null!, _miPower = null!, _miAuto = null!, _miManual = null!, _miNote = null!;
    SettingsForm? _form;

    Mode _mode = Mode.None;
    bool _stopping;
    bool _locked;
    bool _exiting;
    bool _forceX264;
    bool _skipAudio;
    int _quickFailures;
    string _usedEncoder = "x264";
    DateTime _lastActivity = DateTime.UtcNow;
    DateTime _noStartUntil = DateTime.MinValue;
    DateTime _lastSpaceCheck = DateTime.MinValue;
    DateTime _lastSpaceWarn = DateTime.MinValue;
    long _lastTrayText;
    IconFactory.Kind? _curKind;
    string _pendingUpdateUrl = "";
    UpdateInfo? _pendingUpdate;
    bool _updating;
    bool _probing;
    PromptForm? _taskPrompt, _notePrompt;
    DateTime _promptSnoozeUntil = DateTime.MinValue;

    public bool IsRecording => _rec.IsRunning;
    public AppSettings Current => _s;

    public TrayApp(bool silentStart, EventWaitHandle showEvent)
    {
        _sync = SynchronizationContext.Current ?? new SynchronizationContext();
        Log.CleanOld();
        _s = AppSettings.Load();
        Log.Info($"OtoEkranKayıt {Paths.Version} başlatıldı. Sessiz başlangıç={silentStart}");

        Ffmpeg.EnsureDpiAware();
        Recorder.KillOrphans();
        if (Packages.TryAutoDrive(_s)) _s.Save();

        bool firstRun = !_s.FirstRunDone;
        if (firstRun)
        {
            _s.FirstRunDone = true;
            _s.Save();
        }
        Startup.Apply(_s.StartWithWindows);

        _iconIdle = IconFactory.Create(IconFactory.Kind.Idle);
        _iconRec = IconFactory.Create(IconFactory.Kind.Recording);
        _iconOff = IconFactory.Create(IconFactory.Kind.Disabled);

        BuildTray();
        ApplyMonitorSettings();
        _hk.HotkeyPressed += OnHotkey;
        _hk.Register(_s.HotkeysEnabled);

        _steps.Configure(_s);
        _steps.SessionStarted += () => _sync.Post(_ => MaybePromptTask(), null);
        _steps.SessionClosed += _ => DeliverInBackground();
        _steps.Start();

        _timer.Tick += (_, _) => SafeTick();
        _timer.Start();
        _housekeeping.Tick += (_, _) => RunHousekeeping();
        _housekeeping.Start();

        _rec.UnexpectedExit += OnRecorderExited;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.SessionEnding += OnSessionEnding;
        SystemEvents.PowerModeChanged += OnPowerMode;

        // "Ayarlar'ı aç" sinyali (uygulama zaten çalışırken ikinci kez başlatılırsa)
        ThreadPool.RegisterWaitForSingleObject(showEvent, (_, _) => _sync.Post(_ => ShowSettings(), null),
            null, Timeout.Infinite, false);

        // Önceki oturumdan kalan dosyalar + eski kayıt temizliği
        _ = Finalizer.EnqueueFolder(_s.OutputFolder, _s.MinClipSeconds)
            .ContinueWith(_ => StorageManager.Cleanup(_s));

        _ = DetectEncoderIfNeededAsync();
        if (_s.CheckUpdates && (DateTime.Now - _s.LastUpdateCheck).TotalHours > 6)
            _ = CheckUpdateAsync(false);
        _ = Task.Delay(20_000).ContinueWith(_ => DeliverInBackground());

        UpdateTray(true);

        if (firstRun)
        {
            Balloon(Paths.AppName,
                "Çalışıyor. Fare hareket edince kayıt otomatik başlar. Ayarlar için tepsi ikonuna çift tıklayın.",
                ToolTipIcon.Info, true);
            // Elle kurulumda ayarlar açılır: bilgisayara bir etiket verilir (hangi bilgisayardan geldiği anlaşılsın)
            if (!silentStart) _sync.Post(_ => ShowSettings(), null);
        }
        if (!silentStart || firstRun) ShowSettings();
    }

    // ------------------------------------------------------------------
    // Tepsi ve menü
    // ------------------------------------------------------------------

    void BuildTray()
    {
        var menu = new ContextMenuStrip();
        _miStatus = new ToolStripMenuItem("Durum") { Enabled = false };
        _miPower = new ToolStripMenuItem("Kaydı KAPAT") { Font = new Font(menu.Font, FontStyle.Bold) };
        _miPower.Click += (_, _) => ToggleRecording();
        _miAuto = new ToolStripMenuItem("Otomatik kayıt (fare hareketiyle)") { CheckOnClick = false };
        _miAuto.Click += (_, _) => ToggleAuto();
        _miManual = new ToolStripMenuItem("Kaydı elle başlat");
        _miManual.Click += (_, _) => ToggleManual();

        var miTask = new ToolStripMenuItem("Öğrenme: görev adı ver…");
        miTask.Click += (_, _) => ShowTaskPrompt(false);
        _miNote = new ToolStripMenuItem("Öğrenme: not ekle (Ctrl+Alt+N)…");
        _miNote.Click += (_, _) => ShowNotePrompt();
        var miEndTask = new ToolStripMenuItem("Öğrenme: görevi bitir");
        miEndTask.Click += (_, _) => EndTask();
        var miProbe = new ToolStripMenuItem("Ekran okuma testi (Mikro açıkken)…");
        miProbe.Click += (_, _) => _ = RunProbeAsync();
        var miDelivery = new ToolStripMenuItem("Teslim klasörünü aç");
        miDelivery.Click += (_, _) => OpenDeliveryFolder();

        var miFolder = new ToolStripMenuItem("Kayıt klasörünü aç");
        miFolder.Click += (_, _) => OpenOutputFolder();
        var miSettings = new ToolStripMenuItem("Ayarlar…");
        miSettings.Click += (_, _) => ShowSettings();
        var miUpdate = new ToolStripMenuItem("Güncellemeleri denetle");
        miUpdate.Click += (_, _) => _ = CheckUpdateAsync(true);
        var miExit = new ToolStripMenuItem("Çıkış");
        miExit.Click += (_, _) => ExitApp();

        menu.Items.AddRange(new ToolStripItem[]
        {
            _miStatus, _miPower, new ToolStripSeparator(),
            _miAuto, _miManual, new ToolStripSeparator(),
            miTask, _miNote, miEndTask, miProbe, new ToolStripSeparator(),
            miFolder, miDelivery, miSettings, miUpdate, new ToolStripSeparator(),
            miExit,
        });
        menu.Opening += (_, _) => UpdateMenu();

        _tray.ContextMenuStrip = menu;
        _tray.Icon = _iconIdle;
        _tray.Text = Paths.AppName;
        _tray.Visible = true;
        _tray.DoubleClick += (_, _) => ShowSettings();
        _tray.BalloonTipClicked += (_, _) =>
        {
            if (!string.IsNullOrEmpty(_pendingUpdateUrl))
            {
                Updater.OpenUrl(_pendingUpdateUrl);
                _pendingUpdateUrl = "";
            }
        };
    }

    void UpdateMenu()
    {
        _miPower.Text = _s.RecordingEnabled ? "■ Kaydı KAPAT" : "● Kaydı AÇ";
        _miPower.ShortcutKeyDisplayString = _s.HotkeysEnabled ? "Ctrl+Alt+P" : "";
        _miAuto.Enabled = _miManual.Enabled = _miNote.Enabled = _s.RecordingEnabled;
        _miAuto.Checked = _s.AutoRecordEnabled;
        _miManual.Text = _mode == Mode.Manual ? "Kaydı durdur" : (_mode == Mode.Auto ? "Kaydı sabitle (elle durdurana kadar)" : "Kaydı elle başlat");
        _miStatus.Text = StatusText();
    }

    public string StatusText()
    {
        if (_stopping) return "Kayıt bitiriliyor…";
        if (_mode != Mode.None && _rec.IsRunning)
        {
            var t = DateTime.UtcNow - _rec.StartedUtc;
            return $"● Kayıt yapılıyor ({(_mode == Mode.Auto ? "otomatik" : "elle")}) — {Fmt(t)}";
        }
        if (!_s.RecordingEnabled) return "■ Kayıt KAPALI — hiçbir şey kaydedilmiyor";
        if (!_s.InSchedule(DateTime.Now)) return "◔ Çalışma saati dışı — kayıt yok" + NextStartText();
        if (_locked) return "Oturum kilitli — kayıt yok";
        if (!_s.AutoRecordEnabled) return "Otomatik kayıt kapalı";
        return "Fare hareketi bekleniyor";
    }

    string NextStartText()
    {
        var n = _s.NextScheduleStart(DateTime.Now);
        if (n == null) return "";
        var now = DateTime.Now;
        string day = n.Value.Date == now.Date ? "bugün" : n.Value.Date == now.Date.AddDays(1) ? "yarın"
            : n.Value.ToString("dddd", new System.Globalization.CultureInfo("tr-TR"));
        return $" (başlangıç: {day} {n.Value:HH:mm})";
    }

    static string Fmt(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";

    void UpdateTray(bool force = false)
    {
        var kind = (_mode != Mode.None && _rec.IsRunning) ? IconFactory.Kind.Recording
                 : _s.IsRecordingNow() && _s.AutoRecordEnabled ? IconFactory.Kind.Idle : IconFactory.Kind.Disabled;
        if (force || _curKind != kind)
        {
            _curKind = kind;
            _tray.Icon = kind switch
            {
                IconFactory.Kind.Recording => _iconRec,
                IconFactory.Kind.Idle => _iconIdle,
                _ => _iconOff,
            };
        }

        string text = kind switch
        {
            IconFactory.Kind.Recording => $"{Paths.AppName} — Kayıt {Fmt(DateTime.UtcNow - _rec.StartedUtc)}",
            IconFactory.Kind.Idle => $"{Paths.AppName} — Fare bekleniyor",
            _ => $"{Paths.AppName} — {(!_s.RecordingEnabled ? "Kayıt KAPALI" : !_s.InSchedule(DateTime.Now) ? "Çalışma saati dışı" : "Otomatik kayıt kapalı")}",
        };
        if (_stopping) text = $"{Paths.AppName} — Kayıt bitiriliyor…";
        _tray.Text = text.Length > 63 ? text[..63] : text;
    }

    void Balloon(string title, string text, ToolTipIcon icon, bool force = false)
    {
        if (!force && !_s.ShowNotifications) return;
        try { _tray.ShowBalloonTip(6000, title, text, icon); } catch { }
    }

    // ------------------------------------------------------------------
    // Ana döngü
    // ------------------------------------------------------------------

    void SafeTick()
    {
        try { OnTick(); }
        catch (Exception ex) { Log.Error("Zamanlayıcı hatası", ex); }
    }

    void OnTick()
    {
        if (_exiting) return;
        bool active = _mon.Poll();
        var now = DateTime.UtcNow;
        if (active) _lastActivity = now;

        if (_locked || _stopping) return;

        // çalışma saati bitti: süren kaydı (elle başlatılmış olsa da) bitir
        if (_mode != Mode.None && !_s.InSchedule(DateTime.Now))
        {
            Log.Info("Çalışma saati bitti — kayıt bitiriliyor");
            _ = EndRecordingAsync();
            return;
        }

        if (_mode == Mode.None)
        {
            if (active && _s.IsRecordingNow() && _s.AutoRecordEnabled && now >= _noStartUntil)
                BeginRecording(Mode.Auto);
        }
        else
        {
            if (_mode == Mode.Auto && (now - _lastActivity).TotalSeconds >= _s.IdleSeconds)
            {
                Log.Info($"{_s.IdleSeconds} sn hareketsizlik — kayıt bitiriliyor");
                _ = EndRecordingAsync();
            }

            // boş disk alanı denetimi (30 sn'de bir)
            if ((now - _lastSpaceCheck).TotalSeconds >= 30)
            {
                _lastSpaceCheck = now;
                if (!StorageManager.HasEnoughSpace(_s))
                {
                    Log.Warn("Boş disk alanı eşiğin altına düştü — kayıt durduruluyor");
                    Balloon(Paths.AppName, "Diskte yeterli boş alan kalmadığı için kayıt durduruldu.", ToolTipIcon.Warning, true);
                    _noStartUntil = now.AddMinutes(5);
                    _ = EndRecordingAsync();
                }
            }
        }

        // her saniye tepsi metni
        long sec = now.Ticks / TimeSpan.TicksPerSecond;
        if (sec != _lastTrayText)
        {
            _lastTrayText = sec;
            UpdateTray();
        }
    }

    string ResolveEncoder()
    {
        if (_forceX264) return "x264";
        if (_s.Encoder != "auto") return _s.Encoder;
        return string.IsNullOrEmpty(_s.DetectedEncoder) ? "x264" : _s.DetectedEncoder;
    }

    bool BeginRecording(Mode mode)
    {
        if (!_s.IsRecordingNow() || _rec.IsRunning || _stopping || _locked) return false;

        if (!StorageManager.HasEnoughSpace(_s))
        {
            _noStartUntil = DateTime.UtcNow.AddSeconds(30);
            if ((DateTime.UtcNow - _lastSpaceWarn).TotalMinutes > 30)
            {
                _lastSpaceWarn = DateTime.UtcNow;
                Balloon(Paths.AppName, "Diskte yeterli boş alan yok, kayıt başlatılamadı.", ToolTipIcon.Warning, true);
            }
            return false;
        }

        var eff = _s;
        if (_skipAudio && !string.IsNullOrEmpty(_s.AudioDevice))
        {
            eff = _s.Clone();
            eff.AudioDevice = "";
        }

        _usedEncoder = ResolveEncoder();
        if (!_rec.Start(eff, _usedEncoder, null, out var err))
        {
            Log.Warn("Kayıt başlatılamadı: " + err);
            _noStartUntil = DateTime.UtcNow.AddSeconds(60);
            Balloon(Paths.AppName, err ?? "Kayıt başlatılamadı.", ToolTipIcon.Error, true);
            return false;
        }

        _mode = mode;
        _lastActivity = DateTime.UtcNow;
        _lastSpaceCheck = DateTime.UtcNow;
        Log.Info($"Kayıt başladı ({(mode == Mode.Auto ? "otomatik" : "elle")}, kodlayıcı {_usedEncoder})");
        Balloon(Paths.AppName, "Kayıt başladı.", ToolTipIcon.Info);
        UpdateTray(true);
        return true;
    }

    async Task EndRecordingAsync()
    {
        try
        {
            if (_stopping) return;
            if (!_rec.IsRunning)
            {
                _mode = Mode.None;
                UpdateTray(true);
                return;
            }

            _stopping = true;
            UpdateTray();
            await _rec.StopAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Kayıt durdurulurken hata", ex);
        }
        finally
        {
            _mode = Mode.None;
            _stopping = false;
            _noStartUntil = DateTime.UtcNow.AddSeconds(2);
            _quickFailures = 0;
            FinalizeFilesInBackground();
            Balloon(Paths.AppName, "Kayıt tamamlandı.", ToolTipIcon.Info);
            UpdateTray(true);
        }
    }

    void FinalizeFilesInBackground()
    {
        var cfg = _s.Clone();
        _ = Finalizer.EnqueueFolder(cfg.OutputFolder, cfg.MinClipSeconds)
            .ContinueWith(_ => StorageManager.Cleanup(cfg));
    }

    void OnRecorderExited(object? sender, RecorderExitedEventArgs e)
    {
        // ffmpeg kendiliğinden kapandı
        _mode = Mode.None;
        _stopping = false;
        FinalizeFilesInBackground();

        if (e.Lifetime.TotalSeconds < 6)
        {
            _quickFailures++;
            if (_quickFailures == 1 && _usedEncoder != "x264" && !_forceX264)
            {
                _forceX264 = true;
                Log.Warn($"Donanım kodlayıcı ({_usedEncoder}) çalışmadı; bu oturum için yazılım kodlayıcıya dönülüyor");
            }
            else if (_quickFailures == 2 && !string.IsNullOrEmpty(_s.AudioDevice) && !_skipAudio)
            {
                _skipAudio = true;
                Log.Warn("Mikrofonla kayıt başlamadı; bu oturum için ses kapatılıyor");
            }
            _noStartUntil = DateTime.UtcNow.AddSeconds(_quickFailures >= 3 ? 300 : 5);
            if (_quickFailures >= 2)
                Balloon(Paths.AppName, "Kayıt başlatılamıyor. Ayrıntı için günlük dosyasına bakın (Ayarlar → Hakkında).",
                    ToolTipIcon.Error, true);
        }
        else
        {
            _noStartUntil = DateTime.UtcNow.AddSeconds(3);
            Balloon(Paths.AppName, "Kayıt beklenmedik şekilde durdu.", ToolTipIcon.Warning, true);
        }
        UpdateTray(true);
    }

    // ------------------------------------------------------------------
    // Kullanıcı eylemleri
    // ------------------------------------------------------------------

    /// <summary>Ana şalter: tepsi menüsü, ayar penceresi ve Ctrl+Alt+P aynı yerden geçer.</summary>
    public void ToggleRecording()
    {
        var ns = _s.Clone();
        ns.RecordingEnabled = !_s.RecordingEnabled;
        ApplySettings(ns);
        Log.Info(_s.RecordingEnabled ? "Kayıt AÇILDI" : "Kayıt KAPATILDI");
        Balloon(Paths.AppName,
            _s.RecordingEnabled ? "Kayıt AÇIK" : "Kayıt KAPALI — video ve adım kaydı durduruldu.",
            ToolTipIcon.Info, true);
    }

    bool WarnIfOff()
    {
        if (!_s.RecordingEnabled)
        {
            Balloon(Paths.AppName, "Kayıt kapalı. Önce açın (Ctrl+Alt+P veya tepsi menüsü).", ToolTipIcon.Info, true);
            return true;
        }
        if (!_s.InSchedule(DateTime.Now))
        {
            Balloon(Paths.AppName, "Çalışma saati dışı — kayıt alınmıyor." + NextStartText(), ToolTipIcon.Info, true);
            return true;
        }
        return false;
    }

    public void ToggleAuto()
    {
        var ns = _s.Clone();
        ns.AutoRecordEnabled = !_s.AutoRecordEnabled;
        ApplySettings(ns);
    }

    public void ToggleManual()
    {
        if (_stopping || WarnIfOff()) return;
        if (_mode == Mode.Manual)
        {
            _ = EndRecordingAsync();
        }
        else if (_mode == Mode.Auto && _rec.IsRunning)
        {
            _mode = Mode.Manual; // otomatik kaydı sabitle
            Log.Info("Otomatik kayıt elle sabitlendi");
            UpdateTray(true);
        }
        else
        {
            BeginRecording(Mode.Manual);
        }
    }

    void OnHotkey(int id)
    {
        if (id == HotkeyWindow.IdManual) ToggleManual();
        else if (id == HotkeyWindow.IdNote) ShowNotePrompt();
        else if (id == HotkeyWindow.IdPower) ToggleRecording();
    }

    public void OpenOutputFolder()
    {
        try
        {
            Directory.CreateDirectory(_s.OutputFolder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_s.OutputFolder}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Warn("Klasör açılamadı: " + ex.Message);
        }
    }

    public void OpenLogFolder()
    {
        try
        {
            Directory.CreateDirectory(Paths.LogDir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Paths.LogDir}\"") { UseShellExecute = true });
        }
        catch { }
    }

    public void ShowSettings()
    {
        if (_exiting) return;
        if (_form != null && !_form.IsDisposed)
        {
            if (_form.WindowState == FormWindowState.Minimized) _form.WindowState = FormWindowState.Normal;
            _form.Show();
            _form.TopMost = true;
            _form.TopMost = false;
            _form.Activate();
            return;
        }
        _form = new SettingsForm(this, _s.Clone());
        _form.FormClosed += (_, _) => _form = null;
        _form.Show();
        _form.Activate();
    }

    public void ApplySettings(AppSettings ns)
    {
        ns.DetectedEncoder = _s.DetectedEncoder;
        ns.FirstRunDone = true;
        ns.LastUpdateCheck = _s.LastUpdateCheck;
        ns.SettingsVersion = _s.SettingsVersion;
        ns.RecentTasks = _s.RecentTasks;
        ns.LastAutoUpdateTag = _s.LastAutoUpdateTag;
        ns.AutoUpdateAttempts = _s.AutoUpdateAttempts;
        ns.Validate();

        bool hotkeyChanged = ns.HotkeysEnabled != _s.HotkeysEnabled;
        bool startupChanged = ns.StartWithWindows != _s.StartWithWindows;
        _s = ns;
        _s.Save();

        ApplyMonitorSettings();
        _steps.Configure(_s);
        if (startupChanged) Startup.Apply(_s.StartWithWindows);
        if (hotkeyChanged) _hk.Register(_s.HotkeysEnabled);
        bool mustStop = !_s.IsRecordingNow() ? _rec.IsRunning : !_s.AutoRecordEnabled && _mode == Mode.Auto;
        if (mustStop && !_stopping) _ = EndRecordingAsync();
        _forceX264 = false;
        _skipAudio = false;
        _quickFailures = 0;

        // süren (veya kapanmakta olan) kaydın dosyasına dokunma; kayıt bitince zaten işlenir
        if (!_rec.IsRunning) FinalizeFilesInBackground();
        UpdateTray(true);
        Log.Info("Ayarlar güncellendi");
    }

    void ApplyMonitorSettings()
    {
        _mon.ThresholdPx = _s.MovementThresholdPx;
        _mon.CountClicks = _s.CountClicks;
        _mon.CountKeyboard = _s.CountKeyboard;
    }

    // ------------------------------------------------------------------
    // Öğrenme modu: görev adı, not, ekran okuma testi
    // ------------------------------------------------------------------

    void MaybePromptTask()
    {
        if (_exiting || !_s.LearningEnabled || !_s.PromptTaskName) return;
        if (_taskPrompt != null && !_taskPrompt.IsDisposed) return;
        if (DateTime.Now < _promptSnoozeUntil) return;
        bool fresh = !string.IsNullOrEmpty(_steps.CurrentTask) && (DateTime.Now - _steps.TaskSetAt).TotalMinutes < 90;
        if (fresh) return;
        ShowTaskPrompt(true);
    }

    void ShowTaskPrompt(bool auto)
    {
        if (_exiting) return;
        if (_taskPrompt != null && !_taskPrompt.IsDisposed)
        {
            _taskPrompt.Activate();
            return;
        }
        var f = new PromptForm(PromptForm.Kind.Task, _s.RecentTasks, _steps.CurrentTask, auto);
        f.Done += text =>
        {
            if (text == null)
            {
                if (auto) _promptSnoozeUntil = DateTime.Now.AddMinutes(30);
                return;
            }
            SetTask(text);
        };
        f.FormClosed += (_, _) => _taskPrompt = null;
        _taskPrompt = f;
        f.Show();
    }

    public void SetTask(string name)
    {
        name = name.Trim();
        if (name.Length == 0) return;
        _steps.SetTask(name);
        var list = _s.RecentTasks;
        list.RemoveAll(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, name);
        if (list.Count > 12) list.RemoveRange(12, list.Count - 12);
        _s.Save();
        Log.Info("Görev adı: " + name);
    }

    void EndTask()
    {
        _steps.ClearTask();
        _promptSnoozeUntil = DateTime.MinValue;
        Task.Run(() => _steps.CloseSession());
        Balloon(Paths.AppName, "Görev bitirildi. Bir sonraki işte yeni görev adı sorulacak.", ToolTipIcon.Info, true);
    }

    void ShowNotePrompt()
    {
        if (_exiting || WarnIfOff()) return;
        if (!_s.LearningEnabled)
        {
            Balloon(Paths.AppName, "Öğrenme modu kapalı (Ayarlar → Öğrenme).", ToolTipIcon.Info, true);
            return;
        }
        if (_notePrompt != null && !_notePrompt.IsDisposed)
        {
            _notePrompt.Activate();
            return;
        }
        var f = new PromptForm(PromptForm.Kind.Note, _s.RecentTasks, _steps.CurrentTask, false);
        f.Done += text =>
        {
            if (text != null) Task.Run(() => _steps.AddNote(text));
        };
        f.FormClosed += (_, _) => _notePrompt = null;
        _notePrompt = f;
        f.Show();
    }

    public void OpenDeliveryFolder()
    {
        try
        {
            string dir = Packages.DeliveryConfigured(_s) ? Packages.MachineDir(_s) : Paths.StepsRoot(_s);
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Warn("Klasör açılamadı: " + ex.Message);
        }
    }

    /// <summary>Öndeki programın (ör. Mikro) öğelerinin Windows tarafından okunup okunamadığını sınar.</summary>
    public async Task RunProbeAsync()
    {
        if (_probing) return;
        _probing = true;
        try
        {
            Balloon(Paths.AppName, "8 saniye içinde okutmak istediğiniz programın penceresine (ör. Mikro) geçin ve bekleyin.",
                ToolTipIcon.Info, true);
            await Task.Delay(8000);

            var fg = Native.GetForegroundWindow();
            Native.GetWindowThreadProcessId(fg, out var pid);
            if (fg == IntPtr.Zero || pid == (uint)Environment.ProcessId)
            {
                MessageBox.Show("Test sırasında başka bir program penceresi öne alınmalıydı. Tekrar deneyin: menüden testi başlatın, sonra Mikro'ya geçin.",
                    Paths.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string proc = "";
            try { proc = Process.GetProcessById((int)pid).ProcessName; } catch { }

            string dir = Path.Combine(Paths.StepsRoot(_s), "_testler");
            Directory.CreateDirectory(dir);
            string stem = $"ekran-okuma-{Paths.SafeName(proc, 20)}-{DateTime.Now:yyyyMMdd-HHmmss}";
            string report = Path.Combine(dir, stem + ".md");
            string shot = Path.Combine(dir, stem + ".jpg");

            var cfg = _s.Clone();
            await Task.Run(() => StepRecorder.CaptureShot(shot, null, null, cfg.ShotMaxWidth, 70));
            var work = Task.Run(() => Uia.Probe(fg, proc, report));
            var done = await Task.WhenAny(work, Task.Delay(25_000));
            if (done != work)
            {
                MessageBox.Show("Program 25 saniye içinde Windows'un öğe sorgusuna yanıt vermedi. Bu da bir sonuçtur: programın içi okunamıyor olabilir.",
                    Paths.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var r = work.Result;

            string where = "Rapor kaydedildi: " + dir;
            if (Packages.DeliveryConfigured(cfg))
            {
                try
                {
                    string td = Path.Combine(Packages.MachineDir(cfg), "_testler");
                    Directory.CreateDirectory(td);
                    File.Copy(report, Path.Combine(td, Path.GetFileName(report)), true);
                    if (File.Exists(shot)) File.Copy(shot, Path.Combine(td, Path.GetFileName(shot)), true);
                    where = "Rapor teslim klasörüne de kopyalandı.";
                }
                catch (Exception ex)
                {
                    Log.Warn("Test raporu teslim klasörüne kopyalanamadı: " + ex.Message);
                }
            }

            MessageBox.Show(
                $"Pencere: {r.Title}\nProgram: {r.Process}\n\nOkunan öğe: {r.Total}  (adı olan: {r.Named}, kimliği olan: {r.WithId})\n\n{r.Verdict}\n\n{where}",
                Paths.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true }); } catch { }
        }
        catch (Exception ex)
        {
            Log.Error("Ekran okuma testi hatası", ex);
        }
        finally
        {
            _probing = false;
        }
    }

    // ------------------------------------------------------------------
    // Arka plan işleri
    // ------------------------------------------------------------------

    void RunHousekeeping()
    {
        if (Packages.TryAutoDrive(_s)) _s.Save();
        var cfg = _s.Clone();
        Task.Run(() => StorageManager.Cleanup(cfg));
        DeliverInBackground();
        if (_pendingUpdate != null && _s.AutoInstallUpdates) _ = TryAutoInstallAsync();
        else if (_s.CheckUpdates && !_updating && (DateTime.Now - _s.LastUpdateCheck).TotalHours > 6)
            _ = CheckUpdateAsync(false);
    }

    void DeliverInBackground()
    {
        var cfg = _s.Clone();
        Task.Run(() => Packages.Run(cfg));
    }

    async Task DetectEncoderIfNeededAsync()
    {
        try
        {
            if (!Ffmpeg.Exists) return;
            if (!string.IsNullOrEmpty(_s.DetectedEncoder)) return;
            _s.DetectedEncoder = await Ffmpeg.DetectBestEncoderAsync();
            _s.Save();
            Log.Info("Algılanan kodlayıcı: " + _s.DetectedEncoder);
        }
        catch (Exception ex)
        {
            Log.Warn("Kodlayıcı algılama hatası: " + ex.Message);
        }
    }

    public async Task<string> RedetectEncoderAsync()
    {
        var enc = await Ffmpeg.DetectBestEncoderAsync();
        _s.DetectedEncoder = enc;
        _forceX264 = false;
        _s.Save();
        return enc;
    }

    public async Task CheckUpdateAsync(bool manual)
    {
        try
        {
            var r = await Updater.CheckAsync();
            if (r.Error == null)
            {
                _s.LastUpdateCheck = DateTime.Now;
                _s.Save();
            }

            if (r.HasNew)
            {
                _pendingUpdate = r;
                _pendingUpdateUrl = r.PageUrl;
                if (manual)
                {
                    var ans = MessageBox.Show(
                        $"Yeni sürüm var: {r.Tag}\n\nŞimdi indirilip kurulsun mu? (Uygulama kısa süre kapanıp kendiliğinden yeniden açılır.)",
                        Paths.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                    if (ans == DialogResult.Yes)
                    {
                        if (string.IsNullOrEmpty(r.AssetUrl)) Updater.OpenUrl(r.PageUrl);
                        else await InstallUpdateAsync(r, true);
                    }
                }
                else if (_s.AutoInstallUpdates && !string.IsNullOrEmpty(r.AssetUrl))
                {
                    await TryAutoInstallAsync();
                }
                else
                {
                    Balloon(Paths.AppName, $"Yeni sürüm var: {r.Tag}. İndirmek için tıklayın.", ToolTipIcon.Info, true);
                }
            }
            else if (manual)
            {
                if (r.Error != null)
                    MessageBox.Show("Güncelleme denetlenemedi.\n\n" + r.Error,
                        Paths.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                else
                    MessageBox.Show($"Güncelsiniz (sürüm {Paths.Version}).", Paths.AppName,
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Güncelleme denetimi hatası: " + ex.Message);
        }
    }

    /// <summary>Bilgisayar boştayken (kayıt yok, kullanıcı etkin değil) yeni sürümü sessizce kurar.</summary>
    async Task TryAutoInstallAsync()
    {
        var r = _pendingUpdate;
        if (r == null || _updating || _exiting || string.IsNullOrEmpty(r.AssetUrl)) return;
        if (_mode != Mode.None || _stopping || _locked || _steps.HasSession) return;
        if ((DateTime.UtcNow - _lastActivity).TotalSeconds < 120) return;

        if (_s.LastAutoUpdateTag == r.Tag && _s.AutoUpdateAttempts >= 2)
        {
            Log.Warn($"Otomatik güncelleme {r.Tag} için 2 kez denendi, sonuç alınamadı; elle kurulum gerekir.");
            return;
        }
        if (_s.LastAutoUpdateTag != r.Tag)
        {
            _s.LastAutoUpdateTag = r.Tag;
            _s.AutoUpdateAttempts = 0;
        }
        _s.AutoUpdateAttempts++;
        _s.Save();
        await InstallUpdateAsync(r, false);
    }

    async Task InstallUpdateAsync(UpdateInfo r, bool manual)
    {
        if (_updating) return;
        _updating = true;
        try
        {
            Log.Info($"Güncelleme indiriliyor: {r.Tag}");
            if (manual) Balloon(Paths.AppName, "Güncelleme indiriliyor…", ToolTipIcon.Info, true);
            var path = await Updater.DownloadAsync(r);
            if (path == null)
            {
                _updating = false;
                if (manual)
                    MessageBox.Show("Güncelleme indirilemedi. İnternet bağlantısını kontrol edip tekrar deneyin.",
                        Paths.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Log.Info("Güncelleme başlatılıyor: " + path);
            ExitApp(path);
        }
        catch (Exception ex)
        {
            _updating = false;
            Log.Warn("Güncelleme kurulamadı: " + ex.Message);
        }
    }

    // ------------------------------------------------------------------
    // Sistem olayları
    // ------------------------------------------------------------------

    void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock:
            case SessionSwitchReason.ConsoleDisconnect:
            case SessionSwitchReason.RemoteDisconnect:
                _locked = true;
                _steps.Paused = true;
                Log.Info("Oturum kilitlendi/ayrıldı");
                if (_rec.IsRunning && !_stopping) _ = EndRecordingAsync();
                break;
            case SessionSwitchReason.SessionUnlock:
            case SessionSwitchReason.ConsoleConnect:
            case SessionSwitchReason.RemoteConnect:
            case SessionSwitchReason.SessionLogon:
                _locked = false;
                _steps.Paused = false;
                _lastActivity = DateTime.UtcNow;
                Log.Info("Oturum açıldı");
                break;
        }
        UpdateTray(true);
    }

    void OnSessionEnding(object? sender, SessionEndingEventArgs e)
    {
        Log.Info("Windows kapanıyor/oturum bitiyor — kayıt durduruluyor");
        StopNowBlocking();
    }

    void OnPowerMode(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) _steps.Paused = false;
        if (e.Mode == PowerModes.Suspend)
        {
            _steps.Paused = true;
            Log.Info("Uyku moduna geçiliyor — kayıt durduruluyor");
            StopNowBlocking();
        }
    }

    void StopNowBlocking()
    {
        try
        {
            if (_rec.IsRunning)
            {
                _rec.StopBlocking(3500);
                _mode = Mode.None;
            }
        }
        catch { }
    }

    /// <summary>CI için: ayar penceresini açıp sekme görüntülerini kaydeder, sonra çıkar.</summary>
    public async void RunUiShots(string dir)
    {
        try
        {
            ShowSettings();
            await Task.Delay(1200);
            if (_form != null) await _form.CaptureTabsAsync(dir);
        }
        catch (Exception ex)
        {
            Log.Error("Ekran görüntüsü alınamadı", ex);
        }
        ExitApp();
    }

    // ------------------------------------------------------------------
    // Çıkış
    // ------------------------------------------------------------------

    public async void ExitApp(string? launchAfter = null)
    {
        if (_exiting) return;
        _exiting = true;
        try
        {
            _timer.Stop();
            _housekeeping.Stop();
            _tray.Visible = false;
            _form?.Close();

            try { _taskPrompt?.Close(); _notePrompt?.Close(); } catch { }
            await Task.Run(() => _steps.Stop());

            if (_rec.IsRunning)
            {
                await _rec.StopAsync();
                var t = Finalizer.EnqueueFolder(_s.OutputFolder, _s.MinClipSeconds);
                await Task.WhenAny(t, Task.Delay(25_000));
            }
        }
        catch (Exception ex)
        {
            Log.Error("Çıkış hatası", ex);
        }
        finally
        {
            Cleanup();
            if (launchAfter != null) Updater.LaunchSilentSetup(launchAfter);
            ExitThread();
        }
    }

    void Cleanup()
    {
        try
        {
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.SessionEnding -= OnSessionEnding;
            SystemEvents.PowerModeChanged -= OnPowerMode;
            _hk.Dispose();
            _steps.Dispose();
            _tray.Dispose();
            _iconIdle.Dispose();
            _iconRec.Dispose();
            _iconOff.Dispose();
        }
        catch { }
        Log.Info("Uygulama kapandı");
    }
}
