using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;
using static DSU.Loc;

namespace DSU;

public sealed partial class MainForm
{
    DialogResult Prompt(string text, string title, MessageBoxButtons buttons = MessageBoxButtons.OK,
        MessageBoxIcon icon = MessageBoxIcon.None, MessageBoxDefaultButton focus = MessageBoxDefaultButton.Button1)
        => _modern?.Prompt(text,title,buttons) ?? MessageBox.Show(this,text,title,buttons,icon,focus);

    sealed partial class ModernShell
    {
        sealed class Popup
        {
            public readonly W.Window Window;
            public readonly C.StackPanel Body = new();
            public readonly C.WrapPanel Actions = new() { HorizontalAlignment=W.HorizontalAlignment.Right };
            public readonly C.DockPanel Header = new() { Margin=new W.Thickness(0,0,0,16) };
            public DialogResult Result = DialogResult.Cancel;

            public Popup(MainForm parent,string title,double width=510)
            {
                var layout=new C.DockPanel { Margin=new W.Thickness(22) };
                Window=new W.Window {
                    Title=title, Content=layout, Background=Paint(Bg), Foreground=Paint(Theme.P.Text),
                    FontFamily=new M.FontFamily("Segoe UI"), FontSize=14, Width=width,
                    MaxHeight=Math.Min(740,W.SystemParameters.WorkArea.Height*.9),
                    SizeToContent=W.SizeToContent.Height, ResizeMode=W.ResizeMode.NoResize,
                    ShowInTaskbar=false, WindowStartupLocation=W.WindowStartupLocation.CenterOwner
                };
                new W.Interop.WindowInteropHelper(Window).Owner=parent.Handle;
                Window.Resources.MergedDictionaries.Add(new W.ResourceDictionary {
                    Source=new Uri("pack://application:,,,/DSU;component/ShellStyles.xaml") });
                PaletteResources(Window.Resources);
                var heading=Text(title,20,true);
                heading.TextWrapping=W.TextWrapping.Wrap;
                Header.Children.Add(heading);
                Dock(layout,Header,C.Dock.Top);
                Dock(layout,Actions,C.Dock.Bottom);
                layout.Children.Add(new C.ScrollViewer { Content=Body,VerticalScrollBarVisibility=C.ScrollBarVisibility.Auto });
            }

            public C.Button Add(string label,DialogResult result,bool primary=false)
            {
                var b=Command(label,()=>{ Result=result; Window.Close(); },primary);
                b.MinWidth=96;
                Actions.Children.Add(b);
                return b;
            }

            public bool Accept(string label)
            {
                Add(T("close_cancel"),DialogResult.Cancel).IsCancel=true;
                Add(label,DialogResult.OK,true);
                Window.ShowDialog();
                return Result==DialogResult.OK;
            }
        }

        public DialogResult Prompt(string text,string title,MessageBoxButtons buttons=MessageBoxButtons.OK)
        {
            var p=new Popup(owner,title);
            p.Body.Children.Add(Panel(Note(text)));
            if(buttons==MessageBoxButtons.OK)
                p.Add(T("card_close"),DialogResult.OK,true).IsDefault=true;
            else if(buttons==MessageBoxButtons.OKCancel)
                return p.Accept(T("btn_self_update")) ? DialogResult.OK : DialogResult.Cancel;
            else
            {
                if(buttons==MessageBoxButtons.YesNoCancel) p.Add(T("close_cancel"),DialogResult.Cancel).IsCancel=true;
                p.Add(T("answer_no"),DialogResult.No);
                p.Add(T("answer_yes"),DialogResult.Yes,true);
            }
            p.Window.ShowDialog();
            return p.Result;
        }

        static C.CheckBox Choice(string label,bool value=false) => new() {
            Content=Text(label), IsChecked=value, Foreground=Paint(Theme.P.Text), Margin=new W.Thickness(0,6,0,10) };

        public string ExitPrompt()
        {
            var p=new Popup(owner,T("close_heading"));
            p.Body.Children.Add(Note(T("close_text")));
            var remember=Choice(T("close_remember"));
            p.Body.Children.Add(remember);
            if(!p.Accept(T("close_exit"))) return "cancel";
            if(remember.IsChecked==true) { State.Settings.CloseAction="exit"; State.Settings.Save(); }
            return "exit";
        }

