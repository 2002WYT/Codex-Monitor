using System.Diagnostics;
using System.IO.Pipes;

namespace CodexMonitor;

internal enum KeyFailure { Unknown, Changed, Cancelled, WriteFailed, Failed }

public class SshKeyException : IOException
{
    internal KeyFailure Reason { get; }
    public SshKeyException() : this(KeyFailure.Failed) { }
    internal SshKeyException(KeyFailure reason) => Reason = reason;

    internal static SshKeyException? FromError(string error)
    {
        if (error.Contains("IDENTIFICATION HAS CHANGED") || error.Contains("HOST KEY HAS BEEN REVOKED") || error.Contains("REVOKED HOST KEY") ||
            error.Contains("POSSIBLE DNS SPOOFING") || error.Contains("has changed and you have requested") ||
            Regex.IsMatch(error, @"(?m)^Offending [^\r\n]*key in "))
            return new(KeyFailure.Changed);
        if (error.Contains("Failed to add the host to the list of known hosts")) return new(KeyFailure.WriteFailed);
        if (!error.Contains("Host key verification failed")) return null;
        return new(Regex.IsMatch(error, @"(?m)^No [A-Za-z0-9@._+-]+ host key is known for [^\r\n]+ and you have requested strict checking\.\r?$")
            ? KeyFailure.Unknown : KeyFailure.Failed);
    }
}

internal sealed record HostChallenge(string Endpoint, string Algorithm, string Fingerprint)
{
    // Only OpenSSH's first-use question qualifies. Never interpret a password,
    // key replacement, DNS conflict, or unrelated yes/no question as consent.
    internal static HostChallenge? Parse(string prompt)
    {
        if (prompt.Length > 16384) return null;
        var match = Regex.Match(prompt.Replace("\r\n", "\n").Replace(" (<no hostip for proxy command>)' can't be established.", "' can't be established."),
            @"\AThe authenticity of host '([\w.:%\[\]()-]+(?: \([\w.:%\[\]-]+\))?)' can't be established\.\n" +
            @"([A-Za-z0-9@._+-]{1,64}) key fingerprint is (SHA256:[a-zA-Z0-9+/]{43})\.\n");
        if (!match.Success || !Regex.IsMatch(prompt, @"(?m)^Are you sure you want to continue connecting \(yes/no(?:/\[fingerprint\])?\)\?\s*\z")) return null;
        var endpoint = match.Groups[1].Value;
        var address = endpoint.Split(" (");
        if (address.Length == 2 && address[1] == address[0] + ")") endpoint = address[0];
        return new(endpoint, match.Groups[2].Value, match.Groups[3].Value);
    }
}

internal static class HostVerification
{
    const string Variable = "CODEX_MONITOR_HOST_PIPE";
    static readonly Dictionary<(string Host, int Port, string User), Task> pending = [];

    internal static async Task Verify(Source source, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (Application.Current == null) throw new SshKeyException();
        var target = (source.Host, source.Port, source.User);
        Task check;
        bool ownsPrompt;
        lock (pending)
        {
            ownsPrompt = !pending.TryGetValue(target, out check!);
            if (ownsPrompt) pending[target] = check = Ask(Probe(source), source.ServerName, ct);
        }
        if (!ownsPrompt)
        {
            try { await check.WaitAsync(ct); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new SshKeyException(KeyFailure.Cancelled); }
            return;
        }
        try { await check; }
        finally { lock (pending) pending.Remove(target); }
    }

    // A separate, credential-free handshake lets OpenSSH choose and persist the
    // exact key it presented, including aliases, custom ports and hashed files.
    // The normal authenticated worker always runs with strict checking enabled.
    internal static ProcessStartInfo Probe(Source source)
    {
        List<string> args = ["-T", "-N", "-o", "StrictHostKeyChecking=ask", "-o", "FingerprintHash=sha256",
            "-o", "BatchMode=no", "-o", "LogLevel=ERROR", "-o", "ConnectTimeout=8", "-o", "ConnectionAttempts=1",
            "-o", "PreferredAuthentications=none", "-o", "PasswordAuthentication=no", "-o", "PubkeyAuthentication=no",
            "-o", "KbdInteractiveAuthentication=no", "-o", "IdentityAgent=none", "-o", "ForwardAgent=no",
            "-o", "ControlPath=none", "-o", "ClearAllForwardings=yes", "-o", "UpdateHostKeys=no", "-o", "PermitLocalCommand=no"];
        SshLogin.AddTarget(args, source with { IdentityFile = "" });
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardError = true, RedirectStandardOutput = true
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        AskPass.ConfigureHelper(info);
        return info;
    }

    internal static async Task Ask(ProcessStartInfo info, string nameForDisplay, CancellationToken ct)
    {
        var name = "cm-host-" + Guid.NewGuid().ToString("N");
        using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
        info.Environment[Variable] = name;
        using var process = Process.Start(info) ?? throw new SshKeyException();
        process.StandardInput.Close();
        var errors = process.StandardError.ReadToEndAsync();
        var exited = process.WaitForExitAsync();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var token = timeout.Token;
        try
        {
            var connected = pipe.WaitForConnectionAsync(token);
            if (await Task.WhenAny(connected, exited) == connected)
            {
                await connected;
                using var input = new StreamReader(pipe, leaveOpen: true);
                var line = await input.ReadLineAsync(token);
                if (line == null || HostChallenge.Parse(JsonSerializer.Deserialize<string>(line) ?? "") is not { } challenge)
                    throw new SshKeyException();
                // Reading the fingerprint must not use up the worker's request timeout.
                timeout.CancelAfter(Timeout.Infinite);
                if (!await HostKeyDialog.Confirm(nameForDisplay, challenge, ct))
                    throw new SshKeyException(KeyFailure.Cancelled);
                ct.ThrowIfCancellationRequested();
                timeout.CancelAfter(TimeSpan.FromSeconds(12));
                await pipe.WriteAsync(new byte[] { 1 }, token);
                await pipe.FlushAsync(token);
            }
            await exited.WaitAsync(token);
            var error = await errors.WaitAsync(token);
            if (SshKeyException.FromError(error) is { } failure) throw failure;
            // Authentication is intentionally disabled. Only a fresh strict
            // connection can establish that the saved key is valid.
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is not SshKeyException &&
            ex is (IOException or OperationCanceledException or JsonException)) { throw new SshKeyException(); }
        finally
        {
            timeout.Cancel();
            try { if (!process.HasExited) process.Kill(true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }

    // Invoked by ssh.exe via SSH_ASKPASS. This helper never opens the password pipe.
    internal static bool Handle(string[] args)
    {
        var name = Environment.GetEnvironmentVariable(Variable);
        if (name == null || !Regex.IsMatch(name, @"\Acm-host-[a-f0-9]{32}\z")) return false;
        Environment.ExitCode = 1;
        try
        {
            var prompt = string.Join(" ", args);
            if (HostChallenge.Parse(prompt) == null) return true;
            using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            client.Connect(5000);
            using var writer = new StreamWriter(client, new UTF8Encoding(false), leaveOpen: true);
            writer.WriteLine(JsonSerializer.Serialize(prompt));
            writer.Flush();
            if (client.ReadByte() != 1) return true;
            using var output = Console.OpenStandardOutput();
            output.Write("yes\n"u8);
            output.Flush();
            Environment.ExitCode = 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException) { }
        return true;
    }
}
