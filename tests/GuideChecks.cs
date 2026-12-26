using System.Diagnostics;
using System.Text;
using System.Text.Json;
using CodexMonitor;

partial class Test
{
    static void GuideChecks()
    {
        static string Text(string s) => CommandGuide.Explain(s)?.Display ?? "";
        Check(Text("./stencil --size 4096 --verify") == "运行当前目录下的程序 stencil，规模参数 4096，传入校验选项",
            "local binary with numeric size and verification argument");
        Check(Text(@"& 'C:\Program Files\Solver Lab\flow.exe' -q").Contains("flow.exe") &&
            Text(@".\build\flow.exe --threads=8").Contains("线程数参数 8") &&
            Text("../bin/worker").Contains("worker") && Text("/opt/apps/worker").Contains("worker"),
            "quoted Windows executable, Unix relative and absolute paths");
        Check(Text("./stencil --size 99 -- --verify").Contains("99") && !Text("./stencil --size 99 -- --verify").Contains("校验") &&
            !Text("./access-token-demo.exe --secret should-not-appear").Contains("token"), "opaque arguments and sensitive names stay out of descriptions");
        Check(Text("ssh cluster 'mpirun -np 8 ./solve -ksp_type cg -pc_type jacobi'").Contains("solve") &&
            Text("srun -N2 -n16 ./stencil --verify").Contains("校验选项") &&
            !Text("mpirun --hostfile ./hosts -np 2 ./worker").Contains("hosts"), "identify workload behind SSH and job launchers");
        Check(Text("./driver.ps1").Contains("PowerShell") && Text("./tool.sh").Contains("Shell") &&
            Text("julia experiment.jl").Contains("Julia") && Text("ruby server.rb").Contains("Ruby") &&
            Text("php index.php").Contains("PHP") && Text("kotlinc main.kt").Contains("Kotlin") &&
            Text("swift build").Contains("Swift") && Text("gfortran grid.f90").Contains("Fortran"),
            "recognize direct scripts, compilers and language runtimes");
        string[] examples =
        [
            "git status --short", "Get-Process | Sort-Object CPU -Descending | Select-Object -First 10",
            "Get-ChildItem -Recurse -File | Select-Object -Skip 3 -First 17", "git reset --hard HEAD~1",
            "ssh gpu01 './stencil --size 4096 --verify'", "wsl -d Ubuntu -- cmake --build build -j 16",
            "sbatch -N 2 -n 8 -c 4 --gres=gpu:2 --mem=32G -t 12:00:00 demo.sh", "squeue -j 4123", "scancel 122",
            "mpirun -np 16 ./solve -ksp_rtol 1e-6 -ksp_monitor", "python -c \"print(1)\"",
            "cargo build", "dotnet test --no-build", "npm run build", "docker ps", "git diff --cached --stat"
        ];
        foreach (var (lang, _) in Locale.Languages)
        {
            var descriptions = examples.Select(cmd=>CommandGuide.Explain(cmd,lang)?.Display).ToArray();
            Check(descriptions.All(s=> !string.IsNullOrWhiteSpace(s) &&
                !s.Contains(GuideText.Label("@fallback",lang)) && !s.Contains('#')) &&
                descriptions[4]!.Contains("stencil") && descriptions[4]!.Contains("4096") &&
                descriptions[5]!.Contains("16") && descriptions[9]!.Contains("1e-6"), "translated command examples " + lang);
        }
        Check(examples.All(cmd => Locale.Languages.Select(l=>CommandGuide.Explain(cmd,l.Code)?.Text).Distinct().Count() >= 6),
            "explanations are localized separately from the original command");
        Check(Text("echo \"some text | rm -rf sample\"") == "输出文本" &&
              CommandGuide.Explain("cat <<'END'\nrm -rf sample\nEND") is {Caution:false} &&
              !Text("Get-Content 'unterminated; rm -rf anything").Contains("删除"), "quoted or malformed text is not executed");
        var chain = CommandGuide.Analyze("Get-Date\nGet-Location\nRemove-Item -Recurse demo\npwd\nls\nGet-Process");
        Check(chain is {Summary.Caution:true} && chain.Steps.Length==6 && chain.Steps[2].Line==3 &&
            chain.Summary.Display.Contains("删除"), "long sequences preserve risk and source order");
        Check(CommandGuide.Analyze(new string('(', 15000)) == null &&
            CommandGuide.Analyze(string.Concat(Enumerable.Repeat("Get-Date;", 10000))) is {Summary.Partial:true, Steps.Length: <= 256},
            "command reader limits nesting, input and output");
        foreach (var (script, meaning) in new (string,string)[] {
            ("npm run build","构建"), ("pnpm dev","开发脚本"), ("node --check app.js","语法"),
            ("cargo check --all-targets","Rust"), ("go test ./...","Go 测试"), ("javac Main.java","Java"),
            ("mvn test","Maven"), ("docker build .","容器镜像"), ("kubectl get pods","Kubernetes"),
            ("python -m venv .venv","虚拟环境"), ("python -c \"print('hello')\"","打印结果"),
            ("node -e \"fs.readFileSync('demo.txt')\"","读取文件"),
            ("sqlite3 sample.db 'SELECT count(*) FROM items'","查询数据库"),
            ("sbatch -N 2 -n 8 --gres=gpu:2 job.sh","2 个节点，请求 8 个任务"),
            ("mpirun -np 4 ./solve -ksp_type cg -pc_type jacobi","共轭梯度法"),
            ("$a=Get-Content log.txt | Select-Object -Skip 4 -First 7","跳过前 4 项，取接下来的 7 项"),
            ("Get-Content 'sample; rm -rf fake' # Stop-Process","读取文件") })
            Check(Text(script).Contains(meaning), "command guide sample " + meaning);
        Check(CommandGuide.Explain("python -c \"print('shutil.rmtree(path)')\"") is { Caution: false } &&
              CommandGuide.Explain("python -c \"shutil.rmtree(path)\"") is { Caution: true },
              "a string in an inline script is not a function call");
        Check(CommandGuide.Explain("git status > report.txt") is { Caution:true } &&
            CommandGuide.Explain("git status 2>$null") is { Caution:false }, "distinguish overwrite from discarded error stream");
        Check(Text("Get-Process | Sort-Object CPU -Descending | Select-Object -First 10") ==
            "查看进程，按累计 CPU 时间降序排列，取前 10 项", "describe a PowerShell pipeline");
        Check(Text("ssh gpu01 \"squeue -u $USER\"") == "在 SSH 远端查询指定用户的 Slurm 作业", "explain a remote Slurm command");
        Check(CommandGuide.Explain("ssh node 'pwd && rm -r sample'") is { Caution: true } &&
            Text("ssh node 'pwd && rm -r sample'").Contains("前一步成功后") &&
            Text("git commit -n").Contains("本地提交"), "notice remote changes and preserve subcommand-specific flags");
        Check(Text("wsl -d Ubuntu -- bash -lc 'cmake --build build -j 16'") == "在 WSL 中构建 CMake 项目，最多并行执行 16 个任务",
            "nested WSL build and parallelism");
        Check(Text("mpiexec -n 8 ./solve -ksp_monitor").Contains("8 个进程") &&
            Text("mpiexec -n 8 ./solve -ksp_monitor").Contains("PETSc"), "MPI and PETSc monitor");
        Check(CommandGuide.Explain("git reset --hard HEAD~1") is { Caution: true, Partial: false } &&
            CommandGuide.Explain("git clean -nd") is { Caution: false }, "distinguish destructive reset from clean preview");
        Check(CommandGuide.Explain("Remove-Item -Recurse test -WhatIf") is { Caution: false } &&
            CommandGuide.Explain("scancel 1234") is { Caution:true }, "preview flags and job cancellation");
        Check(Text("git status --short; custom-task").StartsWith("部分操作") &&
            Text("unknown-tool --flag") == "" && Text("echo 'rm -rf test; git reset --hard'")=="输出文本", "no fabricated meanings for opaque or quoted commands");
        Check(!Text("git add confidential.data").Contains("confidential") && !Text("echo TOKEN=example").Contains("example"),
            "do not echo arbitrary arguments");
        Check(Text("@'\nrm -rf example\n'@ | py -3.14 -").Contains("Python") &&
            CommandGuide.Explain("@'\nrm -rf example\n'@ | py -3.14 -") is { Caution: false }, "do not interpret heredoc content as shell commands");
        Check(Options.RestoreSettings("{\"Language\":\"zh-CN\"}").GuideMode == "hover" &&
            !Options.RestoreSettings("{\"Language\":\"zh-CN\",\"ChineseGuide\":\"off\"}").ShowExplanations &&
            Options.RestoreSettings("{}").ShowExplanations && new Options().ShowExplanations, "default guide and saved preferences");
    }

