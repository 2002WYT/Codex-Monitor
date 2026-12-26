using System.Diagnostics;
using System.Net;
using System.Net.Http;

namespace CodexMonitor;

public sealed record UpdateResult(string Message, bool Newer = false, string Tag = "");
public static class ProductInfo
{
    public const string Slug = "2002WYT/Codex-Monitor";
    public const string Repository = "https://github.com/" + Slug;
    public const string Releases = Repository + "/releases";
    public const string Latest = "https://api.github.com/repos/" + Slug + "/releases/latest";
    public static readonly Version Version = typeof(Dashboard).Assembly.GetName().Version!;
    public static string DisplayVersion => "v" + Version.ToString(3);
    public static UpdateResult Read(HttpStatusCode code, string text, Version installed)
    {
        if (code == HttpStatusCode.NotFound) return new("暂未找到公开的正式版本。");
        if (code is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests) return new("GitHub 暂时限制了请求，请稍后再试。");
        if (code != HttpStatusCode.OK) return new("GitHub 暂时不可用，请稍后再试。");
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object &&
                (!root.TryGetProperty("draft", out var d) || d.ValueKind == JsonValueKind.False) &&
                (!root.TryGetProperty("prerelease", out var p) || p.ValueKind == JsonValueKind.False) &&
                root.TryGetProperty("tag_name", out var t) && t.ValueKind == JsonValueKind.String)
            {
                if (FromTag(t.GetString(), installed) is { } parsed) return parsed;
            }
        }
        catch (JsonException) { }
        return new("无法识别版本信息，请查看发布页。");
    }
    static UpdateResult? FromTag(string? tag, Version installed)
    {
        if (tag == null || !Regex.IsMatch(tag, @"\A[vV]?\d{1,6}\.\d{1,6}\.\d{1,6}\z") ||
            !Version.TryParse(tag.TrimStart('v', 'V'), out var latest)) return null;
        var current = new Version(installed.Major, installed.Minor, Math.Max(0, installed.Build));
        return latest > current ? new($"发现新版本 v{latest}", true, tag) :
            latest == current ? new("当前已是最新正式版本。") : new($"本机版本高于已发布的 v{latest}。");
    }
    internal static UpdateResult? FromRedirect(Uri? location, Version installed)
    {
        if (location == null || !Uri.TryCreate(new Uri(Releases + "/latest"), location, out var target)) return null;
        const string prefix = Releases + "/tag/";
        if (!target.AbsoluteUri.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        return FromTag(target.AbsoluteUri[prefix.Length..], installed);
    }
    // The only entry point for an update request is the explicit button in About.
    public static async Task<UpdateResult> Check(CancellationToken ct)
    {
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 1024 * 1024 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Codex-Monitor/" + Version.ToString(3));

        try
        {
            try
            {
                // The stable public release link also works on shared networks with no anonymous API quota.
                using var head = new HttpRequestMessage(HttpMethod.Head, Releases + "/latest");
                using var response = await client.SendAsync(head, HttpCompletionOption.ResponseHeadersRead, ct);
                if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308 &&
                    FromRedirect(response.Headers.Location, Version) is { } result) return result;
            }
            catch (HttpRequestException) { }
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            using var res = await client.GetAsync(Latest, ct);
            return Read(res.StatusCode, await res.Content.ReadAsStringAsync(ct), Version);
        }
        catch (OperationCanceledException) { return new("检查超时，请稍后再试。"); }
        catch (HttpRequestException) { return new("无法连接 GitHub，请检查网络或代理设置。"); }
    }
}
public sealed partial class Preferences
{
    bool checkingUpdate;
    UpdateResult? update;
    void AboutPage()
    {
        var logo = editor.Add(new DockPanel().M(0, 4, 0, 20));
        logo.Add(new Image { Source = Mark(), Width = 56, Height = 56 }.M(0, 0, 15));
        var left = logo.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center });
        left.Add(T("Codex Monitor", 23, Paper, true));
        left.Add(T(ProductInfo.DisplayVersion + "    Windows x64", 14, Muted).M(0, 3));
        editor.Add(Box(null, BorderColor, 0)).Height = 1;
        void Open(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch { note.Text = "无法打开浏览器。"; }
        }
        var repo = editor.Add(new DockPanel { MinHeight = 76 });
        repo.Add(B("打开仓库", () => Open(ProductInfo.Repository), "\uE8A7"), Dock.Right);
        repo.Add(T(ProductInfo.Slug, 16, Paper, true));
        editor.Add(Box(null, BorderColor, 0)).Height = 1;
        var releases = editor.Add(new DockPanel { MinHeight = 76 });
        var button = releases.Add(B(checkingUpdate ? "检查中…" : "检查更新", CheckForUpdate, "\uE72C", active: true), Dock.Right);
        button.IsEnabled = !checkingUpdate;
        releases.Add(B("发布记录", () => Open(ProductInfo.Releases), "\uE8A7").M(0, 0, 10), Dock.Right);
        releases.Add(T("GitHub Releases", 16, Paper, true));
        if (update != null)
        {
            var result = editor.Add(new DockPanel().M(0, 0, 0, 16));
            if (update.Newer)
            {
                var tag = update.Tag;
                result.Add(B("更新并重启", () => InstallUpdate(tag), "\uE896", active: true), Dock.Right);
            }
            result.Add(T(update.Message, 15, update.Newer ? Mint : Muted)).TextWrapping = TextWrapping.Wrap;
        }
        editor.Add(Box(null, BorderColor, 0)).Height = 1;
        var issues = editor.Add(new DockPanel { MinHeight = 76 });
        issues.Add(B("反馈问题", () => Open(ProductInfo.Repository + "/issues"), "\uE8A7"), Dock.Right);
        issues.Add(T("GitHub Issues", 16, Paper, true));
        editor.Add(note.M(0, 8));
    }
    async void CheckForUpdate()
    {
        if (checkingUpdate) return;
        checkingUpdate = true; update = null; SelectPage(PreferencePage.About);
        try { update = await ProductInfo.Check(lifetime.Token); }
        catch { update = new("无法检查，请手动查看发布页。"); }
        finally { checkingUpdate = false; }
        if (!lifetime.IsCancellationRequested && current == null && section == PreferencePage.About) SelectPage(section);
    }
}
