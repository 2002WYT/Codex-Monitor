using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Automation;
using CodexMonitor;
using static CodexMonitor.Translations;

internal static class EditorChecks
{
    static void Assert(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException(label);
        Console.WriteLine("PASS " + label);
    }
    static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        for (int n = 0; n < VisualTreeHelper.GetChildrenCount(root); n++)
            foreach (var child in FindAll<T>(VisualTreeHelper.GetChild(root, n))) yield return child;
    }
    static async Task Wait(Func<bool> done)
    {
        var timer = Stopwatch.StartNew();
        while (!done() && timer.ElapsedMilliseconds < 3200) await Task.Delay(15);
    }
    public static int Run()
    {
        var app = new Application();
        Design.Theme();
        int result = 0;
        var owner = new FrameWindow("Editor checks", 720, 600) { ShowInTaskbar = false };
        owner.Loaded += async (_, _) =>
        {
            try { await Check(owner); }
            catch (Exception ex) { Console.WriteLine("FAIL " + ex.Message + " " + new StackTrace(ex, false)); result = 1; }
            finally { owner.Close(); }
        };
        app.Run(owner);
        return result;
    }
    static async Task Check(Window owner)
    {
        // Exercise the real WPF commands and controls with a private test buffer.
        // No authorization data is saved. No system clipboard data is read or replaced.
        uint generation = 0;
        string stored = "original";
        int writes = 0, reads = 0;
        bool lockWrite = false, lockRead = false, fail = false;
        var transfer = new ClipboardWriter((_, block) =>
        {
            writes++;
            if (lockWrite) return CopyResult.Locked;
            if (fail) return CopyResult.Failed;
            stored = block.TestUnicode();
            generation++;
            return CopyResult.Copied;
        }, () => generation, _ =>
        {
            reads++;
            return lockRead ? (CopyResult.Locked, "") : (CopyResult.Copied, stored);
        });
        var dialog = new ServerEditor(owner, new ClusterProfile("alias", "example.invalid").Connection(), [], true) { Transfers = transfer };
        dialog.Show(); await Task.Delay(180);
        TextBox Field(string key) => FindAll<TextBox>(dialog).Single(t => AutomationProperties.GetName(t) == L(key));
        var name = Field("displayName"); var host = Field("sshHost"); var file = Field("identityFile");
        var password = FindAll<PasswordBox>(dialog).Single();
        HoverHint.Close();
        Design.CopyFrom(host, () => Task.FromResult("example command"));
        Assert(stored == "example command" && !HoverHint.Showing, "command copy has no success message");
        host.Text = "aa-ssh.example-bb"; host.Select(3, 11); host.Focus();
        ApplicationCommands.Cut.Execute(null, host);
        Assert(stored == "ssh.example" && host.Text == "aa--bb" && host.CaretIndex == 3, "routed cut removes only the selected hostname");
        ApplicationCommands.Undo.Execute(null, host);
        Assert(host.Text == "aa-ssh.example-bb", "cut is one undo operation");
        host.Select(3, 11);
        ApplicationCommands.Copy.Execute(null, host);
        Assert(stored == "ssh.example" && host.Text == "aa-ssh.example-bb", "copy leaves selection and source intact");
        name.Text = "old"; name.SelectAll(); name.Focus();
        ApplicationCommands.Paste.Execute(null, name);
        Assert(name.Text == stored && name.CaretIndex == stored.Length, "paste replaces selected text");
        Assert(!HoverHint.Showing, "successful editing is silent");
        name.Undo(); Assert(name.Text == "old", "paste is undoable");
        file.Text = @"C:\测试 用户\.ssh\token=example-✈"; file.SelectAll(); file.Focus();
        string sample = file.Text;
        file.ContextMenu!.PlacementTarget = file;
        file.ContextMenu.IsOpen = true;
        await Task.Delay(80);
        var menu = file.ContextMenu.Items.OfType<MenuItem>().Single(i => i.Command == ApplicationCommands.Cut);
        Assert(menu.IsEnabled && menu.CommandTarget == file, "cut menu targets the key path");
        ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.MenuItemAutomationPeer(menu).GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)!).Invoke();
        await Wait(() => file.Text == "");
        file.ContextMenu.IsOpen = false;
        Assert(file.Text == "" && stored == sample, "context menu preserves exact Unicode path");
        host.Text = "preserve"; host.SelectAll(); host.Focus(); fail = true;
        ApplicationCommands.Cut.Execute(null, host);
        Assert(host.Text == "preserve" && host.SelectionLength == 8 && stored == sample, "failed cut does not delete a selection");
        fail = false; lockWrite = true;
        var clock = Stopwatch.StartNew();
        ApplicationCommands.Cut.Execute(null, host);
        Assert(clock.ElapsedMilliseconds < 150 && host.Text == "preserve", "clipboard lock does not block the UI or erase text");
        name.Text = "target"; name.SelectAll(); name.Focus();
        ApplicationCommands.Paste.Execute(null, name);
        await Task.Delay(180);
        Assert(name.Text == "target", "paste during a pending cut does not use stale data");
        lockWrite = false;
        await Wait(() => name.Text == "preserve");
        Assert(host.Text == "" && name.Text == "preserve", "cut and paste recover together after a lock");
        Assert(!HoverHint.Showing, "successful retry clears stale feedback");
        lockWrite = true; host.Text = "do not erase"; host.SelectAll(); host.Focus();
        ApplicationCommands.Cut.Execute(null, host);
        host.Text = "edited"; lockWrite = false; await Task.Delay(80);
        Assert(host.Text == "edited" && stored == "preserve", "edits supersede a delayed cut");
        lockWrite = true; host.SelectAll();
        ApplicationCommands.Cut.Execute(null, host);
        host.Select(1, 3); lockWrite = false; await Task.Delay(90);
        Assert(host.Text == "edited" && stored == "preserve", "moved selection cancels pending cut");
        lockWrite = true; host.SelectAll();
        ApplicationCommands.Cut.Execute(null, host);
        generation++; stored = "newer"; lockWrite = false; await Task.Delay(90);
        Assert(host.Text == "edited" && stored == "newer", "external copy supersedes an in-flight cut");
        lockRead = true; host.SelectAll();
        ApplicationCommands.Paste.Execute(null, host);
        await Task.Delay(80);
        lockRead = false;
        await Wait(() => host.Text == "newer");
        Assert(host.Text == "newer", "paste retries on a locked clipboard");
        lockRead = true; host.SelectAll();
        ApplicationCommands.Paste.Execute(null, host);
        host.Text = "typing"; lockRead = false; await Task.Delay(80);
        Assert(host.Text == "typing", "a delayed paste never overwrites new typing");
        stored = "123456789";
        var port = Field("port"); port.Focus();
        ApplicationCommands.Paste.Execute(null, port);
        Assert(port.Text == "12345", "paste respects the field length limit");
        stored = "example";
        password.Focus(); await Task.Delay(90);
        ApplicationCommands.Paste.Execute(null, password);
        await Task.Delay(100);
        using (var secret = password.SecurePassword) Assert(secret.Length == 7, "password field accepts paste");
        password.SelectAll();
        int before = writes;
        Assert(!ApplicationCommands.Cut.CanExecute(null, password) && !ApplicationCommands.Copy.CanExecute(null, password) && before == writes, "password field never exports a secret");
        host.Focus();
        password.ContextMenu!.PlacementTarget = password;
        password.ContextMenu.IsOpen = true;
        await Task.Delay(90);
        var paste = password.ContextMenu.Items.OfType<MenuItem>().Single(i => i.Command == ApplicationCommands.Paste);
        stored = "fixture";
        password.Clear();
        ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.MenuItemAutomationPeer(paste).GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)!).Invoke();
        await Task.Delay(130);
        password.ContextMenu.IsOpen = false;
        using (var secret = password.SecurePassword) Assert(secret.Length == 7, "right-click paste targets password even when another field had focus");
        password.Clear(); stored = "example";
        lockWrite = true; host.Focus(); host.SelectAll();
        ApplicationCommands.Cut.Execute(null, host);
        dialog.Close(); lockWrite = false; await Task.Delay(100);
        Assert(stored == "example" && host.Text == "typing", "closing the editor cancels a pending cut");
        await CheckWindowsLock(owner);
        Console.WriteLine($"PASS editor transfer routing: {writes} write attempts, {reads} read attempts");
    }

    static async Task CheckWindowsLock(Window owner)
    {
        // Open the real clipboard exclusively on a different HWND. Our editor
        // exercises the Win32 retry path, but only the test buffer receives data.
        using var other = new HwndSource(new HwndSourceParameters("Editor lock")
        {
            ParentWindow = (IntPtr)(-3),
            WindowStyle = 0,
            Width = 1,
            Height = 1
        });
        var hwnd = other.Handle;
        string saved = "old";
        int attempts = 0;
        var store = new ClipboardWriter((h, block) =>
        {
            attempts++;
            return ClipboardWriter.WithClipboard(h, () => { saved = block.TestUnicode(); return CopyResult.Copied; });
        }, () => 0);
        var edit = new ServerEditor(owner, new ClusterProfile("example", "example.invalid").Connection(), [], true) { Transfers = store };
        edit.Show(); await Task.Delay(85);
        var field = FindAll<TextBox>(edit).First();
        field.Text = "before-test-text"; field.Focus(); field.Select(2, 5);
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var blocker = Task.Run(() => ClipboardWriter.WithClipboard(hwnd, () =>
        {
            held.Set(); release.Wait(2500); return CopyResult.Copied;
        }));
        try
        {
            if (!held.Wait(800))
            {
                Console.WriteLine("Skipped OS lock test: clipboard already in use.");
                return;
            }
            var sw = Stopwatch.StartNew();
            ApplicationCommands.Cut.Execute(null, field);
            var elapsed = sw.ElapsedMilliseconds;
            Assert(elapsed < 150 && field.Text == "before-test-text" && saved == "old", "real lock returns control immediately with text intact");
            await Task.Delay(135);
            release.Set();
            await blocker;
            await Wait(() => saved != "old");
            Console.WriteLine($"Windows lock: {elapsed} ms to return, {sw.ElapsedMilliseconds} ms to recover, {attempts} attempts");
            Assert(attempts >= 2 && field.Text == "betest-text" && saved == "fore-", "real lock recovery cuts just once from server settings");
        }
        finally { release.Set(); await blocker; edit.Close(); }
    }
}
