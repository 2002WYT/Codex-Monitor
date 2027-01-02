using System.Windows.Automation;

namespace CodexMonitor;

public static partial class Verification
{
    // Runs in the isolated --check-locales instance. All screenshots use synthetic records.
    static async Task CheckLanguages(Dashboard win, string folder)
    {
        win.Opt.Sources[0].Root = @"%USERPROFILE%\.codex\sessions";
        var directory = Directory.CreateDirectory(Path.Combine(folder, "languages")).FullName;
        string path = Path.Combine(directory, "report.txt");
        var notes = new List<string>();
        void Require(bool condition, string context)
        {
            if (!condition) throw new Exception(Locale.Code + " / " + context);
        }
        async Task Inspect(FrameworkElement view, string name, bool capture = true)
        {
            await view.Dispatcher.InvokeAsync(view.UpdateLayout, DispatcherPriority.ContextIdle);
            await Task.Delay(50);
            if (capture) Probe.Capture(view, Path.Combine(directory, Locale.Code + "-" + name + ".png"));
            bool IsLabel(string value) => value is "GitHub Releases" or "GitHub Issues" or "2002WYT/Codex-Monitor" or "Codex Monitor" || Locale.Get(Locale.Code).Items.Values.Contains(value);
            foreach (var t in Controls<TextBlock>(view).Where(t => t.IsVisible && t.Text.Length > 0 && t.Text.Length < 150))
            {
                if (t.TextWrapping != TextWrapping.NoWrap || t.Text.Contains('\n') || t.FontFamily == Symbols) continue;
                double natural = new FormattedText(t.Text, Locale.Culture, FlowDirection.LeftToRight,
                    new Typeface(t.FontFamily, t.FontStyle, t.FontWeight, t.FontStretch), t.FontSize, Brushes.Black,
                    VisualTreeHelper.GetDpi(t).PixelsPerDip).Width;
                var bounds = t.TransformToAncestor(view).TransformBounds(new Rect(t.RenderSize));
                if (bounds.Right > view.ActualWidth + 2 && !name.Contains("picker") && IsLabel(t.Text))
                    notes.Add($"{Locale.Code}/{name}  beyond right edge  {bounds.Right:0} / {view.ActualWidth:0}  {t.Text}");
                if (natural > t.ActualWidth + Math.Max(6, .08 * natural) && IsLabel(t.Text))
                    notes.Add($"{Locale.Code}/{name}  {t.ActualWidth:0} / {natural:0}  {t.Text}");
            }
        }
        async Task PickLanguage(string name, bool save)
        {
            var pref = new Preferences(win);
            pref.Show(); await Task.Delay(95);
            var language = ButtonNamed(pref, L("language"));
            await Press(language);
            var list = PresentationSource.CurrentSources.Cast<PresentationSource>().Select(s => s.RootVisual)
                .OfType<FrameworkElement>().FirstOrDefault(e => e is not Window && e.IsVisible && VisualText(e).Contains("English"))
                ?? throw new Exception("language picker did not open");
            foreach (var option in Locale.Languages) _ = ButtonNamed(list, option.Name);
            if (!save) await Inspect(list, "picker");
            await Press(ButtonNamed(list, name));
            Require(VisualText(language).Contains(name), "language preview");
            await Press(ButtonNamed(pref, save ? L("saveSettings") : L("cancel")));
            Require(!pref.IsVisible, "settings did not close");
        }
        await Task.Delay(190);
        Require(VisualText(win).Contains("Settings") && win.Opt.Language == "en", "first run must be English");
        Require(Options.RestoreSettings("{}").Language == "en" && Options.RestoreSettings("{\"Language\":\"xx\"}").Language == "en" &&
            Options.RestoreSettings("{\"Language\":null}").Language == "en", "legacy and unknown language fallback");
        var baseline = Locale.Get("en").Items;
        var oldHealth = new Health(false, Locale.Join(L("invalidPath"), " · ", L("retry", 10)));
        var engine = win.Engine;
        await PickLanguage("日本語", false);
        Require(Locale.Code == "en" && win.Opt.Language == "en", "cancel must discard changes");
        var raw = new string("Settings".AsSpan());
        var terminal = new Terminal(win, null, "");
        terminal.Show();
        var pathField = Controls<TextBox>(terminal).First();
        pathField.Text = raw;
        var order = Locale.Languages.Skip(1).Append(Locale.Languages[0]).ToArray();
        foreach (var (code, name) in order)
        {
            await PickLanguage(name, true);
            Require(win.Opt.Language == code && Locale.Code == code, "selection " + code);
            Require(ReferenceEquals(engine, win.Engine), "language switch restarted collection");
            Require(Options.RestoreSettings(JsonSerializer.Serialize(win.Opt)).Language == code, "language persistence");
            Require(oldHealth.Message == L("invalidPath") + " · " + L("retry", 10), "existing error was not translated");
            Require(Locale.Resolve(raw) == raw && pathField.Text == raw, "user input changed");
            Require(!Locale.RouteLabel("Windows → WSL · 默认发行版").Contains("默认发行版") || code == "zh-CN", "WSL placeholder");
            Require(terminal.Title == L("terminalLive") && VisualText(terminal).Contains(L("pickFile")), "open terminal");
            Require(VisualText(win).Contains(L("settings")) && VisualText(win).Contains(L("performance")), "main labels");
            _ = ButtonNamed(win, L("history"));
            _ = ButtonNamed(win, L("view"));
            _ = ButtonNamed(terminal, L("pauseTail"));
            var translations = Locale.Get(code).Items;
            Require(baseline.Keys.ToHashSet().SetEquals(translations.Keys), "catalog keys");
            foreach (var (key, value) in translations)
            {
                static string Slots(string template) => string.Join(",", Regex.Matches(template, @"\{(\d+)").Select(m => m.Groups[1].Value).Order());
                Require(!string.IsNullOrWhiteSpace(value) && !value.Contains('\uFFFD') && Slots(value) == Slots(baseline[key]), "invalid translation " + key);
                var spec = System.Text.CompositeFormat.Parse(value);
                if (spec.MinimumArgumentCount > 0)
                {
                    object?[] args = [1, 2, 3, 4];
                    if (key == "uptime") args[1] = TimeSpan.FromHours(27);
                    if (key == "folderStats") args[2] = DateTime.Now;
                    if (key == "sourceInfo") args[3] = DateTime.Now;
                    if (key == "timeCode") args[0] = DateTime.Now;
                    if (key == "following") args[1] = DateTime.Now;
                    _ = L(key, args);
                }
            }
            var pref = new Preferences(win); pref.Show();
            await Inspect(pref, "general");
            Require(VisualText(pref).Contains(name), "selected language in preferences");
            if (code is "de" or "fr" or "es" or "en")
            {
                pref.Width = pref.MinWidth; pref.Height = pref.MinHeight;
                await Inspect(pref, "general-small");
            }
            foreach (var page in new[] { PreferencePage.Look, PreferencePage.Fonts, PreferencePage.Commands, PreferencePage.About })
            {
                pref.SelectPage(page); await Inspect(pref, page.ToString());
                if (page == PreferencePage.About)
                {
                    _ = ButtonNamed(pref, L("checkUpdates"));
                    _ = ButtonNamed(pref, "GitHub Releases");
                }
            }
            await Press(ButtonNamed(pref, "Windows"));
            await Inspect(pref, "source");
            pref.Close();
            var server = new ServerEditor(win, null, [], true); server.Show();
            await Inspect(server, "add-server");
            _ = ButtonNamed(server, L("pickFile"));
            Require(VisualText(server).Contains(L("identityFile")), "SSH key selection");
            server.Close();
            var keyCheck = new HostKeyDialog(win, "Research Cluster",
                new("[login.example.org]:2222", "ED25519", "SHA256:ZMwHfWuNtis4jUmEJk8NDr7pHA1IoIV5yF6CmaB0Mew"));
            keyCheck.Show();
            await Inspect(keyCheck, "verify-host");
            Require(ButtonNamed(keyCheck, L("cancel")).IsCancel && !ButtonNamed(keyCheck, L("trustHost")).IsDefault, "unsafe default action");
            Require(ButtonNamed(keyCheck, L("copyFingerprint")).IsVisible && Controls<TextBlock>(keyCheck)
                .Any(t => t.Text.StartsWith("SHA256:") && t.TextTrimming == TextTrimming.None && t.IsVisible), "full fingerprint");
            keyCheck.Close();
            pathField.ContextMenu!.PlacementTarget = pathField;
            pathField.ContextMenu.IsOpen = true;
            await Task.Delay(75);
            Require(pathField.ContextMenu.Items.Count == 6 && Controls<TextBlock>(pathField.ContextMenu).Any(t => t.Text == L("copy")), "edit context menu");
            if (code is "fr" or "en") await Inspect(pathField.ContextMenu, "edit-menu");
            pathField.ContextMenu.IsOpen = false;
            await Inspect(terminal, "terminal", code is "de" or "fr" or "zh-CN");
            File.WriteAllLines(path, notes);
        }
        terminal.Close();
        win.SetDemo(true); win.Width = 1120; win.Height = 770;
        await Task.Delay(170);
        Require(!win.Opt.ShowImportance && !Controls<ImportanceLabel>(win).Any(), "importance must start disabled");
        win.ChangeLanguage("zh-CN");
        await Inspect(win, "monitor-default");
        win.Opt.ShowImportance = true;
        win.SetImportance(null);
        win.AppearanceChanged();
        win.OpenResources();
        await Task.Delay(140);
        var farm = Find<ResourcesView>(win)!;
        var table = Find<ListBox>(farm)!;
        var first = table.Items.OfType<AllocationRow>().First(x => x.Job.Running);
        var watch = first.Server;
        farm.Inspect(first);
        var sample = win.Panes["Windows"].Rows.Last().Job;
        var detail = new Detail(win, sample, "Windows");
        detail.Show();
        foreach (var (code, _) in order)
        {
            win.ChangeLanguage(code); win.ApplyDisplay();
            if (code is "de" or "fr" or "es" or "en")
            {
                win.Width = win.MinWidth; win.Height = 600;
                detail.Width = 635;
                await Inspect(win, "steps-small");
                await Inspect(detail, "detail-small");
                win.Width = 1120; win.Height = 770; detail.Width = 910;
            }
            await Inspect(win, "steps");
            Require(farm.CurrentWatch == watch && VisualText(farm).Contains(L("steps")), "job selection changed");
            Require(detail.Title == L("commandDetails") && VisualText(detail).Contains(L("copyCommand")), "open command details");
            await Inspect(detail, "detail");
            await Press(Controls<Button>(farm).First(b => b.IsVisible && AutomationProperties.GetName(b) == L("compute")));
            await Inspect(win, "nodes");
            Require(VisualText(farm).Contains(L("partition")), "compute heading");
            farm.Back(); farm.Back();
            await Inspect(win, "jobs");
            Require(VisualText(farm).Contains(L("jobName")) && VisualText(farm).Contains(L("running")), "job table labels");
            await Press(ButtonNamed(farm,L("storageSpace")));
            await Inspect(win, "storage", code is "zh-CN" or "en");
            Require(VisualText(farm).Contains(L("personalQuota")) && VisualText(farm).Contains(L("projectQuota")), "storage labels");
            win.Width = 800; win.Height = 590;
            await Inspect(win, "storage-small", code is "de" or "fr" or "es" or "en");
            await Press(ButtonNamed(farm,L("queue")));
            await Inspect(win, "jobs-small", code is "de" or "fr" or "es" or "en");
            farm.Filter(L("priority"));
            Require(table.Items.Count == 1, "localized Slurm reason filter");
            farm.Filter("");
            win.Switch(false);
            await Inspect(win, "monitor-small", code is "de" or "fr" or "es" or "en");
            win.Width = 1120; win.Height = 770;
            await Inspect(win, "monitor");
            string expected = CommandGuide.Explain("git status --short", code)!.Display;
            var git = Controls<JobRow>(win.Panes["Windows"]).First(r => r.DataContext is Row x && x.Job.Command.StartsWith("git status"));
            Require(git.CommandButton?.ToolTip is string hint && hint.Contains(expected), "localized hover");
            Require(VisualText(detail).Contains(CommandGuide.Explain(sample.Command, code)!.Display), "translated open explanation");
            win.Opt.GuideMode = "always";
            foreach (var panel in win.Panes.Values) panel.UpdateAppearance();
            await Inspect(win,"explanations");
            Require(VisualText(win).Contains(expected), "localized inline explanation");
            win.Opt.GuideMode = "hover";
            foreach (var panel in win.Panes.Values) panel.UpdateAppearance();
            var marks = Controls<ImportanceLabel>(win).Where(b => b.IsVisible).ToArray();
            var ranks = marks.Select(b => ((TextBlock)b.Child).Text).ToHashSet();
            Require(ranks.SetEquals([L("rankLow"), L("rankNormal"), L("rankHigh")]) &&
                marks.All(b => b.ToolTip is string hint && hint.Length > 0 && b.ActualHeight >= b.Child.RenderSize.Height),
                "localized importance labels and reasons");
            if (code == "zh-CN")
            {
                ApplyTheme("light", win.Opt.Accent);
                await Inspect(win, "monitor-light");
                ApplyTheme(win.Opt.ColorMode, win.Opt.Accent);
            }
            win.Switch(true);
            await Inspect(win, "history");
            win.OpenPerformance();
            await Inspect(win, "performance");
            win.Width = 800; win.Height = 590;
            await Inspect(win, "performance-small", code is "de" or "fr" or "es" or "en");
            win.Width = 1120; win.Height = 770;
            var perf = Find<PerformancePage>(win)!;
            _ = ButtonNamed(perf, L("network"));
            perf.Go("网络");
            await Inspect(win, "network", code is "de" or "fr" or "zh-CN");
            perf.Back(); win.OpenResources();
            farm.Inspect(table.Items.OfType<AllocationRow>().First(x => x.Job.Running));
            File.WriteAllLines(path, notes);
        }
        detail.Close();
        win.ChangeLanguage("fr");
        win.ExitDemo();
        Require(Locale.Code == "fr" && win.Opt.Language == "fr", "language selection lost on leaving demo");
        win.ChangeLanguage("en");
        if (notes.Count > 0) throw new Exception("clipped labels, see languages/report.txt");
        notes.Insert(0, $"PASS {Locale.Languages.Length} languages, {baseline.Count} entries each, fallback, cancel, persistence, live windows, Slurm selection and localized filters");
        File.WriteAllLines(path, notes);
    }
}
