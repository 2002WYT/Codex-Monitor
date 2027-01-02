namespace CodexMonitor;
public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (AskPass.Handle(args)) return;
        if (args.FirstOrDefault() == "--apply-update")
        {
            Locale.Use(Options.Load().Language);
            Environment.ExitCode = Updates.Apply(args);
            return;
        }
        string test = args.Contains("--check-demo") ? "demo" : args.Contains("--check-real") ? "real" : args.Contains("--check-flow") ? "flow" : "";
        if (args.Contains("--check-stress")) test = "stress";
        if (args.Contains("--check-terminal")) test = "terminal";
        if (args.Contains("--check-save")) test = "save";
        if (args.Contains("--check-restore")) test = "restore";
        if (args.Contains("--check-ui")) test = "ui";
        if (args.Contains("--check-frames")) test = "frames";
        if (args.Contains("--check-locales")) test = "locales";
        if (args.Contains("--check-budget")) test = "budget";
        if (args.FirstOrDefault() == "--check-storage") test = "storage";
        if (args.FirstOrDefault() == "--check-remote-ui") test = "remote-ui";
        if (args.FirstOrDefault() == "--check-update") test = "update";
        using var gate = new Mutex(true, "Local\\CodexMonitorApp" + test, out var first);
        if (!first)
        {
            if (test != "") { Environment.ExitCode = 2; return; }
            var running = System.Diagnostics.Process.GetProcessesByName("CodexMonitor");
            foreach (var process in running)
            {
                using (process)
                    try
                    {
                        if (process.Id == Environment.ProcessId || process.MainWindowTitle != "Codex Monitor") continue;
                        var handle = process.MainWindowHandle;
                        if (IsIconic(handle)) ShowWindowAsync(handle, 9);
                        SetForegroundWindow(handle);
                        break;
                    }
                    catch (InvalidOperationException) { }
            }
            return;
        }
        try
        {
            if (test != "budget" || !args.Contains("--compare-hardware")) RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
            var options = test == "" ? Options.Startup() : new Options();
            if (options == null) return;
            Locale.Use(options.Language);
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            Theme();
            if (test == "stress") Verification.Prepare();
            var main = new Dashboard(test, options);
            main.ContentRendered += OnRendered;
            void OnRendered(object? sender, EventArgs e)
            {
                main.ContentRendered -= OnRendered;
                main.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => Updates.Finish(args));
            }
            app.Run(main);
        }
        catch (Exception ex)
        {
            Directory.CreateDirectory(Options.Home);
            string safe = DateTime.Now.ToString("s") + " " + ex.GetType().Name + " " + new System.Diagnostics.StackTrace(ex, false);
            File.WriteAllText(Path.Combine(Options.Home, "diagnostic.txt"), safe);
            if (test != "") { File.WriteAllText("check-error.txt", safe); Environment.ExitCode = 1; }
            else MessageBox.Show(L("fatal"), "Codex Monitor");
        }
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
}
