global using static CodexMonitor.Translations;
using System.Runtime.CompilerServices;
using System.Windows.Automation;
using System.Windows.Markup;

namespace CodexMonitor;

internal static class Translations
{
    public static string L(string key) => Locale.Text(key);
    public static string L(string key, params object?[] args) => Locale.Format(key, args);
}

internal static class Locale
{
    internal const string Default = "en";
    internal static readonly (string Code, string Name)[] Languages =
    [
        ("en", "English"), ("zh-CN", "简体中文"), ("zh-TW", "繁體中文"),
        ("ja", "日本語"), ("ko", "한국어"), ("de", "Deutsch"),
        ("fr", "Français"), ("es", "Español")
    ];

    // Labels are tracked by reference, never by matching text. A host named "History"
    // and a command that prints "Settings" must be left alone on a language switch.
    sealed record Label(string Language, string Key, object?[]? Values = null);
    static readonly ConditionalWeakTable<string, Label> labels = new();
    internal sealed record Catalog(string Code, CultureInfo Culture, Dictionary<string, string> Items);
    static readonly Dictionary<string, Lazy<Catalog>> resources = Languages.ToDictionary(
        x => x.Code, x => new Lazy<Catalog>(() => Read(x.Code)));
    static volatile Catalog current = resources[Default].Value;
    internal static string Code => current.Code;
    internal static CultureInfo Culture => current.Culture;
    internal static string Normalize(string? code) => Languages.FirstOrDefault(x =>
        string.Equals(x.Code, code?.Trim(), StringComparison.OrdinalIgnoreCase)).Code ?? Default;
    internal static Catalog Get(string code) => resources[Normalize(code)].Value;
    static Catalog Read(string code)
    {
        using var stream = typeof(Locale).Assembly.GetManifestResourceStream($"CodexMonitor.Locales.{code}.json")
            ?? throw new InvalidDataException("Missing language resource: " + code);
        var items = JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? throw new InvalidDataException(code);
        foreach (var item in items)
            if (!item.Value.Contains('{')) labels.Add(item.Value, new(code, item.Key));
        return new(code, CultureInfo.GetCultureInfo(code), items);
    }
    internal static void Use(string? code)
    {
        current = Get(Normalize(code));
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture = current.Culture;
    }
    internal static string Text(string key) => current.Items[key];
    internal static string Format(string key, object?[] values)
    {
        var table = current;
        string result = string.Format(table.Culture, table.Items[key], values);
        if (result.Length == 0) return "";
        if (values.Any(v => ReferenceEquals(v, result))) result = new string(result.AsSpan());
        labels.Add(result, new(table.Code, key, values));
        return result;
    }
    internal static string Join(params string[] parts)
    {
        string text = string.Concat(parts);
        if (text.Length > 0 && !parts.Any(v => ReferenceEquals(v, text))) labels.Add(text, new(Code, "", parts));
        return text;
    }
    internal static string Resolve(string value)
    {
        if (!labels.TryGetValue(value, out var label) || label.Language == Code) return value;
        if (label.Values == null) return Text(label.Key);
        if (label.Key.Length == 0) return Join(((string[])label.Values).Select(Resolve).ToArray());
        return Format(label.Key, label.Values.Select(v => v is string s ? Resolve(s) : v).ToArray());
    }
    internal static bool Is(string value, string key) => labels.TryGetValue(value, out var label)
        && (label.Key == "" ? label.Values?.FirstOrDefault() is string first && Is(first, key) : label.Key == key);

