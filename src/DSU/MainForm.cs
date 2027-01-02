using System.Diagnostics;

namespace DSU;

public sealed partial class MainForm : Form
{
    enum View { Programs, Log, Settings, About }
    enum Filter { All, Updates, Latest, Unknown, Ignored, Retired, Other }

    static (Filter f, string glyph, Color fg, Color bg, Color card, Color edge)[] FilterPalette()
    {
        bool dk = Theme.IsDark;
        Color C(string hex) => ColorTranslator.FromHtml(hex);
        // icon color, circle, card background, card border — each card in its own tint
        return new (Filter f, string glyph, Color fg, Color bg, Color card, Color edge)[]
        {
            (Filter.All, "grid", C(dk ? "#c9d3e3" : "#334155"), C(dk ? "#243149" : "#e8ecf2"), C(dk ? "#18243a" : "#f4f6f9"), C(dk ? "#2c3b58" : "#cfd6e0")),
            (Filter.Updates, "down", C(dk ? "#ff8a7a" : "#c42b1c"), C(dk ? "#4a2026" : "#fde3df"), C(dk ? "#2a1b24" : "#fff4f2"), C(dk ? "#5a2a31" : "#f3b9b0")),
            (Filter.Latest, "check", C(dk ? "#4cc38a" : "#0d7a3e"), C(dk ? "#173a2a" : "#d7f1e1"), C(dk ? "#14261f" : "#f1faf4"), C(dk ? "#1f4a35" : "#a9dcbd")),
            (Filter.Unknown, "question", C(dk ? "#5aa0ff" : "#0f62c9"), C(dk ? "#16325c" : "#dbe8fc"), C(dk ? "#132540" : "#f2f7ff"), C(dk ? "#1f4073" : "#b3cdf3")),
            (Filter.Retired, "retired", C(dk ? "#ffb566" : "#ad4b00"), C(dk ? "#50331d" : "#ffe6c7"), C(dk ? "#302319" : "#fff8ed"), C(dk ? "#855322" : "#f5bd80")),
            (Filter.Other, "gear", C(dk ? "#c4b5fd" : "#6d45af"), C(dk ? "#392f50" : "#eee7ff"), C(dk ? "#261f34" : "#faf7ff"), C(dk ? "#574573" : "#ded2fa")),
            (Filter.Ignored, "eyeoff", C(dk ? "#8b96a8" : "#6b6f78"), C(dk ? "#232e40" : "#e9eaed"), C(dk ? "#161f2e" : "#f7f7f8"), C(dk ? "#2a3549" : "#d3d5da")),
        };
    }

    static Color Bg => Theme.P.Bg;
    static Color NavBg => Theme.P.Nav;
    static Color NavSel => Theme.P.NavSel;
    static Color Accent => Theme.P.Accent;
    static Color Muted => Theme.P.Muted;
    static Color Orange => Theme.P.Orange;
    static Color Red => Theme.P.Red;
    static Color Green => Theme.P.Green;
    static Color Gray => Theme.P.Gray;

    readonly AppState _state;
    readonly TrayContext _tray;
    View _view = View.Programs;
    Filter _filter = Filter.All;
    List<ProgramRow> _rows = new();
    bool _allowClose;

    readonly NavPanel _nav = new();
    readonly Dictionary<View, NavCapsule> _navButtons = new();
    readonly Label _logoText = new();
    readonly Label _title = new();
    readonly Label _sub = new();
    readonly Label _status = new() { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    readonly Button _btnCheck = new();
    readonly Button _btnUpdateAll = new();
    Panel _about = new();
    readonly TextBox _search = new();
    readonly Panel _toolbar = new();
    readonly Panel _banner = new();
    readonly Label _bannerText = new();
    readonly Button _bannerButton = new();
    readonly BufferedListView _list = new();
    readonly Panel _listHost = new() { Dock = DockStyle.Fill };
    readonly CheckOverlay _overlay = new() { Dock = DockStyle.Fill };
    readonly LinkLabel _empty = new()
    {
        AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
        BackColor = Theme.P.Panel, Visible = false, LinkBehavior = LinkBehavior.HoverUnderline,
    };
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
    static string? _chocoStatus;
    Label? _chocoLabel;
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
        ForeColor = Theme.P.Text;
        Size = new Size(1180, 760);
        MinimumSize = new Size(900, 560);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;

        BuildNav();
        var main = BuildMain();
        // draggable border between the left menu and the list; its position is remembered
        var splitter = new Splitter
        {
            Dock = DockStyle.Left,
            Width = LogicalToDeviceUnits(5),
            BackColor = Theme.P.Border,
            MinSize = LogicalToDeviceUnits(180),
            MinExtra = LogicalToDeviceUnits(600),
        };
        splitter.SplitterMoved += (_, _) =>
        {
            _state.Settings.NavWidth = (int)Math.Round(_nav.Width * 96f / DeviceDpi);
            _state.Settings.Save();
        };
        Controls.Add(main);
        Controls.Add(splitter);
        Controls.Add(_nav);

        RestoreWindow();
        foreach (var n in _state.Settings.HiddenStatuses)
            if (Enum.TryParse<RowStatus>(n, out var st)) _hiddenStatuses.Add(st);
        ApplyTexts();
        ShowView(View.Programs);
        _state.ProgressChanged += UpdateProgress;
        _state.StageChanged += UpdateOverlay;
        _state.StageChanged += ModernProgress;
        _state.ProgressChanged += ModernProgress;
        if (!_state.Settings.ClassicView && !Environment.GetCommandLineArgs().Contains("--classic"))
            SwitchShell(true);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.TitleBar(this);
        Theme.Caption(this, Theme.Nav(_modern == null ? _state.Settings.NavColor : "light"));
    }

    /// <summary>The first menu item starts at the same height as the program list in the main window.</summary>
    void AlignNav()
    {
        if (IsDisposed || !_list.IsHandleCreated || _list.Parent == null || !_nav.IsHandleCreated) return;
        int y = _nav.PointToClient(_list.Parent.PointToScreen(_list.Location)).Y;
        int h = Math.Max(LogicalToDeviceUnits(64), y - _nav.Padding.Top);
        if (_logoPanel.Height != h) _logoPanel.Height = h;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        SizeHeaderButtons();
        AlignNav();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        BeginInvoke(new Action(() => { SizeHeaderButtons(); AlignNav(); }));
    }

    /// <summary>"Проверить" and "Обновить все" are the same size: wide enough for the longest label.</summary>
    void SizeHeaderButtons()
    {
        if (IsDisposed) return;
        int h = LogicalToDeviceUnits(30);
        foreach (var b in new[] { _btnCheck, _btnUpdateAll }) b.Size = new Size(LogicalToDeviceUnits(36), h);
        _searchBox.Height = h;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _state.ProgressChanged -= UpdateProgress;
        _state.StageChanged -= UpdateOverlay;
        _state.StageChanged -= ModernProgress;
        _state.ProgressChanged -= ModernProgress;
        base.OnFormClosed(e);
    }

