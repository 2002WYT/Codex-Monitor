using System.Diagnostics;
namespace CodexMonitor;
public static partial class Verification
{
    public static readonly string StressFolder = Path.Combine(Options.Home, "replay");
    public static readonly string StressLogs = Path.Combine(StressFolder, "stress-only");
    static readonly string stressFile = Path.Combine(StressLogs, "rollout-synthetic.jsonl");
    public static void Prepare()
    {
        Directory.CreateDirectory(StressLogs);
        using var db = new IndexDb(Path.Combine(StressFolder, "stress.db")); db.Purge(0);
        using var f = new StreamWriter(stressFile, false, new UTF8Encoding(false));
        var stamp = DateTimeOffset.UtcNow.AddHours(-1);
        for (int i = 0; i < 25000; i++)
        {
            string at = stamp.AddMilliseconds(i * 100).ToString("O");
            string a = "{\"timestamp\":\"" + at + "\",\"type\":\"exec_command\",\"call_id\":\"cmd" + i + "\",\"cmd\":\"echo 演示-" + i + "\",\"workdir\":\"D:/example\"}";
            string b = "{\"timestamp\":\"" + at + "\",\"type\":\"function_call_output\",\"call_id\":\"cmd" + i + "\",\"output\":{\"exit_code\":0,\"output\":\"sample " + i + " TOKEN=FAKE_VALUE_987\"}}";
            f.WriteLine(a); f.WriteLine(b); f.WriteLine(a); f.WriteLine(b);
        }
    }
    static async Task Stress(Dashboard w, string folder)
    {
        List<string> logs = []; var sw = Stopwatch.StartNew();
        var last = sw.ElapsedMilliseconds; long worst = 0;
        double baseline = Process.GetCurrentProcess().WorkingSet64 / 1048576d, peak = baseline;
        using var stop = new CancellationTokenSource();
        var sample = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                using var p = Process.GetCurrentProcess();
                peak = Math.Max(peak, p.WorkingSet64 / 1048576d); await Task.Delay(80);
            }
        });
        var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(40) };
        timer.Tick += (_, _) => { var at = sw.ElapsedMilliseconds; worst = Math.Max(worst, at - last); last = at; }; timer.Start();
        async Task Wait(Func<bool> ready)
        {
            var deadline = sw.ElapsedMilliseconds + 80000;
            while (!ready()) { await Task.Delay(60); if (sw.ElapsedMilliseconds > deadline) throw new TimeoutException(); }
        }
        await Wait(() => w.Revision >= 50000 && w.Panes.Values.Any(p => p.Rows.Count == 25000));
        await Task.Delay(450);
        var pane = w.Panes.Values.First(p => p.Rows.Count == 25000);
        if (w.Revision != 50000) throw new Exception("unexpected test data");
        if (pane.Rows.Any(x => x.Job.Preview.Contains("FAKE_VALUE"))) throw new Exception("leak");
        logs.Add($"100000 JSONL lines, all 25000 unique jobs in monitor; first settled UI {sw.ElapsedMilliseconds} ms");
        pane.TogglePause();
        pane.List.ScrollIntoView(pane.Rows[50]);
        await Task.Delay(200);
        pane.Toggle(pane.Rows[50].Job);
        await Task.Delay(150);
        string Rpc(string name, object param) => JsonSerializer.Serialize(new { timestamp = DateTimeOffset.UtcNow, method = name, @params = param }) + "\n";
        void Append(string s) { using var f = new FileStream(stressFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite); f.Write(Encoding.UTF8.GetBytes(s)); f.Flush(true); }
        Append(Rpc("item/started", new { threadId = "stream", turnId = "turn", item = new { type = "commandExecution", id = "item1", command = "echo synthetic-stream", cwd = "D:/example" } }));
        await Wait(() => pane.Rows.Last().Job.Id == "item1");
        if (!pane.Paused) throw new Exception("pause");
        pane.TogglePause();
        await Task.Delay(350);
        if (pane.List.ItemContainerGenerator.ContainerFromIndex(pane.Rows.Count - 1) == null || pane.Reading)
            throw new Exception("resume from expanded row did not return to newest command");
        logs.Add("PASS resume from expanded row returns to newest command");
        for (int i = 1; i <= 6; i++)
        {
            long before = sw.ElapsedMilliseconds;
            string text = $"delta {i}\n";
            Append(Rpc("item/commandExecution/outputDelta", new { threadId = "stream", turnId = "turn", itemId = "item1", stream = "stdout", delta = text }));
            await Wait(() => pane.Rows.Last().Job.Preview.EndsWith(text));
            await w.Dispatcher.InvokeAsync(() => pane.List.UpdateLayout(), DispatcherPriority.ContextIdle);
            var row = (FrameworkElement?)pane.List.ItemContainerGenerator.ContainerFromIndex(pane.Rows.Count - 1);
            if (row == null || !row.IsVisible || !VisualText(row).Contains(text.Trim()) || i > 1 && pane.Rows.Last().Job.Mode != L("streaming")) throw new Exception("delta was not displayed");
            logs.Add($"visible before completion: {i} / 6, file append to sampled visual {sw.ElapsedMilliseconds - before} ms");
        }
        string final = string.Concat(Enumerable.Range(1, 6).Select(i => $"delta {i}\n"));
        Append(Rpc("item/completed", new { threadId = "stream", turnId = "turn", item = new { type = "commandExecution", id = "item1", command = "echo synthetic-stream", exitCode = 0, aggregatedOutput = final } }));
        await Wait(() => pane.Rows.Last().Job.Exit == 0);
        if (pane.Rows.Last().Job.Preview != final) throw new Exception("summary");
        w.Switch(true); await Task.Delay(500);
        var history = w.Panes["全部环境"];
        if (history.Rows.Count != 25001) throw new Exception("history");
        history.List.ScrollIntoView(history.Rows[12500]); await Task.Delay(400);
        var realized = Find<VirtualizingStackPanel>(history.List)?.Children.Count;
        if (realized is null or > 200) throw new Exception("virtualization");
        timer.Stop(); stop.Cancel(); await sample;
        logs.Add($"history rows {history.Rows.Count}, realized containers {realized}, longest observed 40ms input timer interval {worst} ms");
        logs.Add($"working set at window load {baseline:F1} MiB, sampled peak {peak:F1} MiB");
        logs.Add("PASS redaction, duplicate suppression, history, virtual list, pause/collect, 6 UI deltas, final aggregation");
        w.Switch(false);
        w.Opt.HideAfter = 5;
        Append(Rpc("item/started", new { threadId = "ws", turnId = "t2", item = new { type = "commandExecution", id = "w", command = "wsl -d Ubuntu -- date" } }));
        await Wait(() => w.VisibleKeys.Length == 2);
        Append(Rpc("item/started", new { threadId = "ss", turnId = "t3", item = new { type = "commandExecution", id = "s", command = "ssh demo-host uptime" } }));
        await Wait(() => w.VisibleKeys.Length == 3);
        w.Hide(w.Panes["WSL · Ubuntu"]);
        if (w.VisibleKeys.Length != 2 || !w.VisibleKeys.Contains("Windows")) throw new InvalidOperationException();
        Append(Rpc("turn/completed", new { threadId = "ss", turn = new { id = "t3", status = "completed" } }));
        await Wait(() => w.Panes["SSH · demo-host"].Rows.Single().Job.Unconfirmed);
        await Wait(() => w.VisibleKeys.SequenceEqual(new[] { "Windows" }));
        logs.Add("PASS desktop 1 -> 2 -> 3 -> 2 -> 1: Windows, WSL, SSH, dismissal, turn end, idle collapse");
        w.Opt.AutoSsh = false;
        w.LaunchPanel("SSH · manual", false);
        await Wait(() => w.VisibleKeys.Length == 2);
        if (w.Panes["SSH · manual"].Rows.Count != 0) throw new Exception("empty manual panel");
        w.Hide(w.Panes["SSH · manual"]);
        w.LaunchPanel("WSL · manual", true);
        await Wait(() => w.Detached.ContainsKey("WSL · manual"));
        w.Hide(w.Panes["WSL · manual"]);
        w.Opt.HideAfter = 0; w.Opt.AutoSsh = true;
        Append(Rpc("item/started", new { threadId = "keep", turnId = "t4", item = new { type = "commandExecution", id = "keep1", command = "ssh demo-host date" } }));
        Append(Rpc("item/completed", new { threadId = "keep", turnId = "t4", item = new { type = "commandExecution", id = "keep1", exitCode = 0, aggregatedOutput = "ok" } }));
        await Wait(() => w.VisibleKeys.Length == 2);
        await Task.Delay(5400);
        if (!w.VisibleKeys.Contains("SSH · demo-host")) throw new Exception("premature hide");
        w.Hide(w.Panes["SSH · demo-host"]);
        await Wait(() => w.VisibleKeys.Length == 1);
        logs.Add("PASS manual blank panel with automation off, direct pop-out, never hide after timeout, manual close");
        var zoom = Stopwatch.StartNew();
        for (int n = 11; n <= 30; n++)
        {
            w.SetSize(n, null);
            await w.Dispatcher.InvokeAsync(() => pane.List.UpdateLayout(), DispatcherPriority.ContextIdle);
        }
        zoom.Stop();
        if (pane.Size != 30 || pane.Rows.Count != 25001) throw new Exception("zoom");
        logs.Add($"PASS 20 consecutive font adjustments, {zoom.ElapsedMilliseconds} ms total including layout, {pane.Rows.Count} rows");
        File.WriteAllLines(Path.Combine(folder, "stress.txt"), logs);
    }
    static string VisualText(DependencyObject el)
    {
        if (el is TextBlock t) return t.Text;
        var s = new StringBuilder();
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(el); i++) s.Append(VisualText(VisualTreeHelper.GetChild(el, i)));
        return s.ToString();
    }
}
