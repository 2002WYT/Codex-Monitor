namespace CodexMonitor;

internal sealed record GuideStep(int Line, string Action, bool Caution, bool Setup);
internal sealed record AnalysisResult(Explanation Summary, GuideStep[] Steps);

internal static partial class CommandGuide
{
    internal static AnalysisResult? Analyze(string? source, string language = "zh-CN")
    {
        if (string.IsNullOrWhiteSpace(source)) return null;
        try { return new Reader(language).Analyze(source); }
        catch (RegexMatchTimeoutException) { return null; }
    }

    sealed partial class Reader(string language)
    {
        string? piped;
        internal AnalysisResult? Analyze(string input)
        {
            partial = input.Length > MaxChars || input.EndsWith('…');
            Walk(input[..Math.Min(input.Length, MaxChars)], 1, "", 0, false);
            if (steps.Count == 0) return null;
            var core = steps.Where(s => !s.Setup).ToArray();
            if (core.Length == 0 && partial) return null;
            var actions = (core.Length > 0 ? core : steps.ToArray()).DistinctBy(s => s.Action).ToArray();
            var key = actions.Length > 4 ? actions.OrderByDescending(s => s.Caution).Take(3) : actions;
            string summary = string.Join(GuideText.Joiner(language), key.Select(x => x.Action));
            if (actions.Length > 4) summary += " · " + GuideText.Label("@more",language,actions.Length.ToString());
            return new(new(summary, partial, steps.Any(s => s.Caution),language), steps.ToArray());
        }
        void Add(int line, string context, string text, bool danger = false, bool setup = false)
        {
            if (steps.Count >= MaxParts) { partial = true; return; }
            if (setup && !prepares.Add(text)) return;
            var translated = GuideText.Phrase(text,language);
            if (translated == null) { partial=true; translated = GuideText.Label(danger ? "@danger" : "@fallback",language); }
            steps.Add(new(line, GuideText.Context(context,language) + translated, danger, setup));
        }
        void AddLabel(int line, string scope, string key, string value)
        {
            if (steps.Count>=MaxParts) { partial=true; return; }
            steps.Add(new(line,GuideText.Context(scope,language)+GuideText.Label(key,language,value),false,false));
        }
        void Walk(string source, int line, string context, int nesting, bool unix)
        {
            if (nesting > MaxDepth || remaining <= 0) { partial = true; return; }
            string? parent = piped;
            piped = null;
            foreach (var segment in Scan(source, line, unix))
            {
                string? data = segment.Join == "|" ? piped : null;
                piped = null;
                var lead = segment.Join switch
                {
                    "&&" => "前一步成功后", "||" => "前一步失败后", "&" => "另行", _ => ""
                };
                Handle(segment.Words, segment.Line, context + lead, nesting, unix, data);
            }
            piped = parent;
        }
        static string Base(string command)
        {
            int last = Math.Max(command.LastIndexOf('\\'), command.LastIndexOf('/'));
            string op = command[(last+1)..].ToLowerInvariant();
            return op.EndsWith(".exe", StringComparison.Ordinal) ? op[..^4] : op;
        }
        void Handle(Word[] words, int line, string scope, int nesting, bool unix, string? input)
        {
            int at = 0;
            if (words[0].Value == "&" && words[0].Kind == Form.Word) at++;
            if (at == words.Length) { partial = true; return; }
            var head = words[at];
            bool assignment = head.Kind == Form.Word && head.Value.StartsWith('$') &&
                (head.Value.EndsWith('=') || at+1 < words.Length && words[at+1].Value is "=" or "+=" or "-=");
            if (assignment)
            {
                at += head.Value.EndsWith('=') ? 1 : 2;
                if (at >= words.Length) { partial = true; return; }
                if (head.Value.StartsWith("$env:", StringComparison.OrdinalIgnoreCase))
                    Add(line, scope, "设置当前进程的环境变量", setup: true);
                else if (head.Value.StartsWith("$ErrorActionPreference", StringComparison.OrdinalIgnoreCase))
                    Add(line, scope, "设置 PowerShell 的错误处理方式", setup: true);
                else if (head.Value.StartsWith("$OutputEncoding", StringComparison.OrdinalIgnoreCase))
                    Add(line, scope, "设置外部程序的文本编码", setup: true);
                head = words[at];
                if (head.Kind is Form.Quoted or Form.Data || head.Value.StartsWith('$') && words.Length == at+1 ||
                    int.TryParse(head.Value, out _))
                {
                    if (head.Kind == Form.Data) partial = true;
                    return;
                }
            }
            if (head.Kind == Form.Data)
            {
                piped = head.Value;
                if (words.Length != at+1) partial = true;
                return;
            }
            if (head.Kind == Form.Quoted && at == 0 && !unix) { partial = true; return; }
            if (head.Kind == Form.Expression)
            {
                Walk(head.Value, line, scope, nesting+1, unix);
                if (words.Length > at+1 && !words[at+1].Value.StartsWith('.')) partial = true;
                return;
            }
            if (head.Kind == Form.Block) { partial = true; return; }
            var path = head.Value.Replace('\\', '/');
            bool relative = path.StartsWith("./") || path.StartsWith("../");
            string op = relative ? head.Value : Base(head.Value);
            if (op is "function" or "filter" or "class" or "enum")
            {
                Add(line, scope, "定义函数或类型", setup:true); return;
            }
            if (op is "if" or "elseif" or "else" or "foreach" or "while" or "for" or "try" or "catch" or "finally" or "switch" or "do")
            {
                string condition = op switch
                {
                    "foreach" or "for" or "while" or "do" => "循环中",
                    "catch" => "出错时", "finally" => "结束时", "try" => "尝试", _ => "按条件"
                };
                foreach (var token in words.Skip(at+1))
                {
                    if (token.Kind == Form.Block)
                    {
                        Walk(token.Value, line, scope + condition, nesting+1, unix);
                    }
                    else if (token.Kind == Form.Expression && token.Value.TrimStart().StartsWith("Test-Path", StringComparison.OrdinalIgnoreCase))
                        Add(line, scope, "检查路径是否存在");
                }
                partial = true; // Conditions and loop counts are never evaluated.
                return;
            }
            if (head.Value.StartsWith('[') || head.Value.StartsWith('$'))
            {
                var kind = ManagedCall(head.Value, out bool caution, out bool setup);
                if (kind != null) Add(line, scope, kind, caution, setup);
                else if (!head.Value.StartsWith("$_", StringComparison.Ordinal) && !head.Value.StartsWith("$null", StringComparison.OrdinalIgnoreCase))
                    partial = true;
                foreach (var arg in words.Skip(at+1).Where(w => w.Kind == Form.Expression))
                    if (LooksLikeCommand(arg.Value)) Walk(arg.Value, line, scope, nesting+1, unix);
                return;
            }
            if (op is "sudo" or "env" or "command" or "exec" or "nohup" or "time" or "timeout")
            {
                if (op == "sudo") scope += "以 sudo 身份";
                int j = at+1;
                if (op=="timeout" && j < words.Length && char.IsAsciiDigit(words[j].Value.FirstOrDefault())) j++;
                while (j < words.Length && (op == "env" && words[j].Value.Contains('=') || words[j].Value is "-n" or "--")) j++;
                if (j >= words.Length || nesting >= MaxDepth) { partial = true; return; }
                Handle(words[j..], line, scope, nesting+1, unix, input); return;
            }

            var args = new List<string> { op };
            string? redirect = null;
            var blocks = new List<Word>();
            for (int i = at + 1; i < words.Length; i++)
            {
                var token = words[i];
                if (token.Kind == Form.Data) { input = token.Value; continue; }
                if (token.Kind == Form.Word && token.Value is ">" or ">>")
                {
                    if (++i >= words.Length) { partial = true; break; }
                    if (words[i].Value is not ("$null" or "/dev/null" or "NUL" or "nul"))
                        redirect = token.Value == ">" ? "重定向输出，已有目标文件可能被覆盖" : "把输出追加到文件";
                    continue;
                }
                if (token.Kind is Form.Block or Form.Expression) { blocks.Add(token); continue; }
                args.Add(token.Value);
            }
            string[] a = args.ToArray();
            void Redirect()
            {
                if (redirect != null) Add(line, scope, redirect, true);
            }
            if (relative && ByPath(head.Value, a, line, scope)) { Redirect(); return; }
            if (Wrapper(op, a, line, scope, nesting, input)) { Redirect(); return; }

            foreach (var expression in blocks.Where(w => w.Kind == Form.Expression))
                if (LooksLikeCommand(expression.Value)) Walk(expression.Value, line, scope, nesting+1, unix);

            if (Language(op, a, input, line, scope)) { Redirect(); return; }
            if (Program(op, a, line, scope)) { Redirect(); return; }
            var text = Describe(a, out bool risk, out bool prep);
            if (text != null)
            {
                Add(line, scope, text, risk, prep);
                if (op is "mpiexec" or "mpirun" or "mpiexec.hydra" or "srun" or "orterun")
                    LaunchedProgram(a, line);
            }
            else if (!ByPath(head.Value, a, line, scope)) partial = true;

            foreach (var block in blocks.Where(w => w.Kind == Form.Block))
            {
                if (op is "foreach-object" or "%")
                {
                    if (block.Value.TrimStart().StartsWith("$_") && !block.Value.Contains(';'))
                        Add(line, scope, "逐项提取或转换数据");
                    else Walk(block.Value, line, scope+"对每一项", nesting+1, unix);
                }
                else if (op is "where-object" or "?" && !block.Value.Contains(';')) { }
                else partial = true;
            }
            Redirect();
        }
        static bool LooksLikeCommand(string value)
        {
            var trimmed = value.AsSpan().TrimStart();
            return !trimmed.IsEmpty && char.IsAsciiLetter(trimmed[0]) && trimmed.Contains(' ');
        }

