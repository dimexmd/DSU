using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;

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
        Theme.Caption(this, Theme.Nav(modern ? "light" : _state.Settings.NavColor));
        if (save)
        {
            _state.Settings.ClassicView = !modern;
            _state.Settings.Save();
        }
    }

    internal static void SmokeTest()
    {
        SelfUpdate.VerifyTransfer();
        VerifyPublisherSources();
        foreach (var theme in new[] { "light", "dark" })
        {
            Theme.Init(theme);
            var state = new AppState();
            state.Settings.ClassicView = false;
            state.Apps.Add(new InstalledApp { Name = "Claude", Publisher = "Anthropic", Version = "1" });
            state.Apps.Add(new InstalledApp { Name = "7-Zip", Version = "26.06", Recognized = true });
            using var form = new MainForm(state, null!, SystemIcons.Application);
            form.Size = new Size(1536,864);
            form.Show();
            var shell = form._modern!;
            foreach (var view in new[] { View.Log, View.Settings, View.About, View.Programs })
            {
                shell.Navigate(view);
                shell.Root.UpdateLayout();
                Application.DoEvents();
                shell.VerifyLayout(theme, view);
                if (view == View.Settings) shell.VerifySettings(theme);
                if (view == View.About) shell.VerifyAbout(theme);
            }
            shell.VerifySearch(theme);
            shell.VerifyCancellation(theme);
            shell.VerifyUpdate(theme);
            shell.VerifyActivity(theme);
            shell.CheckPrograms(new() { form._rows.Single(r=>r.Name=="7-Zip") },theme);
            shell.Details(form._rows.First());
            shell.Root.UpdateLayout();
            form.AllowClose();
            form.Close();
        }
    }

    sealed partial class ModernShell
    {
        readonly MainForm owner;
        AppState State => owner._state;
        readonly C.DockPanel layout = new();
        readonly C.DockPanel side = new() { Width=222 };
        readonly C.StackPanel aboutNav = new();
        readonly C.StackPanel brand=Brand(30,14);
        readonly C.StackPanel nav = new(), content = new(), notices = new();
        readonly C.Primitives.UniformGrid tiles = new() { Rows = 1, Columns = 7 };
        readonly C.TextBox search = new();
        readonly C.Button clearSearch;
        readonly C.ScrollViewer scroll = new() { ClipToBounds=true, Margin=new W.Thickness(0,0,0,5), VerticalScrollBarVisibility = C.ScrollBarVisibility.Auto };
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
        static readonly string[] Symbols = { "grid","clock","gear","info" };
        readonly C.StackPanel fixedRows=new();
        readonly C.Border columnBar=new() { HorizontalAlignment=W.HorizontalAlignment.Left };
        readonly C.TextBlock[] counts = new C.TextBlock[7];
        readonly C.Grid find = new();
        readonly C.TextBlock hint = Text(T("search"),13,false,Muted);
        readonly M.ImageSource eagle;

        static C.Image Glyph(string key, Color ink, int size = 20)
        {
            if(SettingIcons.TryGetValue(key,out var geometry))
            {
                var pen=new M.Pen(Paint(ink),1.9) { StartLineCap=M.PenLineCap.Round,EndLineCap=M.PenLineCap.Round,LineJoin=M.PenLineJoin.Round };
                var drawing=new M.DrawingGroup();
                using(var dc=drawing.Open())
                {
                    dc.DrawRectangle(M.Brushes.Transparent,null,new W.Rect(0,0,24,24));
                    dc.DrawGeometry(null,pen,geometry);
                }
                drawing.Freeze();
                return new C.Image { Source=new M.DrawingImage(drawing),Width=size,Height=size,VerticalAlignment=W.VerticalAlignment.Center };
            }
            using var stream = new MemoryStream();
            var bitmap=Theme.Icon(key,size*2,ink); // Owned by the shared theme cache.
            bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
            stream.Position=0;
            return new C.Image { Source=BitmapSource(stream),Width=size,Height=size,VerticalAlignment=W.VerticalAlignment.Center };
        }

        static C.StackPanel Caption(string key, string label, Color ink, double size=15)
        {
            var line = new C.StackPanel { Orientation=C.Orientation.Horizontal };
            var glyph=Glyph(key,ink);
            glyph.Margin=new W.Thickness(0,0,10,0);
            line.Children.Add(glyph);
            line.Children.Add(Text(label,size,true,ink));
            return line;
        }

        public void VerifySearch(string theme)
        {
            var total=counts[0].Text;
            search.Text="7-Zip";
            Root.UpdateLayout();
            if(!clearSearch.IsVisible || hint.IsVisible || counts[0].Text!="1/"+total)
                throw new InvalidOperationException("Search filter failed");
            VerifyLayout(theme,View.Programs,"-Search");
            clearSearch.RaiseEvent(new W.RoutedEventArgs(C.Button.ClickEvent));
            Root.UpdateLayout();
            if(search.Text.Length!=0 || clearSearch.IsVisible || !hint.IsVisible || counts[0].Text!=total)
                throw new InvalidOperationException("Clear search failed");
        }

        public void VerifyLayout(string theme, View view, string suffix = "")
        {
            if (Root.ActualWidth < 500 || Root.ActualHeight < 300) throw new InvalidOperationException("Empty WPF host");
            if (view==View.Programs)
            {
                if(nav.IsVisible && tableStart?.IsVisible==true && tableStart.Parent==content)
                {
                    double menuTop=nav.Children[0].TranslatePoint(new W.Point(),Root).Y;
                    double tableTop=tableStart.TranslatePoint(new W.Point(),Root).Y+scroll.VerticalOffset;
                    if(Math.Abs(menuTop-tableTop)>1)
                        throw new InvalidOperationException($"Programs alignment: {menuTop} vs {tableTop}");
                }
                if (tiles.Children.Count!=7 || hint.IsVisible!=(search.Text.Length==0))
                    throw new InvalidOperationException("Dashboard layout failed");
                var latest=owner._rows.Single(r=>r.Name=="7-Zip");
                if (Available(latest)!="26.06" || Source(latest)!="winget") throw new InvalidOperationException("Missing catalog data");
            }
        }
        static M.SolidColorBrush Paint(Color c) => new(M.Color.FromRgb(c.R,c.G,c.B));
        static M.Brush Blue => Paint(Color.FromArgb(9,108,232));
        static C.TextBlock Text(string s, double size = 14, bool bold = false, Color? color = null) => new()
        {
            Text = s, FontSize = size, FontWeight = bold ? W.FontWeights.SemiBold : W.FontWeights.Normal,
            VerticalAlignment = W.VerticalAlignment.Center, TextTrimming = W.TextTrimming.CharacterEllipsis,
            Foreground = Paint(color ?? Theme.P.Text), ToolTip = s
        };
        /// <summary>The app's name as a logo: large DC, a thin line, "Software Updater" in two rows.</summary>
        static C.StackPanel Brand(double large, double small)
        {
            var dc = Text("DC", large, true);
            dc.FontWeight = W.FontWeights.Bold;
            dc.Margin = new W.Thickness(0,0,0,large/15);
            var line = new C.Border { Width = Math.Max(1, large/30), Height = small*2.1, Opacity = .35,
                VerticalAlignment = W.VerticalAlignment.Center, Margin = new W.Thickness(small*.6,0,small*.6,0) };
            var name = Text("Software\nUpdater", small, true);
            dc.ToolTip = name.ToolTip = T("app_title");
            var panel = new C.StackPanel { Orientation = C.Orientation.Horizontal };
            panel.Children.Add(dc);
            panel.Children.Add(line);
            panel.Children.Add(name);
            PaintBrand(panel, Theme.P.Text);
            return panel;
        }
        static void PaintBrand(C.StackPanel panel, Color color)
        {
            foreach (var part in panel.Children)
                if (part is C.TextBlock text) text.Foreground = Paint(color);
                else if (part is C.Border line) line.Background = Paint(color);
        }
        static C.Button Button(object label, Action? action = null, bool primary = false)
        {
            var btn = new C.Button { Content = label, Background = primary ? Blue : Paint(Theme.P.Panel),
                BorderBrush = primary ? Blue : Paint(Theme.P.Border), Foreground = primary ? M.Brushes.White : Paint(Theme.P.Text) };
            if (action != null) btn.Click += (_,_) => action();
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

        static void PaletteResources(W.ResourceDictionary resources)
        {
            resources["DsuInk"]=Paint(Theme.P.Text);
            resources["DsuSurface"]=Paint(Theme.P.Panel);
            resources["DsuBorder"]=Paint(Theme.P.Border);
        }

        public ModernShell(MainForm form)
        {
            owner = form;
            Root.Resources.MergedDictionaries.Add(new W.ResourceDictionary { Source = new Uri("pack://application:,,,/DSU;component/ShellStyles.xaml") });
            PaletteResources(Root.Resources);
            Root.UseLayoutRounding = true;
            Root.Background = Paint(Bg);
            Root.Children.Add(layout);
            Dock(side,aboutNav,C.Dock.Bottom);
            Dock(layout,side,C.Dock.Left);
            layout.Children.Add(new C.Border { Padding = new W.Thickness(15,0,15,8), Child = Body() });
            const int headerHeight = 68, tileHeight = 84;
            var logo = new C.StackPanel { Height = headerHeight + tileHeight + 36, Orientation = C.Orientation.Horizontal };
            // Follow the first group before scrolling, keeping navigation stationary while scrolling.
            Root.LayoutUpdated+=(_,_)=>{
                if(page!=View.Programs || !nav.IsVisible || tableStart?.IsVisible!=true || tableStart.Parent!=content) return;
                double y=tableStart.TranslatePoint(new W.Point(),Root).Y+scroll.VerticalOffset;
                if(y>0 && Math.Abs(logo.Height-y)>.5) logo.Height=y;
            };
            using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("dimex-logo.png")!;
            eagle = BitmapSource(stream);
            logo.Children.Add(new C.Image { Source = eagle, Width = 54, Height = 54, Margin = new W.Thickness(10,18,8,0), VerticalAlignment = W.VerticalAlignment.Top });
            brand.VerticalAlignment = W.VerticalAlignment.Top;
            brand.Height = 54;
            brand.Margin = new W.Thickness(2,18,0,0);
            logo.Children.Add(brand);
            Dock(side,logo,C.Dock.Top);
            Root.SizeChanged+=(_,_)=>SizeDrawer();
            side.Children.Add(nav);
            tiles.Height = tileHeight;
            header.Height = headerHeight;
            search.Background = Paint(Theme.P.Panel);
            search.Foreground = Paint(Theme.P.Text);
            search.BorderBrush = Paint(Theme.P.Border);
            search.ToolTip = T("search");
            search.BorderThickness = new W.Thickness(0);
            search.Padding = new W.Thickness(32,8,8,8);
            find.VerticalAlignment=W.VerticalAlignment.Center;
            find.Margin=new W.Thickness(8,0,12,0);
            clearSearch=Button(Glyph("close",Muted,18),()=>{ search.Clear(); search.Focus(); });
            clearSearch.Visibility=W.Visibility.Collapsed;
            clearSearch.Width=clearSearch.Height=28;
            clearSearch.VerticalAlignment=W.VerticalAlignment.Center;
            clearSearch.Padding=new W.Thickness(0);
            clearSearch.BorderThickness=new W.Thickness(0);
            var input=new C.DockPanel { Width=165 };
            Dock(input,clearSearch,C.Dock.Right);
            input.Children.Add(search);
            find.Children.Add(new C.Border { Child=input,Background=Paint(Theme.P.Panel),BorderBrush=Paint(Theme.P.Border),BorderThickness=new W.Thickness(1),CornerRadius=new W.CornerRadius(7),Padding=new W.Thickness(3) });
            var lens=Glyph("search",Muted,17);
            lens.HorizontalAlignment=W.HorizontalAlignment.Left;
            lens.Margin=new W.Thickness(10,0,0,0);
            lens.IsHitTestVisible=false;
            find.Children.Add(lens);
            hint.Margin=new W.Thickness(36,0,4,0);
            hint.IsHitTestVisible=false;
            find.Children.Add(hint);
            search.TextChanged += (_,_) =>
            {
                bool empty=search.Text.Length==0;
                hint.Visibility=empty?W.Visibility.Visible:W.Visibility.Collapsed;
                clearSearch.Visibility=empty?W.Visibility.Collapsed:W.Visibility.Visible;
                DismissScan();
                HideDetails();
                scroll.ScrollToTop();
                RefreshTiles();
                RenderRows();
            };
            Root.Children.Add(drawer);
            drawer.Background = Paint(Theme.P.Panel);
            drawer.BorderBrush = Paint(Theme.P.Border);
            drawer.BorderThickness = new W.Thickness(1,0,0,0);
            Root.PreviewKeyDown += (_,e) => {
                if (e.Key == System.Windows.Input.Key.Escape)
                {
                    if (drawer.IsVisible) HideDetails();
                    else if(page==View.Log) logSearch.Clear();
                    else search.Clear();
                    e.Handled = true;
                }
            };
        }
        readonly C.DockPanel header = new();
        readonly C.Border jobNotice = new() { Visibility = W.Visibility.Collapsed };

        public void ShowJobResult(List<UpdateItem> done, List<UpdateItem> failed, string summary)
        {
            var color = failed.Count == 0 ? Green : Red;
            if (done.Count == 1 && failed.Count == 0 && done[0] is { Current.Length: > 0, Available.Length: > 0 } item)
                summary = $"{T("done_title")} — {item.Name}   {item.Current} → {item.Available}";

            var line = new C.DockPanel();
            void Dismiss() => jobNotice.Visibility = W.Visibility.Collapsed;
            var close = Button("×", Dismiss);
            close.ToolTip = T("card_close");
            W.Automation.AutomationProperties.SetName(close, T("card_close"));
            Dock(line, close, C.Dock.Right);
            var log = Button(T("btn_log"), () => { Dismiss(); Navigate(View.Log); });
            log.Margin = new W.Thickness(10,0,8,0);
            Dock(line, log, C.Dock.Right);
            var message = Text((failed.Count == 0 ? "✓  " : "⚠  ") + summary, 15, true, color);
            message.TextWrapping = W.TextWrapping.Wrap;
            message.VerticalAlignment = W.VerticalAlignment.Center;
            line.Children.Add(message);
            jobNotice.Child = line;
            jobNotice.Background = Paint(Theme.P.Panel);
            jobNotice.BorderBrush = Paint(color);
            jobNotice.BorderThickness = new W.Thickness(4,1,1,1);
            jobNotice.CornerRadius = new W.CornerRadius(7);
            jobNotice.Margin = new W.Thickness(0,4,0,8);
            jobNotice.Padding = new W.Thickness(12,7,8,7);
            jobNotice.Visibility = W.Visibility.Visible;
        }

        C.DockPanel Body()
        {
            var body = new C.DockPanel();
            Dock(body,header,C.Dock.Top);
            Dock(body,tiles,C.Dock.Top);
            Dock(body,jobNotice,C.Dock.Top);
            Dock(body,notices,C.Dock.Top);
            Dock(body,fixedRows,C.Dock.Top);
            Dock(body,columnBar,C.Dock.Top);
            // Match the viewport after WPF has reserved room for the vertical scrollbar.
            content.SizeChanged+=(_,_)=>columnBar.Width=content.ActualWidth;
            Dock(body,progress,C.Dock.Bottom);
            Dock(body,bar,C.Dock.Bottom);
            scroll.Content = content;
            var layers=new C.Grid();
            layers.Children.Add(scroll);
            layers.Children.Add(scanLayer);
            body.Children.Add(layers);
            SetupScanLayer();
            return body;
        }
        public void FocusSearch() { if(page==View.Log){ logSearch.Focus();logSearch.SelectAll();return; } Navigate(View.Programs); search.Focus(); search.SelectAll(); }
        public void Navigate(View v)
        {
            if(v==View.Log) { history=null; expanded=null; }
            page = v;
            scroll.ScrollToTop();
            RefreshPage();
        }
        bool Busy => State.Checking || State.JobRunning || owner._selfUpdating;
        void RenderNavigation()
        {
            aboutNav.Children.Clear();
            var palette=Theme.Nav(State.Settings.NavColor);
            side.Background=new M.LinearGradientBrush(Paint(palette.Top).Color,Paint(palette.Bottom).Color,90);
            PaintBrand(brand,palette.LightBg?Theme.P.Text:Color.White);
            static M.Brush WhiteTint(byte alpha) => new M.SolidColorBrush(M.Color.FromArgb(alpha,255,255,255));
            foreach(var v in Enum.GetValues<View>())
            {
                bool selected=v==page;
                var title=selected?palette.Strong:palette.LightBg?Color.FromArgb(41,69,111):Color.White;
                var sub=selected || palette.LightBg?Color.FromArgb(82,102,135):Color.White.Blend(palette.Top,.83f);
                var line=new C.DockPanel();
                var disc=new C.Border { Width=32,Height=32,CornerRadius=new W.CornerRadius(16),
                    Margin=new W.Thickness(0,0,10,0),VerticalAlignment=W.VerticalAlignment.Center,
                    Background=selected?Paint(palette.Strong):palette.LightBg?Paint(Color.FromArgb(219,230,248)):WhiteTint(46),
                    Child=Glyph(Symbols[(int)v],!selected && palette.LightBg?palette.Strong:Color.White,19) };
                Dock(line,disc,C.Dock.Left);
                int count=v==View.Programs?owner.RowsFor(Filter.Updates).Count():0;
                if(count>0)
                {
                    var digits=Text(count>99?"99+":count.ToString(),12,true,Color.White);
                    digits.HorizontalAlignment=W.HorizontalAlignment.Center;
                    digits.VerticalAlignment=W.VerticalAlignment.Center;
                    var number=new C.Border { Background=Paint(Color.FromArgb(204,45,53)),CornerRadius=new W.CornerRadius(10),
                        Height=20,Width=count<10?20:double.NaN,VerticalAlignment=W.VerticalAlignment.Center,
                        Padding=count<10?new W.Thickness(0):new W.Thickness(6,0,6,0),Child=digits };
                    Dock(line,number,C.Dock.Right);
                }
                var labels=new C.StackPanel { VerticalAlignment=W.VerticalAlignment.Center };
                labels.Children.Add(Text(T(Pages[(int)v]),15,true,title));
                var detail=v switch {
                    View.Programs=>F("nav_sub_programs",owner._rows.Count),
                    View.Settings=>T("nav_sub_settings"),View.Log=>T("nav_sub_log"),
                    _=>F("nav_sub_about",SelfUpdate.DisplayVersion) };
                labels.Children.Add(Text(detail,12,false,sub));
                line.Children.Add(labels);
                var button=Button(line,()=>Navigate(v));
                button.Background=selected?Paint(Theme.IsDark?Color.FromArgb(232,240,255):Color.White):
                    WhiteTint(palette.LightBg?(byte)140:(byte)26);
                button.BorderBrush=palette.LightBg?Paint(Color.FromArgb(194,212,241)):WhiteTint(46);
                button.HorizontalContentAlignment=W.HorizontalAlignment.Stretch;
                button.Padding=new W.Thickness(9,3,9,3);
                button.Height=50;
                button.Margin=new W.Thickness(8,0,8,8);
                (v==View.About?aboutNav:nav).Children.Add(button);
            }
        }

        public void RefreshPage()
        {
            HideDetails();
            nav.Children.Clear();
            header.Children.Clear();
            hint.Text=T("search");
            search.ToolTip=hint.Text;
            clearSearch.ToolTip=T("search_clear");
            W.Automation.AutomationProperties.SetName(clearSearch,T("search_clear"));
            notices.Children.Clear();
            tiles.Children.Clear();
            RenderNavigation();
            tiles.Visibility = page == View.Programs ? W.Visibility.Visible : W.Visibility.Collapsed;
            if (page == View.Programs)
            {
                download=Button(Glyph("down",Muted),async ()=>await owner.UpdateItems(owner.Chosen().ToList()));
                download.VerticalAlignment=W.VerticalAlignment.Center;
                download.Margin=new W.Thickness(8,0,0,0);
                C.ToolTipService.SetShowOnDisabled(download,true);
                SyncSelection();
                Dock(header,download,C.Dock.Right);
                var check=Button(Glyph("refresh",Accent),async ()=>await owner._tray.RunCheck());
                check.ToolTip=T("tip_check");
                W.Automation.AutomationProperties.SetName(check,T("btn_check_short"));
                check.IsEnabled=!Busy;
                check.VerticalAlignment=W.VerticalAlignment.Center;
                Dock(header,check,C.Dock.Right);
                Dock(header,find,C.Dock.Right);
                var colors=FilterPalette().ToDictionary(x=>x.f);
                for (int i=0;i<Categories.Length;i++)
                {
                    var f = Categories[i];
                    var palette=colors[f];
                    var stack = new C.StackPanel();
                    var group=owner.RowsFor(f);
                    var number=group.Count().ToString();
                    if (search.Text.Trim().Length>0) number=group.Count(Matches)+"/"+number;
                    var count = counts[i] = Text(number,22,true,palette.fg);
                    count.TextAlignment = W.TextAlignment.Center;
                    stack.Children.Add(count);
                    var label = Text(T(Keys[i]),13);
                    var fullLabel=label.Text;
                    var shortLabel=f==Filter.Retired?T("short_retired"):fullLabel;
                    label.TextWrapping = W.TextWrapping.Wrap;
                    label.TextAlignment = W.TextAlignment.Center;
                    stack.Children.Add(label);
                    var inner=new C.DockPanel();
                    var badge=new C.Border { Width=34,Height=34,CornerRadius=new W.CornerRadius(17),
                        Background=Paint(palette.bg),Child=Glyph(f==Filter.Other?"layers":palette.glyph,palette.fg) };
                    Dock(inner,badge,C.Dock.Left);
                    inner.Children.Add(stack);
                    var tile = Button(inner,()=>{ DismissScan(); filter = f; scroll.ScrollToTop(); RefreshPage(); });
                    tile.HorizontalContentAlignment=W.HorizontalAlignment.Stretch;
                    tile.SizeChanged+=(_,_)=>{
                        badge.Visibility=tile.ActualWidth>=160?W.Visibility.Visible:W.Visibility.Collapsed;
                        label.Text=tile.ActualWidth<136?shortLabel:fullLabel;
                        label.FontSize=tile.ActualWidth<112?(f==Filter.Ignored?10.5:12):13;
                    };
                    tile.Padding = new W.Thickness(5,2,5,2);
                    tile.Margin = new W.Thickness(2,0,2,0);
                    tile.Background=Paint(palette.card);
                    tile.BorderBrush=filter==f?Blue:Paint(palette.edge);
                    tile.BorderThickness=new W.Thickness(filter==f?2:1);
                    tiles.Children.Add(tile);
                }
            }
            find.IsEnabled=!Busy;
            tiles.IsEnabled=!Busy;
            if(page==View.Log) { history=null; expanded=null; LogHeader(); }
            var heading=page==View.Programs ? State.JobRunning?T("q_title"):State.Checking?T("sub_checking"):owner._title.Text :
                page==View.Log?T("j_title"):T(Pages[(int)page]);
            var title=new C.DockPanel();
            var glyph=Glyph(page==View.Programs?"refresh":Symbols[(int)page],Accent,25);
            glyph.Margin=new W.Thickness(0,0,12,0);
            Dock(title,glyph,C.Dock.Left);
            headingText=Text(heading,24,true);
            title.Children.Add(headingText);
            header.Children.Add(title);
            if (State.LastError is string error) notices.Children.Add(Text(error,13,false,Red));
            if (State.NewDsu is {} rel && !Busy && page is View.Programs or View.Log)
            {
                var notice=Command("↓   DC Software Updater  "+VersionLabel(rel)+"    ·    "+T("btn_self_update"),()=>Offer(rel),true);
                notice.HorizontalAlignment=W.HorizontalAlignment.Right;
                notices.Children.Add(notice);
            }
            Progress();
            RenderRows();
        }
        C.TextBlock? headingText;
        public void Progress()
        {
            if (State.JobRunning) jobNotice.Visibility = W.Visibility.Collapsed;
            if(page==View.Programs && headingText!=null)
            {
                if(State.Checking) headingText.Text=T("sub_checking");
                if(State.JobRunning) UpdateMeter(State.CurrentPhase,State.CurrentPercent);
            }
            bool show = Busy || owner._showingResult;
            progress.Foreground = Paint(Theme.P.Text);
            progress.Margin = new W.Thickness(4,5,4,2);
            progress.TextTrimming = W.TextTrimming.CharacterEllipsis;
            progress.Text = State.Checking
                ? (page == View.Programs ? "" : T(State.CheckStage))
                : (show ? owner._progText.Text : owner._status.Text);
            progress.Visibility=progress.Text.Length==0 || (page==View.Programs && State.JobRunning)?W.Visibility.Collapsed:W.Visibility.Visible;
            progress.ToolTip = progress.Text;
            UpdateScan();
            bar.Visibility = Busy && !State.Checking && page!=View.Programs ? W.Visibility.Visible : W.Visibility.Collapsed;
            bar.IsIndeterminate = !State.Checking && owner._progBar.Style == ProgressBarStyle.Marquee;
            bar.Value = owner._progBar.Value;
        }

        void RefreshTiles()
        {
            for(int i=0;i<tiles.Children.Count;i++)
            {
                var group=owner.RowsFor(Categories[i]);
                counts[i].Text=(search.Text.Trim().Length>0?group.Count(Matches)+"/":"")+group.Count();
            }
        }
        bool Matches(ProgramRow r) => r.Name.Contains(search.Text.Trim(),StringComparison.CurrentCultureIgnoreCase);
        static string Available(ProgramRow r) => Value(r.Status==RowStatus.Latest && r.Available.Length==0 ? r.Installed : r.Available);
        static string Source(ProgramRow r)
        {
            var src=r.SourceText ?? Choco.SourceName(r.Item?.Source) ?? (r.Status==RowStatus.Latest?"winget":"");
            if (src.Length==0 && r.App?.Scope==InstallScope.Portable) src=T("scope_Portable");
            if (r.Item?.AltSource is {} alt) src+=" +"+Choco.SourceName(alt);
            return Value(src);
        }

        C.Border? tableStart;
        void RenderRows()
        {
            fixedRows.Children.Clear();
            columnBar.Child=null;
            tableStart=null;
            content.Children.Clear();
            content.MaxWidth = page is View.Settings or View.About ? 1160 : double.PositiveInfinity;
            if (page == View.Programs && State.Checking) return;
            if (page == View.Settings) { SettingsPage(); return; }
            if (page == View.About) { AboutPage(); return; }
            activeMeter=null;
            if(page==View.Log) { LogPage(); return; }
            if(State.JobRunning) { QueuePage(State.QueueItems,State.CurrentPhase,State.CurrentPercent); return; }
            if (iconVersion != State.IconsVersion) { icons.Clear(); iconVersion = State.IconsVersion; }
            var list = owner.RowsFor(filter).Where(Matches)
                .OrderBy(r=>r.SortGroup).ThenBy(r=>r.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
            columnBar.Width=content.ActualWidth;
            columnBar.Child=TableHeader("col_name","col_installed","col_available","col_status","col_source");
            if(list.Count==0)
            {
                if(search.Text.Length>0) content.Children.Add(Text(F("search_none",search.Text)));
                return;
            }
            var groups = list.GroupBy(r=>r.Status switch {
                RowStatus.Game => "group_games", RowStatus.Component => "group_components",
                RowStatus.SelfUpdate or RowStatus.SelfUpdating => "group_auto", RowStatus.Store => "rs_store",
                _ => Keys[Array.IndexOf(Categories,Category(r))]
            }).ToList();
            var order = (State.Settings.ProgramGroupOrder ?? new List<string>()).Distinct().ToList();
            // A group that was empty when the order was saved goes to its usual place, not to the bottom.
            for (int i = 0; i < groups.Count; i++)
                if (!order.Contains(groups[i].Key))
                    order.Insert(i == 0 ? 0 : order.IndexOf(groups[i - 1].Key) + 1, groups[i].Key);
            if (filter == Filter.All)
                groups = groups.OrderBy(g => order.IndexOf(g.Key)).ToList();

            void Move(int from, int to)
            {
                int a = order.IndexOf(groups[from].Key), b = order.IndexOf(groups[to].Key);
                (order[a], order[b]) = (order[b], order[a]);
                State.Settings.ProgramGroupOrder = order;
                State.Settings.Save();
                RenderRows();
                var card = (C.Border)content.Children[to];
                card.UpdateLayout();
                card.BringIntoView(new W.Rect(0, 0, 1, 36));
            }

            for (int i = 0; i < groups.Count; i++)
            {
                int index = i;
                var group = groups[i];
                var stack = Group(T(group.Key),group.Count(),
                    filter == Filter.All && i > 0 ? () => Move(index, index - 1) : null,
                    filter == Filter.All && i + 1 < groups.Count ? () => Move(index, index + 1) : null);
                foreach (var r in group) stack.Children.Add(ProgramLine(r));
            }
            // Only separate adjacent groups. The final card ends at the scrollbar track.
            if(content.Children.Count>0 && content.Children[content.Children.Count-1] is C.Border last)
                last.Margin=new W.Thickness(0);
        }

        C.StackPanel Group(string name,int n, Action? up = null, Action? down = null)
        {
            var stack = new C.StackPanel();
            var heading=new C.StackPanel { Orientation=C.Orientation.Horizontal,Margin=new W.Thickness(5,4,0,5) };
            heading.Children.Add(Text(name,15,true));
            heading.Children.Add(new C.Border { Child=Text(n.ToString(),13,true,Accent),Padding=new W.Thickness(9,1,9,1),
                Background=Paint(Theme.P.AccentSoft),CornerRadius=new W.CornerRadius(12),Margin=new W.Thickness(10,0,0,0) });
            void Arrow(string label, Action? move)
            {
                var button = Button(label, () => move?.Invoke());
                button.IsEnabled = move != null;
                button.Margin = new W.Thickness(6,0,0,0);
                button.Padding = new W.Thickness(6,0,6,0);
                heading.Children.Add(button);
            }
            if (up != null || down != null)
            {
                Arrow("↑", up);
                Arrow("↓", down);
            }
            var exp = new C.Expander { Header = heading, Content = stack,
                Foreground = Paint(Theme.P.Text), IsExpanded = !collapsed.Contains(name) };
            exp.Expanded += (_,_)=>collapsed.Remove(name);
            exp.Collapsed += (_,_)=>collapsed.Add(name);
            var card=Panel(exp,7);
            if(page==View.Programs) tableStart??=card;
            content.Children.Add(card);
            return stack;
        }

        C.Grid Columns(params W.UIElement[] cells)
        {
            var grid = new C.Grid { Margin = new W.Thickness(5,5,5,5) };
            double[] widths = page==View.Log?new[]{3.0,1,2.3,1.7,1.5}:new[]{3.2,1.3,1.3,2.3,1.25};
            for (int i=0;i<cells.Length;i++)
            {
                grid.ColumnDefinitions.Add(new C.ColumnDefinition { Width = new W.GridLength(widths[i],W.GridUnitType.Star) });
                C.Grid.SetColumn(cells[i],i);
                grid.Children.Add(cells[i]);
            }
            if(page==View.Programs && !State.JobRunning)
            {
                grid.SizeChanged+=(_,_)=>{
                    bool narrow=grid.ActualWidth<690;
                    grid.ColumnDefinitions[4].Width=narrow?new W.GridLength(0):new W.GridLength(widths[4],W.GridUnitType.Star);
                    cells[4].Visibility=narrow?W.Visibility.Collapsed:W.Visibility.Visible;
                };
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
        C.Button download=new();
        C.CheckBox selectAll=new();
        void SyncSelection()
        {
            int count=owner.Chosen().Count(), total=State.Actionable.Count();
            bool enabled=!Busy && count>0;
            download.IsEnabled=enabled;
            download.Background=enabled?Blue:Paint(Theme.P.Panel);
            download.Content=enabled?Caption("down",count.ToString(),Color.White):Glyph("down",Muted);
            var tip=count==0?T("tip_update_none"):count<total?F("tip_update_sel",count):F("tip_update_all",total);
            download.ToolTip=tip;
            W.Automation.AutomationProperties.SetName(download,tip);
            selectAll.IsChecked=count==0?false:count==total?true:null;
            selectAll.IsEnabled=!Busy && total>0 && filter!=Filter.Other;
        }

        C.TextBlock ProgramLink(ProgramRow row)
        {
            var label=Text(row.Name,15);
            label.ToolTip=null;
            label.HorizontalAlignment=W.HorizontalAlignment.Left;
            if(row.App is not {} app) return label;
            Task<string?>? lookup=null;
            Task<string?> Resolve()=>lookup??=Task.Run(()=>ProgramPath(app));
            label.MouseEnter+=async (_,_)=>{
                var path=await Resolve();
                if(path==null || !label.IsLoaded || !label.IsMouseOver) return;
                label.ToolTip=path;
                label.TextDecorations=W.TextDecorations.Underline;
            };
            label.MouseLeave+=(_,_)=>label.TextDecorations=null;
            label.PreviewMouseLeftButtonDown+=async (_,e)=>{
                e.Handled=true;
                var path=await Resolve();
                if(!label.IsLoaded) return;
                var folder=path==null?null:Path.IsPathFullyQualified(path)?Path.GetDirectoryName(path):
                    Environment.ExpandEnvironmentVariables(app.InstallLocation??"");
                if(string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) { Details(row); return; }
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe")
                    { ArgumentList={folder} }); }
                catch(System.ComponentModel.Win32Exception) { Details(row); }
            };
            return label;
        }

        C.Grid ProgramLine(ProgramRow r)
        {
            var name = new C.DockPanel();
            var box=new C.CheckBox { VerticalAlignment=W.VerticalAlignment.Center,
                Margin=new W.Thickness(0,0,7,0),IsEnabled=owner.Checkable(r) && !Busy };
            W.Automation.AutomationProperties.SetName(box,r.Name);
            if(box.IsEnabled)
            {
                var id=r.Item!.Id;
                box.IsChecked=!owner._unchecked.Contains(id);
                box.Click+=(_,e)=>{
                    e.Handled=true;
                    if(box.IsChecked==true) owner._unchecked.Remove(id); else owner._unchecked.Add(id);
                    owner.UpdateUpdateAllButton();
                    SyncSelection();
                };
            }
            Dock(name,box,C.Dock.Left);
            Dock(name,AppImage(r.Name,r.IconKey),C.Dock.Left);
            name.Children.Add(ProgramLink(r));
            var pill=StatusBadge(r);
            var line=Columns(name,Text(Value(r.Installed),14),Text(Available(r),14),pill,Text(Source(r),13));
            foreach(W.FrameworkElement cell in line.Children)
                if(cell!=name) cell.HorizontalAlignment=W.HorizontalAlignment.Center;
            AddDividers(line,false);
            var row=Row(line,()=>Details(r));
            var grid=new C.Grid();
            row.Margin=new W.Thickness(0,0,38,0);
            grid.Children.Add(row);
            var more=Button(Glyph("dots",Muted,18));
            more.Click+=(_,_)=>Menu(r,more);
            more.ToolTip=T("more_dsu");
            more.HorizontalAlignment=W.HorizontalAlignment.Right;
            more.BorderThickness=new W.Thickness(0);
            grid.Children.Add(more);
            grid.MouseRightButtonUp+=(_,e)=>{Menu(r,grid,true);e.Handled=true;};
            return grid;
        }
        static string Value(string? value) => string.IsNullOrWhiteSpace(value) ? "—" : value;
        static readonly string[] Sections = { "basic_dsu", "set_sources", "alerts_dsu", "sc_selfupd", "files_dsu" };
        int section;

        public void VerifySettings(string theme)
        {
            for (int i=1; i<=Sections.Length; i++)
            {
                var tabs=(C.WrapPanel)content.Children[0];
                var button=(C.Button)tabs.Children[i%Sections.Length];
                button.RaiseEvent(new W.RoutedEventArgs(C.Button.ClickEvent));
                Root.UpdateLayout();
                if (owner._modern!=this || page!=View.Settings || section!=i%Sections.Length || content.Children.Count<2)
                    throw new InvalidOperationException("Settings navigation left the modern shell");
                VerifyLayout(theme,View.Settings);
            }
        }
        static C.StackPanel Block(string icon, string title)
        {
            var stack=new C.StackPanel();
            var head=Caption(icon,title,Theme.P.Text,18);
            head.Margin=new W.Thickness(0,0,0,12);
            stack.Children.Add(head);
            return stack;
        }
        static void Field(C.StackPanel stack,string label,W.FrameworkElement control,string? key=null)
        {
            var line=new C.DockPanel { Margin=new W.Thickness(0,12,0,12) };
            control.VerticalAlignment=W.VerticalAlignment.Center;
            Dock(line,control,C.Dock.Right);
            var symbol=key switch {
                "set_theme"=>"moon","set_lang"=>"languages","set_navcolor"=>"palette","theme_restart"=>"rotate-ccw",
                "s_auto"=>"calendar-check","s_interval"=>"clock","at_start"=>"play","set_autostart"=>"power",
                "set_close"=>"panel-top-close","set_shortcuts"=>"trash-2","set_notify"=>"bell-ring",
                "s_winget"=>"terminal","s_store"=>"shopping-bag","s_choco"=>"package","s_web" or "s_vendors"=>"globe",
                "s_nv"=>"monitor-cog","s_studio"=>"brush","s_wu"=>"panels-top-left",
                "s_selfupd"=>"cloud-download","set_testbuilds"=>"flask-conical",_=>"folder-open" };
            var color=key switch {
                "set_theme" or "set_navcolor" or "set_testbuilds" or "s_studio"=>Theme.IsDark?Color.Plum:Color.SlateBlue,
                "s_auto" or "at_start" or "s_nv" or "s_selfupd"=>Green,
                "set_notify" or "s_choco" or "set_shortcuts"=>Orange,_=>Accent };
            Dock(line,Badge(symbol,color),C.Dock.Left);
            var labels=new C.StackPanel { VerticalAlignment=W.VerticalAlignment.Center };
            var caption=Text(label,15,true);
            caption.TextWrapping=W.TextWrapping.Wrap;
            caption.Margin=new W.Thickness(0,0,12,0);
            labels.Children.Add(caption);
            var help=key switch { "s_vendors"=>"src_vendors","s_interval"=>"interval_hint","s_auto"=>"auto_hint","at_start"=>"at_start_hint",
                "set_theme"=>"theme_hint","set_lang"=>"lang_hint",_=>null };
            if(help!=null) labels.Children.Add(Text(T(help),13,false,Muted));
            line.Children.Add(labels);
            stack.Children.Add(line);
        }
        void Toggle(C.StackPanel stack,string key,bool value,Action<bool> set,bool enabled=true)
        {
            var toggle=new C.Primitives.ToggleButton { IsChecked=value, IsEnabled=!Busy && enabled,
                Style=(W.Style)Root.FindResource("DsuSwitch"), ToolTip=T(key) };
            W.Automation.AutomationProperties.SetName(toggle,T(key));
            toggle.Click+=(_,_)=>{ set(toggle.IsChecked==true); State.Settings.Save(); RenderRows(); };
            Field(stack,T(key),toggle,key);
        }
        void SettingsPage()
        {
            var s=State.Settings;
            var tabs=new C.WrapPanel { Margin=new W.Thickness(0,0,0,15) };
            var labels=Sections;
            foreach (var index in Enumerable.Range(0,labels.Length))
            {
                var tab=Button(T(labels[index]),()=>{section=index;scroll.ScrollToTop();RenderRows();});
                tab.Background=M.Brushes.Transparent;
                tab.BorderThickness=new W.Thickness(0,0,0,section==index?3:0);
                tab.BorderBrush=Blue;
                if(section==index) { tab.Foreground=Paint(Accent); tab.FontWeight=W.FontWeights.SemiBold; }
                tab.Margin=new W.Thickness(0,0,8,4);
                tab.FontSize=14;
                tabs.Children.Add(tab);
            }
            content.Children.Add(tabs);
            if (section==0)
            {
                var look=Block("monitor",T("sc_look"));
                var line=new C.WrapPanel();
                foreach (var key in new[]{"light","dark","system"})
                {
                    var preview=new C.StackPanel();
                    var mini=new C.Grid { Width=100, Height=48 };
                    mini.Background=key=="system" ? new M.LinearGradientBrush(M.Colors.WhiteSmoke,M.Colors.MidnightBlue,35) : Paint(key=="dark"?Theme.Dark.Bg:Theme.Light.Bg);
                    mini.Children.Add(new C.Border { Background=Blue,Width=25,Height=8,HorizontalAlignment=W.HorizontalAlignment.Left,Margin=new W.Thickness(5,0,0,0) });
                    foreach (int y in new[]{8,21,34}) mini.Children.Add(new C.Border { Height=6, Background=M.Brushes.SlateGray,Opacity=.45,VerticalAlignment=W.VerticalAlignment.Top, Margin=new W.Thickness(38,y,6,0) });
                    preview.Children.Add(mini);
                    var caption=Text(T("theme_"+key),13,true);
                    caption.TextAlignment=W.TextAlignment.Center;
                    preview.Children.Add(caption);
                    var choice=Button(preview,()=>{s.Theme=key;s.Save();RenderRows();});
                    choice.Margin=new W.Thickness(6,0,0,0);
                    choice.Padding=new W.Thickness(6);
                    if (s.Theme==key) { choice.BorderBrush=Blue;choice.BorderThickness=new W.Thickness(2); }
                    line.Children.Add(choice);
                }
                Field(look,T("set_theme"),line,"set_theme");
                if (Theme.IsDark!=(s.Theme=="dark" || s.Theme=="system" && Theme.WindowsAppsDark()))
                {
                    var restart=Button(T("btn_restart"),owner.Restart,true);
                    restart.IsEnabled=!Busy;
                    Field(look,T("theme_restart"),restart,"theme_restart");
                }
                var languages=new C.ComboBox { ItemsSource=new[]{"English","Română","Русский"},Width=190,Padding=new W.Thickness(9),
                    SelectedIndex=Lang switch { "en"=>0,"ro"=>1,_=>2 },IsEnabled=!Busy };
                languages.SelectionChanged+=(_,_)=>{
                    if(languages.SelectedIndex<0)return;
                    var lang=new[]{"en","ro","ru"}[languages.SelectedIndex];
                    if(lang!=Lang)owner.BeginInvoke(new Action(()=>owner.SetLanguage(lang)));
                };
                Field(look,T("set_lang"),languages,"set_lang");
                var colors=new C.WrapPanel();
                foreach (var key in Theme.NavKeys)
                {
                    var swatch=new C.Border { Background=Paint(Theme.Nav(key).Strong),Width=38,Height=20,CornerRadius=new W.CornerRadius(5) };
                    if (s.NavColor==key) swatch.Child=Glyph("check",Color.White,16);
                    var pick=Button(swatch,()=>{
                        s.NavColor=key;
                        s.Save();
                        owner.ApplyNavColor();
                        Theme.Caption(owner,Theme.Nav("light"));
                        RefreshPage();
                    });
                    pick.ToolTip=T("navc_"+key);
                    W.Automation.AutomationProperties.SetName(pick,T("navc_"+key));
                    pick.Margin=new W.Thickness(5,0,0,0);
                    colors.Children.Add(pick);
                }
                Field(look,T("set_navcolor"),colors,"set_navcolor");
                content.Children.Add(Panel(look,20));
                var checks=Block("refresh",T("sc_check"));
                Toggle(checks,"s_auto",s.AutoCheck,v=>{s.AutoCheck=v;owner._tray.Reschedule();});
                var hours=new C.ComboBox { ItemsSource=Enumerable.Range(1,168).ToArray(),Width=140,Padding=new W.Thickness(8),
                    SelectedIndex=Math.Clamp(s.CheckIntervalHours,1,168)-1,IsEnabled=s.AutoCheck&&!Busy };
                hours.SelectionChanged+=(_,_)=>{ if(hours.SelectedItem is int n){s.CheckIntervalHours=n;s.Save();owner._tray.Reschedule();} };
                Field(checks,T("s_interval"),hours,"s_interval");
                Toggle(checks,"at_start",s.CheckAtStartup,v=>s.CheckAtStartup=v);
                Toggle(checks,"set_autostart",s.AutoStart,v=>{s.AutoStart=v; Settings.ApplyAutoStart(v);});
                content.Children.Add(Panel(checks,20));
                var behavior=Block("sliders-horizontal",T("behavior_dsu"));
                var close=new C.ComboBox { ItemsSource=new[]{T("set_close_ask"),T("set_close_exit")},
                    SelectedIndex=s.CloseAction=="exit"?1:0, Padding=new W.Thickness(8), MinWidth=190 };
                close.SelectionChanged+=(_,_)=>{
                    if(close.SelectedIndex<0)return;
                    s.CloseAction=close.SelectedIndex==1?"exit":"ask";
                    s.Save();
                };
                Field(behavior,T("set_close"),close,"set_close");
                Toggle(behavior,"set_shortcuts",s.DeleteNewShortcuts,v=>s.DeleteNewShortcuts=v);
                content.Children.Add(Panel(behavior,20));
            }
            if (section==1)
            {
                var sources=Block("database",T("set_sources"));
                Toggle(sources,"s_winget",s.SourceWinget,v=>s.SourceWinget=v);
                Toggle(sources,"s_store",s.SourceMsStore,v=>s.SourceMsStore=v);
                bool choco=Choco.FindExe()!=null;
                Toggle(sources,"s_choco",choco&&s.SourceChoco,v=>s.SourceChoco=v,choco);
                if(!choco)sources.Children.Add(Command(T("s_choco_none"),()=>SelfUpdate.OpenUrl("https://chocolatey.org/install")));
                else if(MainForm._chocoStatus is {} chocoStatus) sources.Children.Add(Note(chocoStatus));
                if(MainForm._wingetStatus is {} wingetStatus) sources.Children.Insert(2,Note(wingetStatus));
                Toggle(sources,"s_vendors",s.SourceVendors,v=>s.SourceVendors=v);
                Toggle(sources,"s_web",s.SourceWeb,v=>s.SourceWeb=v);
                Toggle(sources,"s_nv",s.SourceNvidia,v=>s.SourceNvidia=v);
                Toggle(sources,"s_studio",s.NvidiaStudio,v=>s.NvidiaStudio=v,s.SourceNvidia);
                Toggle(sources,"s_wu",s.SourceWinUpdate,v=>s.SourceWinUpdate=v);
                sources.Children.Add(Text(T("src_applied"),13,false,Muted));
                content.Children.Add(Panel(sources,20));
            }
            if(section==2)
            {
                var alerts=Block("bell",T("alerts_dsu"));
                Toggle(alerts,"set_notify",s.NotifyOnUpdates,v=>s.NotifyOnUpdates=v);
                content.Children.Add(Panel(alerts,20));
            }
            if(section==3) SelfPanel();
            if(section==4) FilesPage();
        }

        static C.TextBlock Note(string label)
        {
            var text=Text(label,14,false,Muted);
            text.TextWrapping=W.TextWrapping.Wrap;
            text.Margin=new W.Thickness(0,0,0,8);
            return text;
        }

        static C.Button Command(string label,Action action,bool primary=false)
        {
            var button=Button(label,action,primary);
            button.Margin=new W.Thickness(0,5,9,0);
            button.HorizontalAlignment=W.HorizontalAlignment.Left;
            button.FontSize=14;
            return button;
        }

        void FilesPage()
        {
            var settings=State.Settings;
            var folders=Block("folder",T("set_portable"));
            void SaveFolders()
            {
                settings.Save();
                RenderRows();
                _=State.RefreshPortableAsync();
            }
            foreach(var path in settings.PortableFolders)
            {
                var remove=Command(T("btn_remove"),()=>{
                    if(settings.PortableFolders.Remove(path)) SaveFolders();
                });
                remove.IsEnabled=!Busy;
                Field(folders,path,remove);
            }
            var add=Command(T("btn_add"),()=>{
                var picker=new Microsoft.Win32.OpenFolderDialog { Title=T("set_portable") };
                if(picker.ShowDialog()!=true || settings.PortableFolders.Contains(picker.FolderName,StringComparer.OrdinalIgnoreCase))return;
                settings.PortableFolders.Add(picker.FolderName);
                SaveFolders();
            },true);
            add.IsEnabled=!Busy;
            folders.Children.Add(add);
            content.Children.Add(Panel(folders,20));

            var bundles=Block("package-open",T("set_bundles"));
            bundles.Children.Add(Note(T("set_bundles_hint")));
            var commands=new C.WrapPanel { IsEnabled=!Busy };
            commands.Children.Add(Command(T("bundle_export"),async()=>await owner.ExportBundle(),true));
            commands.Children.Add(Command(T("bundle_import"),async()=>await owner.ImportBundle()));
            bundles.Children.Add(commands);
            content.Children.Add(Panel(bundles,20));

            var data=Block("hard-drive",T("sc_data"));
            data.Children.Add(Note(T("sd_hint")));
            data.Children.Add(Panel(Note(Settings.DataDir)));
            var actions=new C.WrapPanel();
            actions.Children.Add(Command(T("sd_open"),owner.OpenDataFolder,true));
            actions.Children.Add(Command(T("sd_copy"),owner.CopyDataPath));
            data.Children.Add(actions);
            content.Children.Add(Panel(data,20));
        }
        public void VerifyAbout(string theme)
        {
            content.Children.Clear();
            AboutPage(true);
            Root.UpdateLayout();
            if(notices.Children.Count!=0 || content.Children.Count!=6) throw new InvalidOperationException("About layout");
            VerifyLayout(theme,View.About,"-Latest");
        }

        bool checkingSelf;
        void SelfPanel(bool previewLatest=false)
        {
            var updates=new C.StackPanel();
            updates.Children.Add(Text(T("sc_selfupd"),19,true));
            var release=State.NewDsu;
            var line=new C.DockPanel { Margin=new W.Thickness(0,14,0,14) };
            var action=Button(Caption(release==null?"refresh":"down",T(release==null?"btn_self_check":"btn_self_update"),Color.White),async ()=>{
                if(checkingSelf || Busy) return;
                if(release!=null) { Offer(release); return; }
                checkingSelf=true;
                RenderRows();
                try { await State.CheckSelfAsync(); }
                finally { checkingSelf=false; RefreshPage(); }
            },true);
            action.IsEnabled=!Busy&&!checkingSelf;
            action.Padding=new W.Thickness(18,9,18,9);
            Dock(line,action,C.Dock.Right);
            bool latest=previewLatest || State.SelfStatus==T("self_latest")&&!checkingSelf;
            var color=latest?Green:Accent;
            Dock(line,Badge(latest?"check":release!=null?"down":"refresh",color),C.Dock.Left);
            var status=Text(checkingSelf?T("self_checking"):release!=null?F("self_new",VersionLabel(release)):
                latest?T("self_latest"):State.SelfStatus.Length>0?State.SelfStatus:SelfUpdate.DisplayVersion,16,true,color);
            status.TextWrapping=W.TextWrapping.Wrap;
            line.Children.Add(status);
            updates.Children.Add(line);
            updates.Children.Add(new C.Border { Background=Paint(Theme.P.Border),Height=1 });
            if(page==View.Settings) Toggle(updates,"s_selfupd",State.Settings.CheckSelfUpdate,v=>State.Settings.CheckSelfUpdate=v);
            Toggle(updates,"set_testbuilds",State.Settings.TestBuilds,v=>{
                State.Settings.TestBuilds=v;
                State.ResetSelfCheck();
                RefreshPage();
            },!checkingSelf);
            content.Children.Add(Panel(updates,20));
        }

        void AboutPage(bool previewLatest=false)
        {
            var hero=new C.Grid { Height=178 };
            var waves=new C.Grid { Width=640,HorizontalAlignment=W.HorizontalAlignment.Right };
            foreach(var path in new[]{
                "M0,174 C220,170 240,0 420,55 S590,140 640,32 L640,178 L0,178Z",
                "M0,178 C380,160 340,155 444,38 S590,85 640,0 L640,74 C400,10 480,185 0,178Z",
                "M0,178 C300,150 230,34 431,91 S568,94 640,108 L640,162 C410,54 425,163 0,178Z" })
            {
                var fill=new M.LinearGradientBrush();
                fill.StartPoint=new W.Point(0,0); fill.EndPoint=new W.Point(1,.4);
                fill.GradientStops.Add(new(M.Colors.Transparent,0));
                fill.GradientStops.Add(new(M.Color.FromArgb(16,38,156,255),.42));
                fill.GradientStops.Add(new(M.Color.FromArgb(131,24,137,249),.74));
                fill.GradientStops.Add(new(M.Color.FromArgb(24,77,183,255),1));
                waves.Children.Add(new System.Windows.Shapes.Path { Data=M.Geometry.Parse(path),Fill=fill });
            }
            hero.Children.Add(waves);
            var heroRow=new C.StackPanel { Orientation=C.Orientation.Horizontal,VerticalAlignment=W.VerticalAlignment.Center };
            heroRow.Children.Add(new C.Image { Source=eagle,Width=114,Height=114,Margin=new W.Thickness(28,0,22,0) });
            var name=new C.StackPanel { VerticalAlignment=W.VerticalAlignment.Center };
            name.Children.Add(Brand(50,22));
            var build=Text(CurrentLabel+"   ·   "+SelfUpdate.Variant+"   ·   x64",16,false,Muted);
            build.HorizontalAlignment=W.HorizontalAlignment.Center;
            name.Children.Add(build);
            heroRow.Children.Add(name);
            hero.Children.Add(heroRow);
            var banner=Panel(hero,0);
            banner.SizeChanged+=(_,_)=>{
                hero.Clip=new M.RectangleGeometry(new W.Rect(0,0,hero.ActualWidth,hero.ActualHeight),10,10);
                waves.Opacity=Math.Clamp((hero.ActualWidth-530)/430,0,1);
            };
            banner.Margin=new W.Thickness(0,0,0,20);
            banner.Background=new M.LinearGradientBrush(Paint(Theme.P.Panel).Color,Paint(Theme.P.AccentSoft).Color,15);
            content.Children.Add(banner);
            var description=Text(T("about_what"),15);
            description.TextWrapping=W.TextWrapping.Wrap;
            description.TextTrimming=W.TextTrimming.None;
            description.LineHeight=22;
            description.ToolTip=null;
            description.Margin=new W.Thickness(4,0,4,18);
            content.Children.Add(description);
            SelfPanel(previewLatest);
            var title=Text(T("links_dsu"),19,true);
            title.Margin=new W.Thickness(0,10,0,12);
            content.Children.Add(title);
            foreach(var (key,path) in new[]{("dsu_git",""),("versions_dsu","/releases")})
            {
                var line=new C.DockPanel();
                Dock(line,Text("↗",19,false,Muted),C.Dock.Right);
                if(path=="")
                {
                    Dock(line,new System.Windows.Shapes.Path { Data=(M.Geometry)Root.FindResource("GitHubMark"),
                        Fill=Paint(Theme.P.Text),Stretch=M.Stretch.Uniform,Width=23,Height=23,
                        Margin=new W.Thickness(0,0,10,0) },C.Dock.Left);
                    line.Children.Add(Text(T(key),15,true));
                }
                else line.Children.Add(Caption("clock",T(key),Accent));
                var link=Button(line,()=>SelfUpdate.OpenUrl("https://github.com/dimexmd/DSU"+path));
                link.HorizontalContentAlignment=W.HorizontalAlignment.Stretch;
                link.Padding=new W.Thickness(18,10,18,10);
                link.Margin=new W.Thickness(0,0,0,5);
                content.Children.Add(link);
            }
        }
    }
}
