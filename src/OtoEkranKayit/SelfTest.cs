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
