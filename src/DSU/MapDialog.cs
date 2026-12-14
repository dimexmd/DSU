namespace DSU;

/// <summary>Pick the winget package that matches an installed program winget didn't recognize.</summary>
public sealed class MapDialog : Form
{
    protected override void OnLoad(EventArgs e)
    {
        Theme.Apply(this);
        base.OnLoad(e);
    }

    readonly ListView _list = new();
    public string? SelectedId { get; private set; }

    public MapDialog(InstalledApp app, List<WingetEntry> found)
    {
        Text = Loc.T("map_title");
        Font = new Font("Segoe UI", 9.75f);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(640, 400);
        Padding = new Padding(14);

        var label = new Label
        {
            Dock = DockStyle.Top,
            Height = 48,
            Text = Loc.F("map_text", app.Name, app.Version.Length > 0 ? app.Version : "?"),
        };

        _list.Dock = DockStyle.Fill;
        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.MultiSelect = false;
        _list.HideSelection = false;
        _list.Columns.Add(Loc.T("col_name"), LogicalToDeviceUnits(240));
        _list.Columns.Add("ID", LogicalToDeviceUnits(240));
        _list.Columns.Add(Loc.T("col_available"), LogicalToDeviceUnits(110));
        foreach (var f in found)
            _list.Items.Add(new ListViewItem(new[] { f.Name, f.Id, f.Version }) { Tag = f.Id });
        // preselect the closest name
        var best = _list.Items.Cast<ListViewItem>().FirstOrDefault(i => Scanner.SameApp(i.Text, app.Name)) ?? _list.Items[0];
        best.Selected = true;

        var ok = new Button { Text = Loc.T("map_ok"), DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(110, 32) };
        var cancel = new Button { Text = Loc.T("close_cancel"), DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(110, 32) };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 46, Padding = new Padding(0, 10, 0, 0) };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        AcceptButton = ok;
        CancelButton = cancel;
        ok.Click += (_, _) => SelectedId = _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as string : null;
        _list.DoubleClick += (_, _) => { ok.PerformClick(); };

        Controls.Add(_list);
        Controls.Add(buttons);
        Controls.Add(label);
    }
}
