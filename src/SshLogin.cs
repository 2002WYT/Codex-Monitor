using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;

namespace CodexMonitor;

public record SshLogin(string Key, string User)
{
    public static string[] Aliases()
    {
        try
        {
            var config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "config");
            return File.ReadLines(config).Select(s => s.Split('#')[0].Trim())
                .Where(s => Regex.IsMatch(s, @"(?i)^host\s+"))
                .SelectMany(s => Regex.Split(s, @"\s+").Skip(1))
                .Where(s => Regex.IsMatch(s, @"^[a-zA-Z0-9_][\w.:-]*$")).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }
    // Pass a path to OpenSSH, never import the key into the application.
    internal static string? KeyPath(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var file = input.Trim().Trim('"');
        if (file.Length > 32767 || file.Any(char.IsControl)) return null;
        if (file.StartsWith("~/") || file.StartsWith(@"~\"))
            file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), file[2..]);
        else if (file.StartsWith(@"%USERPROFILE%\", StringComparison.OrdinalIgnoreCase))
            file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), file[14..]);
        // Reject network and device paths and public-key files before touching disk.
        if (!Path.IsPathFullyQualified(file) || file.Length < 3 || file[1] != ':' || !char.IsAsciiLetter(file[0])
            || file.AsSpan(2).Contains(':') || file.Contains('%') || file.EndsWith(".pub", StringComparison.OrdinalIgnoreCase)
            || file.EndsWith(".ppk", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            file = Path.GetFullPath(file);
            if (new DriveInfo(file[..3]).DriveType == DriveType.Network) return null;
            return File.Exists(file) ? file : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return null; }
    }
    internal static bool HasIdentity(Source source) => !string.IsNullOrEmpty(source.IdentityFile);
    internal static bool MayUsePassword(Source source) => !HasIdentity(source) || source.UsePasswordWithKey;
    internal static void AddAuthentication(List<string> flags, Source source, bool saved)
    {
        if (HasIdentity(source))
        {
            bool combined = saved && source.UsePasswordWithKey;
            flags.AddRange(["-o", combined ? "BatchMode=no" : "BatchMode=yes",
                "-o", combined ? "PreferredAuthentications=publickey,password" : "PreferredAuthentications=publickey",
                "-o", "IdentitiesOnly=yes", "-o", "PubkeyAuthentication=yes",
                "-o", combined ? "PasswordAuthentication=yes" : "PasswordAuthentication=no",
                "-o", "KbdInteractiveAuthentication=no"]);
        }
        else if (saved) flags.AddRange(["-o", "BatchMode=no", "-o", "PreferredAuthentications=password"]);
        else flags.AddRange(["-o", "BatchMode=yes"]);
    }
    public static void AddTarget(List<string> flags, Source source)
    {
        if (!Remote.Valid(source)) throw new ArgumentException();
        if (HasIdentity(source))
        {
            var file = KeyPath(source.IdentityFile) ?? throw new MissingIdentityException();
            flags.Add("-i");
            flags.Add(file);
        }
        if (source.Port != 0) { flags.Add("-p"); flags.Add(source.Port.ToString(CultureInfo.InvariantCulture)); }
        if (source.User != "") { flags.Add("-l"); flags.Add(source.User); }
        flags.Add(source.Host);
    }
    public static async Task<SshLogin> Resolve(Source source, CancellationToken ct)
    {
        if (!Remote.Valid(source)) throw new ArgumentException();
        List<string> flags = ["-G", "-o", "LogLevel=ERROR"];
        AddTarget(flags, source);
        var config = Encoding.UTF8.GetString(await Child.Run("ssh.exe", flags, 8, ct));
        string Get(string key) => Regex.Match(config, @"(?im)^" + key + @"\s+(.+)$").Groups[1].Value.Trim();
        var user = Get("user");
        if (Get("hostname") == "" || Get("port") == "" || user == "") throw new IOException();
        return new(WindowsVault.Key(Get("hostname"), Get("port"), user), user);
    }
}

// Supply exactly one OpenSSH password prompt through a local per-user pipe.
// No credentials in child arguments, environment variables, scripts or files.
public sealed class AskPass : IDisposable
{
    const string Variable = "CODEX_MONITOR_ASK_PIPE";
    readonly string name = "cm-ssh-" + Guid.NewGuid().ToString("N");
    readonly NamedPipeServerStream pipe;
    readonly CancellationTokenSource timeout = new(TimeSpan.FromSeconds(40));
    public AskPass(string key)
    {
        pipe = new(name, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        _ = Provide(key);
    }
    public void Configure(ProcessStartInfo info)
    {
        info.Environment[Variable] = name;
        ConfigureHelper(info);
    }
    internal static void ConfigureHelper(ProcessStartInfo info)
    {
        info.Environment["SSH_ASKPASS"] = Environment.ProcessPath!;
        info.Environment["SSH_ASKPASS_REQUIRE"] = "force";
        info.Environment["DISPLAY"] = "codex-monitor";
    }
    async Task Provide(string key)
    {
        try
        {
            await pipe.WaitForConnectionAsync(timeout.Token);
            var data = WindowsVault.Fetch(key);
            try
            {
                await pipe.WriteAsync(data, timeout.Token);
                await pipe.FlushAsync(timeout.Token);
            }
            finally { CryptographicOperations.ZeroMemory(data); }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or UnauthorizedAccessException or ObjectDisposedException) { }
        finally { pipe.Dispose(); }
    }
    public static bool Handle(string[] args)
    {
        if (HostVerification.Handle(args)) return true;
        var name = Environment.GetEnvironmentVariable(Variable);
        if (name == null || !Regex.IsMatch(name, @"^cm-ssh-[a-f0-9]{32}$")) return false;
        try
        {
            var prompt = string.Join(" ", args);
            if (prompt.Contains("passphrase", StringComparison.OrdinalIgnoreCase) || !prompt.Contains("password", StringComparison.OrdinalIgnoreCase)) { Environment.ExitCode = 1; return true; }
            using var client = new NamedPipeClientStream(".", name, PipeDirection.In, PipeOptions.CurrentUserOnly);
            client.Connect(5000);
            using var output = Console.OpenStandardOutput();
            client.CopyTo(output); output.WriteByte(10); output.Flush();
        }
        catch { Environment.ExitCode = 1; }
        return true;
    }
    public void Dispose() { timeout.Cancel(); pipe.Dispose(); timeout.Dispose(); }
}
