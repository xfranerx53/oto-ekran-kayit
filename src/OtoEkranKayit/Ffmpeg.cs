using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace OtoEkranKayit;

/// <summary>Test için kullanılan geçersiz kılmalar (üretimde null).</summary>
internal sealed class CaptureOverrides
{
    /// <summary>true ise ekran yerine ffmpeg'in sentetik test görüntüsü kaydedilir.</summary>
    public bool TestSource { get; set; }
    public int? SegmentSeconds { get; set; }
}

internal static class Ffmpeg
{
    public static bool Exists => File.Exists(Paths.Ffmpeg);

    /// <summary>
    /// ffmpeg.exe'yi "yüksek DPI farkında" işaretler; aksi halde ölçekleme %100 dışındayken
    /// gdigrab ekranı eksik/bulanık yakalar.
    /// </summary>
    public static void EnsureDpiAware()
    {
        try
        {
            if (!Exists) return;
            using var k = Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers");
            var cur = k?.GetValue(Paths.Ffmpeg) as string;
            if (cur == null)
                k?.SetValue(Paths.Ffmpeg, "~ HIGHDPIAWARE");
            else if (!cur.Contains("HIGHDPIAWARE", StringComparison.OrdinalIgnoreCase))
                k?.SetValue(Paths.Ffmpeg, cur + " HIGHDPIAWARE");
        }
        catch (Exception ex)
        {
            Log.Warn("DPI işareti yazılamadı: " + ex.Message);
        }
    }

    // ------------------------------------------------------------------
    // Argüman üretimi
    // ------------------------------------------------------------------

    public static string[] EncoderArgs(string enc, int quality, int fps)
    {
        int q = quality switch { 0 => 34, 1 => 28, _ => 23 };
        string qs = q.ToString(CultureInfo.InvariantCulture);
        string gop = Math.Max(fps * 2, 2).ToString(CultureInfo.InvariantCulture);
        return enc switch
        {
            "nvenc" => new[] { "-c:v", "h264_nvenc", "-preset", "p4", "-rc", "vbr", "-cq", qs, "-b:v", "0", "-g", gop },
            "qsv" => new[] { "-c:v", "h264_qsv", "-preset", "veryfast", "-global_quality", qs, "-g", gop },
            "amf" => new[] { "-c:v", "h264_amf", "-quality", "speed", "-rc", "cqp", "-qp_i", qs, "-qp_p", qs, "-g", gop },
            _ => new[] { "-c:v", "libx264", "-preset", "veryfast", "-crf", qs, "-g", gop },
        };
    }

    public static string PixFmt(string enc) => enc == "qsv" ? "nv12" : "yuv420p";

    public static string ScaleFilter(int percent)
    {
        string f = (percent / 100.0).ToString("0.####", CultureInfo.InvariantCulture);
        return $"scale=trunc(iw*{f}/2)*2:trunc(ih*{f}/2)*2";
    }

    /// <summary>Seçili monitörün piksel dikdörtgeni; null = tüm sanal masaüstü.</summary>
    public static Rectangle? ResolveRegion(AppSettings s)
    {
        if (s.Monitor == "ALL") return null;
        Screen? scr = null;
        if (!string.IsNullOrEmpty(s.Monitor))
            scr = Screen.AllScreens.FirstOrDefault(x => x.DeviceName == s.Monitor);
        scr ??= Screen.PrimaryScreen;
        if (scr == null) return null;
        // yalnızca birden fazla monitör varsa bölge belirt (tek monitörde "desktop" yeterli ve daha güvenli)
        return Screen.AllScreens.Length > 1 ? scr.Bounds : null;
    }

    public static List<string> BuildCaptureArgs(
        AppSettings s, string encoder, string output, bool segmented, CaptureOverrides? ov)
    {
        var a = new List<string> { "-hide_banner", "-loglevel", "warning", "-nostats", "-y" };
        int fps = s.Fps;
        bool audio = !string.IsNullOrEmpty(s.AudioDevice) && ov?.TestSource != true;

        // video girişi
        if (ov?.TestSource == true)
        {
            a.AddRange(new[] { "-re", "-f", "lavfi", "-i", $"testsrc2=size=640x360:rate={fps}" });
        }
        else
        {
            a.AddRange(new[] { "-f", "gdigrab", "-framerate", fps.ToString(CultureInfo.InvariantCulture),
                               "-draw_mouse", s.DrawCursor ? "1" : "0" });
            var r = ResolveRegion(s);
            if (r is Rectangle rr)
            {
                a.AddRange(new[] { "-offset_x", rr.X.ToString(CultureInfo.InvariantCulture),
                                   "-offset_y", rr.Y.ToString(CultureInfo.InvariantCulture),
                                   "-video_size", $"{rr.Width}x{rr.Height}" });
            }
            a.AddRange(new[] { "-i", "desktop" });
        }

        // ses girişi (isteğe bağlı mikrofon)
        if (audio)
            a.AddRange(new[] { "-f", "dshow", "-thread_queue_size", "1024", "-i", "audio=" + s.AudioDevice });

        // görüntü işleme + kodlayıcı
        a.AddRange(new[] { "-vf", ScaleFilter(s.ScalePercent) });
        a.AddRange(EncoderArgs(encoder, s.Quality, fps));
        a.AddRange(new[] { "-pix_fmt", PixFmt(encoder) });

        if (audio)
        {
            a.AddRange(new[] { "-map", "0:v:0", "-map", "1:a:0", "-c:a", "aac", "-b:a", "96k" });
        }

        // çıktı: parçalı (fragmented) MP4 — çökme/elektrik kesintisinde de oynatılabilir kalır
        const string movflags = "frag_keyframe+empty_moov+default_base_moof";
        if (segmented)
        {
            int seg = ov?.SegmentSeconds ?? s.SegmentMinutes * 60;
            a.AddRange(new[] { "-f", "segment", "-segment_time", seg.ToString(CultureInfo.InvariantCulture),
                               "-segment_format", "mp4", "-segment_format_options", "movflags=" + movflags,
                               "-reset_timestamps", "1", "-strftime", "1" });
        }
        else
        {
            a.AddRange(new[] { "-f", "mp4", "-movflags", movflags });
        }

        a.Add(output);
        return a;
    }

