using System.Diagnostics;
using System.Runtime.InteropServices;
using CodexMonitor;

internal static class Footprint
{
    [StructLayout(LayoutKind.Sequential)]
    struct Io { public ulong ReadCount, WriteCount, Other, BytesIn, BytesOut, Misc; }
    [DllImport("kernel32.dll")]
    static extern bool GetProcessIoCounters(IntPtr p, out Io io);
    public static int Run(int id, int seconds)
    {
        using var p = Process.GetProcessById(id);
        if (p.ProcessName != "CodexMonitor" || seconds is < 2 or > 3600) return 2;
        using var metrics = new NativeCounters(measuring: true);
        string prefix = "pid_" + id + "_";
        double? Gpu(string key, bool memory)
        {
            var dict = metrics.Values(key).Where(x => x.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Select(x => x.Value).ToArray();
            return dict.Length == 0 ? null : memory ? dict.Sum() / 1048576 : dict.Max();
        }
        metrics.Sample();
        double M(long bytes) => bytes / 1048576d;
        p.Refresh();
        double ws1 = M(p.WorkingSet64), private1 = M(p.PrivateMemorySize64);
        double peak = ws1;
        var begin = p.TotalProcessorTime;
        var last = begin;
        GetProcessIoCounters(p.Handle, out var before);
        var t = Stopwatch.StartNew(); double observed = 0;
        List<double> gpu = [], cpu = [], dedicated = [], shared = [];
        for (int i = 0; i < seconds; i++)
        {
            Thread.Sleep((int)Math.Max(0, 1000 * (i + 1) - t.ElapsedMilliseconds)); p.Refresh();
            if (p.HasExited) return 3;
            var now = p.TotalProcessorTime;
            double time = t.Elapsed.TotalSeconds;
            cpu.Add(100d * (now - last).TotalSeconds / ((time - observed) * Environment.ProcessorCount));
            observed = time; last = now;
            peak = Math.Max(peak, M(p.WorkingSet64));
            metrics.Sample();
            if (Gpu("gpu", false) is { } g) gpu.Add(g);
            if (Gpu("privateGPU", true) is { } d) dedicated.Add(d);
            if (Gpu("sharedGPU", true) is { } s) shared.Add(s);
        }
        GetProcessIoCounters(p.Handle, out var after);
        string Average(List<double> list) => list.Count == 0 ? "n/a" : list.Average().ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
        var high = cpu.Order().ElementAt((int)Math.Ceiling(cpu.Count * .95) - 1);
        Console.WriteLine(FormattableString.Invariant($"s={observed:0.0} cpu={Average(cpu)}% p95={high:F3}% gpu={Average(gpu)}% gpuMax={gpu.DefaultIfEmpty().Max():F2}% dedicated={Average(dedicated)} shared={Average(shared)} ws={ws1:F1}->{M(p.WorkingSet64):F1} peak={peak:F1} private={private1:F1}->{M(p.PrivateMemorySize64):F1} handles={p.HandleCount} IOin={after.BytesIn - before.BytesIn} IOout={after.BytesOut - before.BytesOut}"));
        return 0;
    }
}
