using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;
using UI = Wpf.Ui.Controls;
using Host = System.Windows.Forms.Integration.ElementHost;
using static DSU.Loc;

namespace DSU;

public sealed partial class MainForm
{
    ModernShell? _modern;
    Host? _element;

    void ModernProgress() => _modern?.Progress();

    void SwitchShell(bool modern, bool save = false)
    {
        if (modern == (_modern != null)) return;
        if (modern)
        {
            try
            {
                _modern = new ModernShell(this);
                _element = new Host { Bounds = ClientRectangle, Anchor = AnchorStyles.Top | AnchorStyles.Bottom |
                    AnchorStyles.Left | AnchorStyles.Right, Child = _modern.Root };
                Controls.Add(_element);
                _element.BringToFront();
                _modern.RefreshPage();
            }
            catch (Exception ex)
            {
                _modern = null;
                _element?.Dispose();
                _element = null;
                if (Environment.GetCommandLineArgs().Contains("--smoke-ui")) throw;
                MessageBox.Show(this, ex.Message, T("app_title"));
                return;
            }
        }
        else
        {
            _modern = null;
            _element?.Dispose();
            _element = null;
            BuildSettings();
            ShowView(View.Programs);
        }
        if (save)
        {
            _state.Settings.ClassicView = !modern;
            _state.Settings.Save();
        }
    }

    internal static void SmokeTest()
    {
        foreach (var theme in new[] { "light", "dark" })
        {
            Theme.Init(theme);
            var state = new AppState();
            state.Settings.ClassicView = false;
            state.Apps.Add(new InstalledApp { Name = "Claude", Publisher = "Anthropic", Version = "1" });
            using var form = new MainForm(state, null!, SystemIcons.Application);
            form.Show();
            var shell = form._modern!;
            foreach (var view in new[] { View.Log, View.Settings, View.About, View.Programs })
            {
                shell.Navigate(view);
                shell.Root.UpdateLayout();
                Application.DoEvents();
            }
            shell.Details(form._rows.First());
            shell.Root.UpdateLayout();
            form.AllowClose();
            form.Close();
        }
    }

    sealed class ModernShell
    {
        readonly MainForm owner;
        AppState State => owner._state;
        readonly C.DockPanel layout = new();
        readonly C.StackPanel nav = new(), content = new(), notices = new();
        readonly C.Primitives.UniformGrid tiles = new() { Rows = 1, Columns = 7 };
        readonly C.TextBox search = new() { Width = 165, Padding = new W.Thickness(8,6,8,6) };
        readonly C.ScrollViewer scroll = new() { VerticalScrollBarVisibility = C.ScrollBarVisibility.Auto };
        readonly C.TextBlock progress = new();
        readonly C.ProgressBar bar = new() { Height = 4 };
        readonly C.Border drawer = new() { Width = 380, HorizontalAlignment = W.HorizontalAlignment.Right,
            Padding = new W.Thickness(22), Visibility = W.Visibility.Collapsed };
        readonly HashSet<string> collapsed = new();
        readonly Dictionary<string,M.ImageSource> icons = new();
        int iconVersion = -1;
        View page;
        Filter filter;
        public readonly C.Grid Root = new();
        static readonly Filter[] Categories = { Filter.All, Filter.Updates, Filter.Latest, Filter.Unknown, Filter.Retired, Filter.Other, Filter.Ignored };
        static readonly string[] Keys = { "card_all","card_updates","card_latest","card_unknown","card_retired","card_other","card_ignored" };
        static readonly string[] Pages = { "nav_programs","nav_log","nav_settings","nav_about" };
        static readonly UI.SymbolRegular[] Symbols = { UI.SymbolRegular.Grid24, UI.SymbolRegular.History24, UI.SymbolRegular.Settings24, UI.SymbolRegular.Info24 };
        static M.SolidColorBrush Paint(Color c) => new(M.Color.FromRgb(c.R,c.G,c.B));
        static M.Brush Blue => Paint(Color.FromArgb(9,108,232));
        static C.TextBlock Text(string s, double size = 14, bool bold = false, Color? color = null) => new()
        {
            Text = s, FontSize = size, FontWeight = bold ? W.FontWeights.SemiBold : W.FontWeights.Normal,
            VerticalAlignment = W.VerticalAlignment.Center, TextTrimming = W.TextTrimming.CharacterEllipsis,
            Foreground = Paint(color ?? Theme.P.Text), ToolTip = s
        };
        static C.Button Button(object label, Action action, bool primary = false)
        {
            var btn = new C.Button { Content = label, Background = primary ? Blue : Paint(Theme.P.Panel),
                BorderBrush = primary ? Blue : Paint(Theme.P.Border), Foreground = primary ? M.Brushes.White : Paint(Theme.P.Text) };
            btn.Click += (_,_) => action();
            return btn;
        }
        static void Dock(C.DockPanel p, W.UIElement child, C.Dock side)
        {
            C.DockPanel.SetDock(child,side);
            p.Children.Add(child);
        }
        static C.Border Panel(W.UIElement child, int pad = 12) => new()
        {
            Background = Paint(Theme.P.Panel), BorderThickness = new W.Thickness(1), BorderBrush = Paint(Theme.P.Border),
            CornerRadius = new W.CornerRadius(10), Padding = new W.Thickness(pad), Child = child, Margin = new W.Thickness(0,0,0,8)
        };
        static M.ImageSource BitmapSource(Stream stream)
        {
            var image = new M.Imaging.BitmapImage();
            image.BeginInit();
            image.CacheOption = M.Imaging.BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }

