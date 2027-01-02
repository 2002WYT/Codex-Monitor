namespace CodexMonitor;

internal static partial class CommandGuide
{
    // Never render arbitrary arguments. Substitutions, file names, tokens and
    // server addresses remain exclusively in the redacted original command.
    static string Option(string[] args, params string[] keys)
    {
        for (int i = 1; i < args.Length && args[i] != "--"; i++)
        {
            foreach (var key in keys)
            {
                var arg = args[i];
                if (arg == key && i+1 < args.Length) return args[i+1];
                if (arg.StartsWith(key+"=", StringComparison.Ordinal)) return arg[(key.Length+1)..];
                if (key.Length == 2 && arg.StartsWith(key, StringComparison.Ordinal) && arg.Length > 2 && char.IsAsciiDigit(arg[2]))
                    return arg[key.Length..];
            }
        }
        return "";
    }
    static string Digits(string[] a, params string[] keys)
    {
        var n = Option(a, keys); return count.IsMatch(n) ? n : "";
    }
    static readonly Regex quantity = new(@"^\d{1,6}(?:\.\d{1,3})?[KMGT]?\z", RegexOptions.CultureInvariant);
    static readonly Regex duration = new(@"^(?:\d{1,4}-)?\d{1,4}(?::\d{1,2}){0,2}\z", RegexOptions.CultureInvariant);
    static readonly Regex petscName = new(@"^[a-zA-Z0-9_]{1,24}\z", RegexOptions.CultureInvariant);

    internal static int LaunchBoundary(string[] args)
    {
        int j = 1;
        while (j < args.Length && args[j].StartsWith('-'))
        {
            string flag = args[j++];
            if (flag == "--") break;
            if (flag is "-np" or "-n" or "--ntasks" or "--np" or "--n" or "-c" or "-N" or "--nodes"
                or "--host" or "-H" or "--hostfile" or "--bind-to" or "--map-by" or "--cpus-per-task"
                or "--gres" or "-p" or "--partition" or "-t" or "--time" or "--gpus" or "--mem"
                or "-G" or "--gpus-per-node" or "--gpus-per-task" or "--ntasks-per-node" or "--array"
                or "--dependency" or "-a" or "-d" or "-J" or "--job-name" or "-A" or "--account"
                or "-o" or "--output" or "-e" or "--error" or "--mpi" or "--export" or "--wrap") j++;
            else if (flag is not ("--oversubscribe" or "--allow-run-as-root" or "--exclusive" or "--pty" or "--test-only" or "--parsable" or "--wait")
                     && !flag.Contains('=') && !char.IsAsciiDigit(flag[^1])) break;
        }
        return Math.Min(j, args.Length);
    }

