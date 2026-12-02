using Microsoft.Win32;

namespace OtoEkranKayit;

internal static class Startup
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "OtoEkranKayit";

    public static void Apply(bool enable)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (k == null) return;
            if (enable)
                k.SetValue(ValueName, $"\"{Application.ExecutablePath}\" --tray");
            else
                k.DeleteValue(ValueName, false);
        }
        catch (Exception ex)
        {
            Log.Warn("Başlangıç kaydı yazılamadı: " + ex.Message);
        }
    }

    public static bool IsEnabled()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(ValueName) != null;
        }
        catch
        {
            return false;
        }
    }
}