        bool Wrapper(string op, string[] a, int line, string scope, int nesting, string? input)
        {
            bool shell = op is "bash" or "sh" or "dash" or "zsh" or "ksh" or "fish";
            if (op is not ("ssh" or "wsl" or "pwsh" or "powershell" or "cmd") && !shell) return false;
            int index = 1;
            if (op == "ssh")
            {
                while (index < a.Length && a[index].StartsWith('-'))
                {
                    string option = a[index++];
                    if (option == "--") break;
                    if (option is "-V" or "-G" or "-Q") { Add(line, scope, "查询 SSH 客户端信息"); return true; }
                    if (option.Length == 2 && "BbcDEeFIiJLlmOoPpQRSWw".Contains(option[1])) index++;
                }
                if (index >= a.Length) { partial = true; return true; }
                index++;
                if (index < a.Length && a[index] == "--") index++;
                if (index == a.Length)
                {
                    Add(line, scope, a.Contains("-N") ? "建立 SSH 连接，不启动远程命令" : "打开交互式 SSH 会话");
                    return true;
                }
                scope += "在 SSH 远端";
                shell = true;
            }
            else if (op == "wsl")
            {
                while (index < a.Length && a[index].StartsWith('-'))
                {
                    string flag = a[index++];
                    if (flag is "--" or "-e" or "--exec") break;
                    if (flag is "--list" or "-l" or "--status" or "--version")
                    { Add(line, scope, "查看 WSL 配置或发行版状态"); return true; }
                    if (flag is "--terminate" or "--shutdown" or "-t" or "--unregister")
                    { Add(line, scope, flag == "--unregister" ? "注销 WSL 发行版，删除对应数据" : "请求停止 WSL 实例", true); return true; }
                    if (flag is "-d" or "--distribution" or "-u" or "--user" or "--cd" or "--shell-type") index++;
                    else if (flag != "--system" && !flag.StartsWith("--distribution=")) { partial = true; return true; }
                }
                if (index >= a.Length) { Add(line, scope, "启动 WSL"); return true; }
                scope += "在 WSL 中";
                shell = true;
            }
            else
            {
                int c = Array.FindIndex(a, x => x.ToLowerInvariant() is "-c" or "-lc" or "-ic" or "-ilc" or "-command" or "/c" or "/k");
                if (c < 0)
                {
                    if (input != null) Walk(input, line, scope, nesting+1, shell);
                    else if (a.Any(x => x.Equals("-encodedcommand", StringComparison.OrdinalIgnoreCase)))
                    { Add(line, scope, "请求运行编码后的 PowerShell 脚本", true); partial = true; }
                    else Add(line, scope, shell ? "调用 Shell 解释器" : op == "cmd" ? "调用 Windows 命令处理器" : "调用 PowerShell");
                    return true;
                }
                index = c+1;
                if (index >= a.Length) { partial = true; return true; }
                if (shell) { Walk(a[index], line, scope, nesting+1, true); return true; }
            }
            if (a.Length-index == 1) Walk(a[index], line, scope, nesting+1, shell);
            else if (nesting >= MaxDepth) partial = true;
            else Handle(a.Skip(index).Select(x => new Word(x)).ToArray(), line, scope, nesting+1, shell, input);
            return true;
        }

