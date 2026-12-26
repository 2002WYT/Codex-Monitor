namespace CodexMonitor;

public interface IComputeProbe
{
    Task<ComputeSnapshot> Nodes(CancellationToken ct);
}

public sealed record ComputeNode(string Name, string State, int? Allocated, int? Total, double? Load, long? Memory, long? Free, string Gres)
{
    public List<string> Partitions { get; } = [];
    public string Group => State.ToLowerInvariant().TrimEnd('+', '#', '$', '~', '%', '@', '^', '!') switch
    {
        "idle" or "idle~" when !State.EndsWith('~') => "空闲",
        "allocated" or "mixed" or "completing" or "alloc" or "mix" or "comp" => "使用中",
        "unknown" or "unk" or "" => "未知",
        _ => "不可用"
    };
    public string Status => State.ToLowerInvariant() switch
    {
        "idle" => L("idle"),
        "allocated" or "alloc" => L("allocated"),
        "mixed" or "mix" => L("mixed"),
        "completing" or "comp" => L("finishing"),
        "drained" or "drain" => L("drained"),
        "draining" or "drng" => L("draining"),
        "down" => L("offline"),
        "maintenance" or "maint" => L("maintenance"),
        "reserved" or "resv" => L("reserved"),
        "fail" or "failed" or "failing" => L("fault"),
        "idle~" => L("poweredOff"),
        _ when State.EndsWith('*') => L("unresponsive"),
        _ => State
    };
    public string GPU => string.Join("  ", Regex.Matches(Gres, @"(?:^|,)gpu(?::([A-Za-z0-9_.-]+))?:(\d+)(?=[(,]|$)", RegexOptions.IgnoreCase)
        .Select(m => m.Groups[1].Success ? m.Groups[1].Value + " × " + m.Groups[2].Value : "GPU × " + m.Groups[2].Value));
}

public sealed record GpuCapacity(string Partition, int? FreeCards)
{
    public SortedDictionary<int, int> RunnableJobs { get; } = [];
}
public sealed record ComputeSnapshot(DateTimeOffset? At, string Status, ComputeNode[] Nodes)
{
    public GpuCapacity[] Capacities { get; init; } = [];
    static GpuCapacity[] CapacityTables(string text)
    {
        // Some managed clusters expose partition capacity instead of machine names.
        var pools = new Dictionary<string, GpuCapacity>(StringComparer.OrdinalIgnoreCase);
        int[]? requests = null;
        bool counts = false;
        foreach (var line in text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.EndsWith('：') || line.EndsWith(':')) { counts = false; requests = null; continue; }
            var fields = Regex.Split(line, @"\s+");
            if (fields.Length < 2) continue;
            if (fields[0].Equals("Partition", StringComparison.OrdinalIgnoreCase))
            {
                counts = fields[1] == "可用GPU数量";
                requests = counts ? null : fields.Skip(1).Select(x => int.TryParse(Regex.Match(x, @"^(\d+)卡GPU$", RegexOptions.IgnoreCase).Groups[1].Value, out int n) ? n : 0).ToArray();
                if (requests?.Any(x => x <= 0) == true) requests = null;
                continue;
            }
            if (counts && int.TryParse(fields[1], out int free) && free >= 0)
                pools[fields[0]] = new(fields[0], free);
            if (requests != null && fields.Length == requests.Length + 1)
            {
                if (!pools.TryGetValue(fields[0], out var pool)) pool = new(fields[0], null);
                for (int i = 0; i < requests.Length; i++)
                    if (int.TryParse(fields[i + 1], out int n) && n >= 0) pool.RunnableJobs[requests[i]] = n;
                if (pool.RunnableJobs.Count > 0) pools[fields[0]] = pool;
            }
        }
        return pools.Values.ToArray();
    }
    public static ComputeSnapshot Read(byte[] bytes)
    {
        using var doc = JsonDocument.Parse(bytes);
        var node = doc.RootElement;
        var stamp = node.Get("at").GetInt64();
        return Parse(node.S("nodes"), stamp > 0 ? DateTimeOffset.FromUnixTimeSeconds(stamp).ToLocalTime() : null, node.S("status"));
    }
    public static ComputeSnapshot Parse(string raw, DateTimeOffset? sampled = null, string status = "已更新")
    {
        var all = new Dictionary<string, ComputeNode>(StringComparer.OrdinalIgnoreCase);
        static long? Size(string field) => long.TryParse(field.TrimEnd('+'), NumberStyles.None, CultureInfo.InvariantCulture, out var mb) && mb >= 0 && mb < 1073741824 ? mb * 1048576 : null;
        static int? Cpus(string? field) => int.TryParse(field, NumberStyles.None, CultureInfo.InvariantCulture, out var cores) ? cores : null;
        foreach (var row in raw.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var f = row.Split('|', 8, StringSplitOptions.TrimEntries);
            if (f.Length < 8 || f[0] == "" || f[2] == "") continue;
            if (!all.TryGetValue(f[0], out var n))
            {
                var a = f[3].Split('/');
                int? total = Cpus(a.ElementAtOrDefault(3));
                int? allocated = Cpus(a[0]);
                double? load = double.TryParse(f[4], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var l) && double.IsFinite(l) && l >= 0 && l < 1000000 ? l : null;
                n = new(f[0], f[2], allocated, total, load, Size(f[5]), Size(f[6]), f[7]);
                all.Add(n.Name, n);
            }
            var part = f[1].TrimEnd('*');
            if (part.Length > 0 && !n.Partitions.Contains(part)) n.Partitions.Add(part);
        }
        GpuCapacity[] pools = all.Count == 0 ? CapacityTables(raw) : [];
        if (!string.IsNullOrWhiteSpace(raw) && all.Count == 0 && pools.Length == 0 && status == "已更新") status = "无法识别节点列表";
        return new(sampled, status, all.Values.ToArray()) { Capacities = pools };
    }
    // Match only nodes already returned by the scheduler. Do not expand an arbitrary numeric range.
    public static bool Assigned(string expression, string name)
    {
        if (string.IsNullOrWhiteSpace(expression) || expression.Length > 32768 || name.Length > 256) return false;
        var parts = Regex.Matches(expression, @"(?:[^,\[\]]+|\[[^\[\]]*\])+", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(500));
        foreach (Match part in parts)
        {
            var text = part.Value.AsSpan().Trim();
            var rest = name.AsSpan();
            while (true)
            {
                var i = text.IndexOf('[');
                if (i < 0) { if (text.Equals(rest, StringComparison.OrdinalIgnoreCase)) return true; break; }
                if (!rest.StartsWith(text[..i], StringComparison.OrdinalIgnoreCase)) break;
                rest = rest[i..]; text = text[(i + 1)..];
                var end = text.IndexOf(']');
                if (end < 0) break;
                int length = 0;
                while (length < rest.Length && char.IsAsciiDigit(rest[length])) length++;
                if (!int.TryParse(rest[..length], out int value)) break;
                bool match = false;
                foreach (var spec in text[..end].ToString().Split(','))
                {
                    var pair = spec.Split('-', 2);
                    if (pair.Length == 1) { if (rest[..length].SequenceEqual(spec)) { match = true; break; } continue; }
                    if (pair[0].StartsWith('0') && pair[0].Length > 1 && pair[0].Length != length) continue;
                    if (int.TryParse(pair[0], out int min) && int.TryParse(pair[1], out int max) && min <= value && value <= max) { match = true; break; }
                }
                if (!match) break;
                rest = rest[length..]; text = text[(end + 1)..];
            }
        }
        return false;
    }
}
