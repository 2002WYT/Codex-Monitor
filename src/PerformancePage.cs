using static CodexMonitor.ResourceText;
namespace CodexMonitor;

internal sealed class PerformancePage : DockPanel, IDisposable
{
    readonly Dashboard app;
    readonly DockPanel tools = new();
    readonly List<Button> sections = [];
    readonly Button pause;
    readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    readonly UniformGrid charts = new() { Columns = 2 };
    readonly StackPanel details = new();
    readonly TextBlock stamp = T("", 14, Muted);
    readonly List<MachineSample> series = [];
    readonly List<(string category, int index, PerformanceChart chart)> panels = [];
    readonly TextBlock message = T(L("samplingNow"), 16, Muted);
    readonly DockPanel page = new();
    MachineWatch? watch;
    bool paused;
    readonly HashSet<DateTimeOffset> interruptions = [];
    bool newSegment;
    string? selectedNetwork;
    NetworkRate? Selected(DesktopStats info) => selectedNetwork == null ? info.MainNetwork : info.Networks.FirstOrDefault(x => x.Key == selectedNetwork);
    void SetAdapter(string? key)
    {
        selectedNetwork = app.Opt.NetworkKey = key; app.TrySave(); Paint();
    }
    internal static SeriesPoint[] NetworkPoints(IEnumerable<MachineSample> input, string? key)
    {
        string? previous = null;
        return input.Select(s =>
        {
            var item = key == null ? s.Desktop?.MainNetwork : s.Desktop?.Networks.FirstOrDefault(x => x.Key == key);
            bool switched = previous != null && item != null && previous != item.Key;
            if (item != null) previous = item.Key;
            return new SeriesPoint(s.At, item?.Incoming, item?.Outgoing, switched ? item?.Name : null);
        }).ToArray();
    }
    void NetworkMenu(Button button)
    {
        if (series.LastOrDefault()?.Desktop is not { } info) return;
        List<(string, Action)> list = [(L("autoSelect"), () => SetAdapter(null))];
        foreach (var item in info.Networks.OrderByDescending(n => n.Physical))
        {
            list.Add((item.Name + (item.Physical ? "" : " · " + L("virtual")), () => SetAdapter(item.Key)));
        }
        Choices(button, list.ToArray());
    }

