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
    int index, match = -1, hitCount, position = -1;
    Payload? loaded;
    string searchable = "";
    readonly TextBlock counter = T("", 13, Muted);
    public Detail(Dashboard owner, Job j, string target) : base(L("commandDetails"), 910, 730)
    {
        main = owner; job = j; Owner = owner; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        MinWidth = 620; MinHeight = 420;
        Brand(main.DemoMode ? L("demoDetails") : L("commandDetails"));
        Right.Add(Icon(Glyph(j.Status), 16, Hue(j.Status)));
        Right.Add(T(Locale.Join(j.Title, j.Duration == "—" ? "" : "     " + j.Duration), 13, Hue(j.Status), true).M(7, 0, 16));
        var head = Root.Add(new StackPanel().M(19, 15, 19), Dock.Top);
        string hit = main.Hit(j)?.Field ?? "";
        var path = head.Add(Highlight(Locale.RouteLabel(j.Route.Chain), hit == "hitHost" ? main.Filter : "", 15, Paper));
        path.ToolTip = path.Text;
        var folder = head.Add(Highlight(j.Dir == "" ? L("noCwd") : j.Dir, hit == "hitFolder" ? main.Filter : "", 13, Blue).M(0,7));
        folder.ToolTip = j.Dir;
        if (hit == "hitFolder") folder.TextWrapping = TextWrapping.Wrap;
        var expand = head.Add(B(L("technical"), () => { }, "\uE70D").M(0, 10)); expand.HorizontalAlignment = HorizontalAlignment.Left;
        var extra = head.Add(new StackPanel { Visibility = hit == "hitSession" ? Visibility.Visible : Visibility.Collapsed });
        expand.Click += (_, _) => extra.Visibility = extra.Visibility == Visibility.Collapsed ? Visibility.Visible : Visibility.Collapsed;
        extra.Add(T(L("timeCode", j.Start.LocalDateTime, j.Exit?.ToString() ?? L("unknown")), 14, Muted).M(0, 8));
        extra.Add(Highlight(L("sessionTurn", j.Session, j.Turn), hit == "hitSession" ? main.Filter : "", 14, Muted).M(0, 6));
        if (j.Unconfirmed) extra.Add(T(L("noEnd"), 14, Amber).M(0, 6));
        var location = extra.Add(new WrapPanel().M(0, 10));
        location.Add(T(L("target"), 12, Muted).M(0, 0, 9)); var initial = main.PanelName(target);
        var input = location.Add(Field(initial, 220));
        location.Add(B(L("correct"), () => { if (input.Text.Trim() != "" && input.Text.Trim() != initial) { main.Opt.Corrections[j.Key] = Privacy.Clean(input.Text.Trim()); main.TrySave(); main.Refresh(); Close(); } }).M(6));
        location.Add(B(L("autoDetect"), () => { main.Opt.Corrections.Remove(j.Key); main.TrySave(); main.Refresh(); Close(); }));
        if (j.Route.Inner != "" && j.Route.Host != j.Origin) head.Add(T(L("inner", j.Route.Interactive ? L("sshSession") : j.Route.Inner), 13, Mint, false, true).M(0, 7)).ToolTip = j.Route.Interactive ? L("sshSession") : j.Route.Inner;
        var tools = head.Add(new WrapPanel().M(0, 12, 0, 10));
        query = tools.Add(Field(hit is "hitFolder" or "hitHost" or "hitSession" ? "" : main.Filter, 165)); query.ToolTip = L("findHint");
        query.TextChanged += (_, _) => StartFind();
        query.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) NextMatch(); };
        tools.Add(B(L("find"), NextMatch, "\uE721"));
        tools.Add(counter.M(6));
        Button copy = null!, copyOut = null!;
        copy = tools.Add(B(L("copyCommand"), () => Copy(cmd, copy), "\uE8C8").M(8));
        copyOut = tools.Add(B(L("copyOutput"), () => Copy(body, copyOut), "\uE8C8"));
        tools.Add(B(L("terminal"), () => new Terminal(main, null, "", j).Show(), "\uE756"));
        copy.ToolTip = "Ctrl+C"; copyOut.ToolTip = "Ctrl+Shift+C";
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.C || Keyboard.FocusedElement is TextBoxBase or PasswordBox) return;
            if (Keyboard.Modifiers == ModifierKeys.Control && copy.IsEnabled) { Copy(cmd, copy); e.Handled = true; }
            else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && copyOut.IsEnabled) { Copy(body, copyOut); e.Handled = true; }
        };
        copy.IsEnabled = copyOut.IsEnabled = false;
        var bottom = Root.Add(new DockPanel().M(18, 9, 18, 11), Dock.Bottom);
        var pager = bottom.Add(H(), Dock.Right);
        pager.Add(B("", () => { index--; Draw(); }, "\uE76B", L("prevPage"))); pager.Add(page); pager.Add(B("", () => { index++; Draw(); }, "\uE76C", L("nextPage")));
        bottom.Add(info); info.Text = L("reading");
        Root.Add(Box(scroll, Design.Panel, 7, 14, BorderColor).M(18, 0, 18));
        scroll.Content = output;
        Loaded += async (_, _) =>
        {
            var content = await main.Engine.Load(j); cmd = content.Command; body = content.Text; loaded = content;
            copy.IsEnabled = cmd.Length > 0; copyOut.IsEnabled = body.Length > 0;
            info.Text = Locale.Join(j.Mode, j.Mode == "" ? "" : "    ", j.Channel, j.Truncated ? "    " : "", j.Truncated ? L("truncated") : "", content.Incomplete ? "    " : "", content.Incomplete ? L("summaryUnavailable") : "");
            if (content.Incomplete || j.Truncated) info.Foreground = C(Amber);
            Add("❯  " + cmd, Paper);
            if (content.Parts.Count == 0) Add(j.Done ? L("noOutput") : L("waitingSource"), Muted);
            foreach (var part in content.Parts) Add((part.Stream == "stdin" ? L("input") + "  " : part.Stream == "stderr" ? "stderr  " : "") + part.Text, part.Stream == "stderr" ? Pink : part.Stream == "stdin" ? Amber : "#B4C8E1");
            searchable = string.Concat(pages.Select(p => Locale.DisplayLog(Locale.Resolve(p.Text))));
            StartFind();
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
    internal void FindText(string q)
    {
        if (query.Text == q) StartFind(); else query.Text = q;
    }
    internal int Hits => hitCount;
    internal int CurrentHit => match;
    void StartFind()
    {
        string q = query.Text.Trim();
        match = position = -1; hitCount = 0;
        if (q.Length > 0)
        {
            int at = 0;
            while ((at = searchable.IndexOf(q, at, StringComparison.OrdinalIgnoreCase)) >= 0)
            { hitCount++; at += q.Length; }
        }
        NextMatch();
    }
    internal void NextMatch()
    {
        string q = query.Text.Trim();
        if (hitCount > 0)
        {
            match = (match + 1) % hitCount;
            position = searchable.IndexOf(q, match == 0 ? 0 : position + q.Length, StringComparison.OrdinalIgnoreCase);
            int offset = 0;
            for (int n = 0; n < pages.Count; n++)
            {
                offset += Locale.DisplayLog(Locale.Resolve(pages[n].Text)).Length;
                if (offset > position) { index = n / 4; break; }
            }
        }
        counter.Text = q == "" ? "" : $"{match + 1} / {hitCount}";
        Draw();
    }
    public void Reflow() => Draw();
    void Draw()
    {
        page.Parent.SetValue(VisibilityProperty, PageCount > 1 ? Visibility.Visible : Visibility.Collapsed);
        index = Math.Clamp(index, 0, PageCount - 1); page.Text = $"{index + 1} / {PageCount}"; output.Children.Clear();
        if (index == 0 && loaded != null) main.AttachSubmission(output,job,loaded);
        if (main.Opt.ShowExplanations && index == 0) GuidePanel.Attach(output, cmd, job, main.Opt);
        int offset = 0;
        string q = query.Text.Trim();
        System.Windows.Documents.Run? anchor = null;
        for (int n = 0; n < pages.Count; n++)
        {
            var p = pages[n];
            string text = Locale.DisplayLog(Locale.Resolve(p.Text));
            int start = offset; offset += text.Length;
            if (n / 4 < index) continue;
            bool selected = position >= 0 && position < offset && position + q.Length > start;
            if (n / 4 > index && (!selected || anchor == null)) break;
            int size = Math.Clamp(main.Opt.Fonts.GetValueOrDefault(job.Route.Host, main.Opt.TextSize), 11, 30);
            var b = output.Add(Highlight(selected ? "" : text, selected ? "" : q, size, p.Color).M(0, 0, 0, 9));
            if (selected)
            {
                int a = Math.Max(0, position-start), end = Math.Min(text.Length, position+q.Length-start);
                b.Inlines.Add(text[..a]);
                var run = new System.Windows.Documents.Run(text[a..end]) { Background = C("#74552D"), Foreground = C("#FFF2C9") };
                b.Inlines.Add(run); b.Inlines.Add(text[end..]); anchor ??= run;
            }
            b.FontFamily = main.CodeFace; b.TextWrapping = TextWrapping.Wrap; b.LineHeight = size + 8;
        }
        scroll.ScrollToTop();
        if (anchor != null) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => anchor.BringIntoView());
    }
}
