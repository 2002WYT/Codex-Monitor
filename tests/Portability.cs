using CodexMonitor;
using System.IO;
using System.Text.Json;

partial class Test
{
    static async Task<int> SampleNodes(string alias)
    {
        if (!SshLogin.Aliases().Contains(alias)) return 2;
        try
        {
            using var probe = new LinuxProbe(new Source { Type = "SSH", Host = alias, Root = "~/.codex/sessions" });
            using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            var data = await probe.Nodes(ct.Token);
            var n = data.Nodes;
            Console.WriteLine($"Compute nodes: {data.Status}, visible {n.Length}, capacity tables {data.Capacities.Length}, sizes {data.Capacities.SelectMany(p => p.RunnableJobs.Keys).Distinct().Count()}, partitions {n.SelectMany(x => x.Partitions).Distinct().Count()}, CPU {n.Count(x => x.Allocated.HasValue && x.Total.HasValue)}, load {n.Count(x => x.Load.HasValue)}, free {n.Count(x => x.Free.HasValue)}, GPU {n.Count(x => x.GPU.Length > 0)}");
            return data.Status == "已更新" ? 0 : 1;
        }
        catch (Exception e) { Console.WriteLine("Read failed: " + e.GetType().Name); return 1; }
    }
    static async Task VerifyLocalSignals()
    {
        var dir = Path.Combine(Verification.StressFolder, "change signal");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "rollout-one.jsonl");
        File.WriteAllText(file, Call("local1", "read") + Out("local1", new { exit_code = 0, output = "first" }));
        using var db = new IndexDb(":memory:");
        var state = new Correlator();
        var source = new Source { Root = dir };
        var files = new Files(source);
        var collector = new Collector(source, files, db, state, 90);
        await collector.Scan(default);
        File.AppendAllText(file, Call("local2", "read") + Out("local2", new { exit_code = 0, output = "second" }));
        var report = await collector.Scan(default, [file]);
        Check(state.Snapshot().Length == 2 && report.Files >= 1 && report.Events >= 4, "fast path for an append reads changed file and retains totals");
        File.WriteAllText(file, Call("local3", "command") + Out("local3", new { exit_code = 0, output = "different" }));
        await collector.Scan(default, [file]);
        Check(state.Snapshot().Any(j => j.Preview == "different"), "incremental notification handles truncate and rewrite");
        await collector.Scan(default, [Path.Combine(Verification.StressFolder, "rollout-synthetic.jsonl")]);
        Check(state.Snapshot().Length == 3, "unexpected event outside source falls back to a scoped scan");
    }
    static void Portability()
    {
        const string listing = " NAME              ÉTAT              VERSION\r\n* Ubuntu-22.04      En cours d'exécution    2\r\n  Research Linux    Arrêté                  2\r\n";
        Check(Linux.ParseList(listing) is [{ Default: true, Running: true }, { Name: "Research Linux", Running: false }], "localized WSL list with spaces");
        var running = Linux.DecodeList(System.Text.Encoding.Unicode.GetBytes("\ufeffResearch Linux\r\n"));
        Check(Linux.ParseList(listing, running) is [{ Running: false }, { Running: true }], "running WSL names override localized state without starting a distro");
        Check(Linux.ParseList(listing, "").All(d => !d.Running), "empty list reports no active distributions");
        Check(new Options().Language == "en" && Options.RestoreSettings("{}").Language == "en", "English first launch and upgrade defaults");
        foreach (var (old, key) in new[] { ("执行环境", "environment"), ("主机", "host"), ("项目", "project"), ("会话", "session"), ("总时间线", "timeline") })
        {
            var migrated = Options.RestoreSettings(JsonSerializer.Serialize(new { Group = old, Language = "zh-cn" }));
            var roundtrip = Options.RestoreSettings(JsonSerializer.Serialize(migrated));
            Check(roundtrip.Group == key && roundtrip.Language == "zh-CN", "retain language and grouping " + key);
        }
        Check(Options.RestoreSettings("{\"Language\":\"unsupported\"}").Language == "en", "unknown locale falls back to English");
        var baseDir = Path.Combine(Verification.StressFolder, "portable test 中文");
        var home = Path.Combine(baseDir, ".codex");
        var root = Path.Combine(home, "sessions");
        var empty = Path.Combine(baseDir, "custom", "sessions");
        var day = Path.Combine(root, "2025", "12", "13");
        Directory.CreateDirectory(day);
        Directory.CreateDirectory(empty);
        File.WriteAllText(Path.Combine(day, "rollout-example.jsonl"), "{}\n");
        File.WriteAllText(Path.Combine(day, "unrelated.jsonl"), "{}\n");
        Check(CodexDiscovery.SessionsUnder(root) == root && CodexDiscovery.SessionsUnder(home) == root, "discovery accepts home or sessions without doubling folder");
        var hits = CodexDiscovery.Scan([(empty, "CODEX_HOME"), (root, "profile"), (root.ToUpperInvariant(), "other"), (Path.Combine(baseDir, "missing"), "missing"), (@"\\not-a-server\test", "UNC")], default);
        Check(hits.Count == 2 && hits[0].Count == 1 && hits[1].Count == 0, "directory discovery ranks real sessions first, skips duplicates and network paths");
        Check(CodexDiscovery.Inspect(baseDir, "manual", default).Path == root, "manual selection of user directory resolves .codex/sessions");
        Check(CodexDiscovery.Inspect(Path.Combine(baseDir, "absent"), "manual", default).Issue.Length > 0, "discovery explains missing directories");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        try { CodexDiscovery.Scan([(root, "empty")], cts.Token); Check(false, "discovery cancellation"); }
        catch (OperationCanceledException) { Check(true, "discovery cancellation"); }
        var inventory = ComputeSnapshot.Parse("cn01|cpu*|mixed|4/12/0/16|2.75|32768|14876|gpu:a100:2(S:0-1)\ncn01|debug|mixed|4/12/0/16|2.75|32768|14876|gpu:a100:2(S:0-1)\ncn02|cpu|idle*|0/16/0/16|N/A|32768|18446744073709551615|(null)");
        Check(inventory.Nodes.Length == 2 && inventory.Nodes[0].Partitions.SequenceEqual(new[] { "cpu", "debug" }), "one node in two partitions counted once");
        Check(inventory.Nodes[0] is { Total: 16, Allocated: 4, Load: 2.75, Group: "使用中", GPU: "a100 × 2" } && inventory.Nodes[0].Free == 14876L * 1048576, "sinfo load and allocated CPUs kept distinct from GPU and free memory");
        Check(inventory.Nodes[1] is { Group: "不可用", Load: null, Free: null, GPU: "" }, "unavailable metrics and unresponsive idle nodes");
        var range = "cpu[001-003,010],rack[1-3]n[10-20],single";
        Check(new[] { "cpu001", "cpu010", "rack2n15", "single" }.All(x => ComputeSnapshot.Assigned(range, x)) && !ComputeSnapshot.Assigned(range, "cpu1") && !ComputeSnapshot.Assigned(range, "rack4n15"), "Slurm multidimensional nodelist membership");
        var pool = ComputeSnapshot.Parse("公共partition：\nPartition 可用GPU数量\nlab 48\nbeta 13\n\n可运行作业数量（按GPU规模）：\nPartition 1卡GPU 2卡GPU 4卡GPU 8卡GPU\nlab 48 21 8 2\nbeta 13 5 0 0\n");
        Check(pool.Status == "已更新" && pool.Nodes.Length == 0, "partition capacity output is a valid scheduler response");
        Check(pool.Capacities.Length == 2 && pool.Capacities[0].FreeCards == 48 && pool.Capacities[0].RunnableJobs[4] == 8 && pool.Capacities[1].RunnableJobs[8] == 0, "GPU job size capacity parsed separately from available device count");
        var english = ComputeSnapshot.Parse("PARTITION | Available GPUs\np1 | 4\nPartition 1GPU 2GPUs\np1 4 2\n");
        Check(english.Capacities is [{ FreeCards: 4 }] && english.Capacities[0].RunnableJobs[2] == 2, "English GPU capacity table");
        var mixed = ComputeSnapshot.Parse("gpu01|gpu|MIXED|12/20/0/32|0.42|262144|100000|gpu:h100:4(S:0-3)\ncpu01|cpu|idle|0/48/0/48|0|524288|332800|(null)");
        Check(mixed.Nodes.Length == 2 && mixed.Nodes[0].GPU == "h100 × 4" && mixed.Capacities.Length == 0, "mixed CPU GPU uses node list");
        var basic = ComputeSnapshot.Parse("cn001|legacy*|idle|48|131072");
        Check(basic.Nodes is [{ Total: 48, Allocated: null, Load: null, Free: null, Memory: 137438953472 }], "limited Slurm format preserves unknown values");
        Check(ComputeSnapshot.Parse("NODELIST NODES PARTITION STATE\nn001 1 cpu* idle\nn002 1 gpu mixed").Nodes.Length == 2, "standard sinfo -N defaults with header");
        Check(ComputeSnapshot.Parse("Partition FreeCPUs\ncpu 24\n").Status != "已更新" && ComputeSnapshot.Parse("one|two|three|four|five|six|seven|eight").Nodes.Length == 0, "unsupported formats never fabricate nodes or GPUs");
        Check(ComputeSnapshot.Parse("Partition 可用GPU数量\np1 8\nPartition 1卡GPU 2卡GPU\np1 8 4\nPartition 可用GPU数量\np1 8\n").Capacities[0].RunnableJobs.Count == 2, "repeated capacity headers preserve request sizes");
        Check(ComputeSnapshot.Parse("Partition 1卡GPU 2卡GPU\np1 -1 -2\n").Status != "已更新", "invalid capacity counts rejected");
        var pipes = ComputeSnapshot.Parse("Partition|1 GPU|2 GPUs|4 GPUs|8 GPUs\nlab|8|4|2|1");
        Check(pipes.Nodes.Length == 0 && pipes.Capacities.Length == 1 && pipes.Capacities[0].RunnableJobs[8] == 1, "numeric capacity columns cannot be mistaken for a limited node list");
        var flags = new List<string>();
        SshLogin.AddTarget(flags, new ClusterProfile("test", "compute", "alice@CAMPUS", 2200).Connection());
        Check(flags.SequenceEqual(new[] { "-p", "2200", "-l", "alice@CAMPUS", "compute" }), "standalone profile preserves port and institution name");
        var keyFile = Path.Combine(baseDir, "test key");
        File.WriteAllText(keyFile, "not a real key");
        var keyProfile = new ClusterProfile("cluster", "cluster.example", "example", 2202, keyFile);
        var keyOptions = Options.RestoreSettings(JsonSerializer.Serialize(new Options { Servers = [keyProfile] }));
        var keySource = keyOptions.Servers.Single().Connection();
        var keyArgs = new List<string>();
        SshLogin.AddAuthentication(keyArgs, keySource, true);
        SshLogin.AddTarget(keyArgs, keySource);
        Check(keySource.IdentityFile == keyFile && keyArgs.Contains("IdentitiesOnly=yes") && keyArgs.Contains("PreferredAuthentications=publickey") &&
            !keyArgs.Contains("PreferredAuthentications=password") && keyArgs.Contains("BatchMode=yes") &&
            keyArgs.TakeLast(7).SequenceEqual(new[] { "-i", keyFile, "-p", "2202", "-l", "example", "cluster.example" }), "explicit SSH identity survives saved profile, spaces and password precedence");
        Check(SshLogin.KeyPath("missing") == null && SshLogin.KeyPath(@"\\untrusted\share\id") == null && SshLogin.KeyPath(keyFile + ".pub") == null, "reject invalid identity paths");
        var both = keyProfile with { UsePasswordWithKey = true };
        var paired = Options.RestoreSettings(JsonSerializer.Serialize(new Options { Servers = [both] })).Servers.Single().Connection();
        var dualFlags = new List<string>();
        SshLogin.AddAuthentication(dualFlags, paired, true);
        SshLogin.AddTarget(dualFlags, paired);
        Check(SshLogin.MayUsePassword(paired) && !SshLogin.MayUsePassword(keySource) && dualFlags.Contains("PreferredAuthentications=publickey,password")
            && dualFlags.Contains("BatchMode=no") && dualFlags.Contains("PasswordAuthentication=yes") && dualFlags.Contains(keyFile), "key and password authentication together");
        dualFlags.Clear(); SshLogin.AddAuthentication(dualFlags, paired, false);
        Check(dualFlags.Contains("PreferredAuthentications=publickey") && dualFlags.Contains("BatchMode=yes"), "missing saved password falls back to configured key only");
        var oldServer = Options.RestoreSettings("""{"Servers":[{"Host":"example","Name":"old"}]}""").Servers.Single().Connection();
        var loginArgs = new List<string>(); SshLogin.AddAuthentication(loginArgs, oldServer, true);
        Check(!SshLogin.HasIdentity(oldServer) && loginArgs.Contains("PreferredAuthentications=password"), "legacy password profiles work without identity file");
        Check(!new ClusterProfile("test", "h", "a", 65536).Valid, "invalid server port rejected");
        Check(DesktopStats.Rate(100, 3100, 2) == 1500 && DesktopStats.Rate(3000, 0, 1) == null && DesktopStats.Rate(4, 5, 0) == null, "adapter throughput handles counters resetting after reconnect");
        var traffic = new DesktopStats("", [], null, null, null, null, null, null, [], [new("wired", 1024, 2048, 1000), new("vEthernet (WSL)", 2000, 3000, 1000)], TimeSpan.Zero);
        Check(traffic.Receive == 1024 && traffic.Send == 2048, "default network excludes traffic on WSL virtual adapters");
        var values = new Dictionary<string, double> { { "pid_10_luid_X_phys_0_eng_0_engtype_3D", 21 }, { "pid_11_luid_X_phys_0_eng_0_engtype_3D", 45 }, { "pid_10_luid_X_phys_0_eng_4_engtype_Copy", 56 }, { "pid_10_luid_Y_phys_0_eng_0_engtype_3D", 89 } };
        Check(DesktopStats.EngineLoad("luid_X_phys_0", values) == 66 && DesktopStats.EngineLoad("luid_Z_phys_0", values) == null, "GPU engine aggregation stays per-adapter and does not sum parallel engines");
        Check(DesktopStats.Speed(0) == "0 B/s" && DesktopStats.Speed(1048576) == "1 MB/s" && DesktopStats.Speed(null) == "—", "throughput format preserves unavailable samples");
        VerifyLocalSignals().GetAwaiter().GetResult();
        var options = Options.RestoreSettings("""{"Sources":[{"Id":"one"},{"Id":"one"},null],"Servers":[null],"SampleSeconds":0,"Pinned":null,"Fonts":null}""");
        Check(options.Sources.Count == 1 && options.Servers.Count == 0 && options.Fonts.Count == 0 && options.SampleSeconds == 2 && options.Pinned.Count == 0, "restore incomplete or duplicate settings without duplicate collectors");
        var keep = new Options { SidebarWidth = 311, ColorMode = "light", Accent = "sky", StartPage = "performance", Servers = [new("Lab", "cluster")] };
        var reload = Options.RestoreSettings(System.Text.Json.JsonSerializer.Serialize(keep));
        Check(reload.SidebarWidth == 311 && reload.ColorMode == "light" && reload.Accent == "sky" && reload.StartPage == "performance" && reload.Servers[0].Host == "cluster", "server profiles, appearance and sidebar preference round trip");
        var installed = new Version(1, 5, 0, 0);
        UpdateResult Release(string text) => ProductInfo.Read(System.Net.HttpStatusCode.OK, text, installed);
        Check(Release("{\"tag_name\":\"v1.6.0\"}").Newer && !Release("{\"tag_name\":\"v1.5.0\"}").Newer, "release check compares semantic versions without assembly revision");
        Check(!Release("{\"tag_name\":\"v2.0.0\",\"draft\":true}").Newer && !Release("{\"tag_name\":\"v2.0.0\",\"prerelease\":true}").Newer, "skip draft and preview releases");
        Check(Release("{\"tag_name\":\"v1.6.1\"}").Tag == "v1.6.1", "newer version passes the validated release tag to updater");
        Check(!Release("{\"tag_name\":\"v1.6.1/../file\"}").Newer, "release tag must not inject path components");
        Check(!Release("[]").Newer && !Release("not JSON").Newer && !Release("{\"tag_name\":\"bad\"}").Newer, "invalid release metadata is ignored");
        Check(!ProductInfo.Read(System.Net.HttpStatusCode.NotFound, "", installed).Newer && !ProductInfo.Read(System.Net.HttpStatusCode.TooManyRequests, "", installed).Newer, "empty releases and throttling are not newer versions");
        Check(Remote.Valid(new Source { Type = "SSH", Host = "lab", User = "student@CAMPUS" }), "SSH account names can include an institution suffix");
        Check(!Remote.Valid(new Source { Type = "SSH", Host = "node\n" }) && !Remote.Valid(new Source { Type = "SSH", Host = "-badparam" }), "SSH host fields reject control characters and options");
    }
}
