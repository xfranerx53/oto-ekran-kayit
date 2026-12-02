namespace OtoEkranKayit;

/// <summary>
/// Fare (ve isteğe bağlı olarak klavye) etkinliğini yoklama (polling) yöntemiyle algılar.
/// Kanca (hook) kullanmaz; bu yüzden yönetici yetkili pencerelerin üstünde de çalışır.
/// </summary>
internal sealed class ActivityMonitor
{
    Native.POINT _anchor;
    bool _hasAnchor;
    readonly bool[] _prev = new bool[256];

    public int ThresholdPx { get; set; } = 5;
    public bool CountClicks { get; set; } = true;
    public bool CountKeyboard { get; set; }

    /// <summary>Bu yoklamada etkinlik varsa true döner.</summary>
    public bool Poll()
    {
        bool active = false;

        if (Native.GetCursorPos(out var p))
        {
            if (!_hasAnchor)
            {
                _anchor = p;
                _hasAnchor = true;
            }
            else
            {
                int d = Math.Abs(p.X - _anchor.X) + Math.Abs(p.Y - _anchor.Y);
                if (d >= ThresholdPx)
                {
                    active = true;
                    _anchor = p; // titreşim değil, gerçek hareket
                }
            }
        }

        if (CountClicks)
        {
            for (int vk = 0x01; vk <= 0x06; vk++)
            {
                if (vk == 0x03) continue; // Cancel
                if (Edge(vk)) active = true;
            }
        }

        if (CountKeyboard)
        {
            for (int vk = 0x08; vk <= 0xFE; vk++)
            {
                if (Edge(vk)) active = true;
            }
        }

        return active;
    }

    /// <summary>Tuş/düğme "basılı değil" iken "basılı" olduysa true.</summary>
    bool Edge(int vk)
    {
        bool down = (Native.GetAsyncKeyState(vk) & 0x8000) != 0;
        bool edge = down && !_prev[vk];
        _prev[vk] = down;
        return edge;
    }
}
