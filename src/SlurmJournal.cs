namespace CodexMonitor;

internal sealed record Transition(string State, DateTimeOffset Seen, string Submit, string Start, string End, bool Alert = false);
internal sealed record Trail(string Server, string Id)
{
    public bool Watch { get; set; }
    public DateTimeOffset? ClearedAt { get; set; }
    public string? ClearedState { get; set; }
    public List<Transition> Events { get; init; } = [];
}
internal sealed class SlurmJournal
{
    readonly string? path;
    Dictionary<string, Trail> jobs = [];
    readonly HashSet<string> online = [];
    internal bool WriteFailed { get; private set; }
    bool readFailed;
    internal SlurmJournal(string? file)
    {
        path = file;
        if (path == null || !File.Exists(path)) return;
        try
        {
            jobs = JsonSerializer.Deserialize<Dictionary<string, Trail>>(File.ReadAllText(path)) ?? throw new JsonException();
            if (jobs.Values.Any(t => t?.Events == null || t.Events.Any(e => e == null))) throw new JsonException();
        }
        catch { jobs = []; readFailed = WriteFailed = true; }
    }
    internal IEnumerable<Trail> Recent(string server) => jobs.Values
        .Where(t => t.Server == server && t.Events.Count != 0).OrderByDescending(t => t.Watch).ThenByDescending(t => t.Events[^1].Seen);
    internal Trail? Get(string server, string id) => jobs.GetValueOrDefault(server + "/" + id) is {ClearedAt: null} t ? t : null;
    static string Stamp(string state, string submit) => Entry.Hash(Encoding.UTF8.GetBytes(state + "\n" + submit));
    internal void Follow(string server, string id, bool watch)
    {
        if (Get(server,id) is not { } trail) return;
        trail.Watch = watch; Save();
    }
    internal void Clear(string server, string id)
    {
        if (Get(server,id) is not { } trail || trail.Events.Count == 0) return;
        var last = trail.Events[^1];
        trail.ClearedAt = DateTimeOffset.UtcNow;
        trail.ClearedState = Stamp(last.State,last.Submit);
        trail.Events.Clear(); trail.Watch = false;
        Save();
    }
    internal void Gap(string server) => online.Remove(server);
    internal static bool Quiet(Options o, int hour) => o.QuietFrom != o.QuietTo &&
        (o.QuietFrom < o.QuietTo ? hour >= o.QuietFrom && hour < o.QuietTo : hour >= o.QuietFrom || hour < o.QuietTo);
    static bool TimeKnown(string? value) => value is not (null or "" or "N/A" or "Unknown" or "None" or "(null)" or "—");
    internal static bool Finished(string s) => s is "COMPLETED" or "CANCELLED" or "FAILED" or "TIMEOUT" or "NODE_FAIL"
        or "OUT_OF_MEMORY" or "BOOT_FAIL" or "DEADLINE" or "PREEMPTED" or "REVOKED" or "SPECIAL_EXIT";
    internal List<BatchJob> Observe(string server, MachineSample sample, Options options)
    {
        List<BatchJob> alerts = [];
        bool fresh = sample.Scheduler == "已更新";
        if (!fresh) { Gap(server); return alerts; }
        bool baseline = online.Add(server), dirty = false;
        var now = sample.At;
        foreach (var j in sample.Queue)
        {
            if (!j.Current && sample.Accounting != "已更新") continue;
            string key = server + "/" + j.Id;
            if (!jobs.TryGetValue(key, out var trail)) jobs[key] = trail = new(server, j.Id);
            if (trail.ClearedAt != null)
            {
                if (trail.ClearedState == Stamp(j.State,j.Submit)) continue;
                trail.ClearedAt = null; trail.ClearedState = null;
            }
            var prev = trail.Events.LastOrDefault();
            if (prev != null && prev.State == j.State && prev.Submit == j.Submit && prev.Start == j.Start && prev.End == j.End) continue;
            bool reused = prev != null && TimeKnown(prev.Submit) && TimeKnown(j.Submit) && prev.Submit != j.Submit;
            if (reused && Finished(prev!.State)) trail.Watch = false;
            bool launched = j.Current && j.State == "RUNNING" && (prev?.State != "RUNNING" ||
                (TimeKnown(prev.Start) && TimeKnown(j.Start) && j.Start != prev.Start));
            bool ended = !j.Current && Finished(j.State) && !Finished(prev?.State ?? "");
            bool alert = !baseline && trail.Watch && prev != null && (launched || ended) &&
                (!options.OnlyFailures || ended && j.Failed) && !Quiet(options, now.LocalDateTime.Hour);
            if (alert) alerts.Add(j);
            // Keep the observation time of the first sighting, even as timestamp fields settle.
            var next = new Transition(j.State, now, j.Submit, j.Start, j.End, alert);
            if (prev != null && prev.State == j.State && !reused && !launched)
                trail.Events[^1] = next with { Seen = prev.Seen, Alert = prev.Alert };
            else trail.Events.Add(next);
            dirty = true;
        }
        if (dirty || baseline || now.Date != lastPrune)
        {
            lastPrune = now.Date;
            Prune(options.Days, now, dirty);
        }
        return alerts;
    }
    DateTime lastPrune;
    internal void Prune(int days, DateTimeOffset now, bool changed = false)
    {
        var cutoff = now.AddDays(-days);
        foreach (var (key,t) in jobs.ToArray())
        {
            if (t.ClearedAt is { } cleared)
            {
                if (cleared < cutoff) { jobs.Remove(key); changed = true; }
                continue;
            }
            int keep = t.Events.Count > 0 && !Finished(t.Events[^1].State) && t.Watch && online.Contains(t.Server) ? 1 : 0;
            int n = 0;
            while (n < t.Events.Count - keep && t.Events[n].Seen < cutoff) n++;
            if (n > 0) { t.Events.RemoveRange(0,n); changed = true; }
            if (t.Events.Count == 0) jobs.Remove(key);
        }
        if (changed) Save();
    }
    void Save()
    {
        if (path == null || readFailed) return;
        try
        {
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(jobs));
            File.Move(temp, path, true); WriteFailed = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { WriteFailed = true; }
    }
}

internal static class Submission
{
    internal static string? Receipt(string cmd, string output)
    {
        var words = Routing.Words(cmd);
        if (words.Length == 0 || words[0].Replace('\\','/').Split('/').Last() != "sbatch" || words.Contains("--test-only")) return null;
        const string id = @"(?<job>\d{1,18}(?:_(?:\d{1,12}|\[[0-9,:%-]{1,100}\]))?)";
        var match = Regex.Match(output.Trim(), words.Contains("--parsable") ? "^" + id + @"(?:;[\w.-]+)?$" :
            @"(?m)^Submitted batch job " + id + @"\s*$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));
        return match.Success ? match.Groups["job"].Value : null;
    }
    internal static bool Matches(string receipt, string id) => id == receipt ||
        (!receipt.Contains('_') && id.StartsWith(receipt + "_",StringComparison.Ordinal));
}
