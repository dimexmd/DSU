using C = System.Windows.Controls;
using W = System.Windows;
using static DSU.Loc;

namespace DSU;

public sealed partial class MainForm
{
    sealed partial class ModernShell
    {
        public void VerifyActivity(string theme)
        {
            scroll.BeginAnimation(W.UIElement.OpacityProperty,null);
            var samplesToScroll=Enumerable.Range(1,50).Select(i=>new ProgramRow {
                Name=$"App {i:00}",Status=RowStatus.Latest,App=new InstalledApp { Version="1.0" } }).ToList();
            owner._rows.AddRange(samplesToScroll);
            RefreshPage();
            Root.UpdateLayout();
            var columns=(C.Grid)columnBar.Child;
            var start=columns.TranslatePoint(new W.Point(),Root);
            scroll.ScrollToVerticalOffset(260);
            Root.UpdateLayout();
            var end=columns.TranslatePoint(new W.Point(),Root);
            if(scroll.VerticalOffset<200 || !columns.IsVisible || Math.Abs(start.Y-end.Y)>1 ||
                Math.Abs(columnBar.ActualWidth-content.ActualWidth)>1)
                throw new InvalidOperationException("Pinned columns moved or diverged from row width");
            VerifyLayout(theme,View.Programs,"-Scrolled");
            scroll.ScrollToBottom();
            Root.UpdateLayout();
            if(Math.Abs(scroll.VerticalOffset-scroll.ScrollableHeight)>1)
                throw new InvalidOperationException("Cannot reach last program");
            VerifyLayout(theme,View.Programs,"-Bottom");
            scroll.ScrollToTop();
            owner._rows.RemoveAll(samplesToScroll.Contains);
            RefreshPage();
            Root.UpdateLayout();
            var events=new List<JobEvent>();
            Updater.RunAsync(new[]{new JobItem { Id="test" }},events.Add,stopBeforeNext:()=>true).GetAwaiter().GetResult();
            if(events.Count!=1 || !events[0].JobDone) throw new InvalidOperationException("Stop queue failed");

            var samples=new[]{"7-Zip","VLC media player","Visual Studio Code","Notepad++","PowerToys","Telegram Desktop"};
            var versions=new[]{"24.09","3.0.21","1.96.4","8.7.6","0.86.0","5.9.0"};
            var prior=new[]{"23.01","3.0.20","1.95.3","8.7.1","0.85.1","5.8.3"};
            var items=samples.Select((name,i)=>new UpdateItem { Name=name,Id="demo."+i,Current=prior[i],Available=versions[i],
                State=i<2?UpdState.Done:i==2?UpdState.Running:UpdState.Queued }).ToList();
            var choices=items.Skip(1).Take(2).Select(i=>new UpdateItem { Id=i.Id,Name=i.Name,
                Current=i.Current,Available=i.Available,State=UpdState.Available }).ToList();
            State.Items.AddRange(choices);
            var rows=choices.Select(i=>new ProgramRow { Name=i.Name,Item=i,Status=RowStatus.Update }).ToList();
            owner._rows.AddRange(rows);
            RefreshPage();
            Root.UpdateLayout();
            if(!download.IsEnabled || selectAll.IsChecked!=true) throw new InvalidOperationException("Selection missing");
            void Toggle()=>selectAll.RaiseEvent(new W.RoutedEventArgs(C.Button.ClickEvent));
            Toggle();
            if(download.IsEnabled || owner.Chosen().Any()) throw new InvalidOperationException("Clear all failed");
            Toggle();
            owner._unchecked.Add(choices[1].Id);
            RenderRows();
            Root.UpdateLayout();
            if(selectAll.IsChecked!=null || owner.Chosen().Single()!=choices[0])
                throw new InvalidOperationException("Partial selection failed");
            VerifyLayout(theme,View.Programs,"-Selected");
            owner._unchecked.Remove(choices[1].Id);
            State.Items.RemoveAll(choices.Contains);
            owner._rows.RemoveAll(rows.Contains);
            RefreshPage();
            var retry=items[4];
            retry.State=UpdState.Failed;
            State.Items.Add(retry);
            var entry=new JournalEntry { PackageId=retry.Id,Source=retry.Source };
            if(RetryTarget(entry)!=retry) throw new InvalidOperationException("Missing retry target");
            entry.Source="other";
            if(RetryTarget(entry)!=null) throw new InvalidOperationException("Retry changed source");
            State.Items.Remove(retry);
            retry.State=UpdState.Queued;
            columnBar.Child=null;
            content.Children.Clear();
            headingText!.Text=T("q_title");
            QueuePage(items,"download",64);
            Root.UpdateLayout();
            VerifyLayout(theme,View.Programs,"-Queue");
            Navigate(View.Log);
            history=items.Select((item,i)=>new JournalEntry { Name=item.Name,PackageId=item.Id,Source=item.Source,Method="winget",
                From=item.Current,To=item.Available,Ok=i!=4,Time=DateTime.Today.AddDays(i<4?0:-1).AddHours(12-i),
                What=i==4?"x_cancel":"" }).ToList();
            expanded=history[4];
            outcome=2;
            if(FilterHistory(history).Single()!=expanded) throw new InvalidOperationException("Log filter");
            outcome=0;
            logSearch.Text="VLC";
            if(FilterHistory(history).Single()!=history[1]) throw new InvalidOperationException("Log search");
            logSearch.Clear();
            Root.UpdateLayout();
            VerifyLayout(theme,View.Log,"-History");
            history=null;
            expanded=null;
            Navigate(View.Programs);
            var claude=new ProgramRow { Name="Claude",App=new InstalledApp { Name="Claude",Publisher="Anthropic",Version="19.9903.1.0",
                InstallLocation=AppContext.BaseDirectory },Item=new UpdateItem { Name="Claude",Id="Anthropic.Claude",Current="19.9903.1.0",
                Available="19.28495.1",State=UpdState.SelfUpdating },Status=RowStatus.SelfUpdate };
            var menu=ProgramMenu(claude,Root,false);
            if(!menu.Items.OfType<System.Windows.Controls.MenuItem>().Any(m=>Equals(m.Header,T("menu_check_one"))))
                throw new InvalidOperationException("Package actions unavailable");
            Details(claude);
            Root.UpdateLayout();
            if(layout.Margin.Right!=drawer.Width) throw new InvalidOperationException("Drawer overlap");
            VerifyLayout(theme,View.Programs,"-Details");
            HideDetails();
            Root.UpdateLayout();
        }
    }
}
