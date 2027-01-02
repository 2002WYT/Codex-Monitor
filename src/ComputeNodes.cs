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
        "unknown" or "unk" => L("unknown"),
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
        // Accept only headers with explicit GPU units. A bare "free" column
        // could be about CPUs, nodes or memory on a site-specific wrapper.
        var pools = new Dictionary<string, GpuCapacity>(StringComparer.OrdinalIgnoreCase);
        int[]? requests = null;
        bool counts = false;
        foreach (var line in text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.EndsWith('：') || line.EndsWith(':')) { counts = false; requests = null; continue; }
            string row = line.Replace('|', ' ').Trim();
            if (row.Length == 0 || row.Length > 8192) continue;
            var fields = Regex.Split(row, @"\s+");
            if (fields[0].ToLowerInvariant() is "partition" or "分区" or "分區")
            {
                var header = string.Concat(fields.Skip(1)).Replace("_", "").Replace("-", "").ToLowerInvariant();
                counts = header is "可用gpu数量" or "可用gpu數量" or "可用gpu" or "availablegpu" or "availablegpus"
                    or "freegpu" or "freegpus" or "gpufree" or "gpusfree" or "gpusavailable";
                requests = null;
                if (counts || fields.Length < 2) continue;
                var sizes = Regex.Matches(header, @"(\d+)(?:卡|張)?gpus?");
                if (sizes.Count == 0 || sizes.Sum(x => x.Length) != header.Length) continue;
                var values = sizes.Select(x => int.TryParse(x.Groups[1].Value, out int n) ? n : 0).ToArray();
                if (values.All(n => n > 0) && values.Distinct().Count() == values.Length) requests = values;
                continue;
            }
            string name = fields[0].TrimEnd('*');
            if (name.Length == 0 || name.Any(char.IsControl)) continue;
            if (!pools.TryGetValue(name, out var pool)) pool = new(name, null);
            if (counts && fields.Length == 2 && int.TryParse(fields[1], out int free) && free >= 0)
                pools[name] = pool with { FreeCards = free };
            if (requests != null && fields.Length == requests.Length + 1)
            {
                for (int i = 0; i < requests.Length; i++)
                    if (int.TryParse(fields[i + 1], out int n) && n >= 0) pool.RunnableJobs[requests[i]] = n;
                if (pool.RunnableJobs.Count > 0) pools[name] = pool;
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
        bool defaultTable = false;
        foreach (var row in raw.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var f = row.Split('|', StringSplitOptions.TrimEntries);
            if (f.Length == 1)
            {
                if (!defaultTable && !row.StartsWith("NODELIST", StringComparison.OrdinalIgnoreCase)) continue;
                var cols = Regex.Split(row, @"\s+");
                if (cols.Length != 4) continue;
                if (string.Join(' ', cols).Equals("NODELIST NODES PARTITION STATE", StringComparison.OrdinalIgnoreCase))
                { defaultTable = true; continue; }
                if (!defaultTable || cols[1] != "1") continue;
                f = [cols[0], cols[2], cols[3], "", "", "", "", ""];
            }
            else if (f.Length == 5 && Cpus(f[3]) is > 0 && Size(f[4]) != null)
                f = [f[0], f[1], f[2], "///" + f[3], "", f[4], "", ""];
            else if (f.Length != 8 || (f[3].Count(c => c == '/') != 3 && f[3] is not ("N/A" or "unknown" or "(null)" or ""))) continue;
            if (f[0].Length is 0 or > 256 || f[0].Any(char.IsWhiteSpace) || f[0].Any(char.IsControl) ||
                f[2].Length is 0 or > 64 || !char.IsAsciiLetter(f[2][0]) || f[2].Any(char.IsWhiteSpace) || f[2].Equals("STATE", StringComparison.OrdinalIgnoreCase)) continue;
            if (!all.TryGetValue(f[0], out var n))
            {
                var a = f[3].Split('/');
                int? total = Cpus(a.ElementAtOrDefault(3));
                int? allocated = Cpus(a[0]);
                if (total != null && allocated > total) allocated = null;
                double? load = double.TryParse(f[4].Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var l) && double.IsFinite(l) && l >= 0 && l < 1000000 ? l : null;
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
                    bool padded = pair[0].Length > 1 && pair[0][0] == '0';
                    if (padded ? length != pair[0].Length : length > 1 && rest[0] == '0') continue;
                    if (int.TryParse(pair[0], out int min) && int.TryParse(pair[1], out int max) && min <= value && value <= max) { match = true; break; }
                }
                if (!match) break;
                rest = rest[length..]; text = text[(end + 1)..];
            }
        }
        return false;
    }
}
