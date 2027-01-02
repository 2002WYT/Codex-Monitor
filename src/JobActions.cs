using System.Windows.Interop;
using System.Runtime.InteropServices;
namespace CodexMonitor;

public sealed partial class Dashboard
{
    Border? alert;
    internal async void JobAlert(string message)
    {
        if (alert != null) workspace.Children.Remove(alert);
        var button = B(message, () => { OpenResources(); machines?.ReadAlerts(); }, "\uE7F4", active:true);
        var banner = alert = Box(button, Design.Panel, 8, 6, BorderColor).M(0,10,14,0);
        banner.HorizontalAlignment = HorizontalAlignment.Right;
        banner.VerticalAlignment = VerticalAlignment.Top;
        banner.MaxWidth = Math.Max(320, ActualWidth - 100);
        System.Windows.Controls.Panel.SetZIndex(banner, 50);
        workspace.Add(banner);
        await Task.Delay(6500);
        workspace.Children.Remove(banner);
        if (alert == banner) alert = null;
    }
    internal void LinkJob(Button anchor, Job job, string receipt)
    {
        var configured = new Dictionary<string, Source>(StringComparer.OrdinalIgnoreCase);
        if (!Isolated && !DemoMode)
            foreach (var alias in SshLogin.Aliases()) configured[alias] = new Source { Host = alias, Type = "SSH", Enabled = false };
        foreach (var s in Opt.Sources.Where(s => s.Type == "SSH" && Remote.Valid(s))) configured[s.ServerName] = s;
        foreach (var s in Opt.Servers) configured[s.Name] = s.Connection();
        if (DemoMode) configured["cluster-demo"] = new Source { Host = "cluster-demo", Type = "SSH" };
        var route = Target(job);
        string host = route.StartsWith("SSH · ", StringComparison.Ordinal) ? route[6..] : "";
        var exact = configured.Values.Where(s => s.Host.Equals(host, StringComparison.OrdinalIgnoreCase) ||
            s.ServerName.Equals(host, StringComparison.OrdinalIgnoreCase)).ToArray();
        void Open(Source s)
        {
            if (!DemoMode && machines?.Connected(s.ServerName) != true && !Prompt(this,L("connectReceipt", s.ServerName,receipt))) return;
            if (Window.GetWindow(anchor) is Detail detail) detail.Close();
            OpenResources();
            machines!.LocateReceipt(s, receipt);
        }
        if (exact.Length == 1) { Open(exact[0]); return; }
        if (configured.Count == 0) { OpenResources(); return; }
        Choices(anchor, (exact.Length > 1 ? exact : configured.Values.ToArray()).Select(s =>
            (s.ServerName + " · " + s.Host, (Action)(() => Open(s)))).ToArray());
    }
    internal void AttachSubmission(StackPanel panel, Job job, Payload data)
    {
        if (!data.Command.Contains("sbatch", StringComparison.Ordinal)) return;
        string cmd = Routing.Detect(job.Origin, data.Command).Inner;
        if (job.Exit is not (null or 0) || Submission.Receipt(cmd == "" ? data.Command : cmd, data.Text) is not { } id) return;
        Button link = null!;
        link = panel.Add(B(L("job",id), () => LinkJob(link, job, id), "\uE8FD", L("slurm"), true).M(0,5));
        link.HorizontalAlignment = HorizontalAlignment.Left;
    }
}