    public void AllowClose() => _allowClose = true;

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // ✕: ask (or do the remembered choice) — exit or go to the tray.
        if (!_allowClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            if (_selfUpdating) return;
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

    // Only the window's own _ button sends DSU to the tray. Clicking the taskbar button or Win+↓
    // minimizes normally to the taskbar.
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState != FormWindowState.Minimized) _lastState = WindowState;
    }

    const int WM_SYSCOMMAND = 0x0112, SC_MINIMIZE = 0xF020, WM_NCHITTEST = 0x0084, HTMINBUTTON = 8;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    /// <summary>F5 check · Ctrl+F search · Ctrl+U update ticked · Enter card · Delete ignore / un-ignore · Esc clear search.</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        bool busy = _state.Checking || _state.JobRunning;
        if (_selfUpdating && _modern != null) return base.ProcessCmdKey(ref msg, keyData);
        if (keyData == Keys.F9) { SwitchShell(_modern == null, true); return true; }
        if (_modern != null)
        {
            if (keyData == (Keys.Control | Keys.F)) { _modern.FocusSearch(); return true; }
            if (keyData == Keys.F5 && !busy && !_selfUpdating) { _ = _tray.RunCheck(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }
        switch (keyData)
        {
            case Keys.F5:
                if (!busy) _ = _tray.RunCheck();
                return true;
            case Keys.Control | Keys.F:
                if (_view != View.Programs) ShowView(View.Programs);
                _search.Focus();
                _search.SelectAll();
                return true;
            case Keys.Control | Keys.U:
                if (!busy && _view == View.Programs && _btnUpdateAll.Enabled) _btnUpdateAll.PerformClick();
                return true;
            case Keys.Enter when _list.Focused && _view == View.Programs:
                _ = OpenCard();
                return true;
            case Keys.Delete when _list.Focused && _view == View.Programs:
                ToggleIgnoreSelected();
                return true;
            case Keys.Escape when _search.TextLength > 0 && !_search.Focused:
                _search.Clear();
                return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    void ToggleIgnoreSelected()
    {
        var rows = SelectedRows();
        if (rows.Count == 0) return;
        bool unignore = rows[0].Status == RowStatus.Ignored;
        foreach (var r in rows)
        {
            if (unignore && r.VersionSkipped) _state.SetSkipped(new[] { r }, false);
            else if (r.Item != null) _state.SetIgnored(r.Item, !unignore);
            else if (r.App != null) _state.SetAppIgnored(new[] { r.App }, !unignore);
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_SYSCOMMAND && ((int)m.WParam & 0xFFF0) == SC_MINIMIZE && CursorOnMinimizeButton())
        {
            SaveWindow();
            Hide();          // window state stays as it was (e.g. maximized)
            return;
        }
        base.WndProc(ref m);
    }

    bool CursorOnMinimizeButton()
    {
        var p = Cursor.Position;
        var lp = (IntPtr)(((p.Y & 0xFFFF) << 16) | (p.X & 0xFFFF));
        return SendMessage(Handle, WM_NCHITTEST, IntPtr.Zero, lp) == (IntPtr)HTMINBUTTON;
    }

    /// <summary>From the tray: back exactly as it was (maximized stays maximized).</summary>
    public void RestoreFromTray()
    {
        if (WindowState == FormWindowState.Minimized) WindowState = _lastState;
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
        if (_modern != null) return _modern.ExitPrompt();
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
        _nav.Width = LogicalToDeviceUnits(Math.Clamp(_state.Settings.NavWidth, 180, 600));
        _nav.Padding = new Padding(10, 16, 10, 12);

        // DIMEX logo + name
        var logo = _logoPanel;
        logo.Dock = DockStyle.Top; logo.Height = 72; logo.BackColor = Color.Transparent;
        int logoSize = LogicalToDeviceUnits(46);
        var logoPic = new PictureBox
        {
            Image = Icons.Logo,
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(logoSize, logoSize),
            Location = new Point(2, 0),
            BackColor = Color.Transparent,
        };
        _logoText.Text = "DC\nSoftware Updater";
        _logoText.Font = new Font("Segoe UI Semibold", 10.5f);
        _logoText.AutoSize = true;
        _logoText.BackColor = Color.Transparent;
        _logoText.Location = new Point(logoSize + 10, 2);
        logo.Controls.Add(logoPic);
        logo.Controls.Add(_logoText);

        // bottom: "О программе"; top: Программы, Журнал, Настройки (Dock: last added sits at the edge)
        var aboutBtn = MakeNavButton(View.About);
        aboutBtn.Dock = DockStyle.Bottom;
        _nav.Controls.Add(aboutBtn);
        foreach (var v in new[] { View.Settings, View.Log, View.Programs })
        {
            _nav.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8, BackColor = Color.Transparent });
            _nav.Controls.Add(MakeNavButton(v));
        }
        _nav.Controls.Add(logo);
        ApplyNavColor();
    }

    /// <summary>Paints the menu, its capsules and the title bar in the chosen color.</summary>
    void ApplyNavColor()
    {
        var n = Theme.Nav(_state.Settings.NavColor);
        _nav.Style = n;
        _logoText.ForeColor = n.LightBg ? Theme.P.Text : Color.White;
        foreach (var c in _navButtons.Values) c.Style = n;
        _nav.Invalidate(true);
        Theme.Caption(this, n);
    }

    static string NavGlyph(View v) => v switch
    {
        View.Programs => "grid",
        View.Log => "doc",
        View.About => "info",
        _ => "gear",
    };

    NavCapsule MakeNavButton(View v)
    {
        var b = new NavCapsule { Dock = DockStyle.Top, Height = 52, Glyph = NavGlyph(v) };
        b.Click += (_, _) => ShowView(v);
        _navButtons[v] = b;
        return b;
    }

    readonly Panel _logoPanel = new();
    readonly PictureBox _hdrIcon = new();
    readonly Panel _searchBox = new();
    readonly Dictionary<Filter, StatCard> _cards = new();
    static string? ProgramPath(InstalledApp app)
    {
        if (app.Scope == InstallScope.Portable) return app.IconPath;
        if (app.IconPath is { Length: > 0 } spec)
        {
            var (path, _) = Icons.ParseSpec(spec);
            if (Path.IsPathFullyQualified(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                !Path.GetFileName(path).StartsWith("unins", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
                return path;
        }
        if (app.InstallLocation is not { Length: > 0 } dir) return null;
        dir = Environment.ExpandEnvironmentVariables(dir);
        if (!Path.IsPathFullyQualified(dir) || !Directory.Exists(dir)) return null;
        try
        {
            var files = Directory.EnumerateFiles(dir, "*.exe")
                .Where(f => !Path.GetFileName(f).StartsWith("unins", StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            if (files.Length == 1) return files[0];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return Loc.T("card_folder") + " · " + dir;
    }

    void BindProgramPathTip()
    {
        var tip = new ToolTip { ShowAlways = true, StripAmpersands = false };
        var delay = new System.Windows.Forms.Timer { Interval = 450 };
        ListViewItem? target = null;
        ListViewItem? NameAt(Point pt)
        {
            if (_view != View.Programs || !_list.Visible || !_list.ClientRectangle.Contains(pt)) return null;
            var hit = _list.HitTest(pt);
            return hit.Item?.Tag is ProgramRow { App: not null } && hit.SubItem == hit.Item.SubItems[0]
                ? hit.Item : null;
        }
        void ResetTip()
        {
            delay.Stop();
            if (target != null) tip.Hide(_list);
            target = null;
        }
        _list.MouseMove += (_, e) =>
        {
            var item = NameAt(e.Location);
            if (target == item) return;
            ResetTip();
            target = item;
            if (target != null) delay.Start();
        };
        delay.Tick += async (_, _) =>
        {
            delay.Stop();
            var item = target;
            if (item?.Tag is not ProgramRow { App: { } app }) return;
            var path = await Task.Run(() => ProgramPath(app));
            if (path == null || _list.IsDisposed || item != target || !ContainsFocus) return;
            var pt = _list.PointToClient(Cursor.Position);
            if (NameAt(pt) == item) tip.Show(path, _list, pt.X + 12, pt.Y + 20, 10000);
        };
        _list.MouseLeave += (_, _) => ResetTip();
        _list.MouseWheel += (_, _) => ResetTip();
        _list.MouseDown += (_, _) => ResetTip();
        _list.VisibleChanged += (_, _) => ResetTip();
        Deactivate += (_, _) => ResetTip();
        _list.Disposed += (_, _) => { delay.Dispose(); tip.Dispose(); };
    }

    readonly ToolTip _tips = new();

    Control BuildMain()
    {
        var main = new Panel { Dock = DockStyle.Fill, Padding = new Padding(22, 16, 22, 14), BackColor = Bg };

        // header: ↻ title / "Проверено…" on the left; search, "Проверить", "Обновить все" on the right
        var header = new Panel { Dock = DockStyle.Top, Height = 60 };
        _hdrIcon.Image = Theme.Icon("refresh", LogicalToDeviceUnits(30), Accent, 2.2f);
        _hdrIcon.SizeMode = PictureBoxSizeMode.CenterImage;
        _hdrIcon.Size = new Size(36, 36);
        _hdrIcon.Location = new Point(0, 6);
        _title.Font = new Font("Segoe UI Semibold", 17f);
        _title.AutoSize = false;
        _title.AutoEllipsis = true;
        _title.Location = new Point(44, 0);
        _title.Size = new Size(400, 38);
        _sub.AutoSize = false;
        _sub.AutoEllipsis = true;
        _sub.ForeColor = Muted;
        _sub.Location = new Point(46, 38);
        _sub.Size = new Size(400, 20);
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            WrapContents = false,
        };
        StyleButton(_btnUpdateAll, primary: true);
        StyleButton(_btnCheck, primary: false);
        // icon buttons: ↻ check, ⤓ update (with a red counter); the text is in the tooltip
        foreach (var b in new[] { _btnUpdateAll, _btnCheck })
        {
            b.AutoSize = false;
            b.MinimumSize = Size.Empty;
            b.Size = new Size(36, 30);
            b.Padding = new Padding(0);
            b.Margin = new Padding(8, 7, 0, 0);
            b.Text = "";
            b.ImageAlign = ContentAlignment.MiddleCenter;
        }
        _btnUpdateAll.Image = Theme.Icon("down", LogicalToDeviceUnits(17), Color.White, 2.2f);
        _btnCheck.Image = Theme.Icon("refresh", LogicalToDeviceUnits(17), Accent, 2.2f);
        _btnCheck.EnabledChanged += (_, _) =>
        {
            _btnCheck.Image = Theme.Icon("refresh", LogicalToDeviceUnits(17), _btnCheck.Enabled ? Accent : Theme.P.Gray, 2.2f);
            _btnCheck.FlatAppearance.BorderColor = _btnCheck.Enabled ? Accent : Theme.P.Border;
        };
        _btnCheck.FlatAppearance.BorderColor = Accent;
        _btnUpdateAll.FlatAppearance.BorderSize = 1;
        _btnUpdateAll.FlatAppearance.BorderColor = Accent;
        _btnUpdateAll.Paint += (_, e) =>
        {
            if (_updBadge <= 0 || !_btnUpdateAll.Enabled) return;
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var f = new Font("Segoe UI Semibold", 7f);
            var t = _updBadge > 99 ? "99+" : _updBadge.ToString();
            int h = LogicalToDeviceUnits(13), w = Math.Max(h, TextRenderer.MeasureText(t, f).Width + LogicalToDeviceUnits(4));
            var r = new Rectangle(_btnUpdateAll.Width - w - 1, 1, w, h);
            using (var path = RoundRect(r, h / 2))
            using (var fill = new SolidBrush(Color.FromArgb(196, 43, 28)))
                g.FillPath(fill, path);
            TextRenderer.DrawText(g, t, f, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        };
        _btnUpdateAll.Click += async (_, _) => await UpdateItems(Chosen().ToList());
        _btnCheck.Click += async (_, _) => await _tray.RunCheck();

        // search field with a magnifier and ✕
        _searchBox.Size = new Size(230, 30);
        _searchBox.Margin = new Padding(0, 7, 0, 0);
        _searchBox.BackColor = Theme.P.Panel;
        _searchBox.Padding = new Padding(8, 1, 2, 1);
        _searchBox.Paint += (_, e) =>
        {
            using var pen = new Pen(_search.Focused ? Accent : Theme.P.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, _searchBox.Width - 1, _searchBox.Height - 1);
        };
        var sIcon = new PictureBox
        {
            Dock = DockStyle.Left,
            Width = 22,
            SizeMode = PictureBoxSizeMode.CenterImage,
            Image = Theme.Icon("search", LogicalToDeviceUnits(15), Muted),
        };
        var holder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(2, 6, 0, 0) };
        _search.BorderStyle = BorderStyle.None;
        _search.Dock = DockStyle.Top;
        _search.BackColor = Theme.P.Panel;
        _search.ForeColor = Theme.P.Text;
        holder.Controls.Add(_search);
        var clear = new Button
        {
            Dock = DockStyle.Right,
            Width = 26,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.P.Panel,
            Image = Theme.Icon("close", LogicalToDeviceUnits(12), Muted, 2.2f),
            Cursor = Cursors.Hand,
            Visible = false,
            TabStop = false,
        };
        clear.FlatAppearance.BorderSize = 0;
        clear.FlatAppearance.MouseOverBackColor = Theme.P.Hover;
        clear.Click += (_, _) => { _search.Clear(); _search.Focus(); };
        _search.TextChanged += (_, _) => clear.Visible = _search.TextLength > 0;
        _search.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { _search.Clear(); e.SuppressKeyPress = true; } };
        _search.GotFocus += (_, _) => _searchBox.Invalidate();
        _search.LostFocus += (_, _) => _searchBox.Invalidate();
        _searchBox.Click += (_, _) => _search.Focus();
        holder.Click += (_, _) => _search.Focus();
        _searchBox.Controls.Add(holder);
        _searchBox.Controls.Add(sIcon);
        _searchBox.Controls.Add(clear);

        buttons.Controls.Add(_btnUpdateAll);
        buttons.Controls.Add(_btnCheck);
        buttons.Controls.Add(_searchBox);
        header.Controls.Add(buttons);
        // the title takes the room left of the buttons; the search box gets narrower first
        void FitHeader()
        {
            int full = LogicalToDeviceUnits(230), min = LogicalToDeviceUnits(120);
            int others = _btnCheck.Visible ? _btnCheck.Width + _btnUpdateAll.Width + LogicalToDeviceUnits(16) : _btnUpdateAll.Width + LogicalToDeviceUnits(8);
            int wantTitle = LogicalToDeviceUnits(330);
            int sw = Math.Clamp(header.Width - others - wantTitle, min, full);
            if (_searchBox.Width != sw) _searchBox.Width = sw;
            int room = Math.Max(0, buttons.Left - _title.Left - LogicalToDeviceUnits(10));
            _title.Width = room;
            _sub.Width = Math.Max(0, buttons.Left - _sub.Left - LogicalToDeviceUnits(10));
        }
        header.Resize += (_, _) => FitHeader();
        buttons.SizeChanged += (_, _) => FitHeader();
        header.Controls.Add(_hdrIcon);
        header.Controls.Add(_title);
        header.Controls.Add(_sub);

        // Summary cards filter the program list.
        _toolbar.Dock = DockStyle.Top;
        _toolbar.Height = 78;
        _search.TextChanged += (_, _) => RefreshAll();   // card counts follow the search too
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = Enum.GetValues<Filter>().Length, RowCount = 1, Margin = new Padding(0), Padding = new Padding(0) };
        for (int i = 0; i < grid.ColumnCount; i++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / grid.ColumnCount));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        var defs = FilterPalette();
        for (int i = 0; i < defs.Length; i++)
        {
            var (f, glyph, fg, bg, cardBg, edge) = defs[i];
            var card = new StatCard
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, i < defs.Length - 1 ? 10 : 0, 12),
                Glyph = glyph, IconColor = fg, IconBack = bg, CardBack = cardBg, CardEdge = edge,
            };
            card.Click += (_, _) =>
            {
                _filter = f;
                RefreshAll();
                InvalidateHeader();
            };
            _cards[f] = card;
            grid.Controls.Add(card, i, 0);
        }
        _toolbar.Controls.Add(grid);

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
        _list.LocationChanged += (_, _) => AlignNav();
        _list.Dock = DockStyle.Fill;
        _list.View = System.Windows.Forms.View.Details;
        _list.FullRowSelect = true;
        _list.MultiSelect = true;
        _list.HideSelection = false;
        _list.BorderStyle = BorderStyle.None;
        _list.BackColor = Theme.P.Panel;
        _list.ForeColor = Theme.P.Text;
        _list.HandleCreated += (_, _) => Theme.DarkScroll(_list);
        // thin border around the list in the theme's color
        _listHost.Padding = new Padding(1);
        _listHost.BackColor = Theme.P.Border;
        _list.ContextMenuStrip = _menu;
        BindProgramPathTip();
        // double-click: program card (with "Обновить" inside when there is an update)
        _list.DoubleClick += async (_, _) =>
        {
            if (_view == View.Log) { ShowJournalDetail(); return; }
            await OpenCard();
        };
        _list.ColumnWidthChanged += OnColumnWidthChanged;
        _list.ClientSizeChanged += (_, _) => FitProgramColumns();
        _list.ColumnClick += (_, e) =>
        {
            if (e.Column == _chkColumn) { if (_filter != Filter.Other) ToggleAllChecks(); }
            else if (e.Column == 3 && _view == View.Programs && HasStatusFilter) ShowStatusFilter();
            else if (e.Column != _btnColumn && e.Column != _moreColumn) SortBy(e.Column);
        };
        // "Обновить" button inside each row (last column), drawn by us.
        _list.OwnerDraw = true;
        _list.DrawColumnHeader += (_, e) =>
        {
            // all headers drawn in the theme colors; "Статус" gets the filter triangle on the right
            var p = Theme.P;
            var g = e.Graphics;
            using (var bg = new SolidBrush(p.Panel)) g.FillRectangle(bg, e.Bounds);
            using (var ln = new Pen(p.Border))
            {
                g.DrawLine(ln, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                g.DrawLine(ln, e.Bounds.Right - 1, e.Bounds.Top + LogicalToDeviceUnits(7), e.Bounds.Right - 1, e.Bounds.Bottom - LogicalToDeviceUnits(8));
            }
            if (_view == View.Programs && e.ColumnIndex == _chkColumn)
            {
                if (_filter == Filter.Other) return;
                var acts = _state.Actionable.ToList();
                bool all = acts.Count > 0 && acts.All(i => !_unchecked.Contains(i.Id));
                DrawBox(g, e.Bounds, all ? 1 : acts.Count > 0 ? 0 : -1);
                return;
            }
            bool statusCol = _view == View.Programs && e.ColumnIndex == 3 && HasStatusFilter;
            var tr = new Rectangle(e.Bounds.X + LogicalToDeviceUnits(6), e.Bounds.Y,
                e.Bounds.Width - LogicalToDeviceUnits(statusCol ? 30 : 10), e.Bounds.Height);
            TextRenderer.DrawText(g, e.Header?.Text ?? "", _list.Font, tr, p.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (!statusCol) return;
            bool on = ActiveHiddenStatuses.Count > 0;
            int w = LogicalToDeviceUnits(11), h = LogicalToDeviceUnits(7);
            int x = e.Bounds.Right - LogicalToDeviceUnits(10) - w, y = e.Bounds.Y + (e.Bounds.Height - h) / 2;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var tri = new SolidBrush(on ? Accent : p.Muted);
            g.FillPolygon(tri, new[] { new Point(x, y), new Point(x + w, y), new Point(x + w / 2, y + h) });
        };
        _list.DrawItem += (_, _) => { };
        _list.DrawSubItem += DrawSubItem;
        _list.MouseClick += async (_, e) =>
        {
            if (_btnColumn < 0 || e.Button != MouseButtons.Left) return;
            var hit = _list.HitTest(e.Location);
            if (hit.Item != null && hit.SubItem != null && hit.Item.SubItems.IndexOf(hit.SubItem) == _moreColumn)
            {
                // "…" = the same menu as a right click, under the button
                if (!hit.Item.Selected)
                {
                    _list.SelectedItems.Clear();
                    hit.Item.Selected = true;
                }
                hit.Item.Focused = true;
                var sb = hit.SubItem.Bounds;
                _menu.Show(_list, new Point(sb.Right, sb.Bottom), ToolStripDropDownDirection.BelowLeft);
                return;
            }
            if (hit.Item?.Tag is ProgramRow cr && hit.SubItem != null &&
                hit.Item.SubItems.IndexOf(hit.SubItem) == _chkColumn && Checkable(cr))
            {
                var id = cr.Item!.Id;
                if (!_unchecked.Remove(id)) _unchecked.Add(id);
                _list.Invalidate(hit.Item.Bounds);
                UpdateUpdateAllButton();
                return;
            }
            if (hit.Item?.Tag is ProgramRow { ShowStoreButton: true } storeRow && hit.SubItem != null &&
                hit.Item.SubItems.IndexOf(hit.SubItem) == _btnColumn)
            {
                SelfUpdate.OpenUrl(storeRow.StoreUrl);
                return;
            }
            if (hit.Item?.Tag is ProgramRow { Status: RowStatus.WebUpdate, Item: null, WebUrl: { } site } && hit.SubItem != null &&
                hit.Item.SubItems.IndexOf(hit.SubItem) == _btnColumn)
            {
                SelfUpdate.OpenUrl(site);
                return;
            }
            if (hit.Item?.Tag is ProgramRow { Status: RowStatus.Update, Item: { } it } && hit.SubItem != null &&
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
        _progress.BackColor = Theme.P.Panel;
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
        // the list and, over it, the "checking…" overlay
        _listHost.Controls.Add(_list);
        _listHost.Controls.Add(_overlay);
        // "nothing found" message over an empty list while searching; the link clears the search
        _empty.LinkClicked += (_, _) => { _search.Clear(); _search.Focus(); };
        _listHost.Controls.Add(_empty);
        _overlay.BringToFront();
        // Add the bottom status last so it reserves space before the list fills the host.
        _status.Dock = DockStyle.Bottom;
        _status.Height = LogicalToDeviceUnits(28);
        _status.ForeColor = Muted;
        _listHost.Controls.Add(_status);
        main.Controls.Add(_listHost);
        main.Controls.Add(_settings);
        _about.Dock = DockStyle.Fill;
        _about.Visible = false;
        main.Controls.Add(_about);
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
            b.FlatAppearance.MouseOverBackColor = Theme.IsDark ? Color.FromArgb(70, 150, 255) : Color.FromArgb(12, 84, 174);
            b.Font = new Font("Segoe UI Semibold", 9.75f);
        }
        else
        {
            b.BackColor = Theme.P.Panel;
            b.ForeColor = Theme.P.Text;
            b.FlatAppearance.BorderColor = Theme.P.Border;
            b.FlatAppearance.MouseOverBackColor = Theme.P.Hover;
        }
    }

    // ---- texts & views --------------------------------------------------------------------

    void ApplyTexts()
    {
        Text = Loc.T("app_title");
        _tips.SetToolTip(_btnCheck, Loc.T("tip_check"));
        _search.PlaceholderText = Loc.T("search");
        _bannerButton.Text = Loc.T("btn_self_update");
        BuildSettings();
        BuildAbout();
        RefreshAll();
    }

    void SetLanguage(string lang)
    {
        Loc.Lang = lang;
        _state.Settings.Language = lang;
        _state.Settings.Save();
        ApplyTexts();
        ShowView(_view);
        SizeHeaderButtons();
        _tray.LanguageChanged();
    }

    void ShowView(View v)
    {
        // coming back to "Программы" from another section always opens the "Все" tab
        if (v == View.Programs && _view != View.Programs) _filter = Filter.All;
        if (_columnsDirty) { _columnsDirty = false; _state.Settings.Save(); }
        _view = v;
        foreach (var (k, b) in _navButtons)
        {
            b.Selected = k == v;
            b.Invalidate();
        }
        bool settings = v is View.Settings or View.About;
        bool programs = v == View.Programs;
        _hdrIcon.Visible = programs;
        _title.Left = programs ? LogicalToDeviceUnits(44) : 0;
        _sub.Left = programs ? LogicalToDeviceUnits(46) : LogicalToDeviceUnits(2);
        _btnCheck.Visible = programs;
        if (settings && _wgLabel != null && _wingetStatus != null) _wgLabel.Text = _wingetStatus;
        _settings.Visible = v == View.Settings;
        _about.Visible = v == View.About;
        _list.Visible = !settings;
        _listHost.Visible = !settings;
        _toolbar.Visible = !settings && v != View.Log;
        _searchBox.Visible = v == View.Programs;
        _btnUpdateAll.Visible = v == View.Programs;

        _list.BeginUpdate();
        _list.Items.Clear();
        _applyingCols = true;
        _list.Columns.Clear();
        _list.ListViewItemSorter = null;
        _sortColumn = -1;
        switch (v)
        {
            case View.Programs:
                AddCols(("col_name", 320), ("col_installed", 130), ("col_available", 130), ("col_status", 220), ("col_source", 110), ("col_action", 104), ("col_check", 34), ("col_action", 34));
                _list.Columns[6].DisplayIndex = 0;   // the checkbox column is shown first, on the left
                break;
            case View.Log:
                AddCols(("col_name", 230), ("col_time", 130), ("col_method", 80), ("col_what", 460), ("col_result", 100));
                break;
        }
        _btnColumn = v == View.Programs ? 5 : -1;
        _chkColumn = v == View.Programs ? 6 : -1;
        _moreColumn = v == View.Programs ? 7 : -1;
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
        FitProgramColumns();
    }

    void FitProgramColumns()
    {
        if (_applyingCols || _view != View.Programs || _list.Columns.Count != 8 || _list.ClientSize.Width <= 0) return;
        int remaining = _list.ClientSize.Width - _list.Columns.Cast<ColumnHeader>().Skip(1).Sum(c => c.Width);
        int width = Math.Max(LogicalToDeviceUnits(140), remaining);
        if (_list.Columns[0].Width == width) return;
        _applyingCols = true;
        try { _list.Columns[0].Width = width; }
        finally { _applyingCols = false; }
    }

    bool _columnsDirty;

    void AddCols(params (string key, int width)[] cols)
    {
        foreach (var (key, w) in cols) _list.Columns.Add(Loc.T(key), LogicalToDeviceUnits(w));
    }

    public void RefreshAll()
    {
        if (IsDisposed) return;
        _rows = _state.BuildRows();
        int upd = RowsFor(Filter.Updates).Count();
        SetNav(View.Programs, "nav_programs", upd);
        SetNav(View.Log, "nav_log", null);
        SetNav(View.About, "nav_about", null);
        SetNav(View.Settings, "nav_settings", null);
        // with a search: "visible / total" on each tab
        var q = _search.Text.Trim();
        bool searching = q.Length > 0;
        bool M(ProgramRow r) => r.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase);
        void Card(Filter f, string key)
        {
            var c = _cards[f];
            var rows = RowsFor(f);
            int total = rows.Count();
            var excluded = f == Filter.Other ? _hiddenOther : f == Filter.All ? _hiddenStatuses : null;
            c.Number = searching || excluded is { Count: > 0 }
                ? $"{rows.Count(r => M(r) && excluded?.Contains(r.Status) != true)}/{total}" : total.ToString();
            c.Caption = Loc.T(key);
            c.Active = _filter == f;
            c.Invalidate();
        }
        Card(Filter.All, "card_all");
        Card(Filter.Updates, "card_updates");
        Card(Filter.Latest, "card_latest");
        Card(Filter.Unknown, "card_unknown");
        Card(Filter.Retired, "card_retired");
        Card(Filter.Other, "card_other");
        Card(Filter.Ignored, "card_ignored");

        int catalogOnly = _rows.Count(r => r.StorePage && r.Status == RowStatus.WebUpdate);
        _title.Text = _view switch
        {
            View.Programs when catalogOnly > 0 && catalogOnly == upd => Loc.F("hdr_store_only", catalogOnly),
            View.Programs when catalogOnly > 0 => Loc.F("hdr_store_mixed", upd - catalogOnly, catalogOnly),
            View.Programs => upd > 0 ? Loc.F("hdr_updates_n", upd) : Loc.T("hdr_no_updates"),
            View.Log => Loc.T("hdr_log"),
            View.About => Loc.T("hdr_about"),
            _ => Loc.T("hdr_settings"),
        };
        _sub.Text = _view switch
        {
            View.Programs when _filter == Filter.Unknown => Loc.T("sub_unknown"),
            View.Programs when _filter == Filter.Retired => Loc.T("sub_retired"),
            View.Programs when _filter == Filter.Ignored => Loc.T("sub_ignored"),
            View.Log => Loc.T("sub_log"),
            View.Settings or View.About => Loc.F("set_version", SelfUpdate.DisplayVersion),
            _ => "",   // for the program list this line is under the list now
        };
        _status.Visible = _view == View.Programs;
        _tips.SetToolTip(_status, _state.Report?.Timings());
        _status.Text = _view == View.Programs ? (_state.Checking ? Loc.T("sub_checking") : CheckedLine()) : "";

        bool busy = _state.Checking || _state.JobRunning;
        _btnCheck.Enabled = !busy;
        UpdateUpdateAllButton();

        RefreshBanner();
        _modern?.RefreshPage();
        if (!(_state.Checking && _view == View.Programs)) RefreshList();   // frozen under the overlay while checking
        UpdateProgress();
        UpdateOverlay();
        if (_view == View.Programs && _list.Columns.Count > 3) InvalidateHeader();
    }

    // ---- status filter (click on the "Статус" header) ---------------------------------------

    readonly HashSet<RowStatus> _hiddenStatuses = new();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool InvalidateRect(IntPtr hWnd, IntPtr rect, bool erase);

    /// <summary>The column header is its own window: repaint it so the filter triangle updates.</summary>
    void InvalidateHeader()
    {
        if (!_list.IsHandleCreated) return;
        var header = SendMessage(_list.Handle, 0x101F /* LVM_GETHEADER */, IntPtr.Zero, IntPtr.Zero);
        if (header != IntPtr.Zero) InvalidateRect(header, IntPtr.Zero, true);
    }

    static readonly (RowStatus st, string key)[] StatusChoices =
    {
        (RowStatus.Update, "rs_update"), (RowStatus.WebUpdate, "rs_web"), (RowStatus.SelfUpdate, "rs_self_new"), (RowStatus.Latest, "rs_latest"),
        (RowStatus.Unknown, "rs_unknown"), (RowStatus.Abandoned, "rs_abandoned"), (RowStatus.SelfUpdating, "rs_self"),
        (RowStatus.Retired, "store_retired"), (RowStatus.Store, "rs_store"), (RowStatus.Game, "rs_game"), (RowStatus.Component, "rs_component"),
        (RowStatus.Ignored, "rs_ignored"),
    };

    /// <summary>Skipped versions count as "Игнорируется" in this filter, like in the tabs.</summary>
    static RowStatus StatusGroup(ProgramRow r) => r.Status;

    void SaveStatusFilter()
    {
        _state.Settings.HiddenStatuses = _hiddenStatuses.Select(x => x.ToString()).ToList();
        _state.Settings.Save();
    }

    static Filter Category(ProgramRow row) => row.Status switch
    {
        RowStatus.Update or RowStatus.WebUpdate => Filter.Updates,
        RowStatus.Latest => Filter.Latest,
        RowStatus.Unknown => Filter.Unknown,
        RowStatus.Ignored => Filter.Ignored,
        _ when row.Unsupported => Filter.Retired,
        _ => Filter.Other,
    };

    IEnumerable<ProgramRow> RowsFor(Filter filter) =>
        filter == Filter.All ? _rows : _rows.Where(r => Category(r) == filter ||
            (filter == Filter.Updates && r.Status == RowStatus.SelfUpdate));

    readonly HashSet<RowStatus> _hiddenOther = new();
    bool HasStatusFilter => _filter is Filter.All or Filter.Other;
    HashSet<RowStatus> ActiveHiddenStatuses => _filter == Filter.Other ? _hiddenOther : _hiddenStatuses;

    void ShowStatusFilter()
    {
        var hidden = ActiveHiddenStatuses;
        bool bulk = false;
        void ApplyFilter()
        {
            if (hidden == _hiddenStatuses) SaveStatusFilter();
            RefreshAll();
            InvalidateHeader();
        }
        var menu = new ContextMenuStrip { ShowCheckMargin = true, ShowImageMargin = false };
        IEnumerable<ProgramRow> tab = RowsFor(_filter);
        var counts = tab.GroupBy(r => r.Status).ToDictionary(g => g.Key, g => g.Count());
        foreach (var (st, key) in StatusChoices)
        {
            if (!counts.TryGetValue(st, out var n)) continue;   // only statuses that exist in the list
            var it = new ToolStripMenuItem($"{Loc.T(key)}  ({n})") { CheckOnClick = true, Checked = !hidden.Contains(st), Tag = st };
            it.CheckedChanged += (_, _) =>
            {
                if (it.Checked) hidden.Remove(st); else hidden.Add(st);
                if (!bulk) ApplyFilter();
            };
            menu.Items.Add(it);
        }
        menu.Items.Add(new ToolStripSeparator());
        void SetAll(bool visible)
        {
            bulk = true;
            hidden.Clear();
            foreach (var mi in menu.Items.OfType<ToolStripMenuItem>())
            {
                if (mi.Tag is not RowStatus status) continue;
                mi.Checked = visible;
                if (!visible) hidden.Add(status);
            }
            bulk = false;
            ApplyFilter();
        }
        menu.Items.Add(Loc.T("flt_show_all"), null, (_, _) => SetAll(true));
        menu.Items.Add(Loc.T("flt_hide_all"), null, (_, _) => SetAll(false));
        // stay open while ticking; close on click outside
        menu.Closing += (_, e) => { if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked) e.Cancel = true; };
        menu.Closed += (_, _) => BeginInvoke(new Action(menu.Dispose));
        int x = 0;
        for (int i = 0; i < 3; i++) x += _list.Columns[i].Width;
        foreach (ColumnHeader c in _list.Columns) if (c.DisplayIndex < _list.Columns[3].DisplayIndex && c.Index > 3) x += c.Width;
        menu.Show(_list, new Point(x, LogicalToDeviceUnits(24)));
    }

    /// <summary>While a check runs, the program list is covered with a dimmed picture and an animation.</summary>
    void UpdateOverlay()
    {
        if (IsDisposed) return;
        if (_state.Checking && _view == View.Programs && Visible && WindowState != FormWindowState.Minimized)
        {
            var step = _state.CheckStage.Length > 0 ? Loc.T(_state.CheckStage) + "…" : "";
            if (_overlay.Visible) _overlay.SetStep(step);
            else _overlay.Start(_list, Loc.T("chk_title"), step);
        }
        else if (_overlay.Visible)
        {
            _overlay.Stop();
            RefreshList();
        }
    }

    /// <summary>Show a persistent WPF notice or a timed result in classic mode.</summary>
    public void ShowJobResult(List<UpdateItem> done, List<UpdateItem> failed, string text)
    {
        if (IsDisposed) return;
        if (_modern != null)
        {
            _modern.ShowJobResult(done, failed, text);
            return;
        }
        _showingResult = true;
        _progress.Visible = true;
        _progBar.Visible = false;
        _progLogButton.Text = Loc.T("btn_log");
        _progLogButton.Visible = true;
        _progText.Text = (failed.Count > 0 ? "✗  " : "✓  ") + text;
        ModernProgress();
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

    /// <summary>"Проверить обновление" for one program; the answer shows in the bottom panel.</summary>
    Task CheckOne(ProgramRow r)
    {
        if (_modern != null) { _modern.CheckPrograms(new() { r }); return Task.CompletedTask; }
        using var dlg = new CheckDialog(r.Name, Loc.F("one_checking", r.Name), async _ => await _state.CheckOneAsync(r), marks: true);
        dlg.ShowDialog(this);
        return Task.CompletedTask;
    }

    void ShowNotice(ProgramRow r, string text, bool attention)
    {
        if (IsDisposed || _state.JobRunning) return;
        _showingResult = true;
        _progress.Visible = true;
        _progBar.Visible = false;
        _progLogButton.Visible = false;
        _progText.Text = (attention ? "↑  " : "✓  ") + text;
        _progText.ForeColor = attention ? Red : Green;
        _progText.Height = LogicalToDeviceUnits(32);
        _progText.TextAlign = ContentAlignment.MiddleLeft;
        Image? img;
        if (r.IconKey != null && _state.IconsByKey.TryGetValue(r.IconKey, out var b)) img = b;
        else
        {
            if (!_tiles.TryGetValue(r.Name, out var t)) _tiles[r.Name] = t = Icons.Tile(r.Name);
            img = t;
        }
        _progIcon.Image = img;
        _resultTimer?.Dispose();
        _resultTimer = new System.Windows.Forms.Timer { Interval = 10000 };
        _resultTimer.Tick += (_, _) => HideResult();
        _resultTimer.Start();
    }

    void HideResult()
    {
        _resultTimer?.Dispose();
        _resultTimer = null;
        if (!_showingResult) return;
        _showingResult = false;
        ModernProgress();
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

    /// <summary>"✓ Проверено в 14:25 (00:25) · программ: 69 · следующая в 20:25"</summary>
    string CheckedLine()
    {
        if (_state.Settings.LastCheck is not { } t) return Loc.T(_state.Offline ? "sub_offline_first" : "sub_never");
        var line = Loc.F(_state.Offline ? "sub_offline" : "sub_checked_at", t.ToString(t.Date == DateTime.Today ? "HH:mm" : "dd.MM.yyyy HH:mm"));
        if (!_state.Offline && _state.LastCheckDuration is { } d) line += $" ({(int)d.TotalMinutes:00}:{d.Seconds:00})";
        line += " · " + Loc.F("sub_programs", _rows.Count);
        if (_state.Settings.AutoCheck && _state.NextCheck is { } n)
            line += " · " + Loc.F("sb_next", n.ToString(n.Date == DateTime.Today ? "HH:mm" : "dd.MM HH:mm"));
        if (_state.Settings.SourceVendors && _state.Report?.VendorsPending == true)
            line = Loc.T("s_vendors") + "…   ·   " + line;
        if (_state.Settings.SourceWinUpdate && _state.Report?.DriversPending == true)
            line = Loc.T("chk_wu") + "…   ·   " + line;
        return line;
    }

    void SetNav(View v, string key, int? count)
    {
        var b = _navButtons[v];
        var sub = v switch
        {
            View.Programs => Loc.F("nav_sub_programs", _rows.Count),
            View.Log => Loc.T("nav_sub_log"),
            View.Settings => Loc.T("nav_sub_settings"),
            _ => Loc.F("nav_sub_about", SelfUpdate.DisplayVersion),
        };
        int n = count ?? 0;
        if (b.Title != Loc.T(key) || b.Sub != sub || b.Badge != n)
        {
            b.Title = Loc.T(key);
            b.Sub = sub;
            b.Badge = n;
            b.Invalidate();
        }
    }

    void RefreshBanner()
    {
        string? text = null;
        Color back = Theme.P.AccentSoft, fore = Theme.IsDark ? Theme.P.Text : Color.FromArgb(14, 60, 120);
        bool button = false;
        if (_state.LastError != null)
        {
            text = _state.LastError;
            back = Theme.P.RedBg; fore = Red;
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
            case View.Programs:
                IEnumerable<ProgramRow> list = RowsFor(_filter);
                foreach (var pr in list.Where(x => Match(x.Name) && !(HasStatusFilter && ActiveHiddenStatuses.Contains(StatusGroup(x))))
                             .OrderBy(x => x.SortGroup)
                             .ThenBy(x => _filter == Filter.Other ? x.Status : default)
                             .ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    var (status, color, dim) = StatusOf(pr);
                    var source = pr.SourceText ?? Choco.SourceName(pr.Item?.Source) ?? (pr.Status == RowStatus.Latest ? "winget" : "");
                    if (pr.App?.Scope == InstallScope.Portable && source.Length == 0) source = Loc.T("scope_Portable");
                    if (pr.Item?.AltSource is { } alt) source += " +" + Choco.SourceName(alt);
                    if (pr.Item != null && _state.Settings.PackageOptions.ContainsKey(pr.Item.Id)) source += " ⚙";
                    // up to date: the latest available version is the installed one
                    var avail = pr.Available.Length == 0 && pr.Status == RowStatus.Latest ? pr.Installed : pr.Available;
                    if (pr.Status is (RowStatus.Store or RowStatus.Retired) && avail.Length == 0) avail = "—";
                    if (_filter == Filter.Other)
                    {
                        dim = false;
                        if (pr.Status == RowStatus.Game) color = Accent;
                    }
                    var row = new ListViewItem(new[] { pr.Name, pr.Installed, avail, status, source, "", "", "" })
                    {
                        Tag = pr,
                        ImageKey = ImageFor(pr.IconKey, pr.Name),
                        UseItemStyleForSubItems = false,
                    };
                    var back = pr.Status is RowStatus.Update or RowStatus.WebUpdate ? Theme.P.Selection.Blend(Theme.P.Panel)
                        : rows.Count % 2 == 1 ? Zebra : Theme.P.Panel;
                    foreach (ListViewItem.ListViewSubItem sub in row.SubItems) { sub.ForeColor = dim ? Gray : ForeColor; sub.BackColor = back; }
                    row.SubItems[3].ForeColor = color;
                    rows.Add(row);
                }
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
        FitProgramColumns();
        bool nothing = _view == View.Programs && _list.Items.Count == 0 && _search.Text.Trim().Length > 0;
        if (nothing)
        {
            var msg = Loc.F("search_none", _search.Text.Trim());
            var link = Loc.T("search_clear");
            _empty.Text = msg + "\n\n" + link;
            _empty.LinkArea = new LinkArea(msg.Length + 2, link.Length);
            _empty.ForeColor = Muted;
            _empty.Font = new Font("Segoe UI", 11f);
        }
        _empty.Visible = nothing;
        if (nothing) _empty.BringToFront();
    }

    /// <summary>Rebuilds the icon list only after a new check brought new icons.</summary>
    void EnsureImages()
    {
        if (_images != null && _imagesVersion == _state.IconsVersion) return;
        int px = LogicalToDeviceUnits(24);   // bigger icons, taller rows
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
        ProgramRow r => r.App?.Key ?? r.Item?.Id ?? r.Name,
        _ => "",
    };

    /// <summary>Text and color of the "Статус" column; dim = the whole row in gray.</summary>
    (string text, Color color, bool dim) StatusOf(ProgramRow r)
    {
        if (r.VersionSkipped)
            return (Loc.F("rs_skipped", r.Available), Gray, true);
        if (r.Status == RowStatus.Update && r.Item is { } it)
        {
            return it.State switch
            {
                UpdState.Available => ("↑ " + Loc.T(r.Major ? "rs_update_major" : "rs_update"), Red, false),
                UpdState.Queued => (Loc.T("st_Queued"), Orange, false),
                UpdState.Waiting => (it.Note.Length > 0 ? it.Note : Loc.T("st_Waiting"), Orange, false),
                UpdState.Running => (Loc.T("st_Running"), Accent, false),
                UpdState.Failed => ("✗ " + (it.Note.Length > 0 ? it.Note : Loc.T("st_Failed")), Red, false),
                UpdState.Done => ("✓ " + Loc.T("st_Done"), Green, false),
                _ => ("", ForeColor, false),
            };
        }
        return r.Status switch
        {
            RowStatus.Latest => ("✓ " + Loc.T("rs_latest"), Green, false),
            RowStatus.WebUpdate when r.App?.Scope == InstallScope.Portable && r.SourceText == Chocolatey.WebSource =>
                ("↑ " + Loc.T("rs_portable_manual"), Red, false),
            RowStatus.WebUpdate when r.StorePage => ("↑ " + Loc.T("store_new"), Red, false),
            RowStatus.WebUpdate => ("↑ " + Loc.T(r.Major ? "rs_web_major" : "rs_web"), Red, false),
            RowStatus.Unknown => (Loc.T("rs_unknown"), Accent, false),
            RowStatus.Abandoned => ("⚠ " + Loc.T("rs_abandoned"), Orange, false),
            RowStatus.SelfUpdate => ("↑ " + Loc.T("rs_self_new"), Orange, false),
            RowStatus.SelfUpdating => (Loc.T("rs_self"), Gray, true),
            RowStatus.Game => (Loc.T("rs_game"), Gray, true),
            RowStatus.Retired => (Loc.T("store_retired"), Orange, false),
            RowStatus.Store when !_state.Settings.SourceMsStore => (Loc.T("store_disabled"), Gray, true),
            RowStatus.Component when r.StorePage && StoreCatalog.IsRealtek(r.App?.PackageFamilyName)
                => (Loc.T("audio_component"), Gray, true),
            RowStatus.Store when r.App?.StoreResult != StoreCheck.NoUpdate && r.App?.CatalogDiagnostic is { } diag =>
                diag switch
                {
                    "metadata" => (Loc.T("store_metadata"), Orange, false),
                    "no-unique-product" => (Loc.T("store_unlisted"), Gray, false),
                    "no-compatible-package" => (Loc.T("store_incompatible"), Gray, false),
                    _ when diag.StartsWith("missing-bundle:") => (Loc.T("store_no_bundle"), Orange, false),
                    _ when diag.StartsWith("older:") => (Loc.T("store_older"), Gray, false),
                    _ when diag.EndsWith(":timeout") => (Loc.T("store_timeout"), Orange, false),
                    _ => (Loc.T("store_error"), Orange, false)
                },
            RowStatus.Store => r.App?.StoreResult switch
            {
                StoreCheck.NoUpdate => ("✓ " + Loc.T("store_none"), Green, false),
                StoreCheck.Failed => ("⚠ " + Loc.T("sb_failed"), Orange, false),
                StoreCheck.Manual => (Loc.T("store_verify"), Accent, false),
                _ => (Loc.T("store_pending"), Gray, true),
            },
            RowStatus.Component => (Loc.T("rs_component"), Gray, true),
            _ => (Loc.T("rs_ignored"), Gray, true),
        };
    }

    List<ProgramRow> SelectedRows() =>
        _list.SelectedItems.Cast<ListViewItem>().Select(r => r.Tag).OfType<ProgramRow>().ToList();

    HashSet<string> SelectedKeys() =>
        _list.SelectedItems.Cast<ListViewItem>().Select(r => KeyOf(r.Tag)).ToHashSet();

    List<UpdateItem> SelectedItems() =>
        SelectedRows().Where(r => r.Status == RowStatus.Update && r.Item != null).Select(r => r.Item!).ToList();

    // ---- row button ----------------------------------------------------------------------

    int _btnColumn = -1;

    bool CanUpdate(UpdateItem it) =>
        _state.IsActionable(it) && !_state.JobRunning && !_state.Checking;

    // ---- checkboxes: choose which updates "Обновить выбранные" installs --------------------

    int _chkColumn = -1;
    /// <summary>Updates the user unticked (new ones are ticked by default).</summary>
    readonly HashSet<string> _unchecked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Programs that update themselves get no box: "Обновить все" leaves them alone.</summary>
    bool Checkable(ProgramRow r) =>
        r.Status == RowStatus.Update && r.Item is { } it && _state.IsActionable(it);

    IEnumerable<UpdateItem> Chosen() => _state.Actionable.Where(i => !_unchecked.Contains(i.Id));

    void ToggleAllChecks()
    {
        var all = _state.Actionable.Select(i => i.Id).ToList();
        if (all.Any(id => !_unchecked.Contains(id))) foreach (var id in all) _unchecked.Add(id);
        else _unchecked.Clear();
        _list.Invalidate();
        UpdateUpdateAllButton();
    }

    void UpdateUpdateAllButton()
    {
        int total = _state.Actionable.Count(), chosen = Chosen().Count();
        _tips.SetToolTip(_btnUpdateAll, chosen == 0 ? Loc.T("tip_update_none")
            : chosen < total ? Loc.F("tip_update_sel", chosen) : Loc.F("tip_update_all", total));
        if (_updBadge != chosen) { _updBadge = chosen; _btnUpdateAll.Invalidate(); }
        bool can = !(_state.Checking || _state.JobRunning) && chosen > 0;
        if (_btnUpdateAll.Enabled != can || _btnUpdateAll.Image == null)
        {
            // active: blue with a white arrow; nothing to install: gray outline
            _btnUpdateAll.Enabled = can;
            _btnUpdateAll.BackColor = can ? Accent : Theme.P.Panel;
            _btnUpdateAll.FlatAppearance.BorderColor = can ? Accent : Theme.P.Border;
            _btnUpdateAll.Image = Theme.Icon("down", LogicalToDeviceUnits(17), can ? Color.White : Theme.P.Gray, 2.2f);
        }
        InvalidateHeader();   // the "tick all" box in the header
    }

    int _moreColumn = -1;
    int _updBadge;
    Font? _pillFont;

    Color RowBack(DrawListViewSubItemEventArgs e) =>
        e.Item != null && e.Item.Selected && _list.Focused ? SystemColors.Highlight : e.SubItem?.BackColor ?? _list.BackColor;

    /// <summary>Every second row is a shade darker.</summary>
    static Color Zebra => Theme.IsDark ? Color.FromArgb(23, 34, 52) : Color.FromArgb(248, 249, 251);

    bool RowSelected(DrawListViewSubItemEventArgs e) => e.Item != null && e.Item.Selected && _list.Focused;

    /// <summary>Our own checkbox: 1 ticked, 0 empty, -1 disabled (gray).</summary>
    void DrawBox(Graphics g, Rectangle cell, int state)
    {
        var p = Theme.P;
        int s = LogicalToDeviceUnits(15);
        var r = new Rectangle(cell.X + (cell.Width - s) / 2, cell.Y + (cell.Height - s) / 2, s, s);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var path = RoundRect(r, LogicalToDeviceUnits(3));
        if (state == 1)
        {
            using (var fill = new SolidBrush(Accent)) g.FillPath(fill, path);
            Theme.Glyph(g, "check", Rectangle.Inflate(r, -1, -1), Color.White, 3f);
        }
        else
        {
            using (var fill = new SolidBrush(p.Panel)) g.FillPath(fill, path);
            var border = state == 0 ? p.Muted : Color.FromArgb(Theme.IsDark ? 120 : 90, p.Gray);
            using var pen = new Pen(border);
            g.DrawPath(pen, path);
        }
    }

    void DrawSubItem(object? sender, DrawListViewSubItemEventArgs e)
    {
        var g = e.Graphics;
        if (e.ColumnIndex == _chkColumn && e.Item?.Tag is ProgramRow cr)
        {
            using (var bg = new SolidBrush(RowBack(e))) g.FillRectangle(bg, e.Bounds);
            if (_filter == Filter.Other) return;
            DrawBox(g, e.Bounds, !Checkable(cr) ? -1 : _unchecked.Contains(cr.Item!.Id) ? 0 : 1);
            return;
        }
        if (e.ColumnIndex == _moreColumn && e.Item?.Tag is ProgramRow)
        {
            using (var bg = new SolidBrush(RowBack(e))) g.FillRectangle(bg, e.Bounds);
            int s = LogicalToDeviceUnits(18);
            var r = new Rectangle(e.Bounds.X + (e.Bounds.Width - s) / 2, e.Bounds.Y + (e.Bounds.Height - s) / 2, s, s);
            Theme.Glyph(g, "dots", r, RowSelected(e) ? SystemColors.HighlightText : Muted, 2f);
            return;
        }
        if (e.ColumnIndex == 3 && _view == View.Programs && e.Item?.Tag is ProgramRow sr)
        {
            // status: red "pill" for an update, colored text for the rest
            using (var bg = new SolidBrush(RowBack(e))) g.FillRectangle(bg, e.Bounds);
            var (text, color, _) = StatusOf(sr);
            bool sel = RowSelected(e);
            bool pill = !sel && text.StartsWith("↑") && color == Red;
            var font = _list.Font;
            if (pill)
            {
                _pillFont ??= new Font("Segoe UI Semibold", _list.Font.Size);
                font = _pillFont;
                int tw = TextRenderer.MeasureText(text, font).Width;
                int h = Math.Min(e.Bounds.Height - 2, LogicalToDeviceUnits(22));
                var pr = new Rectangle(e.Bounds.X + LogicalToDeviceUnits(3), e.Bounds.Y + (e.Bounds.Height - h) / 2,
                    Math.Min(tw + LogicalToDeviceUnits(14), e.Bounds.Width - LogicalToDeviceUnits(6)), h);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using var path = RoundRect(pr, h / 2);
                using var fill = new SolidBrush(Theme.P.RedBg);
                g.FillPath(fill, path);
                TextRenderer.DrawText(g, text, font, pr, Red,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                return;
            }
            var tr = new Rectangle(e.Bounds.X + LogicalToDeviceUnits(6), e.Bounds.Y, e.Bounds.Width - LogicalToDeviceUnits(8), e.Bounds.Height);
            TextRenderer.DrawText(g, text, font, tr, sel ? SystemColors.HighlightText : color,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            return;
        }
        string? webUrl = null;
        UpdateItem? it = null;
        if (e.ColumnIndex == _btnColumn && e.Item?.Tag is ProgramRow pr2)
        {
            if (pr2.Status == RowStatus.Update) it = pr2.Item;
            else if (pr2.ShowStoreButton) webUrl = pr2.StoreUrl;
            else if (pr2.Status == RowStatus.WebUpdate) webUrl = pr2.WebUrl;
        }
        if (it == null && webUrl == null)
        {
            e.DrawDefault = true;
            return;
        }
        using (var bg = new SolidBrush(RowBack(e)))
            g.FillRectangle(bg, e.Bounds);
        if (it != null && !CanUpdate(it)) return;

        // "Обновить" / "Сайт ↗": a small blue outlined button
        int bh = Math.Min(e.Bounds.Height - 4, LogicalToDeviceUnits(24));
        var br = new Rectangle(e.Bounds.X + 6, e.Bounds.Y + (e.Bounds.Height - bh) / 2, e.Bounds.Width - 14, bh);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var path = RoundRect(br, LogicalToDeviceUnits(5)))
        using (var fill = new SolidBrush(Theme.P.Panel))
        using (var pen = new Pen(Accent))
        {
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }
        TextRenderer.DrawText(g, Loc.T(it != null ? "menu_update" : e.Item?.Tag is ProgramRow { ShowStoreButton: true } ? "btn_store" : "btn_site"), _list.Font, br, Accent,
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
        items = items.Intersect(_state.Actionable).ToList();
        if (items.Count == 0) return;
        await _state.StartUpdatesAsync(items, AskClose);
    }

    bool? AskClose(List<string> apps)
    {
        var r = Prompt(Loc.F("ask_close", string.Join("\n", apps.Select(a => "• " + a))),
            Loc.T("ask_close_title"), MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        return r switch { DialogResult.Yes => true, DialogResult.No => false, _ => null };
    }

    /// <summary>Journal: what winget ran and printed for a failed update (double-click or menu).</summary>
    void ShowJournalDetail()
    {
        if (_list.SelectedItems.Count != 1 || _list.SelectedItems[0].Tag is not JournalEntry { Detail.Length: > 0 } j) return;
        var what = j.What.Length > 0 ? Loc.F(j.What, j.Arg) : "";
        Prompt(what + "\r\n\r\n" + j.Detail, j.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    ProgramRow? _modernMenuRow;

    void BuildContextMenu(System.ComponentModel.CancelEventArgs e)
    {
        _menu.Items.Clear();
        var sel = _list.SelectedItems.Cast<ListViewItem>().ToList();
        if (_modernMenuRow == null && sel.Count == 0) { e.Cancel = true; return; }
        if (_modernMenuRow == null && _view == View.Log)
        {
            if (sel.Count != 1 || sel[0].Tag is not JournalEntry { Detail.Length: > 0 } je) { e.Cancel = true; return; }
            _menu.Items.Add(Loc.T("j_detail_show"), null, (_, _) => ShowJournalDetail());
            _menu.Items.Add(Loc.T("j_detail_copy"), null, (_, _) => Clipboard.SetText(je.Name + "\r\n" + je.Detail));
            return;
        }

        var rowsSel = _modernMenuRow is {} row ? new List<ProgramRow>{row} : SelectedRows();
        if (rowsSel.Count == 0) { e.Cancel = true; return; }
        var first = rowsSel[0];
        bool busy = _state.JobRunning || _state.Checking;

        if (first.Item is { } fi)
        {
            var items = rowsSel.Where(r => r.Item != null).Select(r => r.Item!).ToList();
            if (first.Status == RowStatus.Update)
                _menu.Items.Add(Loc.T("menu_update"), null, async (_, _) => await UpdateItems(items)).Enabled = !busy;
            _menu.Items.Add(Loc.T(fi.Ignored ? "menu_unignore" : "menu_ignore"), null,
                (_, _) => { foreach (var i in items) _state.SetIgnored(i, !fi.Ignored); });
            if (fi.Source != WinUpdate.Src)
                _menu.Items.Add(Loc.F("menu_notes", fi.Available), null, async (_, _) => await OpenReleaseNotes(fi));
            if (rowsSel.Count == 1 && fi.AltSource != null)
                _menu.Items.Add(Loc.F("menu_switch_src", Choco.SourceName(fi.AltSource)!, fi.AltAvailable ?? ""), null,
                    (_, _) => _state.SwitchSource(fi)).Enabled = !busy;
            if (fi.Source != Choco.Src && fi.Source != Winget.Store && fi.Source != WinUpdate.Src) // install type / silent / hash are winget's options
                _menu.Items.Add(Loc.T("menu_options"), null, (_, _) =>
                {
                    var cur = _state.Settings.PackageOptions.TryGetValue(fi.Id, out var o) ? o : new PackageOptions();
                    PackageOptions? options;
                    if (_modern != null) options = _modern.Options(fi.Name, cur);
                    else
                    {
                        using var dlg = new OptionsDialog(fi.Name, cur);
                        if (dlg.ShowDialog(this) != DialogResult.OK) return;
                        options = dlg.Result;
                    }
                    if (options == null) return;
                    if (options.IsDefault) _state.Settings.PackageOptions.Remove(fi.Id);
                    else _state.Settings.PackageOptions[fi.Id] = options;
                    _state.Settings.Save();
                    RefreshList();
                });
            bool self = fi.State == UpdState.SelfUpdating;
            _menu.Items.Add(Loc.T(self ? "menu_self_off" : "menu_self_on"), null,
                (_, _) => { foreach (var i in items) _state.SetSelfUpdating(i, !self); });
            _menu.Items.Add(Loc.T("menu_copy_id"), null, (_, _) => Clipboard.SetText(string.Join("\n", items.Select(i => i.Id))));
        }
        else if (first.App is { } app)
        {
            var apps = rowsSel.Where(r => r.Item == null && r.App != null).Select(r => r.App!).ToList();
            bool ignored = _state.IsAppIgnored(app);
            _menu.Items.Add(Loc.T(ignored ? "menu_unignore" : "menu_ignore"), null, (_, _) => _state.SetAppIgnored(apps, !ignored));
            if (!app.SupportEnded && !_state.Settings.Mappings.ContainsKey(app.Name) && app.Scope != InstallScope.Store &&
                first.SourceText != AppState.NvidiaSource)
            {
                if (!app.Recognized) _menu.Items.Add(Loc.T("menu_find"), null, async (_, _) => await FindInWinget(app)).Enabled = !busy;
                bool has = _state.Settings.CustomSources.TryGetValue(app.Name, out var curSrc);
                string? suggestion = null;
                if (!has && !ignored && _state.Settings.SourceVendors && app.VendorKey == null)
                {
                    suggestion = CustomSources.SuggestUrl(app.SuggestedUrl);
                    if (suggestion == null && _state.Settings.SourceWeb &&
                        _state.Web.TryGetValue(app.Name, out var web) && web.Id.Length > 0 &&
                        !web.Url.StartsWith("https://community.chocolatey.org/", StringComparison.OrdinalIgnoreCase))
                        suggestion = CustomSources.SuggestUrl(web.Url);
                }
                bool discover = !has && suggestion == null && !ignored && app.VendorKey == null &&
                    _state.Settings.SourceVendors && _state.Settings.SourceWinget;
                _menu.Items.Add(Loc.T(has ? "menu_source_edit" : suggestion != null ? "src_suggest" :
                    discover ? "src_discover" : "menu_source"), null, async (_, _) =>
                {
                    app.SuggestionProvider = app.SuggestedUrl != null ? Loc.T("src_registry") : "Chocolatey";
                    if (discover)
                    {
                        UseWaitCursor = true;
                        try { suggestion = await Winget.PublisherSiteAsync(app); }
                        finally { if (!IsDisposed) UseWaitCursor = false; }
                        if (IsDisposed || _state.Checking || _state.JobRunning) return;
                        app.SuggestionProvider = "winget";
                    }
                    CustomSource? source;
                    if (_modern != null)
                    {
                        if (!_modern.EditSource(app, curSrc, suggestion, out source)) return;
                    }
                    else
                    {
                        using var dlg = new SourceDialog(app, curSrc, suggestion);
                        if (dlg.ShowDialog(this) != DialogResult.OK) return;
                        source = dlg.Removed ? null : dlg.Result;
                    }
                    UseWaitCursor = true;
                    try { await _state.SetCustomSource(app, source); }
                    finally { UseWaitCursor = false; }
                }).Enabled = !busy;
            }
        }

        if (first.Available.Length > 0 && (first.VersionSkipped ||
            first.Status is RowStatus.Update or RowStatus.WebUpdate or RowStatus.SelfUpdate))
            _menu.Items.Add(Loc.F(first.VersionSkipped ? "menu_unskip" : "menu_skip", first.Available), null,
                (_, _) => _state.SetSkipped(rowsSel, !first.VersionSkipped)).Enabled = !busy;

        if (rowsSel.Count == 1 && _state.ChocoInstallId(first) is { } chocoId)
            _menu.Items.Add(Loc.F("menu_choco_install", first.Available), null, async (_, _) =>
            {
                var ask = Prompt(Loc.F("choco_install_ask", first.Name, chocoId, first.Available), Loc.T("app_title"),
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                if (ask == DialogResult.Yes) await _state.InstallViaChocoAsync(first, chocoId, AskClose);
            }).Enabled = !busy;
        if (first.DownloadUrl is { } dlUrl)
            _menu.Items.Add(Loc.T("menu_nv_download"), null, (_, _) => SelfUpdate.OpenUrl(dlUrl));
        bool selfUpdating = first.Status is RowStatus.SelfUpdate or RowStatus.SelfUpdating ||
            (first.Item is { } item ? _state.IsSelfUpdating(item.Id, item.Name) : Classifier.IsSelfUpdatingName(first.Name));
        if (rowsSel.Count == 1 && selfUpdating && first.HasStoreLink)
            _menu.Items.Add(Loc.T("menu_check_store"), null, (_, _) => SelfUpdate.OpenUrl(first.StoreUrl));
        else if (first.StorePage || first.Item?.Source == Winget.Store)
            _menu.Items.Add(Loc.T("menu_store"), null, (_, _) => SelfUpdate.OpenUrl(first.StoreUrl));
        if (first.Website is { } siteUrl)
            _menu.Items.Add(Loc.T(first.SourceText == AppState.NvidiaSource ? "menu_nv_page" : "menu_site"), null, (_, _) => SelfUpdate.OpenUrl(siteUrl));
        if (first.StorePage)
            _menu.Items.Add(Loc.T("store_library"), null, (_, _) => SelfUpdate.OpenUrl("ms-windows-store://downloadsandupdates"));
        var checkable = rowsSel.Where(r => r.App?.IsWingetSource != true && (r.Item != null || r.App?.SupportEnded != true)).ToList();
        if (checkable.Count == 1)
            _menu.Items.Add(Loc.T("menu_check_one"), null, async (_, _) => await CheckOne(checkable[0])).Enabled = !busy;
        else if (checkable.Count > 1)
            _menu.Items.Add(Loc.F("menu_check_many", checkable.Count), null, async (_, _) => await CheckMany(checkable)).Enabled = !busy;
        var removable = rowsSel.Where(x => x.App != null && Uninstaller.CanUninstall(x.App)).Select(x => x.App!).ToList();
        if (rowsSel.Count > 1 && removable.Count > 1)
        {
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(Loc.F("menu_uninstall_many", removable.Count), null, async (_, _) => await UninstallMany(removable)).Enabled = !busy;
        }
        var a0 = first.App;
        if (a0 != null && _state.Settings.Mappings.TryGetValue(a0.Name, out var mappedId))
            _menu.Items.Add(Loc.F("menu_unmap", mappedId), null, async (_, _) =>
            {
                _state.SetMapping(a0, null);
                await _tray.RunCheck();
            }).Enabled = !busy;
        if (a0 != null && rowsSel.Count == 1 && Uninstaller.CanUninstall(a0))
        {
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(Loc.T("menu_uninstall"), null, async (_, _) => await UninstallApp(a0)).Enabled = !busy;
        }
        if (a0 != null && !string.IsNullOrEmpty(a0.InstallLocation) && Directory.Exists(a0.InstallLocation))
            _menu.Items.Add(Loc.T("menu_open_folder"), null, (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{a0.InstallLocation}\"")); } catch { }
            });
        if (_menu.Items.Count == 0) e.Cancel = true;
    }

    async Task OpenReleaseNotes(UpdateItem it)
    {
        UseWaitCursor = true;
        string? url = null;
        if (it.Source == Choco.Src) url = Choco.PackageUrl(it.Id); // the package page lists what changed
        else try { url = await Winget.ReleaseNotesUrlAsync(it.Id); } catch { }
        finally { UseWaitCursor = false; }
        if (url != null) SelfUpdate.OpenUrl(url);
        else Prompt(Loc.F("notes_none", it.Name), Loc.T("app_title"), MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    /// <summary>Runs the program's own uninstaller, then refreshes the list.</summary>
    /// <summary>Program card for the selected row (double-click or Enter), with its update history.</summary>
    async Task OpenCard()
    {
        if (_view != View.Programs || SelectedRows() is not { Count: 1 } one) return;
        await OpenCard(one[0]);
    }

    async Task OpenCard(ProgramRow r)
    {
        var (status, _, _) = StatusOf(r);
        Image? img = r.IconKey != null && _state.IconsByKey.TryGetValue(r.IconKey, out var b) ? b : null;
        bool can = Checkable(r) && !_state.JobRunning && !_state.Checking;
        var names = new[] { r.Name, r.Item?.Name ?? "" }.Where(n => n.Length > 0).ToList();
        var past = Journal.Load()
            .Where(j => names.Any(n => j.Name.Equals(n, StringComparison.OrdinalIgnoreCase) || Scanner.SameApp(j.Name, n)))
            .Take(15).ToList();
        var history = "";
        if (past.Count > 0)
        {
            var sb = new System.Text.StringBuilder(Loc.T("card_history") + "\r\n");
            foreach (var j in past)
            {
                var ver = j.From.Length > 0 || j.To.Length > 0 ? $"{(j.From.Length > 0 ? j.From : "?")} → {j.To}   " : "";
                sb.Append($"  {j.Time:dd.MM.yyyy HH:mm}   {ver}{Loc.T(j.Ok ? "res_ok" : "res_fail")}   ({j.Method})\r\n");
            }
            history = sb + "\r\n";
        }
        if (_modern != null)
        {
            if (_modern.Card(r, history, can) && r.Item != null) await UpdateItems(new() { r.Item });
            return;
        }
        using var card = new ProgramCard(r, img, status, can, history);
        card.ShowDialog(this);
        if (card.UpdateRequested && r.Item != null) await UpdateItems(new List<UpdateItem> { r.Item });
    }

    /// <summary>Uninstalls several selected programs one after another.</summary>
    async Task UninstallMany(List<InstalledApp> apps)
    {
        var r = Prompt(Loc.F("uninstall_many_ask", apps.Count, string.Join("\n", apps.Take(15).Select(a => "• " + a.Name))),
            Loc.T("app_title"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (r != DialogResult.Yes) return;
        foreach (var app in apps)
        {
            try
            {
                using var p = Uninstaller.Start(app);
                if (p != null) await p.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(30));
            }
            catch { }
        }
        await Task.Delay(3000);
        if (await _state.QuickRescanAsync(force: true)) await _tray.RunCheck();
    }

    /// <summary>"Проверить обновление" for several selected programs, one by one.</summary>
    Task CheckMany(List<ProgramRow> rows)
    {
        if (_modern != null) { _modern.CheckPrograms(rows); RefreshAll(); return Task.CompletedTask; }
        using var dlg = new CheckDialog(Loc.T("app_title"), Loc.F("one_checking", rows[0].Name), async report =>
        {
            int found = 0;
            foreach (var r in rows)
            {
                report(Loc.F("one_checking", r.Name));
                var (text, f) = await _state.CheckOneAsync(r);
                if (f && text.Length > 0) found++;
            }
            return (Loc.F("many_checked", rows.Count, found), found > 0);
        }, marks: true);
        dlg.ShowDialog(this);
        RefreshAll();
        return Task.CompletedTask;
    }

    async Task UninstallApp(InstalledApp app)
    {
        var r = Prompt(Loc.F("uninstall_ask", app.Name), Loc.T("app_title"),
            MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (r != DialogResult.Yes) return;
        System.Diagnostics.Process? p;
        try { p = Uninstaller.Start(app); }
        catch (Exception ex)
        {
            Prompt(Loc.F("uninstall_fail", app.Name, ex.Message), Loc.T("app_title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (p == null) return;
        using (p)
        {
            try { await p.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(30)); } catch { }
        }
        await Task.Delay(3000); // some uninstallers finish in a child process
        if (await _state.QuickRescanAsync(force: true)) await _tray.RunCheck();
    }

    /// <summary>"Найти в winget…": search by name, let the user pick the package, then check it.</summary>
    async Task FindInWinget(InstalledApp app)
    {
        var query = Classifier.SearchName(app.Name);
        UseWaitCursor = true;
        _sub.Text = Loc.F("map_searching", query);
        List<WingetEntry> found;
        try { found = await Winget.SearchAsync(query); }
        catch { found = new(); }
        finally { UseWaitCursor = false; RefreshAll(); }

        if (found.Count == 0)
        {
            Prompt(Loc.F("map_none", query), Loc.T("map_title"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        string? selected;
        if (_modern != null) selected = _modern.Map(app, found);
        else
        {
            using var dlg = new MapDialog(app, found);
            selected = dlg.ShowDialog(this) == DialogResult.OK ? dlg.SelectedId : null;
        }
        if (selected != null)
        {
            _state.SetMapping(app, selected);
            await _tray.RunCheck();
        }
    }

    bool _selfUpdating;
    internal bool UpdatingDsu => _selfUpdating;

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
            ModernProgress();
        }
        Show(0);
        try
        {
            if (await SelfUpdate.ApplyAsync(rel, t => Show(t.Stage == SelfUpdate.Phase.Download ? Math.Max(0,t.Percent) : -1)))
            {
                await Task.Delay(1200); // let the user read "restarting"
                _selfUpdating = false;
                _tray.ExitApp();
                return;
            }
        }
        catch (Exception ex)
        {
            Prompt(Loc.F("self_fail", ex.Message), Loc.T("app_title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        _selfUpdating = false;
        _modern?.RefreshPage();
        _bannerButton.Enabled = true;
        UpdateProgress();
    }

    // ---- settings -------------------------------------------------------------------------

    void BuildSettings()
    {
        var parent = _settings.Parent;
        bool visible = _settings.Visible;
        var s = _state.Settings;
        var page = new SettingsPage { Visible = visible, Dock = DockStyle.Fill, BackColor = Theme.P.Bg };
        int W(int px) => LogicalToDeviceUnits(px);

        ComboBox Combo(int width, string[] items, int sel, Action<int> changed)
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = W(width) };
            c.Items.AddRange(items.Cast<object>().ToArray());
            c.SelectedIndex = Math.Clamp(sel, 0, items.Length - 1);
            c.SelectedIndexChanged += (_, _) => changed(c.SelectedIndex);
            return c;
        }
        SRow Tog(string title, string? sub, bool value, Action<bool> set)
        {
            var t = new ToggleSwitch { Checked = value };
            t.CheckedChanged += (_, _) => { set(t.Checked); s.Save(); };
            return new SRow(title, sub, t);
        }
        Button Btn(string text, Action click, bool first = false)
        {
            var b = new Button { Text = text };
            StyleButton(b, false);
            if (first) b.Margin = new Padding(0);
            b.Click += (_, _) => click();
            return b;
        }

        // ---- appearance
        var look = new SettingsCard(Loc.T("sc_look"), "grid", Color.FromArgb(124, 58, 237), Color.FromArgb(239, 231, 253));
        var themeKeys = new[] { "system", "light", "dark" };
        var themeNames = new[] { Loc.T("theme_system"), Loc.T("theme_light"), Loc.T("theme_dark") };
        bool WouldBeDark(string k) => k == "dark" || (k == "system" && Theme.WindowsAppsDark());
        var restartBtn = Btn(Loc.T("btn_restart"), Restart, first: true);
        var restartRow = new SRow(Loc.T("theme_restart"), null, restartBtn) { Shown = WouldBeDark(s.Theme) != Theme.IsDark };
        restartRow.Title.ForeColor = Orange;
        look.Add(new SRow(Loc.T("set_lang"), null, Combo(190, new[] { "English", "Română", "Русский" }, Loc.Lang switch { "en" => 0, "ro" => 1, _ => 2 }, i =>
        {
            var l = i switch { 0 => "en", 1 => "ro", _ => "ru" };
            if (l != Loc.Lang) BeginInvoke(new Action(() => SetLanguage(l)));
        })));
        look.Add(new SRow(Loc.T("set_theme"), null, Combo(190, themeNames, Math.Max(0, Array.IndexOf(themeKeys, s.Theme)), i =>
        {
            s.Theme = themeKeys[i];
            s.Save();
            restartRow.Shown = WouldBeDark(s.Theme) != Theme.IsDark;
            page.Relayout();
        })));
        look.Add(restartRow);
        look.Add(new SRow(Loc.T("set_navcolor"), null) { NoLine = true });
        var tiles = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0), BackColor = Theme.P.Panel, Tag = "center" };
        foreach (var key in Theme.NavKeys)
        {
            var k = key;
            var tile = new NavColorTile
            {
                Style = Theme.Nav(k),
                Label = Loc.T("navc_" + k),
                Selected = s.NavColor == k,
                Size = new Size(W(104), W(96)),
                Margin = new Padding(0, 0, W(8), W(8)),
            };
            tile.Click += (_, _) =>
            {
                s.NavColor = k;
                s.Save();
                ApplyNavColor();
                foreach (var t in tiles.Controls.OfType<NavColorTile>()) { t.Selected = t == tile; t.Invalidate(); }
            };
            tiles.Controls.Add(tile);
        }
        look.Add(tiles);
        // ---- checking
        var chk = new SettingsCard(Loc.T("sc_check"), "refresh", Color.FromArgb(15, 98, 201), Color.FromArgb(226, 236, 251));
        var interval = new NumericUpDown { Minimum = 1, Maximum = 168, Value = Math.Clamp(s.CheckIntervalHours, 1, 168), Width = W(72), Enabled = s.AutoCheck };
        interval.ValueChanged += (_, _) => { s.CheckIntervalHours = (int)interval.Value; s.Save(); _tray.Reschedule(); };
        var intervalRow = new SRow(Loc.T("s_interval"), null, interval);
        intervalRow.Dim(!s.AutoCheck);
        chk.Add(Tog(Loc.T("s_auto"), Loc.T("auto_hint"), s.AutoCheck, v =>
        {
            s.AutoCheck = v;
            interval.Enabled = v;
            intervalRow.Dim(!v);
            _tray.Reschedule();
        }));
        chk.Add(intervalRow);
        chk.Add(Tog(Loc.T("at_start"), Loc.T("at_start_hint"), s.CheckAtStartup, v => s.CheckAtStartup = v));
        chk.Add(Tog(Loc.T("set_notify"), null, s.NotifyOnUpdates, v => s.NotifyOnUpdates = v));
        chk.Add(Tog(Loc.T("set_autostart"), null, s.AutoStart, v => { s.AutoStart = v; Settings.ApplyAutoStart(v); }));
        var closeKeys = new[] { "ask", "exit" };
        chk.Add(new SRow(Loc.T("set_close"), null, Combo(230, new[] { Loc.T("set_close_ask"), Loc.T("set_close_exit") },
            Math.Max(0, Array.IndexOf(closeKeys, s.CloseAction)), i => { s.CloseAction = closeKeys[i]; s.Save(); })));
        chk.Add(Tog(Loc.T("set_shortcuts"), null, s.DeleteNewShortcuts, v => s.DeleteNewShortcuts = v));

        // ---- DSU updates
        var self = new SettingsCard(Loc.T("sc_selfupd"), "down", Color.FromArgb(13, 122, 62), Color.FromArgb(215, 241, 225));
        self.Add(Tog(Loc.T("s_selfupd"), null, s.CheckSelfUpdate, v => s.CheckSelfUpdate = v));
        self.Add(Tog(Loc.T("s_test"), null, s.TestBuilds, v => s.TestBuilds = v));
        var selfRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0), BackColor = Theme.P.Panel };
        var selfLbl = new Label { AutoSize = true, ForeColor = Muted, Margin = new Padding(W(12), W(9), 0, 0), Text = _state.SelfStatus };
        var selfBtn = Btn(Loc.T("sd_now"), async () =>
        {
            using var dlg = new CheckDialog(Loc.T("app_title"), Loc.T("self_checking"), async _ =>
            {
                bool found = await _state.CheckSelfAsync();
                return (_state.SelfStatus, found);
            }, Loc.T("btn_self_update"));
            dlg.ShowDialog(this);
            selfLbl.Text = _state.SelfStatus;
            if (dlg.ActionRequested) await ApplySelfUpdate();
        }, first: true);
        selfRow.Controls.Add(selfBtn);
        selfRow.Controls.Add(selfLbl);
        self.Add(selfRow, 12);

        // ---- sources
        var src = new SettingsCard(Loc.T("set_sources"), "search", Color.FromArgb(194, 65, 12), Color.FromArgb(255, 237, 213));
        var srcNote = new SRow(Loc.T("src_applied"), null) { Shown = false, NoLine = true };
        srcNote.Title.ForeColor = Orange;
        void Applied() { srcNote.Shown = true; page.Relayout(); }

        var wgRow = Tog(Loc.T("s_winget"), _wingetStatus ?? Loc.T("s_winget_d"), s.SourceWinget, v => { s.SourceWinget = v; Applied(); });
        _wgLabel = wgRow.Sub;
        src.Add(wgRow);
        src.Add(Tog(Loc.T("s_store"), Loc.T("s_store_d"), s.SourceMsStore, v => { s.SourceMsStore = v; Applied(); }));
        var chocoExe = Choco.FindExe();
        var chocoRow = Tog(Loc.T("s_choco"), chocoExe == null ? Loc.T("s_choco_none") : (_chocoStatus ?? "Chocolatey…"),
            s.SourceChoco && chocoExe != null, v => { s.SourceChoco = v; Applied(); });
        if (chocoExe == null)
        {
            chocoRow.Switch!.Enabled = false;
            chocoRow.Dim(true);
            int dot = chocoRow.Sub.Text.IndexOf('·');
            if (dot >= 0) chocoRow.Sub.LinkArea = new LinkArea(dot + 2, chocoRow.Sub.Text.Length - dot - 2);
            chocoRow.Sub.LinkClicked += (_, _) => SelfUpdate.OpenUrl("https://chocolatey.org/install");
        }
        else
        {
            _chocoLabel = chocoRow.Sub;
            if (_chocoStatus == null)
                _ = Task.Run(async () =>
                {
                    // once per session: a single "choco --version"
                    var ver = await Choco.GetVersionAsync();
                    _chocoStatus = Loc.F("src_choco_ver", ver ?? "?", chocoExe);
                    try
                    {
                        if (!IsDisposed && IsHandleCreated)
                            BeginInvoke(new Action(() => { if (_chocoLabel != null) _chocoLabel.Text = _chocoStatus; }));
                    }
                    catch { }
                });
        }
        src.Add(chocoRow);
        src.Add(Tog(Loc.T("s_vendors"), Loc.T("src_vendors"), s.SourceVendors, v => { s.SourceVendors = v; Applied(); }));
        src.Add(Tog(Loc.T("s_web"), Loc.T("s_web_d"), s.SourceWeb, v => { s.SourceWeb = v; Applied(); }));
        src.Add(Tog(Loc.T("s_wu"), Loc.T("s_wu_d"), s.SourceWinUpdate, v => { s.SourceWinUpdate = v; Applied(); }));
        var studioRow = Tog(Loc.T("s_studio"), Loc.T("s_studio_d"), s.NvidiaStudio, v => { s.NvidiaStudio = v; Applied(); });
        studioRow.Switch!.Enabled = s.SourceNvidia;
        studioRow.Dim(!s.SourceNvidia);
        src.Add(Tog(Loc.T("s_nv"), Loc.T("s_nv_d"), s.SourceNvidia, v =>
        {
            s.SourceNvidia = v;
            studioRow.Switch!.Enabled = v;
            studioRow.Dim(!v);
            Applied();
        }));
        src.Add(studioRow);
        src.Add(srcNote);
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

        // ---- portable folders
        var port = new SettingsCard(Loc.T("set_portable"), "doc", Color.FromArgb(15, 118, 110), Color.FromArgb(204, 251, 241));
        var folders = new ListBox { Height = W(64), IntegralHeight = false };
        folders.Items.AddRange(s.PortableFolders.Cast<object>().ToArray());
        port.Add(folders, 6);
        var fRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0), BackColor = Theme.P.Panel };
        fRow.Controls.Add(Btn(Loc.T("btn_add"), () =>
        {
            using var dlg = new FolderBrowserDialog { UseDescriptionForTitle = true, Description = Loc.T("set_portable") };
            if (dlg.ShowDialog(this) == DialogResult.OK && !s.PortableFolders.Contains(dlg.SelectedPath, StringComparer.OrdinalIgnoreCase))
            {
                s.PortableFolders.Add(dlg.SelectedPath);
                folders.Items.Add(dlg.SelectedPath);
                s.Save();
                _ = _state.RefreshPortableAsync();
            }
        }, first: true));
        fRow.Controls.Add(Btn(Loc.T("btn_remove"), () =>
        {
            if (folders.SelectedItem is string f)
            {
                s.PortableFolders.Remove(f);
                folders.Items.Remove(f);
                s.Save();
                _ = _state.RefreshPortableAsync();
            }
        }));
        port.Add(fRow, 10);

        // ---- bundles: save the list of programs / install from a list (another PC, new Windows)
        var bun = new SettingsCard(Loc.T("set_bundles"), "info", Color.FromArgb(190, 24, 93), Color.FromArgb(252, 231, 243));
        bun.Add(new Label { Text = Loc.T("set_bundles_hint"), ForeColor = Muted, UseMnemonic = false }, 2);
        var bRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0), BackColor = Theme.P.Panel };
        bRow.Controls.Add(Btn(Loc.T("bundle_export"), async () => await ExportBundle(), first: true));
        bRow.Controls.Add(Btn(Loc.T("bundle_import"), async () => await ImportBundle()));
        bun.Add(bRow, 10);

        // ---- where the data lives
        var data = new SettingsCard(Loc.T("sc_data"), "folder", Color.FromArgb(71, 85, 105), Color.FromArgb(232, 236, 242));
        data.Add(new Label { Text = Loc.T("sd_hint"), ForeColor = Muted, UseMnemonic = false }, 2);
        data.Add(new Label
        {
            Text = Settings.DataDir,
            UseMnemonic = false,
            Font = new Font("Consolas", 9.5f),
            BackColor = Theme.P.Hover,
            ForeColor = Theme.P.Text,
            Padding = new Padding(W(10), W(8), W(10), W(8)),
        }, 10);
        var dRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0), BackColor = Theme.P.Panel };
        dRow.Controls.Add(Btn(Loc.T("sd_open"), OpenDataFolder, first: true));
        dRow.Controls.Add(Btn(Loc.T("sd_copy"), CopyDataPath));
        data.Add(dRow, 10);

        page.Left.AddRange(new[] { look, chk, self, bun });
        page.Right.AddRange(new[] { src, port, data });
        page.AddCards();

        Theme.Apply(page);
        if (parent != null)
        {
            int idx = parent.Controls.GetChildIndex(_settings);
            parent.Controls.Remove(_settings);
            _settings.Dispose();
            page.Dock = DockStyle.Fill;
            parent.Controls.Add(page);
            parent.Controls.SetChildIndex(page, idx);
        }
        _settings = page;
        page.Relayout();
    }

    /// <summary>"О программе": what DSU is, who made it, version, links.</summary>
    void BuildAbout()
    {
        var parent = _about.Parent;
        bool visible = _about.Visible;
        var p = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(4, 12, 4, 8),
            Visible = visible,
        };

        var head = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 14) };
        var logo = new PictureBox
        {
            Image = Icons.Logo ?? (Icon != null ? new Icon(Icon, 64, 64).ToBitmap() : null),
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(LogicalToDeviceUnits(88), LogicalToDeviceUnits(88)),
            Margin = new Padding(0, 0, 16, 0),
        };
        var names = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        names.Controls.Add(new Label { Text = "DC Software Updater", AutoSize = true, Font = new Font("Segoe UI Semibold", 16f) });
        names.Controls.Add(new Label { Text = Loc.F("set_version", SelfUpdate.DisplayVersion), AutoSize = true, ForeColor = Muted, Margin = new Padding(3, 2, 0, 0) });
        head.Controls.Add(logo);
        head.Controls.Add(names);
        p.Controls.Add(head);

        Label Para(string t, bool bold = false, int top = 4) => new()
        {
            Text = t,
            AutoSize = true,
            MaximumSize = new Size(LogicalToDeviceUnits(620), 0),
            Margin = new Padding(0, top, 0, 0),
            Font = bold ? new Font("Segoe UI Semibold", 9.75f) : Font,
        };
        p.Controls.Add(Para(Loc.T("about_what")));
        p.Controls.Add(Para(Loc.T("about_shortcuts"), bold: true, top: 18));
        foreach (var (keys, action) in new[] { ("F5", "check"), ("Ctrl + F", "find"), ("Ctrl + U", "update"),
            ("Enter", "open"), ("Delete", "ignore"), ("Esc", "clear") })
            p.Controls.Add(Para(keys + "   —   " + Loc.T("shortcut_" + action)));
        p.Controls.Add(Para(Loc.T("about_author_h"), bold: true, top: 18));
        p.Controls.Add(Para(Loc.T("about_author")));
        p.Controls.Add(Para(Loc.T("about_ai_h"), bold: true, top: 14));
        p.Controls.Add(Para(Loc.T("about_ai")));

        LinkLabel Link(string text, string url)
        {
            var l = new LinkLabel { Text = text, AutoSize = true, Margin = new Padding(0, 6, 0, 0), LinkColor = Accent };
            l.LinkClicked += (_, _) => SelfUpdate.OpenUrl(url);
            return l;
        }
        p.Controls.Add(Para(Loc.T("about_links_h"), bold: true, top: 18));
        p.Controls.Add(Link("github.com/dimexmd/DSU", "https://github.com/dimexmd/DSU"));
        p.Controls.Add(Link(Loc.T("about_releases"), "https://github.com/dimexmd/DSU/releases"));
        p.Controls.Add(Link("claude.ai", "https://claude.ai"));
        p.Controls.Add(new Label { Text = "© 2026 DIMEX · Chișinău", AutoSize = true, ForeColor = Muted, Margin = new Padding(0, 22, 0, 0) });

        Theme.Apply(p);
        if (parent != null)
        {
            int idx = parent.Controls.GetChildIndex(_about);
            parent.Controls.Remove(_about);
            _about.Dispose();
            parent.Controls.Add(p);
            parent.Controls.SetChildIndex(p, idx);
        }
        _about = p;
    }

    /// <summary>Starts a new DSU (it waits for this one to close) and exits — for the theme change.</summary>
    void Restart()
    {
        try
        {
            var exe = Environment.ProcessPath ?? Application.ExecutablePath;
            SaveWindow();
            Process.Start(new ProcessStartInfo(exe, "--restart") { UseShellExecute = false });
            _tray.ExitApp();
        }
        catch (Exception ex)
        {
            Prompt(ex.Message, Loc.T("app_title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    void OpenDataFolder()
    {
        try
        {
            Directory.CreateDirectory(Settings.DataDir);
            Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute=false, ArgumentList={ Settings.DataDir } });
        }
        catch (Exception ex) { Prompt(ex.Message,Loc.T("app_title"),MessageBoxButtons.OK,MessageBoxIcon.Warning); }
    }

    void CopyDataPath()
    {
        try { Clipboard.SetText(Settings.DataDir); }
        catch (Exception ex) { Prompt(ex.Message,Loc.T("app_title"),MessageBoxButtons.OK,MessageBoxIcon.Warning); }
    }

    async Task ExportBundle()
    {
        using var dlg = new SaveFileDialog
        {
            Filter = Loc.T("bundle_filter"),
            FileName = $"DSU-{Environment.MachineName}-{DateTime.Now:yyyy-MM-dd}.json",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        UseWaitCursor = true;
        try
        {
            var (code, _) = await Winget.ExportAsync(dlg.FileName);
            int n = File.Exists(dlg.FileName) ? Winget.ReadBundle(dlg.FileName).Count : 0;
            Prompt(n > 0 ? Loc.F("bundle_saved", n, dlg.FileName) : Loc.F("bundle_fail", code),
                Loc.T("app_title"), MessageBoxButtons.OK, n > 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
        finally { UseWaitCursor = false; }
    }

    async Task ImportBundle()
    {
        using var dlg = new OpenFileDialog { Filter = Loc.T("bundle_filter") };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        List<(string id, string source)> all;
        try { all = Winget.ReadBundle(dlg.FileName); }
        catch (Exception ex)
        {
            Prompt(Loc.F("bundle_bad", ex.Message), Loc.T("app_title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        UseWaitCursor = true;
        HashSet<string> have;
        try { have = new HashSet<string>(await _state.InstalledIdsAsync(), StringComparer.OrdinalIgnoreCase); }
        finally { UseWaitCursor = false; }
        var missing = all.Where(p => !have.Contains(p.id)).ToList();
        if (missing.Count == 0)
        {
            Prompt(Loc.T("bundle_all_here"), Loc.T("app_title"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        List<(string id, string source)> selected;
        if (_modern != null) selected = _modern.Bundle(missing, all.Count - missing.Count);
        else
        {
            using var pick = new BundleDialog(missing, all.Count - missing.Count);
            if (pick.ShowDialog(this) != DialogResult.OK) return;
            selected = pick.Selected;
        }
        if (selected.Count == 0) return;
        ShowView(View.Programs);
        await _state.InstallFromBundleAsync(selected, AskClose);
    }


}

/// <summary>ListView without flicker.</summary>
public sealed class BufferedListView : ListView
{
    public BufferedListView() { DoubleBuffered = true; }
}

/// <summary>A card at the top of the list: icon in a circle, a number, a caption. Click = filter.</summary>
public sealed class StatCard : Control
{
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Glyph { get; set; } = "";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Number { get; set; } = "";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Caption { get; set; } = "";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Color IconColor { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Color IconBack { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Active { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Color CardBack { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Color CardEdge { get; set; }
    bool _hover;

    public StatCard()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        SetStyle(ControlStyles.StandardDoubleClick, false);   // every click is a click
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    static System.Drawing.Drawing2D.GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new System.Drawing.Drawing2D.GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.P;
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? p.Bg);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float k = DeviceDpi / 96f;
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var path = Round(r, 9 * k))
        {
            var back = CardBack.IsEmpty ? p.Panel : CardBack;
            if (_hover && !Active) back = ControlPaint.Light(back, Theme.IsDark ? 0.1f : 0.5f);
            using var fill = new SolidBrush(back);
            g.FillPath(fill, path);
            using var pen = new Pen(Active ? p.Accent : CardEdge.IsEmpty ? p.Border : CardEdge, Active ? 2f * k : 1f);
            g.DrawPath(pen, path);
        }
        bool compact = Width < 225 * k;
        int tx = (int)(5 * k);
        if (!compact)
        {
            int d = (int)(40 * k);
            var c = new Rectangle((int)(14 * k), (Height - d) / 2, d, d);
            using var b = new SolidBrush(IconBack);
            g.FillEllipse(b, c);
            int gs = (int)(20 * k);
            Theme.Glyph(g, Glyph, new Rectangle(c.X + (d - gs) / 2, c.Y + (d - gs) / 2, gs, gs), IconColor, 2.2f);
            tx = c.Right + (int)(12 * k);
        }
        using var big = new Font("Segoe UI Semibold", 15f);
        using var small = new Font("Segoe UI", Width < 150 * k ? 8.25f : 9.25f);
        int hBig = TextRenderer.MeasureText("0", big).Height, hSmall = TextRenderer.MeasureText("A", small).Height;
        bool wrap = compact && TextRenderer.MeasureText(Caption, small).Width > Width - 2 * tx;
        int top = Math.Max(0, (Height - hBig - (wrap ? 2 : 1) * hSmall + (int)(2 * k)) / 2);
        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        TextRenderer.DrawText(g, Number, big, new Rectangle(tx, top, Width - tx - (int)(8 * k), hBig), IconColor, flags);
        int y = top + hBig - (int)(2 * k);
        if (wrap) flags |= TextFormatFlags.WordBreak;
        TextRenderer.DrawText(g, Caption, small, new Rectangle(tx, y, Width - tx - (int)(5 * k), Height - y), p.Muted, flags);
    }
}

/// <summary>Left menu background: a vertical gradient in the chosen color.</summary>
public sealed class NavPanel : Panel
{
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Theme.NavStyle? Style { get; set; }

    public NavPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (Style == null || ClientRectangle.Height <= 0) { base.OnPaintBackground(e); return; }
        using var b = new System.Drawing.Drawing2D.LinearGradientBrush(ClientRectangle, Style.Top, Style.Bottom, 90f);
        e.Graphics.FillRectangle(b, ClientRectangle);
    }
}

/// <summary>A menu item: icon in a circle, a title, a small line under it, a red counter.</summary>
public sealed class NavCapsule : Control
{
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Theme.NavStyle? Style { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Glyph { get; set; } = "";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Title { get; set; } = "";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Sub { get; set; } = "";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Badge { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Selected { get; set; }
    bool _hover;

    public NavCapsule()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        SetStyle(ControlStyles.StandardDoubleClick, false);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    internal static System.Drawing.Drawing2D.GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new System.Drawing.Drawing2D.GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var n = Style ?? Theme.Nav("blue");
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float k = DeviceDpi / 96f;
        bool lightBg = n.LightBg;
        Color fill, border, title, sub, circle, icon;
        if (Selected)
        {
            fill = Theme.IsDark ? Color.FromArgb(232, 240, 255) : Color.White;
            border = lightBg ? Color.FromArgb(185, 205, 238) : fill;
            title = n.Strong; sub = Color.FromArgb(91, 111, 143);
            circle = n.Strong; icon = Color.White;
        }
        else if (lightBg)
        {
            fill = Color.FromArgb(_hover ? 220 : 140, 255, 255, 255);
            border = Color.FromArgb(207, 220, 241);
            title = Color.FromArgb(41, 69, 111); sub = Color.FromArgb(91, 111, 143);
            circle = Color.FromArgb(219, 230, 248); icon = n.Strong;
        }
        else
        {
            fill = Color.FromArgb(_hover ? 46 : 26, 255, 255, 255);
            border = Color.FromArgb(46, 255, 255, 255);
            title = Color.White; sub = Color.FromArgb(190, 255, 255, 255);
            circle = Color.FromArgb(46, 255, 255, 255); icon = Color.White;
        }
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var path = Round(r, 11 * k))
        {
            using var b = new SolidBrush(fill);
            g.FillPath(b, path);
            using var pen = new Pen(border);
            g.DrawPath(pen, path);
        }
        int d = (int)(32 * k);
        var c = new Rectangle((int)(10 * k), (Height - d) / 2, d, d);
        using (var cb = new SolidBrush(circle)) g.FillEllipse(cb, c);
        int gs = (int)(18 * k);
        Theme.Glyph(g, Glyph, new Rectangle(c.X + (d - gs) / 2, c.Y + (d - gs) / 2, gs, gs), icon, 2f);

        int right = Width - (int)(10 * k);
        if (Badge > 0)
        {
            using var bf = new Font("Segoe UI Semibold", 8.25f);
            var t = Badge > 99 ? "99+" : Badge.ToString();
            int bh = (int)(18 * k), bw = Math.Max(bh, TextRenderer.MeasureText(t, bf).Width + (int)(6 * k));
            var br = new Rectangle(right - bw, (Height - bh) / 2, bw, bh);
            using (var path = Round(br, bh / 2f))
            using (var fb = new SolidBrush(Color.FromArgb(229, 72, 77)))
                g.FillPath(fb, path);
            TextRenderer.DrawText(g, t, bf, br, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            right = br.X - (int)(6 * k);
        }
        int tx = c.Right + (int)(10 * k);
        using var f1 = new Font("Segoe UI Semibold", 10f);
        using var f2 = new Font("Segoe UI", 8.25f);
        int h1 = TextRenderer.MeasureText("Ag", f1).Height, h2 = Sub.Length > 0 ? TextRenderer.MeasureText("Ag", f2).Height : 0;
        int top = (Height - h1 - h2 + (int)(2 * k)) / 2;
        var flags = TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(g, Title, f1, new Rectangle(tx, top, Math.Max(0, right - tx), h1), title, flags);
        if (h2 > 0)
            TextRenderer.DrawText(g, Sub, f2, new Rectangle(tx, top + h1 - (int)(2 * k), Math.Max(0, right - tx), h2), sub, flags);
    }
}

/// <summary>A sample of a menu color in Settings.</summary>
public sealed class NavColorTile : Control
{
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Theme.NavStyle? Style { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Label { get; set; } = "";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Selected { get; set; }

    public NavColorTile()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Cursor = Cursors.Hand;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.P;
        var n = Style ?? Theme.Nav("blue");
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? p.Bg);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float k = DeviceDpi / 96f;
        var r = new RectangleF(1, 1, Width - 2.5f, Height - 2.5f);
        using (var path = NavCapsule.Round(r, 10 * k))
        {
            using var b = new SolidBrush(p.Panel);
            g.FillPath(b, path);
            using var pen = new Pen(Selected ? p.Accent : p.Border, Selected ? 2f * k : 1f);
            g.DrawPath(pen, path);
        }
        var sw = new Rectangle((int)(12 * k), (int)(10 * k), Width - (int)(24 * k), (int)(56 * k));
        using (var path = NavCapsule.Round(sw, 7 * k))
        using (var gb = new System.Drawing.Drawing2D.LinearGradientBrush(sw, n.Top, n.Bottom, 90f))
            g.FillPath(gb, path);
        // three bars like menu items
        var bar1 = n.LightBg ? Color.White : Color.White;
        var bar2 = n.LightBg ? Color.FromArgb(201, 216, 241) : Color.FromArgb(80, 255, 255, 255);
        int bx = sw.X + (int)(9 * k), bh = (int)(9 * k);
        using (var b1 = new SolidBrush(bar1)) g.FillPath(b1, NavCapsule.Round(new RectangleF(bx, sw.Y + 9 * k, sw.Width * 0.6f, bh), bh / 2f));
        using (var b2 = new SolidBrush(bar2))
        {
            g.FillPath(b2, NavCapsule.Round(new RectangleF(bx, sw.Y + 24 * k, sw.Width * 0.5f, bh), bh / 2f));
            g.FillPath(b2, NavCapsule.Round(new RectangleF(bx, sw.Y + 38 * k, sw.Width * 0.42f, bh), bh / 2f));
        }
        var text = (Selected ? "✓ " : "") + Label;
        using var f = new Font(Selected ? "Segoe UI Semibold" : "Segoe UI", 9f);
        TextRenderer.DrawText(g, text, f, new Rectangle(0, sw.Bottom + (int)(4 * k), Width, Height - sw.Bottom - (int)(6 * k)),
            Selected ? p.Accent : p.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>Settings page: two columns of cards, bottoms aligned; one column when narrow. Cards live on an inner panel
/// whose height is exactly the content, so the scroll bar shows only when the cards really do not fit.</summary>
public sealed class SettingsPage : Panel
{
    public readonly List<SettingsCard> Left = new();
    public readonly List<SettingsCard> Right = new();
    readonly Panel _inner = new();
    bool _busy;

    public SettingsPage()
    {
        AutoScroll = true;
        DoubleBuffered = true;
        Controls.Add(_inner);
    }

    public void AddCards()
    {
        foreach (var c in Left.Concat(Right)) _inner.Controls.Add(c);
    }

    protected override void OnResize(EventArgs eventargs) { base.OnResize(eventargs); Relayout(); }
    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (Visible) Relayout(); }

    public void Relayout()
    {
        if (_busy || ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        _busy = true;
        try
        {
            float k = DeviceDpi / 96f;
            int m = (int)(16 * k), gap = (int)(16 * k);
            int width = ClientSize.Width;
            int total = width - 2 * m;
            bool one = total < (int)(700 * k);
            _inner.SuspendLayout();
            int bottom;
            if (one)
            {
                bottom = Stack(Left.Concat(Right).ToList(), m, total, gap, m, 0);
            }
            else
            {
                int w = (total - gap) / 2;
                int bl = Stack(Left, m, w, gap, m, 0);
                int br = Stack(Right, m + w + gap, w, gap, m, 0);
                bottom = Math.Max(Math.Max(bl, br), ClientSize.Height - m);
                // spread the spare room between the cards (not more than a little per gap), both columns end together
                int maxExtra = (int)(28 * k);
                Stack(Left, m, w, gap, m, Math.Min(maxExtra, Left.Count > 1 ? (bottom - bl) / (Left.Count - 1) : 0));
                Stack(Right, m + w + gap, w, gap, m, Math.Min(maxExtra, Right.Count > 1 ? (bottom - br) / (Right.Count - 1) : 0));
                int el = Left.Count > 0 ? Left[^1].Bottom : 0, er = Right.Count > 0 ? Right[^1].Bottom : 0;
                int end = Math.Max(el, er);
                if (Left.Count > 0 && end > el) Left[^1].Height += end - el;
                if (Right.Count > 0 && end > er) Right[^1].Height += end - er;
                bottom = end;
            }
            _inner.SetBounds(0, 0, width, bottom + m);
            _inner.ResumeLayout(false);
        }
        finally { _busy = false; }
    }

    static int Stack(List<SettingsCard> cards, int x, int w, int gap, int y, int extraGap)
    {
        foreach (var c in cards)
        {
            int h = c.Fit(w);
            c.SetBounds(x, y, w, h);
            y += h + gap + extraGap;
        }
        return y - gap - extraGap;
    }
}

/// <summary>A white rounded card with a colored icon and title; holds rows and free controls.</summary>
public sealed class SettingsCard : Panel
{
    readonly string _title, _glyph;
    readonly Color _ic, _bg;
    readonly List<(Control c, int gap)> _items = new();

    public SettingsCard(string title, string glyph, Color iconColor, Color iconBack)
    {
        _title = title; _glyph = glyph; _ic = iconColor; _bg = iconBack;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
    }

    public void Add(Control c, int gapTop = 0)
    {
        _items.Add((c, gapTop));
        Controls.Add(c);
    }

    /// <summary>Lays the content out for this width and returns the card's natural height.</summary>
    public int Fit(int width)
    {
        float k = DeviceDpi / 96f;
        int pad = (int)(18 * k), inner = width - 2 * pad;
        int y = (int)(48 * k);
        foreach (var (c, gap) in _items)
        {
            if (c is SRow r)
            {
                if (!r.Shown) continue;
                int h = r.Fit(inner);
                r.SetBounds(pad, y, inner, h);
                y += h;
                continue;
            }
            y += (int)(gap * k);
            int ch;
            if (c is Label l)
            {
                l.AutoSize = false;
                ch = SRow.Measure(l.Text, l.Font, inner, l.Padding);
            }
            else if (c is FlowLayoutPanel f)
            {
                var ps = f.GetPreferredSize(new Size(inner, 0));
                ch = ps.Height;
                if (f.Tag as string == "center")
                {
                    int pw = Math.Min(inner, ps.Width);
                    f.SetBounds(pad + (inner - pw) / 2, y, pw, ch);
                    y += ch;
                    continue;
                }
            }
            else ch = c.Height;
            c.SetBounds(pad, y, inner, ch);
            y += ch;
        }
        return y + (int)(8 * k);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.P;
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? p.Bg);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float k = DeviceDpi / 96f;
        using (var path = NavCapsule.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 12 * k))
        {
            using var b = new SolidBrush(p.Panel);
            g.FillPath(b, path);
            using var pen = new Pen(p.Border, 1f);
            g.DrawPath(pen, path);
        }
        int pad = (int)(18 * k), d = (int)(30 * k), top = (int)(14 * k);
        var icBack = Theme.IsDark ? _ic.Blend(p.Panel, 0.22f) : _bg;
        var icFore = Theme.IsDark ? _ic.Blend(Color.White, 0.55f) : _ic;
        using (var b = new SolidBrush(icBack)) g.FillEllipse(b, pad, top, d, d);
        int gs = (int)(17 * k);
        Theme.Glyph(g, _glyph, new Rectangle(pad + (d - gs) / 2, top + (d - gs) / 2, gs, gs), icFore, 2f);
        using var f = new Font("Segoe UI Semibold", 10.5f);
        TextRenderer.DrawText(g, _title, f, new Rectangle(pad + d + (int)(10 * k), top, Width - pad * 2 - d, d), p.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

/// <summary>One settings line: title (+ small grey text) on the left, a control on the right.</summary>
public sealed class SRow : Panel
{
    public readonly Label Title = new() { AutoSize = false, UseMnemonic = false };
    public readonly LinkLabel Sub = new() { AutoSize = false, UseMnemonic = false, LinkArea = new LinkArea(0, 0) };
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Control? Right { get; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public ToggleSwitch? Switch => Right as ToggleSwitch;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool NoLine { get; set; }
    bool _shown = true;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Shown { get => _shown; set { _shown = value; Visible = value; } }
    Font? _subFont;
    Font? _subBase;

    public SRow(string title, string? sub, Control? right = null)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.P.Panel;
        Title.Text = title;
        Title.ForeColor = Theme.P.Text;
        Title.BackColor = Theme.P.Panel;
        Sub.Text = sub ?? "";
        Sub.ForeColor = Theme.P.Muted;
        Sub.BackColor = Theme.P.Panel;
        Sub.LinkColor = Theme.P.Accent;
        Sub.ActiveLinkColor = Theme.P.Accent;
        Sub.LinkBehavior = LinkBehavior.HoverUnderline;
        Sub.TextChanged += (_, _) => (Parent?.Parent as SettingsPage)?.Relayout();
        Controls.Add(Title);
        Controls.Add(Sub);
        Right = right;
        if (right != null) Controls.Add(right);
    }

    public void Dim(bool dim)
    {
        Title.ForeColor = dim ? Theme.P.Gray : Theme.P.Text;
        Invalidate();
    }

    internal static int Measure(string text, Font f, int w, Padding pad = default) =>
        TextRenderer.MeasureText(text.Length == 0 ? " " : text, f, new Size(Math.Max(20, w - pad.Horizontal), 0),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Height + pad.Vertical + 2;

    public int Fit(int width)
    {
        float k = DeviceDpi / 96f;
        int pad = (int)(8 * k), gap = (int)(16 * k);
        Width = width;
        if (Right is ToggleSwitch) Right.Size = new Size((int)(38 * k), (int)(20 * k));
        int left = Right != null ? width - Right.Width - gap : width;
        if (_subBase == null || !ReferenceEquals(_subBase, Font))
        {
            _subFont?.Dispose();
            _subBase = Font;
            _subFont = new Font(Font.FontFamily, Math.Max(7f, Font.Size - 0.75f));
        }
        Sub.Font = _subFont!;
        Title.Font = Font;
        Sub.Visible = Sub.Text.Length > 0;
        int th = Title.Text.Length > 0 ? Measure(Title.Text, Title.Font, left) : 0;
        int sh = Sub.Visible ? Measure(Sub.Text, Sub.Font, left) : 0;
        int text = th + sh;
        int h = Math.Max(text, Right?.Height ?? 0) + 2 * pad;
        Height = h;
        int y = (h - text) / 2;
        Title.SetBounds(0, y, left, th);
        Sub.SetBounds(0, y + th - (sh > 0 ? 1 : 0), left, sh);
        if (Right != null) Right.Location = new Point(width - Right.Width, (h - Right.Height) / 2);
        return h;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Theme.P.Panel);
        if (NoLine) return;
        using var pen = new Pen(Theme.P.Border.Blend(Theme.P.Panel, 0.5f));
        e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1);
    }
}

/// <summary>An on/off switch (instead of a check box).</summary>
public sealed class ToggleSwitch : Control
{
    bool _on;
    public event EventHandler? CheckedChanged;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Checked
    {
        get => _on;
        set
        {
            if (_on == value) return;
            _on = value;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public ToggleSwitch()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Cursor = Cursors.Hand;
        Size = new Size(38, 20);
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        if (Enabled) Checked = !Checked;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Space && Enabled) { Checked = !Checked; e.Handled = true; }
    }

    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.P;
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? p.Panel);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float k = DeviceDpi / 96f;
        var off = p.Gray.Blend(p.Panel, 0.45f);
        var track = _on ? (Enabled ? p.Accent : p.Accent.Blend(p.Panel, 0.4f)) : (Enabled ? off : p.Border);
        var r = new RectangleF(0, 0, Width - 1, Height - 1);
        using (var path = NavCapsule.Round(r, r.Height / 2f))
        using (var b = new SolidBrush(track))
            g.FillPath(b, path);
        float d = Height - 1 - 4 * k, x = _on ? Width - 1 - 2 * k - d : 2 * k;
        using (var b = new SolidBrush(Enabled ? Color.White : Color.FromArgb(235, 235, 235)))
            g.FillEllipse(b, x, 2 * k, d, d);
    }
}
