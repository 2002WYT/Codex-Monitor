namespace CodexMonitor;

public sealed partial class Dashboard
{
    Pane? selectedPane;
    readonly Dictionary<string, Detail> details = new();

    internal string CommandStamp(Job job) => Locale.RouteLabel(Target(job)) + "  ·  " +
        job.Start.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    internal void SelectCommand(Pane pane, Job job)
    {
        bool open = selectedPane == pane && pane.SelectedKey == job.Key;
        ClearSelection();
        if (open) { Details(job); return; }
        selectedPane = pane;
        pane.SelectKey(job.Key);
    }
    internal void ClearSelection()
    {
        var old = selectedPane;
        selectedPane = null;
        old?.SelectKey("");
    }
    public void Details(Job j)
    {
        if (details.TryGetValue(j.Key, out var old))
        {
            if (old.WindowState == WindowState.Minimized) old.WindowState = WindowState.Normal;
            old.Activate(); if (Filter != "") old.FindText(Filter); return;
        }
        var detail = new Detail(this, j, Target(j));
        details[j.Key] = detail;
        detail.Closed += (_, _) => details.Remove(j.Key);
        detail.Show();
    }
}

public sealed partial class Pane
{
    internal string SelectedKey { get; private set; } = "";
    readonly HashSet<string> expanded = new(), collapsed = new();
    readonly Dictionary<string, int> pages = new();
    readonly Dictionary<string, (long Revision, Task<Payload> Data)> reads = new();
    internal bool Expanded(string key) => expanded.Contains(key);
    internal bool SuppressPreview(string key) => collapsed.Contains(key);
    internal bool Reading => expanded.Count != 0;
    IEnumerable<JobRow> OnScreen()
    {
        if (Find<VirtualizingStackPanel>(List) is not { } items) yield break;
        foreach (UIElement container in items.Children)
            if (Find<JobRow>(container) is { } row) yield return row;
    }
    internal void SelectKey(string key)
    {
        SelectedKey = key;
        foreach (var row in OnScreen()) row.PaintSelection();
    }
    internal void Toggle(Job job)
    {
        if (expanded.Remove(job.Key))
        {
            collapsed.Add(job.Key); reads.Remove(job.Key); pages.Remove(job.Key);
        }
        else
        {
            if (!Reading && !Paused) pausedAt = Main.Revision;
            collapsed.Remove(job.Key); expanded.Add(job.Key);
        }
        if (!Paused && !Reading) jump.Visibility = Visibility.Collapsed;
        foreach (var row in OnScreen().ToArray())
            if (row.DataContext is Row r && r.Job.Key == job.Key) row.Reflow();
    }
    internal void PruneInteraction(Job[] jobs)
    {
        if (expanded.Count == 0 && collapsed.Count == 0 && SelectedKey == "") return;
        var keep = jobs.Select(j => j.Key).ToHashSet();
        expanded.IntersectWith(keep); collapsed.IntersectWith(keep);
        foreach (var k in reads.Keys.Where(k => !keep.Contains(k)).ToArray()) reads.Remove(k);
        foreach (var k in pages.Keys.Where(k => !keep.Contains(k)).ToArray()) pages.Remove(k);
        if (SelectedKey != "" && !keep.Contains(SelectedKey)) Main.ClearSelection();
    }
    internal bool CopySelected(Key key, ModifierKeys modifiers, Action<FrameworkElement, Func<Task<string>>> copy)
    {
        if (key != System.Windows.Input.Key.C || modifiers != ModifierKeys.Control && modifiers != (ModifierKeys.Control | ModifierKeys.Shift))
            return false;
        if (SelectedKey == "" || Keyboard.FocusedElement is TextBoxBase or PasswordBox) return false;
        var selected = Rows.FirstOrDefault(r => r.Job.Key == SelectedKey);
        if (selected == null) return false;
        bool output = modifiers.HasFlag(ModifierKeys.Shift);
        var target = OnScreen().FirstOrDefault(item => ReferenceEquals(item.DataContext, selected));
        copy((FrameworkElement?)target?.CommandButton ?? this, async () =>
        {
            var data = await Read(selected.Job);
            return output ? data.Text : data.Command;
        });
        return true;
    }
    internal int PageOf(string key) => pages.GetValueOrDefault(key);
    internal void Page(string key, int n) => pages[key] = n;
    internal Task<Payload> Read(Job j)
    {
        if (reads.TryGetValue(j.Key, out var old) && old.Revision == j.Revision) return old.Data;
        if (reads.Count >= 6) reads.Remove(reads.Keys.First());
        var work = Main.Engine.Load(j);
        reads[j.Key] = (j.Revision, work);
        return work;
    }
}
public sealed partial class JobRow
{
    internal Button? CommandButton, Arrow;
    internal TextBlock? CommandText;
    int ticket;
    internal void PaintSelection()
    {
        if (DataContext is not Row r || CommandText == null) return;
        bool selected = r.Owner.SelectedKey == r.Job.Key;
        Background = selected ? C("#162D2A") : Brushes.Transparent;
        CommandText.TextDecorations = selected ? TextDecorations.Underline : null;
        CommandText.Foreground = selected ? C("#95F6DA") : C(Quiet(r) ? "#D0D5DD" : Paper);
        if (CommandButton != null)
        {
            string hint = r.Owner.Main.CommandStamp(r.Job);
            CommandButton.ToolTip = r.Owner.Main.Opt.ShowExplanations && r.Owner.Main.Opt.GuideMode == "hover" && r.Job.Explain(r.Owner.Main.Opt) is { } guide
                ? guide.Display + "\n" + hint : hint;
        }
    }
    static bool Quiet(Row r) => r.Owner.Main.Opt.Compact && r.Job.Done && !r.Latest && r.Filter == "" && r.Job.Status is not (Phase.Failed or Phase.Denied);
    static Button Body(Row r, TextBlock content, string name)
    {
        var b = B("", () => r.Owner.Main.SelectCommand(r.Owner, r.Job));
        b.Style = (Style)Application.Current.FindResource("CommandBody");
        b.ClearValue(Control.MinHeightProperty);
        b.Padding = new(0); b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        b.VerticalAlignment = VerticalAlignment.Top;
        b.Content = content;
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        return b;
    }
    public static IEnumerable<(string channel, string value)> Chunks(Payload result)
    {
        var items = new[] { ("command", result.Command) }.Concat(result.Parts.Select(p => (p.Stream, p.Text)));
        foreach (var (channel, value) in items)
        {
            int pos = 0;
            while (pos < value.Length)
            {
                int len = Math.Min(value.Length - pos, 6000);
                if (pos + len < value.Length)
                {
                    int last = value.LastIndexOf('\n', pos + len - 1, len);
                    if (last >= pos + len / 2) len = last - pos + 1;
                    if (char.IsHighSurrogate(value[pos + len - 1])) len--;
                }
                yield return (channel, value.Substring(pos, len));
                pos += len;
            }
        }
    }
    async void ShowInline(Row r, StackPanel host, int version)
    {
        var job = r.Job;
        var panel = r.Owner;
        var container = new StackPanel();
        var wrap = host.Add(Box(container, "#101315", 6, 13, "#2A3335").M(34, 8, 0, 3));
        var pending = container.Add(T(L("outputRead"), 14, Muted));
        Payload data;
        try { data = await panel.Read(job); }
        catch { if (version == ticket) pending.Text = L("originalFailed"); return; }
        if (version != ticket || !ReferenceEquals(DataContext, r) || !panel.Expanded(job.Key)) return;
        container.Children.Clear();
        var tools = container.Add(new DockPanel());
        tools.Add(B(L("terminal"), () => new Terminal(panel.Main, null, "", job).Show(), "\uE756", L("followOutput")), Dock.Right);
        Button copy = null!, copyText = null!;
        copyText = tools.Add(B(L("output"), () => Copy(data.Text, copyText), "\uE8C8", L("copyOutput")), Dock.Right);
        copyText.IsEnabled = data.Text.Length > 0;
        copy = tools.Add(B(L("command"), () => Copy(data.Command, copy), "\uE8C8", L("copyCommand")), Dock.Right);
        if (narrow) { copy.Content = Icon("\uE756"); copyText.Content = Icon("\uE8C8"); }
        if (!narrow) tools.Add(Icon("\uE8B7", 14, Muted).M(1, 0, 8));
        var folder = tools.Add(T(job.Dir.Length == 0 ? Locale.RouteLabel(job.Route.Chain) : job.Dir, 13, Muted).M(0, 0, 6));
        folder.ToolTip = panel.Main.CommandStamp(job);
        panel.Main.AttachSubmission(container,job,data);
        if (panel.Main.Opt.ShowExplanations) GuidePanel.Attach(container, data.Command, job, panel.Main.Opt);
        var body = container.Add(new StackPanel().M(0, 5));
        var footer = container.Add(new DockPanel().M(0, 6, 0, 0));
        var nav = footer.Add(H(), Dock.Right);
        var info = footer.Add(T(data.Incomplete ? L("showingSummary") : job.Truncated ? L("truncatedOutput") : job.Duration == "—" ? "" : job.Duration, 13, data.Incomplete || job.Truncated ? Amber : Muted));
        // Split long text into readable pages. Keep all characters available without a nested scroll area.
        var parts = Chunks(data).Where(x => x.channel != "command" || data.Command != job.Command || data.Command.Contains('\n') || job.Route.Inner != job.Command || data.Command.Length > (narrow ? 20 : 50)).ToArray();
        var sheets = new List<List<(string channel, string value)>> { new() };
        int n = 0;
        foreach (var part in parts)
        {
            if (n > 0 && (n + part.value.Length > 8000 || sheets[^1].Count >= 60)) { sheets.Add(new()); n = 0; }
            sheets[^1].Add(part); n += part.value.Length;
        }
        void Display(int number)
        {
            number = Math.Clamp(number, 0, sheets.Count - 1);
            panel.Page(job.Key, number);
            body.Children.Clear(); nav.Children.Clear();
            foreach (var part in sheets[number])
            {
                var color = part.channel switch { "command" => Paper, "stdin" => Amber, "stderr" => Pink, _ => job.Status == Phase.Failed ? "#FFACAB" : "#C7D2D9" };
                var text = Highlight((part.channel == "stdin" ? "❯  " : "") + Locale.DisplayLog(part.value.TrimEnd('\n')), r.Filter, Math.Max(11, r.Size - 1), color);
                text.TextWrapping = TextWrapping.Wrap; text.TextTrimming = TextTrimming.None;
                text.FontFamily = panel.Main.CodeFace; text.LineHeight = r.Size + 6;
                body.Add(Body(r, text, L("expandedCommand")).M(0, 0, 0, part.channel == "command" ? 8 : 0));
            }
            if (data.Text.Length == 0) body.Add(T(job.Done ? L("noOutputYet") : L("waitingOutput"), 14, Muted));
            if (sheets.Count > 1)
            {
                nav.Add(B("", () => Display(number - 1), "\uE76B", L("prevPage"))).IsEnabled = number > 0;
                nav.Add(T($"{number + 1} / {sheets.Count}", 13, Muted));
                nav.Add(B("", () => Display(number + 1), "\uE76C", L("nextPage"))).IsEnabled = number + 1 < sheets.Count;
            }
            footer.Visibility = info.Text.Length > 0 || nav.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        Display(panel.PageOf(job.Key));
        if (IsVisible)
        {
            _ = Dispatcher.InvokeAsync(() =>
            {
                if (version != ticket || !IsVisible || !panel.Expanded(job.Key)) return;
                if (Find<ScrollViewer>(panel.List) is not { } view) return;
                var top = TranslatePoint(new Point(), view).Y;
                double overflow = top + ActualHeight - view.ViewportHeight;
                if (overflow > 1 && top > 0) view.ScrollToVerticalOffset(view.VerticalOffset + Math.Min(top, overflow));
            }, DispatcherPriority.Loaded);
        }
    }
}