    static string? Hpc(string[] a, out bool risk)
    {
        risk = false;
        var op = a[0];
        var notes = new List<string>();
        bool mpi = op is "mpiexec" or "mpirun" or "mpiexec.hydra" or "orterun";
        bool slurm = op is "srun" or "salloc" or "sbatch";
        bool monitor = a.Any(s => s is "-ksp_monitor" or "-ksp_monitor_true_residual" or "-snes_monitor" or "-ts_monitor");
        bool solver = monitor || a.Any(s => s is "-ksp_type" or "-pc_type" or "-ksp_rtol" or "-ksp_max_it" or "-snes_type");
        if (!slurm && !mpi && !solver) return null;
        var full = a;
        if (slurm || mpi) a = full[..LaunchBoundary(full)];
        if (slurm)
        {
            notes.Add(op switch {
                "sbatch" when a.Contains("--test-only") => "预估 Slurm 作业调度，不提交作业",
                "sbatch" => "提交 Slurm 批处理作业",
                "salloc" => "申请 Slurm 资源分配",
                _ when a.Contains("--test-only") => "试算 Slurm 调度，不启动任务",
                _ when a.Contains("--pty") => "通过 Slurm 启动交互式任务",
                _ => "通过 Slurm 启动作业步骤"
            });
            void Add(string label, string name, params string[] keys)
            {
                var n = Digits(a, keys);
                if (n != "") notes.Add(label+n+name);
            }
            Add("请求 ", " 个节点", "-N","--nodes");
            Add("请求 ", " 个任务", "-n","--ntasks");
            Add("每节点 ", " 个任务", "--ntasks-per-node");
            Add("每任务 ", " 个 CPU", "-c","--cpus-per-task");
            Add("请求 ", " 块 GPU", "-G","--gpus");
            Add("每节点 ", " 块 GPU", "--gpus-per-node");
            Add("每任务 ", " 块 GPU", "--gpus-per-task");
            var gpu = Option(a, "--gres").Split(',').FirstOrDefault(x => x.StartsWith("gpu:",StringComparison.Ordinal));
            if (gpu != null && count.IsMatch(gpu.Split(':')[^1])) notes.Add("每节点申请 " + gpu.Split(':')[^1] + " 块 GPU");
            var memory = Option(a,"--mem");
            if (quantity.IsMatch(memory)) notes.Add(memory == "0" ? "请求节点全部可用内存" : "每节点内存 " + memory + (char.IsAsciiDigit(memory[^1]) ? " MiB" : ""));
            string limit = Option(a, "-t", "--time");
            if (duration.IsMatch(limit)) notes.Add(limit == "0" ? "请求不设时间上限" : "时限 " + limit + (count.IsMatch(limit) ? " 分钟" : ""));
            if (a.Contains("--exclusive")) notes.Add("申请独占资源");
            if (Option(a,"--array","-a").Length > 0 && op=="sbatch") notes.Add("使用作业数组");
            if (Option(a,"--dependency","-d").Length > 0) notes.Add("设置作业依赖");
        }
        if (mpi)
        {
            notes.Add("启动 MPI 并行程序");
            string n = Digits(a, "-np","-n","--np","--n","--ntasks");
            if (n != "") notes.Add($"请求 {n} 个进程");
            if (a.Contains("--oversubscribe")) notes.Add("允许进程数超过可用槽位");
        }
        a = full;
        if (solver)
        {
            if (!mpi && !slurm) notes.Add("使用 PETSc 求解参数");
            var ksp = Option(a, "-ksp_type");
            switch (ksp)
            {
                case "cg": notes.Add("使用共轭梯度法"); break;
                case "gmres": notes.Add("使用 GMRES 迭代"); break;
                case "fgmres": notes.Add("使用灵活 GMRES 迭代"); break;
                case "preonly": notes.Add("只应用预条件器"); break;
                case "bcgs": notes.Add("使用 BiCGStab 迭代"); break;
                default: if (petscName.IsMatch(ksp)) notes.Add("指定 Krylov 求解方法"); break;
            }
            string pc = Option(a, "-pc_type");
            if (pc != "") notes.Add(pc switch
            {
                "none" => "禁用预条件", "jacobi" => "使用 Jacobi 预条件",
                "ilu" => "使用不完全 LU 预条件", "lu" => "使用 LU 分解",
                "gamg" => "使用代数多重网格预条件", "hypre" => "使用 HYPRE 预条件",
                "asm" => "使用加性 Schwarz 预条件", _ => "指定预条件器"
            });
            string tol = Option(a, "-ksp_rtol");
            if (tol.Length is > 0 and < 16 && double.TryParse(tol, NumberStyles.Float, CultureInfo.InvariantCulture, out var rt) && double.IsFinite(rt) && rt > 0)
                notes.Add("相对容差 " + tol);
            if (Digits(a,"-ksp_max_it") is {Length:>0} max) notes.Add("最多迭代 " + max + " 次");
            if (a.Contains("-ksp_monitor_true_residual")) notes.Add("输出 PETSc 真残差");
            else if (a.Contains("-ksp_monitor")) notes.Add("输出 PETSc 迭代残差");
            if (a.Contains("-snes_monitor")) notes.Add("监视非线性求解残差");
            if (a.Contains("-ts_monitor")) notes.Add("监视时间步进");
            if (a.Contains("-ksp_converged_reason")) notes.Add("输出收敛或发散原因");
            if (a.Contains("-log_view")) notes.Add("输出性能统计");
        }
        return string.Join("，", notes);
    }

