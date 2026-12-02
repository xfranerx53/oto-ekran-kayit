using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace OtoEkranKayit;

internal sealed record UpdateInfo(bool HasNew, string Tag, string PageUrl, string? AssetUrl, long AssetSize, string? Sha256, string? Error);

internal static class Updater
{
    const string AssetName = "OtoEkranKayit-Setup.exe";

    public static string ReleasesUrl => $"https://github.com/{Paths.RepoOwner}/{Paths.RepoName}/releases/latest";

    public static async Task<UpdateInfo> CheckAsync()
    {
        try
        {
            using var http = NewClient(15);
            var json = await http.GetStringAsync(
                $"https://api.github.com/repos/{Paths.RepoOwner}/{Paths.RepoName}/releases/latest");
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string tag = root.GetProperty("tag_name").GetString() ?? "";
            string page = root.TryGetProperty("html_url", out var u) ? u.GetString() ?? ReleasesUrl : ReleasesUrl;

            string? assetUrl = null, sha = null;
            long size = 0;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in assets.EnumerateArray())
                {
                    if (!string.Equals(a.GetProperty("name").GetString(), AssetName, StringComparison.OrdinalIgnoreCase)) continue;
                    assetUrl = a.GetProperty("browser_download_url").GetString();
                    size = a.TryGetProperty("size", out var sz) ? sz.GetInt64() : 0;
                    if (a.TryGetProperty("digest", out var dg) && dg.ValueKind == JsonValueKind.String)
                    {
                        var d = dg.GetString() ?? "";
                        if (d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) sha = d[7..];
                    }
                    break;
                }
            }

            if (Version.TryParse(tag.TrimStart('v', 'V'), out var remote) &&
                Version.TryParse(Paths.Version, out var local))
            {
                return new UpdateInfo(remote > local, tag, page, assetUrl, size, sha, null);
            }
            return new UpdateInfo(false, tag, page, assetUrl, size, sha, "Sürüm etiketi anlaşılamadı");
        }
        catch (Exception ex)
        {
            return new UpdateInfo(false, "", ReleasesUrl, null, 0, null, ex.Message);
        }
    }

    static HttpClient NewClient(int timeoutSeconds)
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(timeoutSeconds) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("OtoEkranKayit/" + Paths.Version);
        return http;
    }

    /// <summary>Kurulum dosyasını geçici klasöre indirir; boyut/özet doğrulanır. Başarısızsa null.</summary>
    public static async Task<string?> DownloadAsync(UpdateInfo u)
    {
        if (string.IsNullOrEmpty(u.AssetUrl)) return null;
        try
        {
            string dir = Path.Combine(Path.GetTempPath(), "OtoEkranKayit-Update");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, $"OtoEkranKayit-Setup-{u.Tag.TrimStart('v', 'V')}.exe");
            string tmp = file + ".part";

            using (var http = NewClient(600))
            using (var resp = await http.GetAsync(u.AssetUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                await using var fs = File.Create(tmp);
                await resp.Content.CopyToAsync(fs);
            }

            var len = new FileInfo(tmp).Length;
            if (len < 5_000_000 || (u.AssetSize > 0 && len != u.AssetSize))
            {
                Log.Warn($"İndirilen kurulum dosyası beklenen boyutta değil ({len} / {u.AssetSize})");
                File.Delete(tmp);
                return null;
            }

            if (!string.IsNullOrEmpty(u.Sha256))
            {
                string hash;
                await using (var fs = File.OpenRead(tmp))
                    hash = Convert.ToHexString(await SHA256.HashDataAsync(fs));
                if (!hash.Equals(u.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    Log.Warn("İndirilen kurulum dosyasının SHA-256 özeti uyuşmuyor; güncelleme iptal edildi.");
                    File.Delete(tmp);
                    return null;
                }
            }

            File.Move(tmp, file, true);
            return file;
        }
        catch (Exception ex)
        {
            Log.Warn("Güncelleme indirilemedi: " + ex.Message);
            return null;
        }
    }

    /// <summary>Kurulum dosyasını sessiz kipte başlatır (uygulama bunun hemen ardından kapanmalı).</summary>
    public static bool LaunchSilentSetup(string setupPath)
    {
        try
        {
            Process.Start(new ProcessStartInfo(setupPath, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-")
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(setupPath) ?? "",
            });
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("Kurulum başlatılamadı: " + ex.Message);
            return false;
        }
    }

    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }
}
