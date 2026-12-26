using CodexMonitor;
using System.Text.Json;

partial class Test
{
    static async Task<int> CheckSampling(string? alias)
    {
        if (alias != null && !SshLogin.Aliases().Contains(alias)) return 2;
        try
        {
            using IMachineProbe probe = alias == null ? new WindowsProbe() : new LinuxProbe(new Source { Type = "SSH", Host = alias, Root = "~/.codex/sessions" });
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var first = await probe.Sample(cancel.Token);
            await Task.Delay(1250);
            var second = await probe.Sample(cancel.Token);
            if (second.Desktop is { } stats)
            {
                Log($"Network primary physical={stats.MainNetwork?.Physical} route={stats.MainNetwork?.Primary} gateway={stats.MainNetwork?.Gateway} excludes WSL={stats.MainNetwork?.Name.Contains("WSL") == false}");
                Log($"Local count logical {second.Cores}, per CPU {stats.Cores.Length}, disk read {stats.Read.HasValue}, write {stats.Write.HasValue}, volumes {stats.Volumes.Length}, volume I/O {stats.Volumes.Count(d => d.Read.HasValue)}, links {stats.Networks.Length}, receive {stats.Receive.HasValue}, send {stats.Send.HasValue}, commit {stats.Commit.HasValue}, GPU engine {second.Devices.Count(d => d.Busy.HasValue)}, video RAM {second.Devices.Count(d => d.Used.HasValue)}, shared {second.Devices.Count(d => d.Shared.HasValue)}");
            }
            bool success = second.Cpu is >= 0 and <= 100 && second.Total > 0 && second.Used <= second.Total;
            Log($"Sampling {(success ? "PASS" : "FAIL")}, CPU value present {second.Cpu.HasValue}, RAM valid {second.Total > 0}, GPU count {second.Devices.Length}, scheduler: {second.Scheduler}, accounting: {second.Accounting}, queued job count {second.Queue.Count(j => j.Current)}, recent jobs {second.Queue.Count(j => !j.Current)}, has steps {second.Queue.Any(j => j.Steps.Count > 0)}");
            return success ? 0 : 1;
        }
        catch (Exception ex) { Log("Probe failed: " + ex.GetType().Name + " " + Collector.Error(ex)); return 1; }
    }
    static void SampleTests()
    {
        Check(Residuals.Read(" 11 KSP Residual norm 3.2D-06") is { Iter: 11, Norm: 3.2e-6 } && Residuals.Read("not a solver") == null, "PETSc real and Fortran exponent notation");
        var prompt = Make(Call("login", "ssh -tt lab bash -l") + Out("login", new { session_id = 77, output = "Password: " }) + Poll("pw", 77, "secret-fixture\n") + Out("pw", new { session_id = 77, output = "$ " })).Single();
        Check(prompt.Route.Interactive && prompt.Parts.Any(p => p.Data.Body.Contains("敏感输入已隐藏")) && !prompt.Preview.Contains("secret-fixture"), "interactive login shell and masked password prompt");
        string Rpc(string method, object values) => JsonSerializer.Serialize(new { method, @params = values, timestamp = now.AddMilliseconds(++seq) }) + "\n";
        var api = Make(Rpc("item/started", new { threadId = "s", turnId = "t", item = new { type = "commandExecution", id = "x", command = "ssh -t node" } }) +
          Rpc("item/commandExecution/terminalInteraction", new { threadId = "s", turnId = "t", itemId = "x", stdin = "pwd\n" }) +
          Rpc("item/commandExecution/outputDelta", new { threadId = "s", turnId = "t", itemId = "x", delta = "/work\n" }) +
          Rpc("item/completed", new { threadId = "s", turnId = "t", item = new { type = "commandExecution", id = "x", exitCode = 0, aggregatedOutput = "/work\n" } })).Single();
        Check(api.Preview == "pwd\n/work\n" && api.Exit == 0, "SSH item ID linking without PID and final transcript deduplication");
        var data = new Payload("echo x", new string('中', 20000), [("stdout", new string('中', 20000))], false);
        Check(string.Concat(JobRow.Chunks(data).Where(x => x.channel == "stdout").Select(x => x.value)) == data.Text, "inline chunks keep full text");
        var cards = ResourceText.Cards("0, Accelerator, 87, 2416, 16384, 58.5\n1, Compute, [N/A], 100, 8192, [N/A]");
        Check(cards.Length == 2 && cards[0].Temperature == 58.5 && cards[0].Used == 2416L * 1048576 && cards[1].Busy == null, "GPU sensors and missing values");
        var jobs = ResourceText.Jobs("901|solver|RUNNING|04:32|04:00:00|2|64|cpu|node[1-2]|N/A\n902|case|PENDING|0:00|01:00:00|1|4|gpu|(Priority)|gpu:1");
        Check(jobs.Length == 2 && jobs[0].Cores == "64" && jobs[1].State == "PENDING" && jobs[1].Reason == "(Priority)", "squeue running and pending records");
        var records = ResourceText.Jobs("47|solver|RUNNING|10:00|01:00:00|2|48|cpu|node[1-2]|node[1-2]",
             "47|solver|RUNNING|09:20|01:00:00|2|48|cpu|nodes|cpu=48,mem=3G,gres/gpu=2|a|b|c|0:0|00:36:32|3G\n46|old|FAILED|02:00|10:00|1|8|cpu|node|cpu=8|a|b|c|3:0|00:10:00|2G",
             "47.0|48|00:12|122M|230M|cpu=16,gres/gpuutil=98");
        Check(records.Length == 2 && records[0].Steps.Single().Tasks == "48" && records[1].Exit == "3:0" && records[0].Elapsed == "10:00", "merge live allocation with history, retain steps");
        Check(ResourceText.Seconds("1-02:04:00") == 93840 && Math.Abs(records[0].TimeFraction!.Value - 1d / 6) < .001 && ResourceText.Seconds("UNLIMITED") == null, "time limits are not computation completion");
        Check(ResourceText.Tres(records[0].Extras, "gres/gpu") == "2", "allocated GPU count");
    }
}