    static string? Describe(string[] a, out bool risk, out bool prep)
    {
        risk = prep = false;
        var op = a[0];
        var first = a.Length > 1 ? a[1] : "";
        bool Has(string flag) => a.Contains(flag, StringComparer.Ordinal);
        bool PS(string flag) => a.Contains(flag, StringComparer.OrdinalIgnoreCase);
        string N(string key)
        {
            int pos = Array.FindIndex(a, x => x.Equals(key, StringComparison.OrdinalIgnoreCase));
            return pos > 0 && pos+1 < a.Length && count.IsMatch(a[pos+1]) ? a[pos+1] : "";
        }
        if (op is "echo" or "write-output" or "write-host") return verbs[op];
        if (first is "--help" or "-?") return "查看命令帮助";
        if (first == "--version") return "查看工具版本";
        if (op.Contains('-') && PS("-WhatIf")) return "预览 PowerShell 操作的影响";
        if (op is "srun" or "salloc" or "sbatch" or "mpirun" or "mpiexec" or "mpiexec.hydra" or "orterun")
            return Hpc(a, out risk);
        switch (op)
        {
            case "squeue":
                if (Digits(a,"-j","--jobs") is { Length:>0 } qid) return "查看 Slurm 作业 " + qid + " 的队列状态";
                if (Option(a,"-t","--states").ToUpperInvariant() is "PD" or "PENDING") return "查询排队中的 Slurm 作业";
                if (Option(a,"-t","--states").ToUpperInvariant() is "R" or "RUNNING") return "查询运行中的 Slurm 作业";
                if (Has("--me")) return "查询当前用户的 Slurm 作业";
                if (Option(a,"-u","--user") != "") return "查询指定用户的 Slurm 作业";
                return "查看 Slurm 作业队列";
            case "sinfo": return Has("-N") || Has("--Node") ? "按节点查看 Slurm 资源状态" : verbs[op];
            case "sacct":
                return Digits(a,"-j","--jobs") is {Length:>0} aid ? $"查看 Slurm 作业 {aid} 的记账记录" : verbs[op];
            case "scancel":
                risk = true;
                if (Has("-s") || Option(a,"--signal")!="") return "向指定 Slurm 作业发送信号";
                if (Has("-u") || Has("--me") || Option(a,"--user")!="") return "请求取消符合用户筛选条件的 Slurm 作业";
                return count.IsMatch(first) ? $"请求取消 Slurm 作业 {first}" : "请求取消指定的 Slurm 作业";
            case "scontrol":
                if (Has("show")) return Has("job") ? "查询 Slurm 作业详情" : Has("node") || Has("nodes") ? "查询 Slurm 计算节点详情" :
                    Has("partition") ? "查看 Slurm 分区配置" : "查询 Slurm 资源信息";
                risk = true;
                return first switch { "update"=>"请求修改 Slurm 配置或作业属性", "hold"=>"暂挂排队作业", "release"=>"解除作业暂挂",
                    "requeue"=>"请求将作业重新排队", "suspend"=>"暂停 Slurm 作业", "resume"=>"恢复 Slurm 作业", _=>null };
            case "module": case "ml":
                return first switch { "load" or "add"=>"加载软件模块", "purge"=>"卸载当前环境中的软件模块", "unload"=>"卸载指定软件模块",
                    "list"=>"列出已加载的模块", "avail" or "spider"=>"搜索可用软件模块", _=>null };
            case "get-content": case "gc":
                if (PS("-Wait")) return "持续跟踪文件追加的内容";
                if (N("-Tail") is {Length:>0} end) return $"读取文件最后 {end} 行";
                if (N("-TotalCount") is {Length:>0} lines) return $"读取文件开头 {lines} 行";
                return PS("-Raw") ? "整段读取文件内容" : "读取文件内容";
            case "select-object": case "select":
                string skip=N("-Skip"), take=N("-First"), last=N("-Last");
                if (skip!="" && take!="") return $"跳过前 {skip} 项，取接下来的 {take} 项";
                if (take!="") return $"取前 {take} 项";
                if (last!="") return $"取最后 {last} 项";
                if (skip!="") return $"跳过前 {skip} 项";
                if (PS("-ExpandProperty")) return "提取指定属性的值";
                if (PS("-Unique")) return "去除重复项";
                return "选取指定的属性或记录";
            case "gci": case "get-childitem":
                return (PS("-Recurse") ? "递归" : "") + (PS("-Filter") ? "按名称筛选" : "列出") +
                    (PS("-File") ? "文件" : PS("-Directory") ? "子目录" : "目录内容");
            case "select-string": case "sls":
                return PS("-SimpleMatch") ? "按原文搜索匹配行" : "用正则表达式搜索匹配行";
            case "start-sleep":
                if (N("-Seconds") is {Length:>0} secs) return $"暂停 {secs} 秒";
                if (N("-Milliseconds") is {Length:>0} ms) return $"暂停 {ms} 毫秒";
                return verbs[op];
            case "format-list": case "format-table": case "fl": case "ft":
                prep = true; return op is "fl" or "format-list" ? "按列表显示结果" : "按表格显示结果";
            case "where-object": case "?": return "按条件筛选";
            case "foreach-object": case "%": return "逐项处理结果";
            case "invoke-webrequest": case "invoke-restmethod": case "irm": case "iwr":
                if (PS("-OutFile")) { risk=true; return "下载数据并写入文件，可能覆盖原内容"; }
                if (PS("DELETE")) { risk=true; return "发送 HTTP 删除请求"; }
                return PS("-Method") ? "向服务发送 HTTP 请求" : "从网络请求数据";
            case "curl": case "wget":
                if (Has("--output") || Has("-o") || Has("-O")) { risk=true; return "请求网络资源并写入本地文件"; }
                if (Has("-d") || Has("--data") || Has("--data-raw") || Has("-F")) return "向网络服务提交数据";
                return "请求网络资源";
            case "tee": case "tee-object": case "out-file":
                risk = !PS("-Append") && !Has("-a");
                return risk ? "输出到文件，已有内容可能被覆盖" : "追加写入输出内容";
            case "rm": case "rmdir": case "del": case "remove-item":
                risk = true;
                return PS("-Recurse") || a.Any(x => x is "-r" or "-R" or "-rf" or "-fr" or "-Rf" or "-fR" or "--recursive")
                    ? "请求递归删除指定路径及其内容" : "请求删除指定项目";
            case "kill": risk=true; return "向进程发送信号";
            case "git": return Git(a,out risk);
            case "rg":
                if (Has("--files")) return "列出可搜索的文件";
                if (Has("-l") || Has("--files-with-matches")) return "列出包含匹配内容的文件";
                if (Has("-c") || Has("--count")) return "统计各文件的匹配行数";
                if (Has("-n") || Has("--line-number")) return "搜索文本并显示行号";
                return verbs[op];
            case "sed":
                risk = a.Any(x=>x=="--in-place" || x.StartsWith("-i",StringComparison.Ordinal));
                return risk ? "使用 sed 原地修改文件" : "使用 sed 处理文本流";
            case "head": case "tail":
                if (op=="tail" && (Has("-f") || Has("-F") || Has("--follow"))) return "持续跟踪文件末尾的变化";
                if (Digits(a,"-n","--lines") is {Length:>0} num) return (op=="tail"?"读取末尾 ":"读取开头 ") + num + " 行";
                return verbs[op];
        }
        if (Toolchains(a, out risk) is { } tool) return tool;
        var known = Interpret(a, out risk);
        if (known != null) return known;
        if (extra.TryGetValue(op+" "+first, out var variant)) return variant;
        if (extra.TryGetValue(op,out var detail)) return detail;
        return null;
    }

