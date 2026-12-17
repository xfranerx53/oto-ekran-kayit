using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace OtoEkranKayit;

internal sealed class StepEvent
{
    public int N { get; set; }
    public string Time { get; set; } = "";
    /// <summary>click | dblclick | type | window | note | task</summary>
    public string Type { get; set; } = "";
    public string? Button { get; set; }
    public int? X { get; set; }
    public int? Y { get; set; }
    public string? Win { get; set; }
    public string? Proc { get; set; }
    public string? Text { get; set; }
    public string? Shot { get; set; }
    public UiaInfo? Element { get; set; }
    /// <summary>Aynı noktaya art arda yapılan ek tıklama sayısı (birleştirilmiş).</summary>
    public int? Repeat { get; set; }
}

/// <summary>Kapanmış bir adım-kaydı oturumunun özeti (oturum.json).</summary>
internal sealed class SessionInfo
{
    public string Machine { get; set; } = "";
    public string Label { get; set; } = "";
    public string User { get; set; } = "";
    public string Date { get; set; } = "";
    public string Id { get; set; } = "";
    public string Folder { get; set; } = "";
    public string Task { get; set; } = "";
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public int Events { get; set; }
    public int Clicks { get; set; }
    public int Typings { get; set; }
    public int Notes { get; set; }
    public int Shots { get; set; }
    public List<string> Videos { get; set; } = new();
}

/// <summary>
/// "Öğrenme modu": çalışma sırasında tıklamaları, yazılanları, pencere değişimlerini ve notları
/// zaman damgalı bir listeye, ekran görüntüleriyle birlikte yazar. Claude video izleyemediği için
/// bu paket (adimlar.md + shots\*.jpg) videonun "okunabilir" karşılığıdır.
/// </summary>
internal sealed class StepRecorder : IDisposable
{
    sealed class Session
    {
        public string Folder = "";
        public string ShotDir = "";
        public string Date = "";
        public string Id = "";
        public string Task = "";
        public DateTime Start;
        public DateTime LastEvent;
        public DateTime LastShot = DateTime.MinValue;
        public string LastShotPath = "";
        public byte[]? LastThumb;
        public string? SavedRel;
        public int Counter;
        public int ShotCount;
        public int CollapsedClicks;
        public bool Dirty;
        public DateTime LastWrite = DateTime.UtcNow;
        public readonly List<StepEvent> Events = new();
        public readonly List<Task> Pending = new();
    }

    static readonly JsonSerializerOptions JsonOpt = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
    static readonly JsonSerializerOptions JsonIndented = new(JsonOpt) { WriteIndented = true };

    static readonly HashSet<int> ModKeys = new()
    {
        0x10, 0x11, 0x12, 0x14, 0x5B, 0x5C, 0x5D, 0x90, 0x91, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0xE5,
    };
    static readonly int[] MouseVks = { 0x01, 0x02, 0x04 };
    const string MaskNote = "[şifre alanı — yazılan gizlendi]";

    readonly object _gate = new();
    AppSettings _s = new();
    Thread? _thread;
    volatile bool _run;
    volatile bool _paused;
    Session? _cur;

    string _task = "";
    DateTime _taskSet = DateTime.MinValue;

    readonly bool[] _prev = new bool[256];
    DateTime _lastClickTime = DateTime.MinValue;
    int _lastClickX, _lastClickY;
    string _lastClickBtn = "";

    readonly StringBuilder _typed = new();
    readonly StringBuilder _held = new();
    DateTime _lastKey = DateTime.MinValue;
    bool _masked, _checking, _burstChecked, _maskNoted;

    string _curTitle = "", _curProc = "";
    string _pendTitle = "", _pendProc = "";
    DateTime _pendSince = DateTime.MinValue;
    string _emittedTitle = "", _emittedProc = "";
    DateTime _nextSessionTry = DateTime.MinValue;
    int _uiaPending;
    bool _capLogged;
    bool _curFull;
    DateTime _lastClickEvAt = DateTime.MinValue;
    readonly HashSet<string> _autoIgnored = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, int> _unreadStreak = new(StringComparer.OrdinalIgnoreCase);
    // Uzaktan masaüstü / tarayıcı: tam ekran ve okunamaz olması normal, asla otomatik atlanmaz.
    static readonly HashSet<string> NeverSkip = new(StringComparer.OrdinalIgnoreCase)
    {
        "anydesk", "mstsc", "teamviewer", "teamviewer_desktop", "rustdesk", "vmconnect", "vmware", "vmplayer",
        "msra", "parsecd", "cmrcviewer", "chrome", "msedge", "firefox", "opera", "brave", "vivaldi",
    };
    readonly Dictionary<uint, string> _procNames = new();

    /// <summary>Yeni oturum açıldığında (herhangi bir iş parçacığında) tetiklenir.</summary>
    public event Action? SessionStarted;
    /// <summary>Oturum kapanıp dosyaları yazıldığında tetiklenir.</summary>
    public event Action<SessionInfo>? SessionClosed;

