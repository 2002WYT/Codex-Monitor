using System.Windows.Automation;

namespace CodexMonitor;

internal sealed class HostKeyDialog : DialogWindow
{
    static readonly SemaphoreSlim dialogs = new(1, 1);

    internal HostKeyDialog(Window owner, string name, HostChallenge challenge) : base(L("verifyHost"), 580, 303)
    {
        Owner = owner;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        MinHeight = 0;
        MaxHeight = Math.Max(240, SystemParameters.WorkArea.Height - 12);
        Brand(Title);
        AutomationProperties.SetAutomationId(this, "VerifyHostWindow");

        var actions = Root.Add(H().M(22, 20, 22, 20), Dock.Bottom);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        var cancel = actions.Add(B(L("cancel"), Close).M(0, 0, 10));
        cancel.MinWidth = 82;
        cancel.IsCancel = true;
        AutomationProperties.SetAutomationId(cancel, "RejectHost");
        var accept = actions.Add(B(L("trustHost"), () => DialogResult = true, active: true));
        accept.MinWidth = 112;
        AutomationProperties.SetAutomationId(accept, "TrustHost");
        Loaded += (_, _) => cancel.Focus();

        var body = new StackPanel().M(22, 5, 22);
        Root.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        static TextBlock Wrap(TextBlock text)
        {
            text.TextWrapping = TextWrapping.Wrap;
            text.TextTrimming = TextTrimming.None;
            return text;
        }
        if (name != challenge.Endpoint)
            body.Add(Wrap(T(name, 18, Paper, true))).Margin = new(0, 0, 0, 4);
        var endpoint = body.Add(Wrap(T(challenge.Endpoint, name == challenge.Endpoint ? 18 : 15, Paper, true, true)));
        AutomationProperties.SetAutomationId(endpoint, "HostEndpoint");
        var row = new DockPanel();
        body.Add(Box(row, Design.Panel, 7, 12, BorderColor).M(0, 15, 0, 13));
        Button copy = null!;
        copy = row.Add(B("", () => Copy(challenge.Fingerprint, copy), "\uE8C8", L("copyFingerprint")).M(6), Dock.Right);
        var key = row.Add(new StackPanel());
        key.Add(T(challenge.Algorithm, 13, Muted, true).M(0, 0, 0, 5));
        var fingerprint = key.Add(Wrap(T(challenge.Fingerprint, 14, Paper, false, true)));
        AutomationProperties.SetAutomationId(fingerprint, "HostFingerprint");
        body.Add(Wrap(T(L("checkFingerprint"), 14, Muted)));
    }

    internal static async Task<bool> Confirm(string name, HostChallenge challenge, CancellationToken ct)
    {
        await dialogs.WaitAsync(ct);
        try
        {
            var app = Application.Current;
            if (app == null || app.Dispatcher.HasShutdownStarted) return false;
            return await app.Dispatcher.InvokeAsync(() =>
            {
                var owner = app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? app.MainWindow;
                if (ct.IsCancellationRequested || owner?.IsVisible != true) return false;
                var window = new HostKeyDialog(owner, name, challenge);
                using var reg = ct.Register(() => app.Dispatcher.InvokeAsync(() => { if (window.IsVisible) window.Close(); }));
                return window.ShowDialog() == true;
            }, DispatcherPriority.Normal, ct);
        }
        finally { dialogs.Release(); }
    }
}
