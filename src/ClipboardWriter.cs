using System.Runtime.InteropServices;
namespace CodexMonitor;

internal enum CopyResult { Copied, Empty, Superseded, Locked, Failed }

internal sealed class ClipboardWriter(Func<IntPtr, ClipboardBlock, CopyResult> write, Func<uint> sequence,
    Func<IntPtr, (CopyResult Status, string Text)>? readText = null)
{
    [DllImport("user32.dll", SetLastError = true)] static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format, IntPtr handle);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint format);
    const uint UnicodeText = 13;
    internal bool HasText => pendingWrite is { IsCompleted: false } || readText != null || IsClipboardFormatAvailable(UnicodeText);
    Task<CopyResult>? pendingWrite;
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
        if (!EmptyClipboard() || SetClipboardData(UnicodeText, data.DangerousGetHandle()) == 0) return CopyResult.Failed;
        // After a successful CF_UNICODETEXT write the memory belongs to Windows.
        data.SetHandleAsInvalid();
        return CopyResult.Copied;
    });
    static (CopyResult, string) ReadNative(IntPtr owner)
    {
        string text = "";
        var outcome = WithClipboard(owner, () =>
        {
            if (!IsClipboardFormatAvailable(UnicodeText)) return CopyResult.Empty;
            var block = GetClipboardData(UnicodeText);
            if (block == 0) return CopyResult.Failed;
            text = ClipboardBlock.UnicodeText(block);
            return text.Length > 0 ? CopyResult.Copied : CopyResult.Empty;
        });
        return (outcome, text);
    }

    // Input fields are user edits. Log exports and command copies use the separate
    // redacting path. Never remove selected characters after a partial conversion.
    internal Task<CopyResult> WriteSelection(IntPtr owner, string text, Func<bool> valid) =>
        StartWrite(owner, () => Task.FromResult(text), valid);
    internal Task<CopyResult> Write(IntPtr owner, string input) => Write(owner, () => Task.FromResult(input));
    internal Task<CopyResult> Write(IntPtr owner, Func<Task<string>> read) => StartWrite(owner, read, null);

    Task<CopyResult> StartWrite(IntPtr owner, Func<Task<string>> read, Func<bool>? valid)
    {
        var task = WriteCore(owner, read, valid);
        pendingWrite = task.IsCompleted ? null : task;
        return task;
    }

    async Task<CopyResult> WriteCore(IntPtr owner, Func<Task<string>> read, Func<bool>? valid)
    {
        var id = Interlocked.Increment(ref ticket);
        uint initial = sequence();
        bool Current() => id == Volatile.Read(ref ticket) && initial == sequence() && (valid?.Invoke() ?? true);
        try
        {
            string input = await read();
            if (!Current()) return CopyResult.Superseded;
            if (string.IsNullOrEmpty(input)) return CopyResult.Empty;
            bool edit = valid != null;
            if (edit && input.Contains('\0')) return CopyResult.Failed;
            using var block = input.Length > 65536 ? await Task.Run(() => ClipboardBlock.Create(input, edit)) : ClipboardBlock.Create(input, edit);
            if (block.IsInvalid) return CopyResult.Empty;
            foreach (var delay in Delays)
            {
                if (delay != 0) await Task.Delay(delay);
                if (!Current()) return CopyResult.Superseded;
                var outcome = write(owner, block);
                if (outcome != CopyResult.Locked) return outcome;
            }
            return CopyResult.Locked;
        }
        catch (Exception e) when (e is ExternalException or OutOfMemoryException or InvalidOperationException or ArgumentException or OverflowException or IOException or UnauthorizedAccessException or OperationCanceledException)
        { return CopyResult.Failed; }
    }

    internal async Task<(CopyResult Status, string Text)> Read(IntPtr owner, Func<bool> valid)
    {
        int id = Volatile.Read(ref ticket);
        // A quick Ctrl+X, Ctrl+V must not paste the clipboard's previous value.
        if (pendingWrite is { IsCompleted: false } pending && await pending != CopyResult.Copied)
            return (CopyResult.Superseded, "");
        uint initial = sequence();
        foreach (var delay in Delays)
        {
            if (delay != 0) await Task.Delay(delay);
            if (!valid() || id != Volatile.Read(ref ticket) || sequence() != initial) return (CopyResult.Superseded, "");
            var result = readText == null ? ReadNative(owner) : readText(owner);
            if (result.Item1 != CopyResult.Locked) return result;
        }
        return (CopyResult.Locked, "");
    }

}

internal sealed class ClipboardBlock : Microsoft.Win32.SafeHandles.SafeHandleZeroOrMinusOneIsInvalid
{
    [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, nuint size);
    [DllImport("kernel32.dll")] static extern nuint GlobalSize(IntPtr memory);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr memory);
    ClipboardBlock() : base(true) { }
    protected override bool ReleaseHandle() => GlobalFree(handle) == IntPtr.Zero;
    public static ClipboardBlock Create(string value, bool edit = false)
    {
        string clean = edit ? value : Locale.DisplayLog(Privacy.Clean(value)).Replace("\n", "\r\n");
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
    internal static string UnicodeText(IntPtr block)
    {
        var bytes = GlobalSize(block);
        if (bytes < 2 || bytes > 32 * 1024 * 1024) throw new InvalidDataException();
        var p = GlobalLock(block);
        if (p == 0) throw new InvalidOperationException();
        try
        {
            int limit = (int)(bytes / 2), n = 0;
            while (n < limit && Marshal.ReadInt16(p, n * 2) != 0) n++;
            if (n == limit) throw new InvalidDataException();
            return Marshal.PtrToStringUni(p, n) ?? "";
        }
        finally { GlobalUnlock(block); }
    }
    internal string TestUnicode() => UnicodeText(handle);
}
