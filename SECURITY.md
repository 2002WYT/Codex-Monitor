# Security and privacy

Use only directories, servers and accounts you are authorized to access. Codex Monitor starts with a local source. It reads tool events and skips chat and reasoning records. It does not execute logged commands, record global keystrokes, send telemetry or expose a public listener.

## Report a problem

Use GitHub’s private vulnerability reporting channel when available. If it is unavailable, request a private contact first. Public issues should contain only the version, reproduction steps and synthetic examples. Never attach real credentials, hostnames, session logs, database files or unreviewed screenshots.

## SSH and credentials

- The authenticated worker uses Windows OpenSSH with strict host-key verification. Agent forwarding and port forwarding are disabled. Use a trusted OpenSSH configuration.
- For an unknown host, a separate OpenSSH handshake requests confirmation without offering account passwords or private keys. Verify the SHA256 fingerprint with your administrator before accepting. OpenSSH saves the approved key in its configured known-hosts file. The worker retries once with strict verification. Changed or revoked keys block the connection and cannot be replaced in the dialog.
- Choosing an SSH private key in a server profile stores the file path in local settings. Windows OpenSSH reads the file. A key-only profile skips saved passwords. When both fields are supplied, the client offers public-key authentication first, then password authentication if requested. The account password is never used as the private key passphrase. A key with a passphrase must already be available to the agent. Removing the profile leaves the key file untouched.
- Password login is optional. Saved entries live in Windows Credential Manager under `CodexMonitor/SSH/`, scoped to the resolved host, port and account. A temporary current-user named pipe supplies a single password to the OpenSSH askpass helper. The password is kept out of command arguments, configuration, environment variables and exports.
- Software running as the same Windows user may be able to access saved credentials. Use separate accounts on shared machines. After a password change, update the saved login through **Manage credentials**. Removing a data source leaves saved credentials intact. Remove them explicitly in the app or Windows Credential Manager.
- Connecting a server, testing a source, enabling remote collection and following a remote file initiate network requests. Opening a panel for events already recorded locally requires no additional SSH connection.

## Slurm and remote logs

Job queries target the signed-in account. Inventory uses the nodes and partition capacity visible through the scheduler. The remote probe reads aggregate login-node metrics and visible NVIDIA devices on demand. It never submits, modifies or cancels jobs. Queue and resource samples remain in memory.

Remote output paths are passed as data. The file reader accepts regular files owned by the connected account with supported log extensions. Only point the terminal at files appropriate for display.

## Local files and redaction

`%LOCALAPPDATA%\CodexMonitor` stores unencrypted settings, an SQLite index and optional test data. The index contains paths, offsets, identifiers, times and short redacted previews. Reading additional output can require the original files.

Common tokens, password arguments, authorization headers, private-key blocks and credentials in URLs are masked. Command copies and exports also apply redaction. Ordinary editable fields transfer the selected text verbatim. Masked password fields do not expose copy or cut. Custom formats, split secrets and identifying paths can remain visible. Review every export, copied excerpt and screenshot before sharing.

## Releases and updates

- Update checks run on request. GitHub receives the usual request metadata, which may include an IP address and app version. No session data, machine inventory or login credentials are included.
- **Update and restart** downloads the manifest, signature and matching distribution from the project’s GitHub release and approved asset hosts. The app verifies the ECDSA P-256 signature and SHA-256 hashes, limits download size and checks the extracted executable. A failed verification stops installation.
- The helper waits for the old process to exit, updates the existing location and attempts to restart the app. It attempts rollback if installation fails or the new version exits immediately. File locks, power loss or disk problems can still require manual reinstallation.
- The signed checksum list is used by existing installations. The installer and application currently have no Windows Authenticode signature. Obtain the first download from [GitHub Releases](https://github.com/2002WYT/Codex-Monitor/releases).
- Uninstalling preserves personal settings, the local index, Codex logs and saved Windows credentials.
