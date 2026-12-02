using System.Drawing.Drawing2D;

namespace OtoEkranKayit;

/// <summary>Tepsi ikonlarını kodla çizer (beklemede / kayıt / devre dışı).</summary>
internal static class IconFactory
{
    public enum Kind { Idle, Recording, Disabled }

    public static Icon Create(Kind kind)
    {
        int size = Math.Max(SystemInformation.SmallIconSize.Width, 16);
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            float pad = size * 0.06f;
            var rect = new RectangleF(pad, pad, size - 2 * pad, size - 2 * pad);

            Color bg = kind == Kind.Disabled ? Color.FromArgb(110, 118, 130) : Color.FromArgb(28, 44, 80);
            using (var bgBrush = new SolidBrush(bg))
                g.FillEllipse(bgBrush, rect);

            using (var ring = new Pen(Color.FromArgb(235, 241, 250), Math.Max(1f, size * 0.07f)))
            {
                float r2 = size * 0.12f;
                g.DrawEllipse(ring, rect.X + r2, rect.Y + r2, rect.Width - 2 * r2, rect.Height - 2 * r2);
            }

            float dot = size * 0.40f;
            var dotRect = new RectangleF((size - dot) / 2f, (size - dot) / 2f, dot, dot);
            Color dotColor = kind switch
            {
                Kind.Recording => Color.FromArgb(235, 52, 64),
                Kind.Idle => Color.FromArgb(150, 165, 190),
                _ => Color.FromArgb(190, 195, 205),
            };
            using (var dotBrush = new SolidBrush(dotColor))
                g.FillEllipse(dotBrush, dotRect);

            if (kind == Kind.Disabled)
            {
                using var slash = new Pen(Color.FromArgb(235, 241, 250), Math.Max(1.5f, size * 0.1f));
                g.DrawLine(slash, size * 0.22f, size * 0.78f, size * 0.78f, size * 0.22f);
            }
        }

        IntPtr h = bmp.GetHicon();
        try
        {
            using var tmp = Icon.FromHandle(h);
            return (Icon)tmp.Clone();
        }
        finally
        {
            Native.DestroyIcon(h);
        }
    }
}
