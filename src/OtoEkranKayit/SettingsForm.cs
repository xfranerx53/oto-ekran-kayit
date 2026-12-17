using System.Diagnostics;

namespace OtoEkranKayit;

internal sealed class SettingsForm : Form
{
    sealed record Item(string Text, string Value)
    {
        public override string ToString() => Text;
    }

    readonly TrayApp _app;
    AppSettings _s;
    readonly ToolTip _tip = new() { AutoPopDelay = 20000, InitialDelay = 400 };

    // Genel
    CheckBox _chkAuto = null!, _chkClicks = null!, _chkKeyboard = null!, _chkStartup = null!,
             _chkHotkeys = null!, _chkNotify = null!, _chkUpdate = null!, _chkAutoInstall = null!;
    NumericUpDown _numIdle = null!, _numThreshold = null!;

    // Kayıt
    ComboBox _cmbMonitor = null!, _cmbFps = null!, _cmbQuality = null!, _cmbScale = null!,
             _cmbEncoder = null!, _cmbAudio = null!;
    CheckBox _chkCursor = null!;
    CheckBox _chkSched = null!;
    readonly CheckBox[] _chkDays = new CheckBox[7]; // indeks = DayOfWeek (0 = Pazar)
    DateTimePicker _dtStart = null!, _dtEnd = null!;
    Label _lblSched = null!;
    NumericUpDown _numSegment = null!;

    // Öğrenme
    TextBox _txtLabel = null!;
    CheckBox _chkAutoDrive = null!;
    CheckBox _chkLearn = null!, _chkTyping = null!, _chkPrompt = null!, _chkVideos = null!;
    ComboBox _cmbShots = null!;
    TextBox _txtDelivery = null!, _txtExclude = null!;
    CheckBox _chkSkipGames = null!;
    NumericUpDown _numKeep = null!;
    Label _lblLearnStats = null!;

    // Depolama
    TextBox _txtFolder = null!;
    NumericUpDown _numDays = null!, _numMaxGB = null!, _numMinFree = null!, _numMinClip = null!;
    Label _lblStats = null!;

    // Hakkında
    Label _lblFfmpeg = null!, _lblEncoder = null!;
    // Üst şerit: ana aç/kapat
    Label _lblState = null!;
    Button _btnPower = null!;
    readonly System.Windows.Forms.Timer _stateTimer = new() { Interval = 300 };
    Button _btnRedetect = null!;

    public SettingsForm(TrayApp app, AppSettings s)
    {
        _app = app;
        _s = s;

        Text = $"{Paths.AppName} — Ayarlar";
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(660, 656);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(BuildGeneral());
        tabs.TabPages.Add(BuildRecording());
        tabs.TabPages.Add(BuildLearning());
        tabs.TabPages.Add(BuildStorage());
        tabs.TabPages.Add(BuildAbout());
        root.Controls.Add(tabs, 0, 1);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(8),
        };
        var btnSave = new Button { Text = "Kaydet", AutoSize = true, MinimumSize = new Size(100, 32) };
        var btnCancel = new Button { Text = "İptal", AutoSize = true, MinimumSize = new Size(100, 32) };
        var btnReset = new Button { Text = "Varsayılana dön", AutoSize = true, MinimumSize = new Size(130, 32) };
        btnSave.Click += (_, _) => SaveAndClose();
        btnCancel.Click += (_, _) => Close();
        btnReset.Click += (_, _) =>
        {
            if (MessageBox.Show("Tüm ayarlar varsayılan değerlere döndürülsün mü? (Kaydet'e basana kadar uygulanmaz)",
                    Paths.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                var d = new AppSettings { DetectedEncoder = _s.DetectedEncoder, PcLabel = _s.PcLabel, SettingsVersion = _s.SettingsVersion };
                _s = d;
                LoadToControls();
            }
        };
        buttons.Controls.AddRange(new Control[] { btnSave, btnCancel, btnReset });
        root.Controls.Add(buttons, 0, 2);
        var power = BuildPowerBar();
        power.TabIndex = 10; // açılışta odak ve Enter bu düğmeye gelmesin
        root.Controls.Add(power, 0, 0);
        Controls.Add(root);

        AcceptButton = btnSave;
        CancelButton = btnCancel;

        LoadToControls();
        Shown += (_, _) => { if (string.IsNullOrWhiteSpace(_txtLabel.Text)) _txtLabel.Focus(); };
    }

    // ------------------------------------------------------------------
    // Aç / kapat şeridi (Kaydet'e basmadan hemen uygulanır)
    // ------------------------------------------------------------------

