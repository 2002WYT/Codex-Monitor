using System.Collections.Concurrent;
namespace CodexMonitor;

public record Health(bool Ok, string Message, int Files = 0, int Events = 0, DateTime? Last = null)
{
    public string Message { get => Locale.Resolve(message); init => message = value; }
    readonly string message = Message;
}
public sealed class Collector(Source src, ITransport transport, IndexDb db, Correlator state, int days)
{
    readonly Dictionary<string, Cursor> cursors = new();
    readonly Dictionary<string, (long Length, DateTime Write)> sizes = new();
    public Action<Health>? Report;
    public Action<Entry>? Observed;
    const int Chunk = 1024 * 1024;
    internal int MaxLine { get; init; } = 64 * 1024 * 1024;
    int fileCount, verifyNext;
    long verifyAt = Environment.TickCount64 + 300000, pruneAt;
    const int ProbeLength = 4096;
    // Incremental change detector. Never re-read the first block on an ordinary append.
    static string PrefixFingerprint(ReadOnlySpan<byte> bytes, string previous = "")
    {
        if (!ulong.TryParse(previous, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hash))
            hash = 14695981039346656037UL;
        foreach (byte b in bytes) hash = unchecked((hash ^ b) * 1099511628211UL);
        return hash.ToString("X16", CultureInfo.InvariantCulture);
    }
    async Task<bool> Unchanged(LogFile file, Cursor c, CancellationToken ct)
    {
        if (file.Size == 0) return true;
        int n = (int)Math.Min(file.Size, ProbeLength);
        var head = await transport.Read(file.Path, 0, n, ct);
        if (head.Length != n || c.Fingerprint != PrefixFingerprint(head)) return false;
        if (file.Size <= ProbeLength) return true;
        var tail = await transport.Read(file.Path, file.Size - 64, 64, ct);
        return c.Tail == Entry.Hash(tail);
    }
    DateTime? lastWrite;
    public async Task<Health> Scan(CancellationToken ct, string[]? modified = null, bool scheduled = false, bool full = false)
    {
        // Use change notifications only for files observed by a complete, scoped enumeration.
        // New, renamed or missing files and watcher errors all force reconciliation.
        bool delta = !full && transport is Files && modified is { Length: > 0 and < 65 } && modified.All(sizes.ContainsKey);
        List<LogFile> files = [];
        if (delta)
        {
            foreach (var name in modified!)
            {
                ct.ThrowIfCancellationRequested();
                var file = new FileInfo(name);
                if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) { delta = false; break; }
                files.Add(new(file.FullName, file.Length, file.LastWriteTimeUtc));
            }
        }
        if (!delta) { files = await transport.List(ct); fileCount = files.Count; lastWrite = null; }
        if (files.Count > 0)
        {
            var ts = files.Max(f => f.Modified);
            if (lastWrite == null || ts > lastWrite) lastWrite = ts;
        }
        if (!delta && Environment.TickCount64 >= pruneAt)
        {
            var live = files.Select(x => x.Path).ToHashSet(StringComparer.Ordinal);
            foreach (var path in sizes.Keys.Where(x => !live.Contains(x)).ToArray())
            { sizes.Remove(path); cursors.Remove(path); }
            db.PruneFiles(src.Id, live, days);
            pruneAt = Environment.TickCount64 + 3600000;
        }
        string? audit = null;
        if (!delta && files.Count > 0 && Environment.TickCount64 >= verifyAt)
        {
            audit = files[verifyNext++ % files.Count].Path;
            verifyAt = Environment.TickCount64 + 300000;
        }
        bool changed = false, more = false;
        string? issue = null;
        foreach (var f in files.Where(x => sizes.GetValueOrDefault(x.Path) != (x.Size, x.Modified) ||
            modified?.Contains(x.Path, StringComparer.OrdinalIgnoreCase) == true || x.Path == audit ||
            !scheduled).OrderByDescending(x => x.Modified))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (!cursors.TryGetValue(f.Path, out var cur)) cur = db.Get(src.Id, f.Path) ?? NewCursor(f);
                if (cur.Format != Cursor.CurrentFormat || cur.Offset > f.Size ||
                    cur.Offset == f.Size && cur.Modified != f.Modified) cur = NewCursor(f);
                if (cur.Offset == f.Size && cur.Modified == f.Modified && (sizes.ContainsKey(f.Path) || modified?.Contains(f.Path) == true)
                    && !await Unchanged(f, cur, ct)) cur = NewCursor(f);
                if (cur.Offset == f.Size && cur.Modified == f.Modified) { cursors[f.Path] = cur; sizes[f.Path] = (f.Size, f.Modified); continue; }
                int batch = 0;
                bool check = true;
                do
                {
                    ct.ThrowIfCancellationRequested();
                    int prefix = check ? (int)Math.Min(cur.Offset, 64) : 0;
                    long start = cur.Offset - prefix;
                    int want = (int)Math.Min(Math.Min(Chunk, MaxLine) + prefix, f.Size - start);
                    var bytes = await transport.Read(f.Path, start, want, ct);
                    if (prefix > 0 && cur.Tail != "" && (bytes.Length < prefix || Entry.Hash(bytes.AsSpan(0, prefix)) != cur.Tail))
                    {
                        cur = NewCursor(f); check = false; continue;
                    }
                    check = false;
                    int last = Array.LastIndexOf(bytes, (byte)'\n');
                    while (last < prefix && start + bytes.Length < f.Size && bytes.Length - prefix < MaxLine)
                    {
                        int count = (int)Math.Min(Math.Min(bytes.Length + 1, MaxLine + prefix - bytes.Length), f.Size - start - bytes.Length);
                        var next = await transport.Read(f.Path, start + bytes.Length, count, ct);
                        if (next.Length == 0) break;
                        int old = bytes.Length; Array.Resize(ref bytes, old + next.Length); next.CopyTo(bytes, old);
                        last = Array.LastIndexOf(bytes, (byte)'\n');
                    }
                    if (last < prefix)
                    {
                        if (bytes.Length - prefix >= MaxLine)
                        {
                            // An oversized image/tool record must not block all later commands.
                            // Only advance after finding its actual line terminator.
                            issue = L("tooLarge");
                            long offset = start + bytes.Length;
                            while (offset < f.Size)
                            {
                                var part = await transport.Read(f.Path, offset, (int)Math.Min(Chunk, f.Size - offset), ct);
                                int eol = Array.IndexOf(part, (byte)'\n');
                                if (eol < 0)
                                {
                                    if (part.Length == 0) break;
                                    offset += part.Length; continue;
                                }
                                cur = cur with { Offset = offset + eol + 1, Modified = f.Modified, Bad = cur.Bad + 1,
                                    Tail = eol >= 63 ? Entry.Hash(part.AsSpan(eol - 63, 64)) : "" };
                                db.Save(src.Id, f.Path, cur, []);
                                break;
                            }
                            if (cur.Offset > start + prefix && cur.Offset < f.Size) continue;
                        }
                        break;
                    }
                    // A cursor is committed in the same transaction as its complete records.
                    List<Entry> entries = [];
                    var work = cur with { Parallel = new(cur.Parallel), Ignored = new(cur.Ignored), ProtectedInput = new(cur.ProtectedInput) };
                    int pos = prefix;
                    var since = DateTimeOffset.UtcNow.AddDays(-days);
                    while (pos <= last)
                    {
                        int end = Array.IndexOf(bytes, (byte)'\n', pos);
                        int n = end - pos;
                        if (n > 0 && bytes[end - 1] == '\r') n--;
                        if (pos == 0 && start == 0 && n >= 3 && bytes[0] == 239 && bytes[1] == 187 && bytes[2] == 191) { pos += 3; n -= 3; }
                        work.Offset = start + pos;
                        if (n > 0)
                        {
                            var messages = Parser.Parse(bytes.AsMemory(pos, n), work, f.Modified);
                            for (int k = 0; k < messages.Count; k++)
                            {
                                var a = messages[k]; if (a.At < since) continue;
                                if (a.Session == "") a.Session = Path.GetFileNameWithoutExtension(f.Path);
                                if (a.Kind == Kind.Abort && a.Turn == "") continue;
                                entries.Add(Entry.Create(src.Id, f.Path, start + pos, bytes.AsSpan(pos, n), a, k, messages.Count));
                            }
                        }
                        pos = end + 1;
                    }
                    work.Offset = start + pos;
                    work.Modified = f.Modified;
                    int tail = Math.Min(pos, 64);
                    if (pos >= 64 || start == 0) work.Tail = Entry.Hash(bytes.AsSpan(pos - tail, tail));
                    else work.Tail = "";
                    if (cur.Offset < ProbeLength)
                    {
                        int n = (int)Math.Min(ProbeLength - cur.Offset, pos - prefix);
                        work.Fingerprint = PrefixFingerprint(bytes.AsSpan(prefix, n), cur.Fingerprint);
                    }
                    db.Save(src.Id, f.Path, work, entries);
                    cur = work; cursors[f.Path] = cur;
                    lock (state) foreach (var e in entries) { state.Apply(src, e, Linux.Standard); Observed?.Invoke(e); }
                    changed |= entries.Count > 0;
                    batch += bytes.Length;
                    if (batch >= 8 * Chunk && cur.Offset < f.Size) { more = true; break; }
                } while (cur.Offset < f.Size);
                cursors[f.Path] = cur;
                if (batch < 8 * Chunk || cur.Offset >= f.Size) sizes[f.Path] = (f.Size, f.Modified);
            }
            catch (FileNotFoundException) { issue = L("rotated"); }
            catch (UnauthorizedAccessException) { issue = L("denied"); }
        }
        int recognized = cursors.Values.Sum(c => c.Valid), hits = cursors.Values.Sum(c => c.Hits), bad = cursors.Values.Sum(c => c.Bad);
        var message = issue ?? (fileCount == 0 ? L("noSession") : more ? L("indexing") : recognized == 0 && files.Any(x => x.Size > 0) ? L("incompatible") : hits == 0 ? L("noEvents") : changed ? L("updated") : L("noNewEvents"));
        if (bad > 0) message = Locale.Join(message, " · ", L("parseFailed", bad));
        return new(issue == null && !(recognized == 0 && files.Any(f => f.Size > 0)), message, fileCount, hits, lastWrite?.ToLocalTime());
    }
    static Cursor NewCursor(LogFile file) => new() { Session = Path.GetFileNameWithoutExtension(file.Path), Format = Cursor.CurrentFormat };
    public static string Error(Exception ex) => ex switch
    {
        DirectoryNotFoundException or ArgumentException => L("invalidPath"),
        MissingIdentityException => L("missingIdentity"),
        IdentityRejectedException => L("identityFailed"),
        SshAuthException => L("authFailed"),
        SshKeyException { Reason: KeyFailure.Changed } => L("hostKeyChanged"),
        SshKeyException { Reason: KeyFailure.Cancelled } => L("cancelled"),
        SshKeyException { Reason: KeyFailure.WriteFailed } => L("hostKeyWriteFailed"),
        SshKeyException => L("hostKey"),
        UnauthorizedAccessException => L("denied"),
        InvalidOperationException when ex.Message == "WSL" => L("distroDown"),
        NotSupportedException => L("noPython"),
        JsonException => L("badReply"),
        _ => L("readFailed")
    };
    public async Task Follow(CancellationToken ct)
    {
        int retry = 0;
        bool local = src.Type == "Windows" && !src.PathRoot.StartsWith(@"\\");
        using var signal = new SemaphoreSlim(0, 1);
        FileSystemWatcher? watcher = null;
        var updates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool needReconcile = true;
        long fullScan = 0;
        void Notify(string? file)
        {
            lock (updates)
            {
                if (file == null || updates.Count >= 64) needReconcile = true;
                else updates.Add(file);
            }
            try { signal.Release(); } catch (Exception ex) when (ex is SemaphoreFullException or ObjectDisposedException) { }
        }
        void Wake(object? _, FileSystemEventArgs e)
        {
            if (e.ChangeType != WatcherChangeTypes.Changed) lock (updates) needReconcile = true;
            Notify(e.FullPath);
        }
        try
        {
            while (!ct.IsCancellationRequested)
            {
                int delay = local ? 12000 : Math.Clamp(src.Interval, 2, 300) * 1000;
                try
                {
                    if (local && watcher == null && Directory.Exists(src.PathRoot))
                    {
                        try
                        {
                            watcher = new(src.PathRoot, "rollout-*.jsonl") { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.Size | NotifyFilters.LastWrite | NotifyFilters.FileName };
                            watcher.Changed += Wake; watcher.Created += Wake; watcher.Renamed += Wake; watcher.Deleted += Wake;
                            watcher.Error += (_, _) => Notify(null);
                            watcher.EnableRaisingEvents = true;
                        }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
                        {
                            watcher?.Dispose(); watcher = null; delay = 2500;
                        }
                    }
                    string[]? modified = null;
                    bool full;
                    lock (updates)
                    {
                        if (updates.Count > 0) modified = updates.ToArray();
                        full = needReconcile || Environment.TickCount64 - fullScan >= 30000;
                        if (full)
                        {
                            fullScan = Environment.TickCount64;
                        }
                        updates.Clear(); needReconcile = false;
                    }
                    var h = await Scan(ct, modified, scheduled: true, full: full); Report?.Invoke(h); retry = 0;
                    if (Locale.Is(h.Message, "indexing")) { lock (updates) needReconcile = true; delay = local ? 20 : 150; }
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    lock (updates) needReconcile = true;
                    if (ex is SshAuthException or SshKeyException)
                    {
                        Report?.Invoke(new(false, ex is SshKeyException ? Error(ex) : Locale.Join(Error(ex), " · ", L("resave"))));
                        return;
                    }
                    retry = Math.Min(7, retry + 1); delay = Math.Min(120000, 1000 << retry);
                    Report?.Invoke(new(false, Locale.Join(Error(ex), " · ", L("retry", delay / 1000))));
                }
                if (await signal.WaitAsync(delay, ct)) await Task.Delay(120, ct);
            }
        }
        finally { watcher?.Dispose(); }
    }
}

