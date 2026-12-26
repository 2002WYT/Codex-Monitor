using CodexMonitor;

partial class Test
{
    static void HostKeyChecks()
    {
        const string unknown = "No ED25519 host key is known for [login.example.org]:2222 and you have requested strict checking.\r\nHost key verification failed.\r\n";
        Check(SshKeyException.FromError(unknown)?.Reason == KeyFailure.Unknown, "OpenSSH first connection is eligible for verification");
        foreach (string warning in new[] { "REMOTE HOST IDENTIFICATION HAS CHANGED!", "WARNING: REVOKED HOST KEY DETECTED!",
            "POSSIBLE DNS SPOOFING DETECTED!", "Offending ED25519 key in known_hosts:1" })
        {
            var error = SshKeyException.FromError(warning + "\n" + unknown);
            Check(error?.Reason == KeyFailure.Changed && Collector.Error(error) == Locale.Text("hostKeyChanged"),
                "key conflict takes precedence over first use: " + warning);
        }
        Check(SshKeyException.FromError("Host key verification failed.")?.Reason == KeyFailure.Failed &&
            SshKeyException.FromError("Permission denied") == null, "unknown errors and authentication failures cannot prompt for trust");
        Check(SshKeyException.FromError("Failed to add the host to the list of known hosts")?.Reason == KeyFailure.WriteFailed,
            "known hosts write failure is distinct");

        const string hash = "SHA256:ZMwHfWuNtis4jUmEJk8NDr7pHA1IoIV5yF6CmaB0Mew";
        const string prompt = "The authenticity of host '[login.example.org]:2222 ([192.0.2.1]:2222)' can't be established.\r\n" +
            "ED25519 key fingerprint is " + hash + ".\r\nThis key is not known by any other names.\r\n" +
            "Are you sure you want to continue connecting (yes/no/[fingerprint])? ";
        var challenge = HostChallenge.Parse(prompt);
        Check(challenge == new HostChallenge("[login.example.org]:2222 ([192.0.2.1]:2222)", "ED25519", hash), "exact fingerprint, hostname, IP and port");
        Check(HostChallenge.Parse(prompt.Replace("[login.example.org]:2222", "[192.0.2.1]:2222"))?.Endpoint == "[192.0.2.1]:2222", "avoid duplicate numeric host");
        Check(HostChallenge.Parse(prompt.Replace("[192.0.2.1]:2222", "<no hostip for proxy command>"))?.Endpoint == "[login.example.org]:2222", "proxied host identity");
        Check(HostChallenge.Parse(prompt.Replace("[192.0.2.1]", "[2001:db8::1]").Replace("ED25519", "ECDSA"))?.Algorithm == "ECDSA", "IPv6 and ECDSA prompt");
        Check(new[] { "account password:", "continue? (yes/no)", prompt.Replace(hash, "SHA256:short"), prompt + "password:",
            "password: " + prompt, prompt.Replace(hash, "MD5:11:22"), prompt.Replace("ED25519", "ED\n25519") }
            .All(x => HostChallenge.Parse(x) == null), "malformed and unrelated SSH questions rejected");
        var source = new ClusterProfile("Example", "login.example.org", "user", 2222, "absent.key", true).Connection();
        var probe = HostVerification.Probe(source);
        var args = probe.ArgumentList;
        Check(args.Contains("-N") && args.Contains("PreferredAuthentications=none") && args.Contains("PasswordAuthentication=no") &&
            args.Contains("PubkeyAuthentication=no") && args.Contains("IdentityAgent=none") && args.Contains("ClearAllForwardings=yes") &&
            args.Contains("KbdInteractiveAuthentication=no") && args.Contains("StrictHostKeyChecking=ask") && args.Contains("UpdateHostKeys=no") &&
            !args.Contains("-i") && args[^1] == source.Host && args.Contains("2222") && !probe.Environment.ContainsKey("CODEX_MONITOR_ASK_PIPE"),
            "dedicated host verification handshake cannot use account credentials");
    }
}
