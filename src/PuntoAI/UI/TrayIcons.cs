using System.Drawing.Drawing2D;
using System.Drawing.Text;
using PuntoAI.Core.Layout;

namespace PuntoAI.UI;

/// <summary>Значки трея: флаг текущей раскладки. Автопереключение выключено — флаг серый и перечёркнут.</summary>
internal static class TrayIcons
{
    private static readonly Dictionary<string, Icon> Cache = new();

    public static Icon Get(LayoutKind layout, string? code, bool autoOn)
    {
        var key = $"{layout}|{code}|{autoOn}";
        if (!Cache.TryGetValue(key, out var icon))
        {
            icon = Build(layout, code, autoOn);
            Cache[key] = icon; // значков немного (≤ десятка), так что дескрипторы не освобождаем
        }
        return icon;
    }

    private static Icon Build(LayoutKind layout, string? code, bool autoOn)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);

            var r = new Rectangle(1, 6, 30, 20);
            switch (layout)
            {
                case LayoutKind.Russian: DrawRussia(g, r); break;
                case LayoutKind.English: DrawUsa(g, r); break;
                default: DrawCode(g, r, code ?? "?"); break;
            }
            using (var border = new Pen(Color.FromArgb(130, 0, 0, 0), 1.5f)) g.DrawRectangle(border, r);

            if (!autoOn)
            {
                using var veil = new SolidBrush(Color.FromArgb(150, 90, 90, 90));
                g.FillRectangle(veil, r);
                using var cross = new Pen(Color.FromArgb(235, 220, 30, 30), 4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(cross, 4, 4, 28, 28);
            }
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    private static void DrawRussia(Graphics g, Rectangle r)
    {
        int h = r.Height / 3;
        g.FillRectangle(Brushes.White, r.X, r.Y, r.Width, h);
        using (var blue = new SolidBrush(Color.FromArgb(0x00, 0x39, 0xA6))) g.FillRectangle(blue, r.X, r.Y + h, r.Width, h);
        using (var red = new SolidBrush(Color.FromArgb(0xD5, 0x2B, 0x1E))) g.FillRectangle(red, r.X, r.Y + 2 * h, r.Width, r.Height - 2 * h);
    }

    private static void DrawUsa(Graphics g, Rectangle r)
    {
        float sh = r.Height / 7f;
        using var red = new SolidBrush(Color.FromArgb(0xB2, 0x22, 0x34));
        using var blue = new SolidBrush(Color.FromArgb(0x3C, 0x3B, 0x6E));
        g.FillRectangle(Brushes.White, r);
        for (int i = 0; i < 7; i += 2) g.FillRectangle(red, r.X, r.Y + i * sh, r.Width, sh + 0.5f);
        float cw = r.Width * 0.46f, ch = sh * 4;
        g.FillRectangle(blue, r.X, r.Y, cw, ch);
        for (int row = 0; row < 3; row++)
            for (int col = 0; col < 3; col++)
                g.FillRectangle(Brushes.White, r.X + 2.5f + col * (cw - 4f) / 3f, r.Y + 2f + row * (ch - 3f) / 3f, 2f, 2f);
    }

    private static void DrawCode(Graphics g, Rectangle r, string code)
    {
        using var bg = new SolidBrush(Color.FromArgb(70, 70, 80));
        g.FillRectangle(bg, r);
        using var font = new Font("Segoe UI", 13f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(code, font, Brushes.White, r, fmt);
    }
}
