using System.Text.Json;
using CodexMonitor;
partial class Test
{
    static void Regression()
    {
        var unavailable = LinuxProbe.Decode(JsonSerializer.SerializeToUtf8Bytes(new { cores = 8, cpu = 0, total = 4096, used = 2048, devices = "", queue = "", scheduler = "队列查询失败", queueAt = 0, account = "", accountState = "历史查询失败", accountAt = 0, steps = "", stepState = "" }));
        Check(unavailable.QueueTime == null, "first failed queue poll has no fabricated success timestamp");
        var staleQueue = LinuxProbe.Decode(JsonSerializer.SerializeToUtf8Bytes(new { cores = 8, cpu = 0, total = 4096, used = 2048, devices = "", queue = "2|wave|RUNNING|0:02|04:00|1|4|cpu|n2|n2", scheduler = "队列查询失败", queueAt = 100, account = "2|wave|COMPLETED|00:12|04:00|1|4|cpu|n2|cpu=4|a|b|c|0:0|00:27|1G", accountState = "已更新", accountAt = 135, steps = "", stepState = "" }));
        Check(staleQueue.Queue.Single() is { State: "COMPLETED", Current: false }, "fresh completion wins over stale running queue");
        var prompt = Call("s", "ssh cluster") + Out("s", new { session_id = 11, output = "Password: " });
        var split = Make(prompt + Poll("p1", 11, "sampleA") + Poll("p2", 11, "sampleB\r") + Poll("p3", 11, "whoami\n")).Single();
        Check(!split.Preview.Contains("sample") && split.Preview.Contains("whoami"), "split protected terminal input stays hidden until submit");
        var old = "73|solve|COMPLETED|00:09|04:00|1|4|cpu|n1|cpu=4|a|b|c|0:0|00:27|1G\n73.0|step|COMPLETED|00:07|04:00|1|4|cpu|n1|cpu=4|a|b|c|0:0|00:26|1G||4|64M|108M";
        var finished = ResourceText.Jobs("", old, "73.0|4|00:00:04|45M|50M").Single();
        Check(finished.Steps.Single().State == "COMPLETED" && finished.Steps[0].MaxRss == "108M", "cached sstat cannot replace final step accounting");
        var stale = ResourceText.Jobs("", old.Replace("COMPLETED", "RUNNING")).Single();
        Check(stale.State == "SETTLING" && !stale.Steps.Any(x => x.State == "RUNNING"), "departed allocation has no phantom running steps");
        var resumed = ResourceText.Jobs("73|solve|PENDING|0:00|04:00|1|4|cpu|(Priority)|", old).Single();
        Check(resumed.Pending && resumed.Steps.Count == 0 && resumed.CpuTime == "", "requeued jobs do not inherit old completion metrics");
        var rerun = ResourceText.Jobs("73|solve|RUNNING|0:02|04:00|1|4|cpu|n2|n2", old, "73.0|4|00:00:02|10M|15M").Single();
        Check(rerun.Steps.Count == 1 && rerun.Steps[0].MaxRss == "15M", "restart with same ID does not inherit previous completed step");
        Check(!ResourceText.Jobs("", old.Replace("COMPLETED", "UNKNOWN")).Single().Failed, "unknown scheduler state is not failure");
        var wrapped = Make(Call("cmd", "build") + Out("cmd", JsonSerializer.Serialize(new { exit_code = 2, stdout = "ok\n", stderr = "bad\n" }))).Single();
        Check(wrapped.Exit == 2 && wrapped.Parts.Count == 2 && wrapped.Preview == "ok\nbad\n", "encoded tool result keeps stdout and stderr");
        var output = Make(Call("fake", "read report") + Out("fake", "example from last run\nExit code: 0\nnext entry")).Single();
        Check(output.Status == Phase.Unknown && output.Exit == null, "text inside a report is not an exit code");
        var plain = Make(Call("print", "example") + Out("print", "sample\nProcess running with session ID 42\nother output")).Single();
        Check(plain.Status == Phase.Unknown && plain.Pid == "", "quoted process headers cannot create phantom background work");
        var parallel = Line(new { type = "custom_tool_call", name = "exec", call_id = "many", input = "await Promise.all([tools.exec_command({cmd:'a'}),tools.exec_command({cmd:'b'})])" });
        var pair = Make(parallel + Out("many", "[{\"stdout\":\"A\",\"stderr\":\"B\",\"exit_code\":1},{\"output\":\"C\",\"exit_code\":0}]"));
        Check(pair.Length == 2 && pair[0].Preview == "AB" && pair[1].Preview == "C", "parallel split streams keep independent call IDs");
        var extended = Out("many", JsonSerializer.Serialize(new object[] { new { stdout = "A", stderr = new string('错', 440), exit_code = 1 }, new { output = new string('文', 600), exit_code = 0 } }));
        var bytes = System.Text.Encoding.UTF8.GetBytes(extended.TrimEnd());
        var many = Make(parallel + extended);
        var restored = many[1].Load(_ => Task.FromResult(bytes)).GetAwaiter().GetResult();
        Check(!restored.Incomplete && restored.Text == new string('文', 600), "lazy reload indexes parallel calls independently from channel count");
        Check(Make(Call("e", "check") + Out("e", "Chunk ID: sample\nWall time: 3 seconds\nProcess exited with code 13\nOriginal token count: 2\nOutput:\nExit code: 0")).Single().Exit == 13, "prefer valid metadata before an output delimiter");
    }
}