    public string CurrentTask => _task;
    public DateTime TaskSetAt => _taskSet;
    public bool HasSession { get { lock (_gate) return _cur != null; } }
    public bool Paused { get => _paused; set => _paused = value; }

    public void Configure(AppSettings s)
    {
        lock (_gate) _s = s;
    }

    public void Start()
    {
        if (_thread != null) return;
        _run = true;
        _ = Task.Run(() => Uia.DescribePoint(0, 0)); // UI Automation ilk çağrıda yavaş açılır; önceden ısıt
        _thread = new Thread(Loop) { IsBackground = true, Name = "AdimKaydi" };
        _thread.Start();
    }

    public void Stop()
    {
        _run = false;
        try { _thread?.Join(1500); } catch { }
        _thread = null;
        CloseSession();
    }

    public void Dispose() => Stop();

    // ------------------------------------------------------------------
    // Yoklama döngüsü
    // ------------------------------------------------------------------

    void Loop()
    {
        while (_run)
        {
            try { PollOnce(); }
            catch (Exception ex) { Log.Warn("Adım kaydı yoklama hatası: " + ex.Message); }
            Thread.Sleep(12);
        }
    }

    void SyncPrev()
    {
        for (int vk = 1; vk < 255; vk++)
            _prev[vk] = (Native.GetAsyncKeyState(vk) & 0x8000) != 0;
    }

    void PollOnce()
    {
        var now = DateTime.Now;

        if (!_s.IsRecordingNow(now) || !_s.LearningEnabled || _paused)
        {
            if (_cur != null) CloseSession();
            SyncPrev();
            return;
        }

        IntPtr fg = Native.GetForegroundWindow();
        uint tid = 0, pid = 0;
        if (fg != IntPtr.Zero) tid = Native.GetWindowThreadProcessId(fg, out pid);
        bool own = pid == (uint)Environment.ProcessId;
        string title = own ? "" : GetTitle(fg);
        string proc = own ? "" : ProcName(pid);

        bool full = !own && IsBorderlessFullscreen(fg);
        lock (_gate) _curFull = full;
        TrackWindow(now, title, proc, own);
        ScanMouse(own);
        ScanKeys(own, tid);

        bool close = false, flush = false;
        lock (_gate)
        {
            if (_typed.Length > 0 && !_checking && (now - _lastKey).TotalMilliseconds > 1500)
                FlushTypedLocked();

            if (_cur != null)
            {
                if ((now - _cur.LastEvent).TotalSeconds > _s.IdleSeconds) close = true;
                else if ((now - _cur.Start).TotalMinutes >= _s.SessionMaxMinutes) close = true;
                else if (_cur.Dirty && (DateTime.UtcNow - _cur.LastWrite).TotalSeconds >= 10) flush = true;
            }
        }
        if (close) CloseSession();
        else if (flush) FlushFiles(false);
    }

    /// <summary>Başlık çubuğu olmayan ve bir monitörü tamamen kaplayan pencere (oyun / tam ekran).</summary>
    static bool IsBorderlessFullscreen(IntPtr h)
    {
        try
        {
            if (h == IntPtr.Zero) return false;
            if ((Native.GetWindowLong(h, Native.GWL_STYLE) & Native.WS_CAPTION) == Native.WS_CAPTION) return false;
            if (!Native.GetWindowRect(h, out var r)) return false;
            var b = Screen.FromHandle(h).Bounds;
            return r.Left <= b.Left && r.Top <= b.Top && r.Right >= b.Right && r.Bottom >= b.Bottom;
        }
        catch { return false; }
    }

