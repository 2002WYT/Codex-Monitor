using System.Windows.Automation;
using System.Windows.Shapes;

namespace CodexMonitor;
public sealed partial class ResourcesView
{
    const double DefaultWidth = 224, MinimumWidth = 166, MaximumWidth = 460;
    readonly ColumnDefinition sidebar = new() { MinWidth = MinimumWidth };
    readonly Button disconnectAll;
    readonly TextBox hostFilter = Field();
    readonly TextBlock serverCount = T("", 14, Muted, true);
    readonly DispatcherTimer idle = new();
    readonly HashSet<string> stopping = new(StringComparer.OrdinalIgnoreCase);
    DateTimeOffset? leftAt;
    bool dragging;
    internal double SidebarSize => sidebar.ActualWidth;
    internal int SessionCount => servers.Count;
    internal IEnumerable<MachineWatch> Connections => servers.Values;
    internal Task StopSampling(MachineWatch server) => CloseServer(server, false);
    internal string DisconnectSchedule
    {
        get
        {
            int seconds = app.Opt.DisconnectAfter;
            if (seconds < 0) return L("manually");
            if (leftAt is { } left) return left.AddSeconds(seconds).LocalDateTime.ToString("HH:mm:ss");
            return seconds == 0 ? L("immediately") : L("after" + seconds/60);
        }
    }
    static Button StopButton(string label, Action action, string? hint = null) => new StopAction(label, action, hint);
    (Button, Button) BuildSidebar()
    {
        ColumnDefinitions.Add(sidebar);
        ColumnDefinitions.Add(new() { Width = new(12) });
        ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        var split = this.Add(new GridSplitter
        {
            Background = Brushes.Transparent,
            Cursor = Cursors.SizeWE,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            ResizeDirection = GridResizeDirection.Columns,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            KeyboardIncrement = 16,
            ToolTip = L("resizeHint")
        });
        Grid.SetColumn(split, 1);
        AutomationProperties.SetName(split, L("sidebarWidth"));
        var handle = this.Add(Box(null, BorderColor, 2));
        handle.Width = 3; handle.Height = 47; handle.IsHitTestVisible = false; Grid.SetColumn(handle, 1);
        split.MouseEnter += (_, _) => handle.Background = C(Mint);
        split.MouseLeave += (_, _) => handle.Background = C(BorderColor);
        split.DragStarted += (_, _) => dragging = true;
        split.DragCompleted += (_, e) => { dragging = false; if (!e.Canceled) SaveWidth(sidebar.ActualWidth); else Fit(); };
        split.MouseDoubleClick += (_, e) => { e.Handled = true; SaveWidth(DefaultWidth); };
        split.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Left or Key.Right or Key.Home)
            {
                e.Handled = true; SaveWidth(e.Key == Key.Home ? DefaultWidth : sidebar.ActualWidth + (e.Key == Key.Left ? -16 : 16));
            }
        };
        SizeChanged += (_, _) => { if (!dragging) Fit(); };
        Fit();
        var side = new DockPanel();
        this.Add(Box(side, Design.Panel, 8, 10, BorderColor));
        var title = side.Add(new DockPanel().M(8, 7, 8, 15), Dock.Top);
        title.Add(serverCount, Dock.Right);
        title.Add(T(L("servers"), 16, Paper, true));
        var add = side.Add(B(L("addServer"), () => Edit(null), "\uE710", active: true).M(0, 8), Dock.Bottom);
        var exit = side.Add(StopButton(L("disconnectAll"), () => _ = DisconnectEverything()).M(0, 6), Dock.Bottom);
        exit.Visibility = Visibility.Collapsed;
        var search = side.Add(new Grid().M(2, 0, 2, 10), Dock.Top);
        search.Add(hostFilter); hostFilter.Padding = new(26, 4, 12, 4);
        var icon = search.Add(Icon("\uE721", 13, Muted).M(8)); icon.HorizontalAlignment = HorizontalAlignment.Left; icon.IsHitTestVisible = false;
        var hint = search.Add(T(L("findServer"), 14, Muted).M(27)); hint.IsHitTestVisible = false;
        search.Visibility = Visibility.Collapsed;
        AutomationProperties.SetName(hostFilter, L("findServer"));
        hostFilter.TextChanged += (_, _) => { hint.Visibility = hostFilter.Text == "" ? Visibility.Visible : Visibility.Collapsed; RebuildSources(); };
        hostFilter.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; hostFilter.Clear(); } };
        side.Add(new ScrollViewer { Content = sources, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        idle.Tick += (_, _) => { idle.Stop(); if (Visibility != Visibility.Visible) _ = DisconnectEverything(); };
        return (add, exit);
    }
    void Fit()
    {
        sidebar.MaxWidth = Math.Clamp(ActualWidth > 0 ? ActualWidth - 570 : MaximumWidth, MinimumWidth, MaximumWidth);
        sidebar.Width = new GridLength(Math.Clamp(double.IsFinite(app.Opt.SidebarWidth) ? app.Opt.SidebarWidth : DefaultWidth, MinimumWidth, sidebar.MaxWidth));
    }
    internal void SaveWidth(double value)
    {
        app.Opt.SidebarWidth = Math.Clamp(value, MinimumWidth, MaximumWidth); Fit(); app.TrySave();
    }
    void LoadHosts()
    {
        hosts.Clear();
        if (!app.Isolated)
            foreach (var a in SshLogin.Aliases()) hosts[a] = new Source { Host = a, Type = "SSH", Root = "~/.codex/sessions", Enabled = false };
        foreach (var s in app.Opt.Sources.Where(s => s.Type == "SSH" && Remote.Valid(s))) hosts[s.ServerName] = s;
        foreach (var profile in app.Opt.Servers.Where(x => x?.Valid == true)) hosts[profile.Name] = profile.Connection();
    }
    void Edit(Source? original)
    {
        if (app.DemoMode) return;
        var previous = app.Opt.Servers.Find(p => string.Equals(p.Name, original?.ServerName, StringComparison.OrdinalIgnoreCase));
        var dialog = new ServerEditor(app, original, hosts.Keys, previous != null);
        if (dialog.ShowDialog() != true) return;
        if (previous != null) app.Opt.Servers.Remove(previous);
        if (!dialog.Remove && dialog.Result is { } profile) app.Opt.Servers.Add(profile);
        app.TrySave(); hostFilter.Clear(); LoadHosts(); sidebarKey = ""; RebuildSources(); Draw();
    }
    void RebuildSources()
    {
        if (disposed) return;
        var query = hostFilter.Text.Trim();
        var key = string.Join("|", servers.Values.Select(s => $"{s.Name}:{s == selected}:{s.Disconnected}:{s.Last?.Scheduler}:{s.Last?.Queue.Count(j => j.Current)}"))
            + "#" + string.Join("|", hosts.Keys) + "#" + query + "#" + string.Join("|", stopping);
        if (sidebarKey == key) return;
        sidebarKey = key;
        bool matches(string name) => name.Contains(query, StringComparison.OrdinalIgnoreCase);
        ((Grid)hostFilter.Parent).Visibility = hosts.Count >= 6 || query != "" ? Visibility.Visible : Visibility.Collapsed;
        serverCount.Text = servers.Count == 0 ? "" : servers.Count.ToString();
        serverCount.ToolTip = L("connections");
        disconnectAll.Visibility = servers.Count > 1 && !app.DemoMode ? Visibility.Visible : Visibility.Collapsed;
        sources.Children.Clear();
        // One surface owns the row highlight across the name, count and action.
        // Individual buttons only handle input, never replace the selected color.
        var bare = (ControlTemplate)Application.Current.FindResource("BareAction");
        Grid Row(bool current, int gap)
        {
            var grid = new Grid();
            var surface = sources.Add(Box(grid, current ? "#20392F" : "Transparent", 6).M(0, 0, 0, gap));
            if (!current)
            {
                surface.MouseEnter += (_, _) => surface.Background = C("#303337");
                surface.MouseLeave += (_, _) => surface.Background = Brushes.Transparent;
            }
            return grid;
        }
        var all = Row(selected == null, 6).Add(B(L("allJobs"), () => Select(null), "\uE8FD", active: selected == null));
        all.Template = bare;
        all.HorizontalContentAlignment = HorizontalAlignment.Left;
        void Line(string name, MachineWatch? server, Source? s)
        {
            bool isStopped = stopping.Contains(name);
            bool selectedLine = server != null && server == selected;
            var grid = Row(selectedLine, 4);
            grid.ColumnDefinitions.Add(new());
            if (!app.DemoMode) grid.ColumnDefinitions.Add(new() { Width = new GridLength(36) });
            var pick = grid.Add(B(name, () => { if (server != null) Select(server); else if (s != null) Add(s); }, active: selectedLine));
            pick.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            pick.Template = bare;
            pick.Padding = new(9, 10, app.DemoMode ? 8 : 3, 10);
            var line = new DockPanel();
            if (server != null)
            {
                var hue = server.Disconnected ? Pink : server.Last == null || server.Last.Scheduler != "已更新" ? Amber : Mint;
                line.Add(new Ellipse { Height = 8, Width = 8, Fill = C(hue) }.M(2, 0, 10));
                if (!server.Disconnected && server.Last is { Scheduler: "已更新" } sample)
                {
                    var count = line.Add(T(sample.Queue.Count(j => j.Current).ToString(), 13, Muted).M(5), Dock.Right);
                    count.ToolTip = L("currentJobs");
                }
            }
            else line.Add(Icon("\uE968", 15, Muted).M(0, 0, 8));
            line.Add(T(name, 14, selectedLine ? Mint : Paper, server != null));
            pick.Content = line; pick.IsEnabled = !isStopped;
            pick.ToolTip = isStopped ? L("disconnecting") : server == null ? L("connectHost", name) : server.Disconnected ? server.Message : server.Last == null ? L("connecting") : name;
            if (app.DemoMode) return;
            pick.PreviewMouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                if ((server?.Source ?? s) is not { } profile) return;
                Choices(pick, (L("storageSpace"), () => new StorageWindow(app, profile).ShowDialog()),
                    (L("connections"), () => app.ShowConnections(profile)));
            };
            Button more = grid.Add(server != null
                ? StopButton("", () => _ = CloseServer(server), L("disconnectHost", name))
                : B("", () => Edit(s), "\uE70F", L("configureHost", name)));
            Grid.SetColumn(more, 1);
            more.Template = bare;
            more.VerticalAlignment = VerticalAlignment.Stretch;
            more.HorizontalAlignment = HorizontalAlignment.Stretch;
            more.Padding = new(3);
            more.IsEnabled = !isStopped;
            if (server == null)
            {
                more.MouseEnter += (_, _) => more.Foreground = C(Mint);
                more.MouseLeave += (_, _) => more.Foreground = C(Muted);
            }
        }
        foreach (var item in servers.Values.Where(s => matches(s.Name))) Line(item.Name, item, null);
        var inactive = hosts.Values.Where(x => !servers.ContainsKey(x.ServerName) && matches(x.ServerName)).OrderBy(h => h.ServerName).ToList();
        if (inactive.Count > 0)
        {
            sources.Add(Box(null, BorderColor, 0).M(4, 8, 4, 13)).Height = 1;
            sources.Add(T(L("available"), 14, Muted).M(8, 2, 0, 8));
            foreach (var h in inactive) Line(h.ServerName, null, h);
        }
        if (query != "" && sources.Children.Count == 1) sources.Add(T(L("noServers"), 14, Muted).M(8, 8));
    }
    internal void WindowHidden(bool minimized)
    {
        if (!started || disposed) return;
        if (minimized) { foreach (var w in servers.Values) { w.SampleLogin = false; w.SampleNodes = false; w.SampleStorage = false; w.SelectedJob = ""; } }
        else if (IsVisible) SyncSampling();
    }
    void SyncSampling()
    {
        foreach (var watch in servers.Values)
        {
            var show = watch == selected && nodeView && IsVisible && app.WindowState != WindowState.Minimized;
            bool wantNodes = watch == selected && computeView && IsVisible && app.WindowState != WindowState.Minimized;
            bool wantStorage = watch == selected && storageView && IsVisible && app.WindowState != WindowState.Minimized;
            bool start = (show && !watch.SampleLogin) || (wantNodes && !watch.SampleNodes) || (wantStorage && !watch.SampleStorage);
            var inspect = watch == selected && !nodeView && !computeView && jobId != "" && leftAt == null &&
                app.WindowState != WindowState.Minimized && !watch.Disconnected && watch.Last is { Scheduler: "已更新" } latest &&
                latest.Queue.Any(j => j.Id == jobId && j.Current && j.State == "RUNNING") ? jobId : "";
            if (watch.SelectedJob != inspect) { watch.SelectedJob = inspect; start |= inspect != ""; }
            watch.SampleLogin = show; watch.SampleNodes = wantNodes; watch.SampleStorage = wantStorage;
            if (start) watch.Refresh();
        }
    }
    void Disconnect() { if (selected != null) _ = CloseServer(selected); }
    Task CloseServer(MachineWatch server) => CloseServer(server, true);
    async Task CloseServer(MachineWatch server, bool stopLogs)
    {
        if (!servers.Remove(server.Name)) return;
        stopping.Add(server.Name);
        journal.Gap(server.Scope);
        lastUpdate.Remove(server); server.Changed -= Changed;
        var stopped = server.StopAsync();
        if (stopLogs) foreach (var t in Application.Current.Windows.OfType<Terminal>().Where(t => t.Owner == app).ToArray()) t.DisconnectServer(server.Name);
        if (!disposed)
        {
            if (selected == server) Select(null);
            else { RebuildSources(); Draw(); }
        }
        try { await stopped; }
        finally { stopping.Remove(server.Name); RebuildSources(); }
    }
    internal async Task DisconnectEverything()
    {
        idle.Stop();
        await Task.WhenAll(servers.Values.ToArray().Select(CloseServer));
    }
    internal void OnLeave()
    {
        foreach (var watch in servers.Values) { watch.SampleLogin = false; watch.SampleNodes = false; watch.SampleStorage = false; watch.SelectedJob = ""; }
        leftAt = DateTimeOffset.UtcNow;
        ScheduleDisconnect();
    }
    internal void PreferencesChanged()
    {
        if (!app.DemoMode) { LoadHosts(); sidebarKey = ""; RebuildSources(); }
        journal.Prune(app.Opt.Days, DateTimeOffset.Now);
        if (!IsVisible) ScheduleDisconnect();
    }
    void ScheduleDisconnect()
    {
        idle.Stop();
        if (app.DemoMode || servers.Count == 0 || app.Opt.DisconnectAfter < 0 || leftAt == null) return;
        var remain = TimeSpan.FromSeconds(app.Opt.DisconnectAfter) - (DateTimeOffset.UtcNow - leftAt.Value);
        if (remain <= TimeSpan.Zero) { _ = DisconnectEverything(); return; }
        idle.Interval = remain; idle.Start();
    }
}
