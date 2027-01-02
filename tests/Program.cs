using System.Text;
using System.Text.Json;
using System.Diagnostics;
using System.IO;
using CodexMonitor;
using Cursor = CodexMonitor.Cursor;
using Route = CodexMonitor.Routing;
using Monitor = CodexMonitor;
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;

class Fake : ITransport
{
    public byte[] Data = [];
    public bool Offline;
    public DateTime Modified = DateTime.UtcNow;
    public long LastRead;
    public void Replace(string s) { Data = Encoding.UTF8.GetBytes(s); Modified = Modified.AddSeconds(1); }
    public async Task<List<LogFile>> List(CancellationToken ct)
    {
        await Task.Yield(); if (Offline) throw new IOException();
        return [new("rollout-test.jsonl", Data.Length, Modified)];
    }
    public Task<byte[]> Read(string file, long offset, int length, CancellationToken ct)
    {
        LastRead = offset;
        return Task.FromResult(Data.AsSpan((int)offset, Math.Min(length, Data.Length - (int)offset)).ToArray());
    }
}

partial class Test
{
    static int passed, failed;
    static readonly List<string> report = [];
    static void Log(string line) { report.Add(line); Console.WriteLine(line); }
    static void Check(bool ok, string name)
    {
        if (ok) passed++; else failed++;
        Log((ok ? "PASS  " : "FAIL  ") + name);
    }
    static readonly Source src = new() { Id = "unit" };
    static readonly DateTimeOffset now = DateTimeOffset.UtcNow.AddMinutes(-4);
    static int seq;
    static string Line(object p) => JsonSerializer.Serialize(new { timestamp = now.AddMilliseconds(++seq), type = "response_item", payload = p }) + "\n";
    static string Call(string id, string cmd) => Line(new { type = "function_call", name = "exec_command", call_id = id, arguments = new { cmd, workdir = "D:\\中文 空格\\project" } });
    static string Out(string id, object data) => Line(new { type = "function_call_output", call_id = id, output = data });
    static string Poll(string id, int sid, string chars = "") => Line(new { type = "function_call", name = "write_stdin", call_id = id, arguments = new { session_id = sid, chars } });
    static Job[] Make(string s)
    {
        var c = new Cursor { Session = "s", Turn = "t" };
        var state = new Correlator();
        foreach (string line in s.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var bytes = Encoding.UTF8.GetBytes(line); var records = Parser.Parse(bytes, c, DateTime.UtcNow);
            for (int i = 0; i < records.Count; i++) state.Apply(src, Entry.Create(src.Id, "", 0, bytes, records[i], i, records.Count));
            c.Offset += bytes.Length + 1;
        }
        return state.Snapshot();
    }
    static void Routes()
    {
        string nested = "wsl.exe -d Ubuntu-22.04 -- bash -lc \"ssh -J bastion -p 2222 me@gpu01 'nvidia-smi'\"";
        var a = Route.Detect("Windows", nested);
        Check(a.Host == "SSH · gpu01" && a.Inner == "nvidia-smi" && a.Chain.Contains("Ubuntu"), "nested Windows WSL SSH with jump host");
        Check(Route.Detect("Windows", "wsl.exe -d Ubuntu-24.04 -- bash -lc \"cmake --build build -j 8\"").Inner == "cmake --build build -j 8", "WSL inner command");
        Check(new[] { "echo ssh gpu01", "Write-Output 'ssh foo'", "# ssh foo", "cat file.sh", "wsl --list --verbose", "python script.py ssh" }.All(s => Route.Detect("Windows", s).Host == "Windows"), "no routing from echo/comment/arguments/control flags");
        Check(Route.Detect("Windows", @"& ""C:\Windows\System32\OpenSSH\ssh.exe"" gpu01").Interactive, "interactive SSH");
        var jobs = Make(Call("a", "echo ssh gpu01") + Call("b", "wsl -d Ubuntu -- ls") + Call("c", nested));
        Check(jobs.Select(j => j.Route.Host).Distinct().Count() == 3 && jobs[2].Route.Host == "SSH · gpu01", "one session three actual environments");
        Check(!Remote.Valid(new() { Host = "-o" }) && !Remote.Valid(new() { Host = "foo;bar" }) && Remote.Valid(new() { Host = "authorized-alias" }), "explicit SSH argument validation");
    }
    static async Task Correlation()
    {
        var start = Call("a", "build") + Call("b", "test");
        var running = Out("a", "Process running with session ID 42\nWall time: 1 seconds\nOutput:\none\n");
        var mid = Poll("p", 42) + Out("p", new { session_id = 42, output = "two\n" }) + Out("b", "Process exited with code 7\nOutput:\nfailed");
        var end = Poll("q", 42) + Out("q", "Process exited with code 0\nOutput:\nthree");
        var live = Make(start + running + mid);
        Check(live.Length == 2 && live[0].Status == Phase.Running && live[1].Exit == 7 && !live[0].Done, "concurrent early failure and ongoing poll");
        var done = Make(start + running + mid + end + end);
        Check(done.Length == 2 && done[0].Exit == 0 && done[0].Preview == "one\ntwo\nthree" && done[1].Preview == "failed", "multiple polls no duplication / no cross-talk");
        Check(Make(Out("x", new { exit_code = 3, output = "bad" }) + Call("x", "repeat") + Call("y", "repeat")) is [{ Exit: 3 }, { Status: Phase.Sent }], "out-of-order and identical commands");
        Check(Make(Call("z", "without code") + Out("z", "unconfirmed")).Single().Status == Phase.Unknown, "missing evidence remains unknown");
        Check(Make(Call("z", "cancel") + Line(new { type = "turn_aborted" })).Single().Status == Phase.Cancelled, "turn interruption");
        Check(Make(Call("a", "pending") + Line(new { type = "exec_approval_request", call_id = "a" })).Single().Status == Phase.Approval, "approval requested");
        Check(Make(Call("a", "pending") + Out("a", "rejected by user")).Single().Status == Phase.Denied, "explicit denial");
        var shell = Make(Call("i", "ssh gpu01") + Out("i", new { session_id = 9, output = "$ " }) + Poll("p", 9, "pwd\n") + Out("p", new { output = "/work", session_id = 9 })).Single();
        Check(shell.Route.Interactive && shell.Preview == "$ pwd\n/work" && shell.Exit == null, "interactive SSH visible stdin and output");
        var script = "await Promise.all([tools.exec_command({cmd:'echo first'}),tools.exec_command({cmd:`ssh cpu pwd`})]);";
        string call = Line(new { type = "custom_tool_call", name = "exec", call_id = "f", input = script });
        var wrap = Make(call + Line(new { type = "custom_tool_call_output", call_id = "f", output = new[] { new { text = "Script completed\nWall time 1 seconds\nOutput:\n" }, new { text = "[{\"exit_code\":0,\"output\":\"first\"},{\"exit_code\":2,\"output\":\"second\"}]" } } }));
        Check(wrap.Length == 2 && wrap[0].Exit == 0 && wrap[1].Exit == 2 && wrap[1].Route.Host == "SSH · cpu", "Code Mode parallel array by order");
        Check(Make(call + Out("f", "unmapped")).All(j => j.Status == Phase.Unknown && !j.Preview.Contains("unmapped")), "ambiguous parallel output withheld");
        string rpc(string method, object parameters) => JsonSerializer.Serialize(new { timestamp = now.AddSeconds(++seq), method, @params = parameters }) + "\n";
        string delta = rpc("item/commandExecution/outputDelta", new { threadId = "s", turnId = "t", itemId = "a", delta = "line 1\n" });
        var api = Make(rpc("item/started", new { threadId = "s", turnId = "t", item = new { type = "commandExecution", id = "a", command = "build", cwd = "/work" } }) + delta + delta +
            rpc("item/commandExecution/outputDelta", new { threadId = "s", turnId = "t", itemId = "a", delta = "line 2\n" }) +
            rpc("item/completed", new { threadId = "s", turnId = "t", item = new { type = "commandExecution", id = "a", exitCode = 0, aggregatedOutput = "line 1\nline 2\n", durationMs = 234 } })).Single();
        Check(api.Preview == "line 1\nline 2\n" && api.Delta && api.Exit == 0 && api.Seconds == .234, "official notifications and nonduplicated summary");
        var separated = Make(Line(new { type = "exec_command_begin", call_id = "r", command = new[] { "pwsh", "-c", "echo ok" } }) + Line(new { type = "exec_command_end", call_id = "r", stdout = "ok", stderr = "warning", exit_code = 0 })).Single();
        Check((await separated.Load(_ => throw new IOException())).Parts.Count == 2 && separated.Channel == "Separate streams", "separated stdout and stderr");
        Check(Make(Call("tr", "test") + Out("tr", "... 500 tokens truncated ...")).Single().Truncated, "upstream truncation");
    }
    static void PrivacyRules()
    {
        string s = "Authorization: Bearer SYNTHETIC_XYZ\n--password \"DEMO SECRET\"\nTOKEN=secret123\nsk-FAKE_ONLY_1234567\n-----BEGIN OPENSSH PRIVATE KEY-----\nNOT_REAL\n-----END OPENSSH PRIVATE KEY-----\nhttps://user:pwd@invalid/\n";
        string filtered = Privacy.Clean(s);
        Check(new[] { "SYNTHETIC", "DEMO", "secret123", "FAKE", "NOT_REAL", "user:pwd" }.All(word => !filtered.Contains(word)), "credentials / headers / private key / URL masking");
        Check(Privacy.Clean("\x1b[31mred\x1b[0m\n10%\r50%\r99%\x1b]0;danger\a") == "red\n99%", "ANSI and CR progress");
        Check(Make(Line(new { type = "message", content = "ssh should not run" }) + Line(new { type = "custom_tool_call", name = "exec", call_id = "f", input = "text('tools.exec_command({cmd:\"ssh fake\"})')" })).Length == 0, "ignore chat and quoted scripts");
    }
    static async Task Sources()
    {
        using var db = new IndexDb(":memory:");
        var state = new Correlator();
        var hosts = new[] { new Source { Type = "WSL", Host = "Ubuntu" }, new Source { Type = "SSH", Host = "gpu01" }, new Source { Type = "SSH", Host = "cpu02" } };
        var links = hosts.Select(_ => new Fake()).ToArray();
        var workers = hosts.Select((s, i) => new Collector(s, links[i], db, state, 90)).ToArray();
        string first = Call("same", "build") + Out("same", new { exit_code = 0, output = "all ok" });
        foreach (var link in links) link.Replace(first);
        await Task.WhenAll(workers.Select(c => c.Scan(default)));
        Check(state.Snapshot().Length == 3 && state.Snapshot().Select(j => j.Source).Distinct().Count() == 3, "three concurrent transports with same IDs");
        links[1].Offline = true;
        try { await workers[1].Scan(default); } catch (IOException) { }
        links[2].Replace(first + Call("other", "more")); await workers[2].Scan(default);
        Check(state.Snapshot().Length == 4 && state.Snapshot().All(j => j.Status != Phase.Failed), "disconnect isolated");
        links[1].Offline = false; links[1].Replace(first + Call("later", "recovered")); await workers[1].Scan(default);
        Check(links[1].LastRead > 0 && state.Snapshot().Length == 5, "remote offset resume");
        var restored = new Correlator();
        db.Replay(e => restored.Apply(hosts.First(s => s.Id == e.Source), e));
        await new Collector(hosts[1], links[1], db, restored, 90).Scan(default);
        Check(restored.Snapshot().Length == 5, "SQLite replay and restart");
        links[0].Replace(Call("new", "rotated")); await workers[0].Scan(default);
        Check(state.Snapshot().Length == 6, "truncate and replace");
        var stream = new Fake(); var d = new Correlator(); var reader = new Collector(src, stream, db, d, 90);
        var line = Call("half", "test").Replace("test", "中😀文");
        var encoded = Encoding.UTF8.GetBytes(line);
        stream.Data = encoded[..(Array.IndexOf(encoded, (byte)0xe4) + 1)];
        await reader.Scan(default); Check(d.Snapshot().Length == 0, "half a UTF-8 character held");
        stream.Data = encoded; await reader.Scan(default); Check(d.Snapshot().Single().Command == "中😀文", "complete UTF-8 after append");
        string longText = new string('甲', 430000) + "\n最后一行";
        string longJson = "{\"type\":\"function_call_output\",\"call_id\":\"half\",\"output\":\"" + longText.Replace("\n", "\\n") + "\"}\n";
        stream.Replace(line + longJson); await reader.Scan(default);
        var big = d.Snapshot().Single();
        var original = await big.Load(l => stream.Read(l.Path, l.Position, l.Size, default));
        Check(big.Preview.Length <= 420 && original.Text == longText, "multi-megabyte UTF-8 record and lazy reload");
        stream.Replace(line + longJson.Replace("甲", "乙"));
        Check((await big.Load(l => stream.Read(l.Path, l.Position, l.Size, default))).Incomplete, "refuse wrong file after rotation");
        db.Purge(0); int count = 0; db.Replay(_ => count++);
        Check(count == 0 && stream.Data.Length > 0, "purge index only");
    }
    static async Task<int> CheckHost(string host)
    {
        if (!SshLogin.Aliases().Contains(host)) return 2;
        var src = new Source { Type = "SSH", Host = host, Root = "~/.codex/sessions" };
        try
        {
            var login = await SshLogin.Resolve(src, default);
            Log("Credential available: " + WindowsVault.Exists(login.Key));
            using var transport = new Remote(src);
            var files = await transport.List(default);
            Log("PASS verified SSH login and remote directory enumeration, rollout files present: " + (files.Count > 0));
            var first = files.Where(f => f.Size > 0).MaxBy(f => f.Modified);
            if (first != null)
            {
                var bytes = await transport.Read(first.Path, 0, (int)Math.Min(first.Size, 16384), default);
                if (bytes.Length == 0) return 4;
                Log("PASS authorized read-only remote byte range");
            }
            return 0;
        }
        catch (DirectoryNotFoundException) { Log("PASS SSH login, remote sessions directory absent"); return 3; }
        catch (Exception e) { Log("Remote result: " + e.GetType().Name + " " + Collector.Error(e)); return 1; }
    }
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--storage-tab"]) return StorageTabCheck();
        if (args is ["--guide-bench"]) return GuideBench();
        if (args is ["--editor"]) return EditorChecks.Run();
        if (args is ["--clipboard"]) return ClipboardChecks.Run();
        if (args is ["--published-release"])
        {
            var result = ProductInfo.Check(CancellationToken.None).GetAwaiter().GetResult();
            Console.WriteLine(result.Message);
            return result.Message.Contains("You're up to date.") ? 0 : 1;
        }
        if (args is ["--render-icon"]) return ExportIcon();
        if (args is ["--measure", var number, var duration]) return Footprint.Run(int.Parse(number), int.Parse(duration));
        if (AskPass.Handle(args)) return Environment.ExitCode;
        if (args is ["--sample-nodes", var site]) return SampleNodes(site).GetAwaiter().GetResult();
        if (args is ["--sample-local"]) return CheckSampling(null).GetAwaiter().GetResult();
        if (args is ["--remote-tail", var tailAlias]) return RoundTrip(tailAlias, true).GetAwaiter().GetResult();
        if (args is ["--sample-remote", var machine]) return CheckSampling(machine).GetAwaiter().GetResult();
        if (args is ["--remote-roundtrip", var alias]) return RoundTrip(alias).GetAwaiter().GetResult();
        if (args is ["--remote-check", var host]) return CheckHost(host).GetAwaiter().GetResult();
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        SampleTests(); Routes(); Correlation().GetAwaiter().GetResult(); PrivacyRules(); Sources().GetAwaiter().GetResult(); ActivityChecks(); Regression(); Portability(); HostKeyChecks(); UpdateChecks();
        ExecutionChecks().GetAwaiter().GetResult();
        GuideChecks();
        StorageChecks();
        SelectionChecks();
        var d = Linux.Discover(true).GetAwaiter().GetResult();
        Log("WSL observed " + d.Length + " (running " + d.Count(x => x.Running) + ")");
        Log($"{passed} passed, {failed} failed");
        Directory.CreateDirectory("evidence"); File.WriteAllLines("evidence/automated.txt", report);
        return failed;
    }
}
