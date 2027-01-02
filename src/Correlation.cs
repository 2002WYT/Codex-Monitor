using System.Security.Cryptography;

namespace CodexMonitor;
public sealed record Link(string Path, long Position, int Size, int Slot, string Digest, int Parallel);
public sealed record Entry(string Source, string Uid, Item Data, Link? Link)
{
    public int OmitPrefix { get; init; }
    public static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes)[..16]);
    public static Entry Create(string src, string path, long offset, ReadOnlySpan<byte> bytes, Item a, int slot, int count)
    {
        string uid = Hash(Encoding.UTF8.GetBytes(string.Join('\u001f', a.Session, a.Turn, a.Id, a.Kind, a.Stream,
            a.EventId == "" ? a.At.UtcTicks + "|" + a.Status + "|" + a.Cmd + "|" + a.Body : a.EventId)));
        Link? link = null;
        if (a.Body.Length > 300 || a.Cmd.Length > 800)
        {
            link = new(path, offset, bytes.Length, slot, Hash(bytes), a.ParallelCalls > 0 ? a.ParallelCalls : count);
            a = a with { Body = Short(a.Body, 300), Cmd = Short(a.Cmd, a.Execution ? 4096 : 800) };
        }
        return new(src, uid, a, link);
    }
    static string Short(string s, int n) => s.Length <= n ? s : s[..(char.IsHighSurrogate(s[n - 1]) ? n - 1 : n)] + "…";
}
public record Payload(string Command, string Text, List<(string Stream, string Text)> Parts, bool Incomplete);
public sealed class Job
{
    public string Key = "", Source = "", Origin = "", Session = "", Turn = "", Id = "", Dir = "", Pid = "", Command = "";
    public DateTimeOffset Start, Updated;
    public Phase Status = Phase.Sent;
    public double? Seconds;
    public int? Exit;
    public bool Delta, Polled, Truncated, Done, Wrapped, HasAggregate, Live;
    public bool Unconfirmed;
    public Route Route = new("", "", "");
    Purpose? classification;
    Explanation? guide;
    string? guideLanguage;
    internal Explanation? Guide
    {
        get
        {
            if (guideLanguage != Locale.Code) { guideLanguage = Locale.Code; guide = CommandGuide.Explain(Command, guideLanguage); }
            return guide;
        }
    }
    internal Explanation? Explain(Options o) => GuideRule.Apply(o, this, Guide);
    internal Purpose Purpose => classification ??= CommandRank.Identify(Route.Inner.Length > 0 ? Route.Inner : Command);
    internal Importance Importance => CommandRank.Level(Status, Purpose);
    internal void ResetClassification() { classification = null; guideLanguage = null; guide = null; }
    public Entry? StartEntry;
    public List<Entry> Parts = new();
    public string Preview = "";
    public long Revision, FirstRevision;
    public bool Fallback;
    public string Project => Dir.TrimEnd('/', '\\').Replace('\\', '/').Split('/').Last() is { Length: > 0 } p ? p : "未记录项目";
    public string ShortSession => Session.Length > 8 ? Session[^8..] : Session;
    public string Mode => Live || Delta && Source == "demo" ? L("streaming") : Polled || Delta || !Done ? L("incremental") : "";
    public bool Terminal => Status is Phase.Success or Phase.Failed or Phase.Denied or Phase.Cancelled;
    public string Title => Fallback ? L("fallbackCall") : Status switch { Phase.Sent => L("sent"), Phase.Approval => L("approval"), Phase.Running => L("running"), Phase.Success => L("completed"), Phase.Failed => L("failed"), Phase.Denied => L("rejected"), Phase.Cancelled => L("cancelled"), _ => L("unknown") };
    public string Duration => Unconfirmed ? "—" : Seconds is { } d ? (d < 1 ? string.Create(Locale.Culture, $"{d * 1000:0} ms") : string.Create(Locale.Culture, $"{d:0.##} s")) :
        Done && Updated > Start ? string.Create(Locale.Culture, $"≈{(Updated - Start).TotalSeconds:0.##} s") :
        !Done && Status is Phase.Running or Phase.Sent && DateTimeOffset.UtcNow - Updated < TimeSpan.FromHours(1)
        ? string.Create(Locale.Culture, $"≈{Math.Max(0, (DateTimeOffset.UtcNow - Start).TotalSeconds):0} s") : "—";
    public string Channel => Parts.Any(p => p.Data.Stream is "stderr" or "stdout") ? L("separated") : L("merged");
    public Job Snapshot() { var copy = (Job)MemberwiseClone(); copy.Parts = new(Parts); return copy; }
    public Job AsOf(DateTimeOffset now)
    {
        if (Done || Status is not (Phase.Running or Phase.Sent or Phase.Approval) || now - Updated < Activity.SignalLifetime) return this;
        var copy = Snapshot();
        copy.Status = Phase.Unknown; copy.Done = true; copy.Unconfirmed = true;
        return copy;
    }
    public async Task<Payload> Load(Func<Link, Task<byte[]>> fetch, CancellationToken cancel = default)
    {
        bool incomplete = false; string command = Command; var parts = new List<(string Stream, string Text)>();
        async Task<Item> Full(Entry e)
        {
            cancel.ThrowIfCancellationRequested();
            if (e.Link is not { } l) return e.Data;
            try
            {
                var bytes = await fetch(l);
                if (Entry.Hash(bytes) == l.Digest)
                {
                    Cursor c = new() { Offset = l.Position };
                    if (l.Parallel > 1 && e.Data.Id.Contains('#')) c.Parallel[e.Data.Id.Split('#')[0]] = l.Parallel;
                    return Parser.Parse(bytes, c, Start.UtcDateTime)[l.Slot];
                }
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
            catch (Exception) { }
            incomplete = true; return e.Data;
        }
        // A completion item may hold both the command and its output. Read it once.
        var start = StartEntry == null ? null : await Full(StartEntry);
        if (start != null) command = start.Cmd;
        foreach (var e in Parts)
        {
            var p = ReferenceEquals(e, StartEntry) && start != null ? start : await Full(e);
            parts.Add((p.Kind is Kind.Poll or Kind.Input ? "stdin" : p.Stream, p.Body[Math.Min(p.Body.Length, e.OmitPrefix)..]));
        }
        var original = string.Concat(parts.Select(p => p.Text));
        var output = Privacy.Clean(original);
        if (output != original) parts = [("", output)];
        return new(Privacy.Clean(command), output, parts, incomplete);
    }
}

public sealed class Correlator
{
    readonly Dictionary<(string Source, string Uid), DateTimeOffset> seen = new();
    readonly Dictionary<string, Job> jobs = new();
    readonly Dictionary<string, Job> ids = new(), pids = new();
    readonly Dictionary<string, List<Entry>> pending = new();
    readonly Dictionary<string, List<Entry>> waiting = new();
    readonly Dictionary<(string Source, string Session, string Turn), DateTimeOffset> executions = new();
    public long Revision;
    // Code Mode script inspection is a fallback for older logs. Its outer call ID
    // is unrelated to the IDs of the zero, one or many processes it starts.
    // Never collapse real executions by command text or time proximity.
    public Job[] Snapshot(Dictionary<string, Job>? cache = null)
    {
        lock (this)
        {
            // Match one wrapper per actual execution, never combine distinct process IDs.
            var counts = new Dictionary<(string Source, string Session, string Turn, string Command), int>();
            foreach (var j in jobs.Values.Where(x => x.StartEntry?.Data.Execution == true && x.Turn.Length > 0))
            {
                var k = (j.Source, j.Session, j.Turn, j.Command);
                counts[k] = counts.GetValueOrDefault(k) + 1;
            }
            List<Job> rows = [];
            foreach (var j in jobs.Values)
            {
                bool inferred = j.Wrapped && j.Status is not (Phase.Approval or Phase.Denied) &&
                    executions.TryGetValue((j.Source, j.Session, j.Turn), out var latest) && (j.Done || j.Start <= latest);
                if (inferred)
                {
                    var k = (j.Source, j.Session, j.Turn, j.Command);
                    if (counts.GetValueOrDefault(k) > 0 && !j.Command.EndsWith('…') && !j.Command.Contains("••••"))
                    { counts[k]--; continue; }
                }
                if (cache != null && cache.TryGetValue(j.Key, out var old) && old.Revision == j.Revision && old.Fallback == inferred)
                { rows.Add(old); continue; }
                var row = j.Snapshot();
                if (inferred)
                {
                    row.Fallback = row.Unconfirmed = row.Done = true;
                    row.Status = Phase.Unknown; row.Exit = null;
                }
                if (cache != null) cache[j.Key] = row;
                rows.Add(row);
            }
            return rows.ToArray();
        }
    }
    internal int SeenCount => seen.Count;
    public void Trim(int days)
    {
        lock (this)
        {
            var since = DateTimeOffset.UtcNow.AddDays(-days);
            foreach (var key in seen.Where(p => p.Value < since).Select(p => p.Key).ToArray()) seen.Remove(key);
            foreach (var key in executions.Where(p => p.Value < since).Select(p => p.Key).ToArray()) executions.Remove(key);
            foreach (var table in new[] { jobs, ids, pids })
                foreach (var key in table.Where(p => p.Value.Updated < since).Select(p => p.Key).ToList()) table.Remove(key);
            foreach (var table in new[] { pending, waiting })
                foreach (var key in table.Where(p => p.Value.All(e => e.Data.At < since)).Select(p => p.Key).ToList()) table.Remove(key);
            Revision++;
        }
    }
    public void Apply(Source src, Entry e, string standard = "默认发行版")
    {
        var a = e.Data;
        if (!seen.TryAdd((e.Source, e.Uid), a.At)) return;
        var scope = src.Id + "|" + a.Session + "|";
        string id = scope + a.Turn + "|" + a.Id;
        string pid = scope + a.Pid;
        if (a.Execution && a.Turn.Length > 0 && a.Cmd.Length > 0)
        {
            var turn = (src.Id, a.Session, a.Turn);
            if (executions.GetValueOrDefault(turn) < a.At) executions[turn] = a.At;
        }
        if (a.Kind is Kind.Abort or Kind.End)
        {
            foreach (var candidate in jobs.Values.Where(x => !x.Done && x.Source == src.Id && x.Session == a.Session && x.Turn == a.Turn))
            {
                if (a.At < candidate.Updated) continue;
                candidate.Status = a.Kind == Kind.Abort ? Phase.Cancelled : Phase.Unknown;
                candidate.Unconfirmed = a.Kind == Kind.End;
                candidate.Updated = a.At; candidate.Done = true; candidate.Revision = ++Revision;
            }
            return;
        }
        if (a.Kind is Kind.Poll or Kind.Input)
        {
            if (a.Kind == Kind.Input && ids.TryGetValue(id, out var byItem))
            {
                AttachPoll(byItem, e, id); return;
            }
            if (!pids.TryGetValue(pid, out var parent))
            {
                if (a.Pid != "") Queue(waiting, pid, e);
                return;
            }
            AttachPoll(parent, e, id);
            return;
        }
        if (!ids.TryGetValue(id, out var job))
        {
            if (a.Cmd == "" && a.Kind != Kind.Start)
            {
                Queue(pending, id, e); return;
            }
            job = new Job
            {
                FirstRevision = Revision + 1,
                Key = Entry.Hash(Encoding.UTF8.GetBytes(id)),
                Origin = src.Label,
                Id = a.Id,
                Source = src.Id,
                Session = a.Session,
                Turn = a.Turn,
                Start = a.StartedAt ?? a.At,
                Route = Routing.Detect(src.Label, a.Cmd, standard),
                Dir = a.Dir,
                Command = a.Cmd,
                StartEntry = e,
                Wrapped = a.Wrapped
            };
            ids[id] = job; jobs[id] = job;
        }
        // A rewritten log can reuse the session, call ID and timestamp. Replace
        // the command and its lazy link together so replay and details agree.
        if (a.Cmd.Length != 0 && job.StartEntry?.Data.Kind == a.Kind &&
            (a.Kind == Kind.Start || a.Execution) && job.Command != a.Cmd && a.At >= job.StartEntry.Data.At)
        {
            job.Command = a.Cmd;
            job.StartEntry = e;
            job.Dir = a.Dir;
            job.Route = Routing.Detect(src.Label, a.Cmd, standard);
            job.ResetClassification();
        }
        if (a.Execution)
        {
            job.Wrapped = false;
            if (a.StartedAt is { } started && started < job.Start) job.Start = started;
        }
        if (a.Kind == Kind.Start)
        {
            if (job.Command == "" || a.At < job.Start) { job.Command = a.Cmd; job.StartEntry = e; job.Start = a.At; job.Dir = a.Dir; job.Route = Routing.Detect(src.Label, a.Cmd, standard); job.ResetClassification(); }
            if (!job.Done && a.Status != Phase.Unknown) job.Status = a.Status;
            Touch(job, a);
        }
        else Merge(job, e);
        if (pending.Remove(id, out var orphans)) foreach (var late in orphans.OrderBy(x => x.Data.At)) Merge(job, late);
        if (job.Pid != "")
        {
            string key = scope + job.Pid; pids[key] = job;
            if (waiting.Remove(key, out var polls)) foreach (var poll in polls) AttachPoll(job, poll, scope + poll.Data.Turn + "|" + poll.Data.Id);
        }
    }
    static void Queue(Dictionary<string, List<Entry>> table, string key, Entry e)
    {
        if (!table.TryGetValue(key, out var list)) table[key] = list = new();
        list.Add(e);
    }
    void AttachPoll(Job job, Entry poll, string id)
    {
        ids[id] = job; job.Polled = true;
        if (poll.Data.Body != "" && job.Route.Interactive) Merge(job, poll);
        if (pending.Remove(id, out var list)) foreach (var e in list.OrderBy(x => x.Data.At)) Merge(job, e);
    }
    void Touch(Job job, Item a)
    {
        job.Revision = ++Revision;
        if (a.At > job.Updated) job.Updated = a.At;
        if (a.Pid != "") job.Pid = a.Pid;
        job.Truncated |= a.Truncated;
    }
    void Merge(Job j, Entry e)
    {
        var a = e.Data;
        bool isFinal = a.Kind == Kind.Result;
        if (a.Kind == Kind.Delta) j.Delta = true;
        if (a.Status == Phase.Running && a.Pid != "") j.Polled = true;
        if (!j.Terminal || a.At >= j.Updated && a.Status is Phase.Success or Phase.Failed or Phase.Denied or Phase.Cancelled)
        {
            if (isFinal || a.Status != Phase.Unknown) { j.Status = a.Status; j.Unconfirmed = false; }
            if (a.Exit != null) j.Exit = a.Exit;
            j.Done = j.Terminal || isFinal && a.Status == Phase.Unknown;
        }
        if (a.Seconds != null && !j.Polled) j.Seconds = a.Seconds;
        if (a.Body != "")
        {
            bool keep = true;
            if (j.Route.Interactive && a.Summary && j.Parts.Any(x => x.Data.Kind is Kind.Input or Kind.Poll))
            {
                var seenOutput = string.Concat(j.Parts.Where(x => x.Data.Kind is not (Kind.Input or Kind.Poll)).Select(x => x.Data.Body));
                if (a.Body == seenOutput) keep = false;
                else if (seenOutput.Length > 0 && a.Body.StartsWith(seenOutput, StringComparison.Ordinal))
                {
                    e = e.Link == null ? e with { Data = a with { Body = a.Body[seenOutput.Length..] } } : e with { OmitPrefix = seenOutput.Length };
                }
            }
            else if (isFinal && (!j.Polled || a.Summary))
            {
                bool sameStream(Entry part) => part.Data.Stream == a.Stream || a.Stream == "";
                if (j.Parts.Any(sameStream))
                {
                    if (j.Delta && a.Truncated || j.HasAggregate && !a.Summary || j.Delta && !a.Summary && a.Body.Length < j.Preview.Length) keep = false;
                    else j.Parts.RemoveAll(sameStream);
                }
                if (a.Summary) j.HasAggregate = true;
            }
            else if (a.Kind == Kind.Delta && j.HasAggregate) keep = false;
            if (keep)
            {
                if (j.Parts.Count > 0 && j.Parts[^1].Data.At > a.At) j.Parts.Insert(j.Parts.FindIndex(x => x.Data.At > a.At), e);
                else j.Parts.Add(e);
                string text = string.Concat(j.Parts.TakeLast(6).Select(p => p.Data.Body));
                j.Preview = Privacy.Clean(text.Length <= 420 ? text : text[^420..]);
            }
        }
        Touch(j, a);
    }
}
