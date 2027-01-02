using Microsoft.Win32;
namespace CodexMonitor;
public sealed partial class Preferences : DialogWindow
{
    readonly Dashboard main;
    readonly List<Source> sources;
    readonly StackPanel list = new(), editor = new();
    readonly TextBox host = Field(), user = Field(), root = Field(), rate = Field("", 68), days = Field("", 65);
    readonly TextBlock note = T("", 14, Muted);
    readonly CheckBox autoWsl = new(), autoSsh = new();
    int hideAfter;
    string startPage, language;
    int disconnectAfter, quietFrom, quietTo;
    bool systemAlerts, onlyFailures;
    bool clearPins;
    readonly CancellationTokenSource lifetime = new();
    readonly Dictionary<PreferencePage, Button> pages = new();
    readonly ScrollViewer editorScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    PreferencePage section;
    readonly CheckBox enabled = new() { Content = L("enableSource") };
    Source? current;
    Distribution[] dist = [];
    public Preferences(Dashboard window, PreferencePage initial = PreferencePage.General, Pane? pane = null) : base(L("settings"), 926, 706)
    {
        main = window; Owner = window; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        MinWidth = 785; MinHeight = 590; Brand(L("settings"));
        scope = pane;
        ReadDraft();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { if (!MenuPopup.Dismiss(this)) Close(); e.Handled = true; } };
        sources = window.Opt.Sources.Select(x => x with { }).ToList();
        days.Text = window.Opt.Days.ToString();
        hideAfter = window.Opt.HideAfter;
        language = window.Opt.Language;
        startPage = window.Opt.StartPage;
        disconnectAfter = window.Opt.DisconnectAfter;
        systemAlerts = window.Opt.SystemAlerts; onlyFailures = window.Opt.OnlyFailures;
        quietFrom = window.Opt.QuietFrom; quietTo = window.Opt.QuietTo;
        autoWsl.IsChecked = window.Opt.AutoWsl; autoSsh.IsChecked = window.Opt.AutoSsh;
        var bottom = Root.Add(H().M(0, 0, 18, 16), Dock.Bottom);
        bottom.HorizontalAlignment = HorizontalAlignment.Right;
        bottom.Add(B(L("cancel"), Close));
        bottom.Add(B(L("saveSettings"), () => Apply(false), "\uE73E", active: true).M(10));
        var left = new DockPanel { Width = 226 };
        Root.Add(Box(left, Design.Panel, 8, 13, BorderColor).M(15, 2, 0, 16), Dock.Left);
        foreach (var (tab, title, glyph) in new[] { (PreferencePage.General, L("general"), "\uE713"), (PreferencePage.Look, L("appearance"), "\uE790"), (PreferencePage.Fonts, L("fonts"), "\uE8D2"), (PreferencePage.Commands, L("commandList"), "\uE8FD"), (PreferencePage.About, L("about"), "\uE946") })
        {
            var button = left.Add(Sidebar(title, glyph, () => SelectPage(tab)).M(0, 0, 0, 4), Dock.Top);
            pages[tab] = button;
        }
        left.Add(Box(null, BorderColor, 0).M(5, 11, 5, 19), Dock.Top).Height = 1;
        left.Add(T(L("sources"), 14, Muted, true).M(12, 0, 0, 9), Dock.Top);
        Button add = null!;
        add = left.Add(B(L("addSource"), () => Choices(add,
            (L("localFolder"), () => Select(Add(new Source { Host = L("local", sources.Count + 1) }))),
            (L("distro"), () => ChooseWsl(add)),
            (L("sshServer"), () => ChooseSsh(add))), "\uE710", active: true).M(0, 8), Dock.Bottom);
        left.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list });
        editorScroll.Content = editor;
        Root.Add(Box(editorScroll, Design.Panel, 8, 24, BorderColor).M(12, 2, 15, 16));
        Closed += (_, _) => { lifetime.Cancel(); ApplyTheme(main.Opt.ColorMode, main.Opt.Accent); };
        add.IsEnabled = !main.DemoMode;
        SelectPage(initial);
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
        var choices = dist.Select(d => (d.Name + "  " + (d.Running ? L("distroRunning") : L("distroStopped")), (Action)(() => NewWsl(d.Name)))).ToList();
        choices.Add((L("manualDistro"), () => NewWsl("Ubuntu"))); Choices(b, choices.ToArray());
    }
    void ChooseSsh(Button b)
    {
        void AddHost(string hostName) => Select(Add(new Source { Type = "SSH", Host = hostName, Root = "~/.codex/sessions", Enabled = false, Interval = 15 }));
        var aliases = SshLogin.Aliases().Select(a => (a, (Action)(() => AddHost(a)))).ToList();
        aliases.Add((L("manualHost"), () => AddHost(""))); Choices(b, aliases.ToArray());
    }
    void General()
    {
        editor.Add(T(L("general"), 21, Paper, true).M(0, 0, 0, 4));
        void Option(string title, FrameworkElement control)
        {
            System.Windows.Automation.AutomationProperties.SetName(control, title);
            var line = editor.Add(new DockPanel { MinHeight = 50 });
            if (control is Button btn && btn.Background == C(Raised)) control.Width = 195;
            control.VerticalAlignment = VerticalAlignment.Center;
            line.Add(control, Dock.Right);
            var label = line.Add(T(title, 15).M(0, 6, 12, 6));
            label.TextWrapping = TextWrapping.Wrap;
            label.TextTrimming = TextTrimming.None;
            editor.Add(Box(null, BorderColor, 0)).Height = 1;
        }
        var selected = Locale.Languages.First(x => x.Code == language);
        var selector = Pick(selected.Name, Locale.Languages.Select(x => x.Name),
            name => language = Locale.Languages.First(x => x.Name == name).Code);
        Option(L("language"), selector);
        if (main.DemoMode) return;
        var starts = new Dictionary<string, string> { { L("monitor"), "monitor" }, { L("slurm"), "slurm" }, { L("performance"), "performance" } };
        Option(L("home"), Pick(starts.FirstOrDefault(x => x.Value == startPage).Key ?? L("monitor"), starts.Keys, x => startPage = starts[x]));
        Option(L("showWsl"), autoWsl);
        Option(L("showSsh"), autoSsh);
        var delays = new Dictionary<string, int> { { L("never"), 0 }, { L("sec15"), 15 }, { L("sec30"), 30 }, { L("min1"), 60 }, { L("min2"), 120 }, { L("min5"), 300 }, { L("min10"), 600 } };
        Option(L("collapseAfter"), Pick(delays.FirstOrDefault(x => x.Value == hideAfter).Key ?? L("min1"), delays.Keys, x => hideAfter = delays[x]));
        var idle = new Dictionary<string, int> { { L("immediately"), 0 }, { L("after5"), 300 }, { L("after15"), 900 }, { L("after30"), 1800 }, { L("manually"), -1 } };
        Option(L("disconnectAfter"), Pick(idle.FirstOrDefault(x => x.Value == disconnectAfter).Key ?? L("after5"), idle.Keys, x => disconnectAfter = idle[x]));
        if (main.Opt.Pinned.Count > 0)
        {
            Button release = null!;
            release = B(L("unpinAll"), () => { clearPins = true; release.Content = L("onSave"); release.IsEnabled = false; });
            Option(L("pins"), release);
        }
        editor.Add(T(L("watchOptions"),19,Paper,true).M(0,16,0,5));
        var notify = new CheckBox { IsChecked = systemAlerts };
        notify.Click += (_,_) => systemAlerts = notify.IsChecked == true;
        Option(L("systemAlerts"),notify);
        var failures = new CheckBox { IsChecked = onlyFailures };
        failures.Click += (_,_) => onlyFailures = failures.IsChecked == true;
        Option(L("failureAlerts"),failures);
        var hours = Enumerable.Range(0,24).Select(n => $"{n:00}:00").ToArray();
        var quiet = H();
        quiet.Add(Pick(hours[quietFrom], hours, x => quietFrom = Array.IndexOf(hours,x)));
        quiet.Add(T(" – ",14,Muted));
        quiet.Add(Pick(hours[quietTo], hours, x => quietTo = Array.IndexOf(hours,x)));
        Option(L("quietHours"),quiet);
        editor.Add(T(L("localHistory"), 19, Paper, true).M(0, 18, 0, 4));
        var retain = H(); retain.Add(days); retain.Add(T(L("days"), 14, Muted).M(9));
        Option(L("retention"), retain);
        Option(L("cacheOptions"), B(L("rebuild"), () => Apply(true), "\uE72C", L("rebuildHint")));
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
    void NewWsl(string name) => Select(Add(new Source { Type = "WSL", Host = name, Root = @"\\wsl.localhost\" + name + L("homePath"), Interval = 8, Enabled = false }));
    void Commit()
    {
        if (current == null) return;
        current.Host = host.Text.Trim(); current.Root = root.Text.Trim(); current.User = user.Text.Trim();
        current.Enabled = enabled.IsChecked == true; current.Interval = int.TryParse(rate.Text, out int n) ? Math.Clamp(n, 2, 300) : 8;
    }
    internal void ShowSource(string id)
    {
        if (sources.FirstOrDefault(s => s.Id == id) is { } source) Select(source);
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
            b.ToolTip = !x.Enabled ? L("disabled") : h?.Message;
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
        title.Add(T(s.Type == "SSH" ? L("remoteSessions") : s.Type == "WSL" ? L("wslFolder") : L("winSessions"), 17, Paper, true));
        void Label(string text) => editor.Add(T(text, 14, Muted).M(0, 13, 0, 6)).TextWrapping = TextWrapping.Wrap;
        Label(s.Type == "SSH" ? L("approvedHost") : s.Type == "WSL" ? L("distroName") : L("localAlias")); editor.Add(host);
        if (s.Type == "SSH") { Label(L("sshAccount")); editor.Add(user); }
        if (s.Type == "SSH")
        {
            var login = editor.Add(new DockPanel().M(0, 8));
            login.Add(B(L("credentials"), () => Credentials(s), "\uE72E"), Dock.Right);

        }
        Label(L("sessionDir")); var dir = editor.Add(new DockPanel());
        if (s.Type == "Windows") dir.Add(B(L("findCodex"), () =>
        {
            var finder = new CodexFinder(this, root.Text);
            if (finder.ShowDialog() == true) { root.Text = finder.Chosen; note.Text = ""; }
        }, "\uE721", active: true).M(6), Dock.Right);
        if (s.Type == "Windows") dir.Add(B(L("choose"), () => { var picker = new OpenFolderDialog(); if (picker.ShowDialog(this) == true) root.Text = picker.FolderName; }, "\uE8B7").M(6), Dock.Right);
        dir.Add(root);
        if (s.Type != "Windows")
        {
            var refresh = editor.Add(H().M(0, 12)); refresh.Add(T(L("refreshRate"), 12, Muted)); refresh.Add(rate.M(10, 0, 8)); refresh.Add(T(L("rateUnit"), 12, Muted));
        }
        root.ToolTip = s.Type switch { "SSH" => L("pythonHint"), "WSL" => L("linuxHint"), _ => L("sessionsHint") };
        var controls = editor.Add(new WrapPanel().M(0, 17));
        controls.Add(B(s.Type == "SSH" ? L("testConnection") : L("checkSourceNow"), Test, "\uE9D9", active: true));
        controls.Add(B(L("removeSource"), () => { sources.Remove(s); Select(sources.FirstOrDefault()); }, "\uE738", L("removeSourceHint")).M(12));
        var state = main.Engine.Health.GetValueOrDefault(s.Id);
        note.Text = state == null ? L("unchecked") : L("sourceInfo", state.Message, state.Files, state.Events, state.Last);
        note.TextWrapping = TextWrapping.Wrap; editor.Add(note.M(0, 14));
    }
    async void Credentials(Source selected)
    {
        Commit();
        try
        {
            var target = await SshLogin.Resolve(selected, lifetime.Token);
            if (lifetime.IsCancellationRequested || selected != current) return;
            var win = new DialogWindow(L("sshCredentials"), 590, 352) { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize };
            win.Brand(L("sshCredentials"));
            var body = win.Root.Add(new StackPanel().M(24, 10, 24, 10));
            body.Add(T(target.User + "  ·  " + selected.Host, 16, Paper, true));
            var description = body.Add(T(WindowsVault.Exists(target.Key) ? L("savedCredential") : L("winVault"), 14, Muted).M(0, 12));
            description.TextWrapping = TextWrapping.Wrap;
            var pass = body.Add(new PasswordBox { Background = C(Raised), Foreground = C(Paper), BorderBrush = C(BorderColor), Height = 38, Padding = new(8, 5, 8, 5), FontSize = 16, MaxLength = 1200 }.M(0, 14, 0, 16));
            Editor(pass);
            var controls = body.Add(new WrapPanel());
            controls.Add(B(L("savePassword"), () =>
            {
                if (pass.Password.Length == 0) { description.Text = L("enterPassword"); return; }
                try { WindowsVault.Save(target.Key, target.User, pass.Password); pass.Clear(); note.Text = L("savedPassword"); win.Close(); }
                catch { description.Text = L("saveFailedVault"); }
            }, active: true));
            if (WindowsVault.Exists(target.Key)) controls.Add(B(L("removeCredentials"), () =>
            {
                if (!Prompt(win, L("removeCredentialsConfirm"), L("removeCredentials"))) return;
                try { WindowsVault.Forget(target.Key); note.Text = L("removedCredentials"); win.Close(); } catch { description.Text = L("cannotRemove"); }
            }).M(12));
            win.ShowDialog();
        }
        catch { note.Text = L("enterHost"); }
    }
    async void Test()
    {
        Commit(); if (current == null) return;
        var source = current with { }; note.Text = L("testing");
        try
        {
            var transport = Engine.Open(source);
            using var connection = transport as IDisposable;
            var files = await Task.Run(() => transport.List(lifetime.Token));
            if (current?.Id != source.Id) return;
            if (files.Count == 0) { note.Text = L("readableEmpty"); return; }
            var file = files.MaxBy(x => x.Modified)!;
            var bytes = await Task.Run(() => transport.Read(file.Path, 0, (int)Math.Min(1024 * 1024, file.Size), lifetime.Token));
            var c = new Cursor(); int start = 0;
            for (int i = 0; i < bytes.Length; i++) if (bytes[i] == '\n') { Parser.Parse(bytes.AsMemory(start, i - start), c, file.Modified); start = i + 1; if (c.Valid > 0) break; }
            if (current?.Id == source.Id) note.Text = (c.Valid > 0 ? L("passed") : file.Size == 0 ? L("emptyEvents") : L("badSample")) + "    " + L("sessionCount", files.Count, file.Modified.ToLocalTime().ToString("g", Locale.Culture));
        }
        catch (DirectoryNotFoundException) when (source.Type == "SSH") { note.Text = L("sshNoSessions"); }
        catch (Exception e) { if (current?.Id == source.Id) note.Text = Collector.Error(e); }
    }
    async void Apply(bool clean)
    {
        Commit();
        if (sources.Any(s => s.Enabled && (s.Root == "" || s.Root.Contains('<') && s.Type != "SSH" || s.Type == "SSH" && !Remote.Valid(s) || s.Type == "WSL" && s.Host == ""))) { note.Text = L("invalidSource"); return; }
        if (clean && !Prompt(this, L("confirmRebuild"), L("rebuild"))) return;
        foreach (var s in sources)
        {
            var old = main.Opt.Sources.Find(x => x.Id == s.Id);
            if (old != null && (old.Root != s.Root || old.Host != s.Host || old.User != s.User)) s.Id = Guid.NewGuid().ToString("N");
        }
        var previous = main.Opt;
        main.Opt = previous.EditableCopy();
        SaveDraft();
        main.Opt.Language = language;
        main.Opt.AutoWsl = autoWsl.IsChecked == true;
        main.Opt.AutoSsh = autoSsh.IsChecked == true;
        main.Opt.HideAfter = hideAfter;
        main.Opt.StartPage = startPage;
        main.Opt.DisconnectAfter = disconnectAfter;
        main.Opt.OnlyFailures = onlyFailures; main.Opt.SystemAlerts = systemAlerts;
        main.Opt.QuietFrom = quietFrom; main.Opt.QuietTo = quietTo;
        if (clearPins) main.Opt.Pinned.Clear();
        main.Opt.Pinned.RemoveAll(x => !Activity.Enabled(main.Opt, x));
        bool changed = !main.DemoMode && !main.Opt.Sources.SequenceEqual(sources);
        int oldDays = main.Opt.Days;
        main.Opt.Sources = sources;
        main.Opt.Days = int.TryParse(days.Text, out int n) ? Math.Clamp(n, 1, 3650) : 90;
        if (!main.TrySave())
        {
            main.Opt = previous;
            Prompt(this, L("saveFailed"), confirm:false);
            return;
        }
        main.ChangeLanguage(language);
        ApplyDraft(previous.ShowImportance != draftImportance);
        IsEnabled = false;
        try { if (clean || changed || oldDays != main.Opt.Days) await main.Restart(clean || main.Opt.Days > oldDays); else main.ApplyDisplay(); Close(); } catch { IsEnabled = true; note.Text = L("indexBusy"); }
    }
}