    static string? Git(string[] a, out bool risk)
    {
        risk = false;
        int i=1;
        while (i<a.Length && a[i].StartsWith('-'))
        {
            if (a[i] is "-C" or "-c" or "--git-dir" or "--work-tree") i+=2;
            else i++;
        }
        if (i>=a.Length) return null;
        string sub = a[i];
        int stop = Array.IndexOf(a,"--",i+1);
        bool Has(string flag)
        {
            int index = Array.IndexOf(a, flag, i+1);
            return index >= 0 && (stop < 0 || index < stop);
        }
        if (Has("--help") || Has("-h")) return "查看 Git 命令帮助";
        if (Has("--dry-run") || sub is "push" or "add" && Has("-n")) return "预览 Git 操作";
        switch (sub)
        {
            case "status": return Has("--short") || Has("-s") ? "简要查看 Git 工作区和暂存区状态" : verbs["git status"];
            case "diff":
                if (Has("--check")) return "检查改动中的空白错误和冲突标记";
                var diff = Has("--cached") || Has("--staged") ? "查看已暂存的改动" : "比较 Git 文件差异";
                return diff + (Has("--stat") ? "统计" : Has("--name-only") ? "，仅列出文件名" : "");
            case "commit": return Has("--amend") ? "修改最近的 Git 提交" : verbs["git commit"];
            case "reset":
                risk=Has("--hard");
                return risk ? (Has("HEAD~1") || Has("HEAD^") ? "回退到上一提交，丢弃已跟踪文件中未提交的修改" :
                    "重置工作区和暂存区，丢弃已跟踪文件中未提交的修改") :
                    Has("--soft") ? "移动分支指针，保留暂存区和工作区" : "重置 Git 引用或暂存区";
            case "push":
                risk = Has("--force") || Has("-f") || a.Skip(i+1).Any(x=>x.StartsWith("--force-with-lease",StringComparison.Ordinal) || x.StartsWith('+'));
                if (Has("--delete") || Has("-d")) { risk = true; return "请求删除远程引用"; }
                return risk ? "请求强制推送，可能改写远程分支历史" : verbs["git push"];
            case "clean":
                if (a.Skip(i+1).Any(x=>x.StartsWith('-') && !x.StartsWith("--") && x.Contains('n'))) return "预览要清理的未跟踪文件";
                risk = true; return Has("-x") || a.Skip(i+1).Any(x => x.StartsWith("-f") && x.Contains('x'))
                    ? "请求清理未跟踪文件，包括被忽略的内容" : "请求清理未跟踪文件";
            case "branch":
                if (Has("--show-current")) return "查看当前 Git 分支";
                if (Has("-d") || Has("-D") || Has("--delete")) { risk=true; return "请求删除本地分支"; }
                return i+1==a.Length || Has("-a") || Has("--list") ? "列出 Git 分支" : "管理 Git 分支";
            case "restore": risk=!Has("--staged") || Has("--worktree"); return risk ? "还原工作区文件，可能丢失本地改动" : "从暂存区撤回改动";
            case "rm": risk=true; return Has("--cached") ? "从 Git 索引移除文件，保留工作区副本" : "从 Git 索引和工作区移除文件";
            case "rev-parse" when Has("HEAD"): return "读取当前提交标识";
            case "checkout": risk=Has("-f")||Has("--force"); return "检出 Git 分支、提交或文件";
            case "rebase": risk=true; return Has("--abort") ? "中止 Git 变基" : "执行变基，可能改写提交历史";
            default: return verbs.GetValueOrDefault("git "+sub) ?? extra.GetValueOrDefault("git "+sub);
        }
    }

