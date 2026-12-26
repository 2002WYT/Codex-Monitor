using CodexMonitor;
using System.Diagnostics;
using System.Text;
using System.IO;
using System.Text.Json;
partial class Test
{
    // Explicit integration test only. The temporary file has one owner, one path, and a finite lifetime.
    const string Fixture = """
import tempfile,os,sys,select
directory=tempfile.mkdtemp(prefix=".cm-check-",dir=os.path.expanduser("~"))
try:
    with tempfile.NamedTemporaryFile(mode="wb",dir=directory,prefix="rollout-",suffix=".jsonl") as f:
        print(directory,flush=True)
        for i in range(2):
            if not select.select([sys.stdin],[],[],75)[0]: break
            data=sys.stdin.buffer.readline(32768)
            if not data: break
            f.write(data)
            f.flush()
            print("written",flush=True)
        select.select([sys.stdin],[],[],75)
finally:
    os.rmdir(directory)
    print("clean",flush=True)
""";
    static async Task<int> RoundTrip(string alias, bool output = false)
    {
        if (!SshLogin.Aliases().Contains(alias)) return 2;
        var s = new Source { Host = alias, Type = "SSH", Root = "~/.codex/sessions" };
        using var time = new CancellationTokenSource(TimeSpan.FromSeconds(60)); var ct = time.Token;
        var login = await SshLogin.Resolve(s, ct);
        var fixture = output ? Fixture.Replace(".jsonl", ".out").Replace("print(directory,flush=True)", "print(f.name,flush=True)") : Fixture;
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe"))
        { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardInputEncoding = new UTF8Encoding(false), CreateNoWindow = true, UseShellExecute = false };
        using var helper = new AskPass(login.Key);
        helper.Configure(info);
        foreach (var a in new[] { "-T", "-o", "StrictHostKeyChecking=yes", "-o", "LogLevel=ERROR", "-o", "ForwardAgent=no", "-o", "UpdateHostKeys=no", "-o", "NumberOfPasswordPrompts=1", "-o", "ClearAllForwardings=yes", "-o", "PreferredAuthentications=password", "-o", "ConnectTimeout=8", alias, "python3 -u -c '" + fixture.Replace("\r\n", "\n") + "'" }) info.ArgumentList.Add(a);
        using var proc = Process.Start(info)!; var err = proc.StandardError.ReadToEndAsync();
        int code = 1;
        try
        {
            var tmp = await proc.StandardOutput.ReadLineAsync(ct);
            if (tmp == null || !tmp.StartsWith('/') || !tmp.Contains("/.cm-check-")) throw new IOException();
            s.Root = tmp;
            Log("PASS isolated server-side test directory and single temporary file");
            async Task Append(string data)
            {
                await proc.StandardInput.WriteAsync(data.AsMemory(), ct); await proc.StandardInput.FlushAsync(ct);
                if (await proc.StandardOutput.ReadLineAsync(ct) != "written") throw new IOException();
            }
            if (output)
            {
                using var reader = new Remote(s);
                string marker = ""; long offset = 0;
                foreach (string row in new[] { "迭代 1\n", "迭代 2\n" })
                {
                    await Append(row);
                    var packet = await reader.Tail(tmp, marker, offset, ct);
                    int end = Array.IndexOf(packet, (byte)10);
                    var fields = Encoding.ASCII.GetString(packet, 0, end).Split(' ');
                    if (Encoding.UTF8.GetString(packet[(end + 1)..]) != row || long.Parse(fields[1]) != offset) throw new InvalidDataException();
                    marker = fields[0]; offset = long.Parse(fields[2]);
                }
                Log("PASS live SSH tail reads only new UTF-8 bytes");
                code = 0;
            }
            else
            {
                using var db = new IndexDb(":memory:"); var state = new Correlator();
                await Append(Call("case", "echo TEST_SSH_01"));
                using (var first = new Remote(s))
                {
                    var reader = new Collector(s, first, db, state, 90);
                    await reader.Scan(ct);
                    if (state.Snapshot().Single().Status != Phase.Sent) throw new InvalidDataException();
                    Log("PASS real SSH enumeration and first range read");
                }
                var text = "中文输出  " + new string('x', 400) + "  END_TEST";
                await Append(Out("case", new { output = text, exit_code = 0 }));
                using (var again = new Remote(s))
                {
                    var reader = new Collector(s, again, db, state, 90);
                    await reader.Scan(ct); await reader.Scan(ct);
                    var job = state.Snapshot().Single();
                    var body = await job.Load(l => again.Read(l.Path, l.Position, l.Size, ct));
                    if (job.Exit != 0 || body.Text != text || body.Incomplete || job.Parts.Count != 1 || job.Route.Host != s.Label) throw new InvalidDataException();
                    Log("PASS fresh SSH connection, offset resume, duplicate suppression, status, UTF-8, lazy output");
                    code = 0;
                }
            }
        }
        catch (Exception e) { Log("FAIL " + e.GetType().Name); }
        finally
        {
            try
            {
                proc.StandardInput.Close();
                if (await proc.StandardOutput.ReadLineAsync(CancellationToken.None).AsTask().WaitAsync(TimeSpan.FromSeconds(10)) == "clean") Log("PASS single temporary file closed and empty directory removed");
                else code = 1;
            }
            catch { code = 1; }
        }
        return code;
    }
}
