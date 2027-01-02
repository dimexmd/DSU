using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace DSU;

/// <summary>Tray icon, schedule and the main window. Idle cost: one timer, nothing polls.</summary>
public sealed class TrayContext : ApplicationContext
{
    readonly AppState _state = new();
    readonly NotifyIcon _tray;
    readonly Control _ui = new();
    readonly System.Windows.Forms.Timer _timer = new();
    readonly EventWaitHandle _showEvent;
    readonly RegisteredWaitHandle _showWait;
    readonly EventWaitHandle _exitEvent;
    readonly RegisteredWaitHandle _exitWait;
    readonly Icon _icon, _iconBadge;
    MainForm? _form;
    bool _badge;

    public TrayContext(bool startHidden, bool afterUpdate = false)
    {
        _ui.CreateControl(); // installs the WinForms SynchronizationContext
        Loc.Lang = _state.Settings.Language;

        _icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application;
        _iconBadge = MakeBadgeIcon(_icon);

        _tray = new NotifyIcon { Icon = _icon, Visible = true, Text = Loc.T("app_title") };
        // one left click opens the window (right click = menu)
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowForm(); };
        _tray.BalloonTipClicked += (_, _) => ShowForm();
        BuildMenu();

        _state.Changed += OnChanged;
        _state.NewUpdatesFound += OnNewUpdates;
        _state.JobFinished += OnJobFinished;

