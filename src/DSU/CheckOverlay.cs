using System.Drawing.Drawing2D;

namespace DSU;

/// <summary>
/// Covers the program list while a check runs: a dimmed picture of the list, a spinning ring
/// and what DSU is doing right now. The list can't be clicked meanwhile.
/// The animation timer runs only while the overlay is shown.
/// </summary>
public sealed class CheckOverlay : Control
{
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 33 };
    Bitmap? _snapshot;
    float _angle;
    string _title = "", _step = "";

    public CheckOverlay()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        Visible = false;
        Cursor = Cursors.WaitCursor;
        _timer.Tick += (_, _) => { _angle = (_angle + 9) % 360; Invalidate(CardRect()); };
    }

    /// <summary>Shows the overlay over <paramref name="under"/> using a screenshot of it.</summary>
    public void Start(Control under, string title, string step)
    {
        _title = title;
        _step = step;
        if (!Visible)
        {
            _snapshot?.Dispose();
            _snapshot = null;
            try
            {
                if (under.Visible && under.IsHandleCreated && under.Width > 0 && under.Height > 0)
                {
                    var r = under.RectangleToScreen(under.ClientRectangle);
                    _snapshot = new Bitmap(r.Width, r.Height);
                    if (Form.ActiveForm == under.FindForm())
                    {
                        // window is in front: a screen copy is exact
                        using var g = Graphics.FromImage(_snapshot);
                        g.CopyFromScreen(r.Location, Point.Empty, r.Size);
                    }
                    else
                        under.DrawToBitmap(_snapshot, new Rectangle(Point.Empty, r.Size));
                }
            }
            catch { _snapshot = null; }
            Visible = true;
            BringToFront();
            _timer.Start();
        }
        Invalidate();
    }

    public void SetStep(string step)
    {
        if (_step == step) return;
        _step = step;
        Invalidate(CardRect());
    }

    public void Stop()
    {
        if (!Visible) return;
        _timer.Stop();
        Visible = false;
        _snapshot?.Dispose();
        _snapshot = null;
    }

    Rectangle CardRect()
    {
        int w = LogicalToDeviceUnits(380), h = LogicalToDeviceUnits(150);
        return new Rectangle((Width - w) / 2, Math.Max(LogicalToDeviceUnits(40), (Height - h) / 3), w, h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (_snapshot != null) g.DrawImage(_snapshot, 0, 0);
        else g.Clear(Color.White);
        using (var veil = new SolidBrush(Color.FromArgb(170, 243, 244, 246)))
            g.FillRectangle(veil, ClientRectangle);

        g.SmoothingMode = SmoothingMode.AntiAlias;
        var card = CardRect();
        using (var path = Round(card, LogicalToDeviceUnits(10)))
        {
            using var shadow = new SolidBrush(Color.FromArgb(30, 0, 0, 0));
            g.TranslateTransform(0, LogicalToDeviceUnits(3));
            g.FillPath(shadow, path);
            g.ResetTransform();
            g.FillPath(Brushes.White, path);
            using var pen = new Pen(Color.FromArgb(220, 223, 229));
            g.DrawPath(pen, path);
        }

        // spinning ring
        int d = LogicalToDeviceUnits(44);
        var ring = new Rectangle(card.X + LogicalToDeviceUnits(24), card.Y + (card.Height - d) / 2, d, d);
        using (var track = new Pen(Color.FromArgb(226, 232, 243), LogicalToDeviceUnits(5)))
            g.DrawEllipse(track, ring);
        using (var arc = new Pen(Color.FromArgb(15, 98, 201), LogicalToDeviceUnits(5)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawArc(arc, ring, _angle, 100);

        int tx = ring.Right + LogicalToDeviceUnits(18);
        var textRect = new Rectangle(tx, card.Y + LogicalToDeviceUnits(36), card.Right - tx - LogicalToDeviceUnits(16), LogicalToDeviceUnits(30));
        using var f1 = new Font("Segoe UI Semibold", 12f);
        TextRenderer.DrawText(g, _title, f1, textRect, Color.FromArgb(27, 29, 33), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        var stepRect = new Rectangle(tx, textRect.Bottom + LogicalToDeviceUnits(4), textRect.Width, LogicalToDeviceUnits(44));
        using var f2 = new Font("Segoe UI", 9.75f);
        TextRenderer.DrawText(g, _step, f2, stepRect, Color.FromArgb(91, 97, 107), TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Invalidate();
    }

    static GraphicsPath Round(Rectangle r, int rad)
    {
        var p = new GraphicsPath();
        int dd = rad * 2;
        p.AddArc(r.X, r.Y, dd, dd, 180, 90);
        p.AddArc(r.Right - dd, r.Y, dd, dd, 270, 90);
        p.AddArc(r.Right - dd, r.Bottom - dd, dd, dd, 0, 90);
        p.AddArc(r.X, r.Bottom - dd, dd, dd, 90, 90);
        p.CloseFigure();
        return p;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _timer.Dispose(); _snapshot?.Dispose(); }
        base.Dispose(disposing);
    }
}
