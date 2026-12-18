using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DSU;

/// <summary>Colors of one theme (light or dark).</summary>
public sealed record Palette(
    Color Bg, Color Panel, Color Nav, Color NavSel, Color Text, Color Muted, Color Border,
    Color Accent, Color AccentSoft, Color Red, Color RedBg, Color Green, Color GreenBg,
    Color Gray, Color Orange, Color Hover, Color Selection);

public static class ColorExt
{
    /// <summary>Halfway between two colors.</summary>
    public static Color Blend(this Color a, Color b, float k = 0.5f) =>
        Color.FromArgb((int)(a.R * k + b.R * (1 - k)), (int)(a.G * k + b.G * (1 - k)), (int)(a.B * k + b.B * (1 - k)));
}

/// <summary>Light / dark theme: palette, dark title bar, menus and small line icons.</summary>
public static class Theme
{
    public static readonly Palette Light = new(
        Bg: Color.FromArgb(243, 244, 246), Panel: Color.White, Nav: Color.FromArgb(236, 238, 242),
        NavSel: Color.FromArgb(221, 230, 244), Text: Color.FromArgb(27, 29, 33), Muted: Color.FromArgb(91, 97, 107),
        Border: Color.FromArgb(218, 221, 227), Accent: Color.FromArgb(15, 98, 201), AccentSoft: Color.FromArgb(226, 236, 251),
        Red: Color.FromArgb(163, 25, 31), RedBg: Color.FromArgb(253, 232, 232), Green: Color.FromArgb(13, 107, 54),
        GreenBg: Color.FromArgb(227, 244, 233), Gray: Color.FromArgb(107, 111, 120), Orange: Color.FromArgb(138, 75, 6),
        Hover: Color.FromArgb(246, 247, 249), Selection: Color.FromArgb(214, 228, 248));

    public static readonly Palette Dark = new(
        Bg: Color.FromArgb(14, 22, 35), Panel: Color.FromArgb(20, 30, 46), Nav: Color.FromArgb(16, 26, 41),
        NavSel: Color.FromArgb(27, 49, 87), Text: Color.FromArgb(230, 235, 242), Muted: Color.FromArgb(147, 160, 180),
        Border: Color.FromArgb(40, 54, 80), Accent: Color.FromArgb(47, 134, 255), AccentSoft: Color.FromArgb(22, 50, 92),
        Red: Color.FromArgb(255, 122, 122), RedBg: Color.FromArgb(64, 30, 40), Green: Color.FromArgb(76, 195, 138),
        GreenBg: Color.FromArgb(23, 53, 39), Gray: Color.FromArgb(125, 136, 154), Orange: Color.FromArgb(240, 170, 80),
        Hover: Color.FromArgb(24, 37, 58), Selection: Color.FromArgb(32, 60, 105));

    public static bool IsDark { get; private set; }
    public static Palette P => IsDark ? Dark : Light;

    /// <summary>"system" | "light" | "dark". Called once at start, before any window.</summary>
    public static void Init(string setting)
    {
        IsDark = setting switch
        {
            "dark" => true,
            "light" => false,
            _ => WindowsAppsDark(),
        };
        if (IsDark) ToolStripManager.Renderer = new DarkMenuRenderer();
    }

    /// <summary>Windows "Choose your app mode": Dark.</summary>
    public static bool WindowsAppsDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    // ---- left menu colors -------------------------------------------------------------------

    /// <summary>Colors of the left menu. Light = dark text on a pale background.</summary>
    public sealed record NavStyle(Color Top, Color Bottom, bool LightBg, Color Strong);

    public static readonly string[] NavKeys = { "navy", "blue", "sky", "light" };

