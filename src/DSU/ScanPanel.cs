using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;
using A = System.Windows.Media.Animation;
using static DSU.Loc;

namespace DSU;

public sealed partial class MainForm
{
    sealed partial class ModernShell
    {
        readonly C.Grid scanLayer = new() { Visibility = W.Visibility.Collapsed, Margin = new W.Thickness(0,12,0,0) };
        readonly W.Threading.DispatcherTimer scanTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
        readonly C.TextBlock stageLabel = Text("",18,true);
        readonly C.TextBlock numbers = Text("",22,true);
        readonly C.TextBlock elapsed = Text("",14,false,Muted);
        readonly C.TextBlock found = Text("",15,true);
        readonly System.Windows.Shapes.Ellipse ring = new();
        readonly Dictionary<string,(C.Border badge, C.TextBlock label)> sourceRows = new();
        CheckReport? shown, dismissed;
        C.Button? scanAction;
        bool finished;
        DateTime closeAt;

        public void VerifyCancellation(string theme)
        {
            var apps=State.Apps;
            var items=State.Items;
            var last=State.Settings.LastCheck;
            bool clicked=false;
            void CancelOnFirstStage()
            {
                Root.UpdateLayout();
                if (scanLayer.IsVisible && scanAction?.IsEnabled==true)
                {
                    VerifyLayout(theme,View.Programs,"-Scan");
                    scanAction.RaiseEvent(new W.RoutedEventArgs(C.Button.ClickEvent));
                    clicked=true;
                }
                else State.StopCheck();
            }
            State.StageChanged+=CancelOnFirstStage;
            try { State.CheckAsync(false).GetAwaiter().GetResult(); }
            finally { State.StageChanged-=CancelOnFirstStage; }
            owner.RefreshAll();
            Root.UpdateLayout();
            if(!clicked || !finished || shown?.Cancelled!=true || State.Checking ||
                State.Apps!=apps || State.Items!=items || State.Settings.LastCheck!=last)
                throw new InvalidOperationException($"Check cancellation failed ({theme})");
            DismissScan();
            if(!scroll.IsVisible) throw new InvalidOperationException("List did not return");
        }

        void SetupScanLayer()
        {
            progress.ToolTipOpening += (_,_) =>
            {
                if (!Busy && State.Report is { } report && page == View.Programs)
                    progress.ToolTip = progress.Text + Environment.NewLine + report.Timings();
            };
            scanTimer.Tick += (_,_)=>UpdateScan();
            Root.Unloaded += (_,_)=>scanTimer.Stop();
            Root.Loaded += (_,_)=>UpdateScan();
        }

        void HideScan()
        {
            scanTimer.Stop();
            scanLayer.Visibility=W.Visibility.Collapsed;
            foreach (var child in new W.FrameworkElement[]{ring,numbers,stageLabel,found,elapsed})
                if(child.Parent is C.Panel panel) panel.Children.Remove(child);
            scanLayer.Children.Clear();
            scroll.Visibility=W.Visibility.Visible;
            shown=null;
        }

        void DismissScan()
        {
            if (shown==null || State.Checking) return;
            dismissed=shown;
            HideScan();
            scroll.BeginAnimation(W.UIElement.OpacityProperty,new A.DoubleAnimation(0,1,TimeSpan.FromMilliseconds(220)));
        }

