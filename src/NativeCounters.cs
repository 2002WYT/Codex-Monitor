using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Monitor.Tests")]

namespace CodexMonitor;

// Use English counter paths so that language packs do not affect lookup.
internal sealed class NativeCounters : IDisposable
{
    const uint Double = 0x200, NoCap = 0x8000, MoreData = 0x800007D2;
    [StructLayout(LayoutKind.Sequential)]
    struct Value { public uint Status; public double Reading; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Item { public IntPtr Name; public Value Value; }
    sealed class Query : SafeHandleZeroOrMinusOneIsInvalid
    {
        public Query() : base(true) { }
        protected override bool ReleaseHandle() => PdhCloseQuery(handle) == 0;
    }
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    static extern uint PdhOpenQueryW(string? source, UIntPtr data, out Query query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    static extern uint PdhAddEnglishCounterW(Query query, string path, UIntPtr data, out IntPtr counter);
    [DllImport("pdh.dll")]
    static extern uint PdhCloseQuery(IntPtr query);
    [DllImport("pdh.dll")]
    static extern uint PdhCollectQueryData(Query query);
    [DllImport("pdh.dll")]
    static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out Value value);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint size, out uint count, IntPtr value);

    readonly Query? query;
    readonly Dictionary<string, IntPtr> handles = [];
    bool ok;
    public NativeCounters(bool measuring = false)
    {
        try
        {
            if (PdhOpenQueryW(null, 0, out query) != 0) return;
            void Add(string key, string path)
            {
                if (PdhAddEnglishCounterW(query, path, 0, out var h) == 0) handles[key] = h;
            }
            Add("gpu", @"\GPU Engine(*)\Utilization Percentage");
            if (measuring)
            {
                Add("privateGPU", @"\GPU Process Memory(*)\Dedicated Usage");
                Add("sharedGPU", @"\GPU Process Memory(*)\Shared Usage");
                return;
            }
            Add("processors", @"\Processor Information(*)\% Processor Time");
            Add("read", @"\PhysicalDisk(_Total)\Disk Read Bytes/sec");
            Add("write", @"\PhysicalDisk(_Total)\Disk Write Bytes/sec");
            Add("idle", @"\PhysicalDisk(_Total)\% Idle Time");
            Add("readVolume", @"\LogicalDisk(*)\Disk Read Bytes/sec");
            Add("writeVolume", @"\LogicalDisk(*)\Disk Write Bytes/sec");
            Add("dedicated", @"\GPU Adapter Memory(*)\Dedicated Usage");
            Add("shared", @"\GPU Adapter Memory(*)\Shared Usage");
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { handles.Clear(); }
    }
    public void Sample() => ok = handles.Count > 0 && query is { IsInvalid: false, IsClosed: false } && PdhCollectQueryData(query) == 0;
    static double? Valid(Value v) => v.Status <= 1 && double.IsFinite(v.Reading) && v.Reading >= 0 ? v.Reading : null;
    public double? Read(string key)
    {
        if (!ok || !handles.TryGetValue(key, out var h)) return null;
        return PdhGetFormattedCounterValue(h, Double | NoCap, 0, out var v) == 0 ? Valid(v) : null;
    }
    public Dictionary<string, double> Values(string key)
    {
        var data = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (!ok || !handles.TryGetValue(key, out var counter)) return data;
        int stride = Marshal.SizeOf<Item>();
        for (int i = 0; i < 2; i++)
        {
            uint bytes = 0;
            var result = PdhGetFormattedCounterArrayW(counter, Double | NoCap, ref bytes, out _, IntPtr.Zero);
            if (result != MoreData || bytes is 0 or > 8388608) return data;
            var allocated = (int)bytes;
            var memory = Marshal.AllocHGlobal(allocated);
            try
            {
                result = PdhGetFormattedCounterArrayW(counter, Double | NoCap, ref bytes, out var count, memory);
                if (result == MoreData) continue;
                if (result != 0 || count > allocated / stride) return data;
                for (int n = 0; n < count; n++)
                {
                    var item = Marshal.PtrToStructure<Item>(memory + n * stride);
                    if (Valid(item.Value) is not { } value || item.Name == 0) continue;
                    var name = Marshal.PtrToStringUni(item.Name);
                    if (name != null) data[name] = value;
                }
                return data;
            }
            finally { Marshal.FreeHGlobal(memory); }
        }
        return data;
    }
    public void Dispose() => query?.Dispose();
}

internal sealed record GraphicsAdapter(string Name, string Luid, long Dedicated)
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct AdapterDesc
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint Vendor, Device, Subsystem, Revision;
        public UIntPtr Video, System, Shared;
        public uint Low, High;
    }
    // Both interfaces inherit the same four IDXGIObject slots after IUnknown.
    [ComImport, Guid("7b7166ec-21c7-44ae-b21a-c9ae321ae369"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFactory
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        [PreserveSig] int EnumAdapters(uint index, [MarshalAs(UnmanagedType.Interface)] out IAdapter adapter);
    }
    [ComImport, Guid("2411e7e1-12ac-4ccf-bd14-9798e8534dc0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAdapter
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        void EnumOutputs();
        [PreserveSig] int GetDesc(out AdapterDesc desc);
    }
    [DllImport("dxgi.dll", ExactSpelling = true)]
    static extern int CreateDXGIFactory(ref Guid id, [MarshalAs(UnmanagedType.Interface)] out IFactory factory);
    public static GraphicsAdapter[] ReadAll()
    {
        var result = new List<GraphicsAdapter>();
        try
        {
            var id = typeof(IFactory).GUID;
            if (CreateDXGIFactory(ref id, out var factory) < 0) return [];
            try
            {
                for (uint i = 0; i < 32 && factory.EnumAdapters(i, out var adapter) >= 0; i++)
                {
                    try
                    {
                        if (adapter.GetDesc(out var d) < 0 || string.IsNullOrWhiteSpace(d.Description) || d.Vendor == 0x1414 && d.Device == 0x8c) continue;
                        result.Add(new(d.Description.Trim(), $"luid_0x{d.High:x8}_0x{d.Low:x8}_phys_0", (long)d.Video));
                    }
                    finally { Marshal.ReleaseComObject(adapter); }
                }
            }
            finally { Marshal.ReleaseComObject(factory); }
        }
        catch (Exception e) when (e is COMException or DllNotFoundException or EntryPointNotFoundException or InvalidCastException) { }
        return result.ToArray();
    }
}
