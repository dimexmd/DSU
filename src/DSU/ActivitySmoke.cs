using C = System.Windows.Controls;
using W = System.Windows;
using static DSU.Loc;

namespace DSU;

public sealed partial class MainForm
{
    static void VerifyPublisherSources()
    {
        var report = new CheckReport(new Settings { SourceVendors = true });
        report.SetVendorDetails(3, new[] { "Example — HTTP 503" });
        report.Set("s_vendors", ScanStatus.Partial);
        report.Finish();
        if (report.HasErrors || !report.HasWarnings || report.VendorCount != "2/3" ||
            !report.Timings().Contains("Example — HTTP 503"))
            throw new InvalidDataException("Partial publisher checks");
        if (Winget.Explain(unchecked((int)0x8A150102), "").outcome != Winget.Outcome.Busy ||
            Winget.Explain(unchecked((int)0x8A150109), "") != (Winget.Outcome.Ok, "x_reboot", "") ||
            Winget.Explain(unchecked((int)0x8A15010A), "").outcome != Winget.Outcome.Failed)
            throw new InvalidDataException("winget installer codes");
        InstalledApp Local(string name, string version) => new() { Name = name, Version = version };
        UpdateItem Offer(string name) => new() { Name = name, Id = "test." + name, Current = "1.0", Available = "2.0", IconKey = name + "|1.0" };
        var kept = AppState.CarryOver(new[] { Offer("Same"), Offer("Newer"), Offer("Updated"), Offer("Removed") },
            new() { Local("Same", "1.0"), Local("Newer", "1.0"), Local("Updated", "1.0"), Local("Removed", "1.0") },
            new() { Local("Same", "1.0"), Local("Newer", "1.5"), Local("Updated", "2.0") });
        if (kept.Count != 2 || kept[0].Current != "1.0" || kept[1].Current != "1.5" || kept[1].IconKey != "Newer|1.5")
            throw new InvalidDataException("Offline update list");
        var known = new List<InstalledApp> { Local("Site", "1.0"), Local("Gone", "1.0") };
        known[0].VendorVersion = "2.0";
        known[0].CatalogVersion = "1.0";
        var rescan = new List<InstalledApp> { Local("Site", "1.1"), Local("New", "1.0") };
        AppState.CarrySites(known, rescan);
        if (rescan[0].VendorVersion != "2.0" || rescan[0].CatalogVersion != null || rescan[1].VendorVersion != null ||
            !StoreCatalog.NoAnswer("product:timeout") || StoreCatalog.NoAnswer("older:1.0.0.0") || StoreCatalog.NoAnswer("lookup:NotFound") ||
            !Winget.HashOverrideOff("{\"adminSettings\":{\"InstallerHashOverride\": false}}") ||
            Winget.HashOverrideOff("{\"adminSettings\":{\"InstallerHashOverride\":true}}"))
            throw new InvalidDataException("Saved site versions");
        static string? Page(string body) => CustomSources.ReadPage(body, "2.0", "https://example.org/", "Example").version;
        if (Page("<b>Example 2.1</b> (99.9 MB)") != "2.1" ||
            Page("<script type='application/ld+json'>{\"softwareVersion\":\"2.3\"}</script>") != "2.3" ||
            Page("Версия 2.4") != "2.4" || Page("Version 2.4 beta") != null ||
            Page("Version 2.2, Version 2.3") != null || Page("99.9 MB") != null ||
            CustomSources.SuggestUrl("https://localhost/example") != null)
            throw new InvalidDataException("Publisher page detection");
        foreach (var arch in new[] { "x86", "x64", "arm64" })
        {
            var key = SourceCatalog.Match(new InstalledApp { Name = "VLC media player", Version = "3.0.1",
                Publisher = "VideoLAN", PackageArchitecture = arch });
            if (key == null || !PublisherFeeds.All[key].Url.EndsWith("-" + arch) ||
                PublisherFeeds.Read(key, "3.0.24\n") != "3.0.24")
                throw new InvalidDataException("VLC architecture " + arch);
        }
        if (SourceCatalog.Match(new InstalledApp { Name = "Google Chrome", Version = "120.0", Publisher = "Google LLC" }) != null ||
            PublisherFeeds.Read("speedfan", "<b>SpeedFan 4.52</b>") != "4.52")
            throw new InvalidDataException("Publisher feed selection");
    }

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
            if (Environment.GetEnvironmentVariable("DSU_SOURCE_PREVIEW") == "1")
            {
                var sample = new InstalledApp { Name = "Example", Version = "1.0" };
                var preview = ProgramMenu(new ProgramRow { Name = sample.Name, App = sample, Status = RowStatus.Unknown }, Root, false);
                preview.IsOpen = true;
                try
                {
                    preview.UpdateLayout();
                    if (!preview.Items.OfType<C.MenuItem>().Any(m => Equals(m.Header, T("src_discover"))))
                        throw new InvalidOperationException("Missing source discovery command");
                    var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
                        (int)Math.Ceiling(preview.ActualWidth), (int)Math.Ceiling(preview.ActualHeight),
                        96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    bitmap.Render(preview);
                    var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                    using var file = File.Create($"source-menu-{theme}.png");
                    encoder.Save(file);
                }
                finally { preview.IsOpen = false; }
            }
            Details(claude);
            Root.UpdateLayout();
            if(layout.Margin.Right!=drawer.Width) throw new InvalidOperationException("Drawer overlap");
            VerifyLayout(theme,View.Programs,"-Details");
            HideDetails();
            Root.UpdateLayout();
        }
    }
}