    bool IgnoredLocked(string proc)
    {
        if (string.IsNullOrEmpty(proc)) return false;
        if (_autoIgnored.Contains(proc)) return true;
        var ex = _s.ExcludedApps;
        if (ex == null) return false;
        foreach (var a in ex)
            if (string.Equals(a, proc, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    static bool Unreadable(UiaInfo? u) =>
        u == null || (string.IsNullOrEmpty(u.Name) && string.IsNullOrEmpty(u.AutoId) &&
                      (u.Type is null or "Pane" or "Window" or "Custom" or "Document" or "Group"));

    /// <summary>Okunamayan tam ekran uygulamada art arda tıklama sayılırsa uygulama atlanır (oyun gürültüsü).</summary>
    void NoteReadability(string proc, bool full, UiaInfo? info)
    {
        // _gate kilidi altında çağrılır
        if (!_s.AutoSkipGames || string.IsNullOrEmpty(proc) || NeverSkip.Contains(proc) || _autoIgnored.Contains(proc)) return;
        if (!full || !Unreadable(info)) { _unreadStreak[proc] = 0; return; }
        _unreadStreak.TryGetValue(proc, out int n);
        _unreadStreak[proc] = ++n;
        if (n < 6) return;
        _autoIgnored.Add(proc);
        _unreadStreak[proc] = 0;
        Log.Info($"Okunamayan tam ekran uygulama atlandı (oyun olabilir): {proc}");
        if (_cur != null)
        {
            var ev = NewEvent("skip");
            ev.Proc = proc;
            ev.Win = _curTitle;
        }
    }

    string GetTitle(IntPtr h)
    {
        if (h == IntPtr.Zero) return "";
        var sb = new StringBuilder(256);
        int n = Native.GetWindowText(h, sb, sb.Capacity);
        return n > 0 ? sb.ToString().Replace("\r", " ").Replace("\n", " ") : "";
    }

    string ProcName(uint pid)
    {
        if (pid == 0) return "";
        if (_procNames.TryGetValue(pid, out var n)) return n;
        try { n = Process.GetProcessById((int)pid).ProcessName; }
        catch { n = ""; }
        if (_procNames.Count > 200) _procNames.Clear();
        _procNames[pid] = n;
        return n;
    }

    // ------------------------------------------------------------------
    // Pencere değişimi
    // ------------------------------------------------------------------

    void TrackWindow(DateTime now, string title, string proc, bool own)
    {
        if (own) return;
        lock (_gate)
        {
            _curTitle = title;
            _curProc = proc;
            if (title != _pendTitle || proc != _pendProc)
            {
                _pendTitle = title;
                _pendProc = proc;
                _pendSince = now;
                return;
            }
            if (title == _emittedTitle && proc == _emittedProc) return;
            if ((now - _pendSince).TotalMilliseconds < 400) return;
            _emittedTitle = title;
            _emittedProc = proc;
            if (_cur == null || (title.Length == 0 && proc.Length == 0)) return;
            if (IgnoredLocked(proc)) return;

            FlushTypedLocked();
            var ev = NewEvent("window");
            ev.Win = title;
            ev.Proc = proc;
            AttachShot(ev, null, null, 450, ShotKind.Window);
            _burstChecked = false;
        }
    }

    // ------------------------------------------------------------------
    // Fare
    // ------------------------------------------------------------------

    void ScanMouse(bool own)
    {
        bool swap = Native.GetSystemMetrics(Native.SM_SWAPBUTTON) != 0;
        foreach (int vk in MouseVks)
        {
            bool down = (Native.GetAsyncKeyState(vk) & 0x8000) != 0;
            bool edge = down && !_prev[vk];
            _prev[vk] = down;
            if (!edge || own) continue;
            if (!Native.GetCursorPos(out var p)) continue;
            string btn = vk == 0x01 ? (swap ? "sağ" : "sol")
                       : vk == 0x02 ? (swap ? "sol" : "sağ")
                       : "orta";
            OnClick(p.X, p.Y, btn);
        }
    }

    internal void OnClick(int x, int y, string btn)
    {
        StepEvent ev;
        string clickProc;
        bool clickFull;
        lock (_gate)
        {
            var now = DateTime.Now;
            if (IgnoredLocked(_curProc)) return;
            if (!EnsureSession(now)) return;

            // Aynı noktaya art arda hızlı tıklama (oyun, tekrar eden tıklama): yeni olay açma, sayacı artır
            var last = _cur!.Events.Count > 0 ? _cur.Events[^1] : null;
            if (last != null && (last.Type == "click" || last.Type == "dblclick") && last.Button == btn
                && last.X.HasValue && last.Y.HasValue
                && Math.Abs(x - last.X.Value) <= 6 && Math.Abs(y - last.Y.Value) <= 6
                && (now - _lastClickEvAt).TotalMilliseconds <= 1500
                && (last.Type == "dblclick" || (last.Repeat ?? 0) > 0
                    || (now - _lastClickEvAt).TotalMilliseconds > Native.GetDoubleClickTime()))
            {
                last.Repeat = (last.Repeat ?? 0) + 1;
                _lastClickEvAt = now;
                _cur.LastEvent = now;
                _cur.Dirty = true;
                _cur.CollapsedClicks++;
                return;
            }
            FlushTypedLocked();

            bool dbl = btn == _lastClickBtn
                       && (now - _lastClickTime).TotalMilliseconds <= Native.GetDoubleClickTime()
                       && Math.Abs(x - _lastClickX) <= 6 && Math.Abs(y - _lastClickY) <= 6;
            _lastClickTime = dbl ? DateTime.MinValue : now;
            _lastClickBtn = btn;
            _lastClickX = x;
            _lastClickY = y;

            ev = NewEvent(dbl ? "dblclick" : "click");
            ev.Button = btn;
            ev.X = x;
            ev.Y = y;
            ev.Win = _curTitle;
            ev.Proc = _curProc;
            _lastClickEvAt = now;
            if (!dbl) AttachShot(ev, x, y, 0, ShotKind.Click);
            _burstChecked = false;
            _uiaPending++;
            clickProc = _curProc;
            clickFull = _curFull;
        }

        _ = Uia.DescribePointAsync(x, y).ContinueWith(t =>
        {
            lock (_gate)
            {
                _uiaPending--;
                if (t.IsCompletedSuccessfully)
                {
                    ev.Element = t.Result;
                    if (_cur != null) _cur.Dirty = true;
                }
                NoteReadability(clickProc, clickFull, t.IsCompletedSuccessfully ? t.Result : null);
            }
        });
    }

    // ------------------------------------------------------------------
    // Klavye
    // ------------------------------------------------------------------

    static bool Down(int vk) => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;

    void ScanKeys(bool own, uint tid)
    {
        IntPtr hkl = IntPtr.Zero;
        for (int vk = 0x08; vk <= 0xFE; vk++)
        {
            bool down = (Native.GetAsyncKeyState(vk) & 0x8000) != 0;
            bool edge = down && !_prev[vk];
            _prev[vk] = down;
            if (!edge || own || ModKeys.Contains(vk)) continue;
            if (hkl == IntPtr.Zero) hkl = Native.GetKeyboardLayout(tid);
            OnKey(vk, hkl);
        }
    }

    void OnKey(int vk, IntPtr hkl)
    {
        bool ctrl = Down(0x11), alt = Down(0x12), shift = Down(0x10), win = Down(0x5B) || Down(0x5C);
        string? named = NamedKey(vk);
        string? token;

        if (win || (ctrl && !alt) || (alt && !ctrl))
        {
            token = "[" + (ctrl ? "Ctrl+" : "") + (alt ? "Alt+" : "") + (shift ? "Shift+" : "") + (win ? "Win+" : "")
                    + (named?.Trim('[', ']') ?? KeyLabel(vk)) + "]";
        }
        else if (named != null)
        {
            token = named;
        }
        else
        {
            token = Translate(vk, hkl, shift, ctrl && alt);
            if (string.IsNullOrEmpty(token)) token = ctrl && alt ? "[Ctrl+Alt+" + KeyLabel(vk) + "]" : null;
        }
        if (token == null) return;
        AddToken(token);
    }

    internal void AddToken(string token)
    {
        lock (_gate)
        {
            var now = DateTime.Now;
            if (IgnoredLocked(_curProc)) return;
            if (!EnsureSession(now)) return;
            _lastKey = now;
            _cur!.LastEvent = now;

            if (_s.CaptureTyping && !_burstChecked)
            {
                _burstChecked = true;
                StartFocusCheckLocked();
            }

            bool control = token.Length > 1 && token[0] == '[';
            string t = token;
            if (!_s.CaptureTyping && !control) t = "•";

            if (_checking) _held.Append(t);
            else if (_masked)
            {
                if (!_maskNoted) { _typed.Append(MaskNote); _maskNoted = true; }
                if (control && t != "[⌫]") _typed.Append(t);
            }
            else _typed.Append(t);

            if (token == "[Tab]" || token == "[Enter]" || token == "[Shift+Tab]")
            {
                _burstChecked = false;
                _maskNoted = false;
            }
        }
    }

    void StartFocusCheckLocked()
    {
        if (_checking) return;
        _checking = true;
        _ = Task.Run(async () =>
        {
            bool pw = await Uia.FocusIsPasswordAsync().ConfigureAwait(false);
            lock (_gate)
            {
                _masked = pw;
                _checking = false;
                if (pw)
                {
                    if (_held.Length > 0 && !_maskNoted) { _typed.Append(MaskNote); _maskNoted = true; }
                    foreach (Match m in Regex.Matches(_held.ToString(), @"\[[^\]]+\]"))
                        if (m.Value != "[⌫]") _typed.Append(m.Value);
                }
                else
                {
                    _typed.Append(_held);
                }
                _held.Clear();
            }
        });
    }

    void FlushTypedLocked()
    {
        if (_typed.Length == 0 || _cur == null) return;
        var ev = NewEvent("type");
        ev.Text = _typed.ToString();
        ev.Win = _curTitle;
        ev.Proc = _curProc;
        _typed.Clear();
        _maskNoted = false;
        _burstChecked = false;
        AttachShot(ev, null, null, 0, ShotKind.Type);
    }

    static string? NamedKey(int vk) => vk switch
    {
        0x08 => "[⌫]",
        0x09 => "[Tab]",
        0x0D => "[Enter]",
        0x1B => "[Esc]",
        0x21 => "[PgUp]",
        0x22 => "[PgDn]",
        0x23 => "[End]",
        0x24 => "[Home]",
        0x25 => "[←]",
        0x26 => "[↑]",
        0x27 => "[→]",
        0x28 => "[↓]",
        0x2D => "[Ins]",
        0x2E => "[Del]",
        >= 0x70 and <= 0x87 => $"[F{vk - 0x70 + 1}]",
        _ => null,
    };

    static string KeyLabel(int vk)
    {
        if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
        if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
        if (vk == 0x20) return "Boşluk";
        return $"Tuş{vk:X2}";
    }

    /// <summary>Basılan tuşun mevcut klavye düzenindeki karakterini (Türkçe Q/F dahil) verir.</summary>
    static string? Translate(int vk, IntPtr hkl, bool shift, bool altGr)
    {
        try
        {
            var state = new byte[256];
            if (shift) { state[0x10] = 0x80; state[0xA0] = 0x80; }
            if (altGr) { state[0x11] = 0x80; state[0x12] = 0x80; state[0xA2] = 0x80; state[0xA5] = 0x80; }
            if ((Native.GetKeyState(0x14) & 1) != 0) state[0x14] = 0x01;
            if ((Native.GetKeyState(0x90) & 1) != 0) state[0x90] = 0x01;
            uint scan = Native.MapVirtualKeyEx((uint)vk, 0, hkl);
            var sb = new StringBuilder(8);
            int r = Native.ToUnicodeEx((uint)vk, scan, state, sb, sb.Capacity, 0x4, hkl);
            if (r <= 0) return null;
            var s = sb.ToString(0, Math.Min(r, sb.Length));
            if (s.Length == 0 || char.IsControl(s[0])) return null;
            return s;
        }
        catch
        {
            return null;
        }
    }

    // ------------------------------------------------------------------
    // Görev adı ve not
    // ------------------------------------------------------------------

    public void SetTask(string name)
    {
        name = (name ?? "").Trim();
        lock (_gate)
        {
            _task = name;
            _taskSet = DateTime.Now;
            if (_cur != null && name.Length > 0)
            {
                _cur.Task = name;
                var ev = NewEvent("task");
                ev.Text = name;
            }
        }
    }

    public void ClearTask()
    {
        lock (_gate)
        {
            _task = "";
            _taskSet = DateTime.MinValue;
        }
    }

    public void AddNote(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return;
        lock (_gate)
        {
            if (!EnsureSession(DateTime.Now)) return;
            FlushTypedLocked();
            var ev = NewEvent("note");
            ev.Text = text;
            ev.Win = _curTitle;
            ev.Proc = _curProc;
            AttachShot(ev, null, null, 350, ShotKind.Note);
        }
    }

    // ------------------------------------------------------------------
    // Oturum yaşam döngüsü
    // ------------------------------------------------------------------

    bool EnsureSession(DateTime now)
    {
        if (!_s.IsRecordingNow(now)) return false;
        if (_cur != null) return true;
        if (now < _nextSessionTry) return false;
        try
        {
            if (!StorageManager.HasEnoughSpace(_s))
            {
                _nextSessionTry = now.AddSeconds(60);
                return false;
            }

            string date = now.ToString("yyyy-MM-dd");
            string id = now.ToString("HHmmss");
            string folder = Path.Combine(Paths.StepsRoot(_s), date, id);
            Directory.CreateDirectory(Path.Combine(folder, "shots"));

            _cur = new Session
            {
                Folder = folder,
                ShotDir = Path.Combine(folder, "shots"),
                Date = date,
                Id = id,
                Task = _task,
                Start = now,
                LastEvent = now,
            };
            _capLogged = false;
            _emittedTitle = _curTitle;
            _emittedProc = _curProc;

            if (_task.Length > 0)
            {
                var te = NewEvent("task");
                te.Text = _task;
            }
            var we = NewEvent("window");
            we.Win = _curTitle;
            we.Proc = _curProc;

            Log.Info("Adım kaydı oturumu açıldı: " + folder);
            var cb = SessionStarted;
            if (cb != null) ThreadPool.QueueUserWorkItem(_ => { try { cb(); } catch { } });
            return true;
        }
        catch (Exception ex)
        {
            _cur = null;
            _nextSessionTry = now.AddSeconds(30);
            Log.Warn("Adım kaydı klasörü oluşturulamadı: " + ex.Message);
            return false;
        }
    }

    StepEvent NewEvent(string type)
    {
        var s = _cur!;
        var now = DateTime.Now;
        s.Counter++;
        s.LastEvent = now;
        s.Dirty = true;
        var ev = new StepEvent { N = s.Counter, Time = now.ToString("HH:mm:ss.fff"), Type = type };
        s.Events.Add(ev);
        return ev;
    }

    // ------------------------------------------------------------------
    // Ekran görüntüsü
    // ------------------------------------------------------------------

    enum ShotKind { Click, Window, Type, Note }

    void AttachShot(StepEvent ev, int? mx, int? my, int delayMs, ShotKind kind)
    {
        var s = _cur!;
        int mode = _s.ShotMode;
        if (mode == 0) return;
        if (s.ShotCount >= _s.ShotMaxPerSession)
        {
            if (!_capLogged)
            {
                _capLogged = true;
                Log.Warn("Oturumdaki ekran görüntüsü sınırına ulaşıldı; bundan sonrası görüntüsüz kaydedilecek.");
            }
            return;
        }

        // Disk ve gönderim yükünü azaltmak için ardışık olaylar aynı görüntüyü paylaşır.
        // Akıllı kip: tıklama başına değil, "ekran durumu" başına görüntü. Not her zaman kendi görüntüsünü alır.
        double since = (DateTime.UtcNow - s.LastShot).TotalMilliseconds;
        bool share = false;
        if (kind != ShotKind.Note)
        {
            if (mode == 1)
            {
                bool noise = string.IsNullOrEmpty(ev.Win) || ev.Win == "Program Manager";
                share = kind switch
                {
                    ShotKind.Click => since < 10_000,
                    ShotKind.Window => noise || since < 3_000,
                    ShotKind.Type => since < 3_000,
                    _ => false,
                };
            }
            else
            {
                share = kind == ShotKind.Click && since < 1_000;
            }
        }
        if (share)
        {
            // Tıklamalar yakın tarihli görüntüyü paylaşır; pencere/yazı olayları için eski görüntü yanıltıcı olur, görüntüsüz kalır
            if (kind == ShotKind.Click && s.LastShotPath.Length > 0)
            {
                ev.Shot = s.LastShotPath;
                return;
            }
            if (kind != ShotKind.Click) return;
        }

        string rel = $"shots/{ev.N:0000}.jpg";
        string path = Path.Combine(s.ShotDir, $"{ev.N:0000}.jpg");
        ev.Shot = rel;
        s.LastShotPath = rel;
        s.LastShot = DateTime.UtcNow;
        s.ShotCount++;

        s.Pending.RemoveAll(t => t.IsCompleted);
        var cfg = _s;
        s.Pending.Add(Task.Run(async () =>
        {
            if (delayMs > 0) await Task.Delay(delayMs).ConfigureAwait(false);
            byte[]? prev;
            lock (_gate) prev = s.LastThumb;
            var res = CaptureShot(path, mx, my, cfg.ShotMaxWidth, cfg.ShotQuality, prev);
            lock (_gate)
            {
                if (res.Saved)
                {
                    s.LastThumb = res.Thumb;
                    s.SavedRel = rel;
                }
                else if (res.Failed || !res.Saved)
                {
                    // Ekran öncekiyle aynı (veya alınamadı): bu olayların görüntüsü önceki kayıtlı görüntüye bağlanır
                    string? fallback = s.SavedRel;
                    foreach (var e in s.Events)
                        if (e.Shot == rel) e.Shot = fallback;
                    if (s.LastShotPath == rel) s.LastShotPath = fallback ?? "";
                    s.ShotCount--;
                    s.Dirty = true;
                }
            }
        }));
    }

    internal readonly record struct ShotResult(bool Saved, bool Failed, byte[]? Thumb);

    const int ThumbW = 192, ThumbH = 108;

    static byte[] Thumb(Bitmap src)
    {
        using var t = new Bitmap(ThumbW, ThumbH, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(t))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(src, 0, 0, ThumbW, ThumbH);
        }
        var data = t.LockBits(new Rectangle(0, 0, ThumbW, ThumbH), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            var raw = new byte[data.Stride * ThumbH];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, raw, 0, raw.Length);
            var gray = new byte[ThumbW * ThumbH];
            for (int y = 0; y < ThumbH; y++)
                for (int x = 0; x < ThumbW; x++)
                {
                    int i = y * data.Stride + x * 3;
                    gray[y * ThumbW + x] = (byte)((raw[i] * 29 + raw[i + 1] * 150 + raw[i + 2] * 77) >> 8);
                }
            return gray;
        }
        finally
        {
            t.UnlockBits(data);
        }
    }

    /// <summary>Ekran önceki kayıtlı görüntüden belirgin biçimde farklı değilse true.</summary>
    static bool Unchanged(byte[] a, byte[]? b)
    {
        if (b == null || a.Length != b.Length) return false;
        int diff = 0;
        for (int i = 0; i < a.Length; i++)
            if (Math.Abs(a[i] - b[i]) > 10 && ++diff >= 3) return false;
        return true;
    }

    /// <summary>Ekranı kaydeder; önceki görüntüyle aynıysa dosya yazmaz (disk tasarrufu).</summary>
    internal static ShotResult CaptureShot(string path, int? mx, int? my, int maxWidth, int quality, byte[]? prevThumb = null)
    {
        try
        {
            Native.GetCursorPos(out var c);
            var b = Screen.FromPoint(new Point(c.X, c.Y)).Bounds;
            using var full = new Bitmap(b.Width, b.Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(full))
                g.CopyFromScreen(b.Location, Point.Empty, b.Size);

            var thumb = Thumb(full);
            if (Unchanged(thumb, prevThumb)) return new ShotResult(false, false, null);

            if (mx.HasValue && my.HasValue)
            {
                using var g = Graphics.FromImage(full);
                int cx = mx.Value - b.X, cy = my.Value - b.Y;
                using var red = new Pen(Color.Red, 3);
                using var yel = new Pen(Color.Yellow, 1);
                g.DrawEllipse(red, cx - 16, cy - 16, 32, 32);
                g.DrawEllipse(yel, cx - 19, cy - 19, 38, 38);
            }

            if (b.Width > maxWidth)
            {
                int h = (int)(b.Height * (double)maxWidth / b.Width);
                using var small = new Bitmap(maxWidth, h, PixelFormat.Format24bppRgb);
                using (var g2 = Graphics.FromImage(small))
                {
                    g2.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g2.DrawImage(full, 0, 0, maxWidth, h);
                }
                SaveJpeg(small, path, quality);
            }
            else
            {
                SaveJpeg(full, path, quality);
            }
            return new ShotResult(true, false, thumb);
        }
        catch (Exception ex)
        {
            Log.Warn("Ekran görüntüsü alınamadı: " + ex.Message);
            return new ShotResult(false, true, null);
        }
    }

    static void SaveJpeg(Bitmap bmp, string path, int quality)
    {
        var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var ep = new EncoderParameters(1);
        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)Math.Clamp(quality, 30, 95));
        bmp.Save(path, codec, ep);
    }

    // ------------------------------------------------------------------
    // Dosyalar
    // ------------------------------------------------------------------

    void FlushFiles(bool final)
    {
        Session? s;
        List<StepEvent> snap;
        lock (_gate)
        {
            s = _cur;
            if (s == null) return;
            snap = s.Events.ToList();
            s.Dirty = false;
            s.LastWrite = DateTime.UtcNow;
        }
        WriteFiles(s, snap, final);
    }

    void WriteFiles(Session s, List<StepEvent> events, bool final)
    {
        try
        {
            var jl = new StringBuilder();
            foreach (var e in events) jl.AppendLine(JsonSerializer.Serialize(e, JsonOpt));
            File.WriteAllText(Path.Combine(s.Folder, "adimlar.jsonl"), jl.ToString(), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(s.Folder, "adimlar.md"), BuildMarkdown(s, events, final), new UTF8Encoding(true));
        }
        catch (Exception ex)
        {
            Log.Warn("Adım dosyaları yazılamadı: " + ex.Message);
        }
    }

    static string Clean(string? t) => (t ?? "").Replace("`", "'").Replace("\r", " ").Replace("\n", " ");

    static string ElementText(UiaInfo? u)
    {
        if (u == null) return "";
        var sb = new StringBuilder(" · öğe: ");
        sb.Append(u.Type ?? "?");
        if (!string.IsNullOrEmpty(u.Name)) sb.Append($" \"{Clean(u.Name)}\"");
        var extra = new List<string>();
        if (!string.IsNullOrEmpty(u.AutoId)) extra.Add("id=" + Clean(u.AutoId));
        if (!string.IsNullOrEmpty(u.Class)) extra.Add("sınıf=" + Clean(u.Class));
        if (extra.Count > 0) sb.Append(" (" + string.Join(", ", extra) + ")");
        if (!string.IsNullOrEmpty(u.Value)) sb.Append($" · değer: \"{Clean(u.Value)}\"");
        if (!string.IsNullOrEmpty(u.Path)) sb.Append($" · yol: {Clean(u.Path)}");
        return sb.ToString();
    }

    internal static string Describe(StepEvent e)
    {
        string w = string.IsNullOrEmpty(e.Win) && string.IsNullOrEmpty(e.Proc)
            ? ""
            : $" · pencere: \"{Clean(e.Win)}\"" + (string.IsNullOrEmpty(e.Proc) ? "" : $" ({e.Proc})");
        string shot = string.IsNullOrEmpty(e.Shot) ? "" : $" · görüntü: {e.Shot}";
        switch (e.Type)
        {
            case "click":
            case "dblclick":
                return $"{(e.Type == "dblclick" ? "ÇİFT TIK" : "TIK")} ({e.Button}) x={e.X}, y={e.Y}{(e.Repeat > 0 ? $" ×{e.Repeat + 1}" : "")}{w}{ElementText(e.Element)}{shot}";
            case "skip":
                return $"**ATLANDI:** \"{Clean(e.Win)}\" ({e.Proc}) tam ekran ve ekran okunamıyor (oyun olabilir); bu uygulama için tık/yazı/görüntü kaydı durduruldu.";
            case "type":
                return $"YAZILDI: `{Clean(e.Text)}`{w}{shot}";
            case "window":
                return $"PENCERE: \"{Clean(e.Win)}\" ({e.Proc}){shot}";
            case "note":
                return $"**NOT:** {Clean(e.Text)}{w}{shot}";
            case "task":
                return $"**GÖREV:** {Clean(e.Text)}";
            default:
                return e.Type;
        }
    }

    string BuildMarkdown(Session s, List<StepEvent> events, bool final)
    {
        var sb = new StringBuilder();
        string task = string.IsNullOrEmpty(s.Task) ? "Genel (görev adı verilmedi)" : s.Task;
        sb.AppendLine($"# Adım kaydı — {task}");
        sb.AppendLine();
        sb.AppendLine($"- Bilgisayar: {Paths.PcDisplayName(_s)} · Windows kullanıcısı: {Environment.UserName}");
        sb.AppendLine($"- Başlangıç: {s.Start:yyyy-MM-dd HH:mm:ss}" +
                      (final ? $" · Bitiş: {s.LastEvent:HH:mm:ss}" : " · (oturum sürüyor, dosya henüz tamamlanmadı)"));
        try
        {
            var p = Screen.PrimaryScreen;
            if (p != null)
                sb.AppendLine($"- Ekran: {p.Bounds.Width}x{p.Bounds.Height} · monitör sayısı: {Screen.AllScreens.Length}");
        }
        catch { }
        sb.AppendLine("- Ekran görüntüleri `shots/` klasöründe (olay numarasıyla aynı ad). Tıklamalarda kırmızı halka = tıklanan yer.");
        sb.AppendLine("- Aynı zaman aralığının videosu kayıt klasöründe ayrıca durur (oturum.json içinde dosya adları yazılı).");
        sb.AppendLine();
        sb.AppendLine("## Olaylar");
        sb.AppendLine();
        foreach (var e in events)
            sb.AppendLine($"{e.N}. `{(e.Time.Length >= 8 ? e.Time[..8] : e.Time)}` {Describe(e)}");
        return sb.ToString();
    }

    static readonly Regex VideoStamp = new(@"^Kayit_(\d{4})-(\d{2})-(\d{2})_(\d{2})-(\d{2})-(\d{2})", RegexOptions.Compiled);

    List<string> FindVideos(DateTime start, DateTime end)
    {
        var list = new List<string>();
        try
        {
            if (!Directory.Exists(_s.OutputFolder)) return list;
            foreach (var f in Directory.GetFiles(_s.OutputFolder, Paths.FilePrefix + "*.mp4"))
            {
                var name = Path.GetFileName(f);
                var m = VideoStamp.Match(name);
                if (!m.Success) continue;
                var st = new DateTime(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value),
                    int.Parse(m.Groups[4].Value), int.Parse(m.Groups[5].Value), int.Parse(m.Groups[6].Value));
                var last = File.GetLastWriteTime(f);
                if (st <= end.AddSeconds(5) && last >= start.AddSeconds(-5))
                    list.Add(name.Replace(Paths.RecExt, ".mp4"));
            }
        }
        catch { }
        list.Sort(StringComparer.Ordinal);
        return list.Distinct().ToList();
    }

    public void CloseSession()
    {
        // yazılan kısa bir metin varsa ve şifre denetimi sürüyorsa kısa süre bekle
        for (int i = 0; i < 15; i++)
        {
            lock (_gate) { if (!_checking) break; }
            Thread.Sleep(100);
        }

        Session? s;
        lock (_gate)
        {
            if (_cur == null) return;
            FlushTypedLocked();
            s = _cur;
            _cur = null;
            _burstChecked = false;
            _held.Clear();
        }

        // ekran görüntüleri ve öğe okumaları bitsin
        try
        {
            Task[] pend;
            lock (_gate) pend = s.Pending.ToArray();
            Task.WaitAll(pend, 4000);
        }
        catch { }
        for (int i = 0; i < 25; i++)
        {
            lock (_gate) { if (_uiaPending <= 0) break; }
            Thread.Sleep(100);
        }

        List<StepEvent> snap;
        lock (_gate) snap = s.Events.ToList();

        int clicks = snap.Where(e => e.Type is "click" or "dblclick").Sum(e => 1 + (e.Repeat ?? 0));
        int typings = snap.Count(e => e.Type == "type");
        int notes = snap.Count(e => e.Type == "note");
        if (clicks + typings + notes == 0)
        {
            try { Directory.Delete(s.Folder, true); } catch { }
            return;
        }

        WriteFiles(s, snap, true);

        var info = new SessionInfo
        {
            Machine = Environment.MachineName,
            Label = _s.PcLabel ?? "",
            User = Environment.UserName,
            Date = s.Date,
            Id = s.Id,
            Task = s.Task,
            Start = s.Start,
            End = s.LastEvent,
            Events = snap.Count,
            Clicks = clicks,
            Typings = typings,
            Notes = notes,
            Shots = s.ShotCount,
            Videos = FindVideos(s.Start, s.LastEvent),
        };

        string folder = s.Folder;
        try
        {
            string suffix = Paths.SafeName(string.IsNullOrEmpty(s.Task) ? "Genel" : s.Task);
            string target = Path.Combine(Path.GetDirectoryName(folder)!, $"{s.Id}_{suffix}");
            if (!Directory.Exists(target))
            {
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        Directory.Move(folder, target);
                        folder = target;
                        break;
                    }
                    catch (IOException) when (attempt < 4) { Thread.Sleep(500); }
                    catch (UnauthorizedAccessException) when (attempt < 4) { Thread.Sleep(500); }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Oturum klasörü yeniden adlandırılamadı: " + ex.Message);
        }
        info.Folder = Path.GetFileName(folder);

        try
        {
            File.WriteAllText(Path.Combine(folder, "oturum.json"), JsonSerializer.Serialize(info, JsonIndented), new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            Log.Warn("oturum.json yazılamadı: " + ex.Message);
        }

        Log.Info($"Adım kaydı oturumu kapandı: {info.Folder} — {info.Events} olay, {info.Clicks} tık, {info.Shots} görüntü");
        try { SessionClosed?.Invoke(info); } catch (Exception ex) { Log.Warn("Oturum kapanış işleyicisi: " + ex.Message); }
    }

    // ------------------------------------------------------------------
    // Kendini-test için kancalar
    // ------------------------------------------------------------------

    internal void TestSetContext(string title, string proc)
    {
        lock (_gate)
        {
            _curTitle = title;
            _curProc = proc;
        }
    }

    internal void TestFlushTyped()
    {
        lock (_gate) FlushTypedLocked();
    }
}