        public void CheckPrograms(List<ProgramRow> rows,string? smoke=null)
        {
            if(Busy || rows.Count==0) return;
            var first=rows[0];
            var single=rows.Count==1;
            var p=new Popup(owner,single?first.Name:T("app_title"));
            var logo=Glyph("grid",Accent,38);
            if(single && first.IconKey is {} key && State.IconsByKey.TryGetValue(key,out var bitmap))
            {
                using var stream=new MemoryStream();
                bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
                stream.Position=0;
                logo.Source=BitmapSource(stream);
            }
            logo.Margin=new W.Thickness(0,0,14,0);
            p.Header.Children.Insert(0,logo);
            var info=new C.StackPanel();
            var available=Text("…",16,true);
            if(single)
            {
                var versions=new C.Primitives.UniformGrid { Columns=2 };
                foreach(var (label,value) in new[]{("col_installed",Text(Value(first.Installed),16,true)),("col_available",available)})
                {
                    var column=new C.StackPanel();
                    column.Children.Add(Note(T(label)));
                    column.Children.Add(value);
                    versions.Children.Add(column);
                }
                info.Children.Add(versions);
                p.Body.Children.Add(Panel(info,16));
            }
            var status=Text(F("one_checking",first.Name),15,true,Accent);
            status.TextWrapping=W.TextWrapping.Wrap;
            status.Margin=new W.Thickness(0,8,0,12);
            p.Body.Children.Add(status);
            var bar=new C.ProgressBar { Height=4,IsIndeterminate=true,Foreground=Blue,Background=Paint(Theme.P.Border),
                BorderThickness=new W.Thickness(0),Margin=new W.Thickness(0,0,0,12) };
            p.Body.Children.Add(bar);
            var close=p.Add(T("card_close"),DialogResult.OK,true);
            close.Visibility=W.Visibility.Collapsed;
            bool running=true,verified=false;
            p.Window.Closing+=(_,e)=>e.Cancel=running;
            p.Window.ContentRendered+=async (_,_)=>{
                if(!running) return;
                try
                {
                    int found=0;
                    var errors=new List<string>();
                    foreach(var row in rows)
                    {
                        status.Text=F("one_checking",row.Name);
                        var (message,update)=smoke==null ? await State.CheckOneAsync(row,errors.Add) : (F("one_latest",row.Name),false);
                        if(update) found++;
                        if(!single) continue;
                        var current=State.BuildRows().FirstOrDefault(x=>row.App!=null ? x.App==row.App :
                            row.Item!=null && x.Item?.Id==row.Item.Id && x.Item?.Source==row.Item.Source);
                        bool latest=message==F("one_latest",row.Name) || message==T("store_none");
                        available.Text=errors.Count>0 ? "—" : latest ? Value(row.Installed) : Value(current?.Available);
                        status.Text=latest ? "✓  "+T("card_latest") : message.Length>0 ? message : T("sb_failed");
                        status.Foreground=Paint(errors.Count>0 || message.Length==0 ? Red : latest ? Green : Accent);
                        if(drawer.IsVisible && current!=null) Details(current);
                    }
                    if(!single) status.Text=F("many_checked",rows.Count,found)+"\n"+string.Join("\n",errors);
                }
                catch(Exception ex) { status.Text=ex.Message; status.Foreground=Paint(Red); available.Text="—"; }
                finally
                {
                    running=false;
                    bar.IsIndeterminate=false;
                    bar.Visibility=W.Visibility.Collapsed;
                    close.Visibility=W.Visibility.Visible;
                    close.IsDefault=true;
                    close.Focus();
                    if(smoke!=null)
                    {
                        p.Window.UpdateLayout();
                        verified=available.Text=="26.06" && status.Text.Contains(T("card_latest"));
                        if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true")
                        {
                            var root=(C.DockPanel)p.Window.Content;
                            var frame=new M.Imaging.RenderTargetBitmap((int)root.ActualWidth+44,(int)root.ActualHeight+44,96,96,M.PixelFormats.Pbgra32);
                            frame.Render(p.Window);
                            using var output=File.Create($"ui-check/{smoke}-SingleCheck.png");
                            var png=new M.Imaging.PngBitmapEncoder();
                            png.Frames.Add(M.Imaging.BitmapFrame.Create(frame));
                            png.Save(output);
                        }
                        p.Window.Close();
                    }
                }
            };
            p.Window.ShowDialog();
            if(smoke!=null && !verified) throw new InvalidOperationException("Single check failed: "+smoke);
        }