        static string? ManagedCall(string method, out bool caution, out bool setup)
        {
            caution = false; setup = false;
            var key = method.ToLowerInvariant().Replace("[system.", "[");
            if (key.StartsWith("[console]::") && key.Contains("encoding"))
            { setup = true; return "设置终端文本编码"; }
            if (key.StartsWith("[text.encoding]") || key.StartsWith("[text.utf8encoding]"))
            { setup = true; return "处理文本编码"; }
            if (key.StartsWith("[io.path]::")) return "处理文件路径";
            if (key.StartsWith("[regex]::") || key.Contains("regularexpressions.regex]::")) return "使用正则表达式处理文本";
            if (key.StartsWith("[math]::")) return "进行数值计算";
            if (key.StartsWith("[convert]::frombase64")) return "解码 Base64 数据";
            if (key.StartsWith("[convert]::tobase64")) return "将数据编码为 Base64";
            if (key.StartsWith("[environment]::get")) return "读取系统环境信息";
            if (key.StartsWith("[diagnostics.process]::start")) return "启动外部程序";
            if (key.StartsWith("[io.file]::") || key.StartsWith("[io.directory]::"))
            {
                var verb = key[(key.IndexOf("::", StringComparison.Ordinal)+2)..];
                if (verb.StartsWith("read") || verb.StartsWith("openread")) return "读取文件内容";
                if (verb.StartsWith("write") || verb.StartsWith("create") && key.StartsWith("[io.file]"))
                { caution = true; return "写入文件，已有内容可能被覆盖"; }
                if (verb.StartsWith("append")) return "追加写入文件";
                if (verb.StartsWith("delete")) { caution = true; return "请求删除文件或目录"; }
                return verb switch
                {
                    "move" => "移动或重命名文件或目录", "copy" => "复制文件", "exists" => "检查文件或目录是否存在",
                    "createdirectory" => "创建目录", "getfiles" or "enumeratefiles" => "列出目录中的文件", _ => null
                };
            }
            if (key.EndsWith(".kill")) { caution = true; return "请求终止进程"; }
            if (key.EndsWith(".waitforexit")) return "等待进程退出";
            if (key.EndsWith(".replace")) return "替换文本";
            if (key.EndsWith(".split")) return "拆分字符串";
            return null;
        }
    }
}
