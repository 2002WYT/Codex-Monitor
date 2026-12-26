namespace CodexMonitor;
using static ResourceText;

internal sealed class ComputeView : DockPanel
{
    readonly WrapPanel tools;
    readonly DockPanel nodes = new();
    readonly ListBox table = new();
    readonly StackPanel capacity = new();
    readonly ScrollViewer capacityScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly TextBlock empty = T("", 16, Muted, true);
    readonly TextBlock notice = T("", 14, Amber);
    readonly List<Button> filters = [];
    readonly List<Button> headings = [];
    readonly Border partitionHost = Box(null, Design.Panel, 0);
    readonly Grid center;
    ComputeSnapshot? data;
    string query = "", part = "全部分区", group = "全部", assignment = "", job = "", server = "";
    string[] partitions = [];
    int column = -1;
    bool descending;
    string[] captions = [L("node"), L("status"), L("partition"), L("allocatedCpu"), L("load"), L("freeGiB"), "GPU"];
    public ComputeView()
    {
        tools = this.Add(new WrapPanel().M(12, 9, 12, 9), Dock.Top);
        tools.Add(partitionHost.M(0, 0, 8));
        foreach (var kind in new[] { "全部", "空闲", "使用中", "不可用" })
        {
            var button = tools.Add(B(Locale.BuiltIn(kind), () => { group = kind; Render(); }).M(0, 0, 3));
            button.Tag = kind;
            button.Padding = new(9, 7, 9, 7);
            filters.Add(button);
        }
        this.Add(notice.M(18, 8, 14, 10), Dock.Bottom);
        notice.Visibility = Visibility.Collapsed;
        center = this.Add(new Grid());
        center.Add(nodes);
        var labels = NodeLine.Layout();
        for (int i = 0; i < captions.Length; i++)
        {
            int current = i;
            var b = labels.Add(B(captions[i], () => { descending = column == current ? !descending : current >= 3; column = current; Render(); }));
            b.FontSize = 13; b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Padding = new(1, 5, 1, 5); b.Foreground = C(Muted); b.ToolTip = i == 5 ? L("freeHint") : i == 3 ? L("cpuHint") : L("sortBy", captions[i]);
            Grid.SetColumn(b, i); headings.Add(b);
        }
        var head = nodes.Add(Box(labels, "#1E2126", 0), Dock.Top); head.Padding = new(16, 3, 25, 3);
        nodes.Add(table);
        table.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(NodeLine)) };
        capacityScroll.Content = capacity; center.Add(capacityScroll);
        center.Add(empty); empty.HorizontalAlignment = HorizontalAlignment.Center;
        empty.TextWrapping = TextWrapping.Wrap; empty.MaxWidth = 480; empty.TextAlignment = TextAlignment.Center;
    }
    internal void LanguageChanged()
    {
        partitionHost.Child = null;
        Locale.Translate(this);
    }
    public void Show(string name, ComputeSnapshot? current, string filter, string id, string hostlist, string failure)
    {
        bool different = name != server || job != id;
        if (different) { group = "全部"; part = "全部分区"; column = -1; server = name; job = id; partitions = []; }
        query = filter; data = current; assignment = hostlist;
        var error = failure != "" ? failure : current?.Status is { } state && state != "已更新" ? Locale.BuiltIn(state) : "";
        bool any = current != null && (current.Nodes.Length > 0 || current.Capacities.Length > 0);
        notice.Text = error == "" || !any ? "" : error + " · " + L("lastReading");
        bool pools = any && current!.Capacities.Length > 0;
        if (pools && job != "" && error == "") notice.Text = L("capacityOnly");
        notice.TextWrapping = TextWrapping.Wrap;
        notice.Visibility = notice.Text == "" ? Visibility.Collapsed : Visibility.Visible;
        nodes.Visibility = tools.Visibility = any && !pools ? Visibility.Visible : Visibility.Collapsed;
        capacityScroll.Visibility = pools ? Visibility.Visible : Visibility.Collapsed;
        if (!any)
        {
            table.ItemsSource = null;
            Message(error != "" ? error : current == null ? L("fetchingNodes") : L("noNodes"));
            return;
        }
        if (pools) { DrawCapacity(current!.Capacities); return; }
        var next = current!.Nodes.SelectMany(n => n.Partitions).Distinct().Order(StringComparer.OrdinalIgnoreCase).ToArray();
        if (!partitions.SequenceEqual(next) || partitionHost.Child == null)
        {
            partitions = next;
            if (!partitions.Contains(part)) part = "全部分区";
            var choose = Pick(part == "全部分区" ? L("allPartitions") : part, new[] { L("allPartitions") }.Concat(partitions), x => { part = Locale.Is(x, "allPartitions") ? "全部分区" : x; Render(); });
            choose.MaxWidth = 169;
            partitionHost.Child = choose;
        }
        partitionHost.Visibility = partitions.Length < 2 ? Visibility.Collapsed : Visibility.Visible;
        Render(!different);
    }
    void Message(string value)
    {
        empty.Text = value; empty.Visibility = value == "" ? Visibility.Collapsed : Visibility.Visible;
    }
    void Render(bool keepScroll = false)
    {
        if (data == null) return;
        var matched = data.Nodes.Where(n => (job == "" || ComputeSnapshot.Assigned(assignment, n.Name)) &&
            (part == "全部分区" || n.Partitions.Contains(part)) && (query == "" || n.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             n.Gres.Contains(query, StringComparison.OrdinalIgnoreCase) || n.Partitions.Any(p => p.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
             n.Status.Contains(query, StringComparison.OrdinalIgnoreCase) || n.State.Contains(query, StringComparison.OrdinalIgnoreCase))).ToArray();
        foreach (var b in filters)
        {
            var label = (string)b.Tag;
            int count = label == "全部" ? matched.Length : matched.Count(n => n.Group == label);
            b.Content = Locale.BuiltIn(label) + "  " + count;
            Active(b, label == group);
        }
        var rows = matched.Where(n => group == "全部" || n.Group == group);
        for (int i = 0; i < headings.Count; i++) headings[i].Content = Locale.Resolve(captions[i]) + (column == i ? (descending ? " ↓" : " ↑") : "");
        if (column >= 0)
        {
            object? Value(ComputeNode n) => column switch
            {
                0 => n.Name,
                1 => n.State,
                2 => n.Partitions.FirstOrDefault(),
                3 => n.Allocated,
                4 => n.Load,
                5 => n.Free,
                _ => n.Gres
            };
            var known = rows.OrderBy(n => Value(n) == null);
            rows = descending ? known.ThenByDescending(Value) : known.ThenBy(Value);
        }
        var shown = rows.ToArray();
        var scroll = Find<ScrollViewer>(table);
        var offset = keepScroll ? scroll?.VerticalOffset ?? 0 : 0;
        var selected = table.SelectedItem as ComputeNode;
        table.ItemsSource = shown;
        if (selected != null) table.SelectedItem = shown.FirstOrDefault(n => n.Name == selected.Name);
        scroll?.ScrollToVerticalOffset(offset);
        Message(shown.Length > 0 ? "" : job != "" && query == "" && group == "全部" && part == "全部分区" ? L("notVisible") : L("noNodeMatch"));
    }
    void DrawCapacity(GpuCapacity[] input)
    {
        capacity.Children.Clear(); capacity.Margin = new(20, 16, 20, 18);
        var pools = input.Where(p => p.Partition.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        Message(pools.Length == 0 ? L("noPartition") : "");
        if (pools.Length == 0) return;
        var grid = capacity.Add(new UniformGrid { Columns = Math.Clamp(pools.Length, 1, 3) }.M(-5, 0, -5, 0));
        foreach (var pool in pools)
        {
            var box = new StackPanel();
            grid.Add(Box(box, Ink, 7, 16, BorderColor).M(5, 0, 5, 8));
            box.Add(T(pool.Partition, 16, Paper, true)).ToolTip = pool.Partition;
            var line = box.Add(new DockPanel().M(0, 9));
            line.Add(T(pool.FreeCards?.ToString("N0") ?? "—", 26, Mint, true).M(0, 0, 10));
            line.Add(T(L("freeGpu"), 14, Muted));
        }
        var sizes = pools.SelectMany(a => a.RunnableJobs.Keys).Distinct().Order().ToArray();
        if (sizes.Length == 0) return;
        capacity.Add(T(L("runnable"), 17, Paper, true).M(0, 12, 0, 12));
        foreach (var set in pools.Chunk(4))
        {
            void Line(string[] values, bool header = false)
            {
                var row = new UniformGrid { Columns = values.Length };
                for (int i = 0; i < values.Length; i++)
                {
                    var label = row.Add(T(values[i], 14, header ? Muted : i == 0 ? Paper : values[i] == "0" ? Muted : Mint, !header && i > 0));
                    label.TextAlignment = i == 0 ? TextAlignment.Left : TextAlignment.Right;
                    label.ToolTip = values[i];
                }
                var wrap = capacity.Add(Box(row, header ? Raised : Design.Panel, header ? 4 : 0));
                wrap.Padding = new(14, 8, 14, 8);
                if (!header) { wrap.BorderBrush = C(BorderColor); wrap.BorderThickness = new(0, 0, 0, 1); }
            }
            Line([L("jobSize"), .. set.Select(p => p.Partition)], true);
            foreach (int size in sizes) Line([L("cardsUnit", size), .. set.Select(p => p.RunnableJobs.TryGetValue(size, out int n) ? n.ToString("N0") : "—")]);
        }
    }
}

public sealed class NodeLine : Border
{
    internal static Grid Layout()
    {
        var line = new Grid();
        foreach (double w in new[] { 1.36, 1.02, .93, 1.15, .8, 1.53, 1.08 })
            line.ColumnDefinitions.Add(new() { Width = new(w, GridUnitType.Star) });
        return line;
    }
    public NodeLine()
    {
        BorderBrush = C(BorderColor); BorderThickness = new(0, 0, 0, 1); Padding = new(17, 10, 16, 10);
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is not ComputeNode n) return;
            var line = Layout(); Child = line;
            void FieldAt(int i, string value, string color = Paper, string? hint = null)
            {
                var label = line.Add(T(value, 14, color, i == 0).M(0, 0, 7));
                label.ToolTip = hint ?? value; Grid.SetColumn(label, i);
            }
            FieldAt(0, n.Name);
            FieldAt(1, n.Status, n.Group == "空闲" ? Mint : n.Group == "不可用" ? Amber : Blue, n.State);
            FieldAt(2, string.Join(", ", n.Partitions));
            FieldAt(3, n.Total != null ? $"{n.Allocated?.ToString() ?? "—"} / {n.Total}" : "—", Paper, L("cpuTotal"));
            FieldAt(4, n.Load?.ToString("0.00") ?? "—", Paper, L("systemLoad"));
            string Size(long? v) => v.HasValue ? (v.Value / 1073741824d).ToString("0.#") : "—";
            FieldAt(5, $"{Size(n.Free)} / {Size(n.Memory)}", Paper, L("freeOf", Memory(n.Free), Memory(n.Memory)));
            FieldAt(6, n.GPU == "" ? "—" : n.GPU, n.GPU == "" ? Muted : Paper, n.GPU == "" ? "—" : n.Gres);
        };
    }
}
