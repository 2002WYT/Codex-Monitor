using CodexMonitor;
using System.IO;
using System.Text;
using System.Text.Json;

partial class Test
{
    static int StorageTabCheck()
    {
        Locale.Use("zh-CN");
        var app = new System.Windows.Application();
        Design.Theme();
        var owner = new Dashboard("isolated-tab") { DemoMode = true };
        using var page = new ResourcesView(owner) { Visibility = System.Windows.Visibility.Visible };
        var window = new System.Windows.Window { Content=page, Width=1060, Height=770, Background=Design.C(Design.Ink), ShowActivated=false, ShowInTaskbar=false };
        window.Show(); page.Start(); window.UpdateLayout();
        static IEnumerable<System.Windows.Controls.Button> Buttons(System.Windows.DependencyObject parent)
        {
            if (parent is System.Windows.Controls.Button b) yield return b;
            for(int i=0;i<System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);i++)
                foreach(var child in Buttons(System.Windows.Media.VisualTreeHelper.GetChild(parent,i))) yield return child;
        }
        var tabs = new[]{"queue","compute","login","storageSpace"}.Select(k =>
            Buttons(page).Single(b => b.IsVisible && System.Windows.Automation.AutomationProperties.GetName(b)==Locale.Text(k))).ToArray();
        void Click(int index)
        {
            tabs[index].RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            window.UpdateLayout();
        }
        Check(tabs.All(b=>b.Parent==tabs[0].Parent) && tabs.Select(b=>b.TranslatePoint(new(),page).X).SequenceEqual(tabs.Select(b=>b.TranslatePoint(new(),page).X).Order()),"storage is fourth in server tabs");
        // Keep the synthetic watcher, but exercise the normal timestamp row,
        // which demo mode hides. No server is contacted.
        owner.DemoMode=false;
        Click(0);
        var positions=tabs.Select(b=>b.TranslatePoint(new(),page)).ToArray();
        bool stationary=true;
        void SwitchTab(int i)
        {
            Click(i);
            var current=tabs.Select(b=>b.TranslatePoint(new(),page)).ToArray();
            Console.WriteLine($"{tabs[i].Content}  Y={current[0].Y}");
            stationary &= positions.SequenceEqual(current);
        }
        SwitchTab(2);
        Check(page.CurrentWatch is { SampleLogin:true, SampleStorage:false },"login node separate");
        SwitchTab(3);
        Check(page.CurrentWatch is { SampleLogin:false, SampleStorage:true } && Design.Find<StorageView>(page)?.IsVisible==true,"storage opens inline without login sampling");
        Probe.Capture(page,"storage-tab.png");
        SwitchTab(1); Check(page.CurrentWatch is { SampleStorage:false, SampleNodes:true },"compute tab leaves storage");
        SwitchTab(0); Check(page.CurrentWatch is { SampleStorage:false, SampleLogin:false, SampleNodes:false },"queue leaves storage");
        Check(stationary, "all four server tabs stay at identical X/Y positions");
        window.Close();
        return failed;
    }
    static void StorageChecks()
    {
        var schedule = new StorageSchedule();
        Check(schedule.Due(false,0) && !schedule.Due(true,14999) && schedule.Due(true,15000) &&
            !schedule.Due(false,314999) && schedule.Due(false,315000),"storage polling interval and manual cooldown");
        var low = new StorageGauge(79,null,100,null);
        Check(low.Level==0 && (low with {Used=80}).Level==1 && (low with {Used=90}).Level==2 &&
            (low with {Used=105}).Remaining==0, "storage alert thresholds and exceeded limit");
        var soft = new StorageGauge(405,500,510,null);
        Check(soft.SoftFirst && soft.Limit==500 && soft.Remaining==95 && soft.Level==1,
            "storage user soft and hard limits stay distinct");
        Check(new StorageGauge(500,null,1000,450).Remaining==450 && new StorageGauge(0,0,null,null).Ratio==null,
            "storage free space respects reserved blocks and missing limits");
        var data = StorageProbe.Decode(JsonSerializer.SerializeToUtf8Bytes(StorageProbe.Example()));
        Check(data.Volumes.Length==2 && data.Quotas[0].Bytes.Ratio==.6 && data.Quotas[1].Inodes.Level==2,
            "storage capacity and file count thresholds are independent");
        var malformed=Encoding.UTF8.GetBytes("""{"Quotas":[{"Kind":"personal","Source":"quota","Area":"~","Total":0,"Used":50}],"Volumes":[]}""");
        bool rejected=false;
        try {StorageProbe.Decode(malformed);} catch(InvalidDataException){rejected=true;}
        Check(rejected,"missing storage limit must not render as zero percent");
        Check(StorageProbe.Python.Contains("os.statvfs") && !StorageProbe.Python.Contains("squeue") &&
            StorageView.Bytes(1024L*1024*1024)=="1 GiB", "storage-only module embedded and IEC units");
    }
}
