# 开发与验证

## 依赖还原

使用 Windows 10/11 x64、.NET SDK 8.0.424 和 PowerShell。应用使用 WPF 与系统 SQLite。首次在没有本机包缓存的环境构建时，在项目根目录执行一次锁定还原。

```powershell
dotnet restore src/CodexMonitor.csproj -r win-x64 -p:SelfContained=true --locked-mode --source https://api.nuget.org/v3/index.json
.\build.cmd
.\test.cmd
```

日常可用 `dev.cmd` 直接启动。发布前关闭本项目运行中的窗口。`build.cmd` 输出自包含的 `Windows\CodexMonitor.exe`。更改代码后先重新构建再运行 `test.cmd`，确保桌面测试检查的是新版本。默认测试不访问 SSH，不启动已停止的 WSL 发行版。

## 验证范围

- `tests/Regression.cs` 覆盖同号作业重排、步骤终态、并行输出、分段敏感输入等回归场景。用 `py tests\worker_checks.py` 单独检查内嵌的远端 Python 采集脚本。该测试使用模拟的调度器和时间，仅需要 Python 3 标准库。GitHub Actions 也执行此项检查。
- `--check-terminal` 逐秒写入模拟求解日志，检查同名文件重写、新迭代图形重置与密集输出的行数上限。
- `tests/Program.cs` 和 `tests/ActivityChecks.cs` 检查解析、并发、乱序、去重、断点、脱敏、状态过期及面板生命周期。
- `--check-demo` 启动真实 WPF 窗口，使用合成数据验证窗口、历史和导出。
- `--check-stress` 生成 10 万行合成日志并验证虚拟列表、六次增量显示、汇总与自动分屏。输出在 `evidence`，本机回放文件只写在应用的 replay 目录。
- 可用 `dotnet run --project tests -c Release -- --remote-check <已授权的别名>` 手动检查远端默认会话目录，使用已有凭据。返回 3 表示 SSH 成功但目录未找到。
- `--remote-roundtrip <已授权的别名>` 是单独的写入测试，需事先获得远端用户目录的临时写入授权。使用应用保存的密码，在远端个人目录建立一个随机的临时目录与一个合成 JSONL 文件。读写完成后关闭临时文件并移除本次的空目录。意外强制中断时应核对是否残留测试文件。没有真实 Codex 运行要求，不提交集群任务。此测试不会被 CI 或默认脚本触发。
- 远端测试不会自动探测其他配置。不要在公开日志中粘贴真实账号、域名或敏感输出。

## 新增的验证入口

- `--check-terminal` 在本机回放目录每秒写入并刷新一行合成 PETSc 日志，共 12 行，逐次检查实际可见文字和曲线点数。默认 `test.cmd` 会执行它。
- `dotnet run --project tests -c Release -- --sample-local` 检查 Windows 聚合负载。`--sample-remote <已授权的别名>` 读取指定 SSH 节点的聚合负载、当前账号的 Slurm 队列和记账结果。测试输出只报告可用性和数量。
- `--remote-tail <已授权的别名>` 使用与远端回放相同的临时目录授权，在本人临时输出文件上验证追加、UTF-8 和续读。默认测试与 CI 不执行远端接口。
- 窗口测试检查箭头展开、收起、正文选中、二次打开详情、菜单和设置。Slurm 队列和作业步骤的回放使用合成数据。实际测试不得为填充截图在共享集群提交作业。

## 图标与界面

图标的矢量源在 `src/BrandArt.cs`。如果修改图形，可执行 `dotnet run --project tests -c Release -- --render-icon`，生成 `src/monitor.ico` 和 `docs/icon.png` 后重新构建。`QuickPanels.cs` 管理快捷列表，`Typography.cs` 管理字体和命令列表偏好，`Inline.cs` 管理原位展开与选中。`ResourcesView.cs`、`Metrics.cs`、`LinuxMetrics.cs` 和 `MachineWatch.cs` 管理 Slurm 作业与资源趋势，`Terminal.cs` 管理只读跟踪和残差曲线。演示回放会生成服务器、字体和窄屏截图，不读取用户的服务器名称。

## 代码结构

`Transport.cs` 负责本地、WSL 与远端读取。`Collector.cs` 负责偏移及重试。`Parser.cs` 和 `CodeMode.cs` 仅做数据解析。`Correlation.cs` 关联调用和结果。`Activity.cs` 决定自动显示与收起。`Dashboard.cs`、`Pane.cs`、`Detail.cs` 和 `Preferences.cs` 管理原生界面。`SshLogin.cs` 与 `WindowsVault.cs` 负责凭据传递。

提交变更请附最小合成回归样例。界面变更至少检查默认宽度、窄窗口、弹窗和缩放。[ci/windows.yml](ci/windows.yml) 是未启用的 GitHub Actions 模板。具有工作流写入权限的维护者可将它移至 `.github/workflows/windows.yml`，在推送或拉取请求时自动构建、测试和归档。

## 扩展验证

- `Windows\CodexMonitor.exe --check-ui` 用隔离配置启动窗口回放，覆盖菜单开合、主题、侧栏、模拟连接、节点列表、GPU 分区与本机性能。会读取本机性能计数器。不要直接发布 `evidence` 目录中的截图。
- `Windows\CodexMonitor.exe --check-budget` 依次显示标准负载。加 `--compare-hardware` 对比 WPF 默认渲染，加 `--soak` 执行十轮连续采样与界面切换。基准进程与业务数据隔离。
- 可选 `dotnet run --project tests -c Release -- --measure <本应用进程号> 30`，从独立进程测量 30 秒的平均 CPU、工作集、专用内存和由驱动提供的 GPU 计数器。
- 只有在具备访问授权时才使用 `Windows\CodexMonitor.exe --check-remote-ui <已授权的OpenSSH别名>`。它实际连接服务器，查询调度器、计算节点和登录节点，通过停止按钮断开并验证本机 SSH 进程退出。该选项不会由默认测试或 CI 触发。

## 制作发行包

1. 在 Windows 上运行 `build.cmd` 和 `test.cmd`，再配置 [Inno Setup 7](https://jrsoftware.org/isdl.php)。可将 `ISCC` 环境变量指向 `ISCC.exe`，执行 `build-installer.cmd` 制作安装器。安装器与免安装包应来自同一次构建。
2. 在 PowerShell 7.2 或以上版本执行 `.\scripts\Package-Release.ps1`，生成免安装 ZIP 和 SHA-256 清单。只有维护者应使用 `-Sign` 对正式发布签名。校验清单中的 `CodexMonitor.exe` 是 ZIP 解压后的文件。
3. 发布标签必须与项目版本匹配，例如 `v1.5.0`。在同一个正式 Release 中上传安装器、ZIP、`SHA256SUMS.txt`、`SHA256SUMS.txt.sig`。发布后可运行 `dotnet run --project tests -c Release -- --published-release` 验证 GitHub 最新正式版识别。发布后也可以用 `Windows\CodexMonitor.exe --check-update` 显式运行关于页检查，测试程序会连接 GitHub 并确认当前版本与最新正式版一致。
4. 签名私钥由 Windows DPAPI 以当前用户身份保护，不属于仓库。在独立分支发行自己的版本时，应先更换仓库地址和应用标识，然后在独立的发布账户中执行 `.\scripts\Sign-Release.ps1 -Initialize`，把输出公钥替换到 `src/Updates.cs` 并重新构建。请妥善备份发布环境。现有安装信任原公钥，更换公钥需要使用旧密钥签署过渡版本或请用户手动重新安装。不要提交私钥、DPAPI 文件或原始会话。
