using System.Diagnostics;
namespace CodexMonitor;

public record LogFile(string Path, long Size, DateTime Modified);
public interface ITransport
{
    Task<List<LogFile>> List(CancellationToken ct);
    Task<byte[]> Read(string file, long offset, int length, CancellationToken ct);
}
public static class Child
{
    public static async Task<byte[]> Run(string exe, IEnumerable<string> arguments, int seconds, CancellationToken ct, string? vaultKey = null)
    {
        if (exe == "ssh.exe") exe = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe");
        if (exe == "wsl.exe") exe = Path.Combine(Environment.SystemDirectory, "wsl.exe");
        var si = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, CreateNoWindow = true };
        using var ask = vaultKey == null ? null : new AskPass(vaultKey);
        ask?.Configure(si);
        foreach (var a in arguments) si.ArgumentList.Add(a);
        using var p = Process.Start(si) ?? throw new IOException();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        using var reg = timeout.Token.Register(() => { try { p.Kill(true); } catch { } });
        p.StandardInput.Close();
        using var ms = new MemoryStream();
        var err = p.StandardError.ReadToEndAsync();
        await p.StandardOutput.BaseStream.CopyToAsync(ms, timeout.Token);
        await p.WaitForExitAsync(timeout.Token);
        string msg = await err;
        if (p.ExitCode != 0)
        {
            if (SshKeyException.FromError(msg) is { } failure) throw failure;
            if (msg.Contains("Permission denied") || msg.Contains("Authentication failed")) throw new SshAuthException();
            if (msg.Contains("PermissionError")) throw new UnauthorizedAccessException();
            if (msg.Contains("FileNotFoundError")) throw new DirectoryNotFoundException();
            if (msg.Contains("python3:") && msg.Contains("not found")) throw new NotSupportedException();
            throw new IOException();
        }
        return ms.ToArray();
    }
}
public class SshAuthException : IOException { }
internal sealed class MissingIdentityException : SshAuthException { }
internal sealed class IdentityRejectedException : SshAuthException { }
public record Distribution(string Name, bool Running, bool Default);
public static class Linux
{
    static readonly SemaphoreSlim gate = new(1);
    static DateTime checkedAt;
    static Distribution[] cached = [];
    public static string Standard => cached.FirstOrDefault(x => x.Default)?.Name ?? "默认发行版";
    internal static string DecodeList(byte[] result) =>
        (result.Contains((byte)0) ? Encoding.Unicode : Encoding.UTF8).GetString(result).TrimStart('\ufeff').TrimEnd('\0');
    internal static Distribution[] ParseList(string verbose, string? running = null)
    {
        var active = running?.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return verbose.Split('\n').Select(l => Regex.Match(l, @"^\s*(\*?)\s*(.+?)\s{2,}(.+?)\s+([12])\s*$"))
            .Where(m => m.Success).Select(m =>
            {
                string name = m.Groups[2].Value;
                bool on = active?.Contains(name) ?? m.Groups[3].Value is "Running" or "正在运行" or "运行中" or "執行中" or "正在執行" or "実行中" or "실행 중" or "Wird ausgeführt" or "En cours d’exécution" or "En cours d'exécution" or "En ejecución";
                return new Distribution(name, on, m.Groups[1].Value == "*");
            }).ToArray();
    }
    public static async Task<Distribution[]> Discover(bool force = false)
    {
        await gate.WaitAsync();
        try
        {
            if (!force && DateTime.UtcNow - checkedAt < TimeSpan.FromSeconds(3)) return cached;
            checkedAt = DateTime.UtcNow;
            var listing = DecodeList(await Child.Run("wsl.exe", ["--list", "--verbose"], 5, default));
            string? running = null;
            // Quiet output lists names, independent of the Windows display language.
            // Use it on localized systems without running a command inside a distribution.
            if (listing.Length > 0 && listing.Split('\n').Any(line => Regex.IsMatch(line, @"\s+[12]\s*$") &&
                !Regex.IsMatch(line, @"\s(Running|Stopped|正在运行|运行中|已停止)\s+[12]\s*$")))
            {
                try { running = DecodeList(await Child.Run("wsl.exe", ["--list", "--running", "--quiet"], 5, default)); }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException) { }
            }
            cached = ParseList(listing, running);
        }
        catch { cached = []; }
        finally { gate.Release(); }
        return cached;
    }
    public static async Task Guard(Source s)
    {
        string host = s.Host;
        var unc = Regex.Match(s.PathRoot, @"(?i)^\\\\(?:wsl\.localhost|wsl\$)\\([^\\]+)");
        if (unc.Success) host = unc.Groups[1].Value;
        else if (s.Type != "WSL") return;
        if (!(await Discover()).Any(d => d.Running && d.Name.Equals(host, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("WSL");
    }
}
public class Files(Source source) : ITransport
{
    public async Task<List<LogFile>> List(CancellationToken ct)
    {
        await Linux.Guard(source);
        var root = new DirectoryInfo(source.PathRoot);
        List<LogFile> list = [];
        foreach (var f in root.EnumerateFiles("rollout-*.jsonl", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint, MatchCasing = MatchCasing.CaseInsensitive }))
        {
            ct.ThrowIfCancellationRequested(); list.Add(new(f.FullName, f.Length, f.LastWriteTimeUtc));
        }
        return list;
    }
    public async Task<byte[]> Read(string file, long offset, int length, CancellationToken ct)
    {
        await Linux.Guard(source);
        if (!Path.GetFullPath(file).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(source.PathRoot)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(file).StartsWith("rollout-", StringComparison.OrdinalIgnoreCase) || !file.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) ||
            File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint)) throw new UnauthorizedAccessException();
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        stream.Position = offset; var bytes = new byte[length];
        int n = await stream.ReadAtLeastAsync(bytes, length, false, ct); if (n != length) Array.Resize(ref bytes, n); return bytes;
    }
}