        public ModernShell(MainForm form)
        {
            owner = form;
            Root.Resources.MergedDictionaries.Add(new W.ResourceDictionary { Source = new Uri("pack://application:,,,/DSU;component/ShellStyles.xaml") });
            Root.UseLayoutRounding = true;
            Root.Background = Paint(Bg);
            Root.Children.Add(layout);
            var side = new C.DockPanel { Width = 178, Background = Paint(Theme.P.Panel) };
            Dock(layout,side,C.Dock.Left);
            layout.Children.Add(new C.Border { Padding = new W.Thickness(15,0,15,8), Child = Body() });
            const int headerHeight = 68, tileHeight = 84;
            var logo = new C.StackPanel { Height = headerHeight + tileHeight, Orientation = C.Orientation.Horizontal };
            using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("dimex-logo.png")!;
            logo.Children.Add(new C.Image { Source = BitmapSource(stream), Width = 45, Height = 45, Margin = new W.Thickness(10,18,8,0), VerticalAlignment = W.VerticalAlignment.Top });
            var brand = Text("DIMEX\nSoftware Updater",13,true);
            brand.VerticalAlignment = W.VerticalAlignment.Top;
            brand.Margin = new W.Thickness(0,21,0,0);
            logo.Children.Add(brand);
            Dock(side,logo,C.Dock.Top);
            var classic = Button(T("classic")+" · F9",()=>owner.SwitchShell(false,true));
            classic.FontSize = 11;
            classic.Margin = new W.Thickness(6);
            Dock(side,classic,C.Dock.Bottom);
            side.Children.Add(nav);
            tiles.Height = tileHeight;
            header.Height = headerHeight;
            search.Background = Paint(Theme.P.Panel);
            search.Foreground = Paint(Theme.P.Text);
            search.BorderBrush = Paint(Theme.P.Border);
            search.ToolTip = T("search");
            search.TextChanged += (_,_) => { scroll.ScrollToTop(); RenderRows(); };
            Root.Children.Add(drawer);
            drawer.Background = Paint(Theme.P.Panel);
            drawer.BorderBrush = Paint(Theme.P.Border);
            drawer.BorderThickness = new W.Thickness(1,0,0,0);
            Root.PreviewKeyDown += (_,e) => {
                if (e.Key == System.Windows.Input.Key.Escape)
                {
                    if (drawer.IsVisible) drawer.Visibility = W.Visibility.Collapsed;
                    else search.Clear();
                    e.Handled = true;
                }
            };
        }
        readonly C.DockPanel header = new();
        C.DockPanel Body()
        {
            var body = new C.DockPanel();
            Dock(body,header,C.Dock.Top);
            Dock(body,tiles,C.Dock.Top);
            Dock(body,notices,C.Dock.Top);
            Dock(body,progress,C.Dock.Bottom);
            Dock(body,bar,C.Dock.Bottom);
            scroll.Content = content;
            body.Children.Add(scroll);
            return body;
        }
        public void FocusSearch() { Navigate(View.Programs); search.Focus(); search.SelectAll(); }
        public void Navigate(View v)
        {
            page = v;
            scroll.ScrollToTop();
            RefreshPage();
        }
        bool Busy => State.Checking || State.JobRunning || owner._selfUpdating;
        public void RefreshPage()
        {
            drawer.Visibility = W.Visibility.Collapsed;
            nav.Children.Clear();
            header.Children.Clear();
            notices.Children.Clear();
            tiles.Children.Clear();
            foreach (var v in Enum.GetValues<View>())
            {
                var line = new C.StackPanel { Orientation = C.Orientation.Horizontal };
                var ink = v == page ? Color.White : Theme.P.Text;
                line.Children.Add(new UI.SymbolIcon { Symbol = Symbols[(int)v], FontSize = 19, Foreground = Paint(ink), Margin = new W.Thickness(0,0,10,0) });
                line.Children.Add(Text(T(Pages[(int)v]),14,true,ink));
                var btn = Button(line,()=>Navigate(v),v==page);
                btn.HorizontalContentAlignment = W.HorizontalAlignment.Left;
                btn.Margin = new W.Thickness(7,0,7,5);
                btn.Height = 42;
                btn.BorderThickness = new W.Thickness(0);
                nav.Children.Add(btn);
            }
            tiles.Visibility = page == View.Programs ? W.Visibility.Visible : W.Visibility.Collapsed;
            if (page == View.Programs)
            {
                var check = Button("↻  "+T("btn_check_short"),async ()=>await owner._tray.RunCheck(),true);
                check.IsEnabled = !Busy;
                check.VerticalAlignment = W.VerticalAlignment.Center;
                Dock(header,check,C.Dock.Right);
                search.Margin = new W.Thickness(8,0,8,0);
                search.VerticalAlignment = W.VerticalAlignment.Center;
                Dock(header,search,C.Dock.Right);
                Color[] colors = { Theme.P.Text, Red, Green, Accent, Orange, Theme.IsDark ? Color.Plum : Color.SlateBlue, Muted };
                for (int i=0;i<Categories.Length;i++)
                {
                    var f = Categories[i];
                    var stack = new C.StackPanel();
                    var count = Text(owner.RowsFor(f).Count().ToString(),21,true,colors[i]);
                    count.TextAlignment = W.TextAlignment.Center;
                    stack.Children.Add(count);
                    var label = Text(T(Keys[i]),12);
                    label.TextWrapping = W.TextWrapping.Wrap;
                    label.TextAlignment = W.TextAlignment.Center;
                    stack.Children.Add(label);
                    var tile = Button(stack,()=>{ filter = f; scroll.ScrollToTop(); RefreshPage(); });
                    tile.Padding = new W.Thickness(2);
                    tile.Margin = new W.Thickness(2,0,2,0);
                    if (filter == f) { tile.BorderBrush = Blue; tile.BorderThickness = new W.Thickness(2); tile.Background = Paint(Theme.P.AccentSoft); }
                    tiles.Children.Add(tile);
                }
            }
            header.Children.Add(Text(page == View.Programs ? State.Checking ? T("sub_checking") : owner._title.Text : T(Pages[(int)page]),20,true));
            if (State.LastError is string error) notices.Children.Add(Text(error,13,false,Red));
            if (State.NewDsu is {} rel && !Busy)
                notices.Children.Add(Button(F("self_new",rel.Tag)+"   ·   "+T("btn_self_update"),async ()=>await owner.ApplySelfUpdateAsk()));
            Progress();
            RenderRows();
        }
        public void Progress()
        {
            bool show = Busy || owner._showingResult;
            progress.Foreground = Paint(Theme.P.Text);
            progress.Margin = new W.Thickness(4,5,4,2);
            progress.TextTrimming = W.TextTrimming.CharacterEllipsis;
            progress.Text = State.Checking ? T(State.CheckStage) : show ? owner._progText.Text : owner._status.Text;
            progress.ToolTip = progress.Text;
            bar.Visibility = Busy ? W.Visibility.Visible : W.Visibility.Collapsed;
            bar.IsIndeterminate = State.Checking || owner._progBar.Style == ProgressBarStyle.Marquee;
            bar.Value = owner._progBar.Value;
        }

