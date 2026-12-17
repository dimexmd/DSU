using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace DSU;

/// <summary>Program icons: from the registry DisplayIcon, the main exe or a Store logo; a letter tile otherwise.</summary>
public static class Icons
{
    public const int Size = 32;

    static Image? _logo;

    /// <summary>DIMEX's round logo (embedded in the exe).</summary>
    public static Image? Logo
    {
        get
        {
            if (_logo != null) return _logo;
            try
            {
                using var s = typeof(Icons).Assembly.GetManifestResourceStream("dimex-logo.png");
                if (s != null) _logo = new Bitmap(s);
            }
            catch { }
            return _logo;
        }
    }

    public static Bitmap? Load(InstalledApp a)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(a.IconPath))
            {
                var (path, index) = ParseSpec(a.IconPath!);
                var bmp = FromFile(path, index);
                if (bmp != null) return bmp;
            }
            if (!string.IsNullOrEmpty(a.InstallLocation) && Directory.Exists(a.InstallLocation) && a.Scope != InstallScope.Store)
            {
                var exe = Scanner.PickMainExe(a.InstallLocation!);
                if (exe != null) return FromFile(exe, 0);
            }
        }
        catch { }
        return null;
    }

    /// <summary>"C:\x\app.exe",0 / C:\x\app.ico / %SystemRoot%\x.dll,-101</summary>
    internal static (string path, int index) ParseSpec(string spec)
    {
        spec = Environment.ExpandEnvironmentVariables(spec.Trim());
        int index = 0;
        int comma = spec.LastIndexOf(',');
        if (comma > 0 && int.TryParse(spec[(comma + 1)..].Trim(), out var i))
        {
            index = i;
            spec = spec[..comma];
        }
        return (spec.Trim().Trim('"'), index);
    }

    static Bitmap? FromFile(string path, int index)
    {
        if (!File.Exists(path)) return null;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        try
        {
            switch (ext)
            {
                case ".png" or ".jpg" or ".jpeg" or ".bmp":
                    using (var img = Image.FromFile(path)) return Fit(img);
                case ".ico":
                    using (var ic = new Icon(path, Size, Size))
                    using (var b = ic.ToBitmap()) return Fit(b);
                default:
                    var ico = Icon.ExtractIcon(path, index, Size);
                    if (ico == null && index != 0) ico = Icon.ExtractIcon(path, 0, Size);
                    if (ico == null) return null;
                    using (ico)
                    using (var b = ico.ToBitmap()) return Fit(b);
            }
        }
        catch { return null; }
    }

    static Bitmap Fit(Image src)
    {
        var bmp = new Bitmap(Size, Size);
        using var g = Graphics.FromImage(bmp);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float k = Math.Min((float)Size / src.Width, (float)Size / src.Height);
        float w = src.Width * k, h = src.Height * k;
        g.DrawImage(src, (Size - w) / 2, (Size - h) / 2, w, h);
        return bmp;
    }

    static readonly Color[] TileColors =
    {
        Color.FromArgb(59, 74, 94), Color.FromArgb(217, 102, 31), Color.FromArgb(79, 138, 43),
        Color.FromArgb(90, 75, 156), Color.FromArgb(42, 127, 143), Color.FromArgb(138, 59, 92),
        Color.FromArgb(47, 125, 79), Color.FromArgb(181, 96, 58), Color.FromArgb(15, 98, 201),
    };

    /// <summary>Colored rounded tile with one or two letters (same name → same color).</summary>
    public static Bitmap Tile(string name)
    {
        var words = name.Split(new[] { ' ', '-', '_', '.' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => char.IsLetterOrDigit(w[0])).ToList();
        string text = words.Count >= 2 ? $"{words[0][0]}{words[1][0]}"
            : words.Count == 1 ? words[0][..Math.Min(2, words[0].Length)] : "?";
        text = char.ToUpper(text[0]) + (text.Length > 1 ? text[1..].ToLower() : "");

        int hash = 0;
        foreach (var c in name) hash = unchecked(hash * 31 + c);
        var color = TileColors[(int)((uint)hash % TileColors.Length)];

        var bmp = new Bitmap(Size, Size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using (var path = Rounded(new RectangleF(1, 1, Size - 2, Size - 2), 7))
        using (var b = new SolidBrush(color))
            g.FillPath(b, path);
        using var f = new Font("Segoe UI Semibold", text.Length > 1 ? 13f : 16f, GraphicsUnit.Pixel);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(text, f, Brushes.White, new RectangleF(0, 0, Size, Size + 1), sf);
        return bmp;
    }

    static GraphicsPath Rounded(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
