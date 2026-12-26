using System.Runtime.InteropServices;
namespace CodexMonitor;

internal enum CopyResult { Copied, Empty, Superseded, Locked, Failed }

internal sealed class ClipboardWriter(Func<IntPtr, ClipboardBlock, CopyResult> write, Func<uint> sequence)
{
    [DllImport("user32.dll", SetLastError = true)] static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format, IntPtr handle);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    static readonly int[] Delays = [0, 18, 30, 55, 95, 150, 210, 250, 300, 350, 400, 450];
    public static readonly ClipboardWriter SystemWriter = new(Publish, GetClipboardSequenceNumber);
    int ticket;
    internal static CopyResult WithClipboard(IntPtr owner, Func<CopyResult> action)
    {
        if (owner == IntPtr.Zero) return CopyResult.Failed;
        if (!OpenClipboard(owner)) return CopyResult.Locked;
        try { return action(); }
        finally { CloseClipboard(); }
    }
    static CopyResult Publish(IntPtr owner, ClipboardBlock data) => WithClipboard(owner, () =>
    {
        if (!EmptyClipboard() || SetClipboardData(13, data.DangerousGetHandle()) == 0) return CopyResult.Failed;
        // After a successful CF_UNICODETEXT write the memory belongs to Windows.
        data.SetHandleAsInvalid();
        return CopyResult.Copied;
    });
    internal Task<CopyResult> Write(IntPtr owner, string input) => Write(owner, () => Task.FromResult(input));
    internal async Task<CopyResult> Write(IntPtr owner, Func<Task<string>> read)
    {
        var id = Interlocked.Increment(ref ticket);
        uint initial = sequence();
        try
        {
            string input = await read();
            if (id != Volatile.Read(ref ticket) || initial != sequence()) return CopyResult.Superseded;
            if (string.IsNullOrEmpty(input)) return CopyResult.Empty;
            using var block = input.Length > 65536 ? await Task.Run(() => ClipboardBlock.Create(input)) : ClipboardBlock.Create(input);
            if (block.IsInvalid) return CopyResult.Empty;
            foreach (var delay in Delays)
            {
                if (delay != 0) await Task.Delay(delay);
                if (id != Volatile.Read(ref ticket) || initial != sequence()) return CopyResult.Superseded;
                var outcome = write(owner, block);
                if (outcome != CopyResult.Locked) return outcome;
            }
            return CopyResult.Locked;
        }
        catch (Exception e) when (e is ExternalException or OutOfMemoryException or InvalidOperationException or ArgumentException or OverflowException or IOException or UnauthorizedAccessException or OperationCanceledException)
        { return CopyResult.Failed; }
    }
}

internal sealed class ClipboardBlock : Microsoft.Win32.SafeHandles.SafeHandleZeroOrMinusOneIsInvalid
{
    [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, nuint size);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr memory);
    ClipboardBlock() : base(true) { }
    protected override bool ReleaseHandle() => GlobalFree(handle) == IntPtr.Zero;
    public static ClipboardBlock Create(string value)
    {
        string clean = Locale.DisplayLog(Privacy.Clean(value)).Replace("\n", "\r\n");
        var result = new ClipboardBlock();
        if (clean.Length == 0) return result;
        // GMEM_MOVEABLE | GMEM_ZEROINIT leaves a terminating NUL after the payload.
        result.SetHandle(GlobalAlloc(0x42, checked(((nuint)clean.Length + 1) * 2)));
        if (result.IsInvalid) throw new OutOfMemoryException();
        var destination = GlobalLock(result.handle);
        if (destination == 0) { result.Dispose(); throw new OutOfMemoryException(); }
        try
        {
            var chars = new char[Math.Min(clean.Length, 16384)];
            for (int offset = 0; offset < clean.Length; offset += chars.Length)
            {
                int count = Math.Min(chars.Length, clean.Length - offset);
                clean.CopyTo(offset, chars, 0, count);
                Marshal.Copy(chars, 0, IntPtr.Add(destination, checked(offset * 2)), count);
            }
        }
        finally { GlobalUnlock(result.handle); }
        return result;
    }
    internal string TestUnicode()
    {
        var p = GlobalLock(handle);
        try { return Marshal.PtrToStringUni(p) ?? ""; } finally { GlobalUnlock(handle); }
    }
}
