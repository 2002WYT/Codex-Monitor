namespace CodexMonitor;

public sealed record EnvironmentChoice(string Label, string Hint, bool Favorite, bool Open);
public static class PanelDirectory
{
    public static EnvironmentChoice[] Build(string type, IEnumerable<string> aliases, IEnumerable<string> known,
        Options options, IEnumerable<string> current, string query = "")
    {
        var prefix = type + " · ";
        var cmp = StringComparer.OrdinalIgnoreCase;
        var open = current.ToHashSet(cmp);
        var config = options.Sources.Where(s => s.Type == type && s.Host != "").Select(s => s.Label).ToHashSet(cmp);
        var names = aliases.Select(x => prefix + x).Concat(config).Concat(known).Concat(open)
            .Concat(options.Pinned).Concat(options.Favorites).Concat(options.RecentPanels)
            .Where(s => s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && s.Length > prefix.Length)
            .Distinct(cmp).Where(s => s.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase));
        var favorites = options.Favorites.ToHashSet(cmp);
        var recent = options.RecentPanels;
        return names.Select(k => new EnvironmentChoice(k, open.Contains(k) ? "已打开" : config.Contains(k) ? "已配置" : recent.Contains(k, cmp) ? "最近使用" : "",
                favorites.Contains(k), open.Contains(k)))
            .OrderByDescending(e => e.Favorite)
            .ThenBy(e => { int index = recent.FindIndex(l => cmp.Equals(l, e.Label)); return index < 0 ? int.MaxValue : index; })
            .ThenBy(e => e.Label, cmp).ToArray();
    }
}

public sealed partial class Dashboard
{

