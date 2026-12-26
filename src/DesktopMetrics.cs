using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace CodexMonitor;

public sealed record VolumeInfo(string Name, long Total, long Available, double? Read, double? Write);
public sealed record NetworkRate(string Name, double? Incoming, double? Outgoing, long Link, bool? Hardware = null, bool Gateway = false, bool Primary = false, string Id = "")
{
    public string Key => Id.Length > 0 ? Id : Name;
    public bool Physical => Hardware ?? !Regex.IsMatch(Name, @"(?i)^vEthernet|WSL|Virtual|Hyper-V|VPN|Tunnel|TAP-|Loopback");
}
public sealed record DesktopStats(string Processor, double[] Cores, long? Commit, long? CommitLimit, long? Cache,
    double? Read, double? Write, double? DiskActive, VolumeInfo[] Volumes, NetworkRate[] Networks, TimeSpan Uptime)
{
    public NetworkRate? MainNetwork => Networks.Where(x => x.Physical || x.Gateway)
        .OrderByDescending(n => n.Physical && (n.Primary || n.Gateway))
        .ThenByDescending(n => n.Primary).ThenByDescending(n => n.Gateway).ThenByDescending(n => n.Physical).FirstOrDefault();
    public double? Receive => MainNetwork?.Incoming;
    public double? Send => MainNetwork?.Outgoing;
    public static double? Rate(long previous, long now, double seconds) => seconds > 0 && previous >= 0 && now >= previous ? (now - previous) / seconds : null;
    public static string Speed(double? bytes)
    {
        if (bytes == null || !double.IsFinite(bytes.Value) || bytes < 0) return "—";
        if (bytes >= 1073741824) return string.Create(Locale.Culture, $"{bytes / 1073741824:0.##} GB/s");
        if (bytes >= 1048576) return string.Create(Locale.Culture, $"{bytes / 1048576:0.##} MB/s");
        if (bytes >= 1024) return string.Create(Locale.Culture, $"{bytes / 1024:0.#} KB/s");
        return string.Create(Locale.Culture, $"{bytes:0} B/s");
    }
    public static double? EngineLoad(string adapter, IEnumerable<KeyValuePair<string, double>> values)
    {
        var engines = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var prefix = adapter + "_eng_";
        foreach (var (label, busy) in values)
        {
            int i = label.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
            if (i < 0 || !double.IsFinite(busy) || busy < 0) continue;
            var key = label[(i + prefix.Length)..].Split('_')[0];
            engines[key] = engines.GetValueOrDefault(key) + busy;
        }
        return engines.Count == 0 ? null : Math.Clamp(engines.Values.Max(), 0, 100);
    }
}
internal sealed class DesktopSampler : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct Perf
    {
        public uint Size;
        public UIntPtr Committed, Limit, Peak, Total, Available, Cache, Kernel, Paged, Nonpaged, Page;
        public uint Handles, Processes, Threads;
    }
    [DllImport("psapi.dll")]
    static extern bool GetPerformanceInfo(out Perf metrics, uint size);
    readonly NativeCounters counters = new();
    readonly GraphicsAdapter[] adapters = GraphicsAdapter.ReadAll();
    readonly Dictionary<string, (long received, long sent, long ticks)> previous = new();
    readonly string model = ProcessorName();
    static string ProcessorName()
    {
        try { return (Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", "") as string)?.Trim() ?? ""; }
        catch { return ""; }
    }
    // Blittable fixed buffers for the Win32 MIB_IF_ROW2 structure.
    [StructLayout(LayoutKind.Sequential, Size = 257 * 2)] struct Wide { }
    [StructLayout(LayoutKind.Sequential, Size = 32)] struct Address { }
    [StructLayout(LayoutKind.Sequential)]
    struct IfRow
    {
        public ulong Luid;
        public uint Index;
        public Guid Id;
        public Wide Alias, Description;
        public uint AddressLength;
        public Address Physical, Permanent;
        public uint Mtu, Type, Tunnel, Media, Medium, Access, Direction;
        public byte Flags;
        public uint OperStatus, AdminStatus, MediaState;
        public Guid NetworkGuid;
        public uint Connection;
        public ulong Tx, Rx, InBytes, InUnicast, InOther, Discards, Errors, Unknown, Unicast, Multicast, Broadcast,
            OutBytes, OutUnicast, OutOther, OutDiscards, OutErrors, OutUnicastBytes, OutMulticast, OutBroadcast, Queue;
    }
    [DllImport("iphlpapi.dll")] static extern uint GetIfEntry2(ref IfRow row);
    [DllImport("iphlpapi.dll")] static extern uint GetBestInterface(uint destination, out uint index);
    NetworkRate[] Network()
    {
        List<NetworkRate> rows = [];
        try
        {
            var now = Stopwatch.GetTimestamp();
            if (GetBestInterface(0, out uint main) != 0) main = 0;
            var active = new HashSet<string>();
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                try
                {
                    var props = adapter.GetIPProperties();
                    int index = adapter.Supports(NetworkInterfaceComponent.IPv4) ? props.GetIPv4Properties()?.Index ?? 0 : props.GetIPv6Properties()?.Index ?? 0;
                    var row = new IfRow { Index = (uint)index };
                    bool read = index > 0 && GetIfEntry2(ref row) == 0;
                    bool? hardware = read ? (row.Flags & 1) != 0 : null;
                    var fallback = read ? null : adapter.GetIPStatistics();
                    long down = read ? (long)row.InBytes : fallback!.BytesReceived;
                    long up = read ? (long)row.OutBytes : fallback!.BytesSent;
                    bool has = previous.TryGetValue(adapter.Id, out var start);
                    var elapsed = has ? Stopwatch.GetElapsedTime(start.ticks, now).TotalSeconds : 0;
                    rows.Add(new(adapter.Name, DesktopStats.Rate(start.received, down, elapsed), DesktopStats.Rate(start.sent, up, elapsed), adapter.Speed, hardware, props.GatewayAddresses.Count > 0, main > 0 && main == index, adapter.Id));
                    previous[adapter.Id] = (down, up, now);
                    active.Add(adapter.Id);
                }
                catch (Exception e) when (e is NetworkInformationException or NotSupportedException) { }
            }
            foreach (var key in previous.Keys.Except(active).ToArray()) previous.Remove(key);
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException) { }
        return rows.ToArray();
    }
    VolumeInfo[] Volumes()
    {
        List<VolumeInfo> volumes = [];
        var read = counters.Values("readVolume"); var write = counters.Values("writeVolume");
        static double? Rate(Dictionary<string, double> dict, string name) => dict.TryGetValue(name, out var rate) ? rate : null;
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                string name = drive.Name.TrimEnd('\\');
                volumes.Add(new(name, drive.TotalSize, drive.AvailableFreeSpace, Rate(read, name), Rate(write, name)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return volumes.ToArray();
    }
    public DesktopStats Sample()
    {
        counters.Sample();
        var cores = counters.Values("processors").Where(x => Regex.IsMatch(x.Key, @"^\d+,\d+$"))
            .OrderBy(x => int.Parse(x.Key.Split(',')[0])).ThenBy(x => int.Parse(x.Key.Split(',')[1]))
            .Select(x => Math.Clamp(x.Value, 0, 100)).ToArray();
        bool ok = GetPerformanceInfo(out var m, (uint)Marshal.SizeOf<Perf>());
        long? Bytes(UIntPtr pages) => ok ? (long)pages * (long)m.Page : null;
        var idle = counters.Read("idle");
        return new(model, cores, Bytes(m.Committed), Bytes(m.Limit), Bytes(m.Cache), counters.Read("read"), counters.Read("write"),
            idle.HasValue ? Math.Clamp(100 - idle.Value, 0, 100) : null, Volumes(), Network(), TimeSpan.FromMilliseconds(Environment.TickCount64));
    }
    public DeviceSample[] Merge(DeviceSample[] nvidia)
    {
        var gpus = counters.Values("gpu");
        var dedicated = counters.Values("dedicated");
        var shared = counters.Values("shared");
        var extra = nvidia.ToList();
        var result = new List<DeviceSample>();
        foreach (var item in adapters)
        {
            var match = extra.FirstOrDefault(x => x.Name.Equals(item.Name, StringComparison.OrdinalIgnoreCase));
            if (match != null) extra.Remove(match);
            long? used = dedicated.TryGetValue(item.Luid, out double v) ? (long)v : match?.Used;
            long? ram = shared.TryGetValue(item.Luid, out double v2) ? (long)v2 : null;
            double? busy = DesktopStats.EngineLoad(item.Luid, gpus) ?? match?.Busy;
            if (used == null && ram == null && busy == null && match == null) continue;
            result.Add(new(item.Name, busy, used, item.Dedicated > 0 ? item.Dedicated : match?.Total, match?.Temperature) { Shared = ram });
        }
        return [.. result, .. extra];
    }
    public void Dispose() => counters.Dispose();
}
