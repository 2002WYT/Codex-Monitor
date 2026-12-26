namespace CodexMonitor;
public static partial class Verification
{
    static async Task Soak(Dashboard win, string folder)
    {
        var path = Path.Combine(folder, "endurance.txt");
        File.WriteAllText(path, "Ten cycles, 1200 initial commands. Simulated servers, local performance counters.\n");
        using var p = System.Diagnostics.Process.GetCurrentProcess();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var previous = p.TotalProcessorTime;
        long prevAt = 0;
        int baseHandles = 0;
        using var stop = new CancellationTokenSource();
        var logger = Task.Run(async () =>
        {
            int i = 0;
            while (!stop.IsCancellationRequested)
            {
                var timestamp = DateTimeOffset.UtcNow.ToString("O");
                string call_id = "added" + i;
                var command = JsonSerializer.Serialize(new { timestamp, type = "exec_command", call_id, cmd = "echo long-run-" + i });
                var result = JsonSerializer.Serialize(new { timestamp, type = "function_call_output", call_id, output = new { exit_code = 0, output = "pass" } });
                using (var f = new FileStream(CostPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                {
                    f.Write(Encoding.UTF8.GetBytes(command + "\n" + result + "\n")); f.Flush();
                }
                i++; await Task.Delay(850);
            }
        });
        try
        {
            for (int round = 1; round <= 10; round++)
            {
                win.ChangeLanguage(Locale.Languages[(round - 1) % Locale.Languages.Length].Code);
                win.ApplyDisplay();
                var before = win.Revision;
                await Task.Delay(5500);
                if (win.Revision <= before) throw new Exception("stale stream");
                win.OpenPerformance();
                var perf = Find<PerformancePage>(win)!;
                await Task.Delay(9500);
                perf.Go("CPU"); await Task.Delay(7500);
                perf.Go("网络"); await Task.Delay(3500);
                perf.Go("总览");
                win.OpenResources();
                if (perf.ActiveProbe) throw new Exception("sampler leak");
                var farm = Find<ResourcesView>(win)!;
                var samples = new List<FixtureProbe>();
                farm.Fixture = s => { var test = new FixtureProbe(false, s.Host == "capacity"); samples.Add(test); return test; };
                foreach (var name in new[] { "capacity", "compute" })
                {
                    farm.Add(new Source { Type = "SSH", Host = name, Root = "~/.codex/sessions" }); await Task.Delay(400);
                    await Press(ButtonNamed(farm, L("compute"))); await Task.Delay(1700);
                }
                await farm.DisconnectEverything();
                if (farm.SessionCount != 0 || samples.Any(x => !x.Disposed)) throw new Exception("server leak");
                win.Switch(true); await Task.Delay(2000);
                win.Switch(false); await Task.Delay(3000);
                p.Refresh();
                var used = p.TotalProcessorTime;
                long elapsed = timer.ElapsedMilliseconds;
                double fraction = 100 * (used - previous).TotalMilliseconds / Math.Max(1, elapsed - prevAt) / Environment.ProcessorCount;
                prevAt = elapsed; previous = used;
                if (round == 2) baseHandles = p.HandleCount;
                if (round > 2 && p.HandleCount > baseHandles + 160) throw new Exception("handle growth");
                File.AppendAllText(path, FormattableString.Invariant($"cycle {round} {Locale.Code}: seconds {elapsed / 1000d:F1} cpu {fraction:F2}% ws {p.WorkingSet64 / 1048576d:F1} private {p.PrivateMemorySize64 / 1048576d:F1} managed {GC.GetTotalMemory(false) / 1048576d:F1} MiB handles {p.HandleCount} revision {win.Revision}\n"));
            }
        }
        finally { stop.Cancel(); await logger; }
        File.AppendAllText(path, "PASS: language changes, commands streaming, switch views, performance counters, two simulated servers, stop, history, bounded handles\n");
    }
}
