using System.Collections.ObjectModel;
using Microsoft.Win32;

namespace CodexMonitor;
public sealed partial class Dashboard
{
    public void OpenTerminal()
    {
        var key = selectedPane?.SelectedKey;
        if (key != null && Lookup(key) is { } selected) new Terminal(this, null, "", selected).Show();
        else OpenTerminalFor(null, "");
    }
    public void OpenTerminalFor(Source? source, string id) => new Terminal(this, source, id).Show();
    internal Job? Lookup(string key) => data.FirstOrDefault(j => j.Key == key);
}
public static class Residuals
{
    static readonly Regex pattern = new(@"(?i)(?:^|\s)(\d+)\s+(?:KSP\s+)?(?:preconditioned\s+|unpreconditioned\s+|true\s+)?residual\s+norm\s*[:=]?\s*([0-9.]+(?:[eEdD][+-]?\d+)?)", RegexOptions.CultureInvariant);
    public static (int Iter, double Norm)? Read(string line)
    {
        var m = pattern.Match(line);
        if (m.Success && int.TryParse(m.Groups[1].Value, out int i) && double.TryParse(m.Groups[2].Value.Replace('d', 'e').Replace('D', 'E'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) && value >= 0) return (i, value);
        return null;
    }
}
public sealed class Terminal : FrameWindow
{
    readonly Dashboard main;
    readonly Source? remote;
    readonly TextBox path = Field();
    readonly ListBox log = new();
    // Keep ordinary appends incremental. A burst should replace the visible buffer once,
    // instead of sending thousands of collection notifications and shifting the list per row.
    sealed class LogLines : ObservableCollection<string>
    {
        const int Limit = 5000;
        public void Push(List<string> next)
        {
            if (next.Count == 0) return;
            if (next.Count <= 32)
            {
                foreach (var line in next) { if (Count == Limit) RemoveAt(0); Add(line); }
                return;
            }
            var keep = this.Concat(next).TakeLast(Limit).ToArray();
            Items.Clear();
            foreach (var line in keep) Items.Add(line);
            OnPropertyChanged(new(nameof(Count)));
            OnPropertyChanged(new("Item[]"));
            OnCollectionChanged(new(System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
        }
    }
    readonly LogLines lines = [];
    readonly TextBlock status = T("", 13, Muted), legend = T("", 13, Mint);
    readonly Trend trend = new(Mint) { Height = 84, FillWidth = true };
    readonly StackPanel chart = new();
    readonly List<(int Iter, double Norm)> points = [];
    readonly Button play, pause;
    Button? historyMenu;
    string[] history = [];
    CancellationTokenSource? reading;
    string unfinished = "";
    bool following = true, partial, privateBlock;
    internal int LineCount => lines.Count;
    internal int Points => points.Count;
    internal void WatchFile(string file) { path.Text = file; StartFile(); path.Text = Path.GetFileName(file); }
    public Terminal(Dashboard owner, Source? source, string id, Job? job = null) : base(L("terminalLive"), 960, 690)
    {
        main = owner; remote = source; Owner = owner; WindowStartupLocation = WindowStartupLocation.CenterOwner; MinWidth = 610;
        Brand(main.DemoMode ? L("demoTerminal") : L("terminalLive"));
        pause = Right.Add(B(L("pauseTail"), Toggle, "\uE769"));
        Right.Add(B(L("jump"), () => { following = false; Toggle(); }, "\uE74B"));
        var tools = Root.Add(new DockPanel().M(17, 6, 17, 14), Dock.Top);
        play = tools.Add(B(L("startTail"), () => { if (reading != null) Stop(); else StartFile(); }, "\uE768", active: true).M(10), Dock.Right);
        tools.Add(T(job != null ? Locale.RouteLabel(job.Route.Host) : source?.Host ?? L("localFile"), 14, Blue, true).M(0, 0, 12)).MaxWidth = 190;
        if (job == null)
        {
            if (source == null) tools.Add(B(L("pickFile"), Browse, "\uE8B7").M(8), Dock.Right);
            else path.ToolTip = L("absolutePath");
            tools.Add(path);
            path.KeyDown += (_, e) => { if (e.Key == Key.Enter && reading == null) StartFile(); };
        }
        else
        {
            play.Visibility = Visibility.Collapsed;
            if (job.Route.Interactive)
            {
                historyMenu = tools.Add(B(L("visibleInput"), Inputs, "\uE81C"), Dock.Right);
                historyMenu.IsEnabled = false;
            }
            tools.Add(T(job.Command, 14, Paper, false, true));
        }
        Root.Add(status.M(18, 8, 18, 12), Dock.Bottom);
        chart.Add(legend.M(0, 5, 0, 8)); chart.Add(trend); Root.Add(chart.M(21, 0, 21, 14), Dock.Bottom);
        chart.Visibility = Visibility.Collapsed;
        Root.Add(Box(log, Design.Panel, 7, 11, BorderColor).M(16, 0, 16, 0));
        log.ItemsSource = lines;
        var factory = new FrameworkElementFactory(typeof(TextBlock));
        factory.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("."));
        factory.SetValue(TextBlock.FontFamilyProperty, owner.CodeFace);
        factory.SetValue(TextBlock.FontSizeProperty, (double)owner.Opt.TextSize);
        factory.SetValue(TextBlock.ForegroundProperty, C(Paper));
        factory.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        factory.SetValue(MarginProperty, new Thickness(2, 1, 2, 1));
        log.ItemTemplate = new DataTemplate { VisualTree = factory };
        log.PreviewMouseWheel += (_, e) => { if (e.Delta > 0 && following) Toggle(); };
        log.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => { if (following) Toggle(); }));
        Closed += (_, _) => Stop();
        Loaded += async (_, _) =>
        {
            if (job != null) { await WatchJob(job); return; }
            if (source == null || id == "") { status.Text = ""; return; }
            status.Text = L("fetchingPath");
            play.IsEnabled = false;
            using var lookup = reading = new CancellationTokenSource();
            using var link = new Remote(source);
            try { var found = await link.JobOutput(id, lookup.Token); if (!lookup.IsCancellationRequested) { path.Text = found; status.Text = ""; } }
            catch (Exception) when (lookup.IsCancellationRequested) { }
            catch { path.Text = "~/slurm-" + id + ".out"; status.Text = L("noPath"); }
            if (reading == lookup) reading = null;
            play.IsEnabled = true;
        };
    }
    void Inputs()
    {
        if (historyMenu == null || history.Length == 0) return;
        var items = history.Select((cmd, i) => ((i + 1) + ".  " + cmd, (Action)(() =>
        {
            for (int p = lines.Count - 1; p >= 0; p--) if (lines[p].Contains(cmd, StringComparison.Ordinal))
                {
                    if (following) Toggle();
                    log.SelectedIndex = p; log.ScrollIntoView(lines[p]); break;
                }
        }))).Reverse().Take(40).ToArray();
        Choices(historyMenu, items);
    }
    void Browse()
    {
        var dialog = new OpenFileDialog { Filter = L("logFile") + "|*.log;*.out;*.err;*.txt;*.stdout;*.stderr" };
        if (dialog.ShowDialog(this) == true) { Stop(); path.Text = dialog.FileName; StartFile(); }
    }
    void Toggle()
    {
        following = !following; pause.Content = following ? L("pauseTail") : L("resumeFollow"); Active(pause, !following);
        Follow();
    }
    void Follow() { if (following && lines.Count > 0) Dispatcher.InvokeAsync(() => Find<ScrollViewer>(log)?.ScrollToBottom(), DispatcherPriority.Loaded); }
    void Reset() { lines.Clear(); points.Clear(); unfinished = ""; partial = false; privateBlock = false; chart.Visibility = Visibility.Collapsed; }
    void Append(string text)
    {
        if (text.Length == 0) return;
        if (partial && lines.Count > 0) lines.RemoveAt(lines.Count - 1);
        text = unfinished + text;
        var pending = new List<string>();
        var chunks = text.Split('\n');
        for (int i = 0; i < chunks.Length - 1; i++)
        {
            if (chunks[i].Contains("-----BEGIN ") && chunks[i].Contains("PRIVATE KEY-----")) { privateBlock = true; pending.Add(L("hiddenKey")); }
            if (privateBlock)
            {
                if (chunks[i].Contains("-----END ") && chunks[i].Contains("PRIVATE KEY-----")) privateBlock = false;
                continue;
            }
            var cleaned = Privacy.Clean(chunks[i].TrimEnd('\r'));
            pending.Add(Locale.DisplayLog(cleaned));
            if (Residuals.Read(cleaned) is { } p)
            {
                if (points.Count > 0 && p.Iter <= points[^1].Iter) points.Clear();
                points.Add(p); if (points.Count > 1500) points.RemoveRange(0, 500);
            }
        }
        unfinished = chunks[^1]; partial = unfinished.Length > 0;
        if (partial)
        {
            if (unfinished.Length > 131072) unfinished = unfinished[^131072..];
            pending.Add(privateBlock ? "" : Locale.DisplayLog(Privacy.Clean(unfinished.TrimEnd('\r'))));
        }
        lines.Push(pending);
        if (points.Count < 2) chart.Visibility = Visibility.Collapsed;
        if (points.Count > 1)
        {
            chart.Visibility = Visibility.Visible;
            var last = points[^1]; var values = points.TakeLast(60).Select(x => Math.Log10(Math.Max(x.Norm, 1e-300))).ToArray();
            var lo = values.Min(); var hi = values.Max();
            legend.Text = L("petsc", last.Iter, last.Norm, lo, hi);
            trend.Plot(values.Select(v => (double?)(hi == lo ? 50 : (v - lo) / (hi - lo) * 100)));
        }
        Follow();
    }
    async Task WatchJob(Job job)
    {
        using var cts = reading = new CancellationTokenSource();
        string seen = ""; long revision = -1; bool unconfirmed = false;
        try
        {
            while (!cts.IsCancellationRequested)
            {
                var next = (main.Lookup(job.Key) ?? job).AsOf(DateTimeOffset.UtcNow);
                if (next.Revision != revision || next.Unconfirmed != unconfirmed)
                {
                    var result = await main.Engine.Load(next);
                    if (cts.IsCancellationRequested) return;
                    if (historyMenu != null)
                    {
                        history = string.Concat(result.Parts.Where(x => x.Stream == "stdin").Select(x => x.Text)).Split('\n', StringSplitOptions.RemoveEmptyEntries)
                            .Where(s => !s.Contains("敏感输入已隐藏")).Select(s => Privacy.Clean(s)).ToArray();
                        historyMenu.IsEnabled = history.Length > 0;
                    }
                    var text = result.Parts.Any(p => p.Stream == "stdin") ? string.Concat(result.Parts.Select(p => p.Stream == "stdin" ? "\n❯ " + p.Text : p.Text)) : result.Text;
                    if (!text.StartsWith(seen, StringComparison.Ordinal)) { Reset(); seen = ""; }
                    Append(text[seen.Length..]); seen = text; revision = next.Revision; unconfirmed = next.Unconfirmed;
                    status.Text = Locale.Join(next.Title, result.Incomplete || text.Length == 0 && !next.Done ? "    " : "", result.Incomplete ? L("partial") : text.Length == 0 && !next.Done ? L("waitingWrite") : "");
                }
                if (next.Done && !next.Unconfirmed) break;
                await Task.Delay(300, cts.Token);
            }
        }
        catch (OperationCanceledException) { }
        catch { status.Text = L("unreadableOutput"); }
        finally { if (reading == cts) reading = null; }
    }
    internal Source? LiveSource => reading == null ? null : remote;
    internal void DisconnectServer(string name)
    {
        if (remote == null || !name.Equals(remote.ServerName, StringComparison.OrdinalIgnoreCase)) return;
        Stop(); status.Text = L("sshDisconnected");
    }
    void Stop()
    {
        reading?.Cancel(); reading = null; path.IsEnabled = true; play.Content = L("startTail"); status.Text = L("tailStopped");
    }
    async void StartFile()
    {
        string file = path.Text.Trim();
        if (file == "" || !Regex.IsMatch(file, @"(?i)\.(?:out|log|err|txt|stdout|stderr)$")) { status.Text = L("invalidFile"); return; }
        Reset(); using var cts = reading = new CancellationTokenSource(); var ct = cts.Token;
        play.Content = L("stopTail"); path.IsEnabled = false;
        string mark = ""; long offset = 0; byte[] guard = []; var decoder = Encoding.UTF8.GetDecoder();
        using var link = remote == null ? null : new Remote(remote);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    // Re-read the boundary on local and SSH files. A solver may truncate and
                    // refill the same inode past our cursor in between two reads.
                    long position = offset - guard.Length;
                    long size, start;
                    string identity;
                    byte[] data;
                    if (link != null)
                    {
                        var packet = await link.Tail(file, mark, position, ct);
                        int end = Array.IndexOf(packet, (byte)10);
                        var fields = Encoding.ASCII.GetString(packet, 0, end).Split(' ');
                        identity = fields[0]; start = long.Parse(fields[1]); size = long.Parse(fields[2]); data = packet[(end + 1)..];
                    }
                    else
                    {
                        var read = await Task.Run(async () =>
                        {
                            using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536, true);
                            string key = File.GetCreationTimeUtc(file).Ticks.ToString();
                            long pos = mark == key && f.Length >= position ? position : Math.Max(0, f.Length - 131072);
                            f.Position = pos; var b = new byte[(int)Math.Min(131072, Math.Max(0, f.Length - pos))];
                            int n = await f.ReadAtLeastAsync(b, b.Length, false, ct);
                            return (key, pos, f.Length, n == b.Length ? b : b[..n]);
                        }, ct);
                        (identity, start, size, data) = read;
                    }
                    if (ct.IsCancellationRequested) return;
                    int skip = 0;
                    if (mark != identity || position != start) { decoder.Reset(); Reset(); }
                    else if (!data.AsSpan().StartsWith(guard))
                    {
                        // Retry as a new file, respecting the initial tail limit.
                        mark = ""; offset = 0; guard = [];
                        continue;
                    }
                    else skip = guard.Length;
                    mark = identity; offset = start + data.Length;
                    if (data.Length > skip) guard = data[^Math.Min(128, data.Length)..];
                    if (skip > 0) data = data.Length == skip ? [] : data[skip..];
                    if (data.Length > 0)
                    {
                        char[] output = new char[Encoding.UTF8.GetMaxCharCount(data.Length)];
                        var count = decoder.GetChars(data, 0, data.Length, output, 0, false);
                        Append(new string(output, 0, count));
                    }
                    status.Text = L("following", lines.Count, DateTime.Now);
                    await Task.Delay(offset < size ? 20 : remote == null ? 250 : 1000, ct);
                }
                catch (Exception error) when (error is DirectoryNotFoundException or FileNotFoundException)
                {
                    if (reading == cts) status.Text = L("waitingCreation");
                    await Task.Delay(remote == null ? 1500 : 5000, ct);
                }
                catch (IOException error) when (error is not SshAuthException and not SshKeyException)
                {
                    if (reading == cts) status.Text = L("readInterrupted");
                    await Task.Delay(10000, ct);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (reading == cts) { Stop(); status.Text = ex is FileNotFoundException ? L("noOutputFile") : Collector.Error(ex); } }
        finally { if (reading == cts) Stop(); }
    }
}
