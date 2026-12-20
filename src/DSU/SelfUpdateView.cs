using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;
using static DSU.Loc;

namespace DSU;

public sealed partial class MainForm
{
    sealed partial class ModernShell
    {
        static string CurrentLabel => SelfUpdate.DisplayVersion.Split(" · ")[0];
        static string VersionLabel(SelfUpdate.Release release) => release.Tag.TrimStart('v').Replace("-test."," test-");

        static C.Border Badge(string icon,Color color) => new() {
            Width=36,Height=36,CornerRadius=new W.CornerRadius(18),
            Margin=new W.Thickness(0,0,12,0),Child=Glyph(icon,color,21),
            Background=Paint(color.Blend(Theme.P.Panel,.14f)) };

        C.DockPanel UpdateTitle(string? subtitle=null)
        {
            var head=new C.DockPanel { Margin=new W.Thickness(0,0,0,15) };
            Dock(head,new C.Image { Source=eagle,Width=48,Height=48,Margin=new W.Thickness(0,0,14,0) },C.Dock.Left);
            var labels=new C.StackPanel { VerticalAlignment=W.VerticalAlignment.Center };
            labels.Children.Add(Text(T("dsu_title"),24,true));
            if(subtitle!=null) labels.Children.Add(Text(subtitle,15,false,Muted));
            head.Children.Add(labels);
            return head;
        }

        sealed class OfferControls
        {
            public readonly C.StackPanel Body=new();
            public readonly C.TextBlock Status=Text(T("ph_download"),15,true,Accent);
            public readonly C.ProgressBar Bar=new() { Height=5,IsIndeterminate=true,Foreground=Blue,
                Background=Paint(Theme.P.Border),BorderThickness=new W.Thickness(0),Margin=new W.Thickness(0,8,0,8) };
            public readonly TaskCompletionSource<bool> Decision=new(TaskCreationOptions.RunContinuationsAsynchronously);
            public readonly C.TextBlock Intro=Text(T("ph_download"),16,true);
            public readonly C.Button Install;
            public readonly C.Button Later;

            public OfferControls(CancellationTokenSource cancel)
            {
                Install=Command(T("dsu_install"),()=>Decision.TrySetResult(true),true);
                Install.IsEnabled=false;
                Later=Command(T("close_cancel"),()=>{
                    if(Decision.TrySetResult(false)) cancel.Cancel();
                });
                Later.MinWidth=94;
            }

            public void Report(SelfUpdate.Transfer t)
            {
                Bar.IsIndeterminate=t.Percent<0;
                Bar.Value=Math.Max(0,t.Percent);
                var amount=t.Total>0 ? $"{t.Bytes/1048576d:F1} / {t.Total/1048576d:F1}" : $"{t.Bytes/1048576d:F1}";
                Status.Text=$"{amount} {T("dsu_mb")}   ·   {t.Rate/1048576d:F1} {T("dsu_rate")}"
                    +(t.Percent<0?"":$"   ·   {t.Percent}%");
            }

            public Task<bool> Ready()
            {
                Intro.Text=T("dsu_ready");
                Status.Text="✓   "+T("dsu_done");
                Status.Foreground=Paint(Green);
                Bar.IsIndeterminate=false;
                Bar.Visibility=W.Visibility.Collapsed;
                Install.IsEnabled=true;
                Later.Content=T("dsu_later");
                return Decision.Task;
            }
        }

        C.Grid OfferLayer(SelfUpdate.Release rel,OfferControls ui)
        {
            var shade=new C.Grid { Background=new M.SolidColorBrush(M.Color.FromArgb(Theme.IsDark?(byte)155:(byte)65,11,24,50)) };
            var body=ui.Body;
            body.Children.Add(UpdateTitle());
            body.Children.Add(ui.Intro);
            var versions=new C.Grid { Margin=new W.Thickness(0,14,0,18) };
            versions.ColumnDefinitions.Add(new());
            versions.ColumnDefinitions.Add(new() { Width=new W.GridLength(56) });
            versions.ColumnDefinitions.Add(new());
            foreach(var (version,i) in new[]{(CurrentLabel,0),("→",1),(VersionLabel(rel),2)})
            {
                var label=Text(version,18,true,i==2?Accent:Theme.P.Text);
                label.HorizontalAlignment=W.HorizontalAlignment.Center;
                var tile=new C.Border { Child=label,CornerRadius=new W.CornerRadius(9),Padding=new W.Thickness(6,10,6,10),
                    Background=i==1?M.Brushes.Transparent:Paint(i==2?Theme.P.AccentSoft:Bg) };
                C.Grid.SetColumn(tile,i);
                versions.Children.Add(tile);
            }
            body.Children.Add(versions);
            body.Children.Add(Text(T("dsu_notes"),16,true));
            if(!string.IsNullOrWhiteSpace(rel.Notes))
            {
                var notes=Note(rel.Notes.Trim());
                notes.Margin=new W.Thickness(0,8,0,8);
                notes.ToolTip=null;
                body.Children.Add(new C.ScrollViewer { Content=notes,MaxHeight=105,VerticalScrollBarVisibility=C.ScrollBarVisibility.Auto });
            }
            body.Children.Add(Command(T("versions_dsu")+"  ↗",()=>SelfUpdate.OpenUrl(rel.PageUrl)));
            ui.Status.Margin=new W.Thickness(0,16,0,6);
            var statusRow=new C.DockPanel();
            Dock(statusRow,Badge("down",Accent),C.Dock.Left);
            statusRow.Children.Add(ui.Status);
            body.Children.Add(statusRow);
            body.Children.Add(ui.Bar);
            body.Children.Add(Note(T("dsu_hint")));
            var actions=new C.WrapPanel { HorizontalAlignment=W.HorizontalAlignment.Center,Margin=new W.Thickness(9,8,0,0) };
            actions.Children.Add(ui.Later);
            actions.Children.Add(ui.Install);
            body.Children.Add(actions);
            var card=Panel(new C.ScrollViewer { Content=body,VerticalScrollBarVisibility=C.ScrollBarVisibility.Auto },24);
            card.HorizontalAlignment=W.HorizontalAlignment.Center;
            card.Width=496;
            card.VerticalAlignment=W.VerticalAlignment.Center;
            card.Margin=new W.Thickness(0,12,0,12);
            card.Effect=new W.Media.Effects.DropShadowEffect { BlurRadius=30,ShadowDepth=6,Opacity=.2 };
            shade.Children.Add(card);
            return shade;
        }

