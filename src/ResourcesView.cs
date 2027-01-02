using static CodexMonitor.ResourceText;
namespace CodexMonitor;

public record AllocationRow(MachineWatch Server, BatchJob Job, bool ShowServer = false)
{
    // Capture validity together with the sample so recycled list rows cannot outlive their status.
    public bool Stale { get; } = Server.Disconnected || (Job.Current ? Server.Last?.Scheduler : Server.Last?.Accounting) != "已更新";
    public bool Matches(string tab) => tab == "全部" || !Stale && (tab switch
    {
        "运行中" => Job.Current && Job.Running,
        "排队中" => Job.Current && Job.Pending,
        "已结束" => !Job.Current && !Job.Pending && !Job.Running && Job.State is not ("SETTLING" or "UNKNOWN"),
        "异常" => Job.Failed,
        _ => false
    });
}
public sealed partial class ResourcesView : Grid, IDisposable
{
    readonly Dashboard app;
    readonly Dictionary<string, MachineWatch> servers = new(StringComparer.OrdinalIgnoreCase);
    readonly StackPanel sources = new();
    readonly DockPanel page = new();
    readonly WrapPanel modes;
    readonly TextBlock title = T(L("slurm"), 19, Paper, true), summary = T("", 13, Muted);
    readonly Button connect, back, disconnect, work, node, compute, refresh, remoteOutput;
    readonly ComputeView inventory = new();
    bool computeView, storageView;
    readonly Button storageTab;
    readonly StorageView storage = new();
    readonly ScrollViewer storagePage = new() { VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
    string nodeFilter = "", assignment = "";
    readonly Border content = Box(null, Ink, 0);
    readonly ListBox queue = new();
    readonly DockPanel queuePage = new();
    readonly StackPanel view = new();
    readonly List<Button> filters = [];
    readonly StackPanel empty = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    readonly TextBlock emptyTitle = T("", 17, Paper, true), emptyHint = T("", 14, Muted);
    readonly MetricTile cpu = new("CPU", Mint), ram = new(L("memory"), Blue), gpu = new("GPU", Amber);
    readonly Grid plots = new();
    readonly ScrollViewer info = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly StackPanel sheet = new();
    readonly TextBlock detailStatus = T("", 14, Muted);
    readonly StackPanel devices = new();
    readonly Dictionary<string, Source> hosts = new(StringComparer.OrdinalIgnoreCase);
    string filter = "", jobId = "", category = "全部";
    MachineWatch? selected;
    internal MachineWatch? CurrentWatch => selected;
    bool nodeView, disposed, started, fromAll;
    double? savedOffset;
    string sidebarKey = "";
    readonly Dictionary<MachineWatch, (DateTimeOffset?, DateTimeOffset?, DateTimeOffset?, string, string, string, string)> lastUpdate = new();
    public ResourcesView(Dashboard owner)
    {
        app = owner; Visibility = Visibility.Collapsed;
        journal = new SlurmJournal(app.Isolated || app.DemoMode ? null : Path.Combine(Options.Home, "job-transitions.json"));
        (connect, disconnectAll) = BuildSidebar();
        var main = this.Add(Box(page, Design.Panel, 8, 0, BorderColor)); Grid.SetColumn(main, 2);
        var heading = page.Add(new DockPanel { Height = 50 }.M(14, 3, 12), Dock.Top);
        disconnect = heading.Add(StopButton(L("disconnect"), Disconnect, L("stopMonitoring")), Dock.Right);
        if (!app.DemoMode) heading.Add(B("", () => app.ShowConnections(selected?.Source), "\uE946", L("connections")), Dock.Right);
        journalButton = heading.Add(B("",ShowJournal,"\uE823",L("jobTimeline")),Dock.Right);
        refresh = heading.Add(B("", RefreshSelected, "\uE72C", L("refreshJobs")), Dock.Right);
        remoteOutput = heading.Add(B(L("followLogs"), () =>
        {
            if (selected != null && hosts.TryGetValue(selected.Name, out var source)) app.OpenTerminalFor(source, "");
        }, "\uE756"), Dock.Right);
        back = heading.Add(B(L("back"), Back, "\uE72B").M(0, 0, 6));
        heading.Add(title.M(3));
        // Give the tabs first claim on the row. Status text may disappear or
        // change length without moving the navigation or the content below it.
        var navigation = page.Add(new DockPanel().M(16, 0, 15, 10), Dock.Top);
        var mode = navigation.Add(new WrapPanel(), Dock.Left);
        navigation.Add(summary.M(10)).HorizontalAlignment = HorizontalAlignment.Right;
        work = mode.Add(B(L("queue"), () => SetSection(false, false)));
        compute = mode.Add(B(L("compute"), () => ChangeInventory(true)).M(6));
        node = mode.Add(B(L("login"), () => SetSection(true, false)).M(6));
        storageTab = mode.Add(B(L("storageSpace"), () => SetSection(false, true)).M(6));
        modes = mode;
        page.Add(Box(null, BorderColor, 0), Dock.Top).Height = 1;
        content.Background = C(Design.Panel); page.Add(content);
        var segments = queuePage.Add(new WrapPanel().M(12, 10, 8, 10), Dock.Top);
        foreach (var name in new[] { "全部", "运行中", "排队中", "已结束", "异常" })
        {
            var b = segments.Add(B(Locale.BuiltIn(name), () => { category = name; Draw(); }).M(0, 0, 4));
            b.Tag = name; filters.Add(b);
        }
        var column = AllocationLine.Layout();
        string[] captions = [L("jobName"), L("status"), L("partition"), L("elapsed"), L("reason")];
        for (int i = 0; i < captions.Length; i++)
        {
            var label = column.Add(T(captions[i], 13, Muted).M(0, 0, 5));
            label.TextWrapping = TextWrapping.Wrap; label.TextTrimming = TextTrimming.None;
            Grid.SetColumn(label, i);
        }
        var header = queuePage.Add(Box(column, "#1E2126", 0, 0).M(0), Dock.Top); header.Padding = new(20, 10, 28, 10);
        queuePage.Add(detailStatus.M(18, 9, 16, 12), Dock.Bottom);
        var center = queuePage.Add(new Grid()); center.Add(queue);
        queue.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(AllocationLine)) };
        queue.Tag = this;
        queue.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && queue.SelectedItem is AllocationRow item) Inspect(item); };
        empty.Add(Icon("\uE8FD", 28, Muted)).HorizontalAlignment = HorizontalAlignment.Center;
        empty.Add(emptyTitle.M(0, 13)).HorizontalAlignment = HorizontalAlignment.Center;
        empty.Add(emptyHint.M(0, 6)).HorizontalAlignment = HorizontalAlignment.Center;
        emptyHint.TextWrapping = TextWrapping.Wrap; emptyHint.TextAlignment = TextAlignment.Center; emptyHint.MaxWidth = 390;
        center.Add(empty);
        info.Content = sheet;
        for (int i = 0; i < 3; i++) plots.ColumnDefinitions.Add(new());
        plots.Add(cpu.M(0, 0, 4)); plots.Add(ram.M(4, 0, 4)); Grid.SetColumn(ram, 1); plots.Add(gpu.M(4)); Grid.SetColumn(gpu, 2);
        view.Add(plots.M(12, 15, 12));
        view.Add(devices.M(18, 12, 18, 0));
        storagePage.Content = storage.M(15,16,15,20);
    }
    void SetSection(bool login, bool space)
    {
        nodeView = login;
        storageView = space;
        ChangeInventory(false);
        Back();
    }
    public void Start()
    {
        idle.Stop(); leftAt = null;
        if (started) { if (!app.DemoMode) LoadHosts(); RebuildSources(); Draw(); return; }
        started = true;
        if (app.DemoMode)
        {
            connect.Visibility = Visibility.Collapsed;
            Add(new Source { Type = "SSH", Host = "cluster-demo", Interval = 30 });
        }
        else { LoadHosts(); RebuildSources(); Draw(); }
    }
    public void Filter(string text)
    {
        if (computeView) { nodeFilter = text.Trim(); if (started) Draw(); return; }
        if (filter == text.Trim()) return;
        waitingFor = null; receipt = "";
        if (selected != null) selected.Receipt = "";
        filter = text.Trim();
        if (started)
        {
            if (filter.Length > 0 && (nodeView || storageView || jobId != "")) { SetSection(false, false); }
            else Draw();
        }
    }
    internal bool Computing => computeView;
    void ChangeInventory(bool show, string nodeList = "")
    {
        if (show && selected == null) return;
        if (show) nodeView = storageView = false;
        bool changed = computeView != show;
        computeView = show;
        assignment = nodeList;
        if (show && jobId != "") nodeFilter = "";
        if (changed) app.ResourceQuery(show, show ? nodeFilter : filter);
        if (show) Draw();
    }
    internal Func<Source, IMachineProbe>? Fixture;
    public void Add(Source s)
    {
        if (disposed || stopping.Contains(s.ServerName)) return;
        if (!servers.TryGetValue(s.ServerName, out var server))
        {
            server = new MachineWatch(s, app.DemoMode);
            if (app.Isolated && Fixture != null) server.ProbeFactory = () => Fixture(s);
            servers[s.ServerName] = server; server.Changed += Changed;
            server.Begin();
        }
        Select(server);
    }
    internal void RefreshSelected()
    {
        if (app.DemoMode || !refresh.IsEnabled || selected == null) return;
        if (storageView) { selected.RefreshStorage(); return; }
        selected.Refresh(true);
        summary.Text = L("refreshing");
        refresh.IsEnabled = false;
    }
    void Select(MachineWatch? server)
    {
        waitingFor = null; receipt = "";
        if (selected != null) { selected.SelectedJob = ""; selected.Receipt = ""; }
        storageView = false; ChangeInventory(false); selected = server; nodeView = server?.Local == true;
        fromAll = false; savedOffset = 0; refresh.IsEnabled = true;
        jobId = ""; category = "全部"; RebuildSources(); Draw();
    }
    internal bool BackFromJob()
    {
        if (computeView && jobId != "") { Back(); return true; }
        if (jobId == "") return false;
        Back();
        return true;
    }
    internal void Changed(MachineWatch server)
    {
        if (disposed) return;
        ObserveJobs(server);
        if (server.ConnectionCancelled) { _ = CloseServer(server); return; }
        RebuildSources();
        var sample = server.Last;
        var key = (sample?.QueueTime, sample?.AccountTime, sample?.StepTime, sample?.Scheduler ?? "", sample?.Accounting ?? "", sample?.Steps ?? "", server.Disconnected ? server.Message : "");
        var changed = !lastUpdate.TryGetValue(server, out var old) || old != key;
        lastUpdate[server] = key;
        if (!IsVisible || selected != null && selected != server) return;
        if (nodeView || computeView || storageView || changed || !refresh.IsEnabled && selected == server)
        {
            refresh.IsEnabled = true;
            Draw();
        }
    }
    internal void Back()
    {
        if (computeView && jobId != "") { ChangeInventory(false); Draw(); return; }
        if (selected != null) selected.SelectedJob = "";
        if (fromAll) { selected = null; fromAll = false; RebuildSources(); }
        refresh.IsEnabled = true;
        jobId = ""; info.ScrollToTop(); Draw();
    }
    public void Inspect(AllocationRow item)
    {
        if (selected != null) selected.SelectedJob = "";
        fromAll = selected == null;
        savedOffset = Find<ScrollViewer>(queue)?.VerticalOffset ?? 0;
        selected = item.Server; jobId = item.Job.Id;
        nodeView = storageView = false; RebuildSources(); info.ScrollToTop(); Draw();
    }
    void Display(UIElement child) { if (content.Child != child) content.Child = child; }
    internal void LanguageChanged()
    {
        if (!started) return;
        sidebarKey = "";
        RebuildSources();
        Locale.Translate(queuePage);
        Locale.Translate(view);
        Locale.Translate(storage);
        inventory.LanguageChanged();
        Draw();
    }
    void Draw()
    {
        bool detail = jobId != "";
        SyncSampling();
        var cancel = selected is { Last: null, Disconnected: false };
        var action = cancel ? L("cancelConnection") : selected?.Disconnected == true ? L("stopRetry") : L("disconnect");
        if (disconnect.Tag is TextBlock caption && caption.Text != action)
        {
            caption.Text = action;
            System.Windows.Automation.AutomationProperties.SetName(disconnect, action);
        }
        disconnect.Foreground = C(selected?.Disconnected == true ? Amber : Paper);
        back.Visibility = detail ? Visibility.Visible : Visibility.Collapsed;
        disconnect.Visibility = refresh.Visibility = selected != null && !app.DemoMode ? Visibility.Visible : Visibility.Collapsed;
        remoteOutput.Visibility = selected != null && !selected.Local && !app.DemoMode && !detail ? Visibility.Visible : Visibility.Collapsed;
        compute.Visibility = node.Visibility = work.Visibility = selected != null && !selected.Local && !detail ? Visibility.Visible : Visibility.Collapsed;
        modes.Visibility = work.Visibility;
        Active(work, !nodeView && !computeView && !storageView); Active(node, nodeView); Active(compute, computeView);
        Active(storageTab, storageView);
        refresh.ToolTip = L(storageView ? "refreshStorage" : "refreshJobs");
        System.Windows.Automation.AutomationProperties.SetName(refresh, (string)refresh.ToolTip);
        if (storageView && selected != null)
        {
            title.Text = selected.Name;
            summary.Visibility = Visibility.Collapsed;
            Display(storagePage);
            storage.Display(selected.Storage, selected.ReadingStorage || selected.Storage == null && !selected.StorageFailed && !selected.Disconnected,
                selected.Disconnected ? selected.Message : selected.StorageFailed ? L("storageError") : "");
            return;
        }
        var sample = selected?.Last;
        title.Text = detail ? (computeView ? L("computeTitle", L("job", jobId)) : L("job", jobId)) : selected == null ? L("myJobs") : selected.Local ? L("localResources") : selected.Name;
        static string When(DateTimeOffset? t) => t?.LocalDateTime.ToString(t.Value.LocalDateTime.Date == DateTime.Today ? "HH:mm:ss" : "MM-dd HH:mm") ?? "";
        bool warning = selected?.Disconnected == true || !nodeView && sample != null && sample.Scheduler != "已更新";
        summary.Text = app.DemoMode ? "" : selected == null ? L("lastWeek") : selected.Disconnected ? selected.Message :
            sample == null ? L("connectingNow") : nodeView ? L("sampled", selected.Message) :
            sample.QueueTime == null ? Locale.BuiltIn(sample.Scheduler) : L(warning ? "previousQueue" : "queueTime", When(sample.QueueTime));
        summary.Visibility = string.IsNullOrEmpty(summary.Text) ? Visibility.Collapsed : Visibility.Visible;
        summary.ToolTip = summary.Text; summary.Foreground = C(warning ? Amber : Muted);
        if (computeView && selected != null)
        {
            Display(inventory);
            var snapshot = selected.Inventory;
            if (!selected.Disconnected)
            {
                summary.Text = app.DemoMode ? "" : snapshot?.At is { } at ? L("updatedAt", When(at)) : "";
                summary.ToolTip = summary.Text;
                summary.Visibility = summary.Text == "" ? Visibility.Collapsed : Visibility.Visible;
            }
            inventory.Show(selected.Name, snapshot, nodeFilter, jobId, assignment, selected.Disconnected ? selected.Message : "");
            return;
        }
        if (nodeView && selected != null)
        {
            Display(viewScroll ??= new ScrollViewer { Content = view, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            DrawMetrics(selected); return;
        }
        if (detail)
        {
            Display(info);
            var job = sample?.Queue.FirstOrDefault(j => j.Id == jobId);
            DrawJob(job, sample); return;
        }
        Display(queuePage);
        var set = servers.Values.Where(s => !s.Local && (s == selected || selected == null)).ToArray();
        var entries = set.SelectMany(s => (s.Last?.Queue ?? []).Select(j => new AllocationRow(s, j, selected == null)))
            .Where(r => receipt != "" && filter == receipt ? Submission.Matches(receipt, r.Job.Id) : filter == "" || string.Join(" ", r.Job.Id, r.Job.Name, r.Job.Partition, r.Job.NodeList, r.Job.Reason, Reason(r.Job.Reason), r.Server.Name, r.Job.State, State(r.Job.State)).Contains(filter, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(r => r.Job.Current).ThenByDescending(r => r.Job.Running).ThenByDescending(r => r.Job.Submit).ToList();
        foreach (var b in filters)
        {
            var tab = (string)b.Tag;
            b.Content = Locale.BuiltIn(tab) + "  " + entries.Count(r => r.Matches(tab)); Active(b, tab == category);
        }
        var shown = entries.Where(r => r.Matches(category)).ToList();
        var old = savedOffset ?? Find<ScrollViewer>(queue)?.VerticalOffset ?? 0;
        savedOffset = null;
        var previous = queue.SelectedItem as AllocationRow;
        queue.ItemsSource = shown;
        if (previous != null) queue.SelectedItem = shown.FirstOrDefault(r => r.Server == previous.Server && r.Job.Id == previous.Job.Id);
        Find<ScrollViewer>(queue)?.ScrollToVerticalOffset(old);
        empty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        emptyTitle.Text = set.Length == 0 ? L("selectServer") : set.All(s => s.Disconnected) ? L("lost") : set.All(s => s.Last == null) ? L("fetching") : entries.Count > 0 || filter != "" ? L("noMatchJobs") : L("noJobs");
        emptyHint.Text = set.Length == 0 ? "" : string.Join("  ", set.Select(s => s.Disconnected ? s.Message : s.Last is { } m ?
            m.Scheduler != "已更新" ? Locale.BuiltIn(m.Scheduler) : m.Accounting != "已更新" ? Locale.BuiltIn(m.Accounting) : "" : "").Distinct());
        if (shown.Count == 0 && entries.Count > 0) emptyHint.Text = "";
        IEnumerable<string> Issues(MachineWatch s)
        {
            if (s.Disconnected) { yield return s.Message; yield break; }
            if (s.Last is not { } m) yield break;
            if (m.RejectedRows > 0) yield return L("badRows", m.RejectedRows);
            if (m.Scheduler != "已更新") yield return Locale.BuiltIn(m.Scheduler);
            if (m.Accounting != "已更新") yield return Locale.BuiltIn(m.Accounting);
        }
        var warnings = set.SelectMany(s => Issues(s).Select(issue => (selected == null ? s.Name + " · " : "") + issue)).ToArray();
        bool cached = entries.Any(r => r.Stale);
        if (shown.Count == 0 && warnings.Length > 0 && entries.Count == 0 && filter == "" && !set.All(s => s.Disconnected))
            emptyTitle.Text = L("incompleteJobs");
        if (shown.Count == 0 && cached && category != "全部") emptyHint.Text = L("seeAll");
        detailStatus.Text = warnings.Length > 0 ? string.Join("    ", warnings) + (cached ? "    " + L("unconfirmedHint") : "") :
            app.DemoMode || set.Length == 0 ? "" : sample?.ControllerOnly == true ? L("controllerHistory") : sample?.AccountTime is { } stamp ? L("historyTime", When(stamp)) : "";
        detailStatus.Visibility = detailStatus.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        detailStatus.ToolTip = detailStatus.Text;
        detailStatus.Foreground = C(warnings.Length > 0 ? Amber : Muted);
    }
    ScrollViewer? viewScroll;
    internal void ExampleMetrics() => SetSection(true, false);
    void DrawMetrics(MachineWatch host)
    {
        var sample = host.Last is { Total: > 0 } m ? m : null;
        cpu.Show(Percent(sample?.Cpu), sample == null ? L("awaitingSample") : L("threads", sample.Cores), host.History.Where(h => h.Total > 0).Select(h => h.Cpu));
        ram.Show(sample == null ? "—" : Memory(sample.Used), sample == null ? "" : L("total", Memory(sample.Total)), host.History.Where(h => h.Total > 0).Select(h => h.Total == 0 ? (double?)null : 100d * h.Used / h.Total));
        var cards = sample?.Devices ?? [];
        gpu.Show(Percent(cards.Max(g => g.Busy)), cards.Length == 0 ? L("noGpu") : L("devices", cards.Length), host.History.Where(h => h.Total > 0).Select(h => h.Devices.Max(g => g.Busy)));
        devices.Visibility = cards.Length==0 ? Visibility.Collapsed : Visibility.Visible;
        devices.Children.Clear();
        for (int i = 0; i < cards.Length; i++)
        {
            var d = cards[i];
            devices.Add(T($"GPU {i}   {d.Name}", 16, Paper, true));
            devices.Add(T(L("gpuStats", Percent(d.Busy), Memory(d.Used), Memory(d.Total), (d.Temperature == null ? "—" : d.Temperature.Value.ToString("0.#", Locale.Culture) + " °C")), 14, Muted).M(0, 9, 0, 19)).TextWrapping = TextWrapping.Wrap;
        }
    }
    void DrawJob(BatchJob? job, MachineSample? sample)
    {
        sheet.Children.Clear(); sheet.Margin = new(20, 16, 20, 24);
        if (job == null) { sheet.Add(T(L("queueChanging"), 14, Muted)); if (selected != null) Timeline(sheet,selected.Scope,jobId); return; }
        var heading = sheet.Add(new DockPanel());
        if (!app.DemoMode) heading.Add(B(L("followJob"), () => app.OpenTerminalFor(hosts.GetValueOrDefault(selected!.Name), job.Id), "\uE943", active: true), Dock.Right);
        if (!job.Pending && job.NodeList != "" && job.NodeList is not ("Unknown" or "None" or "(null)" or "N/A"))
            heading.Add(B(L("compute"), () => ChangeInventory(true, job.NodeList), "\uE968").M(0, 0, 8), Dock.Right);
        Button copyId = null!;
        copyId = heading.Add(B(L("copyJob"), () => Copy(job.Id, copyId), "\uE8C8").M(0, 0, 8), Dock.Right);
        heading.Add(T(job.Name, 19, Paper, true)).ToolTip = job.Name;
        bool stale = new AllocationRow(selected!, job).Stale;
        if (stale) sheet.Add(T(L("lastStatus"), 14, Amber).M(0, 8));
        var tone = stale ? Muted : job.Pending ? Amber : job.Failed ? Pink : Mint;
        sheet.Add(T(State(job.State) + "    " + job.Partition + "    " + (job.Pending ? Reason(job.Reason) : job.NodeList), 15, tone).M(0, 9, 0, 16)).TextWrapping = TextWrapping.Wrap;
        if (job.TimeFraction is { } ratio && !job.Pending)
        {
            var track = new Grid { Height = 6 };
            track.ColumnDefinitions.Add(new() { Width = new GridLength(ratio, GridUnitType.Star) });
            track.ColumnDefinitions.Add(new() { Width = new GridLength(1 - ratio, GridUnitType.Star) });
            track.Add(Box(null, tone, 3));
            sheet.Add(Box(track, Raised, 3));
            sheet.Add(T(L("timeUsed", ratio, job.Elapsed, job.Limit), 13, Muted).M(0, 7, 0, 10));
        }
        var pairs = sheet.Add(new UniformGrid { Columns = 2 }.M(0, 4));
        pairs.SizeChanged += (_, _) => pairs.Columns = pairs.ActualWidth < 660 ? 1 : 2;
        void Pair(string label, string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value is "Unknown" or "N/A" or "—" or "(null)") return;
            var row = pairs.Add(new Grid { MinHeight = 34 }.M(0, 0, 15));
            row.ColumnDefinitions.Add(new() { Width = new GridLength(45, GridUnitType.Star), MaxWidth = 188 });
            row.ColumnDefinitions.Add(new());
            var caption = row.Add(T(label, 14, Muted).M(0, 5, 13, 5));
            caption.TextWrapping = TextWrapping.Wrap;
            caption.TextTrimming = TextTrimming.None;
            string display = Regex.Replace(value, @"(?<=\d)T(?=\d)", " ");
            var item = row.Add(T(display, 14, Paper));
            item.ToolTip = display;
            Grid.SetColumn(item, 1);
        }
        Pair(L("server"), selected!.Name);
        Pair(job.Pending ? L("requested") : L("assigned"), L("nodeCount", job.Nodes) + "    ·    " + L("cpuCount", job.Cores));
        Pair(L("gpus"), Tres(job.Extras, "gres/gpu"));
        Pair(L("memAlloc"), Tres(job.Extras, "mem"));
        Pair(L("memRequest"), job.ReqMemory);
        Pair(L("submitted"), job.Submit); Pair(job.Pending ? L("expectedStart") : L("started"), job.Start);
        Pair(job.Current ? L("expectedEnd") : L("finished"), job.End); Pair(L("remaining"), job.Remaining);
        Pair(L("cpuElapsed"), job.CpuTime); Pair(L("exitCode"), job.Exit);
        Pair(L("resourceDetails"), job.Extras);
        sheet.Add(Box(null, BorderColor, 0).M(0, 15, 0, 16)).Height = 1;
        sheet.Add(T(L("steps"), 17, Paper, true).M(0, 0, 0, 9));
        if (job.Steps.Count == 0) sheet.Add(T(job.Pending ? L("notStarted") : sample?.Steps is { Length: > 0 } status && status != "已更新" ? Locale.BuiltIn(status) : L("noStats"), 14, Muted));
        if (job.Steps.Count > 0)
        {
            void StepLine(string[] data, bool header = false)
            {
                var grid = new Grid();
                foreach (double size in new[] { 1.35, 1, .7, 1.1, 1.1, 1.1 }) grid.ColumnDefinitions.Add(new() { Width = new GridLength(size, GridUnitType.Star) });
                for (int i = 0; i < data.Length; i++)
                {
                    var text = grid.Add(T(string.IsNullOrWhiteSpace(data[i]) ? "—" : data[i], header ? 13 : 14, header ? Muted : i == 0 ? Blue : Paper).M(0, 0, 6));
                    if (header) { text.TextWrapping = TextWrapping.Wrap; text.TextTrimming = TextTrimming.None; }
                    text.ToolTip = header && i == 5 ? L("peakHint") : data[i]; Grid.SetColumn(text, i);
                }
                sheet.Add(Box(grid, header ? Raised : "#141619", 3, 10).M(0, 2));
            }
            StepLine([L("step"), L("status"), L("tasks"), L("cpuTime"), L("avgMem"), L("peakMem")], true);
            foreach (var step in job.Steps)
            {
                StepLine([step.Id, State(step.State), step.Tasks, step.Cpu, step.AverageMemory, step.MaxRss]);
                if (step.Usage.Contains("gres/gpu"))
                {
                    var stats = string.Join("    ", step.Usage.Split(',').Where(x => x.StartsWith("gres/gpu")));
                    sheet.Add(T(L("gpuStatsLabel") + "    " + stats, 13, Mint).M(10, 4, 0, 8)).TextWrapping = TextWrapping.Wrap;
                }
            }

        }
        Timeline(sheet, selected.Scope, job.Id);
    }
    public void Dispose() { disposed = true; idle.Stop(); _ = DisconnectEverything(); }
}
public class AllocationLine : Border
{
    public static Grid Layout()
    {
        var grid = new Grid();
        foreach (double width in new[] { 1.48, .97, .97, 1.22, 1.63 }) grid.ColumnDefinitions.Add(new() { Width = new GridLength(width, GridUnitType.Star) });
        return grid;
    }
    public AllocationLine()
    {
        BorderThickness = new(0, 0, 0, 1); BorderBrush = C(BorderColor); Padding = new(20, 12, 18, 12); Cursor = Cursors.Hand;
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is not AllocationRow row) return;
            var job = row.Job; var grid = Layout(); Child = grid;
            string hue = job.Failed ? Pink : job.Pending ? Amber : job.Running ? Mint : Muted;
            void Cell(int col, string text, string tint, string sub = "")
            {
                var lines = grid.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center }.M(0, 0, 10));
                Grid.SetColumn(lines, col); lines.Add(T(text, 14, tint, col == 0)); lines.ToolTip = text + "\n" + sub;
                if (sub != "") lines.Add(T(sub, 13, Muted).M(0, 4)).TextWrapping = col == 4 ? TextWrapping.Wrap : TextWrapping.NoWrap;
                if (!row.Stale && col == 3 && job.Current && job.Running && job.TimeFraction is { } ratio)
                {
                    var track = new Grid { Height = 3, ToolTip = L("timeRatio", ratio.ToString("P0", Locale.Culture)) };
                    track.ColumnDefinitions.Add(new() { Width = new GridLength(ratio, GridUnitType.Star) });
                    track.ColumnDefinitions.Add(new() { Width = new GridLength(1 - ratio, GridUnitType.Star) });
                    track.Add(Box(null, Mint, 2));
                    lines.Add(Box(track, "#343A3B", 2).M(0, 6, 6));
                }
            }
            Cell(0, job.Name, Paper, row.ShowServer ? job.Id + "  ·  " + row.Server.Name : job.Id);
            Cell(1, row.Stale ? L("previous") : ResourceText.State(job.State), row.Stale ? Amber : hue, row.Stale ? ResourceText.State(job.State) : "");
            Cell(2, job.Partition, Paper); Cell(3, job.Elapsed, Paper, job.Limit);
            Cell(4, job.Pending ? ResourceText.Reason(job.Reason) : job.NodeList, job.Pending ? Amber : Paper, L("nodeCount", job.Nodes) + " · " + L("cpuCount", job.Cores));
        };
        MouseLeftButtonUp += (_, e) =>
        {
            if (DataContext is not AllocationRow row) return;
            DependencyObject? p = this;
            while (p != null && p is not ListBox) p = VisualTreeHelper.GetParent(p);
            if (p is ListBox { Tag: ResourcesView host }) { host.Inspect(row); e.Handled = true; }
        };
    }
}
