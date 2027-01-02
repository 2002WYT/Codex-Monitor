global using System.IO;
global using System.Text;
global using System.Text.Json;
global using System.Text.RegularExpressions;
global using System.Globalization;
using System.Text.Json.Serialization;
namespace CodexMonitor;

public enum Phase { Sent, Approval, Running, Success, Failed, Denied, Cancelled, Unknown }
public enum Kind { Start, Poll, Result, Delta, State, Input, Abort, End }
public sealed record Item
{
    public string Id { get; set; } = "";
    public string Turn { get; set; } = "";
    public Kind Kind { get; set; }
    public DateTimeOffset At { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public DateTimeOffset? StartedAt { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Execution { get; set; }
    public string Cmd { get; set; } = "";
    public string Dir { get; set; } = "";
    public string Pid { get; set; } = "";
    public Phase Status { get; set; } = Phase.Unknown;
    public int? Exit { get; set; }
    public double? Seconds { get; set; }
    public string Stream { get; set; } = "";
    public string Body { get; set; } = "";
    public bool Truncated { get; set; }
    public bool Summary { get; set; }
    public string EventId { get; set; } = "";
    public string Session { get; set; } = "";
    public bool Wrapped { get; set; }
    [JsonIgnore] public int ParallelCalls { get; set; }
}
public record Cursor
{
    // Missing in pre-1.6.4 cursors. Re-read each available log once to backfill execution items.
    public const int CurrentFormat = 1;
    public int Format { get; set; }
    public string Session { get; set; } = "";
    public string Turn { get; set; } = "";
    public string Dir { get; set; } = "";
    public long Offset { get; set; }
    public string Fingerprint { get; set; } = "";
    public string Tail { get; set; } = "";
    public int Bad { get; set; }
    public int Valid { get; set; }
    public int Hits { get; set; }
    public DateTime Modified { get; set; }
    public Dictionary<string, int> Parallel { get; set; } = new();
    public HashSet<string> Ignored { get; set; } = new();
    public HashSet<string> ProtectedInput { get; set; } = new();
}
public static class Privacy
{
    static Regex R(string p) => new(p, RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    static readonly Regex escapes = R(@"\x1b\][^\x07\x1b]*(?:\x07|\x1b\\|$)|\x1b\[[0-?]*[ -/]*[@-~]|[\x00-\x08\x0b\x0c\x0e-\x1f\x7f-\x9f\u202a-\u202e\u2066-\u2069]");
    static readonly Regex blocks = R(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?(?:-----END [A-Z0-9 ]*PRIVATE KEY-----|\z)");
    static readonly Regex keys = R("""((?:authorization|proxy-authorization|cookie|set-cookie)\s*["']?\s*[:=]\s*)[^\r\n]+|((?:\b(?:bearer|basic)\s+)|(?:(?:(?<![\w.-])[\w.-]{0,120}(?:password|passwd|secret|token|api[_-]?key|access[_-]?key|credential)|pwd(?=[ \t]*[:=])|--password|-pass)\b["']*\s*(?:[:=][ \t]*|[ \t]+)))(?:"[^"\r\n]*"|'[^'\r\n]*'|[^\s,;}"']+)|\b(?:sk-[\w-]{10,}|gh[oprsu]_[\w-]{12,}|github_pat_[\w-]+|AKIA[A-Z0-9]{16}|eyJ[\w-]+\.[\w-]+\.[\w-]+)\b|(?<=://)[^/\s:@]+:[^\s/@]+(?=@)""");
    static readonly Regex programs = R(@"(?<![\w.:-])(?<exe>curl|mysql|mysqladmin|mysqldump|mariadb|sshpass|ssh|scp)(?:\.exe)?\b|[;&|\n]");
    static readonly Regex loginArg = R("""(?<!\S)(?<flag>(?:-u|--(?:proxy-)?user(?:[ \t]+|=)|(?-i:-p))[ \t]*)(?:"(?:\\.|[^"\\\n])*"|'[^'\n]*'|[^\s"';&|]+)+""");
    static string ScrubOptions(string text)
    {
        if (!text.Contains('-')) return text;
        Match marker = programs.Match(text);
        if (!marker.Success) return text;
        string program = "";
        return loginArg.Replace(text, option =>
        {
            while (marker.Success && marker.Index < option.Index)
            {
                program = marker.Groups["exe"].Value.ToLowerInvariant();
                marker = marker.NextMatch();
            }
            var flag = option.Groups["flag"].Value;
            bool hide = program switch
            {
                "curl" => !flag.StartsWith("-p", StringComparison.Ordinal) && option.Value.Contains(':'),
                "mysql" or "mariadb" or "mysqladmin" or "mysqldump" => flag == "-p",
                "sshpass" => flag.Trim() == "-p",
                _ => false
            };
            return hide ? flag + "••••" : option.Value;
        });
    }
    static readonly Regex refresh = R(@"[^\n\r]*\r(?!\n)");
    public static string Clean(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        try
        {
            var s = escapes.Replace(raw, "").Replace("\r\n", "\n");
            if (s.Contains('\r')) s = refresh.Replace(s, "");
            if (s.Contains("PRIVATE KEY", StringComparison.OrdinalIgnoreCase)) s = blocks.Replace(s, "[私钥已隐藏]");
            return keys.Replace(ScrubOptions(s), "$1$2••••");
        }
        catch (RegexMatchTimeoutException) { return "[内容过于复杂，已安全隐藏]"; }
    }
}
public static class JsonField
{
    public static JsonElement Get(this JsonElement j, string k) => j.ValueKind == JsonValueKind.Object && j.TryGetProperty(k, out var v) ? v : default;
    public static string S(this JsonElement j, params string[] names)
    {
        foreach (var k in names) { var v = j.Get(k); if (v.ValueKind is JsonValueKind.String or JsonValueKind.Number && v.ToString().Length > 0) return v.ToString(); }
        return "";
    }
    public static string Content(this JsonElement j) => j.ValueKind switch
    {
        JsonValueKind.Array => string.Join("", j.EnumerateArray().Select(x => x.Content())),
        JsonValueKind.Object => j.S("text", "content", "output", "delta"),
        JsonValueKind.String => j.GetString() ?? "",
        _ => ""
    };
    public static string Command(this JsonElement j)
    {
        var v = j.Get("command");
        if (v.ValueKind != JsonValueKind.Array) return j.S("cmd", "command", "script");
        return string.Join(" ", v.EnumerateArray().Select(x => x.ToString()).Select(x => x.Any(char.IsWhiteSpace) ? "\"" + x.Replace("\"", "\\\"") + "\"" : x));
    }
}
