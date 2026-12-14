namespace DSU;

/// <summary>"Параметры обновления" for one program: scope, installer window, hash check.</summary>
public sealed class OptionsDialog : Form
{
    protected override void OnLoad(EventArgs e)
    {
        Theme.Apply(this);
        base.OnLoad(e);
    }

    readonly ComboBox _scope = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
    readonly CheckBox _interactive = new() { AutoSize = true };
    readonly CheckBox _skipHash = new() { AutoSize = true };
    static readonly string[] Scopes = { "", "machine", "user" };

    public PackageOptions Result { get; private set; }

    public OptionsDialog(string name, PackageOptions current)
    {
        Result = current;
        Text = Loc.F("opt_title", name);
        Font = new Font("Segoe UI", 9.75f);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);

        var p = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Dock = DockStyle.Fill };
        p.Controls.Add(new Label { Text = Loc.T("opt_scope"), AutoSize = true, Font = new Font("Segoe UI Semibold", 9.75f) });
        _scope.Items.AddRange(new object[] { Loc.T("opt_scope_auto"), Loc.T("opt_scope_machine"), Loc.T("opt_scope_user") });
        _scope.SelectedIndex = Math.Max(0, Array.IndexOf(Scopes, current.Scope));
        p.Controls.Add(_scope);

        _interactive.Text = Loc.T("opt_interactive");
        _interactive.Checked = current.Interactive;
        _interactive.Margin = new Padding(0, 16, 0, 0);
        p.Controls.Add(_interactive);

        _skipHash.Text = Loc.T("opt_skiphash");
        _skipHash.Checked = current.SkipHash;
        _skipHash.Margin = new Padding(0, 12, 0, 0);
        p.Controls.Add(_skipHash);
        p.Controls.Add(new Label
        {
            Text = Loc.T("opt_skiphash_warn"),
            AutoSize = true,
            MaximumSize = new Size(LogicalToDeviceUnits(460), 0),
            ForeColor = Color.FromArgb(138, 75, 6),
            Margin = new Padding(18, 2, 0, 0),
        });

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 18, 0, 0) };
        var ok = new Button { Text = Loc.T("opt_save"), AutoSize = true, MinimumSize = new Size(110, 32), DialogResult = DialogResult.OK };
        var cancel = new Button { Text = Loc.T("close_cancel"), AutoSize = true, MinimumSize = new Size(110, 32), DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) => Result = new PackageOptions
        {
            Scope = Scopes[Math.Max(0, _scope.SelectedIndex)],
            Interactive = _interactive.Checked,
            SkipHash = _skipHash.Checked,
        };
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);
        p.Controls.Add(buttons);
        AcceptButton = ok;
        CancelButton = cancel;
        Controls.Add(p);
    }
}