public sealed partial class ResourcesView
{
    readonly SlurmJournal journal;
    readonly Button journalButton;
    readonly List<string> messages = [];
    string receipt = "";
    MachineWatch? waitingFor;
    internal bool Connected(string name) => servers.ContainsKey(name);
    internal void LocateReceipt(Source host, string id)
    {
        Add(host);
        if (selected == null || selected.Name != host.ServerName) return;
        receipt = id; waitingFor = selected;
        filter = id; app.ResourceQuery(false, id);
        ResolveReceipt(selected);
        if (waitingFor != null)
        {
            selected.Receipt = id;
            selected.Refresh(true);
        }
        Draw();
    }
    void ResolveReceipt(MachineWatch server)
    {
        if (waitingFor != server || selected != server || server.Last is not { Scheduler:"已更新" } sample) return;
        var matches = sample.Queue.Where(j => Submission.Matches(receipt, j.Id)).ToList();
        if (matches.Count == 0) return;
        waitingFor = null;
        if (matches.Count == 1) Inspect(new(server,matches[0]));
    }
    internal void ObserveJobs(MachineWatch server)
    {
        if (server.Disconnected) { journal.Gap(server.Scope); return; }
        if (server.Last is not { } sample) return;
        var alerts = journal.Observe(server.Scope, sample, app.Opt);
        foreach (var j in alerts)
        {
            string text = server.Name + " · " + L("job",j.Id) + " · " + ResourceText.State(j.State);
            messages.Insert(0, text);
            if (messages.Count > 50) messages.RemoveAt(messages.Count-1);
        }
        if (alerts.Count > 0)
        {
            app.JobAlert(messages[0]);
            journalButton.Foreground = C(Mint);
            journalButton.ToolTip = messages[0];
            if (app.Opt.SystemAlerts && !app.DemoMode && !app.Isolated) JobNotification.Show(app,string.Join("\n",messages.Take(3)));
        }
        ResolveReceipt(server);
    }
    void Timeline(StackPanel panel, string scope, string id)
    {
        var history = journal.Get(scope,id);
        if (history == null) return;
        var head = panel.Add(new WrapPanel().M(0,16,0,6));
        head.Add(T(L("jobTimeline"),16,Paper,true).M(0,6,14,6));
        head.Add(B(L(history.Watch ? "unwatchJob" : "watchJob"), () =>
        {
            journal.Follow(scope,id,!history.Watch);
            Draw();
        },"\uE734",active:history.Watch));
        head.Add(B(L("clearTrail"), () => { if (Prompt(app,L("clearConfirm",id))) { journal.Clear(scope,id); Draw(); } }).M(8));
        if (journal.WriteFailed) panel.Add(T(L("saveFailed"), 14, Amber));
        var events = history.Events;
        var box = panel.Add(new StackPanel());
        void Event(Transition e)
        {
            var line = box.Add(new WrapPanel().M(0,4));
            line.Add(T(ResourceText.State(e.State), 14, e.Alert ? Mint : Paper, true).M(0,0,14));
            line.Add(T(L("seenAt",e.Seen.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss")),13,Muted).M(0,1,14));
            var time = e.State == "PENDING" ? e.Submit : SlurmJournal.Finished(e.State) ? e.End : e.Start;
            if (time is not ("" or "N/A" or "Unknown" or "(null)"))
                line.Add(T(L("slurmAt", time.Replace('T',' ')),13,Blue));
        }
        foreach (var e in events.TakeLast(5).Reverse()) Event(e);
        if (events.Count > 5)
        {
            Button more = null!;
            more = panel.Add(B(L("history") + " · " + events.Count, () =>
            {
                foreach (var e in events.SkipLast(5).Reverse()) Event(e);
                more.Visibility = Visibility.Collapsed;
            }));
        }
    }
    internal void ReadAlerts() { Select(null); ShowJournal(); }
    void ShowJournal()
    {
        var dialog = new DialogWindow(L("jobTimeline"), 760, 625) { Owner=app, WindowStartupLocation=WindowStartupLocation.CenterOwner };
        dialog.Brand(L("jobTimeline"));
        var root = new StackPanel();
        dialog.Root.Add(new ScrollViewer { Content=root, VerticalScrollBarVisibility=ScrollBarVisibility.Auto }.M(18,8,18,16));
        if (messages.Count > 0)
        {
            foreach (string msg in messages.Take(8)) root.Add(T(msg,14,Mint).M(0,3));
            messages.Clear(); journalButton.Foreground = C(Paper); journalButton.ToolTip = L("jobTimeline");
        }
        foreach (var s in servers.Values.Where(x => selected == null || x == selected))
        {
            root.Add(T(s.Name,17,Paper,true).M(0,14,0,5));
            var trails = journal.Recent(s.Scope).ToArray();
            int offset = 0;
            var group = root.Add(new StackPanel());
            Button next = null!;
            void More()
            {
                foreach (var t in trails.Skip(offset).Take(40))
                {
                    var item = group.Add(new StackPanel());
                    var top = item.Add(new WrapPanel().M(0,4));
                    var details = item.Add(new StackPanel {Visibility=Visibility.Collapsed});
                    var last = t.Events[^1];
                    top.Add(B(L("job",t.Id) + " · " + ResourceText.State(last.State), () =>
                    {
                        details.Children.Clear();
                        details.Visibility = details.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                        if (details.Visibility == Visibility.Visible)
                            foreach (var e in t.Events.AsEnumerable().Reverse())
                            {
                                var at = SlurmJournal.Finished(e.State) ? e.End : e.State == "PENDING" ? e.Submit : e.Start;
                                details.Add(T(ResourceText.State(e.State)+"   "+L("seenAt",e.Seen.LocalDateTime)+"    "+L("slurmAt",at),13,Muted).M(12,3));
                            }
                    }, "\uE70D",active:t.Watch));
                    Button follow = null!;
                    follow = top.Add(B(L(t.Watch?"unwatchJob":"watchJob"), () =>
                    {
                        journal.Follow(s.Scope,t.Id,!t.Watch); follow.Content = L(t.Watch?"unwatchJob":"watchJob"); Active(follow,t.Watch);
                    },active:t.Watch).M(6));
                    top.Add(B(L("clearTrail"), () => {
                        if (!Prompt(dialog,L("clearConfirm",t.Id))) return;
                        journal.Clear(s.Scope,t.Id); group.Children.Remove(item);
                    }).M(6));
                }
                offset += 40; next.Visibility = offset < trails.Length ? Visibility.Visible : Visibility.Collapsed;
            }
            next = root.Add(B(L("nextPage"),More)); More();
            if (trails.Length == 0) root.Add(T(L("noJobs"),14,Muted));
        }
        if (servers.Count == 0) root.Add(T(L("selectServer"),14,Muted));
        dialog.ShowDialog(); Draw();
    }
}

internal static class JobNotification
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Balloon
    {
        internal int Size;
        internal IntPtr Owner;
        internal uint Id, Flags, Callback;
        internal IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] internal string Tip;
        internal uint State, Mask;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)] internal string Body;
        internal uint Timeout;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] internal string Title;
        internal uint Style;
        internal Guid Guid;
        internal IntPtr Picture;
    }
    [DllImport("shell32.dll", CharSet=CharSet.Unicode)] static extern bool Shell_NotifyIcon(uint operation, ref Balloon icon);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr LoadIcon(IntPtr instance, IntPtr id);
    static uint serial;
    internal static async void Show(Window window, string body)
    {
        var icon = new Balloon { Size=Marshal.SizeOf<Balloon>(), Owner=new WindowInteropHelper(window).Handle, Id=++serial,
            Flags=2|4|16, Icon=LoadIcon(IntPtr.Zero, new IntPtr(32512)), Tip="Codex Monitor", Title="Codex Monitor · Slurm",
            Body=body[..Math.Min(254,body.Length)], Style=1|128 };
        if (Shell_NotifyIcon(0,ref icon))
        {
            await Task.Delay(TimeSpan.FromSeconds(18));
            Shell_NotifyIcon(2,ref icon);
        }
    }
}
