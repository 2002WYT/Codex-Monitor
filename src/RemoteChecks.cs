using System.Diagnostics;
namespace CodexMonitor;

public static partial class Verification
{
    static async Task RemoteUi(Dashboard win, string folder)
    {
        var aliases = SshLogin.Aliases();
        var requested = Environment.GetCommandLineArgs().Skip(2).ToArray();
        if (requested is ["--job" or "--receipt", var server, var id])
        {
            await RemoteJob(win, folder, server, id, requested[0] == "--receipt");
            return;
        }
        if (requested.Length is < 1 or > 4 || requested.Any(x => !aliases.Contains(x))) throw new Exception("named authorization required");
        var report = Path.Combine(folder, "scheduler.txt");
        var lines = new List<string>();
        for (int i = 0; i < requested.Length; i++) win.Opt.Servers.Add(new("Cluster " + (i + 1), requested[i]));
        win.OpenResources(); await Task.Delay(300);
        var farm = Find<ResourcesView>(win)!;
        async Task WaitUntil(Func<bool> ready)
        {
            var t = Stopwatch.StartNew();
            while (!ready()) { await Task.Delay(120); if (t.Elapsed.TotalSeconds > 45) throw new TimeoutException(); }
        }
        for (int i = 0; i < requested.Length; i++)
        {
            await Press(ButtonNamed(farm, "Cluster " + (i + 1)));
            var watch = farm.CurrentWatch ?? throw new Exception("no watch");
            await WaitUntil(() => watch.Last != null || watch.Disconnected);
            if (watch.Disconnected || watch.WorkerId == null || watch.Last!.Total != 0) throw new Exception("queue only");
            using var worker = Process.GetProcessById(watch.WorkerId.Value);
            if (worker.ProcessName != "ssh") throw new Exception("unexpected worker");
            await Press(ButtonNamed(farm, L("compute")));
            await WaitUntil(() => watch.Inventory != null || watch.Disconnected);
            var inventory = watch.Inventory ?? throw new Exception("no inventory");
            if (inventory.Status != "已更新") throw new Exception("inventory unavailable");
            var sample = watch.Last;
            lines.Add($"Server {i + 1} queue={sample.Scheduler}, accounting={sample.Accounting}, active={sample.Queue.Count(j => j.Current)}, history={sample.Queue.Count(j => !j.Current)}, nodes={inventory.Nodes.Length}, GPU pools={inventory.Capacities.Length}, distinct GPU requests={inventory.Capacities.SelectMany(x => x.RunnableJobs.Keys).Distinct().Count()}");
            if (inventory.Nodes.Length > 0)
            {
                var view = Find<ComputeView>(farm)!;
                var list = Find<ListBox>(view)!;
                if (list.Items.Count != inventory.Nodes.Length) throw new Exception("node list");
                if (Find<VirtualizingStackPanel>(list)?.Children.Count > 160) throw new Exception("node virtualization");
            }
            await Press(ButtonNamed(farm, L("login")));
            await WaitUntil(() => watch.Last?.Cpu != null || watch.Disconnected);
            if (watch.Disconnected || watch.Last.Total <= 0) throw new Exception("login metrics");
            await Press(ButtonNamed(farm, L("disconnect")));
            await WaitUntil(() => worker.HasExited && farm.SessionCount == 0 && watch.IsStopped);
            lines.Add("PASS login metrics and stop button terminated the tracked SSH process");
        }
        File.WriteAllLines(report, lines);
    }
}