        public PackageOptions? Options(string name,PackageOptions current)
        {
            var p=new Popup(owner,F("opt_title",name));
            var scopes=new[]{"","machine","user"};
            var scope=new C.ComboBox { ItemsSource=new[]{T("opt_scope_auto"),T("opt_scope_machine"),T("opt_scope_user")},
                SelectedIndex=Math.Max(0,Array.IndexOf(scopes,current.Scope)),Padding=new W.Thickness(8) };
            var interactive=Choice(T("opt_interactive"),current.Interactive);
            var skip=Choice(T("opt_skiphash"),current.SkipHash);
            p.Body.Children.Add(Note(T("opt_scope")));
            p.Body.Children.Add(scope);
            p.Body.Children.Add(interactive);
            p.Body.Children.Add(skip);
            p.Body.Children.Add(Note(T("opt_skiphash_warn")));
            return p.Accept(T("opt_save")) ? new PackageOptions { Scope=scopes[Math.Max(0,scope.SelectedIndex)],
                Interactive=interactive.IsChecked==true,SkipHash=skip.IsChecked==true } : null;
        }

        public string? Map(InstalledApp app,List<WingetEntry> found)
        {
            var p=new Popup(owner,T("map_title"),660);
            p.Body.Children.Add(Note(F("map_text",app.Name,Value(app.Version))));
            var best=found.FirstOrDefault(f=>Scanner.SameApp(f.Name,app.Name))??found[0];
            string id=best.Id;
            foreach(var f in found)
            {
                var radio=new C.RadioButton { Content=Text($"{f.Name}   ·   {f.Id}   ·   {f.Version}"),ToolTip=f.Id,
                    IsChecked=f==best,Margin=new W.Thickness(0,6,0,6) };
                radio.Checked+=(_,_)=>id=f.Id;
                p.Body.Children.Add(radio);
            }
            return p.Accept(T("map_ok")) ? id : null;
        }

        public List<(string id,string source)> Bundle(List<(string id,string source)> packages,int installed)
        {
            var p=new Popup(owner,T("bundle_title"),620);
            p.Body.Children.Add(Note(F("bundle_text",packages.Count,installed)));
            var boxes=packages.Select(x=>Choice(x.id+"   ·   "+x.source,true)).ToList();
            p.Body.Children.Add(Command(T("bundle_toggle"),()=>{
                bool select=boxes.Any(b=>b.IsChecked!=true);
                foreach(var b in boxes) b.IsChecked=select;
            }));
            foreach(var b in boxes) p.Body.Children.Add(b);
            return p.Accept(T("bundle_install")) ? packages.Where((_,i)=>boxes[i].IsChecked==true).ToList() : new();
        }

