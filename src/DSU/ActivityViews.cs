using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;
using static DSU.Loc;

namespace DSU;

public sealed partial class MainForm
{
    sealed partial class ModernShell
    {
        C.Image AppImage(string name,string? key,int size=26)
        {
            if(iconVersion!=State.IconsVersion) { icons.Clear(); iconVersion=State.IconsVersion; }
            var imageKey=key??"tile:"+name;
            if(!icons.TryGetValue(imageKey,out var source))
            {
                using var stream=new MemoryStream();
                if(key!=null && State.IconsByKey.TryGetValue(key,out var bitmap))
                    bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
                else
                {
                    using var tile=Icons.Tile(name);
                    tile.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
                }
                stream.Position=0;
                source=icons[imageKey]=BitmapSource(stream);
            }
            return new C.Image { Source=source,Width=size,Height=size,Margin=new W.Thickness(0,0,10,0) };
        }

        C.DockPanel AppName(string name,string? key)
        {
            var line=new C.DockPanel();
            Dock(line,AppImage(name,key),C.Dock.Left);
            line.Children.Add(Text(name,15));
            return line;
        }

        static C.Border Pill(string label,string symbol,Color ink)
        {
            var line=new C.DockPanel();
            var icon=Glyph(symbol,ink,15);
            icon.Margin=new W.Thickness(0,0,5,0);
            Dock(line,icon,C.Dock.Left);
            line.Children.Add(Text(label,13,true,ink));
            return new C.Border { Child=line,Background=Paint(ink.Blend(Theme.P.Panel,.12f)),
                HorizontalAlignment=W.HorizontalAlignment.Left,VerticalAlignment=W.VerticalAlignment.Center,
                Padding=new W.Thickness(9,4,9,4),CornerRadius=new W.CornerRadius(14),Margin=new W.Thickness(0,0,5,0) };
        }

        static C.ProgressBar Meter(double value) => new() { Height=7,BorderThickness=new W.Thickness(0),
            Background=Paint(Theme.P.Border),Foreground=Blue,Value=Math.Clamp(value,0,100),IsIndeterminate=value<0 };

        C.StackPanel? activeMeter;
        void UpdateMeter(string phase,int percent)
        {
            if(activeMeter==null) return;
            activeMeter.Children.Clear();
            var downloading=phase=="download";
            activeMeter.Children.Add(Text(T(downloading?"ph_download":phase=="install"?"ph_install":"st_Running")+
                (downloading && percent>=0?$"  {percent}%":""),13,true,Accent));
            var meter=Meter(downloading?percent:-1);
            meter.Margin=new W.Thickness(0,4,18,0);
            activeMeter.Children.Add(meter);
        }

        void QueuePage(IReadOnlyList<UpdateItem> items,string phase,int percent)
        {
            var top=new C.DockPanel();
            var stop=Button(Caption("close",T(State.QueueStopping?"q_wait":"q_stop"),Accent),()=>{
                try { State.StopQueue(); }
                catch(Exception ex) { Prompt(ex.Message,T("q_title")); }
            });
            stop.IsEnabled=!State.QueueStopping && items.Any(i=>i.State==UpdState.Queued);
            stop.ToolTip=T("q_wait");
            stop.VerticalAlignment=W.VerticalAlignment.Center;
            Dock(top,stop,C.Dock.Right);
            int done=items.Count(i=>i.State is UpdState.Done or UpdState.Failed);
            var summary=new C.StackPanel { Margin=new W.Thickness(0,0,32,0) };
            summary.Children.Add(Caption("refresh",F("q_done",done,items.Count),Theme.P.Text,18));
            var meter=Meter(100d*done/Math.Max(1,items.Count));
            meter.Margin=new W.Thickness(0,12,0,0);
            summary.Children.Add(meter);
            top.Children.Add(summary);
            var panel=Panel(top,20);
            panel.Margin=new W.Thickness(0,18,0,18);
            content.Children.Add(panel);
            content.Children.Add(Text(T("q_list"),19,true));
            var rows=new C.StackPanel();
            rows.Children.Add(Columns(Text(T("col_name")),Text(T("col_installed")),Text(T("col_available")),Text(T("col_status")),Text(T("col_source"))));
            foreach(var item in items)
            {
                W.FrameworkElement state;
                if(item.State==UpdState.Running)
                {
                    activeMeter=new C.StackPanel();
                    UpdateMeter(phase,percent);
                    state=activeMeter;
                }
                else state=item.State switch {
                    UpdState.Done=>Pill(T("scan_ready"),"check",Green),
                    UpdState.Failed=>Pill(T("st_Failed"),"retired",Red),
                    UpdState.Waiting=>Pill(T("st_Waiting"),"clock",Orange),
                    _=>Pill(T(State.QueueStopping?"scan_skip":"st_Queued"),"clock",Muted)
                };
                if(item.Note.Length>0) state.ToolTip=item.Note;
                rows.Children.Add(Columns(AppName(item.Name,item.IconKey),Text(Value(item.Current)),Text(Value(item.Available)),state,Text(Method(item))));
            }
            content.Children.Add(Panel(rows,14));
        }

        static string Method(UpdateItem item) => item.Source==Winget.Store?"Microsoft Store":
            item.Source==Choco.Src?Choco.Display:item.Source;
        readonly C.TextBox logSearch=new() { Width=185,Padding=new W.Thickness(9,7,30,7) };
        int period,outcome;
        JournalEntry? expanded;
        List<JournalEntry>? history;

