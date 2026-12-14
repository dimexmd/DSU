namespace DSU;

/// <summary>Pick which programs from a bundle to install (those already installed are not listed).</summary>
public sealed class BundleDialog : Form
{
    protected override void OnLoad(EventArgs e)
    {
        Theme.Apply(this);
        base.OnLoad(e);
    }

    readonly CheckedListBox _list = new() { CheckOnClick = true, IntegralHeight = false, Dock = DockStyle.Fill };
    readonly List<(string id, string source)> _packages;

    public List<(string id, string source)> Selected { get; } = new();

    public BundleDialog(List<(string id, string source)> packages, int alreadyInstalled)
    {
        _packages = packages;
        Text = Loc.T("bundle_title");
        Font = new Font("Segoe UI", 9.75f);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = MaximizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(560, 520);
        Padding = new Padding(14);

        var head = new Label
        {
            Dock = DockStyle.Top,
            Height = 46,
            Text = Loc.F("bundle_text", packages.Count, alreadyInstalled),
        };
        foreach (var p in packages)
            _list.Items.Add(p.source == "winget" ? p.id : $"{p.id}  ({p.source})", true);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 10, 0, 0) };
        var ok = new Button { Text = Loc.T("bundle_install"), AutoSize = true, MinimumSize = new Size(140, 32), DialogResult = DialogResult.OK };
        var cancel = new Button { Text = Loc.T("close_cancel"), AutoSize = true, MinimumSize = new Size(110, 32), DialogResult = DialogResult.Cancel };
        var all = new Button { Text = Loc.T("bundle_toggle"), AutoSize = true, MinimumSize = new Size(110, 32) };
        all.Click += (_, _) =>
        {
            bool any = _list.CheckedItems.Count > 0;
            for (int i = 0; i < _list.Items.Count; i++) _list.SetItemChecked(i, !any);
        };
        ok.Click += (_, _) =>
        {
            foreach (int i in _list.CheckedIndices) Selected.Add(_packages[i]);
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        buttons.Controls.Add(all);
        AcceptButton = ok;
        CancelButton = cancel;

        Controls.Add(_list);
        Controls.Add(buttons);
        Controls.Add(head);
    }
}