        C.Border Steps(SelfUpdate.Release rel,bool restarting)
        {
            var body=new C.StackPanel { Margin=new W.Thickness(22) };
            body.Children.Add(UpdateTitle(CurrentLabel+"   →   "+VersionLabel(rel)));
            var list=new C.StackPanel();
            var timeline=new C.Grid();
            timeline.Children.Add(new C.Border { Background=Paint(Theme.P.Border),Width=2,
                Margin=new W.Thickness(17,30,0,30),HorizontalAlignment=W.HorizontalAlignment.Left });
            timeline.Children.Add(list);
            var active=restarting?2:1;
            var labels=new[]{"dsu_done","dsu_swap","dsu_restart"};
            for(int i=0;i<3;i++)
            {
                var line=new C.DockPanel { Margin=new W.Thickness(0,5,0,5) };
                var color=i<active?Green:i==active?Accent:Muted;
                Dock(line,Badge(i<active?"check":i==active?"refresh":"clock",color),C.Dock.Left);
                var row=new C.StackPanel { VerticalAlignment=W.VerticalAlignment.Center };
                row.Children.Add(Text(T(labels[i]),16,i<=active,i==active?Theme.P.Text:color));
                if(i==active) row.Children.Add(new C.ProgressBar { IsIndeterminate=true,Height=5,Foreground=Blue,
                    Background=Paint(Theme.P.Border),BorderThickness=new W.Thickness(0),Margin=new W.Thickness(0,7,0,0) });
                line.Children.Add(row);
                list.Children.Add(line);
            }
            body.Children.Add(Panel(timeline,16));
            body.Children.Add(Note(T("dsu_hint")));
            return new C.Border { Width=512,Background=Paint(Bg),Child=body };
        }

        void ShowLayer(C.Grid layer)
        {
            HideDetails();
            layout.IsEnabled=false;
            Root.Children.Add(layer);
        }