        void RenderRows()
        {
            content.Children.Clear();
            if (page == View.Settings) { SettingsPage(); return; }
            if (page == View.About)
            {
                content.Children.Add(Panel(Text("DIMEX Software Updater\n"+SelfUpdate.DisplayVersion,22,true),26));
                content.Children.Add(Text(State.SelfStatus));
                var check = Button(T("btn_self_check"),async ()=>{ await State.CheckSelfAsync(); RefreshPage(); },true);
                check.IsEnabled = !Busy;
                content.Children.Add(check);
                content.Children.Add(Button("GitHub ↗",()=>SelfUpdate.OpenUrl("https://github.com/dimexmd/DSU/releases")));
                return;
            }
            if (page == View.Log)
            {
                foreach (var day in Journal.Load().GroupBy(j=>j.Time.Date))
                {
                    var stack = Group(day.Key.ToShortDateString(),day.Count());
                    foreach (var j in day)
                    {
                        var line = new C.DockPanel();
                        Dock(line, Text(j.Time.ToString("HH:mm")+"    "), C.Dock.Left);
                        Dock(line, Text(j.Method+"    "+T(j.Ok?"res_ok":"res_fail"),13,true,j.Ok?Green:Red), C.Dock.Right);
                        line.Children.Add(Text(j.Name+"    "+j.From+" → "+j.To));
                        stack.Children.Add(Row(line,()=>MessageBox.Show(owner,
                            (j.What.Length>0?F(j.What,j.Arg):"")+"\n"+j.Detail,j.Name)));
                    }
                }
                if (content.Children.Count==0) content.Children.Add(Text(T("sub_log")));
                return;
            }
            if (iconVersion != State.IconsVersion) { icons.Clear(); iconVersion = State.IconsVersion; }
            var list = owner.RowsFor(filter).Where(r=>r.Name.Contains(search.Text.Trim(),StringComparison.CurrentCultureIgnoreCase))
                .OrderBy(r=>r.SortGroup).ThenBy(r=>r.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
            var title = new C.DockPanel { Margin = new W.Thickness(3,10,3,10) };
            var eligible = list.Where(owner.Checkable).Select(r=>r.Item!).ToList();
            if (eligible.Count>0 && !Busy)
            {
                var chosen = eligible.Where(i=>!owner._unchecked.Contains(i.Id)).ToList();
                var update = Button(F("btn_update_sel_n",chosen.Count),async ()=>await owner.UpdateItems(chosen),true);
                update.IsEnabled = chosen.Count>0;
                Dock(title,update,C.Dock.Right);
            }
            title.Children.Add(Text(T(Keys[Array.IndexOf(Categories,filter)])+"   ·   "+list.Count,17,true));
            content.Children.Add(title);
            if (list.Count==0) { if(search.Text.Length>0) content.Children.Add(Text(F("search_none",search.Text))); return; }
            content.Children.Add(Columns(Text(T("col_name")),Text(T("col_installed")),Text(T("col_available")),Text(T("col_status")),Text(T("col_source"))));
            foreach (var group in list.GroupBy(r=>r.Status switch {
                RowStatus.Game => "group_games", RowStatus.Component => "group_components",
                RowStatus.SelfUpdate or RowStatus.SelfUpdating => "group_auto", RowStatus.Store => "rs_store",
                _ => Keys[Array.IndexOf(Categories,Category(r))]
            }))
            {
                var stack = Group(T(group.Key),group.Count());
                foreach (var r in group) stack.Children.Add(ProgramLine(r));
            }
        }

        C.StackPanel Group(string name,int n)
        {
            var stack = new C.StackPanel();
            var exp = new C.Expander { Header = Text(name+"    "+n,14,true), Content = stack,
                Foreground = Paint(Theme.P.Text), IsExpanded = !collapsed.Contains(name) };
            exp.Expanded += (_,_)=>collapsed.Remove(name);
            exp.Collapsed += (_,_)=>collapsed.Add(name);
            content.Children.Add(Panel(exp,7));
            return stack;
        }

        static C.Grid Columns(params W.UIElement[] cells)
        {
            var grid = new C.Grid { Margin = new W.Thickness(5,5,5,5) };
            double[] widths = { 3.2,1.3,1.3,2.3,1.25 };
            for (int i=0;i<cells.Length;i++)
            {
                grid.ColumnDefinitions.Add(new C.ColumnDefinition { Width = new W.GridLength(widths[i],W.GridUnitType.Star) });
                C.Grid.SetColumn(cells[i],i);
                grid.Children.Add(cells[i]);
            }
            return grid;
        }
        static C.Button Row(W.UIElement line,Action action)
        {
            var btn = Button(line,action);
            btn.HorizontalContentAlignment = W.HorizontalAlignment.Stretch;
            btn.BorderThickness = new W.Thickness(0,0,0,1);
            btn.Padding = new W.Thickness(0,3,0,3);
            return btn;
        }
        C.Button ProgramLine(ProgramRow r)
        {
            var name = new C.DockPanel();
            if (owner.Checkable(r) && !Busy)
            {
                var id = r.Item!.Id;
                var box = new C.CheckBox { IsChecked = !owner._unchecked.Contains(id), VerticalAlignment = W.VerticalAlignment.Center, Margin = new W.Thickness(0,0,7,0), ToolTip = r.Name };
                box.Click += (_,e)=>{
                    e.Handled = true;
                    if (box.IsChecked==true) owner._unchecked.Remove(id); else owner._unchecked.Add(id);
                    owner.UpdateUpdateAllButton();
                    RenderRows();
                };
                Dock(name,box,C.Dock.Left);
            }
            if (r.IconKey is {} key && State.IconsByKey.TryGetValue(key,out var bitmap))
            {
                if (!icons.TryGetValue(key,out var icon))
                {
                    using var stream = new MemoryStream();
                    bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
                    stream.Position = 0;
                    icon = icons[key] = BitmapSource(stream);
                }
                Dock(name,new C.Image { Source=icon, Width=24, Height=24, Margin=new W.Thickness(0,0,8,0) }, C.Dock.Left);
            }
            name.Children.Add(Text(r.Name));
            var (status,color,dim) = owner.StatusOf(r);
            if (dim) color = r.Status==RowStatus.Game ? (Theme.IsDark?Color.Plum:Color.SlateBlue) :
                r.Status==RowStatus.SelfUpdating ? Green : Muted;
            var pill = new C.Border { Child=Text(status,12,false,color), CornerRadius=new W.CornerRadius(12),
                Background=Paint(color.Blend(Theme.P.Panel,0.12f)), Padding=new W.Thickness(8,3,8,3),
                HorizontalAlignment=W.HorizontalAlignment.Left, Margin=new W.Thickness(0,0,6,0) };
            var source = r.SourceText ?? Choco.SourceName(r.Item?.Source) ?? "";
            return Row(Columns(name,Text(Value(r.Installed),13),Text(Value(r.Available),13),pill,Text(Value(source),12)),()=>Details(r));
        }
        static string Value(string? value) => string.IsNullOrWhiteSpace(value) ? "—" : value;
        public void Details(ProgramRow r)
        {
            var stack = new C.StackPanel();
            void Add(C.Button b) { b.Margin = new W.Thickness(0,8,0,0); stack.Children.Add(b); }
            Add(Button("×  "+T("card_close"),()=>drawer.Visibility=W.Visibility.Collapsed));
            var title = Text(r.Name,21,true);
            title.TextWrapping = W.TextWrapping.Wrap;
            title.Margin = new W.Thickness(0,20,0,12);
            stack.Children.Add(title);
            stack.Children.Add(Text(r.App?.Publisher??""));
            stack.Children.Add(Panel(Text(owner.StatusOf(r).text,14,true,Accent)));
            stack.Children.Add(Panel(Text(T("col_installed")+"   "+Value(r.Installed)+"\n"+T("col_available")+"   "+Value(r.Available))));
            if (r.Item!=null) stack.Children.Add(Text(r.Item.Id));
            if (owner.Checkable(r) && !Busy) Add(Button(T("menu_update"),async ()=>await owner.UpdateItems(new(){r.Item!}),true));
            if (r.HasStoreLink) Add(Button(T("menu_store"),()=>SelfUpdate.OpenUrl(r.StoreUrl)));
            if (r.Website is {} url) Add(Button(T("menu_site"),()=>SelfUpdate.OpenUrl(url)));
            Add(Button(T("more_dsu"),async ()=>await owner.OpenCard(r)));
            drawer.Child = new C.ScrollViewer { Content = stack, VerticalScrollBarVisibility = C.ScrollBarVisibility.Auto };
            drawer.Visibility = W.Visibility.Visible;
        }

        void SettingsPage()
        {
            var s = State.Settings;
            var stack = new C.StackPanel();
            stack.Children.Add(Text(T("set_theme"),17,true));
            var line = new C.WrapPanel();
            foreach (string key in new[]{"system","light","dark"})
            {
                var b = Button(T("theme_"+key),()=>{ s.Theme=key; s.Save(); RenderRows(); },s.Theme==key);
                b.Margin = new W.Thickness(0,8,8,8);
                line.Children.Add(b);
            }
            stack.Children.Add(line);
            if (Theme.IsDark != (s.Theme=="dark" || s.Theme=="system" && Theme.WindowsAppsDark()))
            {
                stack.Children.Add(Text(T("theme_restart")));
                var restart = Button(T("btn_restart"),owner.Restart);
                restart.IsEnabled = !Busy;
                stack.Children.Add(restart);
            }
            content.Children.Add(Panel(stack));
            void Option(string key,bool value,Action<bool> set)
            {
                var b = new C.CheckBox { Content=Text(T(key)),IsChecked=value,IsEnabled=!Busy,Padding=new W.Thickness(7,0,0,0) };
                b.Click += (_,_)=>{ set(b.IsChecked==true); s.Save(); };
                content.Children.Add(Panel(b));
            }
            Option("s_auto",s.AutoCheck,v=>{s.AutoCheck=v;owner._tray.Reschedule();});
            Option("set_notify",s.NotifyOnUpdates,v=>s.NotifyOnUpdates=v);
            Option("set_testbuilds",s.TestBuilds,v=>s.TestBuilds=v);
            content.Children.Add(Button(T("advanced_dsu")+"  ↗",()=>{
                owner.SwitchShell(false);
                owner.ShowView(View.Settings);
            }));
        }
    }
}
