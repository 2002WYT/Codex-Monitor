namespace CodexMonitor;
public static partial class Verification
{
    public static async Task Run(Dashboard win, string scenario)
    {
        string folder = Path.GetFullPath("evidence"); Directory.CreateDirectory(folder);
        async Task Capture(FrameworkElement w, string name)
        {
            await Task.Delay(450); Probe.Capture(w, Path.Combine(folder, name + ".png"));
        }
        if (scenario == "stress") { await Stress(win, folder); return; }
        if (scenario == "frames") { await CheckFrames(win, folder); return; }
        if (scenario == "locales") { await CheckLanguages(win, folder); return; }
        if (scenario == "ui") { await Interface(win, folder); return; }
        if (scenario == "storage") { await CheckStorage(win, folder); return; }
        if (scenario == "remote-ui") { await RemoteUi(win, folder); return; }
        if (scenario == "update")
        {
            var pref = new Preferences(win, PreferencePage.About); pref.Show(); await Task.Delay(300);
            await Press(ButtonNamed(pref, L("checkUpdates")));
            for (int t = 0; t < 150 && VisualText(pref).Contains(L("checking")); t++) await Task.Delay(100);
            await Capture(pref, "release-check");
            bool ok = VisualText(pref).Contains(L("currentVersion"));
            pref.Close();
            if (!ok) throw new Exception("manual GitHub release query");
            File.WriteAllText(Path.Combine(folder, "release-check.txt"), "PASS About button found " + ProductInfo.DisplayVersion + " on GitHub Releases");
            return;
        }
        if (scenario == "budget") { await Cost(win, folder); return; }
        if (scenario == "terminal")
        {
            Directory.CreateDirectory(StressFolder);
            string file = Path.Combine(StressFolder, "solver-demo.out");
            using var stream = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
            var terminal = new Terminal(win, null, ""); terminal.Show();
            await Task.Delay(250);
            terminal.WatchFile(file);
            List<string> ticks = [];
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 12; i++)
            {
                var start = sw.ElapsedMilliseconds;
                var line = $"{i,3} KSP Residual norm {Math.Pow(0.27, i) * (i % 3 == 0 ? 1.6 : 1):E8}";
                var bytes = Encoding.UTF8.GetBytes(line + "\n"); stream.Write(bytes); stream.Flush(true);
                while (terminal.LineCount != i + 1 && sw.ElapsedMilliseconds - start < 2600) await Task.Delay(30);
                await terminal.Dispatcher.InvokeAsync(() => terminal.UpdateLayout(), DispatcherPriority.ContextIdle);
                if (terminal.LineCount != i + 1 || !VisualText(terminal).Contains(line.Trim())) throw new Exception("tail");
                ticks.Add($"line {i + 1}: {sw.ElapsedMilliseconds - start} ms from append to visible control");
                await Task.Delay((int)Math.Max(1, start + 1000 - sw.ElapsedMilliseconds));
            }
            if (terminal.Points != 12) throw new Exception("plot");
            await Capture(terminal, "terminal-demo");
            stream.Position = 0;
            var replace = Encoding.UTF8.GetBytes("  0 KSP Residual norm 1.0 " + new string(' ', (int)stream.Length) + "\n");
            stream.Write(replace); stream.Flush(true);
            await Task.Delay(850);
            if (terminal.LineCount != 1 || terminal.Points != 1 || Find<Trend>(terminal)?.IsVisible == true) throw new Exception("log rewrite retained stale output");
            stream.Write(Encoding.UTF8.GetBytes("1 KSP Residual norm 0.5\n0 KSP Residual norm 1.0\n")); stream.Flush(true);
            await Task.Delay(850);
            if (terminal.Points != 1 || Find<Trend>(terminal)?.IsVisible == true) throw new Exception("old chart after restart");
            stream.Write(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(1, 18000).Select(i => $"{i}\n")))); stream.Flush(true);
            await Task.Delay(1100);
            if (terminal.LineCount != 5000 || !VisualText(terminal).Contains("18000")) throw new Exception("burst tail");
            terminal.Close();
            ticks.Add("PASS 12 live flushed lines and 12 parsed PETSc residual samples / same-file rewrite / plot reset / 18000 lines buffered to last 5000");
            File.WriteAllLines(Path.Combine(folder, "terminal.txt"), ticks);
            return;
        }
        if (scenario == "demo")
        {
            async Task SetLabels(bool value, bool save)
            {
                var settings = new Preferences(win, PreferencePage.Commands);
                settings.Show(); await Task.Delay(130);
                var toggle = Controls<CheckBox>(settings).Single(c =>
                    System.Windows.Automation.AutomationProperties.GetName(c) == L("showImportance"));
                if (toggle.IsChecked != win.Opt.ShowImportance) throw new Exception("importance setting did not load");
                toggle.IsChecked = value;
                await Task.Delay(80);
                if (Controls<ImportanceLabel>(settings).Any() != value) throw new Exception("importance preview");
                if (!save) Probe.Capture(settings, Path.Combine(folder, "list-importance.png"));
                await Press(ButtonNamed(settings, L(save ? "saveSettings" : "cancel")));
                await Task.Delay(110);
                if (settings.IsVisible) throw new Exception("importance settings stayed open");
            }
            void CheckLabels(bool enabled)
            {
                if (win.Opt.ShowImportance != enabled || Controls<Button>(win).Any(b => b.IsVisible &&
                    System.Windows.Automation.AutomationProperties.GetName(b) == L("importance")) != enabled ||
                    Controls<ImportanceLabel>(win).Any(mark => mark.IsVisible) != enabled ||
                    Options.RestoreSettings(JsonSerializer.Serialize(win.Opt)).ShowImportance != enabled)
                    throw new Exception("importance visibility or persistence");
            }
            await Capture(win, "demo");
            win.ChangeLanguage("zh-CN");
            if (!win.Opt.ShowExplanations || win.Opt.GuideMode != "hover") throw new Exception("default explanations");
            foreach (var (mode, key) in new[] { ("hover", "guideHover"), ("always", "guideAlways"), ("off", ""), ("hover","guideHover") })
            {
                var settings = new Preferences(win, PreferencePage.Commands);
                settings.Show(); await Task.Delay(160);
                var toggle = Controls<CheckBox>(settings).Single(c =>
                    System.Windows.Automation.AutomationProperties.GetName(c) == L("commandGuide"));
                toggle.IsChecked = mode != "off";
                if (mode != "off")
                {
                    await Task.Delay(80);
                    await Press(ButtonNamed(settings, L("guideDisplay")));
                    var choicesRoot = ChoicesWindow("guideAlways") ?? throw new Exception("guide menu");
                    await Press(ButtonNamed(choicesRoot, L(key)));
                }
                if (mode == "always") await Capture(settings, "guide-settings");
                await Press(ButtonNamed(settings, L("saveSettings")));
                await Task.Delay(200);
                var restoredGuide = Options.RestoreSettings(JsonSerializer.Serialize(win.Opt));
                if (restoredGuide.ShowExplanations != (mode != "off") || restoredGuide.ShowExplanations && restoredGuide.GuideMode != mode)
                    throw new Exception("guide save");
                var guideRow = Controls<JobRow>(win.Panes["Windows"]).First(r => r.DataContext is Row x && x.Job.Command.StartsWith("git status"));
                var hover = guideRow.CommandButton!.ToolTip?.ToString() ?? "";
                var cmd = ((Row)guideRow.DataContext).Job;
                string stamp = "Windows  ·  " + cmd.Start.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                if (hover != (mode == "hover" ? cmd.Guide!.Display + "\n" + stamp : stamp))
                    throw new Exception("Unexpected command hover metadata");
                if (hover.Contains("工作区") != (mode == "hover") || VisualText(guideRow).Contains("工作区") != (mode == "always"))
                    throw new Exception("guide visibility");
                if (mode == "always")
                {
                    await Capture(win, "guide-preview");
                    var binary = win.Panes["SSH · gpu01"].Rows.Single(x => x.Job.Command.Contains("./stencil")).Job;
                    var explanation = new Detail(win,binary,"SSH · gpu01");
                    explanation.Show();
                    await Task.Delay(240);
                    await Press(ButtonNamed(explanation,L("guideSteps")));
                    if (!VisualText(explanation).Contains("4096") || !VisualText(explanation).Contains("运行当前目录下的程序 stencil"))
                        throw new Exception("local executable explanation");
                    await Capture(explanation, "guide-executable");
                    await Press(ButtonNamed(explanation,L("guideClose")));
                    explanation.Close();
                }
            }
            win.ChangeLanguage("en");
            CheckLabels(false);
            await SetLabels(true, false);
            CheckLabels(false);
            await SetLabels(true, true);
            CheckLabels(true);
            await Press(ButtonNamed(win, L("importance")));
            var levels = ChoicesWindow("priorityHigh") ?? throw new Exception("importance menu");
            Probe.Capture(levels, Path.Combine(folder, "importance-menu.png"));
            await Press(ButtonNamed(levels, L("priorityHigh")));
            win.Switch(true);
            await Task.Delay(200);
            var records = win.Panes["全部环境"].Rows;
            int total = 0;
            foreach (var level in new[] { Importance.High, Importance.Normal, Importance.Low })
            {
                win.SetImportance(level);
                await Task.Delay(80);
                if (records.Count == 0 || records.Any(row => row.Job.Importance != level)) throw new Exception("importance filter");
                total += records.Count;
            }
            await SetLabels(false, true);
            CheckLabels(false);
            if (win.Priority != null) throw new Exception("hidden importance filter");
            if (records.Count != total || total != Demo.Replay().Length) throw new Exception("importance reset");
            win.Switch(false);
            win.Width = 1096;
            await Task.Delay(200);
            win.ShowPanelPicker(false);
            var picker = win.ActiveFlyout ?? throw new InvalidOperationException("server popup missing");
            await Task.Delay(250);
            if (picker.Child is not FrameworkElement chooser) throw new Exception("picker");
            await Capture(chooser, "servers-demo");
            var search = Find<TextBox>(chooser) ?? throw new InvalidOperationException("search box");
            var choices = Find<ListBox>(chooser) ?? throw new InvalidOperationException("server list");
            search.Text = "gpu";
            if (choices.Items.Count != 1) throw new Exception("server query");
            picker.IsOpen = false;
            win.LayoutMenu();
            await Task.Delay(200);
            if (win.ActiveFlyout?.Child is not FrameworkElement flyout) throw new Exception("view menu");
            await Capture(flyout, "view-menu");
            if (win.ActiveFlyout != null) win.ActiveFlyout.IsOpen = false;
            var example = win.Panes["Windows"];
            var element = example.List.ItemContainerGenerator.ContainerFromIndex(0);
            var row = Find<JobRow>(element) ?? throw new Exception("command row");
            void Click(Button? button) { if (button == null) throw new Exception("control unavailable"); button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
            Click(row.Arrow);
            await Task.Delay(300);
            if (!example.Expanded(example.Rows[0].Job.Key) || Application.Current.Windows.OfType<Detail>().Any()) throw new Exception("expand");
            var beforeSelection = row.CommandButton?.ToolTip as string;
            Click(row.CommandButton);
            if (beforeSelection == null || beforeSelection != row.CommandButton?.ToolTip as string)
                throw new Exception("Command hover changed after selection");
            if (row.CommandText?.TextDecorations?.Count != 1 || Application.Current.Windows.OfType<Detail>().Any()) throw new Exception("selection");
            row.CommandButton!.Focus();
            foreach (var mods in new[] { ModifierKeys.Control, ModifierKeys.Control | ModifierKeys.Shift })
            {
                Task<string>? copied = null;
                if (!example.CopySelected(Key.C, mods, (_, read) => copied = read()) || copied == null) throw new Exception("selection copy shortcut");
                var expected = await example.Read(example.Rows[0].Job);
                if (await copied != (mods == ModifierKeys.Control ? expected.Command : expected.Text)) throw new Exception("wrong clipboard source");
            }
            if (example.CopySelected(Key.C, ModifierKeys.None, (_, _) => { })) throw new Exception("plain C handled as copy");
            await Capture(win, "inline-demo");
            Click(row.CommandButton);
            await Task.Delay(180);
            var opened = Application.Current.Windows.OfType<Detail>().Single();
            opened.Close();
            Click(row.Arrow);
            if (example.Expanded(example.Rows[0].Job.Key)) throw new Exception("collapse");
            var saved = example.Rows.Select(x => x.Job).ToArray();
            var running = new Job { Key = "expire", Command = "wait", Status = Phase.Running, Updated = DateTimeOffset.Now, Start = DateTimeOffset.Now, Revision = 999 };
            example.Render([running]); example.Render([running.AsOf(running.Updated + Activity.SignalLifetime)]);
            if (!example.Rows.Single().Job.Unconfirmed) throw new Exception("expired row kept running");
            example.Render(saved);
            win.OpenResources();
            await Capture(win, "slurm-demo");
            var farm = Find<ResourcesView>(win) ?? throw new Exception("resource view");
            var table = Find<ListBox>(farm) ?? throw new Exception("job table");
            var allocation = table.Items.OfType<AllocationRow>().First(x => x.Job.Running);
            var server = allocation.Server;
            var current = server.Last!;
            var previous = table.ItemsSource;
            farm.Changed(server);
            if (previous != table.ItemsSource) throw new Exception("node samples reset the job table");
            server.History[^1] = current with { Scheduler = "队列查询失败" };
            farm.Filter("solve"); farm.Filter("");
            if (!VisualText(farm).Contains(L("running") + "  0")) throw new Exception("stale queue counted as running");
            server.History[^1] = current;
            farm.Filter(L("priority"));
            if (table.Items.Count != 1) throw new Exception("pending reason not searchable");
            farm.Filter("");
            farm.Inspect(allocation);
            await Capture(win, "steps-demo");
            await Press(ButtonNamed(farm, L("watchJob")));
            await Press(ButtonNamed(farm, L("unwatchJob")));
            await Press(Controls<Button>(farm).First(b => b.IsVisible && System.Windows.Automation.AutomationProperties.GetName(b) == L("compute")));
            await Capture(win, "assigned-demo");
            if (!VisualText(farm).Contains("node01") || VisualText(farm).Contains("node03")) throw new Exception("job nodes");
            farm.Back(); await Task.Delay(180);
            farm.Back();
            Click(ButtonNamed(farm, L("allJobs")));
            if (!table.Items.OfType<AllocationRow>().All(a => a.ShowServer)) throw new Exception("aggregate host");
            farm.Inspect(table.Items.OfType<AllocationRow>().First());
            farm.Back();
            if (!table.Items.OfType<AllocationRow>().All(a => a.ShowServer)) throw new Exception("lost aggregate scope on back");
            Click(ButtonNamed(farm, "cluster-demo"));
            farm.ExampleMetrics();
            await Capture(win, "node-demo");
            await Press(ButtonNamed(farm,L("storageSpace")));
            ApplyTheme("light","mint"); await Capture(win,"storage-light"); ApplyTheme("dark","mint");
            win.OpenPerformance(); await Capture(win, "performance-demo");
            var perf = Find<PerformancePage>(win)!;
            perf.Go("网络"); await Task.Delay(180);
            var samplePlot = Find<PerformancePlot>(perf)!;
            var labels = VisualText(perf); samplePlot.InspectAt(samplePlot.ActualWidth * .48);
            await Capture(win, "hover-demo");
            if (labels != VisualText(perf)) throw new Exception("network name overwritten");
            perf.Go("CPU"); await Capture(win, "cores-demo");
            perf.Go("总览");
            win.Width = 800; win.Height = 550;
            await Capture(win, "performance-small");
            win.Width = 1096; win.Height = 846;
            win.Switch(false);
            await Capture(win, "medium-demo");
            win.Width = 850; win.Height = 670;
            await Capture(win, "narrow-demo");
            win.Width = 1360; win.Height = 960;
            var panel = win.Panes.Values.First();
            panel.TogglePause(); panel.FontBy(1);
            win.Detach(panel);
            await Capture(win.Detached[panel.Key], "float-demo");
            var rect = win.Detached[panel.Key].SaveRect();
            HoverHint.Show(panel.FontAnchor, "浮窗提示测试");
            if (!HoverHint.Showing) throw new InvalidOperationException("tooltip did not open");
            win.Detach(panel);
            if (HoverHint.Showing) throw new InvalidOperationException("tooltip survived window close");
            if (win.Detached.Count != 0 || panel.Parent is not Grid) throw new Exception("merge");
            win.Detach(panel); var w = win.Detached[panel.Key];
            w.Restore(new Bounds(-80000, -80000, 550, 400)); w.Recover(); await Task.Delay(200);
            if (w.Left < -50000 || !panel.Paused || panel.Size != 17) throw new Exception("recover");
            win.MergeAll(); panel.TogglePause();
            win.Zoom(panel); await Task.Delay(200); win.Zoom(panel);
            var detail = new Detail(win, panel.Rows.Last().Job, panel.Key); detail.Show(); await Capture(detail, "detail-demo"); detail.Close();
            win.Switch(true);
            await Capture(win, "history-demo");
            var historyPane = win.Panes["全部环境"];
            historyPane.Failed = true; win.Refresh();
            if (win.HistoryRows.Length != 1 || historyPane.Rows.Count != 1) throw new Exception("history failure scope");
            await Capture(win, "history-filtered");
            historyPane.Failed = false; win.Refresh();
            var jobs = win.Panes["全部环境"].Rows.Select(x => x.Job).ToArray();
            var filters = Find<WrapPanel>(win);
            var dates = filters!.Children.OfType<StackPanel>().SelectMany(x => x.Children.OfType<TextBox>()).TakeLast(2).ToArray();
            var export = filters.Children.OfType<Button>().Last();
            dates[0].Text = "2026-02-30";
            if (export.IsEnabled) throw new Exception("unfiltered export during debounce");
            await Task.Delay(450);
            if (export.IsEnabled || win.Panes["全部环境"].Rows.Count > 0) throw new Exception("invalid date returned all records");
            dates[0].Text = "2026-10-25"; dates[1].Text = "2026-10-24";
            await Task.Delay(450);
            if (export.IsEnabled) throw new Exception("reversed range");
            dates[0].Clear(); dates[1].Clear();
            await Task.Delay(450);
            if (!export.IsEnabled || win.Panes["全部环境"].Rows.Count != jobs.Length) throw new Exception("clear date");
            var file = Path.Combine(folder, "demo-export.json");
            await win.ExportTo(file, true, jobs);
            await win.ExportTo(Path.Combine(folder, "demo-export.txt"), false, jobs);
            if (JsonDocument.Parse(File.ReadAllText(file)).RootElement.GetArrayLength() != 12) throw new InvalidOperationException();
            var searchBox = Controls<TextBox>(win).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == L("search"));
            searchBox.Text = "stencil"; await Task.Delay(500);
            await Capture(win,"matched-source");
            searchBox.Clear();
            var lex = new Preferences(win,PreferencePage.Commands);
            lex.Show(); await Task.Delay(200);
            Exception? editorError = null;
            var editButton = ButtonNamed(lex,L("editRules"));
            editButton.BringIntoView();
            _ = win.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(async () =>
            {
                var editor = lex.OwnedWindows.OfType<Window>().FirstOrDefault();
                try
                {
                    if (editor == null) throw new Exception("missing glossary editor");
                    TextBox FieldFor(string key) => Controls<TextBox>(editor).First(b => System.Windows.Automation.AutomationProperties.GetName(b)==L(key));
                    FieldFor("project").Text = "solver";
                    FieldFor("ruleProgram").Text = "./stencil";
                    FieldFor("ruleMeaning").Text = "Run the stencil benchmark";
                    FieldFor("ruleParams").Text = "--size = Grid size";
                    FieldFor("rulePreview").Text = "./stencil --size 64";
                    await Capture(editor,"glossary");
                    if (!VisualText(editor).Contains("Grid size")) throw new Exception("glossary preview");
                    ButtonNamed(editor,L("applyRules")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                catch (Exception ex) { editorError = ex; }
                finally { if (editor?.IsVisible == true) editor.Close(); }
            }));
            await Press(editButton);
            if (editorError != null) throw editorError;
            await Press(ButtonNamed(lex,L("saveSettings")));
            if (win.Opt.Lexicon.Count != 1) throw new Exception("glossary not saved");
            File.WriteAllText(Path.Combine(folder, "windows.txt"), "PASS detach / merge / off-screen recovery / pause / font / zoom / details / server filter / inline expand / select / open / collapse / expired status / Slurm demo / queue outage / reason search / preserve aggregate view / prevent invalid or pending export / close with visible tooltip");
        }
        else if (scenario == "flow")
        {
            var log = Path.Combine(folder, "flow.txt");
            var begin = DateTimeOffset.UtcNow;
            File.WriteAllText(log, "ready " + begin.ToString("o") + "\n");
            var prev = "";
            for (int i = 0; i < 1200; i++)
            {
                await Task.Delay(65);
                var pane = win.Panes.Values.FirstOrDefault(p => p.IsVisible);
                var row = pane?.Rows.LastOrDefault(r => r.Job.Command.Contains("MONITOR_CHECK_FLOW") && r.Job.Start > begin);
                if (row == null || pane == null) continue;
                var j = row.Job;
                var stamp = $"{j.Status} {j.Preview.Length}";
                if (prev == stamp) continue;
                pane.List.UpdateLayout();
                if (pane.List.ItemContainerGenerator.ContainerFromItem(row) is not FrameworkElement el || !el.IsVisible) continue;
                prev = stamp;
                File.AppendAllText(log, $"UI {DateTimeOffset.UtcNow:o} source record {j.Updated:o} {stamp}\n");
                if (j.Done)
                {
                    var p = await win.Engine.Load(j);
                    File.AppendAllText(log, string.Join("\n", p.Text.Split('\n').Where(s => Regex.IsMatch(s, @"^TICK \d+ \d{13}$"))) + "\n");
                    await Capture(win, "flow-windows"); return;
                }
            }
            throw new Exception("flow timeout");
        }
        else
        {
            for (int i = 0; i < 180 && win.Panes.Values.Sum(p => p.Rows.Count(x => x.Job.Terminal)) < 2; i++) await Task.Delay(250);
            var rows = win.Panes.Values.SelectMany(p => p.Rows).ToArray();
            if (!rows.Any(r => r.Job.Exit == 7) || !rows.Any(r => r.Job.Exit == 0)) throw new Exception("real results");
            for (int i = 0; i < 100 && !win.Connection(rows[0].Job).Ok; i++) await Task.Delay(100);
            if (scenario == "save")
            {
                var pref = new Preferences(win); pref.Show(); await Capture(pref, "settings");
                pref.SelectPage(PreferencePage.Fonts);
                pref.SizeSlider!.Value = 20;
                await Capture(pref, "font-demo");
                pref.SelectPage(PreferencePage.Commands);
                await Capture(pref, "list-settings");
                pref.CheckEditor(); await Capture(pref, "sources"); pref.Close();
                if (win.Opt.TextSize != 16) throw new Exception("cancel settings");
                var panel = win.Panes["Windows"]; panel.FontBy(2); win.Detach(panel);
                var saved = win.Detached[panel.Key]; saved.Width = 745; saved.Height = 514; saved.Topmost = true;
                await Task.Delay(400); return;
            }
            if (scenario == "restore")
            {
                var popup = win.Detached["Windows"];
                if (!popup.Topmost || Math.Abs(popup.Width - 745) > 2 || Math.Abs(popup.Height - 514) > 2 || win.Panes["Windows"].Size != 18) throw new InvalidOperationException();
                win.MergeAll();
                File.WriteAllText(Path.Combine(folder, "restore.txt"), "PASS restart with floating Windows panel, size 745x514, 18px preference, always on top, merge. Source editor switching OK.");
                return;
            }
            win.Refresh();
            await Capture(win, "windows-live");
            var p = win.Panes["Windows"];
            var real = Find<JobRow>(p.List.ItemContainerGenerator.ContainerFromIndex(0))!;
            real.Arrow!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(400);
            if (!VisualText(real).Contains("END_CHECK_A")) throw new Exception("inline lazy tail");
            real.Arrow!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var entry = rows.First(r => r.Job.Exit == 0);
            var result = await win.Engine.Load(entry.Job);
            if (!result.Text.Contains("END_CHECK_A") || !result.Text.Contains("采集验证 125")) throw new Exception("range");
            File.WriteAllText(Path.Combine(folder, "windows-real.txt"), "PASS Windows 0 / 7 / 128 lines / UTF8 / lazy-load");
        }
    }
}
