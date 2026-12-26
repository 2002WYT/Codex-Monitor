using System.Text.Json;
using CodexMonitor;

partial class Test
{
    static async Task ExecutionChecks()
    {
        Check(!new Options().ShowImportance && !Options.RestoreSettings("{\"Compact\":true}").ShowImportance,
            "importance defaults off in new and upgraded profiles");
        Check(Options.RestoreSettings(JsonSerializer.Serialize(new Options { ShowImportance = true })).ShowImportance,
            "explicit importance preference survives a settings round trip");
        long started = now.ToUnixTimeMilliseconds();
        string Record(string id, string script, string body = "ok", int exit = 0, string turn = "t", string session = "s") =>
            JsonSerializer.Serialize(new
            {
                timestamp = now.AddSeconds(2), type = "event_msg",
                payload = new
                {
                    type = "item_completed", thread_id = session, turn_id = turn, started_at_ms = started, completed_at_ms = started + 1250,
                    item = new
                    {
                        type = "CommandExecution", id, process_id = "789", source = "unified_exec_startup",
                        command = new[] { @"C:\Program Files\PowerShell\7\pwsh.exe", "-Command", script },
                        cwd = @"D:\demo dir", status = exit == 0 ? "completed" : "failed", aggregated_output = body, exit_code = exit,
                        duration = new { secs = 1, nanos = 250000000 }
                    }
                }
            }) + "\n";
        string Wrapper(string id, string js) => Line(new { type = "custom_tool_call", name = "exec", call_id = id, input = js });
        string wrapper = Wrapper("outer", "await eval(load('ps'))('Get-Date');");
        string inferred = Wrapper("direct", "text(await tools.exec_command({cmd:'Get-Date'}))");
        var one = Record("exec-a", "Get-Date");
        var failed = Record("exec-b", "ssh gpu01 \"echo 'two words'\"", "failure", 42);
        var eventOnly = Make(one).Single();
        Check(eventOnly.Id == "exec-a" && eventOnly.Command == "Get-Date" && eventOnly.Preview == "ok" &&
            eventOnly.Status == Phase.Success && eventOnly.Done && eventOnly.Dir == @"D:\demo dir" &&
            eventOnly.Start.ToUnixTimeMilliseconds() == started && eventOnly.Updated.ToUnixTimeMilliseconds() == started + 1250 &&
            eventOnly.Seconds == 1.25, "rollout completion carries actual command, times and result without a begin event");
        var both = Make(wrapper + one + failed + Out("outer", "arbitrary text"));
        Check(both.Length == 2 && both.Any(j => j.Route.Host == "SSH · gpu01" && j.Exit == 42 &&
            j.Status == Phase.Failed && j.Preview == "failure" && j.Command.Contains("\"echo 'two words'\"")),
            "unknown wrapper runs multiple processes with quoted SSH arguments and independent exit codes");
        string directResult = Line(new { type = "custom_tool_call_output", call_id = "direct", output = "wrapper text" });
        Check(Make(inferred + one + directResult + one).Single().Id == "exec-a" &&
            Make(inferred + directResult + one).Single().Preview == "ok", "native items supersede different Code Mode call IDs in either order");
        Check(Make(inferred + directResult + Record("exec-a", "another", turn: "next")).Length == 2,
            "native execution in a different turn does not hide a fallback");
        Check(Make(one + Record("exec-repeat", "Get-Date") + Record("exec-a", "Get-Date", session: "s2")).Length == 3,
            "identical simultaneous commands with distinct IDs or threads remain distinct");
        var start = Line(new { type = "item_started", thread_id = "s", turn_id = "t",
            item = new { type = "CommandExecution", id = "exec-a", command = new[] { "/bin/bash", "-lc", "Get-Date" } } });
        var delta = Line(new { type = "output_delta", item_id = "exec-a", delta = "o" });
        Check(Make(start + delta).Single() is { Status: Phase.Running, Preview: "o" } &&
            Make(start + delta + one).Single() is { Done: true, Preview: "ok", Exit: 0 }, "rollout start, output delta and summary form one job");
        Check(Make(Line(new { type = "item_completed", item = new { type = "AgentMessage", id = "msg", command = "example" } })).Length == 0,
            "ignore non-execution items");
        Check(Make(Record("secure", "echo TOKEN=sample-secret", "password=demo-secret")).All(j =>
            !j.Command.Contains("sample-secret") && !j.Preview.Contains("demo-secret")), "redact native command and aggregate output");
        Check(eventOnly.Importance == Importance.Low && Make(Record("fail", "Get-Date", exit: 1)).Single().Importance == Importance.High &&
            CommandRank.Level(Phase.Approval, Purpose.Inspection) == Importance.High, "failed and pending approval override query priority");
        Check(Make(Record("build", "dotnet build")).Single().Importance == Importance.Normal &&
            Make(Record("submit", "ssh gpu01 \"sbatch solve.sh\"")).Single().Importance == Importance.High &&
            Make(Record("check", "wsl -d Ubuntu -- git status --short")).Single().Importance == Importance.Low, "prioritize actual nested host command");
        Check(CommandRank.Identify("echo 'rm -rf sample'") == Purpose.Inspection &&
            CommandRank.Identify("Get-Date; Remove-Item sample") == Purpose.Change &&
            CommandRank.Identify("git status > status.txt") == Purpose.General, "command importance respects quotes and compound commands");
        Check(CommandRank.Identify("$dir='lab'; $last=(Get-ChildItem $dir | Sort-Object Name | Select-Object -First 1).FullName;\nGet-Content $last | Where-Object { $_ -match 'ready' }") == Purpose.Inspection &&
            CommandRank.Identify("$x=Get-Process; if ($x) { Stop-Process -Id 1 }") == Purpose.Change,
            "PowerShell query helpers and process changes have distinct priorities");
        var setup = "$ErrorActionPreference = 'Stop'; Get-Location\n";
        Check(Row.DistinctLines(setup + "pwd", setup + "ls") == "… pwd" &&
            Row.DistinctLines("echo 2", "echo 1") == "echo 2", "collapse shared setup lines only");

        using var db = new IndexDb(":memory:");
        var state = new Correlator();
        var link = new Fake();
        string log = JsonSerializer.Serialize(new { type = "session_meta", payload = new { id = "s" } }) + "\n" +
            Line(new { type = "task_started", turn_id = "t" }) + inferred + directResult + one + failed;
        link.Replace(log);
        var file = (await link.List(default)).Single();
        db.Save(src.Id, file.Path, new Cursor { Offset = file.Size, Modified = file.Modified }, []);
        var collector = new Collector(src, link, db, state, 90);
        await collector.Scan(default);
        Check(state.Snapshot().Length == 2 && db.Get(src.Id, file.Path)?.Format == Cursor.CurrentFormat, "upgrade rescans even an unchanged file at EOF");
        var restarted = new Correlator();
        db.Replay(e => restarted.Apply(src, e));
        var next = new Collector(src, link, db, restarted, 90);
        link.LastRead = -1;
        await next.Scan(default);
        Check(restarted.Snapshot().Length == 2 && link.LastRead == -1, "restart replays exactly once and current cursor avoids rescanning");
        var cmd = "Write-Output " + new string('a', 1200);
        var output = new string('文', 2400);
        var later = Record("exec-c", cmd, output);
        link.Replace(log + later[..^2]); await next.Scan(default);
        Check(restarted.Snapshot().Length == 2, "partially flushed execution remains pending");
        restarted = new Correlator();
        db.Replay(e => restarted.Apply(src, e));
        next = new Collector(src, link, db, restarted, 90);
        link.Replace(log + later); await next.Scan(default);
        var last = restarted.Snapshot().Single(j => j.Id == "exec-c");
        int reads = 0;
        var loaded = await last.Load(l => { reads++; return link.Read(l.Path, l.Position, l.Size, default); });
        Check(!loaded.Incomplete && loaded.Command == cmd && loaded.Text == output && reads == 1, "long execution reloads command and output in a single read");
        var burst = string.Concat(Enumerable.Range(0, 220).Select(n => Record("burst-" + n, "same command", output)));
        link.Replace(log + later + burst);
        await next.Scan(default);
        Check(restarted.Snapshot().Length == 223, "bursts spanning read chunks preserve every repeat");
        var damaged = new Fake();
        var recovery = new Correlator();
        var source = new Source { Id = "recovery" };
        var tail = new Collector(source, damaged, db, recovery, 90) { MaxLine = 2048 };
        damaged.Replace(new string('x', 3500));
        await tail.Scan(default);
        damaged.Replace(new string('x', 3500) + "\n{broken data}\n" + one);
        await tail.Scan(default);
        Check(recovery.Snapshot().Single().Id == "exec-a" && db.Get(source.Id, file.Path)?.Bad == 2,
            "oversized and malformed lines cannot block subsequent commands");
        damaged.Replace(new string('x', 3500) + "\n{broken data}\n" + one.Replace("exec-a", "exec-z"));
        await tail.Scan(default);
        Check(recovery.Snapshot().Length == 2, "same-length rewrite with an unchanged tail rescans the changed file");
    }
}
