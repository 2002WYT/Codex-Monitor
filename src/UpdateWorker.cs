using System.Diagnostics;
using System.Security.Cryptography;

namespace CodexMonitor;
internal static partial class Updates
{
    // No destination path or executable is taken from the command line.
    internal static int Apply(string[] args)
    {
        string? destination = null;
        bool stopped = false;
        try
        {
            if (args.Length != 4 || !int.TryParse(args[1], out int id) || !Guid.TryParseExact(args[3], "N", out _) ||
                !string.Equals(Environment.ProcessPath, Helper, StringComparison.OrdinalIgnoreCase)) return 2;
            using var parent = Process.GetProcessById(id);
            destination = parent.MainModule?.FileName ?? throw new IOException();
            if (id == Environment.ProcessId || destination.Equals(Helper, StringComparison.OrdinalIgnoreCase)) return 2;
            CheckFile(destination, HashFile(Helper));
            var plan = UpdatePlan.Create(args[2], destination);
            var hashes = Verify(plan, File.ReadAllBytes(Path.Combine(Folder, Sums)), File.ReadAllBytes(Path.Combine(Folder, Sums + ".sig")));
            using var package = File.OpenRead(Package(plan));
            if (Hash(package) != hashes.Package) throw new CryptographicException();
            var next = destination + ".update-" + args[3];
            try
            {
                if (!plan.Installed)
                {
                    using var file = new FileStream(next, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                    Unpack(package, file, hashes.Program);
                }
                using var ready = EventWaitHandle.OpenExisting(@"Local\CodexMonitorUpdate-" + args[3]);
                ready.Set();
                if (!parent.WaitForExit(40000)) return 3;
                stopped = true;
                if (plan.Installed)
                {
                    var setup = new ProcessStartInfo(Package(plan)) { WorkingDirectory = Folder, UseShellExecute = false };
                    foreach (var option in new[] { "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/SP-", "/DIR=" + Path.GetDirectoryName(destination) }) setup.ArgumentList.Add(option);
                    using var child = Process.Start(setup) ?? throw new IOException();
                    child.WaitForExit();
                    if (child.ExitCode != 0) throw new IOException();
                }
                else
                {
                    CheckFile(next, hashes.Program);
                    File.Move(next, destination, true);
                }
                CheckFile(destination, hashes.Program);
                if (!Restart(destination, true)) throw new IOException();
                return 0;
            }
            finally { if (!plan.Installed && File.Exists(next)) File.Delete(next); }
        }
        catch
        {
            if (stopped && destination != null)
            {
                try
                {
                    // The worker is an exact copy of the original single-file application.
                    if (!File.Exists(destination) || HashFile(destination) != HashFile(Helper))
                    {
                        var restore = destination + ".restore-" + Guid.NewGuid().ToString("N");
                        File.Copy(Helper, restore);
                        CheckFile(restore, HashFile(Helper));
                        File.Move(restore, destination, true);
                    }
                    Restart(destination, false);
                }
                catch { MessageBox.Show(L("recovery"), "Codex Monitor"); }
            }
            return 1;
        }
    }
    static bool Restart(string executable, bool updated)
    {
        var start = new ProcessStartInfo(executable) { WorkingDirectory = Path.GetDirectoryName(executable)!, UseShellExecute = false };
        start.ArgumentList.Add(updated ? "--updated" : "--update-rollback");
        start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        using var app = Process.Start(start) ?? throw new IOException();
        if (!updated) return true;
        for (int i = 0; i < 150; i++)
        {
            if (app.WaitForExit(100)) return false;
            app.Refresh();
            if (app.MainWindowHandle != IntPtr.Zero) return true;
        }
        // Never replace an executable that is still running on a slower machine.
        return !app.HasExited;
    }
    internal static async void Finish(string[] args)
    {
        if (args.Length != 2 || args[0] is not ("--updated" or "--update-rollback") || !int.TryParse(args[1], out var id)) return;
        try
        {
            using var worker = Process.GetProcessById(id);
            if (!string.Equals(worker.MainModule?.FileName, Helper, StringComparison.OrdinalIgnoreCase)) return;
            await worker.WaitForExitAsync();
            if (File.Exists(Helper)) File.Delete(Helper);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { }
        if (args[0] == "--update-rollback") MessageBox.Show(L("rollback"), "Codex Monitor");
    }
}

public sealed partial class Preferences
{
    async void InstallUpdate(string tag)
    {
        if (!IsEnabled || checkingUpdate) return;
        var dialog = new DialogWindow(L("update"), 472, 228) { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize };
        dialog.Brand(L("updateTo", tag));
        var body = dialog.Root.Add(new StackPanel().M(22, 10, 22));
        var status = body.Add(T(L("verifying"), 15));
        var track = body.Add(Box(null, Raised, 4).M(0, 16)); track.Height = 6;
        var bar = Box(null, Mint, 4); bar.HorizontalAlignment = HorizontalAlignment.Left; bar.Width = 0; track.Child = bar;
        var cancel = body.Add(B(L("cancelUpdate"), dialog.Close).M(0, 17));
        cancel.HorizontalAlignment = HorizontalAlignment.Right;
        using var token = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        token.CancelAfter(TimeSpan.FromMinutes(8));
        bool complete = false, applying = false;
        dialog.Closing += (_, e) => { if (applying && !complete) { e.Cancel = true; return; } if (!complete) token.Cancel(); };
        var progress = new Progress<int>(p =>
        {
            if (!dialog.IsVisible) return;
            bar.Width = track.ActualWidth * p / 100d;
            if (p == 100) { applying = true; cancel.IsEnabled = false; status.Text = L("restarting"); }
            else status.Text = p == 0 ? L("downloading") : L("progress", p);
        });
        dialog.Loaded += async (_, _) =>
        {
            try
            {
                await Task.Run(() => Updates.Prepare(tag, progress, token.Token));
                complete = true;
                dialog.DialogResult = true;
            }
            catch (Exception e)
            {
                if (!dialog.IsVisible) return;
                applying = false; cancel.IsEnabled = true; cancel.Content = L("close");
                status.Text = e switch
                {
                    CryptographicException or InvalidDataException => L("badSignature"),
                    UnauthorizedAccessException => L("readOnly"),
                    OperationCanceledException => L("downloadTimeout"),
                    System.Net.Http.HttpRequestException => L("noDownload"),
                    _ => L("updateFailed")
                };
            }
        };
        if (dialog.ShowDialog() == true)
        {
            Close(); await main.Dispatcher.InvokeAsync(main.Close);
        }
    }
}
