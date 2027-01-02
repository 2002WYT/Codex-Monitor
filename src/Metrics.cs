using System.Diagnostics;
using System.Runtime.InteropServices;
namespace CodexMonitor;

public record DeviceSample(string Name, double? Busy, long? Used, long? Total, double? Temperature) { public long? Shared { get; init; } }
public record JobStep(string Id, string State, string Elapsed, string Tasks, string Cpu, string AverageMemory, string MaxRss, string Usage);
public record BatchJob(string Id, string Name, string State, string Elapsed, string Limit, string Nodes, string Cores, string Partition, string Reason, string Extras)
{
    public string Submit = "", Start = "", End = "", Remaining = "", Exit = "", ReqMemory = "", CpuTime = "", Usage = "", NodeList = "";
    public bool Current;
    public List<JobStep> Steps = [];
    public bool Pending => State is "PENDING" or "CONFIGURING" or "REQUEUED";
    public bool Running => State is "RUNNING" or "COMPLETING" or "SUSPENDED" or "RESIZING";
    public bool Failed => !Current && State is not ("COMPLETED" or "RUNNING" or "PENDING" or "COMPLETING" or "UNKNOWN" or "SETTLING");
    public double? TimeFraction => ResourceText.Seconds(Elapsed) is { } e && ResourceText.Seconds(Limit) is > 0 and var l ? Math.Clamp((double)e / l, 0, 1) : null;
}
public record MachineSample(DateTimeOffset At, int Cores, double? Cpu, long Used, long Total, DeviceSample[] Devices, BatchJob[] Queue, string Scheduler, DateTimeOffset? QueueTime = null, string Accounting = "", string Steps = "", DateTimeOffset? AccountTime = null, DateTimeOffset? StepTime = null) { public DesktopStats? Desktop { get; init; } public int RejectedRows { get; init; } public bool ControllerOnly { get; init; } }
public static class ResourceText
{
    public static string Percent(double? d) => d is double x ? x.ToString("0.#", Locale.Culture) + "%" : "—";
    public static string Memory(long? b) => b switch
    {
        null => "—",
        >= 1073741824 => string.Create(Locale.Culture, $"{b / 1073741824d:0.##} GB"),
        _ => string.Create(Locale.Culture, $"{b / 1048576d:0.#} MB")
    };
    public static long? Seconds(string s)
    {
        var m = Regex.Match(s, @"^(?:(\d+)-)?(?:(\d+):)?(\d+):(\d+)$");
        if (!m.Success) return null;
        long Read(int k) => int.TryParse(m.Groups[k].Value, out int n) ? n : 0;
        return Read(1) * 86400 + Read(2) * 3600 + Read(3) * 60 + Read(4);
    }
    public static double? Number(string text) => double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) && value >= 0 ? value : null;
    public static DeviceSample[] Cards(string csv)
    {
        List<DeviceSample> cards = [];
        foreach (var line in csv.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var cols = line.Split(',', StringSplitOptions.TrimEntries);
            if (cols.Length < 6 || !int.TryParse(cols[0], out _)) continue;
            cards.Add(new(Privacy.Clean(cols[1]), Number(cols[2]), (long?)(Number(cols[3]) * 1048576), (long?)(Number(cols[4]) * 1048576), Number(cols[5])));
        }
        return cards.ToArray();
    }
    public static BatchJob[] Jobs(string queue, string accounting = "", string stepData = "", bool preferFinal = false)
        => ParseJobs(queue, accounting, stepData, preferFinal, out _);
    internal static string StateCode(string value) => value.Trim().Split(' ')[0].TrimEnd('+');
    static bool FinalStep(string s) => StateCode(s) is not ("RUNNING" or "PENDING" or "CONFIGURING" or "COMPLETING" or "UNKNOWN" or "SETTLING");
    internal static BatchJob[] ParseJobs(string queue, string accounting, string stepData, bool preferFinal, out int rejected)
    {
        int bad = 0;
        Dictionary<string, BatchJob> jobs = [];
        IEnumerable<string[]> Lines(string s, params int[] widths)
        {
            foreach (string line in s.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var raw = line.TrimEnd('\r');
                bool structured = raw.Contains('\u001f');
                var cols = raw.Split(structured ? '\u001f' : '|', StringSplitOptions.TrimEntries);
                string[]? row = null;
                foreach (int width in widths)
                {
                    if (cols.Length < width || ((structured || width <= 6) && cols.Length != width)) continue;
                    int start = cols.Length - width + 2;
                    if (string.IsNullOrEmpty(cols[0]) || !char.IsAsciiDigit(cols[0][0])) continue;
                    if (width > 6 && (!Regex.IsMatch(cols[start], @"^[A-Z][A-Z_+]*(?: by \d+)?$") ||
                        !int.TryParse(cols[start+3], out _) || !int.TryParse(cols[start+4], out _))) continue;
                    if (cols.Length == width) row = cols;
                    else row = [cols[0], string.Join("|", cols[1..start]), ..cols[start..]];
                    break;
                }
                if (row == null) { bad++; continue; }
                yield return row.Select(v => Privacy.Clean(v)).ToArray();
            }
        }
        var records = Lines(accounting, 20, 16).ToArray();
        foreach (var a in records.Where(a => !a[0].Contains('.')))
        {
            var state = a[2].Split(' ')[0].TrimEnd('+');
            jobs[a[0]] = new(a[0], a[1], state, a[3], a[4], a[5], a[6], a[7], a[8], a[9])
            {
                Submit = a[10],
                Start = a[11],
                End = a[12],
                Exit = a[13],
                CpuTime = a[14],
                ReqMemory = a[15],
                Usage = a.ElementAtOrDefault(16) ?? "",
                NodeList = a[8]
            };
        }
        HashSet<string> restarted = [];
        foreach (var a in Lines(queue, 15, 10))
        {
            if (a.Length < 10 || a[0] == "") continue;
            jobs.TryGetValue(a[0], out var hist);
            if (preferFinal && hist is { Running: false, Pending: false } && hist.State is not ("SETTLING" or "UNKNOWN")) continue;
            var job = new BatchJob(a[0], a[1], a[2], a[3], a[4], a[5], a[6], a[7], a[8], hist?.Extras ?? "")
            {
                Current = true,
                Submit = a.ElementAtOrDefault(10) ?? "",
                Start = a.ElementAtOrDefault(11) ?? "",
                End = a.ElementAtOrDefault(12) ?? "",
                Remaining = a.ElementAtOrDefault(13) ?? "",
                ReqMemory = a.ElementAtOrDefault(14) ?? "",
                CpuTime = hist?.CpuTime ?? "",
                NodeList = a[9],
                Usage = hist?.Usage ?? ""
            };
            // A requeue reuses its ID. Finished resource usage belongs to the previous allocation.
            if (job.Pending || hist is { Running: false, Pending: false } ||
                hist != null && job.Start.Length > 0 && hist.Start.Length > 0 && hist.Start != job.Start)
            {
                restarted.Add(job.Id);
                job = job with { Extras = "", CpuTime = "", Usage = "" };
            }
            jobs[job.Id] = job;
        }
        foreach (var a in records.Where(a => a[0].Contains('.')))
        {
            if (jobs.TryGetValue(a[0].Split('.')[0], out var job) && !job.Pending && !restarted.Contains(job.Id))
                job.Steps.Add(new(a[0], StateCode(a[2]), a[3], a.ElementAtOrDefault(17) ?? "", a[14], a.ElementAtOrDefault(18) ?? "", a.ElementAtOrDefault(19) ?? "", a.ElementAtOrDefault(16) ?? ""));
        }
        foreach (var a in Lines(stepData, 6, 5))
        {
            if (a.Length < 5 || !jobs.TryGetValue(a[0].Split('.')[0], out var job) ||
                !job.Current || job.State != "RUNNING") continue;
            if (job.Steps.Any(step => step.Id == a[0] && FinalStep(step.State))) continue;
            job.Steps.RemoveAll(step => step.Id == a[0]);
            job.Steps.Add(new(a[0], "RUNNING", job.Elapsed, a[1], a[2], a[3], a[4], a.ElementAtOrDefault(5) ?? ""));
        }
        foreach (var job in jobs.Values.Where(x => !x.Current && (x.Running || x.Pending)).ToArray())
        {
            var copy = job with { State = "SETTLING" };
            for (int i = 0; i < copy.Steps.Count; i++)
                if (copy.Steps[i].State is "RUNNING" or "PENDING" or "COMPLETING")
                    copy.Steps[i] = copy.Steps[i] with { State = "SETTLING" };
            jobs[job.Id] = copy;
        }
        rejected = bad;
        return jobs.Values.OrderByDescending(x => x.Current).ThenByDescending(x => x.Running).ThenByDescending(x => x.Submit).ToArray();
    }
    public static string State(string s) => s.Split(' ')[0].TrimEnd('+') switch
    {
        "RUNNING" => L("running"),
        "UNKNOWN" => L("unknown"),
        "PENDING" => L("queued"),
        "COMPLETING" => L("finishing"),
        "COMPLETED" => L("completed"),
        "FAILED" => L("failed"),
        "CANCELLED" => L("cancelled"),
        "SUSPENDED" => L("suspended"),
        "CONFIGURING" => L("allocating"),
        "TIMEOUT" => L("timeout"),
        "OUT_OF_MEMORY" => L("oom"),
        "NODE_FAIL" => L("nodeFail"),
        "PREEMPTED" => L("preempted"),
        "REQUEUED" => L("requeued"),
        "SETTLING" => L("settling"),
        _ => s
    };
    public static string Reason(string s) => s.Trim('(', ')') switch
    {
        "Priority" => L("priority"),
        "Resources" => L("resources"),
        "Dependency" => L("dependency"),
        "QOSMaxJobsPerUserLimit" => L("limitJobs"),
        "ReqNodeNotAvail" => L("nodeUnavailable"),
        "JobHeldUser" => L("held"),
        "PartitionTimeLimit" => L("partitionTime"),
        "QOSMaxCpuPerUserLimit" => L("cpuQuota"),
        _ => s
    };
    public static string Tres(string s, string name) => s.Split(',').FirstOrDefault(t => t.StartsWith(name + "="))?.Split('=', 2)[1] ?? "—";
}
public interface IMachineProbe : IDisposable { Task<MachineSample> Sample(CancellationToken ct); }

