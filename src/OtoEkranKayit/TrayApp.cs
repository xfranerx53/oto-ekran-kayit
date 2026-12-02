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
    readonly SynchronizationContext _sync;
    readonly Icon _iconIdle, _iconRec, _iconOff;

    ToolStripMenuItem _miStatus = null!, _miAuto = null!, _miManual = null!;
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
        if (_s.CheckUpdates && (DateTime.Now - _s.LastUpdateCheck).TotalHours > 20)
            _ = CheckUpdateAsync(false);

        UpdateTray(true);

        if (firstRun)
        {
            Balloon(Paths.AppName,
                "Çalışıyor. Fare hareket edince kayıt otomatik başlar. Ayarlar için tepsi ikonuna çift tıklayın.",
                ToolTipIcon.Info, true);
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
        _miAuto = new ToolStripMenuItem("Otomatik kayıt (fare hareketiyle)") { CheckOnClick = false };
        _miAuto.Click += (_, _) => ToggleAuto();
        _miManual = new ToolStripMenuItem("Kaydı elle başlat");
        _miManual.Click += (_, _) => ToggleManual();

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
            _miStatus, new ToolStripSeparator(),
            _miAuto, _miManual, new ToolStripSeparator(),
            miFolder, miSettings, miUpdate, new ToolStripSeparator(),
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
        _miAuto.Checked = _s.AutoRecordEnabled;
        _miManual.Text = _mode == Mode.Manual ? "Kaydı durdur" : (_mode == Mode.Auto ? "Kaydı sabitle (elle durdurana kadar)" : "Kaydı elle başlat");
        _miStatus.Text = StatusText();
    }

    string StatusText()
    {
        if (_stopping) return "Kayıt bitiriliyor…";
        if (_mode != Mode.None && _rec.IsRunning)
        {
            var t = DateTime.UtcNow - _rec.StartedUtc;
            return $"● Kayıt yapılıyor ({(_mode == Mode.Auto ? "otomatik" : "elle")}) — {Fmt(t)}";
        }
        if (_locked) return "Oturum kilitli — kayıt yok";
        if (!_s.AutoRecordEnabled) return "Otomatik kayıt kapalı";
        return "Fare hareketi bekleniyor";
    }

    static string Fmt(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";

    void UpdateTray(bool force = false)
    {
        var kind = (_mode != Mode.None && _rec.IsRunning) ? IconFactory.Kind.Recording
                 : _s.AutoRecordEnabled ? IconFactory.Kind.Idle : IconFactory.Kind.Disabled;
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
            _ => $"{Paths.AppName} — Otomatik kayıt kapalı",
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

        if (_mode == Mode.None)
        {
            if (active && _s.AutoRecordEnabled && now >= _noStartUntil)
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
        if (_rec.IsRunning || _stopping || _locked) return false;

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

    public void ToggleAuto()
    {
        var ns = _s.Clone();
        ns.AutoRecordEnabled = !_s.AutoRecordEnabled;
        ApplySettings(ns);
    }

    public void ToggleManual()
    {
        if (_stopping) return;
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
        else if (id == HotkeyWindow.IdAuto)
        {
            ToggleAuto();
            Balloon(Paths.AppName,
                _s.AutoRecordEnabled ? "Otomatik kayıt AÇIK" : "Otomatik kayıt KAPALI",
                ToolTipIcon.Info, true);
        }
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
        ns.Validate();

        bool hotkeyChanged = ns.HotkeysEnabled != _s.HotkeysEnabled;
        bool startupChanged = ns.StartWithWindows != _s.StartWithWindows;
        _s = ns;
        _s.Save();

        ApplyMonitorSettings();
        if (startupChanged) Startup.Apply(_s.StartWithWindows);
        if (hotkeyChanged) _hk.Register(_s.HotkeysEnabled);
        if (!_s.AutoRecordEnabled && _mode == Mode.Auto && !_stopping) _ = EndRecordingAsync();
        _forceX264 = false;
        _skipAudio = false;
        _quickFailures = 0;

        FinalizeFilesInBackground();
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
    // Arka plan işleri
    // ------------------------------------------------------------------

    void RunHousekeeping()
    {
        var cfg = _s.Clone();
        Task.Run(() => StorageManager.Cleanup(cfg));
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
            _s.LastUpdateCheck = DateTime.Now;
            _s.Save();

            if (r.HasNew)
            {
                _pendingUpdateUrl = r.Url;
                Balloon(Paths.AppName, $"Yeni sürüm var: {r.Tag}. İndirmek için tıklayın.", ToolTipIcon.Info, true);
                if (manual)
                {
                    var ans = MessageBox.Show($"Yeni sürüm var: {r.Tag}\n\nİndirme sayfasını açmak ister misiniz?",
                        Paths.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                    if (ans == DialogResult.Yes) Updater.OpenUrl(r.Url);
                }
            }
            else if (manual)
            {
                if (r.Error != null)
                    MessageBox.Show("Güncelleme denetlenemedi.\n\n" + r.Error + "\n\nDepo özel (private) ise bu normaldir; sürümleri GitHub'dan elle kontrol edin.",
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
                Log.Info("Oturum kilitlendi/ayrıldı");
                if (_rec.IsRunning && !_stopping) _ = EndRecordingAsync();
                break;
            case SessionSwitchReason.SessionUnlock:
            case SessionSwitchReason.ConsoleConnect:
            case SessionSwitchReason.RemoteConnect:
            case SessionSwitchReason.SessionLogon:
                _locked = false;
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
        if (e.Mode == PowerModes.Suspend)
        {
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

    public async void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        try
        {
            _timer.Stop();
            _housekeeping.Stop();
            _tray.Visible = false;
            _form?.Close();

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
            _tray.Dispose();
            _iconIdle.Dispose();
            _iconRec.Dispose();
            _iconOff.Dispose();
        }
        catch { }
        Log.Info("Uygulama kapandı");
    }
}
