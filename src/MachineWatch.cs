namespace CodexMonitor;
public sealed class MachineWatch : IDisposable
{
    readonly Source? remote;
    readonly CancellationTokenSource stop = new();
    readonly SemaphoreSlim wake = new(0, 1);
    readonly bool demo;
    public string Name { get; }
    internal string Scope { get; }
    internal Source? Source => remote;
    public bool Local => remote == null;
    public readonly List<MachineSample> History = [];
    public MachineSample? Last => History.LastOrDefault();
    public event Action<MachineWatch>? Changed;
    string message = L("sampling");
    public string Message { get => Locale.Resolve(message); private set => message = value; }
    public int Period;
    public bool SampleLogin { get; set; }
    public bool SampleNodes { get; set; }
    internal bool SampleStorage { get; set; }
    internal StorageSnapshot? Storage { get; private set; }
    internal bool ReadingStorage { get; private set; }
    internal bool StorageFailed { get; private set; }
    readonly StorageSchedule storageSchedule = new();
    public ComputeSnapshot? Inventory { get; private set; }
    public bool IsStopped => stop.IsCancellationRequested;
    Task? loop;
    internal Func<IMachineProbe>? ProbeFactory;
    internal int? WorkerId;
    public string SelectedJob = "";
    internal string Receipt = "";
    public bool Disconnected;
    internal bool ConnectionCancelled { get; private set; }
    public MachineWatch(Source? source, bool simulated = false)
    {
        Scope = Entry.Hash(Encoding.UTF8.GetBytes(string.Join("\u001f", source?.Host, source?.Port, source?.User, source?.ServerName)));
        remote = source; Name = source?.ServerName ?? "Windows"; demo = simulated; Period = Local ? 2 : 30;
    }
    public void Begin()
    {
        if (loop != null || IsStopped) return;
        if (demo) { for (int i = 0; i < 40; i++) History.Add(Example(i)); Inventory = ExampleNodes(); Storage = StorageProbe.Example(); Message = L("example"); Changed?.Invoke(this); return; }
        loop = Loop();
    }
    bool manual, storageRequested;
    internal void RefreshStorage() { storageRequested = true; Refresh(); }
    public void Refresh(bool force = false)
    {
        if (stop.IsCancellationRequested || demo) return;
        manual |= force;
        if (wake.CurrentCount == 0) wake.Release();
    }
    async Task Loop()
    {
        var ct = stop.Token;
        IMachineProbe? probe = null;
        int retries = 0;
        long? nodeRead = null;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                int wait = SampleLogin ? 5 : Period;
                bool refreshStorage = storageRequested; storageRequested = false;
                try
                {
                    probe ??= ProbeFactory?.Invoke() ?? (Local ? new WindowsProbe() : new LinuxProbe(remote!));
                    if (probe is LinuxProbe remoteProbe) { remoteProbe.Inspect = SelectedJob; remoteProbe.Receipt = Receipt; remoteProbe.Resources = SampleLogin; remoteProbe.ForceRefresh = manual; }
                    bool refreshInventory = manual;
                    manual = false;
                    var sample = await Task.Run(() => probe.Sample(ct), ct);
                    WorkerId = (probe as LinuxProbe)?.WorkerId;
                    if (ct.IsCancellationRequested) break;
                    if (SampleNodes && probe is IComputeProbe cluster && (nodeRead == null || Environment.TickCount64 - nodeRead >= (refreshInventory ? 10000 : 60000)))
                    {
                        nodeRead = Environment.TickCount64;
                        var next = await Task.Run(() => cluster.Nodes(ct), ct);
                        if (ct.IsCancellationRequested) break;
                        Inventory = next.Status != "已更新" && next.Nodes.Length == 0 && Inventory != null ? Inventory with { Status = next.Status } : next;
                    }
                    if (History.Count > 0) History[^1] = History[^1] with { Queue = [] };
                    History.Add(sample);
                    if (History.Count > 60) History.RemoveAt(0);
                    Disconnected = false; Message = sample.At.LocalDateTime.ToString("HH:mm:ss"); retries = 0;
                    if ((Local || SampleLogin) && sample.Cpu == null && sample.Total > 0 && History.Count(h => h.Total > 0) < 2) wait = 1;
                }
                catch (Exception e) when (!ct.IsCancellationRequested)
                {
                    if (probe != null) { await Task.Run(probe.Dispose); probe = null; }
                    if (ct.IsCancellationRequested) break;
                    Disconnected = true; Message = Collector.Error(e);
                    ConnectionCancelled = e is SshKeyException { Reason: KeyFailure.Cancelled };
                    nodeRead = null;
                    wait = e is SshAuthException or SshKeyException or NotSupportedException ? -1 : Math.Min(120, 5 << Math.Min(retries++, 5));
                }
                bool storageDue = !Disconnected && SampleStorage && probe is LinuxProbe &&
                    storageSchedule.Due(refreshStorage, Environment.TickCount64);
                ReadingStorage = storageDue;
                Changed?.Invoke(this);
                if (storageDue && probe is LinuxProbe login)
                {
                    try
                    {
                        var data = await Task.Run(() => login.Storage(ct), ct);
                        if (ct.IsCancellationRequested) break;
                        Storage = data;
                        StorageFailed = false;
                    }
                    catch (Exception) when (!ct.IsCancellationRequested)
                    {
                        // A quota timeout must not replace a valid queue snapshot or reconnect the server.
                        StorageFailed = true;
                    }
                    finally { ReadingStorage = false; }
                    if (ct.IsCancellationRequested) break;
                    Changed?.Invoke(this);
                }
                if (wait < 0) await wake.WaitAsync(ct); else await wake.WaitAsync(TimeSpan.FromSeconds(wait), ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception) when (ct.IsCancellationRequested) { }
        finally { if (probe != null) await Task.Run(probe.Dispose).ConfigureAwait(false); }
    }
    public Task StopAsync()
    {
        Changed = null;
        if (!IsStopped) stop.Cancel();
        return loop ?? Task.CompletedTask;
    }
    public void Dispose() { _ = StopAsync(); }
    internal static ComputeSnapshot ExampleNodes() => ComputeSnapshot.Parse(string.Join('\n', Enumerable.Range(1, 32).Select(i =>
    {
        var state = i == 5 ? "drain" : i % 3 == 0 ? "idle" : i % 4 == 0 ? "mixed" : "allocated";
        var cpu = state == "idle" ? 0 : state == "mixed" ? 16 : 32;
        string load = (cpu == 0 ? .14 : cpu - .7).ToString("0.00", CultureInfo.InvariantCulture);
        return $"node{i:00}|{(i <= 22 ? "cpu" : "gpu")}|{state}|{cpu}/{32 - cpu}/0/32|{load}|131072|{(cpu == 0 ? 122880 : 54321)}|{(i <= 22 ? "(null)" : "gpu:a100:4")}";
    })), DateTimeOffset.Now);
    internal static MachineSample Example(int n)
    {
        double cpu = 42 + 13 * Math.Sin(.42 * n) + 5 * Math.Cos(n * 1.7);
        long gb = 1L << 30;
        var gpu = new DeviceSample("NVIDIA A100", 68 + 18 * Math.Cos(.33 * n), 21 * gb, 40 * gb, 57);
        var queue = ResourceText.Jobs("4216|petsc-ksp|RUNNING|16:42|02:00:00|2|64|cpu|node[01-02]|node[01-02]|08:12|08:16|10:16|1:43:18|64G\n4225|cuda-test|PENDING|0:00|01:00:00|1|8|gpu|(Priority)||08:28|Unknown|Unknown|1:00:00|16G",
           "4216|petsc-ksp|RUNNING|16:42|02:00:00|2|64|cpu|node[01-02]|cpu=64,mem=128G|08:12|08:16|Unknown|0:0|17:24:00|64G\n4195|matrix-check|COMPLETED|04:29|01:00:00|1|8|cpu|node04|cpu=8,mem=8G|07:08|07:10|07:14|0:0|00:28:53|8G\n4193|stencil|FAILED|00:42|01:00:00|1|16|gpu|node08|cpu=16,gres/gpu=1|06:50|06:52|06:53|1:0|00:04:21|32G",
           "4216.0|64|00:15:51|185M|232M|cpu=951,mem=185M\n4216.batch|1|00:00:01|12M|15M|cpu=1,mem=12M");
        return new(DateTimeOffset.Now.AddSeconds((n - 39) * 2), 64, cpu, (long)((74 + 5 * Math.Sin(n * .14)) * gb), 128 * gb, [gpu], queue, "已更新", DateTimeOffset.Now, "已更新", "已更新");
    }
}

