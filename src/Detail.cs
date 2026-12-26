namespace CodexMonitor;
public sealed class Detail : FrameWindow
{
    readonly Dashboard main;
    readonly Job job;
    readonly StackPanel output = new();
    readonly TextBlock info = T("", 14, Muted), page = T("", 14, Muted);
    readonly TextBox query;
    readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    readonly List<(string Text, string Color)> pages = [];
    string cmd = "", body = "";
    int index;
    public Detail(Dashboard owner, Job j, string target) : base("命令详情", 910, 730)
    {
        main = owner; job = j; Owner = owner; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        MinWidth = 620; MinHeight = 420;
        Brand(main.DemoMode ? "演示 · 命令详情" : "命令详情");
        Right.Add(Icon(Glyph(j.Status), 16, Hue(j.Status)));
        Right.Add(T(j.Title + (j.Duration == "—" ? "" : "     " + j.Duration), 13, Hue(j.Status), true).M(7, 0, 16));
        var head = Root.Add(new StackPanel().M(19, 15, 19), Dock.Top);
        var path = head.Add(T(j.Route.Chain, 15, Paper, true)); path.ToolTip = path.Text;
        head.Add(T(j.Dir == "" ? "工作目录未记录" : j.Dir, 13, Blue, false, true).M(0, 7)).ToolTip = j.Dir;
        var expand = head.Add(B("技术信息", () => { }, "\uE70D").M(0, 10)); expand.HorizontalAlignment = HorizontalAlignment.Left;
        var extra = head.Add(new StackPanel { Visibility = Visibility.Collapsed });
        expand.Click += (_, _) => extra.Visibility = extra.Visibility == Visibility.Collapsed ? Visibility.Visible : Visibility.Collapsed;
        extra.Add(T($"记录时间  {j.Start.LocalDateTime:yyyy-MM-dd HH:mm:ss}     退出码  {j.Exit?.ToString() ?? "未知"}", 14, Muted).M(0, 8));
        extra.Add(T($"会话  {j.Session}     轮次  {j.Turn}", 14, Muted).M(0, 6));
        if (j.Unconfirmed) extra.Add(T("缺少进程终态，已停止计入当前活动。", 14, Amber).M(0, 6));
        var location = extra.Add(H().M(0, 10));
        location.Add(T("目标", 12, Muted).M(0, 0, 9)); var input = location.Add(Field(target, 220));
        location.Add(B("更正", () => { if (input.Text.Trim() != "") { main.Opt.Corrections[j.Key] = Privacy.Clean(input.Text.Trim()); main.TrySave(); main.Refresh(); Close(); } }).M(6));
        location.Add(B("还原识别", () => { main.Opt.Corrections.Remove(j.Key); main.TrySave(); main.Refresh(); Close(); }));
        if (j.Route.Inner != "" && j.Route.Host != j.Origin) head.Add(T("内部命令   " + j.Route.Inner, 13, Mint, false, true).M(0, 7)).ToolTip = j.Route.Inner;
        var tools = head.Add(H().M(0, 12, 0, 10));
        query = tools.Add(Field(main.Filter, 165)); query.ToolTip = "输入关键词高亮，按 Enter 跳到匹配页";
        query.TextChanged += (_, _) => Draw();
        query.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) NextMatch(); };
        tools.Add(B("查找", NextMatch, "\uE721"));
        Button copy = null!, copyOut = null!;
        copy = tools.Add(B("复制命令", () => Copy(cmd, copy), "\uE8C8").M(8));
        copyOut = tools.Add(B("复制输出", () => Copy(body, copyOut), "\uE8C8"));
        tools.Add(B("终端", () => new Terminal(main, null, "", j).Show(), "\uE756"));
        var bottom = Root.Add(new DockPanel().M(18, 9, 18, 11), Dock.Bottom);
        var pager = bottom.Add(H(), Dock.Right);
        pager.Add(B("", () => { index--; Draw(); }, "\uE76B")); pager.Add(page); pager.Add(B("", () => { index++; Draw(); }, "\uE76C"));
        bottom.Add(info); info.Text = "正在读取…";
        Root.Add(Box(scroll, Design.Panel, 7, 14, BorderColor).M(18, 0, 18));
        scroll.Content = output;
        Loaded += async (_, _) =>
        {
            var content = await main.Engine.Load(j); cmd = content.Command; body = content.Text;
            info.Text = (j.Mode == "" ? "" : j.Mode + "    ") + j.Channel + (j.Truncated ? "    上游已截断" : "") + (content.Incomplete ? "    原文已轮转或不可访问，显示索引摘要" : "");
            if (content.Incomplete || j.Truncated) info.Foreground = C(Amber);
            Add("❯  " + cmd, Paper);
            if (content.Parts.Count == 0) Add(j.Done ? "无输出" : "等待来源写入输出…", Muted);
            foreach (var part in content.Parts) Add((part.Stream == "stdin" ? "输入  " : part.Stream == "stderr" ? "stderr  " : "") + part.Text, part.Stream == "stderr" ? Pink : part.Stream == "stdin" ? Amber : "#B4C8E1");
            Draw();
        };
    }
    void Add(string text, string color)
    {
        for (int i = 0; i < text.Length;)
        {
            int n = Math.Min(text.Length - i, 12000);
            if (char.IsHighSurrogate(text[i + n - 1]) && n > 1) n--;
            if (pages.Count > 0 && pages[^1].Color == color && pages[^1].Text.Length + n < 12000) pages[^1] = (pages[^1].Text + text.Substring(i, n), color);
            else pages.Add((text.Substring(i, n), color));
            i += n;
        }
    }
    int PageCount => Math.Max(1, (pages.Count + 3) / 4);
    void NextMatch()
    {
        for (int i = 0; i < pages.Count; i++)
        {
            int n = (index * 4 + 4 + i) % pages.Count;
            if (pages[n].Text.Contains(query.Text, StringComparison.OrdinalIgnoreCase)) { index = n / 4; Draw(); return; }
        }
    }
    public void Reflow() => Draw();
    void Draw()
    {
        page.Parent.SetValue(VisibilityProperty, PageCount > 1 ? Visibility.Visible : Visibility.Collapsed); index = Math.Clamp(index, 0, PageCount - 1); page.Text = $"{index + 1} / {PageCount}"; output.Children.Clear();
        foreach (var p in pages.Skip(4 * index).Take(4))
        {
            int size = Math.Clamp(main.Opt.Fonts.GetValueOrDefault(job.Route.Host, main.Opt.TextSize), 11, 30);
            var b = output.Add(Highlight(p.Text, query.Text.Trim(), size, p.Color).M(0, 0, 0, 9));
            b.FontFamily = main.CodeFace; b.TextWrapping = TextWrapping.Wrap; b.LineHeight = size + 8;
        }
        scroll.ScrollToTop();
    }
}