    public static NavStyle Nav(string key)
    {
        if (IsDark)
            return key switch
            {
                "navy" => new(Color.FromArgb(7, 26, 58), Color.FromArgb(10, 42, 92), false, Color.FromArgb(15, 63, 134)),
                "sky" => new(Color.FromArgb(28, 95, 184), Color.FromArgb(23, 79, 156), false, Color.FromArgb(28, 95, 184)),
                "light" => new(Color.FromArgb(22, 35, 58), Color.FromArgb(18, 29, 48), false, Color.FromArgb(47, 134, 255)),
                _ => new(Color.FromArgb(18, 63, 134), Color.FromArgb(15, 53, 112), false, Color.FromArgb(18, 63, 134)),
            };
        return key switch
        {
            "navy" => new(Color.FromArgb(11, 42, 91), Color.FromArgb(15, 63, 134), false, Color.FromArgb(15, 63, 134)),
            "sky" => new(Color.FromArgb(58, 134, 232), Color.FromArgb(42, 111, 208), false, Color.FromArgb(42, 111, 208)),
            "light" => new(Color.FromArgb(230, 239, 252), Color.FromArgb(219, 231, 250), true, Color.FromArgb(15, 98, 201)),
            _ => new(Color.FromArgb(31, 99, 201), Color.FromArgb(26, 85, 176), false, Color.FromArgb(26, 85, 176)),
        };
    }

