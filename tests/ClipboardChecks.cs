using CodexMonitor;
using System.Diagnostics;
using System.IO;

internal static class ClipboardChecks
{
    static void Assert(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }
    public static int Run()
    {
        using var window = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("Clipboard checks")
        {
            ParentWindow = (IntPtr)(-3),
            WindowStyle = 0,
            Width = 1,
            Height = 1
        });
        using var other = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("Clipboard owner")
        {
            ParentWindow = (IntPtr)(-3),
            WindowStyle = 0,
            Width = 1,
            Height = 1
        });
        var owner = window.Handle;
        Checks(owner, other.Handle).GetAwaiter().GetResult();
        return 0;
    }
    static async Task Checks(IntPtr owner, IntPtr other)
    {
        string? saved = null;
        var simulated = new ClipboardWriter((_, data) => { saved = data.TestUnicode(); return CopyResult.Copied; }, () => 1);
        var payload = "example 👩‍💻\n中文\n한글\r\nñ\n" + new string('é', 200000);
        var copied = await simulated.Write(1, payload);
        Assert(copied == CopyResult.Copied && saved == payload.Replace("\r\n", "\n").Replace("\n", "\r\n"), "Unicode, long text and Windows line endings survive native allocation");
        string? receipt = saved;
        Assert(await simulated.Write(1, "") == CopyResult.Empty && saved == receipt, "empty copy leaves prior content unchanged");
        Assert(await simulated.Write(1, "--password test-value") == CopyResult.Copied && !saved!.Contains("test-value"), "credential redaction retained");
        var timer = Stopwatch.StartNew();
        int calls = 0;
        var contended = new ClipboardWriter((_, data) =>
        {
            calls++;
            if (timer.ElapsedMilliseconds < 1350) return CopyResult.Locked;
            saved = data.TestUnicode(); return CopyResult.Copied;
        }, () => 1);
        var pending = contended.Write(1, "long hold");
        Assert(!pending.IsCompleted, "clipboard contention does not block caller");
        Assert(await pending == CopyResult.Copied && saved == "long hold" && calls > 2, "retry recovers after 1350 ms");
        bool locked = true;
        var quick = new ClipboardWriter((_, data) => { if (locked) return CopyResult.Locked; saved = data.TestUnicode(); return CopyResult.Copied; }, () => 1);
        var first = quick.Write(1, "first");
        locked = false;
        var next = quick.Write(1, "next");
        Assert(await first == CopyResult.Superseded && await next == CopyResult.Copied && saved == "next", "last click wins");
        uint generation = 7;
        var changed = new ClipboardWriter((_, data) => { generation++; return CopyResult.Locked; }, () => generation);
        Assert(await changed.Write(1, "old") == CopyResult.Superseded, "do not overwrite newer external clipboard data");
        var error = new ClipboardWriter((_, _) => CopyResult.Failed, () => 0);
        Assert(await error.Write(1, "value") == CopyResult.Failed, "other failures are not reported as contention");
        var wait = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = quick.Write(1, () => wait.Task);
        var fast = quick.Write(1, "newest");
        wait.SetResult("old");
        Assert(await slow == CopyResult.Superseded && await fast == CopyResult.Copied && saved == "newest", "new copy wins over a delayed log read");
        Assert(await quick.Write(1, "\u001b[0m") == CopyResult.Empty && saved == "newest", "empty sanitized output leaves clipboard unchanged");
        Assert(await quick.Write(1, () => Task.FromException<string>(new IOException())) == CopyResult.Failed, "read failures cannot surface as clipboard locks");
        // Use the real window handle, locking, retry loop and native text block.
        // The action intentionally never reads or empties the user's clipboard.
        var attempts = 0;
        var native = new ClipboardWriter((hwnd, data) =>
        {
            Interlocked.Increment(ref attempts);
            return ClipboardWriter.WithClipboard(hwnd, () =>
            {
                saved = data.TestUnicode();
                return CopyResult.Copied;
            });
        }, () => 0);
        using var held = new ManualResetEventSlim();
        var blocker = Task.Run(() => ClipboardWriter.WithClipboard(other, () =>
        {
            held.Set();
            Thread.Sleep(110);
            return CopyResult.Copied;
        }));
        if (held.Wait(1500))
        {
            var result = await native.Write(owner, "Codex Monitor ✓");
            Console.WriteLine($"Native attempts {attempts}, result {result}, lock {await blocker}");
            Assert(await blocker == CopyResult.Copied && result == CopyResult.Copied && saved == "Codex Monitor ✓" && attempts >= 2,
                "real Windows clipboard contention clears without reading or replacing clipboard data");
        }
        else
        {
            await blocker;
            Console.WriteLine("Native lock check skipped because another application holds the clipboard.");
        }
    }
}