    static string? Toolchains(string[] a, out bool risk)
    {
        risk=false;
        var op = a[0];
        var first = a.Length > 1 ? a[1] : "";
        if (op is "cmake" or "ninja" or "make" or "gmake" or "ctest")
        {
            if (op=="cmake" && !a.Contains("--build"))
            {
                if (a.Contains("--install")) return "安装 CMake 项目";
                if (a.Contains("-P")) return "运行 CMake 脚本";
                if (a.Contains("-E")) return null;
                return "配置 CMake 项目并生成构建文件";
            }
            string task = op == "cmake" ? "构建 CMake 项目" : op=="ctest" ? "运行 CTest 测试" : "运行构建工具";
            if (a.Contains("clean")) { risk = true; task = "请求清理构建产物"; }
            if (op!="cmake" && a.Any(k=>k is "-n" or "--dry-run")) { risk=false; return "预览构建步骤"; }
            var n = Digits(a,"-j","--jobs","--parallel");
            return n!="" ? $"{task}，最多并行执行 {n} 个任务" : task;
        }
        if (op=="gh" && a.Length>=3)
        {
            string k = "gh "+a[1]+" "+a[2];
            if (k=="gh release delete") { risk=true; return "请求删除 GitHub 发布版本"; }
            if (first=="api") return "调用 GitHub 接口";
            return verbs.GetValueOrDefault(k) ?? extra.GetValueOrDefault(k);
        }
        if (op=="find" && a.Contains("-delete")) { risk=true; return "查找并删除匹配的文件或目录"; }
        if (op=="tar") return first.Contains('x') || a.Contains("--extract") ? "解包归档文件" : first.Contains('c') || a.Contains("--create") ? "创建归档文件" : "查看或处理 tar 归档";
        if (op=="chmod" || op=="chown") { risk=true; return op=="chmod" ? "更改文件访问权限" : "更改文件所有者"; }
        if (op is "shutdown" or "reboot" or "restart-computer" or "stop-computer") { risk=true; return "请求关机或重启系统"; }
        if (op is "docker" or "podman")
        {
            if (op=="podman") op="docker";
            if (first is "rm" or "rmi" || a.Contains("prune")) { risk=true; return "请求清理容器或镜像资源"; }
            return extra.GetValueOrDefault(op+" "+first);
        }
        return null;
    }
}