public sealed class Engine
{
    public readonly ConcurrentDictionary<string, Health> Health = new();
    public readonly Correlator State = new();
    readonly Dictionary<string, ITransport> readers = new();
    readonly CancellationTokenSource cts = new();
    readonly List<Task> workers = new();
    IndexDb? db;
    public Action? Notify;
    long signalled = -1;
    void Changed()
    {
        long version = Interlocked.Read(ref State.Revision);
        if (Interlocked.Exchange(ref signalled, version) != version) Notify?.Invoke();
    }
    public static ITransport Open(Source s) => s.Type == "SSH" ? new Remote(s) : new Files(s);
    public void Start(Options options, string dbPath)
    {
        var sources = options.Sources.Where(s => s.Enabled).ToDictionary(s => s.Id);
        foreach (var s in sources.Values) { readers[s.Id] = Open(s); Health[s.Id] = new(false, L("checkPending")); }
        var token = cts.Token;
        workers.Add(Task.Run(async () =>
        {
            try
            {
                db = new IndexDb(dbPath); db.Purge(options.Days);
                lock (State) db.Replay(e => { if (sources.TryGetValue(e.Source, out var src)) State.Apply(src, e); });
                Changed();
                await Task.WhenAll(sources.Values.Select(src => Task.Run(async () =>
                {
                    var collector = new Collector(src, readers[src.Id], db, State, options.Days) { Report = h => { Health[src.Id] = h; Changed(); } };
                    await collector.Follow(token);
                }, token)));
            }
            catch (OperationCanceledException) { }
            catch (Exception) { Health["index"] = new(false, L("indexIssue")); }
        }));
    }
    public async Task<Payload> Load(Job j, CancellationToken cancellation = default)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cts.Token, cancellation);
        var ct = stop.Token;
        var result = await Task.Run(() => j.Load(l => readers[j.Source].Read(l.Path, l.Position, l.Size, ct), cancellation), cancellation).ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        return result;
    }
    public Task Trim(int days) => Task.Run(() => { try { if (!cts.IsCancellationRequested) db?.Purge(days); State.Trim(days); } catch (IOException) { Health["index"] = new(false, L("retentionFailed")); } });
    public async Task Stop()
    {
        Notify = null; cts.Cancel();
        try { await Task.WhenAll(workers); } catch (OperationCanceledException) { }
        foreach (var remote in readers.Values.OfType<Remote>()) remote.Dispose();
        db?.Dispose();
    }
}
