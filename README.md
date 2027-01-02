<img src="docs/icon.png" width="64" alt="Codex Monitor">

# Codex Monitor

**English** · [简体中文](README.zh-CN.md) · [Download for Windows](https://github.com/2002WYT/Codex-Monitor/releases/latest) · [What's new](CHANGELOG.md)

Watch Codex commands, follow Slurm jobs and check local performance in a Windows desktop app. Start with a single Windows panel. WSL distributions and SSH hosts appear alongside it as Codex uses them.

**Slurm and Performance work without Codex.** Connect to a cluster over SSH to see your queue, job steps and compute nodes. The app is read-only and can’t submit or cancel jobs.

![Commands grouped by Windows, WSL and SSH host in demo mode](docs/demo.png)

## Get started

Download one of the Windows 10 or 11 x64 builds from [GitHub Releases](https://github.com/2002WYT/Codex-Monitor/releases/latest).

| Download | How to run |
| --- | --- |
| `CodexMonitor-Setup-…-win-x64.exe` | Run the per-user installer. Open **Codex Monitor** from Start. A desktop shortcut is optional. |
| `CodexMonitor-…-win-x64.zip` | Extract the archive to a writable folder and double-click `CodexMonitor.exe`. |
| Source code | [Build from source](CONTRIBUTING.md) with the .NET 8 SDK on Windows. |

Both builds include the .NET desktop runtime. They use the SQLite library supplied with Windows. The app and installer do not have an Authenticode signature. Each release includes `SHA256SUMS.txt` with hashes for the installer, ZIP and extracted executable.

On first launch, choose what you want to monitor.

- **Codex** — Run a command such as `Get-Date` through Codex. If the Monitor stays empty, choose **View → Find Codex** and select your `.codex` or `sessions` folder. The default is `CODEX_HOME\sessions` or `%USERPROFILE%\.codex\sessions`.
- **Slurm** — Open **Slurm jobs → Add server**, save a host and select it in the sidebar. See [cluster requirements](#slurm-over-ssh).
- **This PC** — Open **Performance**. Choose a graph to see individual processors, memory, disk volumes, network adapters or GPUs.
- **Sample data** — Open **View → Demo mode** to explore the interface with synthetic records. Demo servers make no connections. Previously enabled data sources keep collecting in the background.

Choose a start page in **Settings → General**. Use **Ctrl+,** to open Settings from the main window.

## Languages

The app starts in English. Open **Settings → General → Language**, choose a language and select **Save settings**. The change applies to open windows and is saved for the next launch. The installer has a separate language picker.

English · 简体中文 · 繁體中文 · 日本語 · 한국어 · Deutsch · Français · Español

Commands, file paths, hostnames and original log output keep their source text. Native Windows file pickers follow the system language.

![General settings, language and panel preferences](docs/settings.png)

## Commands and history

Expand a row with its chevron. Click the command once to highlight it and again to open a separate detail window. Technical details include the exit code, session, turn and execution route. If the route is wrong, correct it locally in that window.

| Action | Shortcut |
| --- | --- |
| Search commands, output or folders | Ctrl+F |
| Copy the selected command | Ctrl+C |
| Copy its available output | Ctrl+Shift+C |
| Find a server panel | Ctrl+K |
| Choose a WSL distribution | Ctrl+Shift+W |
| Open font settings | Ctrl+T |
| Adjust font size | Ctrl+plus / Ctrl+minus or Ctrl+wheel over a panel |
| Restore the default size | Ctrl+0 |
| Refresh the selected Slurm server | F5 |
| Clear the selection or go back | Esc |

The copy buttons and shortcuts redact common credentials and retry briefly if another application holds the clipboard. New copy requests take precedence over pending ones. In text fields, Ctrl+X, Ctrl+C, Ctrl+V and the context menu share the same retry behavior. Cut removes the selection only after a successful write. Successful transfers are silent. Masked password fields support paste and select all only.

![Expanded command and selected row](docs/inline.png)

The monitor shows eight recent commands per panel by default. Running commands and recent results remain visible. Change the range under **Settings → Command list**. Search ignores the compact range. **History** covers the full retention period, with filters for environment, status, project, session and inclusive dates (`yyyy-MM-dd`). Export filtered records as redacted JSON or text.

Select **All** to see every retained command for the panel. When consecutive scripts share long setup lines, the row starts with an ellipsis and shows the differing lines. Expand the row to read the full script.

### Offline command explanations

Hover over a command to read its explanation. Under **Settings → Command list → Command explanations**, choose **Always show** to put descriptions under commands or use the switch to disable them. The initial setting is **On hover**. This setting is independent of command importance.

Expand a command or open its details and select **Explain steps** to inspect a sequence. For example, `ssh gpu01 "./stencil --size 4096 --verify"` identifies an SSH launch of a program in the remote working directory, a size argument of 4096 and a verification flag. The flag alone cannot confirm that verification passed.

![Localized descriptions in the demo with inline explanations and importance enabled](docs/explanations.png)

The built-in rules cover PowerShell, shell pipelines, WSL and SSH, Git, common compilers, language runtimes, build and package managers, containers, database clients, and Slurm, MPI and PETSc options. An executable can be identified by its path regardless of its implementation language. The reader does not execute commands, open referenced scripts, send text to a service or use a model. Explanations use the eight interface languages.

These descriptions summarize recognized syntax. They cannot establish program intent, the contents of an executable, variable values or which conditional branches ran. A partial description may omit operations. Unknown commands keep their original text. Review the command and its actual status, especially before acting on any warning.

### Command importance

Command importance is off by default. Under [Settings → Command list](docs/list-settings.png), turn on **Show command importance** and save. The preview updates as you switch it on or off.

Use the flag beside **View** to filter the monitor and history by importance. Hover over a command’s label to see the reason for its level. Turning the feature off removes the labels and flag and clears the level filter. Collection and retention are unchanged.

| Label | Level | Examples |
| --- | --- | --- |
| Amber | High | Failures, approval requests, denied commands, Slurm job control, deletion and publication |
| Blue | Medium | Builds, tests, scripts and unrecognized operations |
| Gray | Low | Routine queries such as `git status`, `squeue` and `Get-Date` |

These are display heuristics. Check the command and its separate execution status before acting.

Scroll up to pause following while collection continues. Pin, detach or maximize panels independently. The **View** menu switches between environment, host, project, session and timeline. Up to four panels fit on a page. Detached windows remember their position, support always-on-top and can switch to compact mode.

### Interpreting activity

The monitor reads Codex’s structured `CommandExecution` items, including individual processes launched from saved Code Mode helpers. Distinct execution IDs stay separate even for identical commands. The first launch after upgrading from 1.6.3 or earlier rescans available logs to recover previously missed items. Older logs without structured executions use the available tool calls and results. Scripts in logs are never executed.

The monitor reads tool events in Codex session logs. Commands run in unrelated terminals do not appear. A command with no recent evidence of activity becomes unknown after five minutes and stops counting as running. Later events can update it. A turn ending is not proof that every process exited.

Live updates depend on what the source writes. A process that flushes once at exit yields a single result. Long content is loaded from the original file on demand. If the source has rotated, changed or disconnected, the monitor may have only its indexed summary. Merged output stays merged.

## WSL and SSH panels

When Codex launches a command through `wsl.exe` or `ssh`, the local log usually provides enough information to route it. The monitor groups nested commands by the final target and shows the route in Details. Opening a panel does not initiate an SSH connection or start a stopped distribution.

Use **View → Server list** to search OpenSSH aliases, recent targets and configured sources. Enter opens a panel. Shift+Enter opens it in a separate window. Use the star to keep a favorite at the top. Automatic panels stay open by default. Set a delay in **Settings → General** or close one with its × button.

If Codex itself runs remotely, configure a separate source in **Settings → Add source**.

| Source | Configuration |
| --- | --- |
| WSL distribution | Choose a running distribution and its actual Linux home, for example `\\wsl.localhost\Ubuntu\home\example\.codex\sessions`. |
| SSH server | Select a trusted OpenSSH alias or host. Use `~/.codex/sessions` or your custom directory. Test the connection, enable the source and save. |

The app correlates interactive SSH input and output when the log supplies matching session and call identifiers. It cannot infer the exit code of an individual interactive input from the exit code of the SSH process.

## Slurm over SSH

Use Windows OpenSSH and an authorized Linux account with Python 3. Scheduler commands must be available in a noninteractive SSH session. Use an existing OpenSSH alias, key or agent, or save a password in Windows Credential Manager.

When you select a new server, compare the SHA256 fingerprint in **Verify SSH host key** with the one from your administrator. If they match, choose **Trust and connect**. Windows OpenSSH saves the key and the connection continues. **Cancel** leaves the key unsaved. If a known key changes or is revoked, the app blocks the connection. Contact the administrator before updating your OpenSSH records.

In **Add server** and **Server settings**, both the password and SSH key are optional. You can leave both blank to use existing OpenSSH settings or saved credentials, enter just an account password, select a private key, or supply both.

With both supplied, OpenSSH tries the selected key first and can provide the account password if the server requests it. A key-only profile skips saved passwords. For a protected key, load its passphrase into [ssh-agent](https://learn.microsoft.com/en-us/windows-server/administration/openssh/openssh_keymanagement) first. The app stores the key path and keeps account passwords in Windows Credential Manager. When editing, leave a previously paired password blank to keep it, or use **Remove saved password**.

![New server profile with a private key picker](docs/add-server.png)

Selecting a server starts monitoring. **All jobs** combines the connected servers. Drag the sidebar divider to resize it or double-click to reset it. The square stop button disconnects a server and stops related log following. Jobs keep running on the cluster. A separately enabled SSH session source has its own switch.

![Slurm queue with synthetic jobs](docs/slurm.png)

| View | Data and behavior |
| --- | --- |
| Job queue | `squeue` checks your jobs every 30 seconds. Search by ID, name, server, partition, node or pending reason. F5 requests a refresh at most once per 10 seconds. |
| Job history | `sacct` supplies up to seven days of recent accounting records, normally every two minutes. Stale rows are marked and excluded from live status counts. |
| Job details | Inspect allocations, limits, elapsed time, exit codes and available `sstat` step statistics. The bar shows the **fraction of the time limit used**. It cannot predict completion. |
| Compute nodes | `sinfo` refreshes about once a minute while this view is open. Filter by partition and state, sort columns or open the nodes assigned to a job. Some sites expose only [partition GPU capacity](docs/capacity.png). |
| Login node | CPU, memory and visible NVIDIA GPUs are sampled about every five seconds while this view is open. The app does not log in to each compute node. |
| Storage | Check your home directory, available data and work locations, and their file systems. Space and inode bars turn amber at 80% and red at 90%. |

Select a server under **Slurm jobs** and open **Storage** to the right of **Login node**. To check storage without starting scheduler or performance queries, right-click a server and choose **Storage**. Each standalone lookup closes its own connection. The window checks every five minutes while visible. Press F5 to refresh, with at least 15 seconds between requests.

The monitor reads supported site storage notices, Linux quotas, Lustre user and project limits, and XFS quota reports where available. A soft limit is the first warning threshold. A stricter project limit or less free space on the file system may constrain a directory further. The measurements overlap and should not be added. If a site does not expose your quota or a request times out, the file system figures describe what is visible at the mount. The app never recursively scans your home directory.

[Job steps](docs/steps.png) · [Assigned nodes](docs/assigned.png) · [Login node](docs/node.png)

![Compute nodes with CPU allocation, load and free memory](docs/compute.png)

The **Compute nodes** page follows the [sinfo](https://slurm.schedmd.com/sinfo.html) output supplied by the site. CPU, GPU and mixed clusters can all use the per-node table. On managed systems that expose only GPU partition capacity, the app shows those totals separately. They cannot identify a particular job’s nodes. If Slurm explicitly rejects a field, the monitor retries once with fewer fields. Missing values remain unavailable. Access restrictions, unsupported site wrappers and other schedulers such as PBS or LSF can prevent a node listing.

Free memory is the operating system reading alongside configured capacity. It can differ from scheduler availability. Step memory peaks refer to the largest reported individual task. History, GPU metrics and memory statistics depend on site configuration.

By default, leaving Slurm disconnects active servers after five minutes. Adjust the delay under **Settings → General** or choose manual disconnection. Saved profiles do not sign in automatically at launch.

## Performance and live logs

**Performance** shows CPU, memory, disk, network and GPU graphs at 1, 2 or 5 second intervals. Network selection favors a physical adapter with a default route. Choose an adapter in the [network detail view](docs/network.png) to inspect a virtual interface. Sampling stops when you leave the page or minimize the main window. A dash indicates missing data.

![Performance overview with synthetic readings](docs/performance.png)

Open **View → Live terminal** to follow a selected command or choose a local file. On a connected server, choose **Follow log** or **Follow output** in job details. The app can look up the job’s output path through `scontrol`. Check the path and start following.

The terminal accepts `.out`, `.log`, `.err`, `.txt`, `.stdout` and `.stderr`. Remote logs must be regular files owned by your account. Tail mode starts with up to 128 KiB and retains 5,000 lines. It handles ordinary rotation, truncation and temporary disconnects. Rewrites that preserve both length and the checked prefix can be missed. PETSc KSP residuals appear on a logarithmic plot of the last 60 samples.

![Live terminal following a synthetic solver log](docs/terminal.png)

## Updates and local data

Open **Settings → About → Check for updates** to query GitHub Releases. There is no scheduled update check. When an update is available, choose **Update and restart**. The app verifies the signed checksum manifest and file hashes before updating the installed or portable copy. Save any settings changes first. Restarting ends current SSH monitoring sessions.

The app stores settings and an unencrypted SQLite index in `%LOCALAPPDATA%\CodexMonitor`. Rebuilding the index leaves Codex logs in place. Uninstalling preserves local settings, index and saved credentials. Review exports and screenshots before sharing. Redaction has limits.

[Privacy and credentials](SECURITY.md) · [Build and test](CONTRIBUTING.md) · [Report an issue](https://github.com/2002WYT/Codex-Monitor/issues)
