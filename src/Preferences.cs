using Microsoft.Win32;
namespace CodexMonitor;
public sealed partial class Preferences : FrameWindow
{
    readonly Dashboard main;
    readonly List<Source> sources;
    readonly StackPanel list = new(), editor = new();
    readonly TextBox host = Field(), user = Field(), root = Field(), rate = Field("", 68), days = Field("", 65);
    readonly TextBlock note = T("", 14, Muted);
    readonly CheckBox autoWsl = new(), autoSsh = new();
    int hideAfter;
    string startPage;
    int disconnectAfter;
    bool clearPins;
    readonly CancellationTokenSource lifetime = new();
    readonly Dictionary<PreferencePage, Button> pages = new();
    readonly ScrollViewer editorScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    PreferencePage section;
    readonly CheckBox enabled = new() { Content = "启用此数据源" };
    Source? current;
    Distribution[] dist = [];
    public Preferences(Dashboard window, PreferencePage initial = PreferencePage.General, Pane? pane = null) : base("设置", 926, 706)
    {
        main = window; Owner = window; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        MinWidth = 785; MinHeight = 590; Brand("设置");
        scope = pane;
        ReadDraft();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { if (!MenuPopup.Dismiss(this)) Close(); e.Handled = true; } };
        sources = window.Opt.Sources.Select(x => x with { }).ToList();
        days.Text = window.Opt.Days.ToString();
        hideAfter = window.Opt.HideAfter;
        startPage = window.Opt.StartPage;
        disconnectAfter = window.Opt.DisconnectAfter;
        autoWsl.IsChecked = window.Opt.AutoWsl; autoSsh.IsChecked = window.Opt.AutoSsh;
        var bottom = Root.Add(H().M(0, 0, 18, 16), Dock.Bottom);
        bottom.HorizontalAlignment = HorizontalAlignment.Right;
        bottom.Add(B("取消", Close));
        bottom.Add(B("保存设置", () => Apply(false), "\uE73E", active: true).M(10));
        var left = new DockPanel { Width = 226 };
        Root.Add(Box(left, Design.Panel, 8, 13, BorderColor).M(15, 2, 0, 16), Dock.Left);
        foreach (var (tab, title, glyph) in new[] { (PreferencePage.General, "通用", "\uE713"), (PreferencePage.Look, "外观", "\uE790"), (PreferencePage.Fonts, "字体与字号", "\uE8D2"), (PreferencePage.Commands, "命令列表", "\uE8FD"), (PreferencePage.About, "关于", "\uE946") })
        {
            var button = left.Add(Sidebar(title, glyph, () => SelectPage(tab)).M(0, 0, 0, 4), Dock.Top);
            pages[tab] = button;
        }
        left.Add(Box(null, BorderColor, 0).M(5, 11, 5, 19), Dock.Top).Height = 1;
        left.Add(T("数据源", 14, Muted, true).M(12, 0, 0, 9), Dock.Top);
        Button add = null!;
        add = left.Add(B("添加数据源", () => Choices(add,
            ("Windows 本地目录", () => Select(Add(new Source { Host = "本地 " + (sources.Count + 1) }))),
            ("WSL 发行版", () => ChooseWsl(add)),
            ("SSH 服务器", () => ChooseSsh(add))), "\uE710", active: true).M(0, 8), Dock.Bottom);
        left.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list });
        editorScroll.Content = editor;
        Root.Add(Box(editorScroll, Design.Panel, 8, 24, BorderColor).M(12, 2, 15, 16));
        Closed += (_, _) => { lifetime.Cancel(); ApplyTheme(main.Opt.ColorMode, main.Opt.Accent); };
        add.IsEnabled = !main.DemoMode;
        pages[PreferencePage.General].IsEnabled = !main.DemoMode;
        SelectPage(main.DemoMode && initial == PreferencePage.General ? PreferencePage.Fonts : initial);
    }
    static Button Sidebar(string label, string glyph, Action action)
    {
        var button = B(label, action);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Padding = new(12, 0, 12, 0); button.Height = 40;
        var content = new DockPanel();
        var icon = content.Add(Icon(glyph, 16).M(0, 0, 10)); icon.Width = 20;
        content.Add(new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FontFamily = Sans, FontSize = 15 });
        button.Content = content;
        return button;
    }
    internal void SelectPage(PreferencePage page)
    {
        section = page;
        Select(null);
    }
    async void ChooseWsl(Button b)
    {
        var dist = await Linux.Discover(true);
        if (lifetime.IsCancellationRequested) return;
        var choices = dist.Select(d => (d.Name + (d.Running ? "  运行中" : "  已停止"), (Action)(() => NewWsl(d.Name)))).ToList();
        choices.Add(("手动指定发行版", () => NewWsl("Ubuntu"))); Choices(b, choices.ToArray());
    }
    void ChooseSsh(Button b)
    {
        void AddHost(string hostName) => Select(Add(new Source { Type = "SSH", Host = hostName, Root = "~/.codex/sessions", Enabled = false, Interval = 15 }));
        var aliases = SshLogin.Aliases().Select(a => (a, (Action)(() => AddHost(a)))).ToList();
        aliases.Add(("手动输入主机", () => AddHost(""))); Choices(b, aliases.ToArray());
    }
    void General()
    {
        editor.Add(T("启动与分屏", 21, Paper, true).M(0, 0, 0, 8));
        void Option(string title, FrameworkElement control)
        {
            System.Windows.Automation.AutomationProperties.SetName(control, title);
            var line = editor.Add(new DockPanel { MinHeight = 55 });
            if (control is Button btn && btn.Background == C(Raised)) control.Width = 164;
            control.VerticalAlignment = VerticalAlignment.Center;
            line.Add(control, Dock.Right);
            line.Add(T(title, 15));
            editor.Add(Box(null, BorderColor, 0)).Height = 1;
        }
        var starts = new Dictionary<string, string> { { "监视器", "monitor" }, { "Slurm 作业", "slurm" }, { "本机性能", "performance" } };
        Option("启动页面", Pick(starts.FirstOrDefault(x => x.Value == startPage).Key ?? "监视器", starts.Keys, x => startPage = starts[x]));
        Option("遇到 WSL 命令时展开", autoWsl);
        Option("遇到 SSH 命令时展开", autoSsh);
        var delays = new Dictionary<string, int> { { "永不自动收起", 0 }, { "15 秒", 15 }, { "30 秒", 30 }, { "1 分钟", 60 }, { "2 分钟", 120 }, { "5 分钟", 300 }, { "10 分钟", 600 } };
        Option("执行结束后自动收起", Pick(delays.FirstOrDefault(x => x.Value == hideAfter).Key ?? "1 分钟", delays.Keys, x => hideAfter = delays[x]));
        var idle = new Dictionary<string, int> { { "立即断开", 0 }, { "5 分钟后", 300 }, { "15 分钟后", 900 }, { "30 分钟后", 1800 }, { "仅手动断开", -1 } };
        Option("离开 Slurm 后断开连接", Pick(idle.FirstOrDefault(x => x.Value == disconnectAfter).Key ?? "5 分钟后", idle.Keys, x => disconnectAfter = idle[x]));
        if (main.Opt.Pinned.Count > 0)
        {
            Button release = null!;
            release = B("取消全部固定", () => { clearPins = true; release.Content = "保存后生效"; release.IsEnabled = false; });
            Option("已固定的面板", release);
        }
        editor.Add(T("本地历史", 19, Paper, true).M(0, 25, 0, 4));
        var retain = H(); retain.Add(days); retain.Add(T("天", 14, Muted).M(9));
        Option("保留记录", retain);
        Option("缓存管理", B("重建索引", () => Apply(true), "\uE72C", "保留原始日志，重新建立命令索引"));
        note.Text = ""; note.TextWrapping = TextWrapping.Wrap; editor.Add(note.M(0, 10));
    }
    Source Add(Source s) { sources.Add(s); return s; }
    internal void CheckEditor()
    {
        var original = sources[0];
        NewWsl("Ubuntu-22.04");
        Select(Add(new Source { Type = "SSH", Host = "demo", Enabled = false, Root = "~/.codex/sessions" }));
        Select(original);
        if (root.Text != original.Root || host.Text != original.Host) throw new InvalidOperationException();
        root.Text = @"%USERPROFILE%\.codex\sessions";
    }
    void NewWsl(string name) => Select(Add(new Source { Type = "WSL", Host = name, Root = @"\\wsl.localhost\" + name + @"\home\<用户名>\.codex\sessions", Interval = 8, Enabled = false }));
    void Commit()
    {
        if (current == null) return;
        current.Host = host.Text.Trim(); current.Root = root.Text.Trim(); current.User = user.Text.Trim();
        current.Enabled = enabled.IsChecked == true; current.Interval = int.TryParse(rate.Text, out int n) ? Math.Clamp(n, 2, 300) : 8;
    }
    void Select(Source? s)
    {
        Commit(); current = s; list.Children.Clear(); editor.Children.Clear();
        if (root.Parent is DockPanel oldDirectory) oldDirectory.Children.Remove(root);
        if (rate.Parent is StackPanel oldRefresh) oldRefresh.Children.Remove(rate);
        if (enabled.Parent is DockPanel oldHeader) oldHeader.Children.Remove(enabled);
        foreach (var control in new FrameworkElement[] { days, autoWsl, autoSsh })
            if (control.Parent is System.Windows.Controls.Panel parent) parent.Children.Remove(control);
        editorScroll.ScrollToTop();
        note.Text = "";
        foreach (var item in pages) Active(item.Value, s == null && item.Key == section);
        foreach (var x in sources)
        {
            var h = main.Engine.Health.GetValueOrDefault(x.Id);
            var b = list.Add(Sidebar(x.Label, x.Type switch { "SSH" => "\uE968", "WSL" => "\uE756", _ => "\uE7F4" }, () => Select(x)).M(0, 0, 0, 4));
            Active(b, x == s);
            b.ToolTip = !x.Enabled ? "未启用" : h?.Message;
            if (!x.Enabled) b.Foreground = C(Muted);
            b.IsEnabled = !main.DemoMode;
        }
        if (s == null)
        {
            switch (section)
            {
                case PreferencePage.About: AboutPage(); break;
                case PreferencePage.Look: LookPage(); break;
                case PreferencePage.Fonts: FontPage(); break;
                case PreferencePage.Commands: CommandPage(); break;
                default: General(); break;
            }
            return;
        }
        host.Text = s.Host; user.Text = s.User; root.Text = s.Root; rate.Text = s.Interval.ToString(); enabled.IsChecked = s.Enabled;
        var title = editor.Add(new DockPanel()); title.Add(enabled, Dock.Right);
        title.Add(T(s.Type == "SSH" ? "SSH 远程会话" : s.Type == "WSL" ? "WSL 会话目录" : "Windows 本地会话", 17, Paper, true));
        void Label(string text) => editor.Add(T(text, 14, Muted).M(0, 13, 0, 6));
        Label(s.Type == "SSH" ? "已授权的 OpenSSH 主机别名或地址" : s.Type == "WSL" ? "发行版名称" : "显示别名（留空使用 Windows）"); editor.Add(host);
        if (s.Type == "SSH") { Label("远程账号（留空遵循 SSH 配置）"); editor.Add(user); }
        if (s.Type == "SSH")
        {
            var login = editor.Add(new DockPanel().M(0, 8));
            login.Add(B("管理登录凭据", () => Credentials(s), "\uE72E"), Dock.Right);

        }
        Label("Codex 会话目录"); var dir = editor.Add(new DockPanel());
        if (s.Type == "Windows") dir.Add(B("查找 Codex", () =>
        {
            var finder = new CodexFinder(this, root.Text);
            if (finder.ShowDialog() == true) { root.Text = finder.Chosen; note.Text = ""; }
        }, "\uE721", active: true).M(6), Dock.Right);
        if (s.Type == "Windows") dir.Add(B("选择", () => { var picker = new OpenFolderDialog(); if (picker.ShowDialog(this) == true) root.Text = picker.FolderName; }, "\uE8B7").M(6), Dock.Right);
        dir.Add(root);
        if (s.Type != "Windows")
        {
            var refresh = editor.Add(H().M(0, 12)); refresh.Add(T("刷新间隔", 12, Muted)); refresh.Add(rate.M(10, 0, 8)); refresh.Add(T("秒   (2–300)", 12, Muted));
        }
        root.ToolTip = s.Type switch { "SSH" => "远端需有 Python 3", "WSL" => "使用运行中的发行版及实际 Linux 用户名", _ => "选择 .codex 下的 sessions 目录" };
        var controls = editor.Add(H().M(0, 17));
        controls.Add(B(s.Type == "SSH" ? "测试连接" : "检查数据源", Test, "\uE9D9", active: true));
        controls.Add(B("移除此来源", () => { sources.Remove(s); Select(sources.FirstOrDefault()); }, "\uE738", "保存后停止采集，保留原始日志").M(12));
        var state = main.Engine.Health.GetValueOrDefault(s.Id);
        note.Text = state == null ? "尚未检查" : $"{state.Message}    {state.Files} 个文件    {state.Events} 个事件\n上次写入    {state.Last:yyyy-MM-dd HH:mm:ss}";
        note.TextWrapping = TextWrapping.Wrap; editor.Add(note.M(0, 14));
    }
    async void Credentials(Source selected)
    {
        Commit();
        try
        {
            var target = await SshLogin.Resolve(selected, lifetime.Token);
            if (lifetime.IsCancellationRequested || selected != current) return;
            var win = new FrameWindow("SSH 登录凭据", 510, 322) { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize };
            win.Brand("SSH 登录凭据");
            var body = win.Root.Add(new StackPanel().M(24, 10, 24, 10));
            body.Add(T(target.User + "  ·  " + selected.Host, 16, Paper, true));
            var description = body.Add(T(WindowsVault.Exists(target.Key) ? "此账号已保存密码。可输入新密码替换，或移除后使用 SSH 密钥。" : "密码只保存在当前用户的 Windows 凭据管理器中。", 14, Muted).M(0, 12));
            description.TextWrapping = TextWrapping.Wrap;
            var pass = body.Add(new PasswordBox { Background = C(Raised), Foreground = C(Paper), BorderBrush = C(BorderColor), Height = 38, Padding = new(8, 5, 8, 5), FontSize = 16, MaxLength = 1200 }.M(0, 14, 0, 16));
            var controls = body.Add(H());
            controls.Add(B("保存密码", () =>
            {
                if (pass.Password.Length == 0) { description.Text = "请输入密码。"; return; }
                try { WindowsVault.Save(target.Key, target.User, pass.Password); pass.Clear(); note.Text = "凭据已保存到 Windows。"; win.Close(); }
                catch { description.Text = "Windows 未能保存凭据。"; }
            }, active: true));
            if (WindowsVault.Exists(target.Key)) controls.Add(B("移除凭据", () =>
            {
                if (MessageBox.Show(win, "移除当前主机和账号保存在 Windows 中的密码？", "移除凭据", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
                try { WindowsVault.Forget(target.Key); note.Text = "凭据已移除。"; win.Close(); } catch { description.Text = "无法移除凭据。"; }
            }).M(12));
            win.ShowDialog();
        }
        catch { note.Text = "请先填入有效的主机信息。"; }
    }
    async void Test()
    {
        Commit(); if (current == null) return;
        var source = current with { }; note.Text = "正在检查…";
        try
        {
            var transport = Engine.Open(source);
            using var connection = transport as IDisposable;
            var files = await Task.Run(() => transport.List(lifetime.Token));
            if (current?.Id != source.Id) return;
            if (files.Count == 0) { note.Text = "目录可读取，未发现 rollout-*.jsonl"; return; }
            var file = files.MaxBy(x => x.Modified)!;
            var bytes = await Task.Run(() => transport.Read(file.Path, 0, (int)Math.Min(1024 * 1024, file.Size), lifetime.Token));
            var c = new Cursor(); int start = 0;
            for (int i = 0; i < bytes.Length; i++) if (bytes[i] == '\n') { Parser.Parse(bytes.AsMemory(start, i - start), c, file.Modified); start = i + 1; if (c.Valid > 0) break; }
            if (current?.Id == source.Id) note.Text = (c.Valid > 0 ? "检查通过" : file.Size == 0 ? "尚无事件" : "样本格式不兼容或首行未完整") + "    " + files.Count + " 个会话文件\n最新写入    " + file.Modified.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        }
        catch (DirectoryNotFoundException) when (source.Type == "SSH") { note.Text = "已登录服务器。未发现会话目录，请核对路径或在服务器上运行 Codex。"; }
        catch (Exception e) { if (current?.Id == source.Id) note.Text = Collector.Error(e); }
    }
    async void Apply(bool clean)
    {
        Commit();
        if (sources.Any(s => s.Enabled && (s.Root == "" || s.Root.Contains("<用户名>") || s.Type == "SSH" && !Remote.Valid(s) || s.Type == "WSL" && s.Host == ""))) { note.Text = "请补全启用来源的主机、账号格式和目录。"; return; }
        if (clean && MessageBox.Show(this, "清理本机索引并按保留天数重新读取？原始日志不变。", "重建索引", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        foreach (var s in sources)
        {
            var old = main.Opt.Sources.Find(x => x.Id == s.Id);
            if (old != null && (old.Root != s.Root || old.Host != s.Host || old.User != s.User)) s.Id = Guid.NewGuid().ToString("N");
        }
        SaveDraft();
        main.Opt.AutoWsl = autoWsl.IsChecked == true;
        main.Opt.AutoSsh = autoSsh.IsChecked == true;
        main.Opt.HideAfter = hideAfter;
        main.Opt.StartPage = startPage;
        main.Opt.DisconnectAfter = disconnectAfter;
        if (clearPins) main.Opt.Pinned.Clear();
        main.Opt.Pinned.RemoveAll(x => !Activity.Enabled(main.Opt, x));
        bool changed = !main.DemoMode && (!main.Opt.Sources.SequenceEqual(sources) || sources.Any(s => s.Enabled && s.Type == "SSH" && main.Engine.Health.GetValueOrDefault(s.Id)?.Ok != true));
        int oldDays = main.Opt.Days;
        main.Opt.Sources = sources;
        main.Opt.Days = int.TryParse(days.Text, out int n) ? Math.Clamp(n, 1, 3650) : 90;
        main.TrySave(); IsEnabled = false;
        try { if (clean || changed || oldDays != main.Opt.Days) await main.Restart(clean || main.Opt.Days > oldDays); else main.ApplyDisplay(); Close(); } catch { IsEnabled = true; note.Text = "索引正忙，请稍后重试。"; }
    }
}