        // A second DSU.exe launch signals this event: show the window.
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName);
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showEvent,
            (_, _) => _ui.BeginInvoke(new Action(() => ShowForm())), null, Timeout.Infinite, executeOnlyOnce: false);

        // A newer DSU asks us to exit.
        _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ExitEventName);
        _exitWait = ThreadPool.RegisterWaitForSingleObject(_exitEvent,
            (_, _) => _ui.BeginInvoke(new Action(ExitApp)), null, Timeout.Infinite, executeOnlyOnce: true);

        // Autostart always points at this exe (matters after replacing the file).
        if (_state.Settings.AutoStart) Settings.ApplyAutoStart(true);

        // Last results from disk: the window opens with the list right away, no new scan needed.
        _state.LoadCache();

        _timer.Tick += async (_, _) => await RunCheck();

        if (!startHidden) ShowForm(initial:true);
        if (afterUpdate)
            _tray.ShowBalloonTip(5000, Loc.T("app_title"), Loc.F("self_updated", SelfUpdate.DisplayVersion), ToolTipIcon.Info);

        var s = _state.Settings;
        bool overdue = s.LastCheck == null || DateTime.Now - s.LastCheck > TimeSpan.FromHours(Math.Max(1, s.CheckIntervalHours));
        // Started with Windows: give the system a minute before the first check.
        Schedule(s.CheckAtStartup ? TimeSpan.FromSeconds(startHidden ? 60 : 2) :
            // not at the start itself, but soon: a PC that is on for less than the interval must get its check too
            s.AutoCheck && overdue ? TimeSpan.FromMinutes(10) : null);
    }

    void BuildMenu()
    {
        var m = new ContextMenuStrip();
        m.Items.Add(Loc.T("tray_open"), null, (_, _) => ShowForm());
        m.Items.Add(Loc.T("tray_check"), null, async (_, _) => await RunCheck());
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(Loc.T("tray_exit"), null, (_, _) => ExitApp());
        var old = _tray.ContextMenuStrip;
        _tray.ContextMenuStrip = m;
        old?.Dispose();
    }

    public void LanguageChanged()
    {
        BuildMenu();
        OnChanged();
    }

    /// <summary>On opening the window: quick look for new/removed programs; winget only if something new.</summary>
    async Task QuickRescan()
    {
        if (await _state.QuickRescanAsync())
            await RunCheck();
    }

    public async Task RunCheck()
    {
        if (_form?.UpdatingDsu == true || _state.Checking || _state.JobRunning || _state.Preparing) return;
        _timer.Stop();
        await _state.CheckAsync(notify: true);
        var s = _state.Settings;
        Schedule(s.AutoCheck && (_state.Report is { Cancelled:true } or { Failed:true })
            ? TimeSpan.FromHours(Math.Clamp(s.CheckIntervalHours,1,168)) : null);
    }

    void Schedule(TimeSpan? delay)
    {
        _timer.Stop();
        var s = _state.Settings;
        if (!s.AutoCheck && delay == null)
        {
            // no periodic check: nothing to wait for
            _state.NextCheck = null;
            OnChanged();
            return;
        }
        var interval = TimeSpan.FromHours(Math.Clamp(s.CheckIntervalHours, 1, 168));
        delay ??= _state.RetryDelay;
        var wait = delay ?? ((s.LastCheck ?? DateTime.Now) + interval - DateTime.Now);
        if (wait < TimeSpan.FromSeconds(1)) wait = TimeSpan.FromSeconds(1);
        _state.NextCheck = DateTime.Now + wait;
        _timer.Interval = (int)Math.Min(wait.TotalMilliseconds, int.MaxValue);
        _timer.Start();
        OnChanged();
    }

    public void Reschedule() => Schedule(null);

    void OnChanged()
    {
        int n = _state.Actionable.Count();
        bool badge = n > 0;
        if (badge != _badge) { _badge = badge; _tray.Icon = badge ? _iconBadge : _icon; }
        var tip = n > 0 ? $"{Loc.T("app_title")}\n{Loc.F("notify_title", n)}" : Loc.T("app_title");
        _tray.Text = tip.Length > 63 ? tip[..63] : tip;
        _form?.RefreshAll();
    }

    void OnNewUpdates(List<UpdateItem> fresh)
    {
        if (!_state.Settings.NotifyOnUpdates) return;
        var names = string.Join(", ", fresh.Take(4).Select(i => i.Name));
        if (fresh.Count > 4) names += " " + Loc.F("notify_more", fresh.Count - 4);
        _tray.ShowBalloonTip(8000, Loc.F("notify_title", fresh.Count), names, ToolTipIcon.Info);
    }

    /// <summary>Result of an update: in the window (bottom panel) and, if the window isn't in front, as a notification.</summary>
    void OnJobFinished(List<UpdateItem> done, List<UpdateItem> failed)
    {
        if (done.Count + failed.Count == 0) return;
        var (title, text) = ResultText(done, failed);
        _form?.ShowJobResult(done, failed, text);
        bool watching = _form != null && _form.Visible && Form.ActiveForm == _form;
        if (!watching)
            _tray.ShowBalloonTip(8000, title, text, failed.Count > 0 ? ToolTipIcon.Warning : ToolTipIcon.Info);
    }

    public static (string title, string text) ResultText(List<UpdateItem> done, List<UpdateItem> failed)
    {
        if (done.Count == 1 && failed.Count == 0)
            return (Loc.T("done_title"), Loc.F("done_one", done[0].Name, done[0].Available));
        if (failed.Count == 1 && done.Count == 0)
            return (Loc.T("fail_title"), Loc.F("fail_one", failed[0].Name, failed[0].Note));
        return (Loc.T(failed.Count > 0 && done.Count == 0 ? "fail_title" : "done_title"),
                Loc.F("done_many", done.Count, failed.Count));
    }

    void ShowForm(bool initial=false)
    {
        if (_form == null || _form.IsDisposed)
            _form = new MainForm(_state, this, _icon);
        _form.RefreshAll();
        _form.Show();
        if(!initial) _ = QuickRescan();
        _form.RestoreFromTray();
        _form.Activate();
    }

    public void ExitApp()
    {
        if (_form?.UpdatingDsu == true) return;
        _timer.Stop();
        _tray.Visible = false;
        _showWait.Unregister(null);
        _showEvent.Dispose();
        _exitWait.Unregister(null);
        _exitEvent.Dispose();
        if (_form != null && !_form.IsDisposed && _form.Visible) _form.SaveWindow();
        _form?.AllowClose();
        _form?.Close();
        _tray.Dispose();
        ExitThread();
    }

    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

    /// <summary>Tray icon with an orange dot when updates are waiting.</summary>
    static Icon MakeBadgeIcon(Icon baseIcon)
    {
        using var src = new Icon(baseIcon, 32, 32);
        using var bmp = src.ToBitmap();
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var white = new SolidBrush(Color.White);
            using var orange = new SolidBrush(Color.FromArgb(234, 120, 20));
            g.FillEllipse(white, 17, 0, 15, 15);
            g.FillEllipse(orange, 19, 2, 11, 11);
        }
        var h = bmp.GetHicon();
        var icon = (Icon)Icon.FromHandle(h).Clone();
        DestroyIcon(h);
        return icon;
    }
}
