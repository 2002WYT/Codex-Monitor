namespace CodexMonitor;

// The two quota types can cover the same bytes. They must never be added together.
// Soft limits are the first threshold. A separate hard limit, when present, is still shown.
internal sealed record StorageEntry(string Kind, string Area, string Source, string? Mount,
    long? Used, long? Soft, long? Total, long? Available, long? Files, long? FileSoft, long? FileTotal, long? FileFree)
{
    public bool Volume => Kind == "volume";
    public StorageGauge Bytes => new(Used,Soft,Total,Available);
    public StorageGauge Inodes => new(Files,FileSoft,FileTotal,FileFree);
}
internal readonly record struct StorageGauge(long? Used, long? Soft, long? Hard, long? Available)
{
    public long? Limit => Soft > 0 && (!(Hard > 0) || Soft < Hard) ? Soft : Hard > 0 ? Hard : null;
    public bool SoftFirst => Limit > 0 && Soft == Limit && Hard != Soft;
    public long? Remaining => Available ?? (Used.HasValue && Limit.HasValue ? Math.Max(0,Limit.Value - Used.Value) : null);
    public double? Ratio => Limit > 0 && Used.HasValue ? (double)Used.Value / Limit.Value : null;
    public int Level => Ratio switch { >= .90 => 2, >= .80 => 1, _ => 0 };
}
internal sealed record StorageSnapshot(StorageEntry[] Quotas, StorageEntry[] Volumes, bool Delayed)
{
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;
}
internal sealed class StorageSchedule
{
    internal const int AutoSeconds = 300, ManualSeconds = 15;
    long? last;
    internal bool Due(bool manual, long now)
    {
        if (last is { } previous && now-previous < 1000L * (manual ? ManualSeconds : AutoSeconds)) return false;
        last = now;
        return true;
    }
}

internal static class StorageProbe
{
    static readonly Lazy<string> script = new(() =>
    {
        using var file = typeof(StorageProbe).Assembly.GetManifestResourceStream("CodexMonitor.StorageProbe") ?? throw new FileNotFoundException();
        using var reader = new StreamReader(file);
        return reader.ReadToEnd();
    });
    internal static string Python => script.Value;

    internal static StorageSnapshot Decode(byte[] bytes)
    {
        if (bytes.Length > 131072) throw new InvalidDataException();
        var snapshot = JsonSerializer.Deserialize<StorageSnapshot>(bytes) ?? throw new InvalidDataException();
        static bool Valid(StorageEntry? e) => e is { Area.Length: > 0 and <= 512, Source.Length: <= 60 }
            && e.Kind is "volume" or "personal" or "project"
            && e.Used is not < 0 && e.Files is not < 0 && e.Available is not < 0 && e.FileFree is not < 0
            && e.Soft is not < 0 && e.Total is not < 0 && e.FileSoft is not < 0 && e.FileTotal is not < 0
            && (e.Bytes.Ratio != null || e.Inodes.Ratio != null);
        static StorageEntry Clean(StorageEntry e) => e with
        {
            Area = Privacy.Clean(e.Area), Mount = Privacy.Clean(e.Mount), Source = Privacy.Clean(e.Source)
        };
        var quotas = (snapshot.Quotas ?? []).Where(x => Valid(x) && !x.Volume).Take(48).Select(Clean).ToArray();
        var volumes = (snapshot.Volumes ?? []).Where(x => Valid(x) && x.Volume).Take(24).Select(Clean).ToArray();
        if (quotas.Length + volumes.Length == 0) throw new InvalidDataException();
        return new(quotas,volumes,snapshot.Delayed);
    }

    // A standalone request does not start the scheduler, performance or log collectors.
    internal static async Task<StorageSnapshot> Read(Source source, CancellationToken ct)
    {
        using var connection = new Remote(source) { StorageOnly = true };
        return Decode(await connection.Storage(ct).ConfigureAwait(false));
    }
    internal static StorageSnapshot Example()
    {
        const long g = 1L << 30;
        return new([
            new("personal","~","quota",null,12*g,null,20*g,null,53940,null,200000,null),
            new("project","~/data","lfs",null,86*g,null,100*g,null,92358,null,100000,null)],
            [new("volume","~","nfs","/home",124*g,null,500*g,376*g,1904000,null,19500000,17596000),
             new("volume","~/data","lustre","/data",340*g,null,800*g,460*g,980000,null,12000000,11020000)],false);
    }
}
