using System.Runtime.InteropServices;

namespace OtoEkranKayit;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // CI doğrulaması: kayıt hattını ekran olmadan dener
        int st = Array.IndexOf(args, "--selftest");
        if (st >= 0)
        {
            string report = st + 1 < args.Length ? args[st + 1] : Path.Combine(Path.GetTempPath(), "oek-selftest.txt");
            return SelfTest.Run(report);
        }

        int ui = Array.IndexOf(args, "--uishot");
        if (ui >= 0 && ui + 1 < args.Length)
        {
            ApplicationConfiguration.Initialize();
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            using var evt = new EventWaitHandle(false, EventResetMode.AutoReset);
            var shotApp = new TrayApp(true, evt);
            shotApp.RunUiShots(args[ui + 1]);
            Application.Run(shotApp);
            return 0;
        }

        bool silent = args.Contains("--tray", StringComparer.OrdinalIgnoreCase);

        using var mutex = new Mutex(true, "OtoEkranKayit_SingleInstance_Mutex", out bool created);
        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "OtoEkranKayit_ShowSettings_Event");
        if (!created)
        {
            // Zaten çalışıyor: elle açıldıysa mevcut örneğin ayar penceresini göster
            if (!silent) showEvent.Set();
            return 0;
        }

        ApplicationConfiguration.Initialize();
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

        Application.ThreadException += (_, e) => Log.Error("Yakalanmamış arayüz hatası", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Yakalanmamış hata", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error("Gözlenmemiş görev hatası", e.Exception); e.SetObserved(); };

        try
        {
            Application.Run(new TrayApp(silent, showEvent));
        }
        catch (Exception ex)
        {
            Log.Error("Uygulama çöktü", ex);
            MessageBox.Show("Beklenmeyen bir hata oluştu:\n\n" + ex.Message + "\n\nAyrıntı günlük dosyasında.",
                Paths.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        GC.KeepAlive(mutex);
        return 0;
    }
}