public class Trend : FrameworkElement
{
    public bool FillWidth { get; set; }
    double?[] values = [];
    readonly string hue;
    public Trend(string color) { hue = color; Height = 44; }
    public void Plot(IEnumerable<double?> data) { values = data.TakeLast(60).ToArray(); InvalidateVisual(); }
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = Math.Max(2, ActualHeight - 3);
        var stroke = new Pen(C(hue), 1.8) { LineJoin = PenLineJoin.Round };
        for (int i = 0; i < 3; i++) dc.DrawLine(new Pen(C("#282F35"), 1), new(0, 1 + h * i / 2), new(w, 1 + h * i / 2));
        if (w <= 4) return;
        var points = new List<Point>();
        void Flush()
        {
            if (points.Count == 0) return;
            var area = new StreamGeometry();
            using (var ctx = area.Open())
            {
                ctx.BeginFigure(new Point(points[0].X, h + 1), true, true);
                ctx.PolyLineTo(points, false, false);
                ctx.LineTo(new Point(points[^1].X, h + 1), false, false);
            }
            var col = C(hue).Color;
            dc.DrawGeometry(new LinearGradientBrush(Color.FromArgb(60, col.R, col.G, col.B), Color.FromArgb(2, col.R, col.G, col.B), 90), null, area);
            for (int i = 1; i < points.Count; i++) dc.DrawLine(stroke, points[i - 1], points[i]);
            dc.DrawEllipse(C(hue), null, points[^1], 2.4, 2.4); points.Clear();
        }
        for (int i = 0; i < values.Length; i++)
        {
            if (values[i] is not double x) { Flush(); continue; }
            double fraction = FillWidth ? (double)i / Math.Max(1, values.Length - 1) : (60 - values.Length + i) / 59d;
            points.Add(new(2 + (w - 4) * fraction, 1 + h * (1 - Math.Clamp(x, 0, 100) / 100)));
        }
        Flush();
    }
}
public sealed class MetricTile : Border
{
    readonly TextBlock label, value, caption;
    readonly Trend trend;
    public MetricTile(string title, string color)
    {
        Background = C(Design.Panel); CornerRadius = new(7); BorderBrush = C(BorderColor); BorderThickness = new(1); Padding = new(14, 11, 14, 10);
        var stack = new StackPanel(); Child = stack;
        label = stack.Add(T(title, 14, Muted, true));
        value = stack.Add(T("—", 25, Paper, true).M(0, 3));
        caption = stack.Add(T("", 13, Muted)); caption.MinHeight = 19;
        trend = stack.Add(new Trend(color).M(0, 10, 0, 2));
    }
    public void Show(string content, string sub, IEnumerable<double?> series)
    {
        value.Text = content; caption.Text = sub; caption.ToolTip = sub; trend.Plot(series);
    }
}
