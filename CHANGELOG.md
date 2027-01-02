# Changelog

## 1.8.0

- Open Storage next to Login node to see quotas and file systems for the selected server. Right-click a server to check storage alone.
- Show user and project limits separately from file system capacity. Track space and inode usage, with warnings at 80% and 90%.
- Added an offline project glossary, watched Slurm jobs, job timelines and links from submission receipts. Improved command capture, search and filtered exports.

## 1.7.0

- Offline command explanations are enabled by default. Hover over a command, switch to inline descriptions, or turn them off under **Settings → Command list**.
- View individual steps for compound commands. Explanations follow all eight interface languages, while original commands and output stay unchanged.
- Recognize local executables such as `./stencil`, Windows paths, scripts, toolchains, SSH and WSL wrappers, pipelines, Slurm resource requests and MPI and PETSc options.
- Highlight recognized operations that may delete, overwrite or cancel work. Unsupported commands retain their original text.

## 1.6.6

- Command importance is off by default on new installs and upgrades. Enable **Show command importance** under **Settings → Command list** to preview and save the labels and filter.
- Disabling importance clears the active level filter, hides the flag and labels, and skips classification. Other filters and command history stay intact.

## 1.6.5

- Command rows now show localized High, Medium and Low labels. Hover over the label to see the reason for the rating.
- The Importance filter uses a flag in the toolbar and menu. Narrow panels keep the status icon and make more room for the command.

## 1.6.4

- Read individual Codex execution records from nested and parallel calls, including saved helpers. Recover missed history from available logs on upgrade.
- Keep distinct execution IDs separate, reconcile wrapper previews and load large combined command/output records once.
- Filter by three importance levels in Monitor and History. Hover over the bars to see the reason for each level.
- Remove the 1,500-row cap in All mode and shorten repeated setup lines in previews. Full commands remain available on expansion.
- Continue scanning after malformed or oversized records and rescan files replaced at the same length.

## 1.6.3

- Verify a new SSH server in the app. Compare or copy its SHA256 fingerprint, then choose **Trust and connect** to save the key with Windows OpenSSH and continue.
- Canceling verification closes the pending Slurm connection. A changed or revoked host key blocks the connection and leaves the saved key intact.
- Added host verification dialogs and error messages in all eight interface languages.

## 1.6.2

- Password and SSH private key are independent optional fields. Supply both for servers that require public-key authentication followed by an account password.
- Fixed silent cut failures in server settings. Text fields now retry clipboard locks without blocking the window and keep the selection until the clipboard write succeeds.
- Fixed password paste from the context menu when another field has focus. Delayed edits are canceled if the selection or text changes.
- Removed success popups from copy, cut and paste, including command output and Slurm job IDs.

## 1.6.1

- Align maximized content with the monitor work area. Use square corners while maximized and show the Restore icon. Title bar controls share a neutral foreground until the Close button is hovered.
- Keep modal dialogs out of the taskbar and prevent minimize or maximize actions from hiding the owner. Details and terminal windows still minimize independently.
- Keep the selected server highlighted as the pointer crosses the row. Only the ring and square turn red when hovering over Disconnect.
- Select a local OpenSSH private key in Add server and Server settings. Existing password and OpenSSH configuration support remains available.
- Recognize more Slurm node and partition capacity tables. Retry unsupported format fields with a smaller query and distinguish permission failures, timeouts and unknown formats.

## 1.6.0

- English is the default. Choose English, Simplified Chinese, Traditional Chinese, Japanese, Korean, German, French or Spanish in **Settings → General → Language**. Open windows update without restarting monitoring. The installer offers the same language choices.
- Command, output and Slurm job ID copies now retry brief Windows clipboard locks. More recent copy requests supersede pending reads. Copy feedback appears next to the button without shifting the layout.
- Press Ctrl+C on a selected command to copy it or Ctrl+Shift+C to copy the available output.
- Rounded app windows in both themes, kept maximized windows flush with the screen and removed the duplicate close control on detached windows.
- Improved column sizing, long labels, chart values and settings controls on narrow windows. The job details page adapts to the available width.
- Added an English guide, a [Simplified Chinese guide](README.zh-CN.md) and automatic checks for translation coverage, open windows and clipboard contention.

## 1.5.1

- Manual update checks first use the public latest-release link to avoid exhausting shared anonymous API quotas. The GitHub REST API remains available as a fallback.
- Validate the redirected repository and version tag. Downloads still require signature and SHA-256 verification.

## 1.5.0

- Find Codex detects custom home directories, empty directories and common Windows locations. Choose Monitor, Slurm jobs or Performance as the start page.
- Fixed pickers reopening on the second click. Escape and clicking outside dismiss them. Added light, dark and system themes and five accent colors.
- Added standalone Slurm server profiles, institutional usernames, custom ports, stop buttons, disconnect timers and a resizable, searchable sidebar.
- Filter and sort compute nodes, inspect a job’s nodes and read cluster-specific partition GPU capacity tables. Login-node metrics are collected on demand.
- Added local performance charts for logical processors, memory, volumes, network adapters and GPUs. Inspect historical values inside a plot.
- Switched to incremental local indexing with file notifications. Performance sampling pauses when the main window is minimized.
- Added a per-user installer, an About page and manually triggered in-app updates with signed manifests.

## 1.4.0

- Keep cached Slurm records through outages, exclude stale entries from live counts and refresh accounting after a job leaves the queue. Fixed requeue and step reconciliation.
- Search by pending reason, copy job IDs, refresh with F5 and return to the previous scope with Esc.
- Expire stale commands in the monitor and terminal. Improved exit code parsing and parallel stderr handling.
- Detect same-file rewrites, reset PETSc plots on restart and batch large log bursts. Improved follow behavior while reading.
- Hide sensitive input across split events. Disable history export while filtering or when dates are invalid.

## 1.3.0

- Added inline expansion, first-click selection and second-click details.
- Moved search to the title bar, grouped WSL and server actions in View and separated font and command list settings.
- Added multi-server Slurm queues, job steps, history, pending reasons, time limits and allocation details.
- Added live command output, local and remote file following, interactive SSH correlation and PETSc residual plots.

## 1.2.0

- Added an option to keep panels open indefinitely, manual panels and a command to hide unpinned panels.
- Added WSL shortcuts, a searchable server list, favorites, recent hosts and detached windows.
- Unified the multi-resolution app icon and introduced global and per-panel font sizes with Ctrl+wheel support.
- Added compact list ranges while retaining active commands and newly received results.

## 1.1.0

- Start with a Windows panel and show WSL and SSH panels on demand. Added pinning, dismissal and individual display preferences.
- Distinguished turn completion from a confirmed process exit. Old incomplete records no longer count as running indefinitely.
- Moved exit codes and identifiers to Details to prioritize the command and output.
- Integrated OpenSSH aliases, Credential Manager and reusable read-only sessions. Improved diagnostics and optional remote tests.

## 1.0.0

Initial release with local JSONL monitoring, command correlation, execution routing, multiple windows, history search and export.
