using System.Diagnostics;

namespace DSU;

public sealed class MainForm : Form
{
    enum View { Updates, All, Unknown, Ignored, Log, Settings }

    static readonly Color Bg = Color.FromArgb(243, 244, 246);
    static readonly Color NavBg = Color.FromArgb(236, 238, 242);
    static readonly Color NavSel = Color.FromArgb(226, 232, 243);
    static readonly Color Accent = Color.FromArgb(15, 98, 201);
    static readonly Color Muted = Color.FromArgb(91, 97, 107);
    static readonly Color Orange = Color.FromArgb(138, 75, 6);
    static readonly Color Red = Color.FromArgb(163, 25, 31);
    static readonly Color Green = Color.FromArgb(13, 107, 54);
    static readonly Color Gray = Color.FromArgb(107, 111, 120);

    readonly AppState _state;
    readonly TrayContext _tray;
    View _view = View.Updates;
    bool _allowClose;

    readonly Panel _nav = new();
    readonly Dictionary<View, Button> _navButtons = new();
    readonly Label _navFooter = new();
    readonly Label _title = new();
    readonly Label _sub = new();
    readonly Button _btnCheck = new();
    readonly Button _btnUpdateAll = new();
    readonly Button _btnLang = new();
    readonly TextBox _search = new();
    readonly Panel _toolbar = new();
    readonly Panel _banner = new();
    readonly Label _bannerText = new();
    readonly Button _bannerButton = new();
    readonly BufferedListView _list = new();
    readonly ContextMenuStrip _menu = new();
    readonly Panel _progress = new();
    readonly PictureBox _progIcon = new();
    readonly Label _progText = new();
    readonly ProgressBar _progBar = new();
    readonly Button _progLogButton = new();
    System.Windows.Forms.Timer? _resultTimer;
    bool _showingResult;
    readonly Dictionary<string, Bitmap> _tiles = new();
    static string? _wingetStatus;
    Label? _wgLabel;
    ImageList? _images;
    int _imagesVersion = -1;
    Panel _settings = new();

    public MainForm(AppState state, TrayContext tray, Icon icon)
    {
        _state = state;
        _tray = tray;
        Icon = icon;
        Font = new Font("Segoe UI", 9.75f);
        BackColor = Bg;
        Size = new Size(1120, 740);
        MinimumSize = new Size(900, 560);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;

        BuildNav();
        var main = BuildMain();
        Controls.Add(main);
        Controls.Add(_nav);

        RestoreWindow();
        ApplyTexts();
        ShowView(View.Updates);
        _state.ProgressChanged += UpdateProgress;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _state.ProgressChanged -= UpdateProgress;
        base.OnFormClosed(e);
    }

