namespace DSU;

/// <summary>Double-click on a program: everything DSU knows about it, plus winget's description.</summary>
public sealed class ProgramCard : Form
{
    protected override void OnLoad(EventArgs e)
    {
        Theme.Apply(this);
        base.OnLoad(e);
    }

    readonly TextBox _details = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill,
        BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle,
    };

    public bool UpdateRequested { get; private set; }
    /// <summary>"История обновлений" block shown above the description.</summary>
    string _history = "";

    public ProgramCard(ProgramRow r, Image? icon, string statusText, bool canUpdate, string history = "")
    {
        _history = history;
        Text = r.Name;
        Font = new Font("Segoe UI", 9.75f);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(640, 560);
        MinimumSize = new Size(480, 420);
        Padding = new Padding(16);
        BackColor = Color.FromArgb(243, 244, 246);

        var head = new Panel { Dock = DockStyle.Top, Height = 64 };
        head.Controls.Add(new PictureBox { Image = icon, SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(48, 48), Location = new Point(0, 4) });
        head.Controls.Add(new Label { Text = r.Name, AutoSize = true, Font = new Font("Segoe UI Semibold", 14f), Location = new Point(60, 4) });
        head.Controls.Add(new Label { Text = statusText, AutoSize = true, Location = new Point(62, 36), ForeColor = Color.FromArgb(91, 97, 107) });

        var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(0, 6, 0, 10) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void Row(string key, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            grid.Controls.Add(new Label { Text = Loc.T(key), AutoSize = true, ForeColor = Color.FromArgb(91, 97, 107), Margin = new Padding(0, 3, 14, 3) });
            grid.Controls.Add(new Label { Text = value, AutoSize = true, Margin = new Padding(0, 3, 0, 3), MaximumSize = new Size(440, 0) });
        }
        Row("col_installed", r.Installed);
        Row("col_available", r.Available);
        Row("col_source", r.SourceText ?? Choco.SourceName(r.Item?.Source) ?? (r.Status == RowStatus.Latest ? "winget" : null));
        if (r.Item?.AltSource is { } alt)
            Row("card_alt", Loc.F("card_alt_text", Choco.SourceName(alt)!, r.Item.AltAvailable ?? ""));
        else if (r.Item == null && r.App?.ChocoId is { } cid)
            Row("card_choco", cid);
        Row(r.Item?.Source == Choco.Src ? "card_choco" : "card_id", r.Item?.Id);
        Row("card_note", r.Note);
        Row("col_publisher", r.App?.Publisher);
        Row("col_scope", r.App != null ? Loc.T("scope_" + r.App.Scope) : null);
        Row("card_folder", r.App?.InstallLocation);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 12, 0, 0) };
        Button B(string text, Action click)
        {
            var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(100, 32), Margin = new Padding(8, 0, 0, 0) };
            b.Click += (_, _) => click();
            buttons.Controls.Add(b);
            return b;
        }
        B(Loc.T("card_close"), Close);
        if (r.App?.InstallLocation is { Length: > 0 } dir && Directory.Exists(dir))
            B(Loc.T("menu_open_folder"), () => { try { System.Diagnostics.Process.Start("explorer.exe", $"\"{dir}\""); } catch { } });
        if (r.HasStoreLink) B(Loc.T("btn_store"), () => SelfUpdate.OpenUrl(r.StoreUrl));
        if (r.Website is { } site) B(Loc.T("btn_site"), () => SelfUpdate.OpenUrl(site));
        if (r.DownloadUrl is { } dl) B(Loc.T("btn_nv_download"), () => SelfUpdate.OpenUrl(dl));
        if (canUpdate) B(Loc.T("menu_update"), () => { UpdateRequested = true; Close(); });

        _details.Text = _history + Loc.T("card_loading");
        Controls.Add(_details);
        Controls.Add(buttons);
        Controls.Add(grid);
        Controls.Add(head);

        Shown += async (_, _) => await LoadDetails(r);
    }

    /// <summary>Description, homepage, license… from "winget show" (only for programs winget knows).</summary>
    async Task LoadDetails(ProgramRow r)
    {
        string? id = r.Item?.Id;
        if (r.StorePage || r.App?.IsWingetSource == true || (r.Item == null && r.App?.SupportEnded == true))
        {
            _details.Text = _history + (r.Status == RowStatus.WebUpdate ? Loc.T("store_availability") : "");
            return;
        }
        if (r.SourceText == AppState.NvidiaSource)
        {
            _details.Text = _history + Loc.T("nv_details");
            return;
        }
        try
        {
            // Chocolatey packages: "choco info"
            var chocoId = r.Item?.Source == Choco.Src ? r.Item.Id : r.Item == null ? r.App?.ChocoId : null;
            if (chocoId != null && Choco.FindExe() != null)
            {
                var info = await Choco.InfoAsync(chocoId);
                if (!IsDisposed) _details.Text = _history + (info.Length > 0 ? info : Loc.T("card_no_details"));
                return;
            }
            if (id == null && r.Status == RowStatus.Latest && r.SourceText == null && r.App != null)
                id = (await Winget.ListOneAsync(null, Classifier.SearchName(r.Name)))
                    .FirstOrDefault(x => Scanner.SameApp(x.Name, r.Name) && x.Source.Length > 0)?.Id;
            if (id == null)
            {
                _details.Text = _history + Loc.T("card_no_details");
                return;
            }
            var text = await Winget.ShowAsync(id);
            if (!IsDisposed) _details.Text = _history + (text.Length > 0 ? text : Loc.T("card_no_details"));
        }
        catch
        {
            if (!IsDisposed) _details.Text = _history + Loc.T("card_no_details");
        }
    }
}
