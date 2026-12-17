using System.Text;

namespace OtoEkranKayit;

/// <summary>
/// "OtoEkranKayit.exe --selftest rapor.txt" — CI ortamında kayıt hattını (ffmpeg, kodlama,
/// parçalama, dönüştürme) gerçek ekran gerektirmeden doğrular.
/// </summary>
internal static class SelfTest
{
    delegate void CheckFn(string name, bool ok, string detail = "");

    public static int Run(string reportPath)
    {
        var sb = new StringBuilder();
        int failures = 0;
        void Line(string s) { sb.AppendLine(s); }
        void CheckImpl(string name, bool ok, string detail)
        {
            Line($"[{(ok ? "TAMAM" : "HATA ")}] {name}{(detail.Length > 0 ? " — " + detail : "")}");
            if (!ok) failures++;
        }
        CheckFn Check = CheckImpl;

        try
        {
            Line($"OtoEkranKayıt {Paths.Version} kendini-test");
            Line("ffmpeg yolu: " + Paths.Ffmpeg);
            Check("ffmpeg.exe mevcut", Ffmpeg.Exists);
            if (!Ffmpeg.Exists) return Finish(sb, reportPath, 1);

            var ver = Ffmpeg.VersionAsync().GetAwaiter().GetResult();
            Check("ffmpeg çalışıyor", ver != "bulunamadı", ver);

            // 1) Tek dosya kaydı (sentetik kaynak, ~3 sn)
            string tmp = Path.Combine(Path.GetTempPath(), "oek-selftest-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(tmp);
            Line("Geçici klasör: " + tmp);

            var s = new AppSettings { OutputFolder = tmp, SegmentMinutes = 0, MinClipSeconds = 1, Fps = 15 };
            s.Validate();
            RecordOnce("tek dosya", s, new CaptureOverrides { TestSource = true }, 4, tmp, expectMin: 1, Check, Line);

            // 2) Parçalı kayıt (2 sn'lik parçalar, ~6 sn)
            string tmp2 = Path.Combine(Path.GetTempPath(), "oek-selftest-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(tmp2);
            var s2 = new AppSettings { OutputFolder = tmp2, SegmentMinutes = 1, MinClipSeconds = 0, Fps = 15 };
            s2.Validate();
            RecordOnce("parçalı", s2, new CaptureOverrides { TestSource = true, SegmentSeconds = 2 }, 7, tmp2, expectMin: 2, Check, Line);

            // 3) Çok kısa klip silinmeli
            string tmp3 = Path.Combine(Path.GetTempPath(), "oek-selftest-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(tmp3);
            var s3 = new AppSettings { OutputFolder = tmp3, SegmentMinutes = 0, MinClipSeconds = 30, Fps = 15 };
            s3.Validate();
            RecordOnce("kısa klip silme", s3, new CaptureOverrides { TestSource = true }, 2, tmp3, expectMin: 0, Check, Line);

            // 4) Kodlayıcı algılama (bilgi amaçlı; CI makinesinde ekran kartı olmayabilir)
            var enc = Ffmpeg.DetectBestEncoderAsync().GetAwaiter().GetResult();
            Line($"[BİLGİ] algılanan kodlayıcı: {enc}");
            Check("x264 kodlayıcı çalışıyor", Ffmpeg.TestEncoderAsync("x264").GetAwaiter().GetResult());

            // 5) Ekran yakalama denemesi (bilgi amaçlı; başsız CI oturumunda çalışmayabilir)
            try
            {
                string tmp4 = Path.Combine(Path.GetTempPath(), "oek-selftest-" + Guid.NewGuid().ToString("N")[..8]);
                Directory.CreateDirectory(tmp4);
                var s4 = new AppSettings { OutputFolder = tmp4, SegmentMinutes = 0, MinClipSeconds = 0, Fps = 10 };
                s4.Validate();
                var r = new Recorder();
                bool started = r.Start(s4, "x264", null, out var err);
                Thread.Sleep(3000);
                bool alive = r.IsRunning;
                r.StopAsync().GetAwaiter().GetResult();
                Finalizer.EnqueueFolder(tmp4, 0).GetAwaiter().GetResult();
                var files = Directory.GetFiles(tmp4, "*.mp4");
                Line($"[BİLGİ] gdigrab ekran yakalama: başladı={started} 3sn sonra canlı={alive} dosya={files.Length} " +
                     (files.Length > 0 ? $"boyut={new FileInfo(files[0]).Length}" : "") + (err != null ? " hata=" + err : ""));
                try { Directory.Delete(tmp4, true); } catch { }
            }
            catch (Exception ex)
            {
                Line("[BİLGİ] gdigrab denemesi istisna verdi: " + ex.Message);
            }

            // 6) Mikrofon listesi (bilgi amaçlı)
            var mics = Ffmpeg.ListAudioDevicesAsync().GetAwaiter().GetResult();
            Line($"[BİLGİ] mikrofon sayısı: {mics.Count}");

            // 7) Adım kaydı (öğrenme modu) + teslim klasörü + envanter
            try { StepTest(Check, Line); }
            catch (Exception ex) { Check("adım kaydı testi istisnasız", false, ex.ToString()); }

            foreach (var d in new[] { tmp, tmp2, tmp3 })
            {
                try { Directory.Delete(d, true); } catch { }
            }
        }
        catch (Exception ex)
        {
            Line("[HATA ] Beklenmeyen istisna: " + ex);
            failures++;
        }

        return Finish(sb, reportPath, failures);
    }

    static void StepTest(CheckFn check, Action<string> line)
    {
        string tmp = Path.Combine(Path.GetTempPath(), "oek-steptest-" + Guid.NewGuid().ToString("N")[..8]);
        string deliv = tmp + "-teslim";
        Directory.CreateDirectory(tmp);
        var s = new AppSettings { OutputFolder = tmp, DeliveryFolder = deliv, IdleSeconds = 60, MinFreeGB = 0, PcLabel = "Test PC" };
        s.Validate();

        SessionInfo? closed = null;
        using (var rec = new StepRecorder())
        {
            rec.Configure(s);
            rec.SessionClosed += i => closed = i;
            rec.TestSetContext("Deneme Penceresi - Mikro", "deneme");
            rec.SetTask("Test görevi");
            rec.OnClick(120, 140, "sol");
            rec.AddToken("A");
            rec.AddToken("b");
            rec.AddToken("[Tab]");
            rec.AddToken("1");
            Thread.Sleep(2500);
            rec.TestFlushTyped();
            rec.AddNote("Bu bir deneme notudur");
            Thread.Sleep(1200);
            // Aynı noktaya art arda tıklama tek olayda birleşmeli
            for (int i = 0; i < 6; i++) { rec.OnClick(400, 300, "sol"); Thread.Sleep(80); }
            // Hariç tutulan uygulama (oyun) hiç kaydedilmemeli
            rec.TestSetContext("Oyun penceresi", "RelicCardinal");
            rec.OnClick(50, 50, "sol");
            rec.AddToken("w");
            rec.TestFlushTyped();
            rec.TestSetContext("Deneme Penceresi - Mikro", "deneme");
            Thread.Sleep(300);
            rec.CloseSession();
        }

        check("[adım] oturum kapandı ve özet üretildi", closed != null);
        if (closed == null) return;
        line($"[BİLGİ] [adım] olay={closed.Events} tık={closed.Clicks} yazı={closed.Typings} not={closed.Notes} görüntü={closed.Shots} klasör={closed.Folder}");

        string sessDir = Path.Combine(Paths.StepsRoot(s), closed.Date, closed.Folder);
        string md = Path.Combine(sessDir, "adimlar.md");
        check("[adım] adimlar.md yazıldı", File.Exists(md), sessDir);
        string text = File.Exists(md) ? File.ReadAllText(md) : "";
        check("[adım] görev adı klasör adına işlendi", closed.Folder.Contains("Test"), closed.Folder);
        check("[adım] tıklama kaydı var", text.Contains("TIK (sol)"));
        check("[adım] yazılan metin doğru (Ab[Tab]1)", text.Contains("Ab[Tab]1"), text.Contains("YAZILDI") ? "" : "YAZILDI satırı yok");
        check("[adım] not kaydı var", text.Contains("Bu bir deneme notudur"));
        check("[adım] art arda tıklamalar tek olayda birleşti (×N)", text.Contains(" ×"));
        check("[adım] hariç tutulan uygulama kaydedilmedi", !text.Contains("RelicCardinal") && !text.Contains("x=50, y=50"));
        check("[adım] oturum.json yazıldı", File.Exists(Path.Combine(sessDir, "oturum.json")));

        var shots = Directory.Exists(Path.Combine(sessDir, "shots")) ? Directory.GetFiles(Path.Combine(sessDir, "shots"), "*.jpg") : Array.Empty<string>();
        check("[adım] ekran görüntüsü alındı", shots.Length >= 1, $"jpg={shots.Length}" + (shots.Length > 0 ? $" ilk={new FileInfo(shots[0]).Length} bayt" : ""));

        string jl = File.Exists(Path.Combine(sessDir, "adimlar.jsonl")) ? File.ReadAllText(Path.Combine(sessDir, "adimlar.jsonl")) : "";
        line($"[BİLGİ] [adım] tıklanan noktada UI Automation öğesi okundu mu: {(jl.Contains("\"Element\"") ? "evet" : "hayır (CI masaüstünde olağan)")}");

        // UI Automation: ekranın alt-ortasındaki (görev çubuğu) noktayı oku (bilgi amaçlı)
        try
        {
            var sb0 = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1280, 720);
            var diag = Uia.DescribePointDiag(sb0.Width / 2, sb0.Height - 8);
            line(diag.Info != null
                ? $"[BİLGİ] [ekran okuma] nokta okuma: tür={diag.Info.Type} ad=\"{diag.Info.Name}\" sınıf={diag.Info.Class} yol={diag.Info.Path}"
                : $"[BİLGİ] [ekran okuma] nokta okunamadı: {diag.Error}");
        }
        catch (Exception ex)
        {
            line("[BİLGİ] [ekran okuma] nokta okuma istisna: " + ex.Message);
        }

        // UI Automation ağaç dökümü (görev çubuğu üzerinde; bilgi amaçlı)
        try
        {
            var tb = Native.FindWindow("Shell_TrayWnd", null);
            if (tb != IntPtr.Zero)
            {
                string pf = Path.Combine(tmp, "probe.md");
                var pr = Uia.Probe(tb, "explorer", pf);
                line($"[BİLGİ] [ekran okuma] görev çubuğu: öğe={pr.Total} adı olan={pr.Named} rapor={(File.Exists(pf) ? "var" : "yok")}");
                check("[ekran okuma] rapor dosyası yazıldı", File.Exists(pf));
            }
            else line("[BİLGİ] [ekran okuma] görev çubuğu penceresi bulunamadı (atlandı)");
        }
        catch (Exception ex)
        {
            line("[BİLGİ] [ekran okuma] istisna: " + ex.Message);
        }

        // teslim + envanter
        Packages.Run(s);
        string machine = Packages.MachineDir(s);
        check("[teslim] klasör adında etiket ve bilgisayar adı var", Path.GetFileName(machine).StartsWith("Test PC (") && Path.GetFileName(machine).Contains(Paths.SafeName(Environment.MachineName, 40)), machine);
        string delivered = Path.Combine(machine, closed.Date, closed.Folder, "adimlar.md");
        check("[teslim] paket teslim klasörüne kopyalandı", File.Exists(delivered), delivered);
        check("[teslim] shots alt klasörü kopyalandı", Directory.Exists(Path.Combine(machine, closed.Date, closed.Folder, "shots")));
        string inv = Path.Combine(machine, "envanter.md");
        check("[teslim] envanter yazıldı ve görevi içeriyor", File.Exists(inv) && File.ReadAllText(inv).Contains("Test görevi"));
        check("[teslim] OKU-BENI yazıldı", File.Exists(Path.Combine(machine, "OKU-BENI.md")));
        check("[teslim] durum.json yazıldı ve etiketi içeriyor", File.Exists(Path.Combine(machine, "durum.json")) && File.ReadAllText(Path.Combine(machine, "durum.json")).Contains("Test PC"));
        check("[adım] adimlar.md başlığında etiket var", text.Contains("Test PC"));
        check("[teslim] teslim işareti kondu", File.Exists(Path.Combine(sessDir, Packages.DoneMarker)));

        // Ana şalter kapalıyken tıklama, yazı ve not hiçbir oturum açmamalı
        var off = s.Clone();
        off.RecordingEnabled = false;
        using (var rec = new StepRecorder())
        {
            rec.Configure(off);
            rec.TestSetContext("Deneme Penceresi - Mikro", "deneme");
            rec.OnClick(120, 140, "sol");
            rec.AddToken("a");
            rec.TestFlushTyped();
            rec.AddNote("kapalıyken not");
            check("[kapalı] adım kaydı oturumu açılmadı", !rec.HasSession);
        }

        // Çalışma saatleri: pencere dışında oturum açılmamalı, içinde açılmalı
        var sch = s.Clone();
        sch.ScheduleEnabled = true;
        sch.ScheduleDays = 0b1111111;
        int nowMin = DateTime.Now.Hour * 60 + DateTime.Now.Minute;
        sch.ScheduleStartMin = (nowMin + 120) % 1440;
        sch.ScheduleEndMin = (nowMin + 180) % 1440;
        check("[saat] pencere dışında kayıt izni yok", !sch.IsRecordingNow());
        using (var rec = new StepRecorder())
        {
            rec.Configure(sch);
            rec.TestSetContext("Deneme Penceresi - Mikro", "deneme");
            rec.OnClick(120, 140, "sol");
            check("[saat] pencere dışında adım oturumu açılmadı", !rec.HasSession);
        }
        sch.ScheduleStartMin = (nowMin + 1440 - 60) % 1440;
        sch.ScheduleEndMin = (nowMin + 60) % 1440;
        check("[saat] pencere içinde kayıt izni var", sch.IsRecordingNow());
        // gece yarısını aşan aralık ve gün seçimi
        var nt = new AppSettings { ScheduleEnabled = true, ScheduleDays = 1 << (int)DayOfWeek.Friday, ScheduleStartMin = 22 * 60, ScheduleEndMin = 6 * 60 };
        var fri = new DateTime(2026, 12, 18, 23, 0, 0);   // Cuma 23:00 → açık
        var sat = new DateTime(2026, 12, 19, 5, 0, 0);    // Cumartesi 05:00 (Cuma vardiyasının devamı) → açık
        var sat2 = new DateTime(2026, 12, 19, 23, 0, 0);  // Cumartesi 23:00 → kapalı
        var thu = new DateTime(2026, 12, 17, 5, 0, 0);    // Perşembe 05:00 → kapalı
        check("[saat] gece vardiyası: Cuma 23:00 açık", nt.InSchedule(fri));
        check("[saat] gece vardiyası: Cumartesi 05:00 açık", nt.InSchedule(sat));
        check("[saat] gece vardiyası: Cumartesi 23:00 kapalı", !nt.InSchedule(sat2));
        check("[saat] gece vardiyası: Perşembe 05:00 kapalı", !nt.InSchedule(thu));
        var wk = new AppSettings { ScheduleEnabled = true, ScheduleDays = 0b0111110, ScheduleStartMin = 8 * 60, ScheduleEndMin = 18 * 60 };
        check("[saat] hafta içi 08:00 açık", wk.InSchedule(new DateTime(2026, 12, 17, 8, 0, 0)));
        check("[saat] hafta içi 18:00 kapalı", !wk.InSchedule(new DateTime(2026, 12, 17, 18, 0, 0)));
        check("[saat] Pazar 10:00 kapalı", !wk.InSchedule(new DateTime(2026, 12, 20, 10, 0, 0)));
        check("[saat] sonraki başlangıç Cuma 18:30'dan Pazartesi 08:00", wk.NextScheduleStart(new DateTime(2026, 12, 18, 18, 30, 0)) == new DateTime(2026, 12, 21, 8, 0, 0));
        check("[saat] kapalıyken her zaman açık", new AppSettings().InSchedule(new DateTime(2026, 12, 20, 3, 0, 0)));

        line("[BİLGİ] [adım] test tamam");

        foreach (var d in new[] { tmp, deliv })
        {
            try { Directory.Delete(d, true); } catch { }
        }
    }