        void LogHeader()
        {
            void FilterBox(string[] labels,int index,Action<int> set)
            {
                var box=new C.ComboBox { ItemsSource=labels,SelectedIndex=index,MinWidth=144,
                    Margin=new W.Thickness(10,0,0,0),VerticalAlignment=W.VerticalAlignment.Center,Padding=new W.Thickness(9,7,9,7) };
                box.SelectionChanged+=(_,_)=>{set(box.SelectedIndex);scroll.ScrollToTop();RenderRows();};
                Dock(header,box,C.Dock.Right);
            }
            FilterBox(new[]{T("j_all"),T("res_ok"),T("res_fail")},outcome,i=>outcome=i);
            FilterBox(new[]{T("j_any"),F("j_days",7),F("j_days",30)},period,i=>period=i);
            if(logSearch.Parent is C.Grid previous) previous.Children.Remove(logSearch);
            var box=new C.Grid { VerticalAlignment=W.VerticalAlignment.Center };
            logSearch.Background=Paint(Theme.P.Panel);
            logSearch.Foreground=Paint(Theme.P.Text);
            logSearch.BorderBrush=Paint(Theme.P.Border);
            logSearch.ToolTip=T("search");
            logSearch.TextChanged-=SearchJournal;
            logSearch.TextChanged+=SearchJournal;
            box.Children.Add(logSearch);
            var hintLabel=Text("   "+T("search"),13,false,Muted);
            hintLabel.IsHitTestVisible=false;
            box.Children.Add(hintLabel);
            var clear=Button(Glyph("close",Muted,16),()=>{logSearch.Clear();logSearch.Focus();});
            clear.ToolTip=T("search_clear");
            clear.HorizontalAlignment=W.HorizontalAlignment.Right;
            clear.Padding=new W.Thickness(5);
            clear.Margin=new W.Thickness(2);
            clear.BorderThickness=new W.Thickness(0);
            box.Children.Add(clear);
            Dock(header,box,C.Dock.Right);
            SyncLogSearch();
        }

        void SyncLogSearch()
        {
            if(logSearch.Parent is not C.Grid box) return;
            box.Children[1].Visibility=logSearch.Text.Length==0?W.Visibility.Visible:W.Visibility.Collapsed;
            box.Children[2].Visibility=logSearch.Text.Length>0?W.Visibility.Visible:W.Visibility.Collapsed;
        }

        void SearchJournal(object sender,C.TextChangedEventArgs e)
        {
            SyncLogSearch();
            scroll.ScrollToTop();
            RenderRows();
        }

        IEnumerable<JournalEntry> FilterHistory(IEnumerable<JournalEntry> entries) => entries.Where(j=>
            (period==0 || j.Time.Date>=DateTime.Today.AddDays(period==1?-6:-29)) &&
            (outcome==0 || j.Ok==(outcome==1)) &&
            j.Name.Contains(logSearch.Text.Trim(),StringComparison.CurrentCultureIgnoreCase));

        UpdateItem? RetryTarget(JournalEntry j)
        {
            var matches=State.Actionable.Where(it=>j.PackageId.Length!=0?
                it.Id.Equals(j.PackageId,StringComparison.OrdinalIgnoreCase) && it.Source==j.Source:
                it.Name==j.Name && Method(it)==j.Method && it.Available==j.To).Take(2).ToList();
            return matches.Count==1?matches[0]:null;
        }

        void LogPage()
        {
            var entries=FilterHistory(history??=Journal.Load()).ToList();
            if(entries.Count==0) { content.Children.Add(Note(logSearch.Text.Length>0?F("search_none",logSearch.Text):T("sub_log"))); return; }
            content.Children.Add(TableHeader("col_name","col_time","j_version","col_source","col_result"));
            foreach(var day in entries.GroupBy(j=>j.Time.Date))
            {
                var label=day.Key==DateTime.Today?T("j_today"):day.Key==DateTime.Today.AddDays(-1)?T("j_yesterday"):day.Key.ToShortDateString();
                var stack=Group(label,day.Count());
                foreach(var j in day)
                {
                    var key=owner._rows.FirstOrDefault(r=>r.Name==j.Name)?.IconKey;
                    var result=Pill(T(j.Ok?"res_ok":"res_fail"),j.Ok?"check":"retired",j.Ok?Green:Red);
                    var line=Columns(AppName(j.Name,key),Text(j.Time.ToString("HH:mm")),
                        Text(Value(j.From)+" → "+Value(j.To)),Text(j.Method),result);
                    var row=Row(line,()=>{expanded=expanded==j?null:j;RenderRows();});
                    if(!j.Ok) row.Background=Paint(Red.Blend(Theme.P.Panel,.06f));
                    stack.Children.Add(row);
                    if(expanded!=j) continue;
                    var detail=new C.DockPanel { Margin=new W.Thickness(12,8,12,10) };
                    if(!j.Ok)
                    {
                        var retry=Button(Caption("refresh",T("j_retry"),Color.White),async ()=>{
                            if(Busy) return;
                            var target=RetryTarget(j);
                            if(target==null) { Prompt(T("j_missing"),j.Name);return; }
                            Navigate(View.Programs);
                            await owner.UpdateItems(new(){target});
                        },true);
                        retry.IsEnabled=!Busy;
                        Dock(detail,retry,C.Dock.Right);
                    }
                    var desc=Note(((j.What.Length>0?F(j.What,j.Arg):"")+"\n"+j.Detail).Trim());
                    desc.Foreground=Paint(j.Ok?Muted:Red);
                    detail.Children.Add(desc);
                    stack.Children.Add(detail);
                }
            }
        }
    }
}
