namespace OtoEkranKayit;

/// <summary>
/// Küçük, sağ alt köşede açılan soru penceresi: "Şu an hangi işi yapıyorsunuz?" (görev adı)
/// veya "Not ekle" (işin nedeni/kuralı). Otomatik çıktığında odağı çalmaz, çalışmayı bölmez.
/// </summary>
internal sealed class PromptForm : Form
{
    public enum Kind { Task, Note }

    readonly Kind _kind;
    readonly ComboBox? _combo;
    readonly TextBox? _text;
    readonly System.Windows.Forms.Timer _autoClose = new() { Interval = 1000 };
    int _secondsLeft;
    readonly bool _autoOpened;

    /// <summary>Tamam'a basılırsa metinle, atlanırsa/süre dolarsa null ile çağrılır.</summary>
    public event Action<string?>? Done;

    protected override bool ShowWithoutActivation => _autoOpened;

    public PromptForm(Kind kind, IEnumerable<string> recent, string currentTask, bool autoOpened)
    {
        _kind = kind;
        _autoOpened = autoOpened;

        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        MaximizeBox = false;
        MinimizeBox = false;
        Text = kind == Kind.Task ? "Hangi işi yapıyorsunuz?" : "Not ekle";
        ClientSize = new Size(380, kind == Kind.Task ? 128 : 190);

        var lbl = new Label
        {
            AutoSize = false,
            Left = 10,
            Top = 8,
            Width = 360,
            Height = 36,
            Text = kind == Kind.Task
                ? "Şu an yaptığınız işin adını yazın veya seçin (örn. \"Fatura girişi\", \"Cari mutabakat\"). Bilgisayar bu adla öğrenir."
                : "Bu adımın nedenini / kuralını yazın (örn. \"Tutar 5.000 TL üstündeyse müdüre sorulur\"). Ekran görüntüsüyle birlikte kaydedilir.",
        };
        Controls.Add(lbl);

        if (kind == Kind.Task)
        {
            _combo = new ComboBox { Left = 10, Top = 50, Width = 360, DropDownStyle = ComboBoxStyle.DropDown };
            foreach (var r in recent) _combo.Items.Add(r);
            _combo.Text = currentTask;
            Controls.Add(_combo);
        }
        else
        {
            _text = new TextBox { Left = 10, Top = 50, Width = 360, Height = 80, Multiline = true, ScrollBars = ScrollBars.Vertical };
            Controls.Add(_text);
        }

        int btnTop = ClientSize.Height - 38;
        var ok = new Button { Text = "Tamam", Left = 190, Top = btnTop, Width = 85, Height = 28 };
        var skip = new Button { Text = kind == Kind.Task ? "Şimdi değil" : "Vazgeç", Left = 285, Top = btnTop, Width = 85, Height = 28 };
        ok.Click += (_, _) => Finish(CurrentText());
        skip.Click += (_, _) => Finish(null);
        Controls.Add(ok);
        Controls.Add(skip);
        AcceptButton = kind == Kind.Task ? ok : null;
        CancelButton = skip;

        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        Location = new Point(wa.Right - Width - 12, wa.Bottom - Height - 12);

        if (autoOpened)
        {
            _secondsLeft = 40;
            _autoClose.Tick += (_, _) =>
            {
                if (--_secondsLeft <= 0) Finish(null);
                else Text = $"Hangi işi yapıyorsunuz? ({_secondsLeft})";
            };
            _autoClose.Start();
            // yazmaya başlayınca süre sayacı dursun
            if (_combo != null) _combo.TextChanged += (_, _) => _autoClose.Stop();
        }
    }

    string CurrentText() => (_combo?.Text ?? _text?.Text ?? "").Trim();

    bool _finished;

    void Finish(string? value)
    {
        if (_finished) return;
        _finished = true;
        _autoClose.Stop();
        try { Done?.Invoke(string.IsNullOrWhiteSpace(value) ? null : value); } catch { }
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_finished)
        {
            _finished = true;
            _autoClose.Stop();
            try { Done?.Invoke(null); } catch { }
        }
        base.OnFormClosing(e);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (!_autoOpened)
        {
            Activate();
            (_combo as Control ?? _text)?.Focus();
        }
    }
}
