using System.Drawing.Drawing2D;

namespace DSU;

internal sealed class SettingsCard : FlowLayoutPanel
{
    public SettingsCard() { DoubleBuffered = true; ResizeRedraw = true; }
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Theme.P.Bg);
        if (Width < 3 || Height < 3) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var shape = NavCapsule.Round(new RectangleF(0.5f, 0.5f, Width - 2, Height - 2), 10 * DeviceDpi / 96f);
        using var brush = new SolidBrush(Theme.P.Panel);
        using var pen = new Pen(Theme.P.Border);
        e.Graphics.FillPath(brush, shape); e.Graphics.DrawPath(pen, shape);
    }
}
internal sealed class SettingsGlyph(string glyph, Color color) : Control
{
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(color.Blend(Theme.P.Panel, .16f));
        e.Graphics.FillEllipse(brush, 1, 1, Width - 2, Height - 2);
        using var font = new Font("Segoe UI Symbol", 12);
        TextRenderer.DrawText(e.Graphics, glyph, font, ClientRectangle, color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}
internal sealed class SettingsToggle : CheckBox
{
    public SettingsToggle()
    {
        AutoSize = false; Size = new Size(38, 24); Margin = Padding.Empty;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
    }
    protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Parent?.BackColor ?? Theme.P.Panel); g.SmoothingMode = SmoothingMode.AntiAlias;
        float h = Height * .7f, y = (Height - h) / 2, w = Width - 4;
        using var path = NavCapsule.Round(new RectangleF(2, y, w, h), h / 2);
        using var track = new SolidBrush(Checked && Enabled ? Theme.P.Accent : Theme.P.Gray.Blend(Theme.P.Panel, .48f));
        g.FillPath(track, path);
        using var knob = new SolidBrush(Color.White);
        g.FillEllipse(knob, Checked ? 2 + w - h + 2 : 4, y + 2, h - 4, h - 4);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
    }
}
internal sealed class SettingsRow : Panel
{
    readonly Label label, detail;
    readonly Control input;
    public SettingsRow(string text, Control input, string? hint)
    {
        this.input = input; DoubleBuffered = true; Margin = Padding.Empty; BackColor = Theme.P.Panel;
        label = new Label { Text = text, ForeColor = Theme.P.Text, TextAlign = ContentAlignment.MiddleLeft };
        detail = new Label { Text = hint ?? "", ForeColor = Theme.P.Muted, Font = new Font("Segoe UI", 8.5f), Visible = hint != null };
        input.AccessibleName = text;
        Controls.Add(label); Controls.Add(detail); Controls.Add(input);
        input.EnabledChanged += (_, _) => { label.ForeColor = input.Enabled ? Theme.P.Text : Theme.P.Muted; };
        label.ForeColor = input.Enabled ? Theme.P.Text : Theme.P.Muted;
        Size = new Size(400, 40);
    }
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (label == null || detail == null || input == null) return;
        int w = Math.Max(1, Width), iw = input is FlowLayoutPanel ? input.PreferredSize.Width : input.Width;
        bool stack = iw > w * .65;
        int lw = Math.Max(1, stack ? w : w - iw - 12);
        int lh = TextRenderer.MeasureText(label.Text, label.Font, new Size(lw, 1000), TextFormatFlags.WordBreak).Height;
        int dh = detail.Text.Length == 0 ? 0 : TextRenderer.MeasureText(detail.Text, detail.Font, new Size(lw, 1000), TextFormatFlags.WordBreak).Height;
        int ih = input is FlowLayoutPanel ? input.PreferredSize.Height : input.Height;
        int h = Math.Max(36, (stack ? lh + dh + ih + 12 : Math.Max(lh + dh, ih) + 12));
        if (Height != h) Height = h;
        int top = stack ? 4 : (h - lh - dh) / 2;
        label.SetBounds(0, top, lw, lh); detail.SetBounds(0, top + lh, lw, dh);
        input.Location = new Point(Math.Max(0, w - iw), stack ? lh + dh + 6 : (h - ih) / 2);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); using var pen = new Pen(Theme.P.Border.Blend(Theme.P.Panel, .55f));
        e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1);
    }
}
