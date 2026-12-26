using System.Windows.Automation;
namespace CodexMonitor;

// This list is independent of session log sources. Saved profiles do not start SSH.
public sealed record ClusterProfile(string Name, string Host, string User = "", int Port = 0, string IdentityFile = "", bool UsePasswordWithKey = false)
{
    public Source Connection() => new() { Type = "SSH", DisplayName = Name, Host = Host, User = User, Port = Port, IdentityFile = IdentityFile ?? "", UsePasswordWithKey = UsePasswordWithKey, Root = "~/.codex/sessions", Enabled = false };
    public bool Valid => !string.IsNullOrWhiteSpace(Name) && Name.Length <= 80 && !Name.Any(char.IsControl) &&
        !Name.StartsWith('@') && Name is not ("全部作业" or "服务器" or "本机性能") && Remote.Valid(Connection());
}

internal sealed class ServerEditor : DialogWindow
{
    readonly TextBox name = Field(), host = Field(), user = Field(), port = Field("", 112), identity = Field();
    readonly PasswordBox password = new() { Background = C(Raised), Foreground = C(Paper), BorderBrush = C(BorderColor), Height = 36, Padding = new(8, 5, 8, 5), FontSize = 16, MaxLength = 1000 };
    readonly TextBlock state = T("", 14, Amber);
    readonly CancellationTokenSource lifetime = new();
    readonly HashSet<string> taken;
    readonly Source? original;
    bool passwordRemoved;
    internal ClusterProfile? Result { get; private set; }
    internal bool Remove { get; private set; }
    internal ServerEditor(Window owner, Source? item, IEnumerable<string> others, bool editable) : base(item == null ? L("addServer") : L("serverSettings"), 628, item == null ? 503 : 548)
    {
        Owner = owner; WindowStartupLocation = WindowStartupLocation.CenterOwner; Brand(Title);
        MinWidth = 480; MinHeight = 490;
        taken = others.ToHashSet(StringComparer.OrdinalIgnoreCase); original = item;
        var footer = Root.Add(new DockPanel { LastChildFill = false }.M(20, 12, 20, 18), Dock.Bottom);
        footer.Add(B(L("save"), Save, "\uE73E", active: true), Dock.Right).MinWidth = 86;
        footer.Add(B(L("cancel"), Close).M(0, 0, 10), Dock.Right).MinWidth = 82;
        if (editable && original != null) footer.Add(B(L("removeProfile"), () =>
        {
            if (!Prompt(this, L("removeProfileConfirm"), L("removeProfile"))) return;
            Remove = true; DialogResult = true;
        }, "\uE74D")).HorizontalAlignment = HorizontalAlignment.Left;
        var stack = new StackPanel();
        Root.Add(Box(new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, Design.Panel, 8, 20, BorderColor).M(20, 0, 20));
        void AddField(string label, FrameworkElement field)
        {
            AutomationProperties.SetName(field, label);
            var row = stack.Add(new Grid().M(0, 0, 0, 13));
            row.ColumnDefinitions.Add(new() { Width = new(166) });
            row.ColumnDefinitions.Add(new());
            row.Add(T(label, 15).M(0, 0, 12)).TextWrapping = TextWrapping.Wrap;
            row.Add(field); Grid.SetColumn(field, 1);
        }
        name.MaxLength = 80; host.MaxLength = user.MaxLength = 255; port.MaxLength = 5;
        name.Text = item?.ServerName ?? ""; host.Text = item?.Host ?? ""; user.Text = item?.User ?? "";
        port.Text = item?.Port is > 0 ? item.Port.ToString(CultureInfo.InvariantCulture) : "";
        name.ToolTip = L("defaultHost"); host.ToolTip = L("hostHint"); port.ToolTip = L("configHint");
        user.ToolTip = L("configHint");
        password.ToolTip = L("keyHint");
        password.Template = (ControlTemplate)Application.Current.FindResource("SecretField");
        password.Background = C("#191B1E");
        password.BorderBrush = C("#34383F");
        password.Height = 34;
        AddField(L("displayName"), name);
        AddField(L("sshHost"), host);
        AddField(L("username"), user);
        port.HorizontalAlignment = HorizontalAlignment.Left;
        AddField(L("port"), port);
        AddField(L("optionalPassword"), Editor(password));
        var key = new DockPanel();
        key.Add(B(L("pickFile"), ChooseIdentity, hint: L("identityHint")).M(6), Dock.Right);
        var clear = key.Add(B("", identity.Clear, "\uE711", L("clearIdentity")), Dock.Right);
        key.Add(identity);
        AddField(L("identityFile"), key);
        AutomationProperties.SetName(identity, L("identityFile"));
        identity.ToolTip = L("identityHint");
        identity.MaxLength = 32767;
        var links = stack.Add(new DockPanel { LastChildFill = false }.M(166));
        links.Add(B(L("forgetPassword"), Forget, "\uE72E"), Dock.Left);
        void AuthChanged()
        {
            bool hasKey = !string.IsNullOrWhiteSpace(identity.Text);
            clear.Visibility = hasKey ? Visibility.Visible : Visibility.Collapsed;
            links.Visibility = original == null || passwordRemoved ? Visibility.Collapsed : Visibility.Visible;
            state.Text = "";
        }
        password.PasswordChanged += (_, _) => AuthChanged();
        identity.TextChanged += (_, _) => AuthChanged();
        identity.Text = item?.IdentityFile ?? "";
        AuthChanged();
        state.TextWrapping = TextWrapping.Wrap;
        stack.Add(state.M(0, 6));
        Closed += (_, _) => { lifetime.Cancel(); password.Clear(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } else if (e.Key == Key.Enter && Keyboard.FocusedElement is not Button) { e.Handled = true; Save(); } };
        Loaded += (_, _) => host.Focus();
    }
    void ChooseIdentity()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = L("identityFile"),
            CheckFileExists = true,
            AddExtension = false,
            InitialDirectory = Directory.Exists(path) ? path : "",
            AddToRecent = false
        };
        if (dialog.ShowDialog(this) == true)
        {
            identity.Text = dialog.FileName;
            identity.CaretIndex = identity.Text.Length;
            if (SshLogin.KeyPath(identity.Text) == null) state.Text = L("missingIdentity");
        }
    }
    internal ClusterProfile? Read(bool credentialsOnly = false)
    {
        state.Text = "";
        int portNumber = 0;
        if (!string.IsNullOrWhiteSpace(port.Text) && (!int.TryParse(port.Text, NumberStyles.None, CultureInfo.InvariantCulture, out portNumber) || portNumber is < 1 or > 65535))
        { state.Text = L("badPort"); port.Focus(); return null; }
        var alias = host.Text.Trim();
        var file = credentialsOnly ? null : SshLogin.KeyPath(identity.Text);
        if (!credentialsOnly && file == null && !string.IsNullOrWhiteSpace(identity.Text))
        { state.Text = L("missingIdentity"); identity.Focus(); return null; }
        var account = user.Text.Trim();
        using var secret = password.SecurePassword;
        bool keepPair = !passwordRemoved && original is { UsePasswordWithKey: true } &&
            string.Equals(original.Host, alias, StringComparison.OrdinalIgnoreCase) &&
            original.Port == portNumber && original.User == account;
        var profile = new ClusterProfile(name.Text.Trim() == "" ? alias : name.Text.Trim(), alias, account, portNumber,
            file ?? "", file != null && (secret.Length > 0 || keepPair));
        if (!profile.Valid) { state.Text = L("badHost"); host.Focus(); return null; }
        if (!credentialsOnly && taken.Contains(profile.Name) && !profile.Name.Equals(original?.ServerName, StringComparison.OrdinalIgnoreCase))
        { state.Text = L("duplicateName"); name.Focus(); return null; }
        return profile;
    }
    async void Forget()
    {
        if (Read(true) is not { } entry) return;
        IsEnabled = false;
        try
        {
            var login = await SshLogin.Resolve(entry.Connection(), lifetime.Token);
            if (lifetime.IsCancellationRequested) return;
            if (!WindowsVault.Exists(login.Key)) { state.Text = L("noPassword"); return; }
            if (!Prompt(this, L("forgetAccount", login.User, entry.Host), L("vault"))) return;
            WindowsVault.Forget(login.Key); passwordRemoved = true; password.Clear(); state.Text = L("passwordRemoved");
        }
        catch { state.Text = L("noVault"); }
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
                if (WindowsVault.Exists(login.Key) && !Prompt(this, L("overwritePassword"), L("vault"))) return;
                WindowsVault.Save(login.Key, login.User, password.Password);
            }
            Result = entry; DialogResult = true;
        }
        catch { state.Text = L("saveLoginFailed"); }
        finally { IsEnabled = true; }
    }
}
