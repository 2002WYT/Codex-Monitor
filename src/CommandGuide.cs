namespace CodexMonitor;

internal sealed record Explanation(string Text, bool Partial, bool Caution, string Language)
{
    internal string Display => Partial ? GuideText.Partial(Language) + Text : Text;
}

// Deterministic, bounded, read-only command descriptions. No environment expansion,
// file access, shell evaluation, remote lookup or storage of command arguments.
internal static partial class CommandGuide
{
    static readonly Regex count = new(@"^[0-9]{1,8}\z", RegexOptions.CultureInvariant);
    static readonly Dictionary<string, string> verbs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["get-date"]="查看系统时间", ["get-location"]="查看当前目录", ["pwd"]="查看当前目录",
        ["get-command"]="查找可用命令及其路径", ["get-item"]="查看文件或目录属性",
        ["get-itemproperty"]="查询指定项目的属性", ["get-service"]="查看系统服务",
        ["get-ciminstance"]="查询系统管理信息", ["get-winevent"]="查询 Windows 事件日志",
        ["get-nettcpconnection"]="查看 TCP 连接", ["get-filehash"]="计算文件哈希值",
        ["get-variable"]="查看变量", ["select-string"]="在文本中搜索匹配内容",
        ["test-path"]="检查路径是否存在", ["resolve-path"]="解析路径", ["join-path"]="拼接路径",
        ["where-object"]="按条件筛选", ["group-object"]="分组统计", ["measure-object"]="统计数据",
        ["format-table"]="按表格显示", ["format-list"]="按列表显示", ["out-string"]="转为文本",
        ["convertfrom-json"]="解析 JSON 数据", ["convertto-json"]="转换为 JSON",
        ["write-output"]="输出内容", ["write-host"]="在终端显示信息",
        ["start-process"]="启动进程", ["start-sleep"]="暂停执行", ["new-item"]="创建项目",
        ["add-content"]="追加写入内容", ["copy-item"]="复制文件或目录", ["move-item"]="移动文件或目录",
        ["rename-item"]="重命名文件或目录", ["get-childitem"]="列出目录内容",
        ["ls"]="列出目录内容", ["dir"]="列出目录内容", ["cd"]="切换工作目录", ["set-location"]="切换工作目录",
        ["cat"]="输出文件内容", ["head"]="读取开头的内容", ["tail"]="读取末尾的内容",
        ["rg"]="搜索匹配的文本", ["grep"]="搜索匹配的文本", ["wc"]="统计文本数量",
        ["mkdir"]="创建目录", ["cp"]="复制文件或目录", ["mv"]="移动文件或目录",
        ["hostname"]="查看主机名", ["whoami"]="查看当前用户", ["nproc"]="查看可用的处理器数量",
        ["uptime"]="查看系统运行时间和负载", ["df"]="查看文件系统空间", ["du"]="统计磁盘占用",
        ["free"]="查看内存使用情况", ["ps"]="查看进程", ["top"]="实时查看系统负载和进程",
        ["echo"]="输出文本", ["which"]="查找命令路径", ["tee"]="输出并写入文件",
        ["scp"]="通过 SSH 复制文件", ["sftp"]="打开安全文件传输会话",
        ["sinfo"]="查看 Slurm 分区和节点状态", ["sacct"]="查询 Slurm 作业记账记录",
        ["sstat"]="查看运行中作业步骤的资源使用量", ["salloc"]="申请交互式计算资源",
        ["srun"]="通过 Slurm 启动作业步骤", ["sbatch"]="提交 Slurm 批处理作业",
        ["nvcc"]="使用 NVIDIA 编译器构建 CUDA 程序", ["gcc"]="使用 GCC 编译 C 程序",
        ["g++"]="使用 GCC 编译 C++ 程序", ["clang"]="使用 Clang 编译程序", ["clang++"]="使用 Clang 编译 C++ 程序",
        ["mpicc"]="使用 MPI 编译器封装工具构建 C 程序", ["mpicxx"]="使用 MPI 编译器封装工具构建 C++ 程序",
        ["lscpu"]="查看处理器和 CPU 拓扑信息",
        ["lsblk"]="列出块设备和挂载点", ["lspci"]="列出 PCI 设备", ["uname"]="查看操作系统和内核信息",
        ["tailf"]="持续跟踪文件末尾的变化", ["realpath"]="解析文件的绝对路径",
        ["diff"]="比较文件内容", ["sha256sum"]="计算或核验文件的 SHA256 校验值",
        ["squeue"]="查看 Slurm 作业队列", ["pytest"]="运行 Python 测试", ["ctest"]="运行 CTest 测试",
        ["dotnet build"]="构建 .NET 项目", ["dotnet test"]="运行 .NET 测试", ["dotnet restore"]="还原 .NET 依赖",
        ["dotnet publish"]="生成 .NET 发布文件", ["dotnet run"]="运行 .NET 项目",
        ["git log"]="查看提交历史", ["git show"]="查看 Git 对象及变更", ["git status"]="查看工作区和暂存区状态",
        ["git add"]="将改动加入暂存区", ["git commit"]="创建本地提交", ["git push"]="推送本地引用到远程仓库",
        ["git fetch"]="获取远程仓库更新", ["git pull"]="获取并整合远程更新", ["git clone"]="克隆仓库",
        ["git ls-files"]="列出 Git 记录的文件", ["git ls-remote"]="查询远程仓库引用",
        ["git rev-parse"]="解析 Git 引用或仓库信息", ["git switch"]="切换分支",
        ["npm install"]="安装 Node.js 依赖", ["npm test"]="运行项目测试", ["npm run"]="运行项目脚本",
        ["gh release view"]="查看 GitHub 发布信息", ["gh release upload"]="上传发布附件",
        ["gh release create"]="创建 GitHub 发布版本", ["gh release list"]="列出 GitHub 发布版本"
    };
    internal static int DictionaryEntries => verbs.Count + extra.Count;

    internal static Explanation? Explain(string? source, string language = "zh-CN") => Analyze(source, language)?.Summary;

    static string? Interpret(string[] a, out bool risk)
    {
        risk = false;
        string op = a[0];
        bool Has(string flag) => a.Skip(1).Contains(flag, StringComparer.OrdinalIgnoreCase);
        switch (op)
        {
            case "get-process": return "查看进程";
            case "add-type": return "向 PowerShell 加载类型定义";
            case "get-module": return "查询 PowerShell 模块";
            case "get-history": return "查看当前会话的命令历史";
            case "get-clipboard": return "读取剪贴板内容";
            case "get-computerinfo": return "查看系统和硬件信息";
            case "import-module": return "导入 PowerShell 模块";
            case "sort-object":
                string order = Has("-Descending") ? "降序" : "升序";
                if (Has("CPU")) return "按累计 CPU 时间" + order + "排列";
                if (Has("LastWriteTime")) return "按修改时间" + order + "排列";
                return "按指定属性" + order + "排列";
            case "set-content": risk = true; return "写入文件，已有内容会被替换";
            case "stop-process": case "killall": risk = true; return "请求停止进程";
            case "nvcc" when a.Contains("-O3"): return "以 O3 优化级别构建 CUDA 程序";
            case "dotnet" when a.ElementAtOrDefault(1) == "test" && Has("--no-build"): return "跳过构建，直接运行 .NET 测试";
            case "nvidia-smi" when a.Length == 1 || a.Contains("-L") || a.Any(x => x.StartsWith("--query-gpu=")):
                return a.Contains("-L") ? "列出 NVIDIA 显卡" : "查询 NVIDIA 显卡状态";
            case "dotnet": case "npm": return verbs.GetValueOrDefault(op + " " + a.ElementAtOrDefault(1));
            default: return verbs.GetValueOrDefault(op);
        }
    }
}