    public void AllowClose() => _allowClose = true;

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // ✕: ask (or do the remembered choice) — exit or go to the tray.
        if (!_allowClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            // ✕ = exit (with a question unless "don't ask" was chosen). Tray is the _ button.
            var action = _state.Settings.CloseAction == "exit" ? "exit" : AskCloseAction();
            if (action == "exit")
            {
                SaveWindow();
                BeginInvoke(new Action(_tray.ExitApp));
            }
            return;
        }
        base.OnFormClosing(e);
    }

    FormWindowState _lastState = FormWindowState.Normal;

    // _ : minimize straight to the tray, remembering whether the window was maximized.
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized)
        {
            if (Visible)
            {
                SaveWindow();
                Hide();
                WindowState = _lastState; // shown again exactly as it was
            }
        }
        else
        {
            _lastState = WindowState;
        }
    }

    /// <summary>Saves size, position and maximized state for the next start.</summary>
    public void SaveWindow()
    {
        var s = _state.Settings;
        _columnsDirty = false;
        var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        s.WindowBounds = new[] { b.X, b.Y, b.Width, b.Height };
        s.WindowMaximized = WindowState == FormWindowState.Maximized ||
                            (WindowState == FormWindowState.Minimized && _lastState == FormWindowState.Maximized);
        s.Save();
    }

    void RestoreWindow()
    {
        var s = _state.Settings;
        if (s.WindowBounds is { Length: 4 } w)
        {
            var r = new Rectangle(w[0], w[1], w[2], w[3]);
            // only if it's still on one of the screens
            if (Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(r)) && r.Width >= MinimumSize.Width && r.Height >= MinimumSize.Height)
            {
                StartPosition = FormStartPosition.Manual;
                Bounds = r;
            }
        }
        if (s.WindowMaximized)
        {
            WindowState = FormWindowState.Maximized;
            _lastState = FormWindowState.Maximized;
        }
    }

    string AskCloseAction()
    {
        var exit = new TaskDialogButton(Loc.T("close_exit"));
        var cancel = new TaskDialogButton(Loc.T("close_cancel"));
        var remember = new TaskDialogVerificationCheckBox(Loc.T("close_remember"));
        var page = new TaskDialogPage
        {
            Caption = Loc.T("app_title"),
            Heading = Loc.T("close_heading"),
            Text = Loc.T("close_text"),
            Buttons = { exit, cancel },
            DefaultButton = exit,
            Verification = remember,
            Icon = TaskDialogIcon.Information,
        };
        var r = TaskDialog.ShowDialog(this, page);
        string action = r == exit ? "exit" : "cancel";
        if (action != "cancel" && remember.Checked)
        {
            _state.Settings.CloseAction = action;
            _state.Settings.Save();
            BuildSettings();
        }
        return action;
    }

    // ---- layout ---------------------------------------------------------------------------

    void BuildNav()
    {
        _nav.Dock = DockStyle.Left;
        _nav.Width = 220;
        _nav.BackColor = NavBg;
        _nav.Padding = new Padding(10, 14, 10, 12);

        var logo = new Label
        {
            Text = "DIMEX Software Updater",
            Font = new Font("Segoe UI Semibold", 10.5f),
            Dock = DockStyle.Top,
            Height = 40,
            Padding = new Padding(6, 0, 0, 0),
            TextAlign = ContentAlignment.MiddleLeft,
        };

        _navFooter.Dock = DockStyle.Bottom;
        _navFooter.Height = 44;
        _navFooter.ForeColor = Muted;
        _navFooter.Font = new Font("Segoe UI", 8.75f);
        _navFooter.Padding = new Padding(6, 0, 0, 0);

        var views = new[] { View.Updates, View.All, View.Unknown, View.Ignored, View.Log };
        // Docked Top controls stack in reverse order of adding.
        var settingsBtn = MakeNavButton(View.Settings);
        settingsBtn.Dock = DockStyle.Bottom;
        _nav.Controls.Add(settingsBtn);
        _nav.Controls.Add(_navFooter);
        foreach (var v in Enumerable.Reverse(views))
            _nav.Controls.Add(MakeNavButton(v));
        _nav.Controls.Add(logo);
    }

    Button MakeNavButton(View v)
    {
        var b = new Button
        {
            Dock = DockStyle.Top,
            Height = 38,
            FlatStyle = FlatStyle.Flat,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(8, 0, 0, 0),
            BackColor = NavBg,
            Cursor = Cursors.Hand,
            Tag = v,
        };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(228, 231, 237);
        b.Click += (_, _) => ShowView(v);
        _navButtons[v] = b;
        return b;
    }

    Control BuildMain()
    {
        var main = new Panel { Dock = DockStyle.Fill, Padding = new Padding(24, 18, 24, 18), BackColor = Bg };

        // header
        var header = new Panel { Dock = DockStyle.Top, Height = 64 };
        _title.Font = new Font("Segoe UI Semibold", 17f);
        _title.AutoSize = true;
        _title.Location = new Point(0, 0);
        _sub.AutoSize = true;
        _sub.ForeColor = Muted;
        _sub.Location = new Point(2, 38);
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            WrapContents = false,
            Padding = new Padding(0, 6, 0, 0),
        };
        StyleButton(_btnUpdateAll, primary: true);
        StyleButton(_btnCheck, primary: false);
        StyleButton(_btnLang, primary: false);
        _btnLang.Width = 48;
        _btnUpdateAll.Click += async (_, _) => await UpdateItems(_state.Actionable.ToList());
        _btnCheck.Click += async (_, _) => await _tray.RunCheck();
        _btnLang.Click += (_, _) => SetLanguage(Loc.Lang == "ru" ? "ro" : "ru");
        buttons.Controls.Add(_btnUpdateAll);
        buttons.Controls.Add(_btnCheck);
        buttons.Controls.Add(_btnLang);
        header.Controls.Add(buttons);
        header.Controls.Add(_title);
        header.Controls.Add(_sub);

        // search
        _toolbar.Dock = DockStyle.Top;
        _toolbar.Height = 40;
        _search.Width = 320;
        _search.Location = new Point(0, 6);
        _search.TextChanged += (_, _) => RefreshList();
        _toolbar.Controls.Add(_search);

        // banner: progress / errors / new DSU version
        _banner.Dock = DockStyle.Top;
        _banner.Height = 40;
        _banner.Padding = new Padding(12, 0, 8, 0);
        _banner.Visible = false;
        _bannerText.Dock = DockStyle.Fill;
        _bannerText.TextAlign = ContentAlignment.MiddleLeft;
        StyleButton(_bannerButton, primary: true);
        _bannerButton.Dock = DockStyle.Right;
        _bannerButton.Click += async (_, _) => await ApplySelfUpdate();
        _banner.Controls.Add(_bannerText);
        _banner.Controls.Add(_bannerButton);

        // list
        _list.Dock = DockStyle.Fill;
        _list.View = System.Windows.Forms.View.Details;
        _list.FullRowSelect = true;
        _list.MultiSelect = true;
        _list.HideSelection = false;
        _list.BorderStyle = BorderStyle.FixedSingle;
        _list.ContextMenuStrip = _menu;
        _list.DoubleClick += async (_, _) => { if (_view == View.Updates) await UpdateItems(SelectedItems()); };
        _list.ColumnWidthChanged += OnColumnWidthChanged;
        _list.ColumnClick += (_, e) => { if (e.Column != _btnColumn) SortBy(e.Column); };
        // "Обновить" button inside each row (last column), drawn by us.
        _list.OwnerDraw = true;
        _list.DrawColumnHeader += (_, e) => e.DrawDefault = true;
        _list.DrawItem += (_, _) => { };
        _list.DrawSubItem += DrawSubItem;
        _list.MouseClick += async (_, e) =>
        {
            if (_btnColumn < 0 || e.Button != MouseButtons.Left) return;
            var hit = _list.HitTest(e.Location);
            if (hit.Item?.Tag is UpdateItem it && hit.SubItem != null &&
                hit.Item.SubItems.IndexOf(hit.SubItem) == _btnColumn && CanUpdate(it))
                await UpdateItems(new List<UpdateItem> { it });
        };
        _menu.Opening += (_, e) => BuildContextMenu(e);

        _settings.Dock = DockStyle.Fill;
        _settings.Visible = false;

        var spacer = new Panel { Dock = DockStyle.Top, Height = 8 };

        // bottom progress bar (like UniGetUI): current program, phase, percent
        _progress.Dock = DockStyle.Bottom;
        _progress.Height = 56;
        _progress.BackColor = Color.White;
        _progress.Padding = new Padding(12, 9, 14, 9);
        _progress.Visible = false;
        _progIcon.Dock = DockStyle.Left;
        _progIcon.Width = 38;
        _progIcon.SizeMode = PictureBoxSizeMode.Zoom;
        _progIcon.Padding = new Padding(0, 2, 10, 2);
        var progRight = new Panel { Dock = DockStyle.Fill };
        _progText.Dock = DockStyle.Top;
        _progText.Height = 22;
        _progText.AutoEllipsis = true;
        _progBar.Dock = DockStyle.Top;
        _progBar.Height = 10;
        _progBar.Style = ProgressBarStyle.Continuous;
        progRight.Controls.Add(_progBar);
        progRight.Controls.Add(_progText);
        _progress.Controls.Add(progRight);
        StyleButton(_progLogButton, primary: false);
        _progLogButton.Dock = DockStyle.Right;
        _progLogButton.Visible = false;
        _progLogButton.Click += (_, _) => { HideResult(); ShowView(View.Log); };
        _progress.Controls.Add(_progLogButton);
        _progress.Controls.Add(_progIcon);
        var progGap = new Panel { Dock = DockStyle.Bottom, Height = 10 };

        // Dock: last added is placed first.
        main.Controls.Add(_list);
        main.Controls.Add(_settings);
        main.Controls.Add(progGap);
        main.Controls.Add(_progress);
        main.Controls.Add(spacer);
        main.Controls.Add(_banner);
        main.Controls.Add(_toolbar);
        main.Controls.Add(header);
        return main;
    }

    static void StyleButton(Button b, bool primary)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.AutoSize = true;
        b.MinimumSize = new Size(0, 34);
        b.Padding = new Padding(10, 0, 10, 0);
        b.Margin = new Padding(8, 0, 0, 0);
        b.Cursor = Cursors.Hand;
        if (primary)
        {
            b.BackColor = Accent;
            b.ForeColor = Color.White;
            b.FlatAppearance.BorderSize = 0;
            b.Font = new Font("Segoe UI Semibold", 9.75f);
        }
        else
        {
            b.BackColor = Color.White;
            b.FlatAppearance.BorderColor = Color.FromArgb(201, 205, 212);
        }
    }

    // ---- texts & views --------------------------------------------------------------------

    void ApplyTexts()
    {
        Text = Loc.T("app_title");
        _btnCheck.Text = Loc.T("btn_check");
        _btnUpdateAll.Text = Loc.T("btn_update_all");
        _btnLang.Text = Loc.Lang == "ru" ? "RO" : "RU";
        _search.PlaceholderText = Loc.T("search");
        _bannerButton.Text = Loc.T("btn_self_update");
        BuildSettings();
        RefreshAll();
    }

    void SetLanguage(string lang)
    {
        Loc.Lang = lang;
        _state.Settings.Language = lang;
        _state.Settings.Save();
        ApplyTexts();
        ShowView(_view);
        _tray.LanguageChanged();
    }

    void ShowView(View v)
    {
        if (_columnsDirty) { _columnsDirty = false; _state.Settings.Save(); }
        _view = v;
        foreach (var (k, b) in _navButtons)
        {
            b.BackColor = k == v ? NavSel : NavBg;
            b.Font = new Font(k == v ? "Segoe UI Semibold" : "Segoe UI", 9.75f);
        }
        bool settings = v == View.Settings;
        if (settings && _wgLabel != null && _wingetStatus != null) _wgLabel.Text = _wingetStatus;
        _settings.Visible = settings;
        _list.Visible = !settings;
        _toolbar.Visible = !settings && v != View.Log;
        _btnUpdateAll.Visible = v == View.Updates;

        _list.BeginUpdate();
        _list.Items.Clear();
        _applyingCols = true;
        _list.Columns.Clear();
        _list.ListViewItemSorter = null;
        _sortColumn = -1;
        switch (v)
        {
            case View.Updates:
            case View.Ignored:
                AddCols(("col_name", 330), ("col_installed", 115), ("col_available", 115), ("col_source", 80), ("col_status", 260));
                if (v == View.Updates) AddCols(("col_action", 112));
                break;
            case View.All:
            case View.Unknown:
                AddCols(("col_name", 380), ("col_installed", 140), ("col_scope", 150), ("col_publisher", 300));
                break;
            case View.Log:
                AddCols(("col_name", 230), ("col_time", 130), ("col_method", 80), ("col_what", 460), ("col_result", 100));
                break;
        }
        _btnColumn = v == View.Updates ? 5 : -1;
        // the user's own widths for this view, if he changed them before
        if (_state.Settings.ColumnWidths.TryGetValue(v.ToString(), out var widths) && widths.Length == _list.Columns.Count)
            for (int i = 0; i < widths.Length; i++)
                _list.Columns[i].Width = LogicalToDeviceUnits(Math.Max(30, widths[i]));
        _applyingCols = false;
        _list.EndUpdate();
        RefreshAll();
    }

    bool _applyingCols;

    /// <summary>Remembers widths when the user drags a column border (saved with the window).</summary>
    void OnColumnWidthChanged(object? sender, ColumnWidthChangedEventArgs e)
    {
        if (_applyingCols || _view == View.Settings || _list.Columns.Count == 0) return;
        float k = DeviceDpi / 96f;
        _state.Settings.ColumnWidths[_view.ToString()] =
            _list.Columns.Cast<ColumnHeader>().Select(c => (int)Math.Round(c.Width / k)).ToArray();
        _columnsDirty = true;
    }

    bool _columnsDirty;

    void AddCols(params (string key, int width)[] cols)
    {
        foreach (var (key, w) in cols) _list.Columns.Add(Loc.T(key), LogicalToDeviceUnits(w));
    }

    public void RefreshAll()
    {
        if (IsDisposed) return;
        int upd = _state.Items.Count(i => !i.Ignored && i.State != UpdState.SelfUpdating);
        int unk = _state.Unknown.Count();
        var hiddenApps = _state.Apps.Where(a => !a.Recognized && _state.IsAppIgnored(a)).ToList();
        int ign = _state.Items.Count(i => i.Ignored) + hiddenApps.Count;
        SetNav(View.Updates, "nav_updates", upd);
        SetNav(View.All, "nav_all", _state.Apps.Count);
        SetNav(View.Unknown, "nav_unknown", unk);
        SetNav(View.Ignored, "nav_ignored", ign);
        SetNav(View.Log, "nav_log", null);
        SetNav(View.Settings, "nav_settings", null);

        _navFooter.Text = _state.NextCheck is { } n ? Loc.F("next_check", n.ToString(n.Date == DateTime.Today ? "HH:mm" : "dd.MM HH:mm")) : "";

        _title.Text = _view switch
        {
            View.Updates => upd > 0 ? Loc.F("hdr_updates_n", upd) : Loc.T("hdr_no_updates"),
            View.All => Loc.F("hdr_all", _state.Apps.Count),
            View.Unknown => Loc.F("hdr_unknown", unk),
            View.Ignored => Loc.F("hdr_ignored", ign),
            View.Log => Loc.T("hdr_log"),
            _ => Loc.T("hdr_settings"),
        };
        _sub.Text = _view switch
        {
            View.Unknown => Loc.T("sub_unknown"),
            View.Ignored => Loc.T("sub_ignored"),
            View.Log => Loc.T("sub_log"),
            View.Settings => Loc.F("set_version", SelfUpdate.DisplayVersion),
            _ => _state.Checking ? Loc.T("sub_checking")
                : _state.Settings.LastCheck is { } t ? Loc.F("sub_checked", t.ToString("dd.MM.yyyy HH:mm"), _state.Apps.Count)
                : Loc.T("sub_never"),
        };

        bool busy = _state.Checking || _state.JobRunning;
        _btnCheck.Enabled = !busy;
        _btnUpdateAll.Enabled = !busy && _state.Actionable.Any();

        RefreshBanner();
        RefreshList();
        UpdateProgress();
    }

    /// <summary>After an update batch: green/red line at the bottom with a "Журнал" button, for 15 seconds.</summary>
    public void ShowJobResult(List<UpdateItem> done, List<UpdateItem> failed, string text)
    {
        if (IsDisposed) return;
        _showingResult = true;
        _progress.Visible = true;
        _progBar.Visible = false;
        _progLogButton.Text = Loc.T("btn_log");
        _progLogButton.Visible = true;
        _progText.Text = (failed.Count > 0 ? "✗  " : "✓  ") + text;
        _progText.ForeColor = failed.Count > 0 ? Red : Green;
        _progText.Height = LogicalToDeviceUnits(32);
        _progText.TextAlign = ContentAlignment.MiddleLeft;
        var single = done.Count + failed.Count == 1 ? done.Concat(failed).First() : null;
        Image? img = Icon?.ToBitmap();
        if (single != null)
        {
            if (single.IconKey != null && _state.IconsByKey.TryGetValue(single.IconKey, out var b)) img = b;
            else
            {
                if (!_tiles.TryGetValue(single.Name, out var t)) _tiles[single.Name] = t = Icons.Tile(single.Name);
                img = t;
            }
        }
        _progIcon.Image = img;
        _resultTimer?.Dispose();
        _resultTimer = new System.Windows.Forms.Timer { Interval = 15000 };
        _resultTimer.Tick += (_, _) => HideResult();
        _resultTimer.Start();
    }

    void HideResult()
    {
        _resultTimer?.Dispose();
        _resultTimer = null;
        if (!_showingResult) return;
        _showingResult = false;
        _progBar.Visible = true;
        _progLogButton.Visible = false;
        _progText.ForeColor = ForeColor;
        _progText.Height = LogicalToDeviceUnits(22);
        UpdateProgress();
    }

    void UpdateProgress()
    {
        if (IsDisposed || _selfUpdating) return;
        bool on = _state.JobRunning;
        if (on && _showingResult) HideResult();
        if (_showingResult) return;
        _progress.Visible = on;
        if (!on)
        {
            _progBar.Style = ProgressBarStyle.Continuous; // stops the marquee animation
            _progBar.Value = 0;
            return;
        }
        var cur = _state.Current;
        int idx = Math.Clamp(_state.JobDone + 1, 1, Math.Max(1, _state.JobTotal));
        string phase = cur == null ? Loc.T("ph_queued") : _state.CurrentPhase switch
        {
            "wait" => Loc.T("st_Waiting"),
            "download" => Loc.T("ph_download") + (_state.CurrentPercent >= 0 ? $" {_state.CurrentPercent}%" : "…"),
            "install" => Loc.T("ph_install"),
            _ => Loc.T("st_Running"),
        };
        _progText.Text = cur == null
            ? $"{Loc.F("job_running", idx, _state.JobTotal)} · {phase}"
            : $"{Loc.F("job_running", idx, _state.JobTotal)} · {cur.Name} — {phase}";

        if (_state.CurrentPhase == "download" && _state.CurrentPercent >= 0)
        {
            _progBar.Style = ProgressBarStyle.Continuous;
            _progBar.Value = _state.CurrentPercent;
        }
        else if (_progBar.Style != ProgressBarStyle.Marquee)
        {
            _progBar.Style = ProgressBarStyle.Marquee;
            _progBar.MarqueeAnimationSpeed = 30;
        }

        Image? img = null;
        if (cur != null)
        {
            if (cur.IconKey != null && _state.IconsByKey.TryGetValue(cur.IconKey, out var b)) img = b;
            else
            {
                if (!_tiles.TryGetValue(cur.Name, out var t)) _tiles[cur.Name] = t = Icons.Tile(cur.Name);
                img = t;
            }
        }
        if (!ReferenceEquals(_progIcon.Image, img)) _progIcon.Image = img;
    }

    void SetNav(View v, string key, int? count)
    {
        var b = _navButtons[v];
        b.Text = count is int c && c > 0 ? $"{Loc.T(key)}   {c}" : Loc.T(key);
    }

    void RefreshBanner()
    {
        string? text = null;
        Color back = Color.FromArgb(232, 240, 252), fore = Color.FromArgb(14, 60, 120);
        bool button = false;
        if (_state.LastError != null)
        {
            text = _state.LastError;
            back = Color.FromArgb(253, 232, 232); fore = Red;
        }
        else if (_state.NewDsu != null)
        {
            text = Loc.F("self_new", _state.NewDsu.Tag);
            button = true;
        }
        _banner.Visible = text != null && _view != View.Settings;
        _bannerText.Text = text ?? "";
        _banner.BackColor = back;
        _bannerText.ForeColor = fore;
        _bannerButton.Visible = button;
    }

    void RefreshList()
    {
        if (_view == View.Settings) return;
        var q = _search.Text.Trim();
        bool Match(string name) => q.Length == 0 || name.Contains(q, StringComparison.CurrentCultureIgnoreCase);

        EnsureImages();
        var rows = new List<ListViewItem>();
        switch (_view)
        {
            case View.Updates:
            case View.Ignored:
                foreach (var it in _state.Items.Where(i => i.Ignored == (_view == View.Ignored) && Match(i.Name)))
                {
                    var status = it.State == UpdState.Available ? "" : Loc.T("st_" + it.State);
                    if (it.Note.Length > 0 && it.State != UpdState.Waiting) status = it.State == UpdState.Failed ? it.Note : $"{status} — {it.Note}";
                    if (it.State == UpdState.SelfUpdating) status = Loc.T("x_self_skip");
                    var row = new ListViewItem(new[] { it.Name, it.Current, it.Available, it.Source, status, "" }) { Tag = it, ImageKey = ImageFor(it.IconKey, it.Name) };
                    row.ForeColor = it.State switch
                    {
                        UpdState.Waiting or UpdState.Queued => Orange,
                        UpdState.Running => Accent,
                        UpdState.Failed => Red,
                        UpdState.Done => Green,
                        UpdState.SelfUpdating => Gray,
                        _ => ForeColor,
                    };
                    rows.Add(row);
                }
                if (_view == View.Ignored)
                    foreach (var a in _state.Apps.Where(a => !a.Recognized && _state.IsAppIgnored(a) && Match(a.Name)))
                        rows.Add(new ListViewItem(new[] { a.Name, a.Version, "", Loc.T("scope_" + a.Scope), Loc.T("x_hidden") })
                            { Tag = a, ImageKey = ImageFor(a.Key, a.Name), ForeColor = Gray });
                break;
            case View.All:
            case View.Unknown:
                foreach (var a in (_view == View.All ? _state.Apps : _state.Unknown).Where(a => Match(a.Name)))
                    rows.Add(new ListViewItem(new[] { a.Name, a.Version, Loc.T("scope_" + a.Scope), a.Publisher }) { Tag = a, ImageKey = ImageFor(a.Key, a.Name) });
                break;
            case View.Log:
                foreach (var j in Journal.Load())
                {
                    var row = new ListViewItem(new[]
                    {
                        j.Name, j.Time.ToString("dd.MM.yyyy HH:mm"), j.Method,
                        j.What.Length > 0 ? Loc.F(j.What, j.Arg) : "",
                        Loc.T(j.Ok ? "res_ok" : "res_fail"),
                    }) { Tag = j, ForeColor = j.Ok ? ForeColor : Red, ImageKey = ImageFor(KeyByName(j.Name), j.Name) };
                    rows.Add(row);
                }
                break;
        }

        // keep selection by key
        var selected = SelectedKeys();
        _list.BeginUpdate();
        _list.Items.Clear();
        _list.Items.AddRange(rows.ToArray());
        foreach (ListViewItem r in _list.Items)
            if (selected.Contains(KeyOf(r.Tag))) r.Selected = true;
        _list.EndUpdate();
    }

    /// <summary>Rebuilds the icon list only after a new check brought new icons.</summary>
    void EnsureImages()
    {
        if (_images != null && _imagesVersion == _state.IconsVersion) return;
        int px = LogicalToDeviceUnits(20);
        var il = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(px, px) };
        foreach (var (k, b) in _state.IconsByKey) il.Images.Add(k, b);
        // Create the native image list right away: it copies the pictures now,
        // so later Dispose of a source bitmap can't break it.
        _ = il.Handle;
        var old = _images;
        _images = il;
        _imagesVersion = _state.IconsVersion;
        _list.SmallImageList = il;
        old?.Dispose();
    }

    string ImageFor(string? key, string name)
    {
        if (key != null && _images!.Images.ContainsKey(key)) return key;
        var t = "tile:" + name;
        if (!_images!.Images.ContainsKey(t))
        {
            if (!_tiles.TryGetValue(name, out var tile)) _tiles[name] = tile = Icons.Tile(name);
            _images.Images.Add(t, tile); // tile stays alive in _tiles
        }
        return t;
    }

    string? KeyByName(string name) =>
        _state.Apps.FirstOrDefault(a => _state.IconsByKey.ContainsKey(a.Key) && Scanner.SameApp(a.Name, name))?.Key;

    static string KeyOf(object? tag) => tag switch
    {
        UpdateItem u => u.Id,
        InstalledApp a => a.Name + "|" + a.Version,
        _ => "",
    };

    HashSet<string> SelectedKeys() =>
        _list.SelectedItems.Cast<ListViewItem>().Select(r => KeyOf(r.Tag)).ToHashSet();

    List<UpdateItem> SelectedItems() =>
        _list.SelectedItems.Cast<ListViewItem>().Select(r => r.Tag).OfType<UpdateItem>().ToList();

    // ---- row button ----------------------------------------------------------------------

    int _btnColumn = -1;

    bool CanUpdate(UpdateItem it) =>
        !it.Ignored && it.State is UpdState.Available or UpdState.Failed && !_state.JobRunning && !_state.Checking;

    void DrawSubItem(object? sender, DrawListViewSubItemEventArgs e)
    {
        if (e.ColumnIndex != _btnColumn || e.Item?.Tag is not UpdateItem it)
        {
            e.DrawDefault = true;
            return;
        }
        var g = e.Graphics;
        using (var bg = new SolidBrush(e.Item.Selected && _list.Focused ? SystemColors.Highlight : _list.BackColor))
            g.FillRectangle(bg, e.Bounds);
        if (!CanUpdate(it)) return;

        int h = Math.Min(e.Bounds.Height - 4, LogicalToDeviceUnits(24));
        var r = new Rectangle(e.Bounds.X + 6, e.Bounds.Y + (e.Bounds.Height - h) / 2, e.Bounds.Width - 14, h);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var path = RoundRect(r, LogicalToDeviceUnits(4)))
        using (var fill = new SolidBrush(Color.White))
        using (var pen = new Pen(Color.FromArgb(201, 205, 212)))
        {
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }
        TextRenderer.DrawText(g, Loc.T("menu_update"), _list.Font, r, Color.FromArgb(27, 29, 33),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    static System.Drawing.Drawing2D.GraphicsPath RoundRect(Rectangle r, int rad)
    {
        var p = new System.Drawing.Drawing2D.GraphicsPath();
        int d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // ---- sorting --------------------------------------------------------------------------

    int _sortColumn = -1;
    bool _sortDesc;

    void SortBy(int col)
    {
        _sortDesc = col == _sortColumn && !_sortDesc;
        _sortColumn = col;
        _list.ListViewItemSorter = new RowComparer(col, _sortDesc);
        _list.Sort();
    }

    sealed class RowComparer(int col, bool desc) : System.Collections.IComparer
    {
        public int Compare(object? x, object? y)
        {
            var a = (x as ListViewItem)?.SubItems[col].Text ?? "";
            var b = (y as ListViewItem)?.SubItems[col].Text ?? "";
            int r = string.Compare(a, b, StringComparison.CurrentCultureIgnoreCase);
            return desc ? -r : r;
        }
    }

    // ---- actions --------------------------------------------------------------------------

    async Task UpdateItems(List<UpdateItem> items)
    {
        items = items.Where(i => !i.Ignored && i.State is UpdState.Available or UpdState.Failed).ToList();
        if (items.Count == 0) return;
        await _state.StartUpdatesAsync(items, AskClose);
    }

    bool? AskClose(List<string> apps)
    {
        var r = MessageBox.Show(this, Loc.F("ask_close", string.Join("\n", apps.Select(a => "• " + a))),
            Loc.T("ask_close_title"), MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        return r switch { DialogResult.Yes => true, DialogResult.No => false, _ => null };
    }

    void BuildContextMenu(System.ComponentModel.CancelEventArgs e)
    {
        _menu.Items.Clear();
        var sel = _list.SelectedItems.Cast<ListViewItem>().ToList();
        if (sel.Count == 0) { e.Cancel = true; return; }

        if (sel[0].Tag is UpdateItem first)
        {
            var items = SelectedItems();
            bool busy = _state.JobRunning || _state.Checking;
            if (!first.Ignored && first.State != UpdState.SelfUpdating)
                _menu.Items.Add(Loc.T("menu_update"), null, async (_, _) => await UpdateItems(items)).Enabled = !busy;
            _menu.Items.Add(Loc.T(first.Ignored ? "menu_unignore" : "menu_ignore"), null,
                (_, _) => { foreach (var i in items) _state.SetIgnored(i, !first.Ignored); });
            bool self = first.State == UpdState.SelfUpdating;
            _menu.Items.Add(Loc.T(self ? "menu_self_off" : "menu_self_on"), null,
                (_, _) => { foreach (var i in items) _state.SetSelfUpdating(i, !self); });
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(Loc.T("menu_copy_id"), null, (_, _) => Clipboard.SetText(string.Join("\n", items.Select(i => i.Id))));
        }
        else if (sel[0].Tag is InstalledApp app)
        {
            var apps = sel.Select(r => r.Tag).OfType<InstalledApp>().ToList();
            if (_view == View.Unknown)
                _menu.Items.Add(Loc.T("menu_hide"), null, (_, _) => _state.SetAppIgnored(apps, true));
            else if (_view == View.Ignored)
                _menu.Items.Add(Loc.T("menu_unignore"), null, (_, _) => _state.SetAppIgnored(apps, false));
            if (!string.IsNullOrEmpty(app.InstallLocation) && Directory.Exists(app.InstallLocation))
                _menu.Items.Add(Loc.T("menu_open_folder"), null, (_, _) =>
                {
                    try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{app.InstallLocation}\"")); } catch { }
                });
            if (_menu.Items.Count == 0) e.Cancel = true;
        }
        else e.Cancel = true;
    }

    bool _selfUpdating;

    async Task ApplySelfUpdate()
    {
        if (_state.NewDsu == null || _selfUpdating) return;
        var rel = _state.NewDsu;
        _selfUpdating = true;
        _bannerButton.Enabled = false;
        // The bottom panel shows the DSU download, then "restarting".
        _progress.Visible = true;
        _progIcon.Image = Icon?.ToBitmap();
        void Show(int pct)
        {
            if (pct >= 0)
            {
                _progText.Text = Loc.F("self_downloading", rel.Tag, pct);
                _progBar.Style = ProgressBarStyle.Continuous;
                _progBar.Value = Math.Clamp(pct, 0, 100);
            }
            else
            {
                _progText.Text = Loc.F("self_restarting", rel.Tag);
                _progBar.Style = ProgressBarStyle.Marquee;
                _progBar.MarqueeAnimationSpeed = 30;
            }
        }
        Show(0);
        try
        {
            if (await SelfUpdate.ApplyAsync(rel, new Progress<int>(Show)))
            {
                await Task.Delay(1200); // let the user read "restarting"
                _tray.ExitApp();
                return;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.F("self_fail", ex.Message), Loc.T("app_title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        _selfUpdating = false;
        _bannerButton.Enabled = true;
        UpdateProgress();
    }

    // ---- settings -------------------------------------------------------------------------

    void BuildSettings()
    {
        var parent = _settings.Parent;
        bool visible = _settings.Visible;
        var s = _state.Settings;

        var p = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(4, 8, 4, 8),
            Visible = visible,
        };

        Label? srcNote = null;
        Label Caption(string key) => new() { Text = Loc.T(key), AutoSize = true, Margin = new Padding(0, 14, 0, 4), Font = new Font("Segoe UI Semibold", 9.75f) };

        // language
        p.Controls.Add(Caption("set_lang"));
        var lang = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
        lang.Items.AddRange(new object[] { "Русский", "Română" });
        lang.SelectedIndex = Loc.Lang == "ro" ? 1 : 0;
        lang.SelectedIndexChanged += (_, _) =>
        {
            var l = lang.SelectedIndex == 1 ? "ro" : "ru";
            if (l != Loc.Lang) BeginInvoke(new Action(() => SetLanguage(l)));
        };
        p.Controls.Add(lang);

        // ✕ behaviour
        p.Controls.Add(Caption("set_close"));
        var close = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
        var closeKeys = new[] { "ask", "exit" };
        close.Items.AddRange(new object[] { Loc.T("set_close_ask"), Loc.T("set_close_exit") });
        close.SelectedIndex = Math.Max(0, Array.IndexOf(closeKeys, s.CloseAction));
        close.SelectedIndexChanged += (_, _) => { s.CloseAction = closeKeys[close.SelectedIndex]; s.Save(); };
        p.Controls.Add(close);

        // interval
        p.Controls.Add(Caption("set_interval"));
        var interval = new NumericUpDown { Minimum = 1, Maximum = 168, Value = Math.Clamp(s.CheckIntervalHours, 1, 168), Width = 80 };
        interval.ValueChanged += (_, _) => { s.CheckIntervalHours = (int)interval.Value; s.Save(); _tray.Reschedule(); };
        p.Controls.Add(interval);

        CheckBox Check(string key, bool value, Action<bool> set)
        {
            var c = new CheckBox { Text = Loc.T(key), Checked = value, AutoSize = true, Margin = new Padding(0, 12, 0, 0) };
            c.CheckedChanged += (_, _) => { set(c.Checked); s.Save(); };
            return c;
        }
        p.Controls.Add(Check("set_autostart", s.AutoStart, v => { s.AutoStart = v; Settings.ApplyAutoStart(v); }));
        p.Controls.Add(Check("set_notify", s.NotifyOnUpdates, v => s.NotifyOnUpdates = v));
        p.Controls.Add(Check("set_selfupd", s.CheckSelfUpdate, v => s.CheckSelfUpdate = v));
        p.Controls.Add(Check("set_testbuilds", s.TestBuilds, v => s.TestBuilds = v));

        var selfRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 8, 0, 0) };
        var selfBtn = new Button { Text = Loc.T("btn_self_check") };
        StyleButton(selfBtn, primary: false);
        selfBtn.Margin = new Padding(0);
        var selfLbl = new Label { AutoSize = true, ForeColor = Muted, Margin = new Padding(10, 9, 0, 0), Text = _state.SelfStatus };
        selfBtn.Click += async (_, _) =>
        {
            selfBtn.Enabled = false;
            selfLbl.Text = "…";
            bool found = await _state.CheckSelfAsync();
            selfLbl.Text = _state.SelfStatus;
            selfBtn.Enabled = true;
            if (found) await ApplySelfUpdateAsk();
        };
        selfRow.Controls.Add(selfBtn);
        selfRow.Controls.Add(selfLbl);
        p.Controls.Add(selfRow);

        // sources
        p.Controls.Add(Caption("set_sources"));
        p.Controls.Add(Check("src_winget", s.SourceWinget, v => { s.SourceWinget = v; srcNote!.Visible = true; }));
        p.Controls.Add(Check("src_msstore", s.SourceMsStore, v => { s.SourceMsStore = v; srcNote!.Visible = true; }));
        foreach (var key in new[] { "src_github", "src_scoop", "src_sites" })
            p.Controls.Add(new CheckBox { Text = Loc.T(key), Enabled = false, AutoSize = true, Margin = new Padding(0, 8, 0, 0) });
        _wgLabel = new Label { AutoSize = true, ForeColor = Muted, Margin = new Padding(0, 10, 0, 0), Text = _wingetStatus ?? "winget…" };
        p.Controls.Add(_wgLabel);
        srcNote = new Label { AutoSize = true, ForeColor = Orange, Margin = new Padding(0, 4, 0, 0), Text = Loc.T("src_applied"), Visible = false };
        p.Controls.Add(srcNote);
        if (_wingetStatus == null)
            _ = Task.Run(async () =>
            {
                // once per session: a single quick "winget --version"
                var path = Winget.FindExe();
                var ver = path == null ? null : await Winget.GetVersionAsync();
                _wingetStatus = path == null ? Loc.T("err_no_winget") : Loc.F("src_winget_ver", ver ?? "?", path);
                try
                {
                    if (!IsDisposed && IsHandleCreated)
                        BeginInvoke(new Action(() => { if (_wgLabel != null) _wgLabel.Text = _wingetStatus; }));
                }
                catch { }
            });

        // portable folders
        p.Controls.Add(Caption("set_portable"));
        var folders = new ListBox { Width = 520, Height = 110 };
        folders.Items.AddRange(s.PortableFolders.Cast<object>().ToArray());
        p.Controls.Add(folders);
        var fRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
        var add = new Button { Text = Loc.T("btn_add") };
        var rem = new Button { Text = Loc.T("btn_remove") };
        StyleButton(add, false); StyleButton(rem, false);
        add.Margin = new Padding(0);
        add.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { UseDescriptionForTitle = true, Description = Loc.T("set_portable") };
            if (dlg.ShowDialog(this) == DialogResult.OK && !s.PortableFolders.Contains(dlg.SelectedPath, StringComparer.OrdinalIgnoreCase))
            {
                s.PortableFolders.Add(dlg.SelectedPath);
                folders.Items.Add(dlg.SelectedPath);
                s.Save();
            }
        };
        rem.Click += (_, _) =>
        {
            if (folders.SelectedItem is string f)
            {
                s.PortableFolders.Remove(f);
                folders.Items.Remove(f);
                s.Save();
            }
        };
        fRow.Controls.Add(add);
        fRow.Controls.Add(rem);
        p.Controls.Add(fRow);

        p.Controls.Add(new Label { Text = Loc.F("set_data", Settings.DataDir), AutoSize = true, ForeColor = Muted, Margin = new Padding(0, 22, 0, 0) });
        p.Controls.Add(new Label { Text = Loc.F("set_version", SelfUpdate.DisplayVersion), AutoSize = true, ForeColor = Muted, Margin = new Padding(0, 4, 0, 0) });

        if (parent != null)
        {
            int idx = parent.Controls.GetChildIndex(_settings);
            parent.Controls.Remove(_settings);
            _settings.Dispose();
            p.Dock = DockStyle.Fill;
            parent.Controls.Add(p);
            parent.Controls.SetChildIndex(p, idx);
        }
        _settings = p;
    }

    async Task ApplySelfUpdateAsk()
    {
        if (_state.NewDsu == null) return;
        var r = MessageBox.Show(this, Loc.F("self_new", _state.NewDsu.Tag), Loc.T("app_title"), MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
        if (r == DialogResult.OK) await ApplySelfUpdate();
    }
}

/// <summary>ListView without flicker.</summary>
public sealed class BufferedListView : ListView
{
    public BufferedListView() { DoubleBuffered = true; }
}
