using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;
using static DSU.Loc;

namespace DSU;

public sealed partial class MainForm
{
    sealed partial class ModernShell
    {
        void Menu(ProgramRow row,W.FrameworkElement target,bool mouse=false)
        {
            var menu=ProgramMenu(row,target,mouse);
            if(menu.Items.Count>0) menu.IsOpen=true;
        }

        C.ContextMenu ProgramMenu(ProgramRow row,W.FrameworkElement target,bool mouse)
        {
            var menu=new C.ContextMenu { PlacementTarget=target,
                Placement=mouse?C.Primitives.PlacementMode.MousePoint:C.Primitives.PlacementMode.Custom,
                Background=Paint(Theme.P.Panel),Foreground=Paint(Theme.P.Text),BorderBrush=Paint(Theme.P.Border),
                FontSize=14,Padding=new W.Thickness(5) };
            if (!mouse)
                menu.CustomPopupPlacementCallback = (popup, button, _) => new[]
                {
                    new C.Primitives.CustomPopupPlacement(new W.Point(button.Width-popup.Width, button.Height),
                        C.Primitives.PopupPrimaryAxis.Horizontal),
                    new C.Primitives.CustomPopupPlacement(new W.Point(button.Width-popup.Width, -popup.Height),
                        C.Primitives.PopupPrimaryAxis.Horizontal)
                };
            // Share the command definitions and eligibility checks with the classic shell.
            owner._modernMenuRow=row;
            try { owner.BuildContextMenu(new System.ComponentModel.CancelEventArgs()); }
            finally { owner._modernMenuRow=null; }
            foreach(ToolStripItem command in owner._menu.Items)
            {
                if(command is ToolStripSeparator) { menu.Items.Add(new C.Separator());continue; }
                var entry=new C.MenuItem { Header=command.Text,IsEnabled=command.Enabled,
                    Foreground=Paint(Theme.P.Text),Background=Paint(Theme.P.Panel),Padding=new W.Thickness(9,7,12,7) };
                entry.Click+=(_,_)=>command.PerformClick();
                menu.Items.Add(entry);
            }
            return menu;
        }

        static void AddDividers(C.Grid grid, bool header)
        {
            var brush=Paint(Theme.IsDark?Color.FromArgb(165,187,218):Color.FromArgb(132,150,175));
            brush.Opacity=header ? 0.55 : 0.19;
            brush.Freeze();
            for(int i=1;i<grid.ColumnDefinitions.Count;i++)
            {
                var rule=new C.Border {
                    Width=1, Background=brush, IsHitTestVisible=false, SnapsToDevicePixels=true,
                    HorizontalAlignment=W.HorizontalAlignment.Left,
                    Margin=header ? new W.Thickness(0) : new W.Thickness(0,-8,0,-8)
                };
                // The source column disappears in narrow windows.
                rule.SetBinding(W.UIElement.VisibilityProperty,new W.Data.Binding("Visibility") { Source=grid.Children[i] });
                C.Grid.SetColumn(rule,i);
                grid.Children.Add(rule);
            }
        }

        C.Grid TableHeader(params string[] keys)
        {
            var line=Columns(keys.Select(k=>Text(T(k),13,true,Muted)).ToArray());
            if(page==View.Programs)
            {
                foreach(C.TextBlock label in line.Children) label.TextAlignment=W.TextAlignment.Center;
                AddDividers(line,true);
                selectAll=new C.CheckBox { VerticalAlignment=W.VerticalAlignment.Center,
                    HorizontalAlignment=W.HorizontalAlignment.Left, ToolTip=T("toggle_updates") };
                selectAll.Click+=(_,e)=>{ e.Handled=true; owner.ToggleAllChecks(); RenderRows(); };
                line.Children.Add(selectAll);
                SyncSelection();
            }
            line.Margin=new W.Thickness(13,11,page==View.Programs?51:13,9);
            return line;
        }

        void HideDetails()
        {
            drawer.Visibility=W.Visibility.Collapsed;
            layout.Margin=new W.Thickness(0);
            side.Visibility=W.Visibility.Visible;

        }

        void SizeDrawer()
        {
            if(drawer.Visibility!=W.Visibility.Visible) return;
            drawer.Width=Math.Clamp(Root.ActualWidth*.32,370,475);
            side.Visibility=Root.ActualWidth<1220?W.Visibility.Collapsed:W.Visibility.Visible;

            layout.Margin=new W.Thickness(0,0,drawer.Width,0);
        }

