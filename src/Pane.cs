using System.Collections.ObjectModel;
namespace CodexMonitor;
public record Row(Job Job, Pane Owner, string Filter, bool Mini, bool Latest, bool ShowHost, bool HostColumn)
{
    public int Size => Owner.Size;
}
public sealed partial class JobRow : Border
{
    TextBlock? elapsed;
    bool narrow;
    public void Reflow() { if (DataContext is Row r) Draw(r); }
    public void Clock()
    {
        if (elapsed != null && DataContext is Row r && !r.Job.Done) elapsed.Text = r.Job.Duration;
    }
    public JobRow()
    {
        BorderThickness = new(0, 0, 0, 1); BorderBrush = C("#233044");
        DataContextChanged += (_, e) => { if (e.NewValue is Row r) Draw(r); };
        SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged || e.NewSize.Width <= 0) return;
            bool compact = e.NewSize.Width < 530;
            if (narrow == compact) return;
            narrow = compact;
            if (DataContext is Row row) Draw(row);
        };
    }
    static string Lines(string s, int n)
    {
        s = s.Trim('\n'); int i = -1;
        for (int k = 0; k < n; k++) { i = s.IndexOf('\n', i + 1); if (i < 0) return s; }
        return s[..i] + "  …";
    }
    void Draw(Row r)
    {
        var j = r.Job;
        int version = ++ticket;
        bool open = r.Owner.Expanded(j.Key), quiet = Quiet(r);
        bool terse = quiet || r.Mini || open || r.Owner.SuppressPreview(j.Key);
        var main = r.Owner.Main;
        var hue = Hue(j.Status);
        Padding = r.Mini ? new(6, 5, 12, 5) : new(9, 8, 18, 8);
        int height = Math.Max(28, r.Size + 9);
        BorderBrush = C("#292C30");
        var stack = new StackPanel();
        Child = stack;
        var line = stack.Add(new DockPanel());
        var state = line.Add(H(), Dock.Right);
        state.VerticalAlignment = VerticalAlignment.Top;
        state.Height = height; state.Width = narrow ? 65 : 72;
        state.Add(Icon(Glyph(j.Status), 14, hue));
        var label = j.Status == Phase.Unknown && j.Preview != "" && !j.Unconfirmed ? "已返回" : j.Title;
        if (!quiet) state.Add(T(label, 13, hue).M(5));
        if (quiet && narrow) state.Width = 24;
        state.ToolTip = j.Unconfirmed ? "来源未给出最终状态" : j.Title + "   " + j.Duration;
        if (!narrow)
        {
            var time = T(j.Start.LocalDateTime.ToString(j.Start.LocalDateTime.Date == DateTime.Today ? "HH:mm:ss" : "MM-dd HH:mm"), 13, Muted, false, true);
            line.Add(new Border { Child = time, Height = height, VerticalAlignment = VerticalAlignment.Top }.M(0, 0, 16), Dock.Right);
            time.ToolTip = j.Start.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss");
        }
        elapsed = null;
        if (!j.Done && !r.Mini && !narrow)
        {
            elapsed = T(j.Duration, 13, Muted, false, true);
            line.Add(new Border { Child = elapsed, Height = height, VerticalAlignment = VerticalAlignment.Top }.M(8, 0, 12), Dock.Right);
        }
        Arrow = line.Add(B("", () => r.Owner.Toggle(j), open ? "\uE70D" : "\uE76C", open ? "收起命令" : "展开命令").M(0, 0, 4));
        Arrow.Height = height; Arrow.Width = 30; Arrow.Padding = new(0); Arrow.VerticalAlignment = VerticalAlignment.Top;
        Arrow.Foreground = C(open ? Mint : "#95A3AD");
        System.Windows.Automation.AutomationProperties.SetAutomationId(Arrow, "row-toggle");
        string shown = j.Route.Host != j.Origin && j.Route.Inner != "" ? j.Route.Inner : j.Command;
        int inset = 34;
        if (r.HostColumn)
        {
            var host = T(r.ShowHost ? j.Route.Host : "", 13, Blue, true);
            inset += narrow ? 85 : 148;
            host.ToolTip = j.Route.Host;
            line.Add(new Border { Child = host, Height = height, Width = narrow ? 75 : 138, VerticalAlignment = VerticalAlignment.Top }.M(0, 0, 10));
        }
        var code = CommandText = Highlight(Lines(shown, terse ? 1 : 2), r.Filter, r.Size, Paper);
        code.FontFamily = main.CodeFace;
        code.TextWrapping = terse ? TextWrapping.NoWrap : TextWrapping.Wrap;
        code.LineHeight = r.Size + 7; code.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        code.MaxHeight = code.LineHeight * (terse ? 1 : 2) + 2;
        CommandButton = line.Add(Body(r, code, "命令正文").M(0, 0, 10));
        CommandButton.MinHeight = height;
        System.Windows.Automation.AutomationProperties.SetAutomationId(CommandButton, "row-command");
        PaintSelection();
        if (open) { ShowInline(r, stack, version); return; }
        if (terse) return;
        var preview = j.Preview.TrimEnd();
        if (preview.Length > 0)
        {
            bool error = j.Parts.LastOrDefault()?.Data.Stream == "stderr" || j.Status == Phase.Failed;
            var output = j.Delta || j.Polled ? string.Join("\n", preview.Split('\n').TakeLast(3)) : Lines(preview, 3);
            var content = Highlight(output, r.Filter, Math.Max(11, r.Size - 1), error ? "#F7A1A1" : "#B1B7C1");
            stack.Add(Body(r, content, "输出摘要").M(inset, 2, 0, 4));
            content.FontFamily = main.CodeFace; content.LineHeight = r.Size + 5; content.TextWrapping = TextWrapping.Wrap;
            content.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; content.MaxHeight = 3 * content.LineHeight + 2;
        }
        if (j.Truncated) stack.Add(T("上游输出已截断", 13, Amber).M(34, 4));
    }
}
public sealed partial class Pane : Border
{
    public readonly Dashboard Main;
    public readonly string Key;
    public readonly ListBox List = new();
    public readonly ObservableCollection<Row> Rows = new();
    public bool Paused, Failed, Mini;
    public int Size;
    readonly DockPanel layout = new();
    readonly TextBlock caption = T("", 17, Paper, true), health = T("", 13), mode = T("", 13, Muted);
    readonly Button pause, fail, pop, menu, jump;
    public Button FontAnchor => menu;
    readonly Border empty;
    readonly TextBlock emptyTitle = T("", 18, Paper, true), emptyInfo = T("", 14, Muted);
    readonly WrapPanel firstSteps = new() { HorizontalAlignment = HorizontalAlignment.Center };
    readonly Button configure;
    readonly DockPanel head;
    readonly StackPanel actions;
    readonly Dictionary<string, string> previousDelta = new();
    readonly HashSet<string> live = new();
    readonly Button? dismiss;
    Job? latestJob;
    void UpdateMetadata()
    {
        mode.Visibility = mode.Text == "" || ActualWidth < 570 || Mini ? Visibility.Collapsed : Visibility.Visible;
        health.Visibility = ActualWidth < 480 || health.Text == "" ? Visibility.Collapsed : Visibility.Visible;
    }
    long clearAt, pausedAt;
    public Pane(Dashboard main, string key)
    {
        Main = main; Key = key; Size = Math.Clamp(main.Opt.Fonts.GetValueOrDefault(key, main.Opt.TextSize), 11, 30);
        Background = C(Design.Panel); BorderBrush = C(BorderColor); BorderThickness = new(1); CornerRadius = new(8);
        Child = layout;
        head = layout.Add(new DockPanel { Height = 65 }, Dock.Top);
        head.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) { Main.Zoom(this); e.Handled = true; } };
        string color = key.StartsWith("SSH") ? Amber : key.StartsWith("WSL") ? Mint : Blue;
        var symbol = key.StartsWith("SSH") ? "\uE968" : key.StartsWith("WSL") ? "\uE756" : key == "全部环境" ? "\uE81C" : "\uE7F4";
        head.Add(Icon(symbol, 19, color).M(20, 0, 12));
        actions = head.Add(H().M(3, 0, 8), Dock.Right);
        pause = actions.Add(B("", TogglePause, "\uE769", "暂停自动跟随，采集继续"));
        fail = actions.Add(B("", () => { Failed = !Failed; Active(fail!, Failed); Main.Refresh(); }, "\uE7BA", "仅看失败"));
        pop = actions.Add(B("", () => Main.Detach(this), "\uE8A7", "弹出独立窗口 / 合并"));
        menu = actions.Add(B("", Menu, "\uE712", "面板操作"));
        if (Activity.External(key)) dismiss = actions.Add(B("", () => Main.Hide(this), "\uE711", "收起面板，下次有新命令时重新显示"));
        foreach (Button b in actions.Children) b.Padding = new(9, 7, 9, 7);
        head.Add(health.M(0, 0, 12), Dock.Right);
        head.Add(mode.M(0, 0, 14), Dock.Right);
        head.Add(caption);
        layout.Add(Box(null, BorderColor, 0), Dock.Top).Height = 1;
        var grid = layout.Add(new Grid());
        List.ItemsSource = Rows;
        List.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(JobRow)) };
        PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                e.Handled = true; FontBy(Math.Sign(e.Delta)); return;
            }
            if (List.IsMouseOver && e.Delta > 0 && !Paused) TogglePause();
        };
        List.PreviewKeyDown += (_, e) =>
        {
            if (List.SelectedItem is not Row r) return;
            if (e.Key == System.Windows.Input.Key.Enter && Keyboard.FocusedElement is not Button) { Main.SelectCommand(this, r.Job); e.Handled = true; }
            if (e.Key == System.Windows.Input.Key.Left || e.Key == System.Windows.Input.Key.Right)
            {
                if ((e.Key == System.Windows.Input.Key.Right) != Expanded(r.Job.Key)) Toggle(r.Job);
                e.Handled = true;
            }
        };
        List.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => { if (!Paused) TogglePause(); }));
        grid.Add(List);
        var msg = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        msg.MaxWidth = 500; msg.Margin = new(15);
        msg.Add(Icon("\uE756", 32, Muted)).HorizontalAlignment = HorizontalAlignment.Center;
        foreach (var label in new[] { emptyTitle, emptyInfo })
        {
            msg.Add(label.M(0, label == emptyTitle ? 16 : 7));
            label.TextAlignment = TextAlignment.Center; label.TextWrapping = TextWrapping.Wrap;
        }
        msg.Add(firstSteps.M(0, 20));
        firstSteps.Add(B("查找 Codex", Main.FindCodex, "\uE721", active: true).M(0, 0, 10, 5));
        firstSteps.Add(B("查看 Slurm 作业", Main.OpenResources, "\uE9D9").M(0, 0, 0, 5));
        configure = msg.Add(B("打开数据源", Main.Settings, "\uE713", active: true).M(0, 14));
        configure.HorizontalAlignment = HorizontalAlignment.Center;
        empty = grid.Add(Box(msg, Design.Panel, 8));
        jump = grid.Add(B("回到最新", () => { Paused = true; TogglePause(); }, active: true).M(0, 0, 16, 12));
        jump.HorizontalAlignment = HorizontalAlignment.Right; jump.VerticalAlignment = VerticalAlignment.Bottom;
        jump.Visibility = Visibility.Collapsed;
        SizeChanged += (_, _) =>
        {
            fail.Visibility = ActualWidth < 450 ? Visibility.Collapsed : Visibility.Visible;
            UpdateMetadata();
            if (!Paused && !Main.History) Follow();
        };
    }
    public void ResetPause()
    {
        Paused = false;
        pause.Content = Icon("\uE769"); Active(pause, false);
        pause.ToolTip = "暂停自动跟随，采集继续";
        jump.Visibility = Visibility.Collapsed;
    }
    public void TogglePause()
    {
        Paused = !Paused;
        if (Paused) pausedAt = Main.Revision;
        pause.Content = Icon(Paused ? "\uE768" : "\uE769"); Active(pause, Paused);
        pause.ToolTip = Paused ? "继续跟随" : "暂停自动跟随，采集继续";
        jump.Visibility = Paused ? Visibility.Visible : Visibility.Collapsed;
        if (!Paused)
        {
            if (Reading)
            {
                expanded.Clear(); reads.Clear(); pages.Clear();
                foreach (var row in OnScreen().ToArray()) row.Reflow();
            }
            Main.Refresh();
            if (Main.History && !Main.Detached.ContainsKey(Key)) Find<ScrollViewer>(List)?.ScrollToTop();
            else Follow();
        }
        else jump.Content = "↓  回到最新";
    }
    void Menu()
    {
        var choices = new List<(string, Action)>();
        if (Activity.External(Key) && !Main.DemoMode)
            choices.Add((Main.Opt.Pinned.Contains(Key) ? "取消固定" : "固定此面板", () => Main.Pin(Key)));
        choices.AddRange([("跳到最新", () => { Paused = true; TogglePause(); }
        ), ("仅看失败  " + (Failed ? "✓" : ""), () => fail.RaiseEvent(new RoutedEventArgs(Button.ClickEvent))),
            ("字体与字号设置",()=>Main.Typography(this)),("最大化 / 还原", () => Main.Zoom(this)),
            ("清空当前视图", () => { clearAt = Main.Revision; Main.Refresh(); }
        ), ("恢复已清空记录", () => { clearAt = 0; Main.Refresh(); }
        )]);
        Choices(menu, choices.ToArray());
    }
    public void FontBy(int delta) => Main.SetSize(Size + delta, this);
    public void UpdateAppearance()
    {
        if (Find<VirtualizingStackPanel>(List) is { } panel)
            foreach (UIElement item in panel.Children) Find<JobRow>(item)?.Reflow();
        if (!Paused && !Main.History && IsVisible) Follow();
    }
    void EmptyState(Health h)
    {
        bool welcome = Key == "Windows" && !Failed && !Main.DemoMode && Main.Filter == "" && !Main.History && clearAt == 0;
        firstSteps.Visibility = welcome ? Visibility.Visible : Visibility.Collapsed;
        configure.Visibility = !welcome && !Main.History && !Failed ? Visibility.Visible : Visibility.Collapsed;
        if (welcome)
        {
            bool waiting = h.Message == "检查中";
            emptyTitle.Text = waiting ? "正在读取 Codex 会话" : h.Ok ? "等待 Codex 执行命令" : h.Message.StartsWith("目录错误") || h.Message == "未启用" ? "尚未找到 Codex 会话" : "无法读取会话";
            emptyInfo.Text = !waiting && !h.Ok && !h.Message.StartsWith("目录错误") && h.Message != "未启用" ? h.Message : "";
        }
        else
        {
            emptyTitle.Text = Activity.External(Key) ? "等待此环境的命令" : "没有符合条件的命令";
            emptyInfo.Text = "";
        }
        emptyInfo.Visibility = emptyInfo.Text == "" ? Visibility.Collapsed : Visibility.Visible;
    }
    public void UpdateHealth()
    {
        if (Find<VirtualizingStackPanel>(List) is { } viewport)
            foreach (UIElement container in viewport.Children) Find<JobRow>(container)?.Clock();
        var h = Main.Connection(latestJob);
        if (Rows.Count == 0) EmptyState(h);
        health.Text = Main.DemoMode || h.Ok || Activity.External(Key) && latestJob == null ? "" : "未连接";
        health.Foreground = C(Amber); health.ToolTip = h.Message;
        UpdateMetadata();
    }
    public void Render(Job[] input)
    {
        bool history = Main.History && !Main.Detached.ContainsKey(Key);
        var last = latestJob = input.MaxBy(j => j.Updated);
        if (last is { Delta: true } && !Main.DemoMode)
        {
            if (!last.Done && last.Preview.Length > 0 && DateTimeOffset.Now - last.Updated < TimeSpan.FromSeconds(60))
            {
                if (previousDelta.TryGetValue(last.Key, out var old) && old != last.Preview) live.Add(last.Key);
                previousDelta[last.Key] = last.Preview;
            }
            if (last.Done) previousDelta.Remove(last.Key);
            last.Live = live.Contains(last.Key);
        }
        var filtered = input.Where(j => j.Revision > clearAt && (!Failed || j.Status == Phase.Failed));
        var jobs = history ? filtered.ToArray() : filtered.TakeLast(1500).ToArray();
        if (!history && !Paused && !Reading && !Failed && Main.Filter.Length == 0)
            jobs = Activity.Recent(jobs, Main.Opt.RecentLimit, last);
        else if (!history && (Paused || Reading) && !Failed && Main.Filter.Length == 0 && Main.Opt.RecentLimit > 0 && Rows.Count > 0)
        {
            var visibleBefore = Rows.Select(r => r.Job.Key).ToHashSet();
            jobs = jobs.Where(j => visibleBefore.Contains(j.Key) || (Paused && j.Revision > pausedAt) || j == last || !j.Done).ToArray();
        }
        PruneInteraction(jobs);
        caption.Text = Key + (Main.Opt.Pinned.Contains(Key) ? "  ·  已固定" : "");
        caption.ToolTip = last == null ? Key : Key + "\n" + last.Dir + "\n" + last.Channel + "\n" + last.Updated.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss");
        var h = Main.Connection(last);
        if (jobs.Length == 0) EmptyState(h);
        health.Text = Main.DemoMode || h.Ok || Activity.External(Key) && latestJob == null ? "" : "未连接";
        health.Foreground = C(Amber); health.ToolTip = h.Message;
        UpdateMetadata();
        mode.Text = last?.Live == true ? "实时流" : "";
        mode.Foreground = C(Mint);
        mode.ToolTip = last?.Channel;
        empty.Visibility = jobs.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        head.Height = Mini ? 44 : 56;
        UpdateMetadata();
        if (Paused) jump.Content = "↓  回到最新   +" + jobs.Count(j => j.Revision > pausedAt);
        int common = 0;
        while (common < Rows.Count && common < jobs.Length && Rows[common].Job.Key == jobs[common].Key) common++;
        if (common < Rows.Count && Rows.Count - common > 40) { Rows.Clear(); common = 0; }
        while (Rows.Count > common) Rows.RemoveAt(Rows.Count - 1);
        bool differentHosts = (history || Main.Opt.Group != "执行环境") && jobs.Any(j => j.Route.Host != "Windows");
        for (int i = 0; i < jobs.Length; i++)
        {
            bool latest = jobs[i] == last || i == (history ? 0 : jobs.Length - 1);
            bool showHost = differentHosts && (i == 0 || jobs[i - 1].Route.Host != jobs[i].Route.Host);
            if (i < Rows.Count && Rows[i].Job.Revision == jobs[i].Revision && Rows[i].Job.Unconfirmed == jobs[i].Unconfirmed &&
                Rows[i].Latest == latest && Rows[i].ShowHost == showHost && Rows[i].HostColumn == differentHosts && Rows[i].Filter == Main.Filter && Rows[i].Mini == Mini) continue;
            var row = new Row(jobs[i], this, Main.Filter, Mini, latest, showHost, differentHosts); if (i < Rows.Count) Rows[i] = row; else Rows.Add(row);
        }
        if (!Paused && !history) Follow();
        if (history && common == 0 && Rows.Count > 0 && !Reading) List.ScrollIntoView(Rows[0]);
    }
    public void Follow()
    {
        Dispatcher.InvokeAsync(() => { if (!Paused && !Reading && Rows.Count > 0) { List.ScrollIntoView(Rows[^1]); Find<ScrollViewer>(List)?.ScrollToEnd(); } }, DispatcherPriority.Loaded);
    }
}
