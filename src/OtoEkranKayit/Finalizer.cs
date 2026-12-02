using System.Text.RegularExpressions;

namespace OtoEkranKayit;

/// <summary>
/// Kayıt sırasında yazılan "*.rec.mp4" (parçalı MP4) dosyalarını standart,
/// hızlı açılan MP4'e çevirir; çok kısa klipleri siler.
/// </summary>
internal static class Finalizer
{
    static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>
    /// O anda klasörde bulunan *.rec.mp4 dosyalarının anlık görüntüsünü alır ve arka planda işler.
    /// Anlık görüntü eşzamanlı alındığı için sonradan başlayan yeni kayıt etkilenmez.
    /// </summary>
    public static Task EnqueueFolder(string folder, int minClipSeconds)
    {
        string[] files;
        try
        {
            if (!Directory.Exists(folder)) return Task.CompletedTask;
            files = Directory.GetFiles(folder, "*" + Paths.RecExt);
        }
        catch
        {
            return Task.CompletedTask;
        }
        if (files.Length == 0) return Task.CompletedTask;

        return Task.Run(async () =>
        {
            await Gate.WaitAsync();
            try
            {
                foreach (var f in files.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                    await ProcessOne(f, minClipSeconds);
            }
            finally
            {
                Gate.Release();
            }
        });
    }

    static async Task ProcessOne(string rec, int minClipSeconds)
    {
        try
        {
            var fi = new FileInfo(rec);
            if (!fi.Exists) return;

            if (fi.Length < 4096)
            {
                File.Delete(rec); // içinde video olmayan boş dosya
                return;
            }

            string final = rec[..^Paths.RecExt.Length] + ".mp4";
            if (File.Exists(final))
                final = rec[..^Paths.RecExt.Length] + "_" + DateTime.Now.ToString("HHmmss") + ".mp4";

            var (code, outp) = await Ffmpeg.RunAsync(new[]
            {
                "-hide_banner", "-loglevel", "error", "-y",
                "-i", rec, "-c", "copy", "-movflags", "+faststart", final,
            }, 300_000);

            bool ok = code == 0 && File.Exists(final) && new FileInfo(final).Length > 1024;
            if (ok)
            {
                File.Delete(rec);
            }
            else
            {
                Log.Warn($"Dönüştürme başarısız ({code}), parçalı dosya olduğu gibi saklanıyor: {Ffmpeg.Shorten(outp)}");
                try { if (File.Exists(final)) File.Delete(final); } catch { }
                try
                {
                    File.Move(rec, final);
                }
                catch (Exception ex)
                {
                    Log.Warn("Yeniden adlandırılamadı: " + ex.Message);
                    return;
                }
            }

            // çok kısa klip kontrolü (süre artık gerçek MP4'ten okunabilir)
            if (minClipSeconds > 0)
            {
                double dur = await GetDurationAsync(final);
                if (dur >= 0 && dur < minClipSeconds)
                {
                    Log.Info($"Çok kısa klip silindi ({dur:0.0} sn): {Path.GetFileName(final)}");
                    File.Delete(final);
                    return;
                }
            }

            Log.Info("Kayıt hazır: " + final);
        }
        catch (Exception ex)
        {
            Log.Error("Kayıt dosyası işlenemedi: " + rec, ex);
        }
    }

    public static async Task<double> GetDurationAsync(string file)
    {
        var (_, outp) = await Ffmpeg.RunAsync(new[] { "-hide_banner", "-i", file }, 30_000);
        var m = Regex.Match(outp, @"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)");
        if (!m.Success) return -1;
        return int.Parse(m.Groups[1].Value) * 3600.0
               + int.Parse(m.Groups[2].Value) * 60.0
               + double.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
    }
}