        public void Details(ProgramRow r)
        {
            var body=new C.StackPanel();
            var header=new C.DockPanel { Margin=new W.Thickness(0,0,0,26) };
            var close=Button(Glyph("close",Muted,20),HideDetails);
            close.ToolTip=T("card_close");
            close.BorderThickness=new W.Thickness(0);
            Dock(header,close,C.Dock.Right);
            header.Children.Add(Text(T("p_details"),19,true));
            body.Children.Add(header);
            var hero=new C.DockPanel { Margin=new W.Thickness(0,0,0,20) };
            Dock(hero,AppImage(r.Name,r.IconKey,64),C.Dock.Left);
            var description=new C.StackPanel();
            var title=Text(r.Name,21,true);
            title.TextWrapping=W.TextWrapping.Wrap;
            description.Children.Add(title);
            if(!string.IsNullOrWhiteSpace(r.App?.Publisher)) description.Children.Add(Note(r.App.Publisher));
            description.Children.Add(StatusBadge(r));
            hero.Children.Add(description);
            body.Children.Add(hero);
            var versions=new C.Primitives.UniformGrid { Columns=2 };
            foreach(var (label,value,symbol) in new[]{("col_installed",Value(r.Installed),"grid"),("col_available",Available(r),"down")})
            {
                var stack=new C.StackPanel();
                stack.Children.Add(Caption(symbol,T(label),Muted,13));
                var number=Text(value,16,true);
                number.TextWrapping=W.TextWrapping.Wrap;
                number.Margin=new W.Thickness(0,8,0,0);
                stack.Children.Add(number);
                var tile=Panel(stack);
                tile.Background=Paint(Bg);
                tile.Margin=new W.Thickness(2,0,2,15);
                versions.Children.Add(tile);
            }
            body.Children.Add(versions);
            void Info(string icon,string key,string? value)
            {
                if(string.IsNullOrWhiteSpace(value))return;
                var line=new C.DockPanel();
                var caption=Caption(icon,T(key),Muted,13);
                caption.Width=145;
                Dock(line,caption,C.Dock.Left);
                var text=Text(value,14,true);
                text.TextWrapping=W.TextWrapping.Wrap;
                line.Children.Add(text);
                body.Children.Add(Panel(line));
            }
            Info("folder","col_source",Source(r));
            Info("doc","card_id",r.Item?.Id??r.App?.ChocoId);
            if(r.Status is RowStatus.SelfUpdating or RowStatus.SelfUpdate)
            {
                var line=new C.DockPanel();
                Dock(line,Badge("info",Accent),C.Dock.Left);
                var note=Text(F("p_auto",r.Name),14,false,Accent);
                note.TextWrapping=W.TextWrapping.Wrap;
                line.Children.Add(note);
                var banner=Panel(line);
                banner.Background=Paint(Theme.P.AccentSoft);
                body.Children.Add(banner);
            }
            var links=new C.WrapPanel();
            if(owner.Checkable(r) && !Busy) links.Children.Add(Command(T("menu_update"),async ()=>await owner.UpdateItems(new(){r.Item!}),true));
            if(r.HasStoreLink) links.Children.Add(Command(T("menu_store"),()=>SelfUpdate.OpenUrl(r.StoreUrl),true));
            if(r.Website is {} url) links.Children.Add(Command(T("menu_site")+" ↗",()=>SelfUpdate.OpenUrl(url),true));
            if(r.App?.InstallLocation is { Length:>0 } dir && Directory.Exists(dir))
                links.Children.Add(Command(T("menu_open_folder"),()=>{
                    try { System.Diagnostics.Process.Start("explorer.exe",$"\"{dir}\""); }
                    catch(Exception ex) { Prompt(ex.Message,r.Name); }
                }));
            if(!Busy && r.App?.IsWingetSource!=true && (r.Item!=null || r.App?.SupportEnded!=true))
                links.Children.Add(Command(T("menu_check_one"),async ()=>await owner.CheckOne(r)));
            links.Children.Add(Command(T("more_dsu"),async ()=>await owner.OpenCard(r)));
            body.Children.Add(links);
            drawer.Child=new C.ScrollViewer { Content=body,VerticalScrollBarVisibility=C.ScrollBarVisibility.Auto };
            drawer.Visibility=W.Visibility.Visible;
            SizeDrawer();
        }

        C.Border StatusBadge(ProgramRow r)
        {
            var (label,color,dim)=owner.StatusOf(r);
            if(dim) color=r.Status switch { RowStatus.Game=>Theme.IsDark?Color.Plum:Color.SlateBlue,
                RowStatus.SelfUpdating=>Green,RowStatus.Component=>Accent,_=>Muted };
            string icon=r.VersionSkipped?"clock":r.Status switch {
                RowStatus.Latest=>"check",RowStatus.Game=>"grid",RowStatus.Component=>"gear",
                RowStatus.SelfUpdating=>"refresh",RowStatus.Unknown=>"question",RowStatus.Ignored=>"eyeoff",
                RowStatus.Update when r.Item?.State==UpdState.Failed=>"retired",
                RowStatus.WebUpdate or RowStatus.Update or RowStatus.SelfUpdate=>"up",_=>"info" };
            return Pill(label.TrimStart('✓','↑','✗',' '),icon,color);
        }
    }
}