        void ShowReport(CheckReport report, bool done)
        {
            HideScan();
            shown=report;
            finished=done;
            closeAt=DateTime.UtcNow.AddSeconds(report.HasErrors || report.HasWarnings ? 9 : 4);
            scroll.Visibility=W.Visibility.Collapsed;
            scanLayer.Visibility=W.Visibility.Visible;
            var body=new C.DockPanel();
            scanLayer.Children.Add(Panel(body,14));
            var top=new C.StackPanel { Margin=new W.Thickness(4,0,4,12) };
            var dial=new C.Grid { Width=136,Height=136,Margin=new W.Thickness(0,0,0,10) };
            dial.Children.Add(new System.Windows.Shapes.Ellipse { Stroke=Paint(Theme.P.Border),StrokeThickness=8 });
            ring.StrokeThickness=8;
            ring.Stroke=Paint(done && (report.HasErrors || report.HasWarnings) ? Orange : done && !report.Cancelled ? Green : Accent);
            ring.StrokeDashCap=M.PenLineCap.Round;
            ring.RenderTransformOrigin=new W.Point(.5,.5);
            ring.RenderTransform=new M.RotateTransform(-90);
            dial.Children.Add(ring);
            if(!done)
            {
                var spinner=new System.Windows.Shapes.Ellipse {
                    Stroke=Paint(Accent),StrokeThickness=3, Margin=new W.Thickness(11),
                    StrokeDashArray=new M.DoubleCollection{15,110},StrokeDashCap=M.PenLineCap.Round,
                    RenderTransformOrigin=new W.Point(.5,.5)
                };
                var rotation=new M.RotateTransform();
                spinner.RenderTransform=rotation;
                rotation.BeginAnimation(M.RotateTransform.AngleProperty,new A.DoubleAnimation(0,360,TimeSpan.FromSeconds(1.6)){ RepeatBehavior=A.RepeatBehavior.Forever });
                dial.Children.Add(spinner);
            }
            numbers.HorizontalAlignment=W.HorizontalAlignment.Center;
            dial.Children.Add(numbers);
            top.Children.Add(dial);
            scanAction=Button(T(done?"nav_programs":"scan_stop"),()=>{
                if(done) DismissScan();
                else { State.StopCheck(); UpdateScan(); }
            },true);
            scanAction.VerticalAlignment=W.VerticalAlignment.Center;
            scanAction.HorizontalAlignment=W.HorizontalAlignment.Right;
            scanAction.Margin=new W.Thickness(0,8,0,0);
            Dock(body,scanAction,C.Dock.Bottom);
            var info=new C.WrapPanel { HorizontalAlignment=W.HorizontalAlignment.Center };
            stageLabel.TextWrapping=W.TextWrapping.Wrap;
            info.Children.Add(stageLabel);
            found.Margin=new W.Thickness(18,6,18,6);
            info.Children.Add(found);
            info.Children.Add(elapsed);
            top.Children.Add(info);
            Dock(body,top,C.Dock.Top);
            var sources=new C.StackPanel();
            sourceRows.Clear();
            foreach(var key in report.Sources.Keys)
            {
                var line=new C.DockPanel();
                var label=Text("",13,true);
                var badge=new C.Border { CornerRadius=new W.CornerRadius(14),Padding=new W.Thickness(14,5,14,5),Child=label };
                sourceRows[key]=(badge,label);
                Dock(line,badge,C.Dock.Right);
                var icon=key switch { "s_store"=>"grid","s_nv"=>"gear","s_wu"=>"refresh","s_web"=>"search","scan_custom"=>"folder","s_choco"=>"doc",_=>"down" };
                var tint=key switch { "s_nv"=>Green,"s_store"=>Accent,"s_choco"=>Orange,"s_wu"=>Accent,_=>Muted };
                var product=key switch { "s_store"=>"Microsoft Store", "s_nv"=>"NVIDIA App",
                    "s_winget"=>"App Installer", "s_choco"=>"Chocolatey", _=>null };
                var app=product==null?null:State.Apps.FirstOrDefault(a=>a.Name.Equals(product,StringComparison.OrdinalIgnoreCase));
                if(app!=null && State.IconsByKey.ContainsKey(app.Key)) Dock(line,AppImage(app.Name,app.Key,28),C.Dock.Left);
                else
                {
                    var mark=Badge(icon,tint);
                    mark.Width=mark.Height=28;
                    Dock(line,mark,C.Dock.Left);
                }
                line.Children.Add(Text(T(key),15,true));
                sources.Children.Add(Panel(line,6));
            }
            body.Children.Add(new C.ScrollViewer { Content=sources, VerticalScrollBarVisibility=C.ScrollBarVisibility.Auto });
            if(Root.IsLoaded) scanTimer.Start();
        }

        void UpdateScan()
        {
            var report=State.Report;
            if(page!=View.Programs || report==null || dismissed==report || State.JobRunning || owner._selfUpdating)
            {
                if(shown!=null) HideScan();
                return;
            }
            // A late background search must not cover the newly available application list.
            if (!State.Checking && (report.DriversPending || report.VendorsPending))
            {
                if (shown != null) DismissScan();
                return;
            }
            if (!State.Checking && shown!=report) return;
            bool done = !State.Checking;
            if (shown!=report || finished!=done) ShowReport(report,done);
            if (finished && DateTime.UtcNow>=closeAt) { DismissScan(); return; }
            if (Root.IsLoaded && !scanTimer.IsEnabled) scanTimer.Start();
            int total=report.Sources.Count, count=report.Completed;
            numbers.Text=total==0 ? report.Clock.Elapsed.ToString(@"mm\:ss") : $"{count} / {total}";
            double length= Math.PI*(136-8)/8;
            double fraction=total==0 ? finished && !report.Cancelled ? 1 : 0 : (double)count/total;
            ring.StrokeDashArray= new M.DoubleCollection { length*fraction, length };
            ring.Visibility=fraction==0 ? W.Visibility.Hidden : W.Visibility.Visible;
            stageLabel.Text=finished ? T(report.Cancelled?"scan_cancelled":report.HasErrors?"scan_partial":report.HasWarnings?"vendor_warning":"scan_done") :
                State.Stopping ? T("scan_stopping") : T(State.CheckStage);
            elapsed.Text=total>0 ? T("scan_count")+"   ·   "+report.Clock.Elapsed.ToString(@"mm\:ss") : T("scan_local");
            found.Text=finished ? report.Cancelled ? T("scan_previous") : report.Failed ? State.LastError ?? T("scan_partial") :
                F("hdr_updates_n",owner.RowsFor(Filter.Updates).Count()) : F("scan_found",report.Candidates);
            scanAction!.IsEnabled=finished || State.CanStop;
            scanAction.Visibility=finished || State.CanStop || State.Stopping ? W.Visibility.Visible : W.Visibility.Collapsed;
            foreach(var (key,status) in report.Sources)
            {
                var (badge,label)=sourceRows[key];
                var (text,color)=status switch {
                    ScanStatus.Finished=>("scan_ready",Green),
                    ScanStatus.Running=>("sub_checking",Accent),
                    ScanStatus.Partial=>("vendor_partial",Orange),
                    ScanStatus.Error=>("res_fail",Red),
                    ScanStatus.Cached=>("scan_cached",Accent),
                    ScanStatus.Stopped=>("scan_cancelled",Muted),
                    ScanStatus.Skipped=>("scan_skip",Muted),
                    _=>("st_Queued",Muted)
                };
                label.Text=status is ScanStatus.Cached or ScanStatus.Skipped or ScanStatus.Pending
                    ? T(text) : $"{report.Duration(key)}   ·   {T(text)}";
                if (key == "s_vendors" && report.VendorDetails != null)
                {
                    label.Text += "  " + report.VendorCount;
                    badge.ToolTip = report.VendorDetails;
                }
                label.Foreground=Paint(color);
                badge.Background=Paint(color.Blend(Theme.P.Panel,.12f));
            }
        }
    }
}
