using Microsoft.Win32;
using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace CodexMonitor;
internal sealed record UpdatePlan(Version Version, string Tag, bool Installed)
{
    internal string Asset => Installed ? $"CodexMonitor-Setup-{Version}-win-x64.exe" : $"CodexMonitor-{Version}-win-x64.zip";
    internal static UpdatePlan Create(string tag, string current)
    {
        if (!Regex.IsMatch(tag, @"\A[vV]?\d{1,6}\.\d{1,6}\.\d{1,6}\z") || !Version.TryParse(tag.TrimStart('v', 'V'), out var v) || v <= ProductInfo.Version)
            throw new InvalidDataException();
        bool installed = false;
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\2002WYT.CodexMonitor_is1");
        if (key?.GetValue("InstallLocation") is string dir && Path.IsPathFullyQualified(dir))
            installed = Path.GetFullPath(Path.Combine(dir, "CodexMonitor.exe")).Equals(current, StringComparison.OrdinalIgnoreCase);
        return new(v, tag, installed);
    }
}
internal record SignedFiles(string Package, string Program);
internal static partial class Updates
{
    // SubjectPublicKeyInfo, ECDSA P-256. Only the verification key ships with the application.
    const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEWqdItvAVPDp9q8cmTZ68LtHKmIlM0r56A2T3iV9ObMau59ChtOScQNlo4ODdgCUm37PdgexzepTDET8RcPZEHw==";
    const int PackageLimit = 280 * 1024 * 1024;
    const string Sums = "SHA256SUMS.txt";
    internal static string Folder => Path.Combine(Options.Home, "updates");
    static string Helper => Path.Combine(Folder, "CodexMonitorUpdate.exe");
    static string Package(UpdatePlan plan) => Path.Combine(Folder, plan.Installed ? "install.exe" : "portable.zip");
    internal static SignedFiles Verify(UpdatePlan plan, byte[] input, byte[] signature, string verificationKey = PublicKey)
    {
        if (input.Length > 16384 || signature.Length != 64) throw new CryptographicException();
        using var signer = ECDsa.Create();
        signer.ImportSubjectPublicKeyInfo(Convert.FromBase64String(verificationKey), out _);
        if (!signer.VerifyData(input, signature, HashAlgorithmName.SHA256)) throw new CryptographicException();
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in Encoding.ASCII.GetString(input).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var item = Regex.Match(row, @"\A([a-fA-F0-9]{64})  ([A-Za-z0-9._-]{1,100})\z");
            if (!item.Success || !entries.TryAdd(item.Groups[2].Value, item.Groups[1].Value.ToUpperInvariant())) throw new InvalidDataException();
        }
        return entries.TryGetValue(plan.Asset, out var package) && entries.TryGetValue("CodexMonitor.exe", out var app) ?
            new(package, app) : throw new InvalidDataException();
    }
    internal static bool Trusted(Uri uri) => uri.IsAbsoluteUri && uri.Scheme == "https" && uri.Port == 443 && uri.UserInfo == "" &&
        uri.IdnHost is "github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com" or "github-releases.githubusercontent.com";
    static async Task Download(HttpClient client, Uri url, Stream destination, int maximum, CancellationToken ct, IProgress<int>? progress = null)
    {
        for (int n = 0; n < 5; n++)
        {
            if (!Trusted(url)) throw new InvalidDataException();
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is { } next)
            {
                url = new(url, next); continue;
            }
            response.EnsureSuccessStatusCode();
            var length = response.Content.Headers.ContentLength;
            if (length > maximum) throw new InvalidDataException();
            await using var source = await response.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[65536]; int count = 0, last = -1;
            int read;
            while ((read = await source.ReadAsync(buffer, ct)) > 0)
            {
                count += read; if (count > maximum) throw new InvalidDataException();
                await destination.WriteAsync(buffer.AsMemory(0, read), ct);
                int percent = length > 0 ? (int)(100L * count / length.Value) : 0;
                if (percent != last) { last = percent; progress?.Report(Math.Min(percent, 99)); }
            }
            if (count == 0 || length.HasValue && length != count) throw new InvalidDataException();
            return;
        }
        throw new HttpRequestException();
    }
    static string Hash(Stream input)
    {
        input.Position = 0; string value = Convert.ToHexString(SHA256.HashData(input)); input.Position = 0; return value;
    }
    static string HashFile(string path) { using var file = File.OpenRead(path); return Hash(file); }
    static void CheckFile(string file, string expected)
    {
        if (HashFile(file) != expected) throw new CryptographicException();
    }
    internal static void Unpack(Stream zip, Stream output, string hash)
    {
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read, true);
        var entry = archive.GetEntry("CodexMonitor.exe");
        if (entry == null || entry.Length <= 0 || entry.Length > PackageLimit) throw new InvalidDataException();
        using var src = entry.Open();
        var buffer = new byte[65536]; int read; long count = 0;
        while ((read = src.Read(buffer)) > 0)
        {
            if ((count += read) > entry.Length) throw new InvalidDataException();
            output.Write(buffer, 0, read);
        }
        output.Flush();
        if (count != entry.Length || Hash(output) != hash) throw new CryptographicException();
    }
    static HttpClient Client()
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Codex-Monitor/" + ProductInfo.Version.ToString(3));
        return client;
    }
    internal static async Task Prepare(string tag, IProgress<int> progress, CancellationToken ct)
    {
        var current = Environment.ProcessPath ?? throw new IOException();
        var plan = UpdatePlan.Create(tag, current);
        var root = new Uri(ProductInfo.Releases + "/download/" + plan.Tag + "/");
        Directory.CreateDirectory(Folder);
        using var client = Client();
        using var signed = new MemoryStream();
        using var signature = new MemoryStream();
        await Download(client, new Uri(root, Sums), signed, 16384, ct);
        await Download(client, new Uri(root, Sums + ".sig"), signature, 256, ct);
        var hashes = Verify(plan, signed.ToArray(), signature.ToArray());
        await using (var file = new FileStream(Package(plan), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 65536, true))
        {
            await Download(client, new Uri(root, plan.Asset), file, PackageLimit, ct, progress);
            if (Hash(file) != hashes.Package) throw new CryptographicException();
        }
        await File.WriteAllBytesAsync(Path.Combine(Folder, Sums), signed.ToArray(), ct);
        await File.WriteAllBytesAsync(Path.Combine(Folder, Sums + ".sig"), signature.ToArray(), ct);
        ct.ThrowIfCancellationRequested();
        progress.Report(100);
        await Launch(plan, ct);
    }
    static async Task Launch(UpdatePlan plan, CancellationToken ct)
    {
        string current = Environment.ProcessPath ?? throw new IOException();
        // Verify write access before closing the user's window.
        string target = Path.GetDirectoryName(current)!;
        using (var check = new FileStream(Path.Combine(target, ".update-" + Guid.NewGuid().ToString("N")), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
        File.Copy(current, Helper, true);
        CheckFile(Helper, HashFile(current));
        var nonce = Guid.NewGuid().ToString("N");
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\CodexMonitorUpdate-" + nonce);
        ct.ThrowIfCancellationRequested();
        var process = new ProcessStartInfo(Helper) { UseShellExecute = false, WorkingDirectory = Folder, CreateNoWindow = true };
        process.ArgumentList.Add("--apply-update");
        process.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        process.ArgumentList.Add(plan.Tag);
        process.ArgumentList.Add(nonce);
        using var worker = Process.Start(process) ?? throw new IOException();
        var watch = Stopwatch.StartNew();
        while (!ready.WaitOne(0))
        {
            if (worker.HasExited || watch.Elapsed.TotalSeconds > 30) throw new IOException();
            await Task.Delay(80, ct);
        }
    }
}
