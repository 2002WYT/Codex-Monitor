using System.Windows.Automation;

namespace CodexMonitor;
public static partial class Verification
{
    static IEnumerable<T> Controls<T>(DependencyObject element) where T : DependencyObject
    {
        if (element is T match) yield return match;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            foreach (var item in Controls<T>(VisualTreeHelper.GetChild(element, i))) yield return item;
    }
    static Button ButtonNamed(DependencyObject element, string name) =>
        Controls<Button>(element).FirstOrDefault(b => AutomationProperties.GetName(b) == name) ?? throw new Exception("missing control " + name);
    static async Task Press(Button button)
    {
        if (!button.IsEnabled || !button.IsVisible) throw new Exception("control unavailable");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(125);
    }
    static FrameworkElement? ChoicesWindow(string label = "sec15")
    {
        foreach (PresentationSource source in PresentationSource.CurrentSources)
            if (source.RootVisual is FrameworkElement root && root is not Window && root.IsVisible && VisualText(root).Contains(L(label))) return root;
        return null;
    }
    sealed class FixtureProbe(bool wait, bool capacity, bool cancelTrust = false) : IMachineProbe, IComputeProbe
    {
        public int Samples;
        public volatile bool Disposed;
        public async Task<MachineSample> Sample(CancellationToken ct)
        {
            Interlocked.Increment(ref Samples);
            if (cancelTrust) throw new SshKeyException(KeyFailure.Cancelled);
            if (wait) await Task.Delay(Timeout.Infinite, ct);
            return MachineWatch.Example(39);
        }
        public Task<ComputeSnapshot> Nodes(CancellationToken ct)
        {
            var table = "Partition 可用GPU数量\nlab 48\nresearch 17\n\n可运行作业数量（按GPU规模）：\nPartition 1卡GPU 2卡GPU 3卡GPU 4卡GPU 5卡GPU 6卡GPU 7卡GPU 8卡GPU\nlab 48 22 13 10 6 5 3 2\nresearch 17 7 3 2 1 1 0 0\n";
            return Task.FromResult(capacity ? ComputeSnapshot.Parse(table, DateTimeOffset.Now) : MachineWatch.ExampleNodes());
        }
        public void Dispose() => Disposed = true;
    }
    static async Task Interface(Dashboard win, string folder)
    {
        await Task.Delay(220);
        Probe.Capture(win, Path.Combine(folder, "first-start.png"));
        _ = ButtonNamed(win.Panes["Windows"], L("findCodex"));
        var prefs = new Preferences(win);
        prefs.Show();
        await Task.Delay(300);
        await Press(ButtonNamed(prefs, L("about")));
        if (!VisualText(prefs).Contains("2002WYT/Codex-Monitor")) throw new Exception("repository link missing");
        if (VisualText(prefs).Contains("仅在点击")) throw new Exception("unnecessary subtitle");
        Probe.Capture(prefs, Path.Combine(folder, "about-demo.png"));
        await Press(ButtonNamed(prefs, "Windows"));
        _ = ButtonNamed(prefs, L("findCodex"));
        await Press(ButtonNamed(prefs, L("general")));
        var close = ButtonNamed(prefs, L("collapseAfter"));
        void Down(UIElement target) => target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent });
        for (int t = 0; t < 5; t++)
        {
            Down(close);
            await Press(close);
            var list = ChoicesWindow() ?? throw new Exception("first click did not open choices");
            Down(close);
            await Press(close);
            if (ChoicesWindow() != null) throw new Exception("second click reopened choices");
        }
        await Press(close);
        await Press(ButtonNamed(ChoicesWindow() ?? throw new Exception("missing popup"), L("min2")));
        if (ChoicesWindow() != null || !VisualText(close).Contains(L("min2"))) throw new Exception("choice not committed");
        await Press(close);
        await Press(ButtonNamed(ChoicesWindow() ?? throw new Exception("missing popup"), L("never")));
        if (ChoicesWindow() != null || !VisualText(close).Contains(L("never"))) throw new Exception("return to never");
        await Press(close); Down(prefs.Root); await Task.Delay(150);
        if (ChoicesWindow() != null) throw new Exception("outside press did not close picker");
        await Press(close);
        var source = PresentationSource.FromVisual(prefs)!;
        prefs.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        await Task.Delay(120);
        if (!prefs.IsVisible || ChoicesWindow() != null) throw new Exception("escape closed preferences instead of picker");
        var baseColor = win.Background.ToString();
        await Press(ButtonNamed(prefs, L("appearance")));
        await Press(ButtonNamed(prefs, L("light")));
        if (win.Background.ToString() == baseColor || prefs.Background.ToString() != win.Background.ToString())
            throw new Exception("no live theme on open windows");
        await Press(ButtonNamed(prefs, L("indigo")));
        var accent = C(Mint).Color;
        Probe.Capture(prefs, Path.Combine(folder, "look-light.png"));
        await Press(ButtonNamed(prefs, L("cancel")));
        if (win.Background.ToString() != baseColor || C(Mint).Color == accent) throw new Exception("appearance cancel did not restore theme");

        prefs = new Preferences(win); prefs.Show(); await Task.Delay(200);
        await Press(ButtonNamed(prefs, L("appearance")));
        Probe.Capture(prefs, Path.Combine(folder, "look-dark.png"));
        await Press(ButtonNamed(prefs, L("light")));
        await Press(ButtonNamed(prefs, L("indigo")));
        await Press(ButtonNamed(prefs, L("saveSettings")));
        if (win.Background.ToString() == baseColor || C(Mint).Color != accent) throw new Exception("saving reverted the theme");
        win.LayoutMenu(); await Task.Delay(100); win.LayoutMenu(); await Task.Delay(100);
        if (win.ActiveFlyout?.IsOpen == true) throw new Exception("view menu toggle");
        foreach (var alias in new[] { "east-cluster", "compute-west", "long-queue-for-division", "remote-solver", "hpc-gpu", "campus" }) win.Opt.Servers.Add(new(alias, alias));
        win.OpenResources(); await Task.Delay(220);
        var farm = Find<ResourcesView>(win)!;
        _ = ButtonNamed(farm, L("addServer"));
        var divider = Find<GridSplitter>(farm) ?? throw new Exception("missing sidebar resize");
        var editor = new ServerEditor(win, null, [], false);
        editor.Show(); await Task.Delay(200);
        Probe.Capture(editor, Path.Combine(folder, "server-editor.png"));
        editor.Close();
        var rejected = new FixtureProbe(false, false, true);
        farm.Fixture = _ => rejected;
        await Press(ButtonNamed(farm, "campus"));
        for (int i = 0; i < 50 && farm.SessionCount > 0; i++) await Task.Delay(25);
        if (farm.SessionCount != 0 || !rejected.Disposed || rejected.Samples != 1 || farm.CurrentWatch != null)
            throw new Exception("host verification cancellation left an active session");
        var probes = new List<FixtureProbe>();
        farm.Fixture = s => { var test = new FixtureProbe(s.Host == "campus", s.Host == "east-cluster"); probes.Add(test); return test; };
        if (farm.SessionCount != 0) throw new Exception("unsolicited connection");
        await Press(ButtonNamed(farm, "campus"));
        await Press(ButtonNamed(farm, L("cancelConnection")));
        if (farm.SessionCount != 0 || !probes[0].Disposed) throw new Exception("cancel connection");
        await Press(ButtonNamed(farm, "east-cluster")); await Task.Delay(150);
        await Press(ButtonNamed(farm, "compute-west")); await Task.Delay(150);
        var activeSource = farm.CurrentWatch!.Source!;
        var linkedSource = activeSource with { Id = "review-fixture", Enabled = true };
        win.Opt.Sources.Add(linkedSource);
        Exception? connectionError = null;
        _ = win.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(async () =>
        {
            var details = win.OwnedWindows.OfType<Window>().FirstOrDefault(d => d.Title == L("connections"));
            try
            {
                await Task.Delay(130);
                if (details == null || !VisualText(details).Contains(L("independentSource")) ||
                    !VisualText(details).Contains(L("stopSample"))) throw new Exception("connection scopes");
                Probe.Capture(details, Path.Combine(folder,"connection-uses.png"));
            }
            catch(Exception ex) { connectionError=ex; }
            finally { details?.Close(); }
        }));
        win.ShowConnections(activeSource);
        if (connectionError != null) throw connectionError;
        win.Opt.Sources.Remove(linkedSource);
        farm.LocateReceipt(activeSource,"4216");
        if (farm.CurrentWatch?.Name != "compute-west" || farm.CurrentWatch.SelectedJob != "4216" || farm.SessionCount != 2)
            throw new Exception("same job number on two clusters");
        farm.Back(); win.ResourceQuery(false,""); farm.Filter("");
        foreach (var name in new[] { L("disconnect"), L("disconnectAll"), L("disconnectHost", "east-cluster") })
        {
            var stop = ButtonNamed(farm, name);
            if (Find<System.Windows.Shapes.Ellipse>(stop) == null || Find<System.Windows.Shapes.Rectangle>(stop) == null || VisualText(stop).Contains("\uE711")) throw new Exception("stop symbol");
        }
        var selectedRow = ButtonNamed(farm, "compute-west");
        var selectedStop = (StopAction)ButtonNamed(farm, L("disconnectHost", "compute-west"));
        var grid = (Grid)selectedRow.Parent;
        var surface = (Border)grid.Parent;
        if (!ReferenceEquals(grid, selectedStop.Parent) || surface.Background != C("#20392F") ||
            Grid.GetColumn(selectedRow) == Grid.GetColumn(selectedStop)) throw new Exception("row hover ownership");
        foreach (var theme in new[] { "dark", "light" })
        {
            ApplyTheme(theme, "indigo");
            selectedStop.Paint(true, false);
            await Task.Delay(160);
            var ring = Find<System.Windows.Shapes.Ellipse>(selectedStop)!;
            var box = Find<System.Windows.Shapes.Rectangle>(selectedStop)!;
            var background = Find<Border>(selectedStop)?.Background as SolidColorBrush;
            if (ring.Fill != null || box.Fill != C("#FF6666") || ring.Stroke != box.Fill || background?.Color.A != 0 ||
                surface.Background != C("#20392F")) throw new Exception("stop hover and persistent selection");
            Probe.Capture(surface, Path.Combine(folder, "server-hover-" + theme + ".png"));
            selectedStop.Paint(false, false);
        }
        var hovered = (StopAction)ButtonNamed(farm, L("disconnectHost", "east-cluster"));
        hovered.Paint(true, false); await Task.Delay(200);
        Probe.Capture(hovered, Path.Combine(folder, "stop-hover.png"));
        hovered.Paint(false, false); await Task.Delay(200);
        Probe.Capture(hovered, Path.Combine(folder, "stop-normal.png"));
        if (farm.SessionCount != 2) throw new Exception("multi server");
        var beforeWidth = farm.SidebarSize;
        divider.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
        divider.RaiseEvent(new DragDeltaEventArgs(64, 0) { RoutedEvent = Thumb.DragDeltaEvent });
        await Task.Delay(180);
        divider.RaiseEvent(new DragCompletedEventArgs(64, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
        await Task.Delay(150);
        if (Math.Abs(farm.SidebarSize - beforeWidth - 64) > 2 || Math.Abs(win.Opt.SidebarWidth - farm.SidebarSize) > 2) throw new Exception("drag did not persist width");
        farm.SaveWidth(325); await Task.Delay(180);
        if (Math.Abs(farm.SidebarSize - 325) > 2) throw new Exception("sidebar did not resize");
        Probe.Capture(win, Path.Combine(folder, "farm-light.png"));
        win.Width = 800; win.Height = 550; await Task.Delay(250);
        if (farm.SidebarSize > 220) throw new Exception("narrow clamping");
        Probe.Capture(win, Path.Combine(folder, "farm-narrow.png"));
        win.Width = 1220; win.Height = 824; await Task.Delay(230);
        if (Math.Abs(farm.SidebarSize - 325) > 2) throw new Exception("preferred sidebar width lost");
        await Press(ButtonNamed(farm, L("compute")));
        await Task.Delay(240);
        if (!VisualText(farm).Contains("node01")) throw new Exception("missing node table");
        Probe.Capture(win, Path.Combine(folder, "compute-light.png"));
        win.Width = 800; win.Height = 565; await Task.Delay(240);
        Probe.Capture(win, Path.Combine(folder, "compute-narrow.png"));
        win.Width = 1180; win.Height = 838; await Task.Delay(220);
        await Press(ButtonNamed(farm, L("disconnect")));
        if (farm.SessionCount != 1 || !probes[2].Disposed) throw new Exception("manual disconnect");
        await Press(ButtonNamed(farm, "east-cluster"));
        await Press(ButtonNamed(farm, L("compute"))); await Task.Delay(260);
        if (!VisualText(farm).Contains(L("runnable"))) throw new Exception("missing partition capacity");
        Probe.Capture(win, Path.Combine(folder, "capacity-light.png"));
        await Press(ButtonNamed(farm, "compute-west")); await Task.Delay(150);
        await Press(ButtonNamed(farm, L("disconnectAll"))); await Task.Delay(200);
        if (farm.SessionCount != 0 || probes.Any(p => !p.Disposed)) throw new Exception("disconnect all");
        await Press(ButtonNamed(farm, "east-cluster"));
        win.Opt.DisconnectAfter = 1;
        win.Switch(false);
        await Task.Delay(1250);
        if (farm.SessionCount != 0 || probes.Any(p => !p.Disposed)) throw new Exception("idle disconnect");
        await Press(ButtonNamed(win, L("performance")));
        var perf = Find<PerformancePage>(win)!;
        for (int i = 0; i < 200 && perf.Count < 3; i++) await Task.Delay(120);
        if (perf.Count < 3 || !perf.ActiveProbe) throw new Exception("no desktop samples");
        Probe.Capture(win, Path.Combine(folder, "local-test.png"));
        foreach (string tab in new[] { "CPU", "内存", "磁盘", "网络", "GPU" })
        {
            await Press(ButtonNamed(perf, Locale.BuiltIn(tab)));
            if (tab == "网络")
            {
                var before = VisualText(perf);
                Find<PerformancePlot>(perf)!.InspectAt(perf.ActualWidth - 50);
                await Task.Delay(50); if (before != VisualText(perf)) throw new Exception("hover changed chart title");
            }
            Probe.Capture(win, Path.Combine(folder, "local-" + tab + ".png"));
        }
        await Press(ButtonNamed(perf, L("pauseSampling")));
        if (perf.ActiveProbe) throw new Exception("pause still sampling");
        int oldCount = perf.Count;
        await Press(ButtonNamed(perf, L("continueSampling")));
        for (int i = 0; i < 60 && perf.Count == oldCount; i++) await Task.Delay(100);
        if (!perf.ActiveProbe || perf.Count == oldCount) throw new Exception("resume never updated");
        win.Switch(false);
        if (perf.ActiveProbe) throw new Exception("left local probe running");
        await Task.Delay(180);
        File.WriteAllText(Path.Combine(folder, "interface.txt"), "PASS dropdown toggle, selection, View toggle, light, accent, cancel, save, about, discovery entry, narrow sidebar, cancel connection, disconnect, disconnect all, idle disconnect, compute and capacity, local sample, pause, resume and leave");
    }
}
