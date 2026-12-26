# Build and verify Codex Monitor

Use Windows 10 or 11 x64 and the .NET SDK pinned in `global.json`. The app uses WPF and the SQLite library shipped with Windows. Run these commands from the repository root.

## First build

The repository defaults to the local NuGet cache. Restore the pinned runtime packs from a trusted source on a fresh development machine.

```powershell
dotnet restore src/CodexMonitor.csproj -r win-x64 -p:SelfContained=true --locked-mode --source https://api.nuget.org/v3/index.json
.\build.cmd
.\test.cmd
py tests\worker_checks.py
```

`build.cmd` publishes the self-contained `Windows\CodexMonitor.exe`. Close any copy running from that directory before rebuilding. `dev.cmd` launches a development build. Rebuild after source changes so that desktop tests exercise the updated executable.

## Local verification

Run the desktop checks in an interactive Windows session. The default suite does not connect to SSH servers or start stopped WSL distributions.

| Entry point | Coverage |
| --- | --- |
| `dotnet run --project tests -c Release` | Parsing, correlation, parallel output, deduplication, resume, privacy, activity expiration, panels, discovery, scheduler state and updater checks |
| `dotnet run --project tests -c Release -- --clipboard` | Unicode, long text, redaction, request ordering, simulated contention and an actual Windows clipboard lock. The test does not inspect or replace clipboard data. |
| `dotnet run --project tests -c Release -- --editor` | Real server editor controls, keyboard commands, context menus, undo, failure handling and clipboard contention using a private transfer buffer |
| `--check-demo` | Synthetic command replay, inline expansion, selection, shortcuts, details, history, Slurm, graphs and detached windows |
| `--check-ui` | Preferences, menus, appearance, disconnection and local performance sampling |
| `--check-frames` | Rounded frames, resize borders, maximize and restore, compact panels and fallback window regions |
| `--check-locales` | Default language, fallback, catalog parity, formatting, live changes through the picker, narrow windows and retained Slurm selection |
| `--check-stress` | 100,000 synthetic lines, list virtualization, successive updates and automatic panel lifetime |
| `--check-terminal` | Flushed PETSc samples, same-file rewrites, iteration resets and 18,000 lines in a burst |
| `py tests\worker_checks.py` | Python probe with simulated scheduler commands and a controlled clock. Only the Python 3 standard library is required. |

Pass desktop flags to `Windows\CodexMonitor.exe`. Use `Start-Process -Wait -PassThru` to collect the exit code in PowerShell. The suite writes reports under `evidence` and isolated replay files under `%LOCALAPPDATA%\CodexMonitor\replay`. The [Windows CI template](ci/windows.yml) describes the build and test sequence.

For a separate performance run, use `--check-budget`. The test harness supports `--sample-local` and `--measure <process-id> 30` for a 30-second CPU, memory and driver-reported GPU sample.

## Translation changes

- Keep keys identical across the JSON files in [src/Locales](src/Locales). Use UTF-8 and preserve numbered formatting arguments. All languages are embedded in the single executable.
- Use `L("key")` for labels and `L("key", value)` for formatted text. Keep paths, user input, logs, identifiers and scheduler values independent of display labels.
- Test language changes with other windows open. Check the report and screenshots under `evidence/languages`. Pay attention to narrow windows and longer translations.

## Optional remote checks

Only run these against an explicitly authorized host. Use trusted OpenSSH aliases and existing login credentials. Keep test reports private.

- The test harness accepts `--remote-check <alias>` to check the default session folder. Exit code 3 means login succeeded but the folder was missing.
- `--sample-remote <alias>` and `--sample-nodes <alias>` read aggregate server or compute inventory data.
- `Windows\CodexMonitor.exe --check-remote-ui <alias>` connects, queries jobs and nodes, disconnects using the stop control and checks that the local SSH process exits.
- `--remote-roundtrip <alias>` and `--remote-tail <alias>` require separate permission to write a temporary test file in the remote user’s home directory. They use synthetic data and clean up their own test file and empty directory. Check for remnants after an unexpected interruption. These checks are excluded from the default suite.

## Release process

1. Update the version in `src/CodexMonitor.csproj`. Build and run the full test suite.
2. Install Inno Setup 7 with the language files listed in [Monitor.iss](installer/Monitor.iss). Set `ISCC` to the compiler path if necessary. Run `build-installer.cmd` against the same executable.
3. In PowerShell 7.2 or later, run `.\scripts\Package-Release.ps1` to create the portable ZIP and `SHA256SUMS.txt`, including the extracted executable hash. Only the release maintainer should use `-Sign` with the existing signing key.
4. Match the Git tag to the application version. Publish the installer, ZIP, `SHA256SUMS.txt` and `SHA256SUMS.txt.sig` together. Verify the public release using `dotnet run --project tests -c Release -- --published-release` and `Windows\CodexMonitor.exe --check-update`. Both checks explicitly contact GitHub.

Keep signing keys and recovery material outside the repository. Independent forks must change the repository, application identity and trusted public key before distributing their own builds. Existing users trust the previously embedded public key.

See [SECURITY.md](SECURITY.md) before sharing logs or screenshots.