        public bool EditSource(InstalledApp app,CustomSource? current,out CustomSource? result)
        {
            var p=new Popup(owner,F("src_title",app.Name),580);
            p.Body.Children.Add(Note(F("src_installed",Value(app.Version))));
            var kind=new C.ComboBox { ItemsSource=new[]{T("src_kind_github"),T("src_kind_page")},
                SelectedIndex=current?.Kind=="github"?0:1,Padding=new W.Thickness(8),Margin=new W.Thickness(0,0,0,12) };
            p.Body.Children.Add(kind);
            p.Body.Children.Add(Note(T("src_url")));
            var url=new C.TextBox { Text=current?.Url??"",Background=Paint(Theme.P.Panel),Foreground=Paint(Theme.P.Text),
                Padding=new W.Thickness(8),BorderBrush=Paint(Theme.P.Border) };
            p.Body.Children.Add(url);
            CustomSource Read()
            {
                var value=url.Text.Trim();
                if(!value.StartsWith("http",StringComparison.OrdinalIgnoreCase)) value="https://"+value;
                return new CustomSource { Kind=kind.SelectedIndex==0?"github":"page",Url=value };
            }
            var report=Note("");
            var test=Command(T("src_test"),()=>{});
            test.Click+=async (_,_)=>{
                if(string.IsNullOrWhiteSpace(url.Text)) return;
                test.IsEnabled=url.IsEnabled=kind.IsEnabled=false;
                report.Text="…";
                try
                {
                    var (ver,_,all)=await CustomSources.CheckAsync(Read(),app.Version);
                    report.Text=ver==null ? T("src_none") : F("src_found",ver,Value(app.Version))+
                        (all.Count>1?"\n"+F("src_others",string.Join(", ",all.Where(v=>v!=ver).Take(8))):"");
                }
                catch(Exception ex) { report.Text=F("src_err",ex.Message); }
                finally { test.IsEnabled=url.IsEnabled=kind.IsEnabled=true; }
            };
            p.Body.Children.Add(test);
            p.Body.Children.Add(report);
            if(current!=null) p.Add(T("src_remove"),DialogResult.No);
            p.Add(T("close_cancel"),DialogResult.Cancel).IsCancel=true;
            var save=p.Add(T("opt_save"),DialogResult.OK,true);
            save.IsEnabled=!string.IsNullOrWhiteSpace(url.Text);
            url.TextChanged+=(_,_)=>save.IsEnabled=!string.IsNullOrWhiteSpace(url.Text);
            p.Window.ShowDialog();
            result=p.Result==DialogResult.OK ? Read() : null;
            return p.Result!=DialogResult.Cancel;
        }

        public bool Card(ProgramRow r,string history,bool can)
        {
            var p=new Popup(owner,r.Name,640);
            var info=new C.StackPanel();
            void Line(string key,string? value)
            {
                if(!string.IsNullOrWhiteSpace(value)) info.Children.Add(Note(T(key)+"    "+value));
            }
            info.Children.Add(Text(owner.StatusOf(r).text,16,true,Accent));
            Line("col_installed",r.Installed);
            Line("col_available",Available(r));
            Line("col_source",Source(r));
            if(r.Item?.AltSource is {} alt) Line("card_alt",F("card_alt_text",Choco.SourceName(alt)!,r.Item.AltAvailable??""));
            Line("card_id",r.Item?.Id);
            if(r.Item==null) Line("card_choco",r.App?.ChocoId);
            Line("card_note",r.Note);
            Line("col_publisher",r.App?.Publisher);
            if(r.App!=null) Line("col_scope",T("scope_"+r.App.Scope));
            Line("card_folder",r.App?.InstallLocation);
            p.Body.Children.Add(Panel(info));
            var links=new C.WrapPanel();
            if(r.App?.InstallLocation is { Length:>0 } dir && Directory.Exists(dir))
                links.Children.Add(Command(T("menu_open_folder"),()=>{
                    try { System.Diagnostics.Process.Start("explorer.exe",$"\"{dir}\""); } catch(Exception ex) { info.Children.Add(Note(ex.Message)); }
                }));
            if(r.HasStoreLink) links.Children.Add(Command(T("btn_store"),()=>SelfUpdate.OpenUrl(r.StoreUrl)));
            if(r.Website is {} site) links.Children.Add(Command(T("btn_site"),()=>SelfUpdate.OpenUrl(site)));
            if(r.DownloadUrl is {} dl) links.Children.Add(Command(T("btn_nv_download"),()=>SelfUpdate.OpenUrl(dl)));
            p.Body.Children.Add(links);
            var details=Note(history+T("card_loading"));
            p.Body.Children.Add(details);
            p.Window.Loaded+=async (_,_)=>details.Text=history+await ProgramCard.ReadDetails(r);
            p.Add(T("card_close"),DialogResult.Cancel).IsCancel=true;
            if(can) p.Add(T("menu_update"),DialogResult.OK,true);
            p.Window.ShowDialog();
            return p.Result==DialogResult.OK && !Busy;
        }
    }
}
