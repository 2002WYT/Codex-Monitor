using System.Windows.Automation;
namespace CodexMonitor;

// This list is independent of session log sources. Saved profiles do not start SSH.
public sealed record ClusterProfile(string Name, string Host, string User = "", int Port = 0)
{
    public Source Connection() => new() { Type = "SSH", DisplayName = Name, Host = Host, User = User, Port = Port, Root = "~/.codex/sessions", Enabled = false };
    public bool Valid => !string.IsNullOrWhiteSpace(Name) && Name.Length <= 80 && !Name.Any(char.IsControl) &&
        !Name.StartsWith('@') && Name is not ("全部作业" or "服务器" or "本机性能") && Remote.Valid(Connection());
}

internal sealed class ServerEditor : FrameWindow
{
    readonly TextBox name = Field(), host = Field(), user = Field(), port = Field("", 112);
    readonly PasswordBox password = new() { Background = C(Raised), Foreground = C(Paper), BorderBrush = C(BorderColor), Height = 36, Padding = new(8, 5, 8, 5), FontSize = 16, MaxLength = 1000 };
    readonly TextBlock state = T("", 14, Amber);
    readonly CancellationTokenSource lifetime = new();
    readonly HashSet<string> taken;
    readonly Source? original;
    internal ClusterProfile? Result { get; private set; }
    internal bool Remove { get; private set; }
    internal ServerEditor(Window owner, Source? item, IEnumerable<string> others, bool editable) : base(item == null ? "添加服务器" : "服务器设置", 584, 515)
    {
        Owner = owner; WindowStartupLocation = WindowStartupLocation.CenterOwner; Brand(Title);
        MinWidth = 480; MinHeight = 490;
        taken = others.ToHashSet(StringComparer.OrdinalIgnoreCase); original = item;
        var footer = Root.Add(new DockPanel().M(20, 12, 20, 18), Dock.Bottom);
        footer.Add(B("保存", Save, "\uE73E", active: true), Dock.Right);
        footer.Add(B("取消", Close).M(0, 0, 10), Dock.Right);
        if (editable && original != null) footer.Add(B("移除配置", () =>
        {
            if (MessageBox.Show(this, "从监视器移除此配置？SSH 配置文件和已保存的登录凭据将保留。", "移除配置", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            Remove = true; DialogResult = true;
        }, "\uE74D")).HorizontalAlignment = HorizontalAlignment.Left;
        var stack = new StackPanel();
        Root.Add(Box(new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, Design.Panel, 8, 20, BorderColor).M(20, 0, 20));
        void AddField(string label, FrameworkElement field)
        {
            AutomationProperties.SetName(field, label);
            var row = stack.Add(new Grid().M(0, 0, 0, 13));
            row.ColumnDefinitions.Add(new() { Width = new(119) });
            row.ColumnDefinitions.Add(new());
            row.Add(T(label, 15));
            row.Add(field); Grid.SetColumn(field, 1);
        }
        name.MaxLength = 80; host.MaxLength = user.MaxLength = 255; port.MaxLength = 5;
        name.Text = item?.ServerName ?? ""; host.Text = item?.Host ?? ""; user.Text = item?.User ?? "";
        port.Text = item?.Port is > 0 ? item.Port.ToString(CultureInfo.InvariantCulture) : "";
        name.ToolTip = "留空使用主机名"; host.ToolTip = "地址或 OpenSSH 主机别名"; port.ToolTip = "留空使用 SSH 配置";
        user.ToolTip = "留空使用 SSH 配置";
        password.ToolTip = "留空使用密钥或保留已有凭据";
        AddField("显示名称", name);
        AddField("SSH 主机", host);
        AddField("用户名", user);
        port.HorizontalAlignment = HorizontalAlignment.Left;
        AddField("端口", port);
        AddField("密码（可选）", password);
        var links = stack.Add(new DockPanel().M(119));
        links.Add(B("移除已存密码", Forget, "\uE72E"), Dock.Left);
        state.TextWrapping = TextWrapping.Wrap;
        stack.Add(state.M(0, 6));
        Closed += (_, _) => { lifetime.Cancel(); password.Clear(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } else if (e.Key == Key.Enter && Keyboard.FocusedElement is not Button) { e.Handled = true; Save(); } };
        Loaded += (_, _) => host.Focus();
    }
    ClusterProfile? Read()
    {
        state.Text = "";
        int portNumber = 0;
        if (!string.IsNullOrWhiteSpace(port.Text) && (!int.TryParse(port.Text, NumberStyles.None, CultureInfo.InvariantCulture, out portNumber) || portNumber is < 1 or > 65535))
        { state.Text = "端口范围为 1–65535"; port.Focus(); return null; }
        var alias = host.Text.Trim();
        var profile = new ClusterProfile(name.Text.Trim() == "" ? alias : name.Text.Trim(), alias, user.Text.Trim(), portNumber);
        if (!profile.Valid) { state.Text = "请检查主机名、端口和用户名"; host.Focus(); return null; }
        if (taken.Contains(profile.Name) && !profile.Name.Equals(original?.ServerName, StringComparison.OrdinalIgnoreCase))
        { state.Text = "该显示名称已存在，请换一个名称"; name.Focus(); return null; }
        return profile;
    }
    async void Forget()
    {
        if (Read() is not { } entry) return;
        IsEnabled = false;
        try
        {
            var login = await SshLogin.Resolve(entry.Connection(), lifetime.Token);
            if (lifetime.IsCancellationRequested) return;
            if (!WindowsVault.Exists(login.Key)) { state.Text = "该账号没有已存密码"; return; }
            if (MessageBox.Show(this, $"移除 {login.User} 在 {entry.Host} 上保存的密码？", "Windows 凭据管理器", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            WindowsVault.Forget(login.Key); password.Clear(); state.Text = "已移除密码";
        }
        catch { state.Text = "无法访问登录凭据"; }
        finally { IsEnabled = true; }
    }
    async void Save()
    {
        if (!IsEnabled || Read() is not { } entry) return;
        IsEnabled = false;
        try
        {
            using var secret = password.SecurePassword;
            if (secret.Length > 0)
            {
                var login = await SshLogin.Resolve(entry.Connection(), lifetime.Token);
                if (lifetime.IsCancellationRequested) return;
                if (WindowsVault.Exists(login.Key) && MessageBox.Show(this, "替换 Windows 中该账号已保存的密码？", "Windows 凭据管理器", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
                WindowsVault.Save(login.Key, login.User, password.Password);
            }
            Result = entry; DialogResult = true;
        }
        catch { state.Text = "无法保存登录凭据，请检查 OpenSSH 与主机设置。"; }
        finally { IsEnabled = true; }
    }
}
