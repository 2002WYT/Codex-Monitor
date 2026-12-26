using System.Runtime.InteropServices;
using System.Windows.Interop;
namespace CodexMonitor;
public static partial class Verification
{
    internal static string CostFolder => Path.Combine(StressFolder, "performance");
    static string CostPath => Path.Combine(CostFolder, "rollout-demo.jsonl");
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int w, int h, uint flags);
    internal static void PrepareBudget()
    {
        Directory.CreateDirectory(CostFolder);
        using (var db = new IndexDb(Path.Combine(CostFolder, "cost.db"))) db.Purge(0);
        var start = DateTimeOffset.UtcNow.AddHours(-1);
        using var f = new StreamWriter(CostPath, false, new UTF8Encoding(false));
        for (int i = 0; i < 1200; i++)
        {
            var timestamp = start.AddSeconds(i).ToString("O");
            string call_id = "example_" + i;
            f.WriteLine(JsonSerializer.Serialize(new { timestamp, type = "exec_command", call_id, cmd = "echo " + i, workdir = "C:/project" }));
            f.WriteLine(JsonSerializer.Serialize(new { timestamp, type = "function_call_output", call_id, output = new { exit_code = 0, output = $"synthetic result {i}" } }));
        }
    }
    static async Task Cost(Dashboard win, string folder)
    {
        var handle = new WindowInteropHelper(win).Handle;
        void Behind() => SetWindowPos(handle, 1, 0, 0, 0, 0, 0x13);
        Behind();
        var path = Path.Combine(folder, "budget-" + Environment.ProcessId + ".txt");
        void Mark(string value) => File.AppendAllText(path, value + "\n");
        for (int t = 0; t < 100 && win.Revision < 2400; t++) await Task.Delay(120);
        if (win.Revision < 2400) throw new Exception("startup workload");
        await Task.Delay(1500);
        if (Environment.GetCommandLineArgs().Contains("--soak")) { await Soak(win, folder); return; }
        Mark("monitor");
        await Task.Delay(18500);
        win.WindowState = WindowState.Minimized; await Task.Delay(1200);
        if (win.WindowState != WindowState.Minimized) throw new Exception("window did not minimize");
        Mark("minimized"); await Task.Delay(14500);
        if (win.WindowState != WindowState.Minimized) throw new Exception("minimized stage interrupted");
        win.WindowState = WindowState.Normal; Behind(); win.OpenPerformance();
        var perf = Find<PerformancePage>(win)!;
        for (int t = 0; t < 100 && perf.Count < 2; t++) await Task.Delay(100);
        if (perf.Count < 2) throw new Exception("local sample");
        Mark("performance");
        await Task.Delay(20500);
        win.OpenResources();
        var farm = Find<ResourcesView>(win)!;
        farm.Fixture = s => new FixtureProbe(false, false);
        farm.Add(new Source { Type = "SSH", Host = "compute-demo", Root = "~/.codex/sessions" });
        await Task.Delay(900);
        await Press(ButtonNamed(farm, L("compute")));
        await Task.Delay(700);
        Mark("nodes"); await Task.Delay(15000);
        await farm.DisconnectEverything();
        win.Switch(false);
        await Task.Delay(2000); Mark("return");
        await Task.Delay(13800);
        Mark("done");
    }
}