    string section = "总览", layout = "";
    public int Count => series.Count;
    public bool ActiveProbe => watch != null;
    public PerformancePage(Dashboard owner)
    {
        app = owner; selectedNetwork = owner.Opt.NetworkKey;
        LastChildFill = true;
        this.Add(Box(tools, Design.Panel, 8, 8, BorderColor).M(0, 0, 0, 7), Dock.Top);
        var group = tools.Add(H());
        foreach (var label in new[] { "总览", "CPU", "内存", "磁盘", "网络", "GPU" })
        {
            var b = group.Add(B(Locale.BuiltIn(label), () => Go(label), active: label == section).M(0, 0, 3));
            b.Tag = label; sections.Add(b);
        }
        pause = tools.Add(B(L("pauseSampling"), Toggle, "\uE769", L("pauseSampling")).M(8), Dock.Right);
        var rates = new[] { 1, 2, 5 };
        var cadence = tools.Add(Pick(L("seconds", app.Opt.SampleSeconds), rates.Select(n => L("seconds", n)), x => Speed(int.Parse(x[..1]))), Dock.Right);
        cadence.MinWidth = 82; cadence.Width = 90; cadence.ToolTip = L("interval");
        System.Windows.Automation.AutomationProperties.SetName(cadence, L("interval"));
        tools.Add(stamp.M(8, 0, 12)).TextAlignment = TextAlignment.Right;
        var parent = this.Add(new Grid());
        parent.Add(scroll); parent.Add(message);
        message.HorizontalAlignment = HorizontalAlignment.Center;
        var body = new StackPanel();
        body.Add(charts.M(-4, 0, -4, 0)); body.Add(details);
        scroll.Content = body;
        scroll.SizeChanged += (_, _) => Fit();
    }
    public void Enter()
    {
        Visibility = Visibility.Visible;
        if (!paused) Start();
        Paint();
    }
    public void Leave() { Stop(); Visibility = Visibility.Collapsed; details.Children.Clear(); }
    internal void WindowHidden(bool minimized)
    {
        if (minimized) Stop();
        else if (!paused) Start();
    }
    void Start()
    {
        if (watch != null) return;
        if (app.DemoMode)
        {
            series.Clear();
            for (int i = 0; i < 60; i++) series.Add(Synthetic(i, app.Opt.SampleSeconds));
            Paint(); return;
        }
        newSegment = series.Count > 0;
        watch = new MachineWatch(null) { Period = app.Opt.SampleSeconds };
        watch.Changed += Update;
        watch.Begin();
    }
    void Stop()
    {
        if (watch == null) return;
        watch.Changed -= Update; watch.Dispose(); watch = null;
    }
    void Speed(int seconds)
    {
        app.Opt.SampleSeconds = seconds;
        app.TrySave();
        if (watch != null) { watch.Period = seconds; watch.Refresh(); }
        if (app.DemoMode && !paused) Start();
        Paint();
    }
    void Toggle()
    {
        paused = !paused;
        if (paused) Stop(); else Start();
        var line = H(); line.Add(Icon(paused ? "\uE768" : "\uE769", 15));
        line.Add(new TextBlock { Text = paused ? L("continueSampling") : L("pauseSampling"), VerticalAlignment = VerticalAlignment.Center }.M(7));
        pause.Content = line; pause.ToolTip = null;
        System.Windows.Automation.AutomationProperties.SetName(pause, paused ? L("continueSampling") : L("pauseSampling"));
        Active(pause, paused);
        Paint();
    }
    void Update(MachineWatch sender)
    {
        if (sender != watch) return;
        if (!sender.Disconnected && sender.Last?.Desktop != null)
        {
            if (newSegment) { interruptions.Add(sender.Last.At); newSegment = false; }
            series.Add(sender.Last);
            if (series.Count > 60) { interruptions.Remove(series[0].At); series.RemoveAt(0); }
        }
        Paint();
    }
    public void Go(string tab)
    {
        section = tab;
        foreach (var b in sections) Active(b, (string)b.Tag == section);
        scroll.ScrollToTop(); Paint();
    }
    public bool Back()
    {
        if (section == "总览") return false;
        Go("总览"); return true;
    }
    public void RefreshSample() => watch?.Refresh();
    void Fit()
    {
        double height = scroll.ActualHeight;
        if (height <= 0) return;
        int rows = Math.Max(1, (panels.Count + charts.Columns - 1) / charts.Columns);
        var target = section == "总览" ? Math.Clamp(height / rows - 8, 175, 330) : Math.Clamp(height * .42 / rows, 200, 340);
        foreach (var panel in panels) panel.chart.Height = Math.Floor(target);
    }
    void Build(MachineSample last)
    {
        string signature = Locale.Code + "|" + section + "|" + string.Join('|', last.Devices.Select(d => d.Name));
        if (layout == signature) return;
        layout = signature;
        panels.Clear(); charts.Children.Clear();
        charts.Columns = section == "总览" || section == "GPU" && last.Devices.Length > 1 ? 2 : 1;
        void AddChart(string category, string label, string hue, string icon, int i = -1, string first = "", string second = "", string other = Blue)
        {
            if (section != "总览" && section != category) return;
            var panel = new PerformanceChart(i < 0 ? Locale.BuiltIn(label) : label, hue, icon, first, second, other, section == "总览" ? () => Go(category) : null, section == "网络" ? NetworkMenu : null);
            panel.Interruptions = interruptions;
            panels.Add((category, i, panel)); charts.Add(panel.M(4, 4, 4, 4));
        }
        AddChart("CPU", "CPU", Mint, "\uE9D9");
        AddChart("内存", "内存", Blue, "\uE950");
        AddChart("磁盘", "磁盘", Amber, "\uEDA2", first: L("readShort"), second: L("writeShort"), other: Pink);
        AddChart("网络", "网络", "#4ACECB", "\uE968", first: "↓", second: "↑", other: "#BAA5FF");
        for (int i = 0; i < last.Devices.Length; i++) AddChart("GPU", "GPU " + i, i % 2 == 0 ? "#BAA5FF" : "#4ACECB", "\uE7F4", i);
        Fit();
    }
    internal void LanguageChanged()
    {
        layout = "";
        if (IsVisible) Paint();
    }
    void Paint()
    {
        var last = series.LastOrDefault();
        var info = last?.Desktop;
        bool offline = watch?.Disconnected == true;
        if (last == null || info == null)
        {
            message.Visibility = Visibility.Visible; message.Text = offline ? watch!.Message : L("samplingNow");
            return;
        }
        Build(last);
        message.Visibility = panels.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        message.Text = L("noGpuMetrics");
        stamp.Visibility = ActualWidth > 870 || paused || offline ? Visibility.Visible : Visibility.Collapsed;
        stamp.Text = offline ? L("interrupted") : paused ? L("paused") : L("uptime", info.Uptime.Days, info.Uptime);
        stamp.ToolTip = offline ? watch!.Message : last.At.LocalDateTime.ToString("HH:mm:ss");
        stamp.Foreground = C(offline || paused ? Amber : Muted);
        int period = app.Opt.SampleSeconds;
        SeriesPoint[] Single(Func<MachineSample, double?> get) => series.Select(s => new SeriesPoint(s.At, get(s))).ToArray();
        foreach (var (category, i, panel) in panels)
            switch (category)
            {
                case "CPU": panel.Set(info.Processor, Single(s => s.Cpu), period); break;
                case "内存": panel.Set(Memory(last.Used) + " / " + Memory(last.Total), Single(s => s.Total > 0 ? 100d * s.Used / s.Total : null), period); break;
                case "磁盘": panel.Set(L("volumes", info.Volumes.Length), series.Select(s => new SeriesPoint(s.At, s.Desktop?.Read, s.Desktop?.Write)).ToArray(), period); break;
                case "网络":
                    var current = Selected(info);
                    var label = current == null ? (selectedNetwork == null ? L("disconnected") : L("adapterOff")) :
                        L(selectedNetwork == null ? "autoAdapter" : "manualAdapter", current.Name);
                    panel.Set(label, NetworkPoints(series, selectedNetwork), period);
                    break;
                case "GPU":
                    var device = last.Devices[i];
                    panel.Set(device.Name, Single(s => s.Devices.ElementAtOrDefault(i)?.Busy), period); break;
            }
        details.Children.Clear();
        if (section == "总览") return;
        var block = new StackPanel();
        if (section == "GPU" && last.Devices.Length == 0) return;
        details.Add(Box(block, Design.Panel, 8, 18, BorderColor).M(0, 6, 0, 0));
        void Row(params string[] fields)
        {
            var list = block.Add(new UniformGrid { Columns = fields.Length, MinHeight = 38 });
            for (int i = 0; i < fields.Length; i++)
            {
                var cell = list.Add(T(fields[i], 14, i == 0 ? Paper : Muted, i == 0).M(0, 0, 9, 0)); cell.ToolTip = fields[i];
            }
        }
        void Stat(string key, string value)
        {
            var line = block.Add(new DockPanel { MinHeight = 36 });
            line.Add(T(key, 15, Muted)).Width = 160;
            line.Add(T(value, 15, Paper, true)).ToolTip = value;
        }
        switch (section)
        {
            case "CPU":
                block.Add(T(L("threads", last.Cores), 16, Paper, true));
                if (info.Cores.Length == 0) { Stat("CPU", info.Processor); break; }
                var cores = block.Add(new UniformGrid { Columns = ActualWidth > 1140 ? 8 : 4 }.M(-5, 8, -5));
                for (int i = 0; i < info.Cores.Length; i++)
                {
                    var index = i;
                    var card = new StackPanel();
                    cores.Add(Box(card, Ink, 5, 10).M(5, 5, 5, 5));
                    var label = card.Add(new DockPanel());
                    label.Add(T("CPU " + i, 13, Muted));
                    label.Add(T(info.Cores[i].ToString("0") + "%", 14, Paper, true)).TextAlignment = TextAlignment.Right;
                    var trend = card.Add(new Trend(Mint).M(0, 7));
                    trend.Height = 34;
                    trend.Plot(series.Select(s => s.Desktop is { } desktop && desktop.Cores.Length > index ? (double?)desktop.Cores[index] : null));
                }
                break;
            case "内存":
                Stat(L("physical"), Memory(last.Total)); Stat(L("inUse"), Memory(last.Used)); Stat(L("availableRam"), Memory(last.Total - last.Used));
                Stat(L("committed"), Memory(info.Commit) + " / " + Memory(info.CommitLimit));
                Stat(L("cache"), Memory(info.Cache));
                break;
            case "磁盘":
                if (info.DiskActive != null) Stat(L("activeTime"), Percent(info.DiskActive));
                Row(L("volume"), L("usedTotal"), L("availableRam"), L("read"), L("write"));
                foreach (var v in info.Volumes) Row(v.Name, Memory(v.Total - v.Available) + " / " + Memory(v.Total), Memory(v.Available), DesktopStats.Speed(v.Read), DesktopStats.Speed(v.Write));
                break;
            case "网络":
                Row(L("adapter"), L("receive"), L("send"), L("linkSpeed"));
                foreach (var n in info.Networks.Where(n => n.Physical || n.Key == selectedNetwork)) Row(n.Name, DesktopStats.Speed(n.Incoming), DesktopStats.Speed(n.Outgoing), n.Link > 0 ? (n.Link / 1e6).ToString("0.#", Locale.Culture) + " Mbps" : "—");
                if (Selected(info) == null)
                {
                    block.Add(T(L("noNetwork"), 14, Muted));
                    if (selectedNetwork != null) block.Add(B(L("autoSelect"), () => SetAdapter(null))).HorizontalAlignment = HorizontalAlignment.Left;
                }
                break;
            case "GPU":
                for (int i = 0; i < last.Devices.Length; i++)
                {
                    var d = last.Devices[i];
                    block.Add(T("GPU " + i + "   " + d.Name, 16, Paper, true).M(0, i == 0 ? 0 : 16));
                    if (d.Total != null || d.Used != null) Stat(L("gpuRam"), Memory(d.Used) + " / " + Memory(d.Total));
                    if (d.Shared != null) Stat(L("shared"), Memory(d.Shared));
                    if (d.Temperature != null) Stat(L("temperature"), d.Temperature.Value.ToString("0.#", Locale.Culture) + " °C");
                }
                break;
        }
    }
    public void Dispose() => Stop();
    static MachineSample Synthetic(int i, int seconds)
    {
        const long gb = 1L << 30;
        var baseData = MachineWatch.Example(i);
        double wave(double n) => Math.Abs(Math.Sin(i * .131 + n) * Math.Cos(.23 * i + n));
        double spike(double n) => Math.Pow(wave(n), 4);
        var info = new DesktopStats(L("sampleCpu"), Enumerable.Range(0, 32).Select(n => wave(n * .29) * 86).ToArray(),
            61 * gb, 128 * gb, 16 * gb, gb * (.008 + spike(.5)), gb * (.005 + spike(1.1)) * .24, null, [new("C:", 512 * gb, 288 * gb, null, null)],
            [new(L("ethernet"), gb * .06 * spike(1.8), gb * .025 * spike(.9), 1000000000)], TimeSpan.FromHours(37.8));
        return baseData with
        {
            At = DateTimeOffset.Now.AddSeconds((i - 59) * seconds),
            Cores = 32,
            Desktop = info,
            Devices = [new("NVIDIA RTX A5000", 72 - 22 * wave(1), 14 * gb, 24 * gb, 56), new("AMD Radeon Graphics", 12 + 20 * wave(3), 114L << 20, 2 * gb, null)]
        };
    }
}