        // Center in the DSU client area after WPF has measured the native frame.
        // The WinForms owner can be on a monitor with a different DPI or a negative origin.
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr handle,out NativeBounds rect);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr handle,IntPtr after,int x,int y,int width,int height,uint flags);
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct NativeBounds { public int Left,Top,Right,Bottom; }

        W.Window StepWindow(SelfUpdate.Release rel)
        {
            var window=new W.Window { Title=T("app_title"),ResizeMode=W.ResizeMode.NoResize,Background=Paint(Bg),
                SizeToContent=W.SizeToContent.WidthAndHeight,WindowStartupLocation=W.WindowStartupLocation.CenterOwner,
                Content=Steps(rel,false),ShowInTaskbar=false };
            var helper=new W.Interop.WindowInteropHelper(window) { Owner=owner.Handle };
            void Center()
            {
                if(!window.IsVisible || owner.IsDisposed || !GetWindowRect(helper.Handle,out var bounds)) return;
                var area=owner.RectangleToScreen(owner.ClientRectangle);
                var screen=Screen.FromHandle(owner.Handle).WorkingArea;
                int w=bounds.Right-bounds.Left,h=bounds.Bottom-bounds.Top;
                int x=Math.Clamp(area.Left+(area.Width-w)/2,screen.Left,Math.Max(screen.Left,screen.Right-w));
                int y=Math.Clamp(area.Top+(area.Height-h)/2,screen.Top,Math.Max(screen.Top,screen.Bottom-h));
                SetWindowPos(helper.Handle,IntPtr.Zero,x,y,0,0,0x0015); // no resize, z-order change or activation
            }
            window.ContentRendered+=(_,_)=>Center();
            window.SizeChanged+=(_,_)=>Center();
            return window;
        }

        async void Offer(SelfUpdate.Release rel)
        {
            if(Busy || checkingSelf || State.NewDsu!=rel) return;
            if(rel.AssetUrl==null) { SelfUpdate.OpenUrl(rel.PageUrl); return; }
            using var cancel=new CancellationTokenSource();
            var ui=new OfferControls(cancel);
            var layer=OfferLayer(rel,ui);
            W.Window? window=null;
            owner._selfUpdating=true;
            ShowLayer(layer);
            ui.Later.Focus();
            bool started=false,closing=false;
            Exception? failure=null;
            void Report(SelfUpdate.Transfer t)
            {
                if(t.Stage==SelfUpdate.Phase.Download) { ui.Report(t); return; }
                if(window==null)
                {
                    layer.Children.Clear();
                    window=StepWindow(rel);
                    window.Closing+=(_,e)=>e.Cancel=!closing;
                    window.Show();
                }
                else window.Content=Steps(rel,true);
            }
            try
            {
                started=await SelfUpdate.ApplyAsync(rel,Report,ui.Ready,cancel.Token);
                if(started) await Task.Delay(1200);
            }
            catch(OperationCanceledException) when(cancel.IsCancellationRequested) { }
            catch(Exception ex) { failure=ex; }
            finally
            {
                closing=true;
                window?.Close();
                Root.Children.Remove(layer);
                layout.IsEnabled=true;
                owner._selfUpdating=false;
            }
            if(started) { owner._tray.ExitApp(); return; }
            RefreshPage();
            if(failure!=null) Prompt(F("self_fail",failure.Message),T("dsu_title"));
        }

        public void VerifyUpdate(string theme)
        {
            var rel=new SelfUpdate.Release(new Version(2,0,1),"v2.0.1",null,"https://github.com/dimexmd/DSU/releases",
                "• "+T("dsu_title")+"\n• "+T("sc_selfupd"));
            using var cancel=new CancellationTokenSource();
            var ui=new OfferControls(cancel);
            var layer=OfferLayer(rel,ui);
            ShowLayer(layer);
            void VerifyCenter()
            {
                var card=(C.Border)layer.Children[0];
                var center=card.TranslatePoint(new W.Point(card.ActualWidth/2,card.ActualHeight/2),Root);
                if(Math.Abs(center.X-Root.ActualWidth/2)>1 || Math.Abs(center.Y-Root.ActualHeight/2)>1)
                    throw new InvalidOperationException("Update card is not centered");
            }
            ui.Report(new(SelfUpdate.Phase.Download,5242880,10485760,1048576));
            if(ui.Install.IsEnabled || ui.Bar.Value!=50) throw new InvalidOperationException("Unexpected download state");
            Root.UpdateLayout();
            VerifyCenter();
            VerifyLayout(theme,View.Programs,"-Download");
            var result=ui.Ready();
            Root.UpdateLayout();
            VerifyCenter();
            VerifyLayout(theme,View.Programs,"-Update");
            ui.Later.RaiseEvent(new W.RoutedEventArgs(C.Button.ClickEvent));
            if(!result.IsCompletedSuccessfully || result.Result || !cancel.IsCancellationRequested)
                throw new InvalidOperationException("Dismissal failed");
            Root.Children.Remove(layer);
            layout.IsEnabled=true;
            var testWindow=StepWindow(rel);
            testWindow.Show();
            try
            {
                testWindow.Dispatcher.Invoke(()=>{},W.Threading.DispatcherPriority.ApplicationIdle);
                var client=owner.RectangleToScreen(owner.ClientRectangle);
                var screen=Screen.FromHandle(owner.Handle).WorkingArea;
                if(!GetWindowRect(new W.Interop.WindowInteropHelper(testWindow).Handle,out var box))
                    throw new InvalidOperationException("Update window unavailable");
                int width=box.Right-box.Left,height=box.Bottom-box.Top;
                int x=Math.Clamp(client.Left+(client.Width-width)/2,screen.Left,Math.Max(screen.Left,screen.Right-width));
                int y=Math.Clamp(client.Top+(client.Height-height)/2,screen.Top,Math.Max(screen.Top,screen.Bottom-height));
                if(Math.Abs(x-box.Left)>1 || Math.Abs(y-box.Top)>1)
                    throw new InvalidOperationException($"Update window at {box.Left},{box.Top}, expected {x},{y}");
            }
            finally { testWindow.Close(); }
            foreach(bool restarting in new[]{false,true})
            {
                var steps=Steps(rel,restarting);
                steps.Measure(new W.Size(512,1000));
                steps.Arrange(new W.Rect(steps.DesiredSize));
                steps.UpdateLayout();
                if(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")!="true") continue;
                var frame=new M.Imaging.RenderTargetBitmap(512,(int)Math.Ceiling(steps.ActualHeight),96,96,M.PixelFormats.Pbgra32);
                frame.Render(steps);
                using var output=File.Create($"ui-check/{theme}-{(restarting?"Restart":"Replace")}.png");
                var png=new M.Imaging.PngBitmapEncoder();
                png.Frames.Add(M.Imaging.BitmapFrame.Create(frame));
                png.Save(output);
            }
        }
    }
}
