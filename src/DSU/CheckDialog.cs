namespace DSU;

/// <summary>A manual check: progress while it runs, the result afterwards, closed with OK.</summary>
public sealed class CheckDialog : Form
{
    readonly Func<Action<string>, Task<(string text, bool attention)>> _work;
    readonly bool _marks;
    readonly Label _text = new();
    readonly ProgressBar _bar = new();
    readonly Button _ok = new();
    readonly Button _action = new();
    bool _busy = true;

    /// <summary>The user pressed the extra button (for example "Обновить DSU").</summary>
    public bool ActionRequested { get; private set; }

    /// <param name="work">Runs the check; may report progress text; returns the result text (empty = close at once)
    /// and whether it needs attention (an update was found).</param>
    /// <param name="actionText">Extra button shown next to OK when the result needs attention.</param>
    /// <param name="marks">Color the result and put ↑ / ✓ before it.</param>
    public CheckDialog(string title, string progress, Func<Action<string>, Task<(string text, bool attention)>> work,
        string? actionText = null, bool marks = false)
    {
        _work = work;
        _marks = marks;
        Text = title;
        Font = new Font("Segoe UI", 9.75f);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(440, 160);

        _text.SetBounds(20, 18, 400, 54);
        _text.Text = progress;
        _text.UseMnemonic = false;
        _bar.SetBounds(20, 80, 400, 16);
        _bar.Style = ProgressBarStyle.Marquee;
        _bar.MarqueeAnimationSpeed = 30;

        _ok.SetBounds(310, 114, 110, 32);
        _ok.Text = Loc.T("btn_ok");
        _ok.DialogResult = DialogResult.OK;
        _ok.Enabled = false;
        _action.SetBounds(160, 114, 140, 32);
        _action.Text = actionText ?? "";
        _action.Visible = false;
        _action.Click += (_, _) => { ActionRequested = true; DialogResult = DialogResult.OK; };
        _actionText = actionText;

        Controls.AddRange(new Control[] { _text, _bar, _action, _ok });
        AcceptButton = _ok;
    }

    readonly string? _actionText;

    protected override void OnLoad(EventArgs e)
    {
        Theme.Apply(this);
        base.OnLoad(e);
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        string text;
        bool attention = false;
        try { (text, attention) = await _work(s => { if (!IsDisposed) _text.Text = s; }); }
        catch (Exception ex) { text = ex.Message; }
        _busy = false;
        if (IsDisposed) return;
        if (text.Length == 0) { DialogResult = DialogResult.OK; return; }
        _bar.Style = ProgressBarStyle.Continuous;
        _bar.Value = _bar.Maximum;
        _text.Text = _marks ? (attention ? "↑  " : "✓  ") + text : text;
        if (_marks) _text.ForeColor = attention ? Theme.P.Red : Theme.P.Green;
        _action.Visible = attention && !string.IsNullOrEmpty(_actionText);
        _ok.Enabled = true;
        _ok.Focus();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_busy) e.Cancel = true;   // wait for the result
        base.OnFormClosing(e);
    }
}