    // Input is a stream of JSON strings. Emit aggregate counters only.
    static int GuideBench()
    {
        Console.InputEncoding = Encoding.UTF8;
        List<string> scripts = [];
        while (Console.ReadLine() is { } line)
            if (JsonSerializer.Deserialize<string>(line) is { } script) scripts.Add(script);
        if (scripts.Count == 0) return 1;
        long Memory() { GC.Collect(); GC.WaitForPendingFinalizers(); return GC.GetTotalMemory(true); }
        long before = Memory();
        var warm = CommandGuide.Explain("Get-Process | Sort-Object CPU -Descending | Select-Object -First 10");
        long after = Memory();
        var cache = new Explanation?[scripts.Count];
        var watch = Stopwatch.StartNew();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i=0; i<scripts.Count; i++) cache[i] = CommandGuide.Explain(scripts[i]);
        watch.Stop();
        long transient = GC.GetAllocatedBytesForCurrentThread() - allocated;
        long retained = Memory();
        Console.WriteLine($"entries={CommandGuide.DictionaryEntries} commands={scripts.Count} matched={cache.Count(x => x != null)} partial={cache.Count(x=>x?.Partial==true)} unknown={cache.Count(x=>x==null)}");
        Console.WriteLine($"initial_managed_bytes={after-before} retained_cache_bytes={retained-after} all_allocations={transient} elapsed_ms={watch.ElapsedMilliseconds}");
        GC.KeepAlive(warm); GC.KeepAlive(scripts); GC.KeepAlive(cache);
        return 0;
    }
}
