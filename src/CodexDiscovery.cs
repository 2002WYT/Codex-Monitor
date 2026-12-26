using Microsoft.Win32;

namespace CodexMonitor;
public sealed record SessionFolder(string Path, string Origin, int Count, DateTime? Latest, string Issue = "")
{
    public string Status => Issue != "" ? Issue : Count == 0 ? "目录为空，等待新会话" : $"{Count:N0}{(Count >= 5000 ? "+" : "")} 个会话文件    最近写入 {Latest:yyyy-MM-dd HH:mm}";
}
public static class CodexDiscovery
{
    public static string Normalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
            if (expanded.StartsWith("~/") || expanded.StartsWith(@"~\")) expanded = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), expanded[2..]);
            if (!Path.IsPathFullyQualified(expanded)) return "";
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(expanded));
        }
        catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException) { return ""; }
    }
    public static string SessionsUnder(string home)
    {
        var path = Normalize(home);
        return path == "" ? "" : Path.GetFileName(path).Equals("sessions", StringComparison.OrdinalIgnoreCase) ? path : Path.Combine(path, "sessions");
    }
    public static string DefaultRoot()
    {
        var setting = SessionsUnder(Environment.GetEnvironmentVariable("CODEX_HOME") ?? "");
        return setting != "" ? setting : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex", "sessions");
    }
    public static IEnumerable<(string path, string origin)> Roots()
    {
        foreach (var source in new[] { EnvironmentVariableTarget.Process, EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine })
        {
            string? env = null;
            try { env = Environment.GetEnvironmentVariable("CODEX_HOME", source); } catch (System.Security.SecurityException) { }
            if (!string.IsNullOrWhiteSpace(env)) yield return (SessionsUnder(env), "CODEX_HOME");
        }
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        yield return (Path.Combine(profile, ".codex", "sessions"), "Windows 用户目录");
        if (Environment.GetEnvironmentVariable("HOME") is { Length: > 0 } h) yield return (Path.Combine(h, ".codex", "sessions"), "HOME");
        foreach (var root in new[] { local, roaming })
        {
            yield return (Path.Combine(root, "Codex", "sessions"), "Codex 应用目录");
            yield return (Path.Combine(root, "OpenAI", "Codex", "sessions"), "OpenAI 应用目录");
            yield return (Path.Combine(root, "Codex", ".codex", "sessions"), "Codex 应用目录");
        }
        string[] packages = [];
        try { packages = Directory.GetDirectories(Path.Combine(local, "Packages"), "OpenAI.Codex*"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        foreach (var p in packages)
        {
            foreach (var name in new[] { "LocalState", "LocalCache", "LocalCache\\Local\\Codex", "LocalCache\\Roaming\\Codex" })
            {
                yield return (Path.Combine(p, name, "sessions"), "Windows 应用目录");
                yield return (Path.Combine(p, name, ".codex", "sessions"), "Windows 应用目录");
            }
        }
    }
    // Only known, local paths. Discovery never opens the contents of a conversation.
    public static List<SessionFolder> Scan(IEnumerable<(string path, string origin)> roots, CancellationToken ct)
    {
        List<SessionFolder> result = [];
        HashSet<string> visited = new(StringComparer.OrdinalIgnoreCase);
        foreach (var (candidate, origin) in roots)
        {
            ct.ThrowIfCancellationRequested();
            var path = Normalize(candidate);
            if (path == "" || path.StartsWith(@"\\") || !visited.Add(path)) continue;
            if (!Directory.Exists(path)) continue;
            var folder = Inspect(path, origin, ct);
            result.Add(folder);
        }
        return result.OrderBy(x => x.Issue != "").ThenByDescending(x => x.Count > 0).ThenByDescending(x => x.Origin == "CODEX_HOME")
            .ThenByDescending(x => x.Latest).ToList();
    }
    public static SessionFolder Inspect(string path, string origin, CancellationToken ct)
    {
        var root = Normalize(path);
        if (root == "" || root.StartsWith(@"\\")) return new(root, origin, 0, null, "请选择本机文件夹，WSL 和 SSH 请从数据源添加");
        if (Directory.Exists(Path.Combine(root, "sessions"))) root = Path.Combine(root, "sessions");
        else if (Directory.Exists(Path.Combine(root, ".codex", "sessions"))) root = Path.Combine(root, ".codex", "sessions");
        if (!Directory.Exists(root)) return new(root, origin, 0, null, "目录不存在或无法访问");
        if (root == Path.GetPathRoot(root)) return new(root, origin, 0, null, "请选择会话目录");
        int count = 0; DateTime? latest = null;
        try
        {
            var opt = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint, MatchCasing = MatchCasing.CaseInsensitive };
            foreach (var file in new DirectoryInfo(root).EnumerateFiles("rollout-*.jsonl", opt))
            {
                ct.ThrowIfCancellationRequested();
                var stamp = file.LastWriteTime;
                if (latest == null || stamp > latest) latest = stamp;
                if (++count >= 5000) break;
            }
        }
        catch (UnauthorizedAccessException) { return new(root, origin, 0, null, "没有访问此目录的权限"); }
        catch (IOException) { return new(root, origin, 0, null, "目录读取失败"); }
        if (count == 0 && !Path.GetFileName(root).Equals("sessions", StringComparison.OrdinalIgnoreCase)) return new(root, origin, 0, null, "未找到 sessions 或 rollout 会话文件");
        return new(root, origin, count, latest);
    }
}
internal sealed class CodexFinder : FrameWindow
{
    readonly StackPanel rows = new();
    readonly TextBlock status = T("", 14, Muted);
    readonly Button again;
    CancellationTokenSource? scan;
    readonly string initial;
    internal string Chosen { get; private set; } = "";
    internal CodexFinder(Window owner, string path) : base("查找 Codex", 696, 520)
    {
        initial = path;
        Owner = owner; WindowStartupLocation = WindowStartupLocation.CenterOwner; Brand("查找 Codex");
        MinWidth = 510; MinHeight = 360;
        var body = Root.Add(new DockPanel().M(18, 3, 18, 18));
        var head = body.Add(new DockPanel().M(2, 0, 0, 14), Dock.Top);
        again = head.Add(B("重新查找", () => Search(), "\uE72C"), Dock.Right);
        head.Add(T("本机会话目录", 19, Paper, true));
        var foot = body.Add(new DockPanel().M(0, 14, 0, 0), Dock.Bottom);
        foot.Add(B("选择文件夹", Browse, "\uE8B7", active: true), Dock.Right);
        foot.Add(B("取消", Close).M(6, 0, 8), Dock.Right);
        status.TextWrapping = TextWrapping.Wrap; foot.Add(status);
        body.Add(Box(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, Design.Panel, 8, 16, BorderColor));
        Loaded += (_, _) => Search();
        Closed += (_, _) => scan?.Cancel();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }
    void Browse()
    {
        var picker = new OpenFolderDialog { Title = "选择 .codex 或 sessions 文件夹" };
        if (picker.ShowDialog(this) == true) Search(picker.FolderName);
    }
    async void Search(string? custom = null)
    {
        scan?.Cancel();
        using var token = scan = new();
        again.IsEnabled = false; rows.Children.Clear();
        status.Text = "正在检查会话目录…";
        try
        {
            var found = await Task.Run(() => custom != null ? new List<SessionFolder> { CodexDiscovery.Inspect(custom, "手动选择", token.Token) } :
                CodexDiscovery.Scan(CodexDiscovery.Roots().Append((initial, "当前目录")), token.Token), token.Token);
            if (token.IsCancellationRequested) return;
            status.Text = "";
            if (found.Count == 0)
            {
                rows.Add(T("没有找到 Codex 会话", 17, Paper, true).M(4, 8));
            }
            foreach (var item in found)
            {
                if (rows.Children.Count != 0) rows.Add(Box(null, BorderColor, 0).M(0, 15, 0, 15)).Height = 1;
                var row = rows.Add(new DockPanel());
                if (item.Issue == "") row.Add(B("使用此目录", () => { Chosen = item.Path; DialogResult = true; }, active: true).M(12), Dock.Right);
                var col = row.Add(new StackPanel());
                col.Add(T(item.Origin, 15, Paper, true));
                col.Add(T(item.Path, 14, Blue).M(0, 6)).TextWrapping = TextWrapping.Wrap;
                col.Add(T(item.Status, 14, item.Issue != "" ? Amber : Muted).M(0, 7)).TextWrapping = TextWrapping.Wrap;
            }
        }
        catch (OperationCanceledException) { }
        catch { if (!token.IsCancellationRequested) status.Text = "查找失败，可以手动选择目录。"; }
        finally { if (scan == token) { scan = null; again.IsEnabled = true; } }
    }
}