    /// <summary>Title bar in the menu color (Windows 11; Windows 10 keeps its own).</summary>
    public static void Caption(Form f, NavStyle n)
    {
        if (!f.IsHandleCreated) return;
        try
        {
            var c = n.LightBg && !IsDark ? n.Top : n.Bottom;
            int bg = c.R | (c.G << 8) | (c.B << 16);
            var t = n.LightBg && !IsDark ? Color.FromArgb(27, 29, 33) : Color.White;
            int fg = t.R | (t.G << 8) | (t.B << 16);
            DwmSetWindowAttribute(f.Handle, 35, ref bg, 4);
            DwmSetWindowAttribute(f.Handle, 36, ref fg, 4);
        }
        catch { }
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    static extern int SetWindowTheme(IntPtr hwnd, string? app, string? idList);

    /// <summary>Dark title bar (Windows 10 2004+ / 11).</summary>
    public static void TitleBar(Form f)
    {
        if (!IsDark || !f.IsHandleCreated) return;
        int on = 1;
        try
        {
            if (DwmSetWindowAttribute(f.Handle, 20, ref on, 4) != 0)
                DwmSetWindowAttribute(f.Handle, 19, ref on, 4);
        }
        catch { }
    }

    /// <summary>Dark scroll bars on a list / panel.</summary>
    public static void DarkScroll(Control c)
    {
        if (!IsDark) return;
        try { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch { }
    }

    /// <summary>
    /// Dialogs were drawn with the light colors: in the dark theme swap them for the dark ones,
    /// and darken text boxes, lists and buttons.
    /// </summary>
    public static void Apply(Control root)
    {
        if (!IsDark) return;
        if (root is Form f)
        {
            f.BackColor = Map(f.BackColor, Dark.Bg);
            f.ForeColor = Dark.Text;
            if (f.IsHandleCreated) TitleBar(f); else f.HandleCreated += (_, _) => TitleBar(f);
        }
        foreach (Control c in root.Controls) ApplyOne(c);
    }

    static void ApplyOne(Control c)
    {
        switch (c)
        {
            case TextBoxBase or ListBox or ComboBox or NumericUpDown or ListView or TreeView:
                c.BackColor = Dark.Panel;
                c.ForeColor = Dark.Text;
                if (c is TextBox tb) tb.BorderStyle = BorderStyle.FixedSingle;
                if (c is ComboBox cb) cb.FlatStyle = FlatStyle.Flat;
                if (c.IsHandleCreated) DarkScroll(c); else c.HandleCreated += (_, _) => DarkScroll(c);
                break;
            case Button b:
                b.FlatStyle = FlatStyle.Flat;
                bool primary = b.BackColor.ToArgb() == Light.Accent.ToArgb();
                b.BackColor = primary ? Dark.Accent : Dark.Panel;
                b.ForeColor = primary ? Color.White : Dark.Text;
                b.FlatAppearance.BorderColor = primary ? Dark.Accent : Dark.Border;
                b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(70, 150, 255) : Dark.Hover;
                break;
            case LinkLabel l:
                l.LinkColor = Dark.Accent;
                l.ActiveLinkColor = Dark.Accent;
                l.BackColor = Map(l.BackColor, Dark.Bg);
                l.ForeColor = MapFore(l.ForeColor);
                break;
            default:
                c.BackColor = Map(c.BackColor, c.Parent?.BackColor ?? Dark.Bg);
                c.ForeColor = MapFore(c.ForeColor);
                break;
        }
        foreach (Control ch in c.Controls) ApplyOne(ch);
    }

    /// <summary>Light background → its dark counterpart.</summary>
    static Color Map(Color c, Color fallback)
    {
        if (c.A == 0 || c == Color.Transparent) return c;
        int v = c.ToArgb();
        if (v == Color.White.ToArgb()) return Dark.Panel;
        if (v == Light.Bg.ToArgb() || v == SystemColors.Control.ToArgb()) return Dark.Bg;
        if (v == Light.Nav.ToArgb()) return Dark.Nav;
        if (v == Light.NavSel.ToArgb() || v == Color.FromArgb(226, 232, 243).ToArgb() || v == Color.FromArgb(232, 240, 252).ToArgb()) return Dark.AccentSoft;
        if (v == Light.RedBg.ToArgb()) return Dark.RedBg;
        if (v == Color.FromArgb(255, 244, 229).ToArgb() || v == Color.FromArgb(255, 248, 230).ToArgb()) return Color.FromArgb(60, 45, 20);
        // any other light shade becomes the panel color
        return c.GetBrightness() > 0.8f ? fallback : c;
    }

    static Color MapFore(Color c)
    {
        int v = c.ToArgb();
        if (v == Light.Muted.ToArgb() || v == Color.Gray.ToArgb() || v == SystemColors.GrayText.ToArgb()) return Dark.Muted;
        if (v == Light.Accent.ToArgb()) return Dark.Accent;
        if (v == Light.Red.ToArgb()) return Dark.Red;
        if (v == Light.Green.ToArgb()) return Dark.Green;
        if (v == Light.Orange.ToArgb()) return Dark.Orange;
        if (v == Light.Gray.ToArgb()) return Dark.Gray;
        return c.GetBrightness() < 0.35f ? Dark.Text : c;
    }

    // ---- menus ---------------------------------------------------------------------------

    sealed class DarkMenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Dark.Panel;
        public override Color ImageMarginGradientBegin => Dark.Panel;
        public override Color ImageMarginGradientMiddle => Dark.Panel;
        public override Color ImageMarginGradientEnd => Dark.Panel;
        public override Color MenuBorder => Dark.Border;
        public override Color MenuItemBorder => Dark.Hover;
        public override Color MenuItemSelected => Dark.Hover;
        public override Color MenuItemSelectedGradientBegin => Dark.Hover;
        public override Color MenuItemSelectedGradientEnd => Dark.Hover;
        public override Color SeparatorDark => Dark.Border;
        public override Color SeparatorLight => Dark.Border;
        public override Color CheckBackground => Dark.AccentSoft;
        public override Color CheckSelectedBackground => Dark.AccentSoft;
        public override Color CheckPressedBackground => Dark.AccentSoft;
        public override Color ButtonSelectedBorder => Dark.Hover;
    }

    sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkMenuColors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Dark.Text : Color.FromArgb(100, 112, 130);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Dark.Text;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            using (var b = new SolidBrush(Dark.AccentSoft)) e.Graphics.FillRectangle(b, r);
            Glyph(e.Graphics, "check", Rectangle.Inflate(r, -2, -2), Dark.Text, 2.4f);
        }
    }

    // ---- line icons -----------------------------------------------------------------------

    static readonly Dictionary<(string, int, int), Bitmap> _cache = new();

    /// <summary>A small line icon (24×24 design grid) as a picture, cached.</summary>
    public static Bitmap Icon(string kind, int px, Color color, float stroke = 2f)
    {
        var key = (kind + stroke, px, color.ToArgb());
        if (_cache.TryGetValue(key, out var b)) return b;
        b = new Bitmap(px, px);
        using (var g = Graphics.FromImage(b)) Glyph(g, kind, new Rectangle(0, 0, px, px), color, stroke);
        _cache[key] = b;
        return b;
    }

    /// <summary>Draws a line icon into r.</summary>
    public static void Glyph(Graphics g, string kind, Rectangle r, Color color, float stroke = 2f)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(r.X, r.Y);
        float k = Math.Min(r.Width, r.Height) / 24f;
        g.ScaleTransform(k, k);
        using var pen = new Pen(color, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var brush = new SolidBrush(color);
        void L(params float[] p)
        {
            var pts = new PointF[p.Length / 2];
            for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(p[i * 2], p[i * 2 + 1]);
            g.DrawLines(pen, pts);
        }
        void Letter(string s)
        {
            using var f = new Font("Segoe UI", 11f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(s, f, brush, new RectangleF(3, 3.5f, 18, 18), sf);
        }
        switch (kind)
        {
            case "check": L(5, 12.5f, 9.5f, 17, 19, 7.5f); break;
            case "down": L(12, 4, 12, 15); L(7, 10, 12, 15, 17, 10); L(5, 20, 19, 20); break;
            case "up": L(12, 19, 12, 6); L(6.5f, 11, 12, 5.5f, 17.5f, 11); break;
            case "refresh":
                g.DrawArc(pen, 4, 4, 16, 16, 200, 135);
                L(19.6f, 4.8f, 19.6f, 9.3f, 15.2f, 9.3f);
                g.DrawArc(pen, 4, 4, 16, 16, 20, 135);
                L(4.4f, 19.2f, 4.4f, 14.7f, 8.8f, 14.7f);
                break;
            case "retired": g.DrawEllipse(pen, 3, 3, 18, 18); Letter("!"); break;
            case "question": g.DrawEllipse(pen, 3, 3, 18, 18); Letter("?"); break;
            case "info": g.DrawEllipse(pen, 3, 3, 18, 18); Letter("i"); break;
            case "eyeoff":
                g.DrawArc(pen, 3, 6, 18, 12, 0, 360);
                g.DrawEllipse(pen, 9.5f, 9.5f, 5, 5);
                L(4, 4, 20, 20);
                break;
            case "grid":
                g.DrawRectangle(pen, 3.5f, 3.5f, 7, 7); g.DrawRectangle(pen, 13.5f, 3.5f, 7, 7);
                g.DrawRectangle(pen, 3.5f, 13.5f, 7, 7); g.DrawRectangle(pen, 13.5f, 13.5f, 7, 7);
                break;
            case "doc":
                g.DrawPolygon(pen, new[] { new PointF(6, 3), new PointF(15, 3), new PointF(19, 7), new PointF(19, 21), new PointF(6, 21) });
                L(9, 12, 16, 12); L(9, 16, 16, 16);
                break;
            case "gear":
                g.DrawEllipse(pen, 8.5f, 8.5f, 7, 7);
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4;
                    L(12 + 6.2f * (float)Math.Cos(a), 12 + 6.2f * (float)Math.Sin(a), 12 + 9f * (float)Math.Cos(a), 12 + 9f * (float)Math.Sin(a));
                }
                break;
            case "clock": g.DrawEllipse(pen, 3, 3, 18, 18); L(12, 7, 12, 12, 15.5f, 14); break;
            case "dots":
                foreach (var x in new[] { 5f, 12f, 19f }) g.FillEllipse(brush, x - 1.8f, 10.2f, 3.6f, 3.6f);
                break;
            case "search": g.DrawEllipse(pen, 4, 4, 13, 13); L(15.5f, 15.5f, 20, 20); break;
            case "close": L(7, 7, 17, 17); L(17, 7, 7, 17); break;
            case "folder":
                g.DrawPolygon(pen, new[] { new PointF(3, 7), new PointF(3, 18), new PointF(5, 20), new PointF(19, 20), new PointF(21, 18), new PointF(21, 9), new PointF(19, 8), new PointF(11, 8), new PointF(9, 5), new PointF(5, 5), new PointF(3, 7) });
                break;
        }
        g.Restore(state);
    }
}