    // Only the UI thread walks open windows, and only when the preference changes.
    // Avoid replacing controls so selection, scroll position and subscriptions survive.
    internal static void Translate(DependencyObject root)
    {
        HashSet<DependencyObject> seen = [];
        void Visit(DependencyObject obj)
        {
            if (!seen.Add(obj)) return;
            void Change(DependencyProperty property)
            {
                if (obj.GetValue(property) is string old && labels.TryGetValue(old, out _))
                    obj.SetCurrentValue(property, Resolve(old));
            }
            if (obj is Window window)
            {
                Change(Window.TitleProperty);
                window.Language = XmlLanguage.GetLanguage(Code);
            }
            if (obj is FrameworkElement)
            {
                Change(FrameworkElement.ToolTipProperty);
                Change(AutomationProperties.NameProperty);
            }
            if (obj is TextBlock) Change(TextBlock.TextProperty);
            if (obj is ContentControl) Change(ContentControl.ContentProperty);
            if (obj is System.Windows.Documents.Run) Change(System.Windows.Documents.Run.TextProperty);
            if (obj is TextBoxBase or PasswordBox) return;
            if (obj is Visual)
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(obj); i++) Visit(VisualTreeHelper.GetChild(obj, i));
            if (obj is FrameworkElement or FrameworkContentElement)
                foreach (var child in LogicalTreeHelper.GetChildren(obj).OfType<DependencyObject>().ToArray()) Visit(child);
        }
        Visit(root);
    }

    // Existing settings, historical records and scheduler messages use stable values.
    // Translate these values only where a typed status or built-in label is displayed.
    internal static string BuiltIn(string token) => token switch
    {
        "environment" => L("byEnvironment"),
        "host" => L("byHost"),
        "project" => L("project"),
        "session" => L("session"),
        "timeline" => L("timeline"),
        "全部环境" => L("allEnvs"),
        "未记录项目" => L("noProject"),
        "默认发行版" => L("defaultDistro"),
        "WSL · 默认发行版" => Join("WSL · ", L("defaultDistro")),
        "交互式 SSH 会话" => L("sshSession"),
        "全部" => L("all"),
        "运行中" => L("running"),
        "排队中" => L("queued"),
        "已结束" => L("ended"),
        "异常" => L("issues"),
        "空闲" => L("idle"),
        "使用中" => L("inUse"),
        "不可用" => L("unavailable"),
        "未知" => L("unknown"),
        "全部分区" => L("allPartitions"),
        "总览" => L("overview"),
        "内存" => L("memory"),
        "磁盘" => L("disk"),
        "网络" => L("network"),
        "已更新" => L("updated"),
        "未找到 squeue" => L("missingSqueue"),
        "队列查询失败" => L("queueFailed"),
        "未提供作业历史" => L("noHistory"),
        "历史查询失败" => L("historyFailed"),
        "没有可用的步骤统计" => L("noSteps"),
        "未找到 sinfo" => L("missingSinfo"),
        "nodeAccess" => L("nodeAccess"),
        "nodeTimeout" => L("nodeTimeout"),
        "计算节点查询失败" => L("nodesFailed"),
        "无法识别节点列表" => L("badNodes"),
        _ => Resolve(token)
    };

    internal static string RouteLabel(string name)
    {
        const string placeholder = "WSL · 默认发行版";
        if (!name.Contains(placeholder, StringComparison.Ordinal)) return name;
        var distro = Linux.Standard;
        var parts = name.Split(" → ", 7, StringSplitOptions.None);
        if (!parts.Contains(placeholder)) return name;
        var labels = new List<string>();
        foreach (var part in parts)
        {
            if (labels.Count > 0) labels.Add(" → ");
            if (part == placeholder)
            {
                labels.Add("WSL · ");
                labels.Add(distro == "默认发行版" ? L("defaultDistro") : distro);
            }
            else labels.Add(part);
        }
        return Join(labels.ToArray());
    }
    internal static string DisplayLog(string text)
    {
        if (text.Length == 0 || Code == "zh-CN") return text;
        return text.Replace("[私钥已隐藏]", L("hiddenKey")).Replace("[内容过于复杂，已安全隐藏]", L("hiddenComplex"))
            .Replace("[敏感输入已隐藏]", L("sensitive")).Replace("并行返回缺少对应标识，无法分配输出。", L("unmatchedOutput"));
    }
}