    static void RecordOnce(string name, AppSettings s, CaptureOverrides ov, int seconds, string folder, int expectMin,
        CheckFn check, Action<string> line)
    {
        var rec = new Recorder();
        bool ok = rec.Start(s, "x264", ov, out var err);
        check($"[{name}] kayıt başladı", ok, err ?? "");
        if (!ok) return;

        Thread.Sleep(seconds * 1000);
        check($"[{name}] kayıt sürüyor", rec.IsRunning);
        rec.StopAsync().GetAwaiter().GetResult();

        var recFiles = Directory.GetFiles(folder, "*" + Paths.RecExt);
        line($"[BİLGİ] [{name}] dönüştürmeden önce .rec.mp4 sayısı: {recFiles.Length}");
        check($"[{name}] ham dosya oluştu", recFiles.Length >= Math.Max(1, expectMin) || expectMin == 0);

        Finalizer.EnqueueFolder(folder, s.MinClipSeconds).GetAwaiter().GetResult();

        var left = Directory.GetFiles(folder, "*" + Paths.RecExt);
        var finals = Directory.GetFiles(folder, "*.mp4").Where(f => !f.EndsWith(Paths.RecExt)).ToArray();
        check($"[{name}] ham dosya kalmadı", left.Length == 0, $"kalan={left.Length}");

        if (expectMin == 0)
        {
            check($"[{name}] kısa klip silindi", finals.Length == 0, $"dosya={finals.Length}");
            return;
        }

        check($"[{name}] en az {expectMin} MP4 üretildi", finals.Length >= expectMin, $"dosya={finals.Length}");
        double total = 0;
        foreach (var f in finals)
        {
            var d = Finalizer.GetDurationAsync(f).GetAwaiter().GetResult();
            line($"[BİLGİ] [{name}] {Path.GetFileName(f)} süre={d:0.0}sn boyut={new FileInfo(f).Length}");
            if (d > 0) total += d;
        }
        check($"[{name}] toplam süre gerçek zamana yakın", total >= seconds - 2.5 && total <= seconds + 3, $"toplam={total:0.0}sn beklenen≈{seconds}");
    }

    static int Finish(StringBuilder sb, string path, int failures)
    {
        sb.AppendLine(failures == 0 ? "SONUÇ: BAŞARILI" : $"SONUÇ: {failures} HATA");
        try { File.WriteAllText(path, sb.ToString(), Encoding.UTF8); } catch { }
        return failures == 0 ? 0 : 1;
    }
}
