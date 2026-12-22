namespace DSU;

/// <summary>"Указать источник…": GitHub repository or a web page with the version, checked right away.</summary>
public sealed class SourceDialog : Form
{
    protected override void OnLoad(EventArgs e)
    {
        Theme.Apply(this);
        base.OnLoad(e);
    }

    readonly RadioButton _github = new() { AutoSize = true };
    readonly RadioButton _page = new() { AutoSize = true };
    readonly TextBox _url = new() { Width = 520 };
    readonly Label _result = new() { AutoSize = true, MaximumSize = new Size(540, 0) };
    readonly Button _test = new() { AutoSize = true, MinimumSize = new Size(110, 30) };
    readonly InstalledApp _app;

    public CustomSource? Result { get; private set; }
    public bool Removed { get; private set; }

    public SourceDialog(InstalledApp app, CustomSource? current, string? suggestion)
    {
        _app = app;
        Text = Loc.F("src_title", app.Name);
        Font = new Font("Segoe UI", 9.75f);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);

        var p = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true };
        p.Controls.Add(new Label { Text = Loc.F("src_installed", app.Version.Length > 0 ? app.Version : "?"), AutoSize = true, ForeColor = Color.FromArgb(91, 97, 107) });
        if (suggestion != null)
            p.Controls.Add(new Label { Text = CustomSources.Review(app), AutoSize = true, MaximumSize = new Size(520, 0) });
        _github.Text = Loc.T("src_kind_github");
        _page.Text = Loc.T("src_kind_page");
        _github.Margin = new Padding(0, 12, 0, 0);
        (current?.Kind == "github" || suggestion?.StartsWith("https://github.com/") == true ? _github : _page).Checked = true;
        p.Controls.Add(_github);
        p.Controls.Add(_page);
        p.Controls.Add(new Label { Text = Loc.T("src_url"), AutoSize = true, Margin = new Padding(0, 12, 0, 2) });
        _url.Text = current?.Url ?? suggestion ?? "";
        p.Controls.Add(_url);

        _test.Text = Loc.T("src_test");
        _test.Margin = new Padding(0, 10, 0, 0);
        _test.Click += async (_, _) => await Test();
        p.Controls.Add(_test);
        _result.Margin = new Padding(0, 8, 0, 0);
        p.Controls.Add(_result);

        var buttons = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 16, 0, 0) };
        var ok = new Button { Text = Loc.T("opt_save"), AutoSize = true, MinimumSize = new Size(110, 32) };
        var cancel = new Button { Text = Loc.T("close_cancel"), AutoSize = true, MinimumSize = new Size(110, 32), DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) =>
        {
            var url = _url.Text.Trim();
            if (url.Length == 0) return;
            if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) url = "https://" + url;
            Result = new CustomSource { Kind = _github.Checked ? "github" : "page", Url = url };
            DialogResult = DialogResult.OK;
        };
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);
        if (current != null)
        {
            var remove = new Button { Text = Loc.T("src_remove"), AutoSize = true, MinimumSize = new Size(110, 32) };
            remove.Click += (_, _) => { Removed = true; DialogResult = DialogResult.OK; };
            buttons.Controls.Add(remove);
        }
        p.Controls.Add(buttons);
        AcceptButton = ok;
        CancelButton = cancel;
        Controls.Add(p);
    }

    async Task Test()
    {
        var url = _url.Text.Trim();
        if (url.Length == 0) return;
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) url = "https://" + url;
        _test.Enabled = false;
        _result.ForeColor = Color.FromArgb(91, 97, 107);
        _result.Text = "…";
        try
        {
            var (ver, _, all) = await CustomSources.CheckAsync(new CustomSource { Kind = _github.Checked ? "github" : "page", Url = url }, _app.Version, product: _app.Name);
            if (ver == null)
            {
                _result.ForeColor = Color.FromArgb(163, 25, 31);
                _result.Text = CustomSources.Uncertain(all);
            }
            else
            {
                _result.ForeColor = Color.FromArgb(13, 107, 54);
                _result.Text = Loc.F("src_found", ver, _app.Version.Length > 0 ? _app.Version : "?") +
                               (all.Count > 1 ? "\n" + Loc.F("src_others", string.Join(", ", all.Where(v => v != ver).Take(8))) : "");
            }
        }
        catch (Exception ex)
        {
            _result.ForeColor = Color.FromArgb(163, 25, 31);
            _result.Text = Loc.F("src_err", ex.Message);
        }
        finally { _test.Enabled = true; }
    }
}
