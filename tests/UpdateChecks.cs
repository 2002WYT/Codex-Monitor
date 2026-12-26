using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using CodexMonitor;

partial class Test
{
    static void UpdateChecks()
    {
        static bool Reject(Action action)
        {
            try { action(); return false; }
            catch (Exception e) when (e is InvalidDataException or CryptographicException) { return true; }
        }
        var installed = new Version(1, 5, 0);
        Check(ProductInfo.FromRedirect(new Uri(ProductInfo.Releases + "/tag/v1.5.1"), installed) is { Newer: true, Tag: "v1.5.1" }, "public latest release redirect handles shared API limits");
        Check(ProductInfo.FromRedirect(new Uri("/" + ProductInfo.Slug + "/releases/tag/v1.5.0", UriKind.Relative), installed) is { Newer: false }, "relative release link for current version");
        Check(ProductInfo.FromRedirect(new Uri("https://github.com/other/project/releases/tag/v9.9.9"), installed) == null &&
            ProductInfo.FromRedirect(new Uri(ProductInfo.Releases + "/tag/v9.9.9/archive"), installed) == null, "releases cannot redirect to another project or a nested URL");
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string key = Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
        var plan = new UpdatePlan(new Version(1, 6, 0), "v1.6.0", false);
        using var zip = new MemoryStream();
        var content = Encoding.UTF8.GetBytes("A safe synthetic payload");
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, true))
        {
            using (var member = archive.CreateEntry("CodexMonitor.exe").Open()) member.Write(content);
            using (var unexpected = archive.CreateEntry("../outside").Open()) unexpected.WriteByte(1);
        }
        string Hash(byte[] value) => Convert.ToHexString(SHA256.HashData(value));
        var sums = Encoding.ASCII.GetBytes($"{Hash(zip.ToArray())}  {plan.Asset}\n{Hash(content)}  CodexMonitor.exe\n");
        var sig = signer.SignData(sums, HashAlgorithmName.SHA256);
        var signed = Updates.Verify(plan, sums, sig, key);
        Check(signed.Program == Hash(content) && signed.Package == Hash(zip.ToArray()), "verify package and contained executable against signed manifest");
        var tampered = sums.ToArray(); tampered[0] ^= 1;
        Check(Reject(() => Updates.Verify(plan, tampered, sig, key)) && Reject(() => Updates.Verify(plan, sums, sig)), "reject modified or untrusted update signing keys");
        Check(Reject(() => Updates.Verify(plan with { Installed = true }, sums, sig, key)), "signed manifest must match chosen asset");
        using var target = new MemoryStream();
        Updates.Unpack(zip, target, signed.Program);
        Check(target.ToArray().SequenceEqual(content), "portable update extracts just one named file to a fixed destination");
        Check(Reject(() => Updates.Unpack(zip, new MemoryStream(), new string('0', 64))), "reject unexpected executable content");
        Check(Updates.Trusted(new Uri("https://release-assets.githubusercontent.com/file")) && !Updates.Trusted(new Uri("http://github.com/a")) && !Updates.Trusted(new Uri("https://github.com.invalid/a")) && !Updates.Trusted(new Uri("https://test@github.com/a")), "update transport restricts redirects, HTTPS and hosts");
        Check(Reject(() => UpdatePlan.Create("v1.0.0", "app.exe")) && Reject(() => UpdatePlan.Create("../unsafe", "app.exe")), "update refuses downgrade and malformed release tag");
    }
}
