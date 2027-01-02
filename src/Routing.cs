namespace CodexMonitor;

public record Route(string Host, string Chain, string Inner, bool Interactive = false);
public static class Routing
{
    // Keep the original quoting of every argument after the executable.
    record Arg(string Value, int Start);
    internal static string[] Words(string cmd) => Split(cmd).Select(a => a.Value).ToArray();
    static List<Arg> Split(string cmd)
    {
        List<Arg> t = new();
        for (int i = 0; i < cmd.Length && t.Count < 128;)
        {
            if (char.IsWhiteSpace(cmd[i])) { i++; continue; }
            if (cmd[i] == '#') break;
            int start = i; char quote = '\0'; StringBuilder value = new();
            while (i < cmd.Length)
            {
                char ch = cmd[i++];
                if (quote == '\0' && char.IsWhiteSpace(ch)) break;
                if (ch == quote) { quote = '\0'; continue; }
                if (quote == '\0' && ch is '"' or '\'') { quote = ch; continue; }
                if (ch is '\\' or '`' && i < cmd.Length && cmd[i] == '"' && quote != '\'') ch = cmd[i++];
                value.Append(ch);
            }
            t.Add(new(value.ToString(), start));
        }
        return t;
    }
    public static Route Detect(string source, string command, string standard = "默认发行版")
    {
        string target = source, inner = command, chain = source; bool interactive = false;
        for (int layer = 0; layer < 6; layer++)
        {
            var t = Split(inner); int i = 0;
            while (i < t.Count && (t[i].Value is "&" or "exec" or "sudo" or "env" or "command" || Regex.IsMatch(t[i].Value, @"^\w+="))) i++;
            if (i >= t.Count) break;
            string bin = t[i++].Value.Replace('\\', '/').Split('/').Last().ToLowerInvariant();
            if (bin.EndsWith(".exe")) bin = bin[..^4];
            string Rest() => i >= t.Count ? "" : i == t.Count - 1 ? t[i].Value : inner[t[i].Start..].Trim();
            if (bin is "powershell" or "pwsh" or "cmd" or "bash" or "sh" or "zsh" or "dash")
            {
                while (i < t.Count && t[i].Value.ToLowerInvariant() is not ("-c" or "-lc" or "-ic" or "-command" or "/c" or "-ilc")) i++;
                if (++i >= t.Count) break;
                inner = Rest(); continue;
            }
            if (bin == "wsl")
            {
                string dist = standard;
                while (i < t.Count && t[i].Value.StartsWith('-'))
                {
                    string flag = t[i++].Value;
                    if (flag is "--" or "--exec" or "-e") break;
                    if (flag is "-d" or "--distribution") { if (i < t.Count) dist = t[i++].Value; }
                    else if (flag.StartsWith("--distribution=")) dist = flag.Split('=', 2)[1];
                    else if (flag is "-u" or "--user" or "--cd" or "--shell-type") { i++; }
                    else if (flag is not "--system") return new(target, chain, inner);
                }
                target = "WSL · " + dist;
            }
            else if (bin == "ssh")
            {
                while (i < t.Count && t[i].Value.StartsWith('-'))
                {
                    var flag = t[i++].Value;
                    if (flag == "--") break;
                    if (flag is "-V" or "-Q" or "-G") return new(target, chain, inner);
                    if (flag.Length == 2 && "BbcDEeFIiJLlmOoPpQRSWw".Contains(flag[1])) i++;
                }
                if (i >= t.Count) break;
                string host = t[i++].Value.Split('@').Last();
                if (host.StartsWith("ssh://")) host = host[6..];
                if (!Regex.IsMatch(host, @"^[\w.\-:\[\]]+$")) break;
                target = "SSH · " + host;
                while (i < t.Count && t[i].Value is "-t" or "-tt" or "--") i++;
                interactive = i >= t.Count || (t[i].Value.Replace('\\', '/').Split('/').Last() is "bash" or "sh" or "zsh" or "fish" or "ksh"
                    && t.Skip(i + 1).All(x => x.Value is "-l" or "-i" or "-il" or "-li" or "--login" or "--noprofile" or "--norc"));
            }
            else break;
            chain += " → " + target; inner = Rest();
            if (interactive || inner == "") break;
        }
        return new(target, chain, interactive ? "交互式 SSH 会话" : inner, interactive);
    }
}
public sealed record Source
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Type { get; set; } = "Windows";
    public string Host { get; set; } = "";
    public string User { get; set; } = "";
    public string IdentityFile { get; set; } = "";
    public bool UsePasswordWithKey { get; set; }
    public int Port { get; set; }
    public string DisplayName { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore] public string ServerName => DisplayName.Length > 0 ? DisplayName : Host;
    public string Root { get; set; } = Probe.LocalRoot;
    public int Interval { get; set; } = 5;
    public bool Enabled { get; set; } = true;
    [System.Text.Json.Serialization.JsonIgnore] public string Label => Type == "Windows" ? (Host == "" ? Type : Host) : Type + " · " + Host;
    [System.Text.Json.Serialization.JsonIgnore] public string PathRoot => Environment.ExpandEnvironmentVariables(Root);
}
public record Bounds(double X, double Y, double W, double H, bool Top = false, bool Mini = false, bool Max = false);
public class Options
{
    public string Language { get; set; } = Locale.Default;
    public List<Source> Sources { get; set; } = [new() { Id = "local" }];
    public Dictionary<string, string> Corrections { get; set; } = new();
    public Dictionary<string, int> Fonts { get; set; } = new();
    public Dictionary<string, Bounds> Windows { get; set; } = new();
    public Dictionary<string, double> Ratios { get; set; } = new();
    public string Group { get; set; } = "environment";
    public List<string> Locked { get; set; } = [];
    public int Days { get; set; } = 90;
    public bool AutoWsl { get; set; } = true;
    public bool AutoSsh { get; set; } = true;
    public int HideAfter { get; set; } = 0;
    public string StartPage { get; set; } = "monitor";
    public List<ClusterProfile> Servers { get; set; } = [];
    public int SampleSeconds { get; set; } = 2;
    public double SidebarWidth { get; set; } = 224;
    public int DisconnectAfter { get; set; } = 300;
    public List<string> Pinned { get; set; } = [];
    public List<string> Favorites { get; set; } = [];
    public List<string> RecentPanels { get; set; } = [];
    public string ColorMode { get; set; } = "dark";
    public string Accent { get; set; } = "mint";
    public string Typeface { get; set; } = "Consolas";
    public int TextSize { get; set; } = 16;
    public bool Compact { get; set; } = true;
    public bool ShowImportance { get; set; }
    public bool ShowExplanations { get; set; } = true;
    public string GuideMode { get; set; } = "hover";
    public int RecentLimit { get; set; } = 8;
    public static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodexMonitor");
    public static string FileName => Path.Combine(Home, "settings.json");
    [System.Text.Json.Serialization.JsonIgnore] internal bool ReadFailed { get; private set; }
    public bool SystemAlerts { get; set; }
    public bool OnlyFailures { get; set; }
    public int QuietFrom { get; set; }
    public int QuietTo { get; set; }
    public bool UseLexicon { get; set; } = true;
    public List<GuideRule> Lexicon { get; set; } = [];
    public string? NetworkKey { get; set; }
    internal Options EditableCopy()
    {
        var copy = (Options)MemberwiseClone();
        copy.Pinned = [.. Pinned];
        return copy;
    }
    public static Options Load() => LoadFile(FileName);
    internal static Options LoadFile(string path)
    {
        try { return RestoreSettings(File.ReadAllText(path)); }
        catch (FileNotFoundException) { return new(); }
        catch (DirectoryNotFoundException) { return new(); }
        catch { return new() { ReadFailed = true }; }
    }
    internal static Options? Startup()
    {
        while (true)
        {
            var o = Load();
            if (!o.ReadFailed) return o;
            var choice = MessageBox.Show(L("configRecovery"), "Codex Monitor", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
            if (choice == MessageBoxResult.Yes) continue;
            if (choice == MessageBoxResult.Cancel) return o;
            try { return RestoreBackup(FileName); }
            catch { MessageBox.Show(L("saveFailed"), "Codex Monitor"); }
        }
    }
    internal static Options RestoreBackup(string path)
    {
        var restored = RestoreSettings(File.ReadAllText(path + ".bak"));
        restored.Write(path, path + ".invalid-" + Guid.NewGuid().ToString("N"));
        return restored;
    }
    public static Options RestoreSettings(string text)
    {
        var o = JsonSerializer.Deserialize<Options>(text) ?? throw new JsonException();
        o.Language = Locale.Normalize(o.Language);
        if (text.Contains("\"ChineseGuide\"") && !text.Contains("\"ShowExplanations\""))
        {
            using var legacy = JsonDocument.Parse(text);
            string old = legacy.RootElement.S("ChineseGuide");
            o.ShowExplanations = old != "off";
            if (old == "always") o.GuideMode = "always";
        }
        if (o.GuideMode != "always") o.GuideMode = "hover";
        o.Sources ??= [new() { Id = "local" }];
        var ids = new HashSet<string>();
        o.Sources.RemoveAll(s => s == null || s.Type is not ("Windows" or "WSL" or "SSH") || string.IsNullOrWhiteSpace(s.Id) ||
            string.IsNullOrWhiteSpace(s.Root) || s.User == null || s.Host == null || s.DisplayName == null || !ids.Add(s.Id));
        o.QuietFrom = Math.Clamp(o.QuietFrom, 0, 23); o.QuietTo = Math.Clamp(o.QuietTo, 0, 23);
        o.Lexicon ??= [];
        o.Lexicon.RemoveAll(x => x == null || !x.Valid);
        o.Servers ??= [];
        o.Servers.RemoveAll(x => x == null || !x.Valid);
        o.Windows ??= []; o.Fonts ??= []; o.Corrections ??= []; o.Ratios ??= []; o.Pinned ??= []; o.RecentPanels ??= []; o.Locked ??= []; o.Favorites ??= [];
        foreach (var values in new[] { o.Pinned, o.RecentPanels, o.Locked, o.Favorites }) values.RemoveAll(string.IsNullOrWhiteSpace);
        o.Corrections = o.Corrections.Where(x => !string.IsNullOrWhiteSpace(x.Value)).ToDictionary();
        o.Windows = o.Windows.Where(x => x.Value is { W: > 0 and < 100000, H: > 0 and < 100000 }).ToDictionary();
        o.TextSize = Math.Clamp(o.TextSize, 11, 30);
        o.Typeface ??= "Consolas";
        o.SampleSeconds = o.SampleSeconds is 1 or 2 or 5 ? o.SampleSeconds : 2;
        o.DisconnectAfter = o.DisconnectAfter is -1 or 0 or 300 or 900 or 1800 ? o.DisconnectAfter : 300;
        o.Days = Math.Clamp(o.Days, 1, 3650);
        o.RecentLimit = Math.Clamp(o.RecentLimit, 0, 1500);
        o.Group = o.Group switch
        {
            "主机" or "host" => "host",
            "项目" or "project" => "project",
            "会话" or "session" => "session",
            "总时间线" or "timeline" => "timeline",
            _ => "environment"
        };
        o.StartPage ??= "monitor";
        return o;
    }
    public void Save(string? destination = null)
    {
        if (ReadFailed) throw new IOException();
        string path = destination ?? FileName;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        Write(path, path + ".bak");
    }
    void Write(string path, string backup)
    {
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(tmp, json);
            if (File.Exists(path))
            {
                if (backup == path + ".bak") RestoreSettings(File.ReadAllText(path));
                File.Replace(tmp, path, backup);
            }
            else
            {
                File.Move(tmp, path);
                if (!File.Exists(backup)) File.Copy(path, backup);
            }
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
