using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;

namespace OtoEkranKayit;

internal static class Updater
{
    public static string ReleasesUrl => $"https://github.com/{Paths.RepoOwner}/{Paths.RepoName}/releases/latest";

    /// <returns>(yeniVarMi, etiket, adres, hata)</returns>
    public static async Task<(bool HasNew, string Tag, string Url, string? Error)> CheckAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("OtoEkranKayit/" + Paths.Version);
            var json = await http.GetStringAsync(
                $"https://api.github.com/repos/{Paths.RepoOwner}/{Paths.RepoName}/releases/latest");
            using var doc = JsonDocument.Parse(json);
            string tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
            string url = doc.RootElement.TryGetProperty("html_url", out var u) ? u.GetString() ?? ReleasesUrl : ReleasesUrl;
            if (Version.TryParse(tag.TrimStart('v', 'V'), out var remote) &&
                Version.TryParse(Paths.Version, out var local))
            {
                return (remote > local, tag, url, null);
            }
            return (false, tag, url, "Sürüm etiketi anlaşılamadı");
        }
        catch (HttpRequestException ex)
        {
            return (false, "", ReleasesUrl, ex.Message);
        }
        catch (Exception ex)
        {
            return (false, "", ReleasesUrl, ex.Message);
        }
    }

    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }
}
