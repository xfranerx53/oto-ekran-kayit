using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;

namespace OtoEkranKayit;

internal sealed class RecorderExitedEventArgs : EventArgs
{
    public int ExitCode { get; init; }
    public string Tail { get; init; } = "";
    public TimeSpan Lifetime { get; init; }
}

/// <summary>Tek bir ffmpeg işlemini başlatıp durdurur.</summary>
internal sealed class Recorder
{
    readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    readonly ConcurrentQueue<string> _tail = new();
    Process? _proc;
    Process? _stopping;
    DateTime _startedUtc;

    public bool IsRunning
    {
        get
        {
            try { return _proc != null && !_proc.HasExited; }
            catch { return false; }
        }
    }

    public DateTime StartedUtc => _startedUtc;

    /// <summary>ffmpeg kendiliğinden (biz durdurmadan) kapanırsa tetiklenir. UI iş parçacığında çağrılır.</summary>
    public event EventHandler<RecorderExitedEventArgs>? UnexpectedExit;

    public bool Start(AppSettings s, string encoder, CaptureOverrides? ov, out string? error)
    {
        error = null;
        if (IsRunning) return true;

        if (!Ffmpeg.Exists)
        {
            error = "ffmpeg bulunamadı (kurulum bozuk olabilir): " + Paths.Ffmpeg;
            return false;
        }

        try
        {
            Directory.CreateDirectory(s.OutputFolder);
        }
        catch (Exception ex)
        {
            error = "Kayıt klasörü oluşturulamadı: " + ex.Message;
            return false;
        }

        bool segmented = (ov?.SegmentSeconds ?? 0) > 0 || s.SegmentMinutes > 0;
        string baseName = segmented
            ? Paths.FilePrefix + "%Y-%m-%d_%H-%M-%S" + Paths.RecExt
            : Paths.FilePrefix + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + Paths.RecExt;
        string output = Path.Combine(s.OutputFolder, baseName);

        var args = Ffmpeg.BuildCaptureArgs(s, encoder, output, segmented, ov);

        var psi = new ProcessStartInfo(Paths.Ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardErrorEncoding = Encoding.UTF8,
            StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = s.OutputFolder,
        };
        foreach (var x in args) psi.ArgumentList.Add(x);

        Log.Info("ffmpeg başlatılıyor: " + string.Join(' ', args.Select(Quote)));

        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        while (_tail.TryDequeue(out _)) { }
        p.ErrorDataReceived += (_, e) => PushTail(e.Data);
        p.OutputDataReceived += (_, e) => PushTail(e.Data);
        p.Exited += (_, _) => OnProcExited(p);

        try
        {
            p.Start();
            p.BeginErrorReadLine();
            p.BeginOutputReadLine();
        }
        catch (Exception ex)
        {
            error = "ffmpeg başlatılamadı: " + ex.Message;
            Log.Error(error, ex);
            p.Dispose();
            return false;
        }

        _proc = p;
        _startedUtc = DateTime.UtcNow;
        return true;
    }

    void PushTail(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        _tail.Enqueue(line);
        while (_tail.Count > 40) _tail.TryDequeue(out _);
    }

    string TailText() => string.Join(Environment.NewLine, _tail.ToArray());

    void OnProcExited(Process p)
    {
        if (ReferenceEquals(_stopping, p)) return; // biz durdurduk
        if (!ReferenceEquals(_proc, p)) return;

        int code;
        try { code = p.ExitCode; } catch { code = -1; }
        var args = new RecorderExitedEventArgs
        {
            ExitCode = code,
            Tail = TailText(),
            Lifetime = DateTime.UtcNow - _startedUtc,
        };
        _proc = null;
        Log.Warn($"ffmpeg beklenmedik şekilde kapandı (kod {code}). Son satırlar:{Environment.NewLine}{args.Tail}");

        void Raise(object? _) => UnexpectedExit?.Invoke(this, args);
        if (_ui != null) _ui.Post(Raise, null); else Raise(null);
    }

    /// <summary>Kaydı düzgünce bitirir (ffmpeg'e 'q' gönderir), gerekirse sonlandırır.</summary>
    public async Task StopAsync()
    {
        var p = _proc;
        if (p == null) return;
        _stopping = p;
        try
        {
            if (!p.HasExited)
            {
                try
                {
                    p.StandardInput.WriteLine("q");
                    p.StandardInput.Flush();
                }
                catch { }

                bool exited = await Task.Run(() => p.WaitForExit(10000));
                if (!exited)
                {
                    Log.Warn("ffmpeg 10 sn içinde kapanmadı, sonlandırılıyor");
                    try { p.Kill(true); } catch { }
                    await Task.Run(() => p.WaitForExit(3000));
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Durdurma hatası: " + ex.Message);
        }
        finally
        {
            _proc = null;
            _stopping = null;
            try { p.Dispose(); } catch { }
        }
    }

    /// <summary>Kapanış/oturum bitişi gibi anlarda bloklayarak durdurur.</summary>
    public void StopBlocking(int waitMs)
    {
        var p = _proc;
        if (p == null) return;
        _stopping = p;
        try
        {
            if (!p.HasExited)
            {
                try { p.StandardInput.WriteLine("q"); p.StandardInput.Flush(); } catch { }
                if (!p.WaitForExit(waitMs)) { try { p.Kill(true); } catch { } }
            }
        }
        catch { }
        finally
        {
            _proc = null;
            _stopping = null;
        }
    }

    /// <summary>Önceki oturumdan kalmış, bizim ffmpeg'imize ait yetim işlemleri kapatır.</summary>
    public static void KillOrphans()
    {
        try
        {
            // Yetim = bu uygulama başlamadan önce kalmış işlem. Sonradan başlayanlara (örn. kendini-test) dokunulmaz.
            var me = Process.GetCurrentProcess().StartTime;
            foreach (var p in Process.GetProcessesByName("ffmpeg"))
            {
                try
                {
                    if (p.StartTime >= me) continue;
                    var path = p.MainModule?.FileName;
                    if (path != null && string.Equals(path, Paths.Ffmpeg, StringComparison.OrdinalIgnoreCase))
                    {
                        Log.Warn("Yetim ffmpeg işlemi kapatılıyor, PID " + p.Id);
                        p.Kill(true);
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    static string Quote(string a) => a.Contains(' ') ? "\"" + a + "\"" : a;
}
