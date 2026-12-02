using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace OtoEkranKayit;

/// <summary>Bir ekran öğesinin (düğme, kutu, menü…) Windows "UI Automation" ile okunan bilgisi.</summary>
internal sealed class UiaInfo
{
    public string? Name { get; set; }
    public string? Type { get; set; }
    public string? AutoId { get; set; }
    public string? Class { get; set; }
    public string? Value { get; set; }
    public string? Rect { get; set; }
    public string? Path { get; set; }
    public bool Password { get; set; }
}

/// <summary>
/// UI Automation ile ekrandaki öğelerin adlarını okur. Mikro gibi programların öğeleri
/// okunabiliyorsa "şu düğmeye basıldı" bilgisi kesin olarak kaydedilir; okunamıyorsa yalnızca ekran görüntüsü kalır.
/// Çağrılar her zaman arka plan iş parçacığında ve zaman sınırıyla yapılır (donan program arayüzü kilitlemesin diye).
/// </summary>
internal static class Uia
{
    static readonly Regex PwdName = new(@"şifre|parola|password|passwd|\bpin\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static async Task<UiaInfo?> DescribePointAsync(int x, int y, int timeoutMs = 2000)
    {
        var work = Task.Run(() => DescribePoint(x, y));
        var done = await Task.WhenAny(work, Task.Delay(timeoutMs)).ConfigureAwait(false);
        return done == work && work.IsCompletedSuccessfully ? work.Result : null;
    }

    public static async Task<bool> FocusIsPasswordAsync(int timeoutMs = 1200)
    {
        var work = Task.Run(() =>
        {
            try
            {
                var f = AutomationElement.FocusedElement;
                if (f == null) return false;
                return Make(f, false).Password;
            }
            catch
            {
                return false;
            }
        });
        var done = await Task.WhenAny(work, Task.Delay(timeoutMs)).ConfigureAwait(false);
        return done == work && work.IsCompletedSuccessfully && work.Result;
    }

    /// <summary>
    /// Noktadaki öğeyi bulur. Ekranı kaplayan saydam katmanlar (NVIDIA overlay gibi) FromPoint'i yanıltabildiği için,
    /// bulunan öğe imlecin altındaki gerçek pencerenin programına ait değilse o pencerenin içinde aranır.
    /// </summary>
    static AutomationElement? ResolveElement(int x, int y)
    {
        var pt = new System.Windows.Point(x, y);
        var el = AutomationElement.FromPoint(pt);
        try
        {
            var h = Native.WindowFromPoint(new Native.POINT { X = x, Y = y });
            if (h == IntPtr.Zero) return el;
            var root = Native.GetAncestor(h, Native.GA_ROOT);
            if (root == IntPtr.Zero) root = h;
            Native.GetWindowThreadProcessId(root, out uint rootPid);
            int elPid = el?.Current.ProcessId ?? 0;
            if (rootPid == 0 || (el != null && elPid == (int)rootPid)) return el;

            var inner = DescendInWindow(AutomationElement.FromHandle(root), pt);
            return inner ?? el;
        }
        catch
        {
            return el;
        }
    }

    static AutomationElement? DescendInWindow(AutomationElement rootEl, System.Windows.Point pt)
    {
        var walker = TreeWalker.ControlViewWalker;
        var deadline = DateTime.UtcNow.AddMilliseconds(1500);
        var cur = rootEl;
        for (int depth = 0; depth < 20; depth++)
        {
            AutomationElement? hit = null;
            var c = walker.GetFirstChild(cur);
            int n = 0;
            while (c != null && n++ < 500 && DateTime.UtcNow < deadline)
            {
                try
                {
                    var r = c.Current.BoundingRectangle;
                    if (!r.IsEmpty && r.Contains(pt)) { hit = c; break; }
                }
                catch { }
                c = walker.GetNextSibling(c);
            }
            if (hit == null) break;
            cur = hit;
        }
        return cur;
    }

    internal static UiaInfo? DescribePoint(int x, int y)
    {
        try
        {
            var el = ResolveElement(x, y);
            if (el == null) return null;
            var info = Make(el, true);
            info.Path = AncestorPath(el);
            return info;
        }
        catch (ElementNotAvailableException)
        {
            return null;
        }
        catch (Exception ex)
        {
            Log.Warn("UI Automation okuma hatası: " + ex.Message);
            return null;
        }
    }

    /// <summary>Kendini-test için: hata olursa istisna metnini de döndürür.</summary>
    internal static (UiaInfo? Info, string? Error) DescribePointDiag(int x, int y)
    {
        try
        {
            var el = ResolveElement(x, y);
            if (el == null) return (null, "öğe bulunamadı");
            var info = Make(el, true);
            info.Path = AncestorPath(el);
            return (info, null);
        }
        catch (Exception ex)
        {
            return (null, ex.GetType().Name + ": " + ex.Message);
        }
    }

    static UiaInfo Make(AutomationElement el, bool withValue)
    {
        var i = new UiaInfo();
        try { i.Name = Clip(el.Current.Name, 120); } catch { }
        try { i.Type = TypeName(el.Current.ControlType); } catch { }
        try { i.AutoId = Clip(el.Current.AutomationId, 80); } catch { }
        try { i.Class = Clip(el.Current.ClassName, 60); } catch { }
        try { i.Password = el.Current.IsPassword; } catch { }
        try
        {
            var r = el.Current.BoundingRectangle;
            if (!r.IsEmpty && !double.IsInfinity(r.Width) && !double.IsInfinity(r.X))
                i.Rect = $"{(int)r.X},{(int)r.Y},{(int)r.Width},{(int)r.Height}";
        }
        catch { }

        if (!i.Password && !string.IsNullOrEmpty(i.Name) && PwdName.IsMatch(i.Name)) i.Password = true;

        if (withValue && !i.Password)
        {
            try
            {
                if (el.TryGetCurrentPattern(ValuePattern.Pattern, out var p) && p is ValuePattern vp)
                    i.Value = Clip(vp.Current.Value, 150);
            }
            catch { }
        }
        return i;
    }

    static string? AncestorPath(AutomationElement el)
    {
        var parts = new List<string>();
        try
        {
            var w = TreeWalker.ControlViewWalker;
            AutomationElement? p = el;
            for (int i = 0; i < 10 && parts.Count < 4; i++)
            {
                p = w.GetParent(p!);
                if (p == null) break;
                if (Automation.Compare(p, AutomationElement.RootElement)) break;
                var n = Clip(p.Current.Name, 60);
                if (n != null) parts.Add($"{TypeName(p.Current.ControlType)} \"{n}\"");
            }
        }
        catch
        {
        }
        parts.Reverse();
        return parts.Count == 0 ? null : string.Join(" > ", parts);
    }

    static string TypeName(ControlType ct)
    {
        var n = ct.ProgrammaticName ?? "";
        return n.StartsWith("ControlType.") ? n["ControlType.".Length..] : n;
    }

    static string? Clip(string? s, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Replace("\r", " ").Replace("\n", " ").Trim();
        return s.Length > max ? s[..max] + "…" : s;
    }

    // ------------------------------------------------------------------
    // "Ekran okuma testi": öndeki pencerenin öğe ağacını dosyaya döker
    // ------------------------------------------------------------------

    public sealed record ProbeResult(int Total, int Named, int WithId, string Title, string Process, string Verdict);

    public static ProbeResult Probe(IntPtr hwnd, string processName, string file)
    {
        var body = new StringBuilder();
        int total = 0, named = 0, withId = 0;
        string title = "";
        var started = DateTime.UtcNow;
        bool truncated = false;

        try
        {
            var root = AutomationElement.FromHandle(hwnd);
            try { title = root.Current.Name ?? ""; } catch { }
            var walker = TreeWalker.ControlViewWalker;

            void Walk(AutomationElement e, int depth)
            {
                if (total >= 2500 || (DateTime.UtcNow - started).TotalSeconds > 12) { truncated = true; return; }
                total++;
                string name = "", type = "", id = "", cls = "", rect = "";
                bool pwd = false;
                try { name = Clip(e.Current.Name, 80) ?? ""; } catch { }
                try { type = TypeName(e.Current.ControlType); } catch { }
                try { id = Clip(e.Current.AutomationId, 60) ?? ""; } catch { }
                try { cls = Clip(e.Current.ClassName, 40) ?? ""; } catch { }
                try { pwd = e.Current.IsPassword; } catch { }
                try
                {
                    var r = e.Current.BoundingRectangle;
                    if (!r.IsEmpty && !double.IsInfinity(r.Width)) rect = $"{(int)r.X},{(int)r.Y},{(int)r.Width},{(int)r.Height}";
                }
                catch { }
                if (name.Length > 0) named++;
                if (id.Length > 0) withId++;

                body.Append(' ', depth * 2).Append(type).Append(' ');
                body.Append(name.Length > 0 ? $"\"{name}\"" : "(adsız)");
                if (id.Length > 0) body.Append($" id={id}");
                if (cls.Length > 0) body.Append($" sınıf={cls}");
                if (rect.Length > 0) body.Append($" konum={rect}");
                if (pwd) body.Append(" [şifre alanı]");
                body.AppendLine();

                if (depth >= 9) return;
                AutomationElement? c;
                try { c = walker.GetFirstChild(e); } catch { return; }
                int guard = 0;
                while (c != null && guard++ < 400)
                {
                    Walk(c, depth + 1);
                    if (truncated) return;
                    try { c = walker.GetNextSibling(c); } catch { break; }
                }
            }

            Walk(root, 0);
        }
        catch (Exception ex)
        {
            body.AppendLine("Pencere okunamadı: " + ex.Message);
        }

        double namedPct = total == 0 ? 0 : 100.0 * named / total;
        string verdict =
            total <= 3 ? "ÇOK ZAYIF: program öğelerini Windows'a hemen hiç göstermiyor. Düğme adları okunamaz; ekran görüntüsü + imleç konumu yöntemi gerekir." :
            namedPct < 25 ? "ZAYIF: öğelerin çoğunun adı yok. Kısmen okunabilir; tıklanan yerin adı çoğu zaman bilinemez." :
            namedPct < 60 ? "ORTA: öğelerin yarısına yakınının adı okunabiliyor." :
            "İYİ: öğelerin çoğunun adı okunabiliyor. Hangi düğmeye basıldığı kesin olarak kaydedilebilir.";

        var sb = new StringBuilder();
        sb.AppendLine("# Ekran okuma testi (UI Automation)");
        sb.AppendLine();
        sb.AppendLine($"- Zaman: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"- Bilgisayar: {Environment.MachineName}");
        sb.AppendLine($"- Pencere: \"{title}\"  (program: {processName})");
        sb.AppendLine($"- Toplam öğe: {total}{(truncated ? " (sınıra ulaşıldı, kesildi)" : "")}  |  adı olan: {named} (%{namedPct:0})  |  kimlik (id) olan: {withId}");
        sb.AppendLine($"- Değerlendirme: {verdict}");
        sb.AppendLine();
        sb.AppendLine("## Öğe ağacı");
        sb.AppendLine("```");
        sb.Append(body);
        sb.AppendLine("```");
        try { File.WriteAllText(file, sb.ToString(), new UTF8Encoding(true)); } catch (Exception ex) { Log.Warn("Test raporu yazılamadı: " + ex.Message); }

        return new ProbeResult(total, named, withId, title, processName, verdict);
    }
}