    internal Popup? ActiveFlyout;
    string requestedPanel = "";
    readonly HashSet<string> openKeys = new();
    void CloseExternal()
    {
        foreach (var key in openKeys.Concat(Detached.Keys).Distinct().Where(k => Activity.External(k) && !Opt.Pinned.Contains(k)).ToArray())
        {
            activity.Dismiss(key, DateTimeOffset.UtcNow);
            if (Detached.TryGetValue(key, out var window)) window.Close();
            if (Panes.TryGetValue(key, out var pane)) pane.ResetPause();
        }
        Refresh();
    }
    internal void LaunchPanel(string label, bool floating = false)
    {
        if (!Activity.External(label)) return;
        label = openKeys.Concat(Detached.Keys).FirstOrDefault(k => k.Equals(label, StringComparison.OrdinalIgnoreCase)) ?? label;
        if (Detached.TryGetValue(label, out var existing))
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate(); return;
        }
        if (!DemoMode)
        {
            activity.Open(label);
            Opt.RecentPanels.RemoveAll(x => x.Equals(label, StringComparison.OrdinalIgnoreCase));
            Opt.RecentPanels.Insert(0, label);
            if (Opt.RecentPanels.Count > 12) Opt.RecentPanels.RemoveRange(12, Opt.RecentPanels.Count - 12);
        }
        if (Opt.Group != "执行环境") { MergeAll(); Opt.Group = "执行环境"; Opt.Locked.Clear(); }
        search.Clear(); searchDelay.Stop();
        requestedPanel = label;
        Switch(false);
        if (Panes.TryGetValue(label, out var pane))
        {
            if (floating) Detach(pane);
            else pane.List.Focus();
        }
        TrySave();
    }
    Popup Flyout(FrameworkElement anchor, FrameworkElement content)
    {
        if (ActiveFlyout != null) ActiveFlyout.IsOpen = false;
        var popup = new Popup
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.Bottom,
            VerticalOffset = 7,
            AllowsTransparency = true,
            Child = Box(content, "#1B1E22", 10, 14, "#3D424B")
        };
        MenuPopup.Track(popup, anchor, check);
        ActiveFlyout = popup;
        popup.Closed += (_, _) => { if (ActiveFlyout == popup) ActiveFlyout = null; };
        return popup;
    }
    internal async void ShowPanelPicker(bool wsl, bool forceList = false)
    {
        var anchor = layout;
        var type = wsl ? "WSL" : "SSH";
        var names = new List<string>();
        Distribution[] systems = [];
        var demo = DemoMode;
        if (!demo)
        {
            if (wsl)
            {
                anchor.IsEnabled = false;
                try { systems = await Linux.Discover(); } finally { anchor.IsEnabled = true; }
                if (closing || demo != DemoMode) return;
                names.AddRange(systems.Select(d => d.Name));
                if (!forceList && systems.Length == 1 && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                {
                    LaunchPanel("WSL · " + systems[0].Name);
                    return;
                }
            }
            else names.AddRange(SshLogin.Aliases());
        }
        var prior = data.Select(Target).Distinct().ToArray();
        var body = new StackPanel { Width = 348 };
        var popup = Flyout(anchor, body);
        var title = body.Add(new DockPanel().M(2, 1, 2, 12));
        title.Add(T(wsl ? "WSL 发行版" : "服务器", 18, Paper, true));
        var count = title.Add(T("", 13, Muted)); count.HorizontalAlignment = HorizontalAlignment.Right;
        var query = Field(); query.Padding = new(32, 6, 8, 6); query.MaxLength = 200;
        System.Windows.Automation.AutomationProperties.SetName(query, wsl ? "搜索发行版" : "搜索服务器");
        var searchBox = body.Add(new Grid().M(0, 0, 0, 9));
        searchBox.Add(query);
        var glass = searchBox.Add(Icon("\uE721", 14, Muted).M(10)); glass.HorizontalAlignment = HorizontalAlignment.Left; glass.IsHitTestVisible = false;
        var hint = searchBox.Add(T(wsl ? "搜索或输入发行版名称" : "搜索或输入主机别名", 14, Muted).M(35)); hint.IsHitTestVisible = false;
        var list = body.Add(new ListBox { MaxHeight = Math.Min(SystemParameters.WorkArea.Height * .47, 376), Focusable = false });
        var empty = body.Add(T("还没有可用的面板", 14, Muted).M(4, 12, 0, 12));
        body.Add(Box(null, BorderColor, 0).M(0, 9, 0, 9)).Height = 1;
        var foot = body.Add(new DockPanel { LastChildFill = false });
        foot.Add(B("管理数据源", () => { popup.IsOpen = false; Settings(); }, "\uE713"), Dock.Right);
        void Choose(string name, bool pop) { popup.IsOpen = false; LaunchPanel(name, pop); }
        void Update()
        {
            var q = query.Text.Trim();
            hint.Visibility = q == "" ? Visibility.Visible : Visibility.Collapsed;
            var items = PanelDirectory.Build(type, names, prior, Opt, openKeys.Concat(Detached.Keys), q);
            count.Text = $"{items.Length} 个";
            if (!demo && items.Length == 0 && Regex.IsMatch(q, @"^[\p{L}0-9_][\p{L}0-9_.:-]*$"))
                items = [new(type + " · " + q, "手动打开", false, false)];
            empty.Visibility = items.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            list.ItemsSource = items;
            list.SelectedIndex = items.Length == 0 ? -1 : 0;
            if (items.Length > 0) list.ScrollIntoView(items[0]);
        }
        void Favorite(string label)
        {
            if (Opt.Favorites.RemoveAll(k => k.Equals(label, StringComparison.OrdinalIgnoreCase)) == 0) Opt.Favorites.Add(label);
            TrySave(); Update(); query.Focus();
        }
        list.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(EnvironmentLine)) };
        list.Tag = new DirectoryCallbacks(Choose, Favorite, systems);
        query.TextChanged += (_, _) => Update();
        query.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && list.SelectedItem is EnvironmentChoice choice)
            {
                Choose(choice.Label, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); e.Handled = true;
            }
            else if (e.Key is Key.Up or Key.Down && list.Items.Count > 0)
            {
                list.SelectedIndex = Math.Clamp(list.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, list.Items.Count - 1);
                list.ScrollIntoView(list.SelectedItem); e.Handled = true;
            }
        };
        Update(); popup.Opened += (_, _) => query.Focus(); popup.IsOpen = true;
    }
}
public record DirectoryCallbacks(Action<string, bool> Choose, Action<string> Star, Distribution[] Distros);
public class EnvironmentLine : DockPanel
{
    public EnvironmentLine()
    {
        Loaded += (_, _) => Build(); DataContextChanged += (_, _) => { if (IsLoaded) Build(); };
    }
    void Build()
    {
        if (DataContext is not EnvironmentChoice item) return;
        DependencyObject? ancestor = this;
        while (ancestor != null && ancestor is not ListBox) ancestor = VisualTreeHelper.GetParent(ancestor);
        if (ancestor is not ListBox { Tag: DirectoryCallbacks handlers }) return;
        Children.Clear();
        string key = item.Label, name = key.Split(" · ", 2).Last();
        string hint = item.Hint;
        var found = handlers.Distros.FirstOrDefault(d => d.Name == name);
        if (found != null && hint == "") hint = found.Running ? "运行中" : "已停止";
        var star = this.Add(B("", () => handlers.Star(key), item.Favorite ? "\uE735" : "\uE734", item.Favorite ? "取消收藏" : "收藏"));
        star.Foreground = C(item.Favorite ? Amber : Muted);
        this.Add(B("", () => handlers.Choose(key, true), "\uE8A7", "独立窗口打开"), Dock.Right);
        var select = this.Add(B(name, () => handlers.Choose(key, false), hint: "打开面板  " + name));
        select.Padding = new(3, 9, 3, 9); select.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        var row = new DockPanel { Width = 236 };
        row.Add(T(hint, 13, item.Open ? Mint : Muted).M(6), Dock.Right);
        row.Add(T(name, 15, Paper, true));
        select.Content = row;
    }
}
