using System.Windows.Shell;
using System.Diagnostics;
using Microsoft.Win32;
namespace CodexMonitor;

public sealed partial class Dashboard : FrameWindow
{
    public Options Opt;
    Options? beforeDemo;
    readonly bool check;
    internal bool Isolated => check;
    public bool DemoMode, History;
    public string Filter => search.Text.Trim();
    public long Revision => data.Length == 0 ? 0 : data.Max(j => j.Revision);
    public Engine Engine = new();
    public readonly Dictionary<string, Pane> Panes = new();
    public readonly Dictionary<string, FrameWindow> Detached = new();
    readonly DispatcherTimer pulse = new() { Interval = TimeSpan.FromSeconds(1) };
    int notificationPending;
    void StartEngine()
    {
        var source = Engine;
        source.Notify = () =>
        {
            if (Interlocked.Exchange(ref notificationPending, 1) != 0) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(async () =>
            {
                Interlocked.Exchange(ref notificationPending, 0);
                if (source == Engine) await Tick();
            }));
        };
        source.Start(Opt, dbPath);
    }
    readonly DispatcherTimer searchDelay = new() { Interval = TimeSpan.FromMilliseconds(280) };
    readonly TextBlock status = T("", 14, Mint), pageText = T("", 14, Muted);
    readonly Activity activity = new(DateTimeOffset.UtcNow);
    DateTimeOffset nextExpiry = DateTimeOffset.MaxValue;
    internal string[] VisibleKeys { get; private set; } = [];
    readonly TextBox search = Field("", 210), project = Field("", 125), session = Field("", 120), from = Field("", 105), until = Field("", 105);
    readonly StackPanel paging = H();
    readonly Button board, history, layout, gear, resources;
    readonly TextBlock placeholder = T(L("cmdSearch"), 14, Muted);
    readonly Grid workspace = new();
    ResourcesView? machines;
    PerformancePage? performance;
    readonly Button perfTab;
    readonly Grid searchField;
    bool PerfActive => performance?.Visibility == Visibility.Visible;
    bool Alternate => ResourcesActive || PerfActive;
    bool ResourcesActive => machines?.IsVisible == true;
    string savedQuery = "", machineQuery = "";
    bool changingSearch;
    readonly Border area = Box(null, Ink, 0);
    readonly WrapPanel filters = new() { Visibility = Visibility.Collapsed };
    readonly string[] groups = ["environment", "host", "project", "session", "timeline"];
    string environment = L("anyEnvironment"), phase = L("anyStatus"), maximized = "", signature = "";
    Job[] data = [], matches = [];
    int page; long seen = -1;
    int runningCount;
    DateTime rollover = DateTime.Today;
    Dictionary<string, Job> snapshots = new();
    bool closing, busy, ready, initialized;
    readonly string dbPath;
    readonly string scenario;
    readonly string testLayout = Path.Combine(Options.Home, "window-check.json");
    public Dashboard(string test = "", Options? options = null) : base("Codex Monitor", 1380, 900)
    {
        scenario = test; check = test != "";
        Opt = options ?? (check ? new Options() : Options.Load());
        ApplyTheme(Opt.ColorMode, Opt.Accent);
        SystemEvents.UserPreferenceChanged += WindowsThemeChanged;
        if (test == "restore")
        {
            var layoutTest = JsonSerializer.Deserialize<Options>(File.ReadAllText(testLayout))!;
            Opt.Windows = layoutTest.Windows; Opt.Fonts = layoutTest.Fonts;
        }
        dbPath = Path.Combine(Options.Home, check ? "acceptance.db" : "index.db");
        Directory.CreateDirectory(Options.Home);
        if (test == "stress")
        {
            Opt.RecentLimit = 0;
            Opt.Sources[0].Root = Verification.StressLogs;
            Opt.Sources[0].Id = "stress";
            dbPath = Path.Combine(Verification.StressFolder, "stress.db");
        }
        if (test == "budget")
        {
            Opt.Sources[0].Root = Verification.CostFolder;
            Opt.Sources[0].Id = "synthetic";
            dbPath = Path.Combine(Verification.CostFolder, "cost.db");
            Verification.PrepareBudget();
            ShowActivated = false; ShowInTaskbar = false;
        }
        MinWidth = 800; MinHeight = 520;
        Brand("Codex Monitor");
        gear = Right.Add(B(L("settings"), Settings, "\uE713", L("settingsHint")).M(0, 0, 8));
        Right.Add(Box(null, BorderColor, 0)).Width = 1;
        Right.Children[Right.Children.Count - 1].SetValue(HeightProperty, 20d);
        var field = searchField = Bar.Add(new Grid { MaxWidth = 458, VerticalAlignment = VerticalAlignment.Center }.M(16, 0, 16));
        WindowChrome.SetIsHitTestVisibleInChrome(field, true);
        field.Add(search); search.Width = double.NaN; search.Height = 36; search.Padding = new(34, 4, 64, 4); search.MaxLength = 300;
        System.Windows.Automation.AutomationProperties.SetName(search, L("search"));
        var glass = field.Add(Icon("\uE721", 15, Muted).M(12)); glass.HorizontalAlignment = HorizontalAlignment.Left; glass.IsHitTestVisible = false;
        field.Add(placeholder.M(36, 0, 50)); placeholder.IsHitTestVisible = false;
        var hint = field.Add(T("Ctrl F", 12, Muted, true).M(0, 0, 12)); hint.HorizontalAlignment = HorizontalAlignment.Right; hint.IsHitTestVisible = false;
        var clear = field.Add(B("", () => { search.Clear(); search.Focus(); }, "\uE711", L("clearSearch")).M(0, 0, 4));
        clear.Padding = new(5); clear.HorizontalAlignment = HorizontalAlignment.Right; clear.Visibility = Visibility.Collapsed;
        search.TextChanged += (_, _) =>
        {
            placeholder.Visibility = hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            clear.Visibility = search.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (changingSearch) return;
            if (ResourcesActive) { machines!.Filter(Filter); return; }
            Schedule();
        };
        var nav = Root.Add(new DockPanel { Height = 48 }.M(14, 0, 14, 6), Dock.Top);
        var tabs = nav.Add(H());
        board = tabs.Add(B(L("monitor"), () => Switch(false), "\uE7F4", active: true));
        history = tabs.Add(B(L("history"), () => Switch(true), "\uE81C").M(4));
        resources = tabs.Add(B(L("slurm"), OpenResources, "\uE9D9").M(4));
        perfTab = tabs.Add(B(L("performance"), OpenPerformance, "\uE9D2").M(4));
        tabs.Add(Box(null, BorderColor, 0).M(14, 0, 14)).Width = 1;
        tabs.Children[tabs.Children.Count - 1].SetValue(HeightProperty, 20d);
        layout = tabs.Add(B(L("view"), LayoutMenu));
        var viewText = H(); viewText.Add(new TextBlock { Text = L("view"), VerticalAlignment = VerticalAlignment.Center }); viewText.Add(Icon("\uE70D", 11).M(8)); layout.Content = viewText;
        importanceButton = tabs.Add(B("", ImportanceMenu).M(4));
        importanceButton.Padding = new(8, 4, 8, 4);
        UpdateImportanceButton();
        void FitTabs(double width)
        {
            foreach (var tab in new[] { board, history, resources, perfTab, layout })
                tab.Padding = new(width < 960 ? 6 : 11, 7, width < 960 ? 6 : 11, 7);
        }
        FitTabs(Width);
        SizeChanged += (_, e) =>
        {
            if ((e.PreviousSize.Width < 960) != (e.NewSize.Width < 960)) FitTabs(e.NewSize.Width);
            if ((e.PreviousSize.Width >= 1050) != (e.NewSize.Width >= 1050)) UpdateImportanceButton();
        };
        nav.Add(paging.M(0, 0, 8), Dock.Right);
        nav.Add(status.M(8, 0, 10)).HorizontalAlignment = HorizontalAlignment.Right;
        paging.Add(B("", () => { page--; Refresh(); }, "\uE76B", L("prevPage"))); paging.Add(pageText); paging.Add(B("", () => { page++; Refresh(); }, "\uE76C", L("nextPage")));
        Root.Add(filters.M(13, 4, 12, 10), Dock.Top);
        Root.Add(workspace.M(12, 0, 12, 12)); workspace.Add(area);
        searchDelay.Tick += async (_, _) => { searchDelay.Stop(); await Search(); };
        pulse.Tick += async (_, _) => await Tick();
        StateChanged += (_, _) =>
        {
            if (closing) return;
            bool minimized = WindowState == WindowState.Minimized;
            pulse.Interval = TimeSpan.FromSeconds(minimized && Detached.Count == 0 ? 15 : 1);
            if (PerfActive) performance!.WindowHidden(minimized);
            machines?.WindowHidden(minimized);
            if (!minimized && IsLoaded && !check) _ = Tick();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && MenuPopup.Dismiss(this)) { e.Handled = true; return; }
            if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control) { ShowPanelPicker(false); e.Handled = true; return; }
            if (e.Key == Key.W && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) { ShowPanelPicker(true, true); e.Handled = true; return; }
            if (e.Key == Key.T && Keyboard.Modifiers == ModifierKeys.Control) { Typography(null); e.Handled = true; return; }
            if (ResizeShortcut(e, null)) return;
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && !PerfActive)
            {

                Dispatcher.InvokeAsync(() => { search.Focus(); search.SelectAll(); }, DispatcherPriority.Input);
                e.Handled = true;
            }
            if (e.Key == Key.OemComma && Keyboard.Modifiers == ModifierKeys.Control) { Settings(); e.Handled = true; }
            if (PerfActive && e.Key == Key.F5) { performance!.RefreshSample(); e.Handled = true; return; }
            if (ResourcesActive && e.Key == Key.F5) { machines!.RefreshSelected(); e.Handled = true; return; }
            if (e.Key == Key.Escape)
            {
                if (PerfActive) { performance!.Back(); e.Handled = true; return; }
                if (ResourcesActive && machines!.BackFromJob()) { e.Handled = true; return; }
                ClearSelection(); maximized = ""; search.Clear(); if (!ResourcesActive) Refresh();
            }
        };
        Restore(Opt.Windows.GetValueOrDefault("@main"));
        if (check) { Width = 1360; Height = 960; }
        if (test == "budget") { Width = 1280; Height = 820; }
        SystemEvents.DisplaySettingsChanged += Display;
        Loaded += (_, _) =>
        {
            if (test is "ui" or "storage" or "remote-ui" or "update" or "locales" or "frames") { Refresh(); Verify(); return; }
            if (test is "demo" or "terminal") SetDemo(true);
            else { StartEngine(); Refresh(); if (!check && Opt.StartPage == "slurm") OpenResources(); else if (!check && Opt.StartPage == "performance") OpenPerformance(); }
            pulse.Start();
            if (check) Verify();
        };
        Closing += async (_, e) =>
        {
            if (ready) return;
            e.Cancel = true; if (closing) return; closing = true;
            if (ActiveFlyout != null) ActiveFlyout.IsOpen = false;
            StopQuery(); performance?.Dispose(); var disconnect = machines?.DisconnectEverything() ?? Task.CompletedTask; machines?.Dispose(); pulse.Stop(); searchDelay.Stop(); SystemEvents.DisplaySettingsChanged -= Display; SystemEvents.UserPreferenceChanged -= WindowsThemeChanged;
            if ((!check || scenario == "save") && !DemoMode)
            {
                Opt.Windows["@main"] = SaveRect();
                foreach (var (key, w) in Detached) Opt.Windows[key] = w.SaveRect(Panes[key].Mini);
                if (scenario == "save") Opt.Save(testLayout); else TrySave();
            }
            foreach (var w in Detached.Values.ToList()) w.Close();
            await Task.WhenAny(Task.WhenAll(Engine.Stop(), disconnect), Task.Delay(3500));
            ready = true; _ = Dispatcher.InvokeAsync(Close);
        };
    }
    void Display(object? s, EventArgs e) => Dispatcher.InvokeAsync(() => { Recover(); foreach (var w in Detached.Values) w.Recover(); });
    public bool TrySave()
    {
        if (!DemoMode && !check) try { Opt.Save(); } catch { status.Text = L("saveFailed"); return false; }
        return true;
    }
    public Health Connection(Job? j) => DemoMode ? new(true, L("synthetic")) : Engine.Health.GetValueOrDefault(j?.Source ?? Opt.Sources.FirstOrDefault(s => s.Enabled && s.Type == "Windows")?.Id ?? "local") ?? new(false, L("disabled"));
    string Target(Job j) => Opt.Corrections.GetValueOrDefault(j.Key, j.Route.Host == "WSL · 默认发行版" ? "WSL · " + Linux.Standard : j.Route.Host);
    string MonitorGroup(Job j) => Opt.Group switch
    {
        "project" => j.Project,
        "session" => j.Session,
        "timeline" => "全部环境",
        "host" => Target(j).Split(" · ").Last(),
        _ => Target(j)
    };
    string Group(Job j) => History ? "全部环境" : MonitorGroup(j);
    Button? exportButton;
    string dateError = "";
    bool filtering;
    void ExportReady(bool ready)
    {
        filtering = !ready;
        if (exportButton != null)
        {
            int count = HistoryRows.Length;
            if (exportButton.Content is StackPanel p && p.Children[^1] is TextBlock caption)
                caption.Text = L("export") + " · " + count;
            exportButton.IsEnabled = ready && History && dateError == "" && count > 0;
            exportButton.Opacity = exportButton.IsEnabled ? 1 : .48;
        }
    }
    void Schedule()
    {
        StopQuery(); searchDelay.Stop(); searchDelay.Start();
        dateError = ""; ExportReady(false);
        if (History) UpdateFooter();
    }
    async Task Tick()
    {
        if (busy || closing || WindowState == WindowState.Minimized && Detached.Count == 0) return;
        busy = true;
        try
        {
            if (DemoMode) return;
            if (!check && DateTime.Today != rollover)
            {
                rollover = DateTime.Today;
                await Engine.Trim(Opt.Days);
                snapshots = new(); seen = -1;
            }
            var state = Engine.State;
            long revision = Interlocked.Read(ref state.Revision);
            var now = DateTimeOffset.UtcNow;
            if (seen != revision || now >= nextExpiry)
            {
                var cache = snapshots;
                var jobs = await Task.Run(() => state.Snapshot(cache).Select(j => j.AsOf(now)).OrderBy(j => j.Start).ToArray());
                if (DemoMode || state != Engine.State) return;
                nextExpiry = jobs.Where(j => !j.Done && j.Updated + Activity.SignalLifetime > now)
                    .Select(j => j.Updated + Activity.SignalLifetime).DefaultIfEmpty(DateTimeOffset.MaxValue).Min();
                data = check && scenario is not ("stress" or "budget") ? jobs.Where(SafeTest).ToArray() : jobs;
                if (check && scenario is not ("stress" or "budget")) foreach (var j in data) { j.Dir = "Windows"; j.Session = "本机验收"; }
                seen = revision;
                if (!Alternate) _ = Search(true);
                else foreach (var key in Detached.Keys) Panes[key].Render(data.Where(j => MonitorGroup(j) == key).ToArray());
            }
            else if (!Alternate && !History && Opt.Group == "environment" && now >= activity.NextChange) Refresh();
            UpdateFooter();
            foreach (var p in Panes.Values.Where(p => p.IsVisible || Detached.ContainsKey(p.Key))) p.UpdateHealth();
        }
        finally { busy = false; }
    }
    static bool Contains(string s, string q) => s.Contains(q, StringComparison.OrdinalIgnoreCase);
    async Task SearchSnapshot(bool changed, CancellationToken ct)
    {
        string q = Filter, pr = project.Text, ss = session.Text;
        searchDelay.Stop();
        if (!changed) ExportReady(false);
        if (cachedWord != q) hits.Clear();
        cachedWord = q;
        static bool ReadDate(string input, DateTime fallback, out DateTime value)
        {
            if (string.IsNullOrWhiteSpace(input)) { value = fallback; return true; }
            return DateTime.TryParseExact(input.Trim(), ["yyyy-M-d", "yyyy/M/d", "yyyy.MM.dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
        }
        DateTime start = DateTime.MinValue, end = DateTime.MaxValue;
        dateError = "";
        if (History)
        {
            bool a = ReadDate(from.Text, DateTime.MinValue, out start), b = ReadDate(until.Text, DateTime.MaxValue, out end);
            bool reversed = a && b && start > end;
            from.Foreground = C(!a || reversed ? Amber : Paper);
            until.Foreground = C(!b || reversed ? Amber : Paper);
            if (!a || !b) dateError = L("dateInvalid");
            else if (reversed) dateError = L("dateOrder");
            if (dateError != "")
            {
                matches = []; ExportReady(true); Refresh(); return;
            }
            if (end.Date < DateTime.MaxValue.Date) end = end.Date.AddDays(1);
        }
        var scope = data.Where(j => (Priority == null || j.Importance == Priority) && (!History || ((Locale.Is(environment, "anyEnvironment") || Target(j) == environment) && (Locale.Is(phase, "anyStatus") || phase == j.Title)
            && Contains(j.Dir, pr) && Contains(j.Session, ss) && j.Start.LocalDateTime >= start && j.Start.LocalDateTime < end))).ToArray();
        if (q == "") { hits.Clear(); incompleteSearch = 0; matches = scope; ExportReady(true); Refresh(); return; }
        var result = new List<Job>();
        var nextHits = new Dictionary<string, SearchResult>();
        var update = Stopwatch.StartNew();
        int skipped = 0;
        foreach (var j in scope.Reverse())
        {
            ct.ThrowIfCancellationRequested();
            if (!hits.TryGetValue(j.Key, out var hit) || hit.Revision != j.Revision || hit.Incomplete)
                hit = await Locate(j, q, ct);
            ct.ThrowIfCancellationRequested();
            nextHits[j.Key] = hit;
            if (hit.Hit) result.Add(j);
            if (hit.Incomplete) skipped++;
            if (update.ElapsedMilliseconds >= 300)
            {
                if (!changed)
                {
                    hits = nextHits; matches = result.AsEnumerable().Reverse().ToArray(); Refresh();
                }
                update.Restart();
                await Dispatcher.Yield(DispatcherPriority.Background);
            }
        }
        ct.ThrowIfCancellationRequested();
        hits = nextHits; incompleteSearch = skipped;
        matches = result.AsEnumerable().Reverse().ToArray(); ExportReady(true); Refresh();
    }
    bool EngineIsRemote(Job j) => Opt.Sources.Any(s => s.Id == j.Source && s.Type == "SSH");
    public void Refresh()
    {
        if (closing) return;
        bool automatic = !DemoMode && !History && Opt.Group == "environment";
        var map = automatic ? activity.Panels(Opt, matches, Target, DateTimeOffset.UtcNow,
            key => Detached.ContainsKey(key) || Panes.GetValueOrDefault(key) is { Paused: true } or { Reading: true })
            : matches.GroupBy(Group).ToDictionary(g => g.Key, g => History ? g.Reverse().ToArray() : g.ToArray());
        if (map.Count == 0) map[History ? "全部环境" : "Windows"] = [];
        if (!History) { openKeys.Clear(); openKeys.UnionWith(map.Keys); }
        if (!initialized && !DemoMode && !History && data.Length > 0)
        {
            initialized = true;
            foreach (string k in Opt.Windows.Keys.Where(k => k != "@main" && map.ContainsKey(k)).ToArray())
            {
                if (!Panes.ContainsKey(k)) Panes[k] = new(this, k);
                Float(Panes[k], Opt.Windows[k]);
            }
        }
        var keys = map.Keys.ToList();
        if (automatic) keys = keys.OrderBy(k => Activity.External(k) ? 1 : 0).ThenBy(k => map[k].FirstOrDefault()?.Start).ToList();
        else if (!DemoMode) keys = keys.OrderByDescending(k => map[k].LastOrDefault()?.Updated).ToList();
        else keys = keys.OrderBy(k => k.StartsWith("Windows") ? 0 : k.StartsWith("WSL") ? 1 : k.Contains("gpu") ? 2 : 3).ToList();
        if (Opt.Locked.Count > 0 && !History)
        {
            keys = Opt.Locked.Where(map.ContainsKey).Concat(keys).Distinct().ToList();
        }
        keys.RemoveAll(Detached.ContainsKey);
        if (requestedPanel != "")
        {
            int selected = keys.IndexOf(requestedPanel); if (selected >= 0) page = selected / 4;
            requestedPanel = "";
        }
        if (!keys.Contains(maximized)) maximized = "";
        int pages = Math.Max(1, (keys.Count + 3) / 4); page = Math.Clamp(page, 0, pages - 1);
        paging.Visibility = pages > 1 ? Visibility.Visible : Visibility.Collapsed; pageText.Text = $"{page + 1} / {pages}";
        var visible = maximized != "" ? new[] { maximized } : keys.Skip(4 * page).Take(4).ToArray();
        VisibleKeys = visible;
        foreach (var key in visible.Concat(Detached.Keys))
        {
            if (!Panes.TryGetValue(key, out var pane)) Panes[key] = pane = new(this, key);
            var items = History && Detached.ContainsKey(key) ? data.Where(j => MonitorGroup(j) == key).ToArray() : map.GetValueOrDefault(key) ?? [];
            pane.Render(items);
        }
        if (History) ExportReady(!filtering);
        runningCount = map.Values.Sum(group => group.Count(j => j.Status == Phase.Running));
        string sig = string.Join('\n', visible) + "|" + History;
        if (sig != signature)
        {
            if (area.Child is Grid old) old.Children.Clear();
            signature = sig; area.Child = BuildGrid(visible);
        }
        UpdateFooter();
    }
    void UpdateFooter()
    {
        importanceButton.Visibility = Alternate || !Opt.ShowImportance ? Visibility.Collapsed : Visibility.Visible;
        if (Alternate)
        {
            paging.Visibility = Visibility.Collapsed;
            status.Text = DemoMode ? L("demo") : "";
            status.Foreground = C(Amber);
            return;
        }
        if (History && (dateError != "" || filtering))
        {
            status.Text = filtering ? L("filtering") : dateError;
            status.ToolTip = status.Text; status.Foreground = C(filtering ? Muted : Amber);
            return;
        }
        int good = Engine.Health.Values.Count(x => x.Ok);
        status.Text = History ? L("records", HistoryRows.Length) + (incompleteSearch > 0 ? " · " + L("skippedHits", incompleteSearch) : "") + (DemoMode ? " · " + L("demo") : "") : DemoMode ? L("demo") :
            good == 0 ? (Engine.Health.Values.Any(h => h.Message == L("checkPending")) ? L("connecting") : L("disconnected")) :
            good < Engine.Health.Count ? L("someOffline") : runningCount > 0 ? L("nRunning", runningCount) : L("monitoring");
        status.Foreground = C(DemoMode || good < Engine.Health.Count ? Amber : History ? Muted : good > 0 ? Mint : Muted);
        status.ToolTip = DemoMode ? L("demoOnly") : string.Join("\n", Engine.Health.Values.Select(h => h.Message));
    }
    Grid BuildGrid(string[] keys)
    {
        var grid = new Grid();
        if (keys.Length == 0)
        {
            grid.Add(B(L("dockPanels"), MergeAll, "\uE8A7")).HorizontalAlignment = HorizontalAlignment.Center; return grid;
        }
        double ratio = Opt.Ratios.GetValueOrDefault("x", 1), vertical = Opt.Ratios.GetValueOrDefault("y", 1);
        grid.ColumnDefinitions.Add(new() { Width = new(ratio, GridUnitType.Star), MinWidth = 300 });
        grid.RowDefinitions.Add(new() { Height = new(vertical, GridUnitType.Star), MinHeight = 140 });
        if (keys.Length > 1)
        {
            grid.ColumnDefinitions.Add(new() { Width = new(10) });
            grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star), MinWidth = 300 });
            var split = grid.Add(new GridSplitter { Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Stretch, ResizeDirection = GridResizeDirection.Columns, ResizeBehavior = GridResizeBehavior.PreviousAndNext });
            Grid.SetColumn(split, 1); Grid.SetRowSpan(split, 3);
            split.DragCompleted += (_, _) => Opt.Ratios["x"] = grid.ColumnDefinitions[0].ActualWidth / grid.ColumnDefinitions[2].ActualWidth;
        }
        if (keys.Length >= 3)
        {
            grid.RowDefinitions.Add(new() { Height = new(10) });
            grid.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star), MinHeight = 140 });
            var split = grid.Add(new GridSplitter { Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, ResizeDirection = GridResizeDirection.Rows, ResizeBehavior = GridResizeBehavior.PreviousAndNext });
            Grid.SetRow(split, 1); Grid.SetColumn(split, keys.Length == 3 ? 2 : 0); Grid.SetColumnSpan(split, keys.Length == 3 ? 1 : 3);
            split.DragCompleted += (_, _) => Opt.Ratios["y"] = grid.RowDefinitions[0].ActualHeight / grid.RowDefinitions[2].ActualHeight;
        }
        for (int i = 0; i < keys.Length; i++)
        {
            var pane = Panes[keys[i]];
            Grid.SetRow(pane, i < 2 ? 0 : 2); Grid.SetColumn(pane, i % 2 == 1 || i == 2 && keys.Length == 3 ? 2 : 0);
            Grid.SetRowSpan(pane, i == 0 && keys.Length == 3 ? 3 : 1);
            grid.Add(pane); if (!History) pane.Follow();
        }
        return grid;
    }
    public void Zoom(Pane p) { if (Detached.TryGetValue(p.Key, out var w)) w.Maximize(); else { maximized = maximized == p.Key ? "" : p.Key; Refresh(); } }
    public void Hide(Pane p)
    {
        Opt.Pinned.Remove(p.Key);
        activity.Dismiss(p.Key, DateTimeOffset.UtcNow);
        if (Detached.TryGetValue(p.Key, out var w)) w.Close();
        p.ResetPause();
        if (DemoMode) matches = matches.Where(j => Group(j) != p.Key).ToArray();
        TrySave(); Refresh();
    }
    public void Pin(string key)
    {
        if (!Opt.Pinned.Remove(key)) { Opt.Pinned.Add(key); activity.Restore(key); }
        TrySave(); Refresh();
    }
    internal void LayoutMenu()
    {
        if (MenuPopup.ToggleOff(layout)) return;
        var panel = new StackPanel { Width = 252 };
        var popup = Flyout(layout, panel);
        void Sep() => panel.Add(Box(null, BorderColor, 0).M(7, 6, 7, 6)).Height = 1;
        void Item(string name, string symbol, Action command, string key = "")
        {
            var b = panel.Add(B(name, () => { popup.IsOpen = false; Dispatcher.InvokeAsync(command); }));
            b.Height = 35; b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Padding = new(8, 0, 8, 0);
            var line = new DockPanel(); line.Add(Icon(symbol, 15, Muted).M(0, 0, 11)).Width = 17;
            line.Add(T(key, 12, Muted), Dock.Right);
            line.Add(T(name, 14)); b.Content = line;
        }
        Item(L("wsl"), "\uE756", () => ShowPanelPicker(true), "Ctrl ⇧ W");
        Item(L("serverList"), "\uE968", () => ShowPanelPicker(false), "Ctrl K");
        Item(L("terminalLive"), "\uE943", OpenTerminal);
        if (!DemoMode) Item(L("connections"), "\uE968", () => ShowConnections());
        if (!DemoMode) Item(L("findCodex"), "\uE721", FindCodex);
        Sep();
        foreach (var g in groups) Item(Locale.BuiltIn(g), Opt.Group == g ? "\uE73E" : "", () =>
        {
            MergeAll(); Opt.Group = g; Opt.Locked.Clear(); page = 0; Switch(false);
        });
        Sep();
        Item(Opt.Locked.Count > 0 ? L("unlock") : L("lock"), "\uE72E", () =>
        {
            Opt.Locked = Opt.Locked.Count > 0 ? [] : VisibleKeys.ToList(); Refresh();
        });
        if (Detached.Count > 0) Item(L("mergeAll"), "\uE8A7", MergeAll);
        if (!History && !DemoMode && Opt.Group == "environment" && openKeys.Any(k => Activity.External(k) && !Opt.Pinned.Contains(k)))
            Item(L("hideExternal"), "\uE74A", CloseExternal);
        if (!DemoMode) Item(L("restorePanels"), "\uE72C", () => { activity.Reset(); Refresh(); });
        Item(DemoMode ? L("leaveDemo") : L("demo"), "\uE768", () => SetDemo(!DemoMode));
        popup.IsOpen = true;
    }
    public void Detach(Pane p)
    {
        if (Detached.TryGetValue(p.Key, out var w)) { w.Close(); return; }
        Float(p, null); Refresh();
    }
    void Float(Pane p, Bounds? bounds)
    {
        HoverHint.Close();
        if (p.Parent is Grid g) g.Children.Remove(p);
        var w = new FrameWindow(Locale.Join(PanelName(p.Key), " · ", DemoMode ? L("demoData") : "Codex Monitor"), 760, 620, closeHint: L("dockWindow")); Detached[p.Key] = w;
        w.PreviewKeyDown += (_, e) => { if (e.Key == Key.T && Keyboard.Modifiers == ModifierKeys.Control) { Typography(p); e.Handled = true; } else ResizeShortcut(e, p); };
        w.Bar.Height = 43; WindowChrome.GetWindowChrome(w).CaptionHeight = 37;
        w.Brand(DemoMode ? L("demo") : "Codex Monitor");
        p.Mini = bounds?.Mini == true;
        var pin = w.Right.Add(B("", () => w.Topmost = !w.Topmost, "\uE718", L("alwaysOnTop")));
        pin.Click += (_, _) => Active(pin, w.Topmost);
        w.Right.Add(B("", () => { p.Mini = !p.Mini; w.Width = p.Mini ? 460 : 760; w.Height = p.Mini ? 310 : 620; w.Topmost = p.Mini; Active(pin, w.Topmost); Refresh(); }, "\uE740", L("compact")));
        w.Root.Add(p); w.Restore(bounds); Active(pin, w.Topmost);
        w.Closed += (_, _) =>
        {
            w.Root.Children.Remove(p); p.Mini = false; Detached.Remove(p.Key);
            if (!closing) { Opt.Windows.Remove(p.Key); signature = ""; Refresh(); }
        };
        w.Show(); p.Follow();
    }
    public void MergeAll() { foreach (var w in Detached.Values.ToList()) w.Close(); }
    internal void ResourceQuery(bool nodes, string value)
    {
        if (!ResourcesActive) return;
        changingSearch = true; search.Text = value; changingSearch = false;
        placeholder.Text = nodes ? L("nodeSearch") : L("jobSearch");
    }
    internal void OpenPerformance()
    {
        if (PerfActive) return;
        if (performance == null) { performance = new PerformancePage(this) { Visibility = Visibility.Collapsed }; workspace.Add(performance); }
        ClearSelection(); searchDelay.Stop(); StopQuery();
        if (machines?.Visibility == Visibility.Visible)
        {
            machineQuery = search.Text; machines.OnLeave(); machines.Visibility = Visibility.Collapsed;
            changingSearch = true; search.Text = savedQuery; changingSearch = false;
            placeholder.Text = L("cmdSearch");
        }
        area.Visibility = filters.Visibility = searchField.Visibility = Visibility.Collapsed;
        Active(board, false); Active(history, false); Active(resources, false); Active(perfTab, true);
        performance.Enter(); UpdateFooter();
    }
    void LeavePerformance()
    {
        if (!PerfActive) return;
        performance!.Leave(); searchField.Visibility = area.Visibility = Visibility.Visible; Active(perfTab, false);
    }
    internal void OpenResources()
    {
        if (ResourcesActive) return;
        LeavePerformance();
        if (machines == null) { machines = new ResourcesView(this); workspace.Add(machines); }
        ClearSelection(); searchDelay.Stop(); StopQuery();
        savedQuery = search.Text; changingSearch = true; search.Text = machineQuery; changingSearch = false;
        placeholder.Text = L("jobSearch");
        area.Visibility = Visibility.Collapsed; filters.Visibility = Visibility.Collapsed;
        machines.Visibility = Visibility.Visible;
        ResourceQuery(machines.Computing, machineQuery); machines.Filter(machineQuery); machines.Start();
        Active(board, false); Active(history, false); Active(resources, true); UpdateFooter();
    }
    internal void Switch(bool past)
    {
        LeavePerformance(); ClearSelection();
        if (machines?.Visibility == Visibility.Visible)
        {
            machineQuery = search.Text;
            machines.OnLeave();
            machines.Visibility = Visibility.Collapsed; area.Visibility = Visibility.Visible;
            changingSearch = true; search.Text = savedQuery; changingSearch = false;
            placeholder.Text = L("cmdSearch");
        }
        Active(resources, false);
        History = past; page = 0; maximized = ""; signature = "";
        Active(board, !past); Active(history, past);
        filters.Visibility = past ? Visibility.Visible : Visibility.Collapsed;
        if (past) HistoryFields();
        _ = Search();
    }
    void HistoryFields()
    {
        filters.Children.Clear();
        void AddField(string label, TextBox t) { if (t.Parent is StackPanel parent) parent.Children.Remove(t); var field = filters.Add(H().M(8, 0, 0, 4)); field.Add(T(label, 14, Muted).M(0, 0, 6)); field.Add(t); t.TextChanged -= Change; t.TextChanged += Change; }
        void Change(object? _, TextChangedEventArgs e) => Schedule();
        var targets = data.Select(Target).Distinct().Select(raw => (raw, display: Locale.RouteLabel(raw))).ToArray();
        filters.Add(Pick(Locale.RouteLabel(environment), new[] { L("anyEnvironment") }.Concat(targets.Select(t => t.display)), x =>
        {
            environment = targets.FirstOrDefault(t => ReferenceEquals(t.display, x)).raw ?? x;
            Schedule();
        }));
        filters.Add(Pick(phase, [L("anyStatus"), L("sent"), L("running"), L("completed"), L("failed"), L("unknown"), L("approval"), L("cancelled"), L("rejected")], x => { phase = x; Schedule(); }).M(6));
        AddField(L("project"), project); AddField(L("session"), session); AddField(L("from"), from); AddField(L("until"), until);
        from.ToolTip = until.ToolTip = L("dateFormat");
        filters.Add(B(L("reset"), () => { project.Clear(); session.Clear(); from.Clear(); until.Clear(); environment = L("anyEnvironment"); phase = L("anyStatus"); search.Clear(); HistoryFields(); SetImportance(null); }).M(8));
        Button export = null!; exportButton = export = filters.Add(B(L("export"), () => Choices(export, (L("jsonRedacted"), () => Export(true)), (L("textRedacted"), () => Export(false))), "\uE74E", active: true));
    }
    void Export(bool json)
    {
        if (!History || Alternate || exportButton?.IsEnabled != true || filtering || dateError != "") return;
        // Freeze the visible selection before the modal dialog pumps new log events.
        var rows = HistoryRows.Select(j => j.Snapshot()).ToArray();
        if (rows.Length == 0) return;
        var save = new SaveFileDialog { Filter = json ? "JSON|*.json" : L("textFile") + "|*.txt", FileName = "CodexMonitor-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") };
        if (save.ShowDialog(this) != true) return;
        while (!closing)
        {
            using var stop = new CancellationTokenSource();
            var dialog = new DialogWindow(L("export"), 420, 198) { Owner = this, MinHeight = 180, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            dialog.Brand(L("export"));
            var box = dialog.Root.Add(new StackPanel().M(22, 12));
            var number = box.Add(T("0 / " + rows.Length, 16, Paper, true));
            box.Add(B(L("cancel"), dialog.Close).M(0, 17)).HorizontalAlignment = HorizontalAlignment.Right;
            int? missing = null;
            bool failed = false;
            dialog.Closing += (_, _) => stop.Cancel();
            dialog.Loaded += async (_, _) =>
            {
                try { missing = await ExportTo(save.FileName, json, rows, stop.Token, n => number.Text = n + " / " + rows.Length); }
                catch (OperationCanceledException) { }
                catch { failed = true; }
                if (dialog.IsVisible) dialog.Close();
            };
            dialog.ShowDialog();
            if (missing != null) Prompt(this, L("exported", rows.Length, missing), confirm: false);
            if (!failed || !Prompt(this, L("writeFailed") + "\n" + L("retryExport"))) break;
        }
    }
    internal async Task<int> ExportTo(string file, bool json, Job[] rows, CancellationToken cancel = default, Action<int>? progress = null)
    {
        var tmp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, ".cm-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            int missing = await WriteExport(tmp, json, rows, cancel, progress);
            cancel.ThrowIfCancellationRequested();
            if (new FileInfo(tmp).Length <= 3) throw new InvalidDataException();
            if (json)
            {
                using var input = File.OpenRead(tmp);
                input.Position = 3; // UTF-8 BOM
                int count = 0;
                await foreach (var _ in JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(input, cancellationToken: cancel)) count++;
                if (count != rows.Length) throw new InvalidDataException();
            }
            cancel.ThrowIfCancellationRequested();
            File.Move(tmp, file, true);
            return missing;
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
    async Task<int> WriteExport(string file, bool json, Job[] rows, CancellationToken cancel, Action<int>? progress)
    {
        int missing = 0;
        using var writer = new StreamWriter(file, false, new UTF8Encoding(true));
        if (json) await writer.WriteLineAsync("[");
        for (int i = 0; i < rows.Length; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var j = rows[i]; var payload = await Engine.Load(j, cancel); if (payload.Incomplete) missing++;
            var row = new
            {
                time = j.Start,
                origin = Privacy.Clean(Locale.RouteLabel(j.Route.Chain)),
                target = Privacy.Clean(PanelName(Target(j))),
                directory = Privacy.Clean(j.Dir),
                session = Privacy.Clean(j.Session),
                state = j.Title,
                code = j.Exit,
                duration = j.Duration,
                command = Locale.DisplayLog(Privacy.Clean(payload.Command)),
                output = Locale.DisplayLog(Privacy.Clean(payload.Text)),
                truncated = j.Truncated || payload.Incomplete,
                demo = DemoMode
            };
            progress?.Invoke(i + 1);
            await writer.WriteLineAsync(json ? JsonSerializer.Serialize(row) + (i == rows.Length - 1 ? "" : ",") : $"{row.time:u} {row.origin} → {row.target}  {row.state}  {L("exitCode")} {row.code}   {row.duration}\n{row.directory}   {row.session}\n{row.command}\n{row.output}\n{(row.truncated ? L("incomplete") : "")}");
        }
        if (json) await writer.WriteLineAsync("]");
        return missing;
    }

    public void Settings() => new Preferences(this).ShowDialog();
    internal async void FindCodex()
    {
        if (DemoMode) return;
        var local = Opt.Sources.FirstOrDefault(s => s.Type == "Windows" && s.Host == "");
        var picker = new CodexFinder(this, local?.Root ?? Probe.LocalRoot);
        if (picker.ShowDialog() != true || closing) return;
        var existing = Opt.Sources.FirstOrDefault(s => s.Type == "Windows" && string.Equals(CodexDiscovery.Normalize(s.Root), picker.Chosen, StringComparison.OrdinalIgnoreCase));
        if (existing != null) existing.Enabled = true;
        else
        {
            var source = new Source { Root = picker.Chosen };
            if (local != null) Opt.Sources[Opt.Sources.IndexOf(local)] = source;
            else Opt.Sources.Add(source);
        }
        TrySave(); search.Clear();
        try { await Restart(false); } catch { status.Text = L("checkSource"); }
    }
    public void ExitDemo() => SetDemo(false);
    internal string PanelName(string key) => key switch
    {
        "全部环境" or "未记录项目" or "默认发行版" or "WSL · 默认发行版" => Locale.BuiltIn(key),
        _ => key
    };
    internal void ChangeLanguage(string language)
    {
        Opt.Language = Locale.Normalize(language);
        if (Opt.Language == Locale.Code) return;
        Locale.Use(Opt.Language);
        if (DemoMode && beforeDemo != null)
        {
            beforeDemo.Language = Opt.Language;
            if (!check) try { beforeDemo.Save(); } catch { status.Text = L("saveFailed"); }
        }
        HoverHint.Close();
        if (ActiveFlyout != null) ActiveFlyout.IsOpen = false;
        environment = Locale.Resolve(environment);
        phase = Locale.Resolve(phase);
        dateError = Locale.Resolve(dateError);
        if (History) HistoryFields();
        foreach (var window in Application.Current.Windows.OfType<Window>().ToArray())
        {
            if (window is not Preferences) Locale.Translate(window);
            if (window is Detail detail && detail.Owner == this) detail.Reflow();
        }
        foreach (var pane in Panes.Values)
        {
            if (!pane.IsVisible) Locale.Translate(pane);
            pane.UpdateAppearance();
        }
        machines?.LanguageChanged();
        performance?.LanguageChanged();
        UpdateFooter();
    }
    public void ApplyDisplay()
    {
        machines?.PreferencesChanged();
        foreach (var pane in Panes.Values) pane.UpdateAppearance();
        foreach (var detail in details.Values) detail.Reflow();
        foreach (var key in Detached.Keys.Where(k => !Activity.Enabled(Opt, k)).ToArray()) Detached[key].Close();
        Refresh();
    }
    internal void SetDemo(bool on)
    {
        LeavePerformance(); if (performance != null) { performance.Dispose(); workspace.Children.Remove(performance); performance = null; }
        if (machines != null) { machines.Dispose(); workspace.Children.Remove(machines); machines = null; area.Visibility = Visibility.Visible; }
        placeholder.Text = L("cmdSearch");
        MergeAll(); Panes.Clear(); area.Child = null; signature = ""; initialized = false;
        if (on) { TrySave(); beforeDemo = Opt; Opt = new() { Language = Opt.Language, ColorMode = Opt.ColorMode, Accent = Opt.Accent, ShowImportance = Opt.ShowImportance, ShowExplanations = Opt.ShowExplanations, GuideMode = Opt.GuideMode }; DemoMode = true; data = Demo.Replay(); }
        else { DemoMode = false; Opt = beforeDemo ?? (check ? new Options { Language = Locale.Code } : Options.Load()); beforeDemo = null; ChangeLanguage(Opt.Language); seen = -1; data = []; }
        Priority = null; UpdateImportanceButton();
        ApplyTheme(Opt.ColorMode, Opt.Accent); project.Clear(); session.Clear(); from.Clear(); until.Clear(); environment = L("anyEnvironment"); phase = L("anyStatus"); search.Clear(); Switch(false);
    }
    public async Task Restart(bool clean)
    {
        MergeAll(); await Engine.Stop();
        if (clean) { using var db = new IndexDb(dbPath); db.Purge(0); }
        Engine = new(); seen = -1; snapshots = new(); Panes.Clear(); area.Child = null; signature = ""; data = matches = []; page = 0; StopQuery();
        StartEngine(); Switch(false);
    }
    static bool SafeTest(Job j) => (j.Command.StartsWith("Write-Output \"MONITOR_CHECK_A 中文正常\"") || j.Command.StartsWith("Write-Output \"MONITOR_CHECK_B\"") || j.Command.StartsWith("Write-Output \"MONITOR_CHECK_FLOW\"")) && j.Command.Length < 370;
    async void Verify()
    {
        try
        {
            await Verification.Run(this, scenario);
        }
        catch (Exception ex) { Environment.ExitCode = 1; File.WriteAllText("check-error.txt", ex.GetType().Name + " " + (ex.GetType() == typeof(Exception) ? ex.Message : "") + " " + new System.Diagnostics.StackTrace(ex, false)); }
        Close();
    }
}
