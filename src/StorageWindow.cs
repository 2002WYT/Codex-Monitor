namespace CodexMonitor;
internal sealed class StorageWindow : DialogWindow
{
    readonly StorageView panel;
    readonly Source source;
    readonly StorageSchedule schedule = new();
    readonly DispatcherTimer timer = new() { Interval=TimeSpan.FromSeconds(1) };
    readonly CancellationTokenSource lifetime = new();
    long started;
    bool fitted;
    internal StorageSnapshot? Latest { get; private set; }
    internal bool Busy { get; private set; }
    internal string Error { get; private set; } = "";

    internal StorageWindow(Dashboard parent, Source profile) : base(L("storageSpace"),820,668)
    {
        Owner = parent; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        MinWidth=460; MinHeight=250;
        MaxHeight=Math.Max(300, SystemParameters.WorkArea.Height*.88);
        Height=300;
        Width=Math.Min(Width,SystemParameters.WorkArea.Width*.92);
        Brand(L("storageSpace"));
        source=profile;
        panel=new StorageView(profile.ServerName,()=>_ = Read(true));
        var scroll=Root.Add(new ScrollViewer {Content=panel, VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        panel.Margin=new(22,10,22,22);
        Loaded += (_,_) => { timer.Start(); _ = Read(false); };
        timer.Tick += (_,_) =>
        {
            if (Busy || !IsVisible || WindowState==WindowState.Minimized || Owner.WindowState==WindowState.Minimized) return;
            long elapsed=Environment.TickCount64-started;
            if (elapsed>=StorageSchedule.ManualSeconds*1000) panel.Reload!.IsEnabled=true;
            if (elapsed>=StorageSchedule.AutoSeconds*1000) _=Read(false);
        };
        PreviewKeyDown += (_,e) =>
        {
            if(e.Key==Key.Escape){e.Handled=true;Close();}
            else if(e.Key==Key.F5){e.Handled=true;_=Read(true);}
        };
        Closed += (_,_) => { timer.Stop();lifetime.Cancel();lifetime.Dispose(); };
    }
    internal async Task Read(bool manual)
    {
        long now=Environment.TickCount64;
        if (Busy || lifetime.IsCancellationRequested || !schedule.Due(manual,now)) return;
        started=now; Busy=true;
        panel.Reload!.IsEnabled=false;
        panel.Display(Latest,true);
        try
        {
            Latest=await StorageProbe.Read(source,lifetime.Token);
            Error="";
        }
        catch(Exception e) when(!lifetime.IsCancellationRequested)
        {
            Error=e is SshAuthException or SshKeyException or NotSupportedException ? Collector.Error(e) : L("storageError");
        }
        catch (Exception) when(lifetime.IsCancellationRequested) { }
        finally { Busy=false; }
        if (!lifetime.IsCancellationRequested)
        {
            panel.Display(Latest,false,Error);
            if (Latest!=null && !fitted)
            {
                fitted=true;
                SizeToContent=SizeToContent.Height;
                UpdateLayout();
                var work=SystemParameters.WorkArea;
                Top=Math.Max(work.Top,Math.Min(Owner.Top+(Owner.ActualHeight-ActualHeight)/2,work.Bottom-ActualHeight));
            }
        }
    }
}

public static partial class Verification
{
    // Deliberately separate from --check-remote-ui. This opens only storage windows,
    // with no dashboard engine, Slurm poller, logging source or performance sampling.
    static async Task CheckStorage(Dashboard win,string folder)
    {
        if(!win.Isolated) throw new InvalidOperationException();
        var names=Environment.GetCommandLineArgs().Skip(2).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if(names.Length is <1 or >4) throw new ArgumentException();
        var profiles=Options.Load();
        var sources=profiles.Sources.Where(s=>s.Type=="SSH").Concat(profiles.Servers.Select(s=>s.Connection())).ToList();
        var aliases=SshLogin.Aliases();
        var inputs=names.Select(name=>sources.LastOrDefault(s=>s.ServerName==name) ??
            (aliases.Contains(name) ? new Source {Type="SSH", Host=name, Enabled=false}: throw new ArgumentException())).ToArray();
        var report=Path.Combine(folder,"storage.txt");
        File.WriteAllText(report,"");
        bool failed=false;
        int n=0;
        foreach(var s in inputs)
        {
            ++n;
            Locale.Use("zh-CN");
            var window=new StorageWindow(win,s);
            try
            {
                window.Show();
                for(int i=0;i<500 && (window.Busy || window.Latest==null && window.Error=="");i++)await Task.Delay(100);
                if(window.Latest is not { } data || window.Error!="" || window.Busy)
                {
                    failed=true;
                    File.AppendAllText(report,$"Server {n}: unavailable {window.Error}\n");
                    continue;
                }
                await window.Read(true);
                if(window.Latest!=data) throw new Exception("Storage refresh throttle");
                await Task.Delay(120);
                Probe.Capture(window,Path.Combine(folder,$"storage-{n}.png"));
                window.Width=500;
                await Task.Delay(180);
                Probe.Capture(window,Path.Combine(folder,$"compact-{n}.png"));
                File.AppendAllText(report,$"Server {n}: {data.Quotas.Length} quota rows, {data.Volumes.Length} file systems; quota timeout={data.Delayed}\n");
                foreach(var e in data.Quotas.Concat(data.Volumes))
                    File.AppendAllText(report,$"{e.Kind} {e.Area} {e.Source} used={e.Used} soft={e.Soft} hard={e.Total} available={e.Available} files={e.Files} fsoft={e.FileSoft} fhard={e.FileTotal}\n");
            }
            finally { window.Close(); }
        }
        if (failed) throw new Exception("storage check failed");
    }
}