    Control BuildPowerBar()
    {
        var bar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            AutoSize = true,
            Padding = new Padding(8, 6, 8, 6),
        };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _lblState = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Font = new Font(Font.FontFamily, 10.5f, FontStyle.Bold) };
        _btnPower = new Button { AutoSize = true, MinimumSize = new Size(150, 36), Anchor = AnchorStyles.Right };
        _tip.SetToolTip(_btnPower, "Kapalıyken video da adım kaydı da (tıklama, yazılan, ekran görüntüsü) durur. Hemen uygulanır. Kısayol: Ctrl+Alt+P");
        _btnPower.Click += (_, _) =>
        {
            _app.ToggleRecording();
            RefreshState();
        };
        bar.Controls.Add(_lblState, 0, 0);
        bar.Controls.Add(_btnPower, 1, 0);

        // tepsi menüsü veya kısayolla değişirse pencere de güncellensin
        _stateTimer.Tick += (_, _) => RefreshState();
        _stateTimer.Start();
        FormClosed += (_, _) => _stateTimer.Dispose();
        RefreshState();
        return bar;
    }

    void RefreshState()
    {
        bool on = _app.Current.RecordingEnabled;
        string text = _app.StatusText();
        if (_lblState.Text != text) _lblState.Text = text;
        _lblState.ForeColor = on ? SystemColors.ControlText : Color.FromArgb(180, 30, 40);
        string btn = on ? "■ Kaydı KAPAT" : "● Kaydı AÇ";
        if (_btnPower.Text != btn) _btnPower.Text = btn;
    }

    // ------------------------------------------------------------------
    // Sekmeler
    // ------------------------------------------------------------------

    static TableLayoutPanel NewTable()
    {
        var t = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            AutoScroll = true,
            Padding = new Padding(12),
        };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return t;
    }

    static void AddRow(TableLayoutPanel t, string label, Control c)
    {
        var l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 12, 8) };
        c.Margin = new Padding(3, 5, 3, 5);
        c.Anchor = AnchorStyles.Left;
        int row = t.RowCount++;
        t.Controls.Add(l, 0, row);
        t.Controls.Add(c, 1, row);
    }

    /// <summary>Satırları üstte topla; kalan boşluğu en alttaki boş satır alsın.</summary>
    static void Finish(TableLayoutPanel t)
    {
        t.RowStyles.Clear();
        for (int i = 0; i < t.RowCount; i++) t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowCount++;
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
    }

    static void AddWide(TableLayoutPanel t, Control c)
    {
        c.Margin = new Padding(3, 6, 3, 6);
        c.Anchor = AnchorStyles.Left;
        int row = t.RowCount++;
        t.Controls.Add(c, 0, row);
        t.SetColumnSpan(c, 2);
    }

    CheckBox Check(string text, string tip)
    {
        var c = new CheckBox { Text = text, AutoSize = true };
        _tip.SetToolTip(c, tip);
        return c;
    }

    NumericUpDown Num(int min, int max, string tip)
    {
        var n = new NumericUpDown { Minimum = min, Maximum = max, Width = 90, TextAlign = HorizontalAlignment.Right };
        _tip.SetToolTip(n, tip);
        return n;
    }

    static ComboBox Combo(int width, params Item[] items)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = width };
        c.Items.AddRange(items.Cast<object>().ToArray());
        return c;
    }

    TabPage BuildGeneral()
    {
        var page = new TabPage("Genel");
        var t = NewTable();

        _txtLabel = new TextBox { Width = 300, MaxLength = 40 };
        _tip.SetToolTip(_txtLabel, "Bu bilgisayara verdiğiniz ad (örn. Genel Muhasebeci, Yeni Muhasebeci). Teslim klasörü adında ve paket başlıklarında görünür; birden fazla bilgisayarda kayıtların karışmaması için her bilgisayara farklı bir ad verin.");
        AddRow(t, "Bu bilgisayarın adı (etiket):", _txtLabel);

        _chkAuto = Check("Fare hareket edince otomatik kayıt başlat",
            "Kapalıysa uygulama kendiliğinden kayda başlamaz; yalnızca elle (menü veya Ctrl+Alt+R) kayıt alırsınız.");
        AddWide(t, _chkAuto);

        BuildScheduleRows(t);

        _numIdle = Num(5, 3600, "Fare bu süre boyunca hiç kıpırdamazsa kayıt otomatik biter. Örn. 60 = 1 dakika.");
        AddRow(t, "Hareketsiz kalınca kaydı bitir (saniye):", _numIdle);

        _numThreshold = Num(1, 200, "Küçük titreşimlerin kaydı başlatmaması için en az bu kadar piksel hareket gerekir. Küçük değer = daha hassas.");
        AddRow(t, "Hareket hassasiyeti (piksel):", _numThreshold);

        _chkClicks = Check("Fare tıklaması da etkinlik sayılsın",
            "Fare düğmesine basmak da \"hareket\" kabul edilir (kayıt başlar / bekleme süresi sıfırlanır).");
        AddWide(t, _chkClicks);

        _chkKeyboard = Check("Klavye tuşları da etkinlik sayılsın",
            "Klavyede yazarken fare durgun olsa bile kayıt devam etsin / başlasın.");
        AddWide(t, _chkKeyboard);

        _chkStartup = Check("Windows ile birlikte başlat",
            "Bilgisayar açıldığında uygulama tepsiye sessizce yerleşir.");
        AddWide(t, _chkStartup);

        _chkHotkeys = Check("Kısayol tuşlarını etkinleştir (Ctrl+Alt+R, P, N)",
            "Ctrl+Alt+R: kaydı elle başlat/durdur.\nCtrl+Alt+P: kaydı tamamen kapat/aç.\nCtrl+Alt+N: öğrenme notu ekle.");
        AddWide(t, _chkHotkeys);

        _chkNotify = Check("Kayıt başladı/bitti bildirimlerini göster",
            "Hatalar ve önemli uyarılar bu seçenekten bağımsız olarak her zaman gösterilir.");
        AddWide(t, _chkNotify);

        _chkUpdate = Check("Güncellemeleri otomatik denetle",
            "Günde en fazla bir kez GitHub'da yeni sürüm olup olmadığına bakar.");
        AddWide(t, _chkUpdate);

        _chkAutoInstall = Check("Yeni sürümü boş zamanda kendiliğinden kur",
            "Yeni sürüm çıkınca, bilgisayar boştayken (kayıt yokken) otomatik indirilip kurulur; uygulama kısa süre kapanıp yeniden açılır.");
        AddWide(t, _chkAutoInstall);

        Finish(t);
        page.Controls.Add(t);
        return page;
    }

    static readonly (string Name, DayOfWeek Day)[] DayList =
    {
        ("Pzt", DayOfWeek.Monday), ("Sal", DayOfWeek.Tuesday), ("Çar", DayOfWeek.Wednesday), ("Per", DayOfWeek.Thursday),
        ("Cum", DayOfWeek.Friday), ("Cmt", DayOfWeek.Saturday), ("Paz", DayOfWeek.Sunday),
    };

    void BuildScheduleRows(TableLayoutPanel t)
    {
        _chkSched = Check("Yalnızca çalışma saatlerinde kayıt al",
            "Açıksa video ve adım kaydı sadece seçtiğiniz gün ve saat aralığında çalışır; dışında hiçbir şey kaydedilmez. Kayıt sürerken saat dolarsa kayıt kendiliğinden biter. Ana şalter (Kaydı KAPAT) bundan bağımsız olarak her zaman önceliklidir.");
        AddWide(t, _chkSched);

        var days = new FlowLayoutPanel { AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.LeftToRight };
        foreach (var (name, day) in DayList)
        {
            var c = new CheckBox { Text = name, AutoSize = true, Margin = new Padding(0, 0, 8, 0) };
            _chkDays[(int)day] = c;
            days.Controls.Add(c);
        }
        AddRow(t, "Günler:", days);

        _dtStart = TimeBox();
        _dtEnd = TimeBox();
        var hours = new FlowLayoutPanel { AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.LeftToRight };
        hours.Controls.Add(_dtStart);
        hours.Controls.Add(new Label { Text = "–", AutoSize = true, Margin = new Padding(6, 6, 6, 0) });
        hours.Controls.Add(_dtEnd);
        AddRow(t, "Saat aralığı (başlangıç – bitiş):", hours);
        _tip.SetToolTip(_dtStart, "Kayıt bu saatten itibaren alınır.");
        _tip.SetToolTip(_dtEnd, "Kayıt bu saatte biter. Bitiş başlangıçtan küçükse gece yarısını aşar (örn. 22:00 – 06:00 gece vardiyası); ikisi aynıysa gün boyu.");

        _lblSched = new Label { AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(520, 0) };
        AddWide(t, _lblSched);

        void Sync()
        {
            bool on = _chkSched.Checked;
            foreach (var c in _chkDays) c.Enabled = on;
            _dtStart.Enabled = _dtEnd.Enabled = on;
            UpdateSchedHint();
        }
        _chkSched.CheckedChanged += (_, _) => Sync();
        foreach (var c in _chkDays) c.CheckedChanged += (_, _) => UpdateSchedHint();
        _dtStart.ValueChanged += (_, _) => UpdateSchedHint();
        _dtEnd.ValueChanged += (_, _) => UpdateSchedHint();
        _syncSched = Sync;
    }

    Action _syncSched = () => { };

    static DateTimePicker TimeBox() => new DateTimePicker
    {
        Format = DateTimePickerFormat.Custom,
        CustomFormat = "HH:mm",
        ShowUpDown = true,
        Width = 70,
    };

    static DateTime AtMinute(int m) => DateTime.Today.AddMinutes(m);
    static int ToMinute(DateTime d) => d.Hour * 60 + d.Minute;

    void UpdateSchedHint()
    {
        if (_lblSched == null) return;
        if (!_chkSched.Checked) { _lblSched.Text = "Kapalı: kayıt, ana şalter açık olduğu sürece 7 gün 24 saat alınır."; return; }
        if (!_chkDays.Any(c => c.Checked)) { _lblSched.Text = "Hiç gün seçilmedi: kayıt hiçbir zaman alınmaz."; return; }
        int a = ToMinute(_dtStart.Value), b = ToMinute(_dtEnd.Value);
        _lblSched.Text = a == b ? "Seçili günlerde gün boyu kayıt alınır."
            : a < b ? $"Seçili günlerde yalnızca {a / 60:00}:{a % 60:00} – {b / 60:00}:{b % 60:00} arasında kayıt alınır."
            : $"Seçili günlerde {a / 60:00}:{a % 60:00}'da başlayıp ertesi gün {b / 60:00}:{b % 60:00}'da biten (gece yarısını aşan) aralıkta kayıt alınır.";
    }

    TabPage BuildRecording()
    {
        var page = new TabPage("Kayıt");
        var t = NewTable();

        _cmbMonitor = Combo(300);
        _cmbMonitor.Items.Add(new Item("Ana monitör", ""));
        _cmbMonitor.Items.Add(new Item("Tüm monitörler", "ALL"));
        var screens = Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++)
        {
            var sc = screens[i];
            _cmbMonitor.Items.Add(new Item(
                $"Monitör {i + 1}: {sc.Bounds.Width}×{sc.Bounds.Height}{(sc.Primary ? " (ana)" : "")}", sc.DeviceName));
        }
        AddRow(t, "Kaydedilecek ekran:", _cmbMonitor);

        _cmbFps = Combo(120, new Item("5", "5"), new Item("10", "10"), new Item("15 (önerilen)", "15"),
            new Item("20", "20"), new Item("30", "30"));
        AddRow(t, "Saniyedeki kare (FPS):", _cmbFps);

        _cmbQuality = Combo(220, new Item("Düşük (en küçük dosya)", "0"), new Item("Orta (önerilen)", "1"),
            new Item("Yüksek (büyük dosya)", "2"));
        AddRow(t, "Görüntü kalitesi:", _cmbQuality);

        _cmbScale = Combo(220, new Item("%100 (orijinal boyut)", "100"), new Item("%75", "75"),
            new Item("%50 (yarı boyut, küçük dosya)", "50"));
        AddRow(t, "Çözünürlük ölçeği:", _cmbScale);

        _chkCursor = Check("Fare imlecini kayda dahil et", "Kapalıysa imleç görünmez.");
        AddWide(t, _chkCursor);

        _cmbEncoder = Combo(300,
            new Item("Otomatik (önerilen)", "auto"),
            new Item("Yazılım — işlemci (x264)", "x264"),
            new Item("NVIDIA ekran kartı (NVENC)", "nvenc"),
            new Item("Intel ekran kartı (Quick Sync)", "qsv"),
            new Item("AMD ekran kartı (AMF)", "amf"));
        _tip.SetToolTip(_cmbEncoder,
            "Otomatik: bilgisayarınızda çalışan en iyi kodlayıcı seçilir. Ekran kartı kodlayıcısı işlemciyi yormaz.");
        AddRow(t, "Video kodlayıcı:", _cmbEncoder);

        _cmbAudio = Combo(300, new Item("Kapalı (sessiz kayıt)", ""));
        _tip.SetToolTip(_cmbAudio, "İsterseniz mikrofon sesi de kaydedilir. Liste birkaç saniye içinde dolar.");
        AddRow(t, "Mikrofon:", _cmbAudio);

        _numSegment = Num(0, 600, "Uzun kayıtlar bu kadar dakikada bir yeni dosyaya bölünür. 0 = bölme.");
        AddRow(t, "Dosyayı şu kadar dakikada bir böl (0 = bölme):", _numSegment);

        Finish(t);
        page.Controls.Add(t);
        return page;
    }

    TabPage BuildLearning()
    {
        var page = new TabPage("Öğrenme");
        var t = NewTable();

        _chkLearn = Check("Adım kaydını aç (tıklama, yazı, pencere + ekran görüntüsü)",
            "Çalışırken yapılan her adım zaman sırasıyla yazıya ve ekran görüntülerine dökülür. Video yerine Claude'un okuyabileceği paket budur.");
        AddWide(t, _chkLearn);

        _chkTyping = Check("Klavyede yazılanları da kaydet (şifre alanları hariç)",
            "Kapalıysa yazılan harfler yerine yalnızca \"•\" işareti kaydedilir; Enter/Tab gibi tuşlar yine yazılır.");
        AddWide(t, _chkTyping);

        _chkPrompt = Check("Yeni işe başlarken görev adını sor",
            "Köşede küçük bir kutu çıkar; odağı çalmaz. Görev adı paketin adı olur (örn. \"Fatura girişi\").");
        AddWide(t, _chkPrompt);

        _cmbShots = Combo(300, new Item("Kapalı (yalnızca yazılı liste)", "0"),
            new Item("Akıllı — ekran değişince (önerilen)", "1"), new Item("Ayrıntılı — sık, çok yer kaplar", "2"));
        _tip.SetToolTip(_cmbShots, "Akıllı: yalnızca yeni pencere/ekran durumunda, yazı bitince ve notlarda görüntü alır; değişmeyen ekranı tekrar kaydetmez.");
        AddRow(t, "Ekran görüntüsü:", _cmbShots);

        _txtDelivery = new TextBox { Width = 190 };
        _tip.SetToolTip(_txtDelivery, "Adım paketleri bu klasöre kopyalanır. Google Drive masaüstü uygulamasının eşitlediği bir klasör seçerseniz Claude oradan okur. Boş = yalnızca bu bilgisayarda kalır.");
        var btnBrowse = new Button { Text = "Gözat…", AutoSize = true };
        btnBrowse.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { Description = "Adım paketlerinin teslim edileceği klasör (örn. Google Drive içinde)", UseDescriptionForTitle = true };
            if (Directory.Exists(_txtDelivery.Text)) dlg.InitialDirectory = _txtDelivery.Text;
            if (dlg.ShowDialog(this) == DialogResult.OK) _txtDelivery.Text = dlg.SelectedPath;
        };
        var btnDrive = new Button { Text = "Drive'ı bul", AutoSize = true };
        _tip.SetToolTip(btnDrive, "Bu bilgisayarda Google Drive masaüstü uygulaması kuruluysa Drive'ım içinde \"OtoEkranKayit-Teslim\" klasörünü seçer.");
        btnDrive.Click += (_, _) =>
        {
            var p = Paths.DriveDeliveryPath();
            if (p == null)
                MessageBox.Show(this, "Google Drive masaüstü uygulaması bulunamadı. Kurup (drive.google.com/drive/download) bu bilgisayarda oturum açtıktan sonra tekrar deneyin.",
                    Paths.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            else
                _txtDelivery.Text = p;
        };
        var btnOpen = new Button { Text = "Aç", AutoSize = true };
        btnOpen.Click += (_, _) => _app.OpenDeliveryFolder();
        var panel = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
        panel.Controls.AddRange(new Control[] { _txtDelivery, btnBrowse, btnDrive, btnOpen });
        AddRow(t, "Teslim klasörü:", panel);

        _chkAutoDrive = Check("Google Drive bulunursa teslim klasörünü kendiliğinden ayarla",
            "Teslim klasörü boşsa ve bu bilgisayarda Google Drive masaüstü uygulaması varsa, Drive'ım içindeki \"OtoEkranKayit-Teslim\" klasörü otomatik kullanılır. Hiç teslim istemiyorsanız kapatın.");
        AddWide(t, _chkAutoDrive);

        _chkVideos = Check("Videoları da teslim klasörüne kopyala (büyük dosyalar)",
            "Açıksa ham ekran videoları da kopyalanır. Genellikle gerekmez; adım paketi yeterlidir.");
        AddWide(t, _chkVideos);

        _chkSkipGames = Check("Okunamayan tam ekran uygulamaları (oyun) otomatik atla",
            "Başlık çubuğu olmayan tam ekran bir uygulamada art arda tıklamalar okunamıyorsa (oyun gibi) o uygulama için kayıt durdurulur. AnyDesk, uzak masaüstü ve tarayıcılar asla atlanmaz.");
        AddWide(t, _chkSkipGames);
        _txtExclude = new TextBox { Width = 300 };
        _tip.SetToolTip(_txtExclude, "Öğrenme modunda hiç izlenmeyecek uygulamaların işlem adları, virgülle ayrılmış (ör. RelicCardinal, Wow). İşlem adı Görev Yöneticisi'nde .exe olmadan görünen addır.");
        AddRow(t, "Hiç izleme (uygulama adları):", _txtExclude);

        _numKeep = Num(1, 3650, "Teslim edilmiş adım paketleri bu bilgisayarda en fazla bu kadar gün saklanır.");
        AddRow(t, "Yerelde saklama (gün):", _numKeep);

        var btnProbe = new Button { Text = "Ekran okuma testi (Mikro açıkken)…", AutoSize = true };
        _tip.SetToolTip(btnProbe, "Öndeki programın düğme/kutu adlarının Windows tarafından okunup okunamadığını sınar ve rapor yazar.");
        btnProbe.Click += async (_, _) =>
        {
            btnProbe.Enabled = false;
            try { await _app.RunProbeAsync(); } finally { if (!IsDisposed) btnProbe.Enabled = true; }
        };
        AddWide(t, btnProbe);

        _lblLearnStats = new Label { AutoSize = true, ForeColor = SystemColors.GrayText };
        AddWide(t, _lblLearnStats);

        AddWide(t, new Label
        {
            AutoSize = true,
            MaximumSize = new Size(600, 0),
            ForeColor = SystemColors.GrayText,
            Text = "Nasıl öğretilir: işinizi her zamanki gibi yapın. Yeni bir işe başlarken görev adını yazın; bir adımın nedeni veya kuralı varsa Ctrl+Alt+N ile not düşün " +
                   "(örn. \"5.000 TL üstü müdüre sorulur\"). Şifre alanlarına yazılanlar kaydedilmez.",
        });

        Finish(t);
        page.Controls.Add(t);
        return page;
    }

    TabPage BuildStorage()
    {
        var page = new TabPage("Depolama");
        var t = NewTable();

        _txtFolder = new TextBox { Width = 215 };
        var btnBrowse = new Button { Text = "Gözat…", AutoSize = true };
        btnBrowse.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { Description = "Kayıtların saklanacağı klasör", UseDescriptionForTitle = true };
            if (Directory.Exists(_txtFolder.Text)) dlg.InitialDirectory = _txtFolder.Text;
            if (dlg.ShowDialog(this) == DialogResult.OK) _txtFolder.Text = dlg.SelectedPath;
        };
        var btnOpen = new Button { Text = "Aç", AutoSize = true };
        btnOpen.Click += (_, _) => _app.OpenOutputFolder();
        var folderPanel = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
        folderPanel.Controls.AddRange(new Control[] { _txtFolder, btnBrowse, btnOpen });
        AddRow(t, "Kayıt klasörü:", folderPanel);

        _numMinClip = Num(0, 3600, "Bu süreden kısa kayıtlar (yanlışlıkla fare kıpırdaması) otomatik silinir. 0 = silme.");
        AddRow(t, "Şundan kısa kayıtları sil (saniye):", _numMinClip);

        _numDays = Num(0, 36500, "Bu günden eski kayıtlar otomatik silinir. 0 = hiç silme.");
        AddRow(t, "Şu günden eski kayıtları sil (0 = silme):", _numDays);

        _numMaxGB = Num(0, 100000, "Klasör bu boyutu aşarsa en eski kayıtlar silinir. 0 = sınırsız.");
        AddRow(t, "Klasör üst sınırı, GB (0 = sınırsız):", _numMaxGB);

        _numMinFree = Num(0, 10000, "Diskte bu kadar GB'tan az boş yer kalırsa yeni kayıt başlamaz, süren kayıt durdurulur.");
        AddRow(t, "Boş alan şundan azsa kaydetme, GB:", _numMinFree);

        _lblStats = new Label { AutoSize = true, ForeColor = SystemColors.GrayText };
        AddWide(t, _lblStats);

        var note = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(600, 0),
            ForeColor = SystemColors.GrayText,
            Text = "Not: Otomatik silme yalnızca bu uygulamanın oluşturduğu \"Kayit_…mp4\" dosyalarına dokunur; klasördeki diğer dosyalara dokunmaz.",
        };
        AddWide(t, note);

        Finish(t);
        page.Controls.Add(t);
        return page;
    }

    TabPage BuildAbout()
    {
        var page = new TabPage("Hakkında");
        var t = NewTable();

        AddWide(t, new Label { AutoSize = true, Font = new Font(Font.FontFamily, 13f, FontStyle.Bold), Text = Paths.AppName });
        AddWide(t, new Label { AutoSize = true, Text = $"Sürüm {Paths.Version}" });

        _lblFfmpeg = new Label { AutoSize = true, Text = "FFmpeg: denetleniyor…" };
        AddWide(t, _lblFfmpeg);

        _lblEncoder = new Label { AutoSize = true };
        AddWide(t, _lblEncoder);

        _btnRedetect = new Button { Text = "Kodlayıcıyı yeniden test et", AutoSize = true };
        _btnRedetect.Click += async (_, _) =>
        {
            _btnRedetect.Enabled = false;
            _lblEncoder.Text = "Test ediliyor (birkaç saniye sürebilir)…";
            try
            {
                var enc = await _app.RedetectEncoderAsync();
                if (!IsDisposed) _lblEncoder.Text = "Algılanan kodlayıcı: " + Ffmpeg.EncoderTitle(enc);
            }
            catch (Exception ex)
            {
                if (!IsDisposed) _lblEncoder.Text = "Test başarısız: " + ex.Message;
            }
            if (!IsDisposed) _btnRedetect.Enabled = true;
        };
        AddWide(t, _btnRedetect);

        var btnLogs = new Button { Text = "Günlük (log) klasörünü aç", AutoSize = true };
        btnLogs.Click += (_, _) => _app.OpenLogFolder();
        AddWide(t, btnLogs);

        var btnUpd = new Button { Text = "Güncellemeleri denetle", AutoSize = true };
        btnUpd.Click += async (_, _) =>
        {
            btnUpd.Enabled = false;
            await _app.CheckUpdateAsync(true);
            if (!IsDisposed) btnUpd.Enabled = true;
        };
        AddWide(t, btnUpd);

        var btnWeb = new Button { Text = "GitHub sayfasını aç", AutoSize = true };
        btnWeb.Click += (_, _) => Updater.OpenUrl($"https://github.com/{Paths.RepoOwner}/{Paths.RepoName}");
        AddWide(t, btnWeb);

        AddWide(t, new Label
        {
            AutoSize = true,
            MaximumSize = new Size(600, 0),
            ForeColor = SystemColors.GrayText,
            Text = "Kısayollar:  Ctrl+Alt+R = kaydı elle başlat/durdur   •   Ctrl+Alt+P = kaydı kapat/aç   •   Ctrl+Alt+N = öğrenme notu ekle\n" +
                   "Uygulama sistem tepsisinde (saat yanındaki ^ simgesi) çalışır. Bu pencereyi kapatmak uygulamayı kapatmaz; tamamen kapatmak için tepsi ikonu → Çıkış.\n" +
                   "Kayıt için FFmpeg (GPL) kullanılır: ffmpeg.org",
        });

        Finish(t);
        page.Controls.Add(t);
        return page;
    }

    // ------------------------------------------------------------------
    // Değer aktarımı
    // ------------------------------------------------------------------

    static void Select(ComboBox c, string value)
    {
        foreach (var o in c.Items)
        {
            if (o is Item it && it.Value == value)
            {
                c.SelectedItem = o;
                return;
            }
        }
        if (c.Items.Count > 0) c.SelectedIndex = 0;
    }

    static string Val(ComboBox c) => (c.SelectedItem as Item)?.Value ?? "";

    void LoadToControls()
    {
        _txtLabel.Text = _s.PcLabel;
        _chkAutoDrive.Checked = _s.DeliveryAutoDrive;
        _chkAuto.Checked = _s.AutoRecordEnabled;
        _chkSched.Checked = _s.ScheduleEnabled;
        foreach (var (_, day) in DayList) _chkDays[(int)day].Checked = (_s.ScheduleDays & (1 << (int)day)) != 0;
        _dtStart.Value = AtMinute(_s.ScheduleStartMin);
        _dtEnd.Value = AtMinute(_s.ScheduleEndMin);
        _syncSched();
        _numIdle.Value = Math.Clamp(_s.IdleSeconds, (int)_numIdle.Minimum, (int)_numIdle.Maximum);
        _numThreshold.Value = Math.Clamp(_s.MovementThresholdPx, (int)_numThreshold.Minimum, (int)_numThreshold.Maximum);
        _chkClicks.Checked = _s.CountClicks;
        _chkKeyboard.Checked = _s.CountKeyboard;
        _chkStartup.Checked = _s.StartWithWindows;
        _chkHotkeys.Checked = _s.HotkeysEnabled;
        _chkNotify.Checked = _s.ShowNotifications;
        _chkUpdate.Checked = _s.CheckUpdates;
        _chkAutoInstall.Checked = _s.AutoInstallUpdates;

        _chkLearn.Checked = _s.LearningEnabled;
        _chkTyping.Checked = _s.CaptureTyping;
        _chkPrompt.Checked = _s.PromptTaskName;
        Select(_cmbShots, _s.ShotMode.ToString());
        _txtDelivery.Text = _s.DeliveryFolder;
        _chkVideos.Checked = _s.DeliverVideos;
        _chkSkipGames.Checked = _s.AutoSkipGames;
        _txtExclude.Text = string.Join(", ", _s.ExcludedApps ?? new());
        _numKeep.Value = Math.Clamp(_s.StepKeepDays, (int)_numKeep.Minimum, (int)_numKeep.Maximum);
        var (ls, lb) = Packages.LocalStats(_s);
        _lblLearnStats.Text = $"Bu bilgisayarda şu an {ls} adım paketi var, toplam {lb / 1024.0 / 1024.0:0} MB.";

        Select(_cmbMonitor, _s.Monitor);
        Select(_cmbFps, _s.Fps.ToString());
        Select(_cmbQuality, _s.Quality.ToString());
        Select(_cmbScale, _s.ScalePercent.ToString());
        _chkCursor.Checked = _s.DrawCursor;
        Select(_cmbEncoder, _s.Encoder);
        if (!string.IsNullOrEmpty(_s.AudioDevice) && !_cmbAudio.Items.Cast<Item>().Any(i => i.Value == _s.AudioDevice))
            _cmbAudio.Items.Add(new Item(_s.AudioDevice, _s.AudioDevice));
        Select(_cmbAudio, _s.AudioDevice);
        _numSegment.Value = Math.Clamp(_s.SegmentMinutes, (int)_numSegment.Minimum, (int)_numSegment.Maximum);

        _txtFolder.Text = _s.OutputFolder;
        _numMinClip.Value = Math.Clamp(_s.MinClipSeconds, (int)_numMinClip.Minimum, (int)_numMinClip.Maximum);
        _numDays.Value = Math.Clamp(_s.DeleteAfterDays, (int)_numDays.Minimum, (int)_numDays.Maximum);
        _numMaxGB.Value = Math.Clamp(_s.MaxFolderGB, (int)_numMaxGB.Minimum, (int)_numMaxGB.Maximum);
        _numMinFree.Value = Math.Clamp(_s.MinFreeGB, (int)_numMinFree.Minimum, (int)_numMinFree.Maximum);

        var (count, bytes) = StorageManager.GetStats(_s.OutputFolder);
        _lblStats.Text = $"Klasörde şu an {count} kayıt var, toplam {bytes / 1024.0 / 1024.0 / 1024.0:0.00} GB.";

        UpdateEncoderLabel();
    }

    void UpdateEncoderLabel()
    {
        var det = _app.Current.DetectedEncoder;
        _lblEncoder.Text = string.IsNullOrEmpty(det)
            ? "Algılanan kodlayıcı: henüz test edilmedi"
            : "Algılanan kodlayıcı: " + Ffmpeg.EncoderTitle(det);
    }

    AppSettings ReadFromControls()
    {
        var n = _s.Clone();
        n.RecordingEnabled = _app.Current.RecordingEnabled; // pencere açıkken kısayol/menüyle değişmiş olabilir
        n.PcLabel = _txtLabel.Text.Trim();
        n.DeliveryAutoDrive = _chkAutoDrive.Checked;
        n.AutoRecordEnabled = _chkAuto.Checked;
        n.ScheduleEnabled = _chkSched.Checked;
        int mask = 0;
        foreach (var (_, day) in DayList) if (_chkDays[(int)day].Checked) mask |= 1 << (int)day;
        n.ScheduleDays = mask;
        n.ScheduleStartMin = ToMinute(_dtStart.Value);
        n.ScheduleEndMin = ToMinute(_dtEnd.Value);
        n.IdleSeconds = (int)_numIdle.Value;
        n.MovementThresholdPx = (int)_numThreshold.Value;
        n.CountClicks = _chkClicks.Checked;
        n.CountKeyboard = _chkKeyboard.Checked;
        n.StartWithWindows = _chkStartup.Checked;
        n.HotkeysEnabled = _chkHotkeys.Checked;
        n.ShowNotifications = _chkNotify.Checked;
        n.CheckUpdates = _chkUpdate.Checked;
        n.AutoInstallUpdates = _chkAutoInstall.Checked;

        n.LearningEnabled = _chkLearn.Checked;
        n.CaptureTyping = _chkTyping.Checked;
        n.PromptTaskName = _chkPrompt.Checked;
        n.ShotMode = int.TryParse(Val(_cmbShots), out var sm) ? sm : 1;
        n.DeliveryFolder = _txtDelivery.Text.Trim();
        n.DeliverVideos = _chkVideos.Checked;
        n.AutoSkipGames = _chkSkipGames.Checked;
        n.ExcludedApps = _txtExclude.Text.Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(a => a.Trim()).Where(a => a.Length > 0).ToList();
        n.StepKeepDays = (int)_numKeep.Value;

        n.Monitor = Val(_cmbMonitor);
        n.Fps = int.TryParse(Val(_cmbFps), out var fps) ? fps : 15;
        n.Quality = int.TryParse(Val(_cmbQuality), out var q) ? q : 1;
        n.ScalePercent = int.TryParse(Val(_cmbScale), out var sc) ? sc : 100;
        n.DrawCursor = _chkCursor.Checked;
        n.Encoder = Val(_cmbEncoder);
        n.AudioDevice = Val(_cmbAudio);
        n.SegmentMinutes = (int)_numSegment.Value;

        n.OutputFolder = _txtFolder.Text.Trim();
        n.MinClipSeconds = (int)_numMinClip.Value;
        n.DeleteAfterDays = (int)_numDays.Value;
        n.MaxFolderGB = (int)_numMaxGB.Value;
        n.MinFreeGB = (int)_numMinFree.Value;
        return n;
    }

    void SaveAndClose()
    {
        var ns = ReadFromControls();

        try
        {
            if (string.IsNullOrWhiteSpace(ns.OutputFolder)) throw new InvalidOperationException("Klasör boş olamaz.");
            Directory.CreateDirectory(ns.OutputFolder);
            var probe = Path.Combine(ns.OutputFolder, ".yazma_testi");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Kayıt klasörü kullanılamıyor:\n" + ex.Message, Paths.AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (!string.IsNullOrWhiteSpace(ns.DeliveryFolder))
        {
            try
            {
                Directory.CreateDirectory(ns.DeliveryFolder);
                var probe = Path.Combine(ns.DeliveryFolder, ".yazma_testi");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Teslim klasörü kullanılamıyor:\n" + ex.Message, Paths.AppName,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }

        _app.ApplySettings(ns);
        Close();
    }

    /// <summary>CI için: her sekmenin ekran görüntüsünü klasöre kaydeder (--uishot).</summary>
    public async Task CaptureTabsAsync(string dir)
    {
        Directory.CreateDirectory(dir);
        var tabs = Controls.OfType<TableLayoutPanel>().First().Controls.OfType<TabControl>().First();
        await Task.Delay(2500); // arka plan yüklemeleri (FFmpeg sürümü, mikrofon listesi) bitsin
        for (int i = 0; i < tabs.TabPages.Count; i++)
        {
            tabs.SelectedIndex = i;
            Activate();
            await Task.Delay(800);
            var b = Bounds;
            using var bmp = new Bitmap(b.Width, b.Height);
            using (var g = Graphics.FromImage(bmp))
                g.CopyFromScreen(b.Location, Point.Empty, b.Size);
            bmp.Save(Path.Combine(dir, $"sekme{i + 1}.png"), System.Drawing.Imaging.ImageFormat.Png);
        }
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            var ver = await Ffmpeg.VersionAsync();
            if (!IsDisposed) _lblFfmpeg.Text = "FFmpeg: " + ver;

            var devs = await Ffmpeg.ListAudioDevicesAsync();
            if (IsDisposed) return;
            foreach (var d in devs)
            {
                if (!_cmbAudio.Items.Cast<Item>().Any(i => i.Value == d))
                    _cmbAudio.Items.Add(new Item(d, d));
            }
            Select(_cmbAudio, _s.AudioDevice);
        }
        catch (Exception ex)
        {
            Log.Warn("Ayar penceresi arka plan yüklemesi: " + ex.Message);
        }
    }
}