    // ------------------------------------------------------------------
    // Yardımcı çalıştırıcı
    // ------------------------------------------------------------------

    public static async Task<(int Code, string Output)> RunAsync(IEnumerable<string> args, int timeoutMs)
    {
        if (!Exists) return (-1, "ffmpeg bulunamadı: " + Paths.Ffmpeg);

        var psi = new ProcessStartInfo(Paths.Ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardErrorEncoding = Encoding.UTF8,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var x in args) psi.ArgumentList.Add(x);

        using var p = new Process { StartInfo = psi };
        var sb = new StringBuilder();
        p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };

        try
        {
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }

        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            await p.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            return (-2, "zaman aşımı\n" + sb);
        }

        // asenkron okumaların bitmesi için
        p.WaitForExit();
        lock (sb) return (p.ExitCode, sb.ToString());
    }

    public static async Task<string> VersionAsync()
    {
        var (code, outp) = await RunAsync(new[] { "-hide_banner", "-version" }, 8000);
        if (code != 0) return "bulunamadı";
        var first = outp.Split('\n').FirstOrDefault()?.Trim() ?? "";
        var m = Regex.Match(first, @"ffmpeg version (\S+)");
        return m.Success ? m.Groups[1].Value : first;
    }

    // ------------------------------------------------------------------
    // Kodlayıcı algılama (NVIDIA / Intel / AMD donanım kodlayıcıları)
    // ------------------------------------------------------------------

    public static async Task<bool> TestEncoderAsync(string enc)
    {
        var args = new List<string>
        {
            "-hide_banner", "-loglevel", "error", "-nostats", "-y",
            "-f", "lavfi", "-i", "testsrc2=size=1280x720:rate=15", "-t", "1",
        };
        args.AddRange(EncoderArgs(enc, 1, 15));
        args.AddRange(new[] { "-pix_fmt", PixFmt(enc), "-f", "null", "-" });
        var (code, outp) = await RunAsync(args, 20000);
        Log.Info($"Kodlayıcı testi {enc}: çıkış={code}" + (code == 0 ? "" : " :: " + Shorten(outp)));
        return code == 0;
    }

    /// <summary>En iyi çalışan kodlayıcıyı döndürür (donanım → yazılım).</summary>
    public static async Task<string> DetectBestEncoderAsync()
    {
        foreach (var enc in new[] { "nvenc", "qsv", "amf" })
        {
            if (await TestEncoderAsync(enc)) return enc;
        }
        return "x264";
    }

    public static string EncoderTitle(string enc) => enc switch
    {
        "nvenc" => "NVIDIA NVENC (ekran kartı)",
        "qsv" => "Intel Quick Sync (ekran kartı)",
        "amf" => "AMD AMF (ekran kartı)",
        "x264" => "Yazılım (işlemci, x264)",
        _ => "Otomatik",
    };

    // ------------------------------------------------------------------
    // Mikrofon listesi (DirectShow)
    // ------------------------------------------------------------------

    public static async Task<List<string>> ListAudioDevicesAsync()
    {
        var res = new List<string>();
        var (_, outp) = await RunAsync(
            new[] { "-hide_banner", "-list_devices", "true", "-f", "dshow", "-i", "dummy" }, 10000);

        bool inAudioSection = false;
        foreach (var raw in outp.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Contains("DirectShow audio devices", StringComparison.OrdinalIgnoreCase)) inAudioSection = true;
            else if (line.Contains("DirectShow video devices", StringComparison.OrdinalIgnoreCase)) inAudioSection = false;

            if (line.Contains("Alternative name", StringComparison.OrdinalIgnoreCase)) continue;
            var m = Regex.Match(line, "\"([^\"]+)\"(?:\\s+\\(([^)]*)\\))?");
            if (!m.Success) continue;
            var kind = m.Groups[2].Value;
            bool isAudio = kind.Contains("audio", StringComparison.OrdinalIgnoreCase)
                           || (inAudioSection && string.IsNullOrEmpty(kind));
            if (isAudio && !res.Contains(m.Groups[1].Value)) res.Add(m.Groups[1].Value);
        }
        return res;
    }

    public static string Shorten(string s, int max = 600)
    {
        s = s.Replace("\r", "").Trim();
        return s.Length <= max ? s : "…" + s[^max..];
    }
}
