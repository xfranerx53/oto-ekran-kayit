namespace OtoEkranKayit;

/// <summary>Genel kısayol tuşları için gizli pencere.</summary>
internal sealed class HotkeyWindow : NativeWindow, IDisposable
{
    public const int IdManual = 1;
    public const int IdPower = 2;
    public const int IdNote = 3;

    public event Action<int>? HotkeyPressed;
    bool _registered;

    public HotkeyWindow()
    {
        CreateHandle(new CreateParams());
    }

    public void Register(bool enable)
    {
        Unregister();
        if (!enable) return;

        uint mods = Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT;
        bool a = Native.RegisterHotKey(Handle, IdManual, mods, (uint)Keys.R);
        bool b = Native.RegisterHotKey(Handle, IdPower, mods, (uint)Keys.P);
        bool c = Native.RegisterHotKey(Handle, IdNote, mods, (uint)Keys.N);
        _registered = a || b || c;
        if (!a || !b || !c)
            Log.Warn("Bazı kısayol tuşları kaydedilemedi (başka bir uygulama kullanıyor olabilir).");
    }

    void Unregister()
    {
        if (!_registered) return;
        Native.UnregisterHotKey(Handle, IdManual);
        Native.UnregisterHotKey(Handle, IdPower);
        Native.UnregisterHotKey(Handle, IdNote);
        _registered = false;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_HOTKEY)
            HotkeyPressed?.Invoke(m.WParam.ToInt32());
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        Unregister();
        if (Handle != IntPtr.Zero) DestroyHandle();
    }
}