public sealed class WindowsProbe : IMachineProbe
{
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [StructLayout(LayoutKind.Sequential)]
    struct Mem
    {
        public uint Size, Percent;
        public ulong Total, Available, TotalPage, AvailablePage, Virtual, VirtualAvailable, Extended;
    }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Mem data);
    long lastIdle, lastTotal;
    DesktopSampler? sampler;
    DeviceSample[] cards = [];
    long? gpuAt;
    public async Task<MachineSample> Sample(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        sampler ??= new DesktopSampler();
        var stats = sampler.Sample();
        bool read = gpuAt == null || Environment.TickCount64 - gpuAt >= 10000;
        var gpuTask = read ? ReadCards(ct) : Task.FromResult(cards);
        var mem = new Mem { Size = (uint)Marshal.SizeOf<Mem>() };
        if (!GlobalMemoryStatusEx(ref mem) || !GetSystemTimes(out var idle, out var kernel, out var user)) throw new IOException();
        long total = kernel + user;
        double? busy = lastTotal > 0 && total > lastTotal ? Math.Clamp(100d * (1d - (double)(idle - lastIdle) / (total - lastTotal)), 0, 100) : null;
        lastIdle = idle; lastTotal = total;
        cards = await gpuTask;
        if (read) gpuAt = Environment.TickCount64;
        return new(DateTimeOffset.Now, Environment.ProcessorCount, busy, (long)(mem.Total - mem.Available), (long)mem.Total, sampler.Merge(cards), [], L("localOnlyCpu")) { Desktop = stats };
    }
    static async Task<DeviceSample[]> ReadCards(CancellationToken ct)
    {
        string file = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
        if (!File.Exists(file)) file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvidia-smi.exe");
        if (!File.Exists(file)) return [];
        try
        {
            var data = await Child.Run(file, ["--query-gpu=index,name,utilization.gpu,memory.used,memory.total,temperature.gpu", "--format=csv,noheader,nounits"], 4, ct);
            return ResourceText.Cards(Encoding.UTF8.GetString(data));
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return []; }
    }
    public void Dispose() => sampler?.Dispose();
}