public class Remote(Source source) : ITransport, IDisposable
{
    // One foreground worker per enabled source. EOF ends it when the channel closes.
    internal bool StorageOnly { get; init; }
    internal bool IncludeStorage { get; init; }
    const string StorageWorker = """
import sys,json
def get(r):
    if r["op"]=="storage": return storage()
    raise ValueError()
""";
    const string Worker = """
import sys,os,json
root=os.path.realpath(os.path.expanduser(sys.argv[1]))
def check(err): raise err
def get(r):
    if r["op"]=="storage": return storage()
    if r["op"]=="metrics": return metrics(r)
    if r["op"]=="nodes": return nodes()
    if r["op"]=="joblog":
        import re
        job=r["job"]
        if not re.fullmatch(r"[0-9]+(?:_[0-9]+)?",job): raise PermissionError()
        scontrol=shutil.which("scontrol")
        result=capture([scontrol,"-o","show","job",job]) if scontrol else ""
        found=re.search(r"\bStdOut=(.*?)(?=\s+[A-Za-z][A-Za-z0-9_]*=|$)",result or "")
        who=re.search(r"\bUserId=\S+\((\d+)\)",result or "")
        if not found or not who or int(who.group(1))!=os.getuid(): raise FileNotFoundError()
        return found.group(1).encode()
    if r["op"]=="tail":
        import stat
        file=os.path.expanduser(r["file"])
        if not os.path.isabs(file) or not file.lower().endswith((".log",".out",".err",".txt",".stdout",".stderr")): raise PermissionError()
        if not stat.S_ISREG(os.lstat(file).st_mode): raise PermissionError()
        with os.fdopen(os.open(file,os.O_RDONLY|os.O_NOFOLLOW|os.O_NONBLOCK),"rb") as f:
            meta=os.fstat(f.fileno())
            if meta.st_uid!=os.getuid() or not stat.S_ISREG(meta.st_mode): raise PermissionError()
            mark=str(meta.st_dev)+"-"+str(meta.st_ino)
            offset=int(r["offset"])
            if mark!=r["mark"] or meta.st_size<offset: offset=max(0,meta.st_size-131072)
            f.seek(offset)
            return (mark+" "+str(offset)+" "+str(meta.st_size)+"\n").encode()+f.read(131072)
    if not os.path.isdir(root): raise FileNotFoundError()
    if r["op"]=="list":
        out=[]
        for path,dirs,files in os.walk(root,onerror=check):
            for f in files:
                if f.startswith("rollout-") and f.endswith(".jsonl"):
                    p=os.path.join(path,f)
                    if os.path.islink(p) or not os.path.isfile(p): continue
                    try: s=os.stat(p)
                    except FileNotFoundError: continue
                    out.append([os.path.relpath(p,root),s.st_size,s.st_mtime_ns//1000000])
        return json.dumps(out).encode()
    if r["op"]!="read": raise ValueError()
    p=os.path.realpath(os.path.join(root,r["file"]))
    name=os.path.basename(p)
    if os.path.commonpath([p,root])!=root or not name.startswith("rollout-") or not name.endswith(".jsonl") or not os.path.isfile(p): raise PermissionError()
    with open(p,"rb") as f:
        f.seek(int(r["offset"]))
        return f.read(min(67108864,max(0,int(r["length"]))))
""";
    const string Serve = """
for req in sys.stdin.buffer:
    try:
        data=get(json.loads(req.decode("utf-8")))
        header=str(len(data))
    except FileNotFoundError: header,data="-1",b""
    except PermissionError: header,data="-2",b""
    except Exception: header,data="-3",b""
    sys.stdout.buffer.write(("CM1 "+header+"\n").encode()+data)
    sys.stdout.buffer.flush()
""";
    readonly SemaphoreSlim serial = new(1, 1);
    Process? process;
    internal int? WorkerId => process?.Id;
    AskPass? askPass;
    Task<string>? errors;
    bool disposed;
    public static bool Valid(Source s) => s.Host is { Length: > 0 and <= 255 } && s.User is { Length: <= 255 } &&
        (Regex.IsMatch(s.Host, @"^[a-zA-Z0-9_][\w.:-]*\z") || s.Host.StartsWith("::") && System.Net.IPAddress.TryParse(s.Host, out _)) &&
        Regex.IsMatch(s.User, @"^(?:[\w][\w.@+-]*)?\z") && s.Port is >= 0 and <= 65535 && !string.IsNullOrWhiteSpace(s.Root) && !s.Root.Any(char.IsControl);
    static string Quote(string s) => "'" + s.Replace("'", "'\"'\"'") + "'";
    async Task Connect(CancellationToken ct)
    {
        if (!Valid(source)) throw new ArgumentException();
        var program = StorageOnly ? StorageProbe.Python + "\n" + StorageWorker :
            LinuxProbe.Python + "\n" + (IncludeStorage ? StorageProbe.Python : "") + "\n" + Worker;
        var cmd = "python3 -B -u -c " + Quote((program + "\n" + Serve).Replace("\r\n", "\n")) +
            (StorageOnly ? "" : " " + Quote(source.Root));
        var login = SshLogin.MayUsePassword(source) ? await SshLogin.Resolve(source, ct) : null;
        bool saved = login != null && WindowsVault.Exists(login.Key);
        List<string> flags = ["-T", "-o", "LogLevel=ERROR", "-o", "ForwardAgent=no", "-o", "ControlPath=none", "-o", "NumberOfPasswordPrompts=1", "-o", "StrictHostKeyChecking=yes", "-o", "UpdateHostKeys=no", "-o", "ClearAllForwardings=yes", "-o", "ConnectTimeout=8", "-o", "ServerAliveInterval=8", "-o", "ServerAliveCountMax=2"];
        SshLogin.AddAuthentication(flags, source, saved);
        SshLogin.AddTarget(flags, source); flags.Add(cmd);
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe"))
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false)
        };
        foreach (var flag in flags) info.ArgumentList.Add(flag);
        if (saved) { askPass = new AskPass(login!.Key); askPass.Configure(info); }
        process = Process.Start(info) ?? throw new IOException();
        errors = process.StandardError.ReadToEndAsync();
    }
    async Task<byte[]> Request(object request, CancellationToken ct)
    {
        await serial.WaitAsync(ct);
        try { return await Exchange(request, ct); }
        catch (SshKeyException e) when (e.Reason == KeyFailure.Unknown)
        {
            // Only retry an initial handshake. No worker command was executed.
            await HostVerification.Verify(source, ct);
            return await Exchange(request, ct);
        }
        finally { serial.Release(); }
    }
    async Task<byte[]> Exchange(object request, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(40));
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (process == null || process.HasExited) { Disconnect(); await Connect(timeout.Token); }
            var channel = process!;
            var token = timeout.Token;
            using var cancelRead = token.Register(() => { _ = Task.Run(() => { try { if (!channel.HasExited) channel.Kill(true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } }); });
            await channel.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request).AsMemory(), token);
            await channel.StandardInput.FlushAsync(token);
            var stream = channel.StandardOutput.BaseStream;
            var header = new byte[128];
            int n = 0;
            while (n < header.Length)
            {
                var read = await stream.ReadAsync(header.AsMemory(n, 1), token);
                if (read == 0)
                {
                    string error = await errors!.WaitAsync(token);
                    if (SshKeyException.FromError(error) is { } failure) throw failure;
                    if (!source.UsePasswordWithKey && SshLogin.HasIdentity(source) && (error.Contains("Permission denied") || error.Contains("Authentication failed") ||
                        error.Contains("Load key") || error.Contains("no such identity"))) throw new IdentityRejectedException();
                    if (error.Contains("Permission denied") || error.Contains("Authentication failed")) throw new SshAuthException();
                    if (error.Contains("python3") && error.Contains("not found")) throw new NotSupportedException();
                    throw new IOException();
                }
                if (header[n++] == '\n') break;
            }
            var line = Encoding.ASCII.GetString(header, 0, n).TrimEnd();
            if (!line.StartsWith("CM1 ") || !int.TryParse(line.AsSpan(4), out int size) || size > 67108864) throw new JsonException();
            if (size == -1) throw new DirectoryNotFoundException();
            if (size == -2) throw new UnauthorizedAccessException();
            if (size < 0) throw new IOException();
            var data = new byte[size]; await stream.ReadExactlyAsync(data, token);
            return data;
        }
        catch (DirectoryNotFoundException) { throw; }
        catch (UnauthorizedAccessException) { throw; }
        catch { Disconnect(); throw; }
    }
    void Disconnect()
    {
        var p = process; process = null;
        askPass?.Dispose(); askPass = null;
        if (p == null) return;
        try { p.StandardInput.Close(); if (!p.WaitForExit(500)) p.Kill(true); } catch { }
        p.Dispose();
    }
    public void Dispose()
    {
        disposed = true;
        if (serial.Wait(0)) { try { Disconnect(); } finally { serial.Release(); } }
        else _ = Task.Run(async () => { await serial.WaitAsync(); try { Disconnect(); } finally { serial.Release(); } });
    }
    internal Task<byte[]> Storage(CancellationToken ct) => Request(new { op = "storage" }, ct);
    internal Task<byte[]> Metrics(string job, bool refresh, bool resources, CancellationToken ct, string receipt = "") => Request(new { op = "metrics", job, refresh, resources, receipt }, ct);
    internal Task<byte[]> Nodes(CancellationToken ct) => Request(new { op = "nodes" }, ct);
    public Task<byte[]> Tail(string file, string mark, long offset, CancellationToken ct) => Request(new { op = "tail", file, mark, offset }, ct);
    internal async Task<string> JobOutput(string job, CancellationToken ct) => Encoding.UTF8.GetString(await Request(new { op = "joblog", job }, ct));
    public async Task<List<LogFile>> List(CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(await Request(new { op = "list" }, ct));
        return doc.RootElement.EnumerateArray().Select(a => new LogFile(a[0].GetString()!, a[1].GetInt64(), DateTimeOffset.FromUnixTimeMilliseconds(a[2].GetInt64()).UtcDateTime)).ToList();
    }
    public Task<byte[]> Read(string file, long offset, int length, CancellationToken ct) => Request(new { op = "read", file, offset, length }, ct);
}
