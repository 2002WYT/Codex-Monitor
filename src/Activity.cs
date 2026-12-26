namespace CodexMonitor;

// Keep panel lifetime independent of indexing and of the process's actual exit status.
public sealed class Activity(DateTimeOffset started)
{
    public static readonly TimeSpan SignalLifetime = TimeSpan.FromMinutes(5);
    readonly Dictionary<string, DateTimeOffset> dismissed = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> resumed = new();
    readonly HashSet<string> manual = new(StringComparer.OrdinalIgnoreCase);
    public DateTimeOffset NextChange { get; private set; } = DateTimeOffset.MaxValue;
    public void Dismiss(string label, DateTimeOffset now) { manual.Remove(label); dismissed[label] = now; }
    public void Open(string label) { Restore(label); manual.Add(label); }
    public bool IsOpen(string label) => manual.Contains(label);
    public void Restore(string label) => dismissed.Remove(label);
    public void Reset() => dismissed.Clear();
    public static bool External(string label) => label.StartsWith("WSL · ") || label.StartsWith("SSH · ");
    public static bool Enabled(Options options, string label) => label.StartsWith("WSL · ") ? options.AutoWsl : !label.StartsWith("SSH · ") || options.AutoSsh;

    // A short monitor view must never hide pending approval, live output, or a late result.
    public static Job[] Recent(Job[] items, int limit, Job? last)
    {
        if (limit <= 0 || items.Length <= limit) return items;
        int cutoff = items.Length - limit;
        return items.Where((job, i) => i >= cutoff || !job.Done || job == last).ToArray();
    }

    public Dictionary<string, Job[]> Panels(Options options, IEnumerable<Job> jobs, Func<Job, string> target, DateTimeOffset now, Func<string, bool> hold)
    {
        NextChange = DateTimeOffset.MaxValue;
        var result = new Dictionary<string, Job[]>(StringComparer.OrdinalIgnoreCase);
        var local = options.Sources.Where(s => s.Enabled && s.Type == "Windows").Select(s => s.Label).Distinct().ToList();
        foreach (string label in local) result[label] = [];
        foreach (string label in manual) result[label] = [];
        foreach (string label in options.Pinned.Where(l => Enabled(options, l))) result[label] = [];
        foreach (var group in jobs.GroupBy(target, StringComparer.OrdinalIgnoreCase))
        {
            var name = group.Key;
            if (!External(name) || manual.Contains(name)) { result[name] = group.ToArray(); continue; }
            if (!Enabled(options, name)) continue;
            var dismiss = dismissed.GetValueOrDefault(name);
            var current = group.Where(j =>
            {
                if (j.Start <= dismiss || j.Updated > now.AddMinutes(1)) return false;
                if (j.Updated >= started) return true;
                if (!j.Done && now - j.Updated < SignalLifetime)
                {
                    if (j.Key != "") resumed.Add(j.Key);
                    return true;
                }
                return resumed.Contains(j.Key);
            }).ToArray();
            if (options.Pinned.Contains(name)) { result[name] = group.ToArray(); continue; }
            if (current.Length == 0) continue;
            if (options.HideAfter == 0) { result[name] = current; continue; }
            var end = current.Max(j => j.Updated.Add(j.Done ? TimeSpan.FromSeconds(Math.Clamp(options.HideAfter, 5, 3600)) : SignalLifetime));
            if (end > now) NextChange = end < NextChange ? end : NextChange;
            if (end > now || hold(name)) result[name] = current;
        }
        return result;
    }
}
