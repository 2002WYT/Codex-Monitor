namespace CodexMonitor;

internal static partial class CommandGuide
{
    sealed partial class Reader
    {
        // Mask strings and comments before looking for operations in inline
        // Python/JS. Never resolve imports or open the file a command mentions.
        static string Mask(string source, bool python)
        {
            var s = source.ToCharArray();
            char quote = '\0'; bool triple = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = source[i];
                if (quote != '\0')
                {
                    s[i] = ' ';
                    if (c == '\\' && i+1 < s.Length) { s[++i] = ' '; continue; }
                    if (c == quote)
                    {
                        if (!triple) quote = '\0';
                        else if (i+2 < s.Length && source[i+1]==quote && source[i+2]==quote)
                        { s[++i] = ' '; s[++i] = ' '; quote = '\0'; }
                    }
                }
                else if (c is '\'' or '"' || !python && c == (char)96)
                {
                    quote = c; s[i]=' ';
                    triple = python && i+2<s.Length && source[i+1] == c && source[i+2] == c;
                    if (triple) { s[++i]=' '; s[++i]=' '; }
                }
                else if (python && c=='#' || !python && c=='/' && i+1<s.Length && source[i+1]=='/')
                {
                    while(i<s.Length && source[i]!='\n') s[i++]=' ';
                }
                else if (!python && c=='/' && i+1<s.Length && source[i+1]=='*')
                {
                    int end=source.IndexOf("*/",i+2,StringComparison.Ordinal);
                    if (end<0) end=s.Length-2;
                    while(i<=end+1) s[i++]=' ';
                    i--;
                }
            }
            return new string(s);
        }
        static readonly Dictionary<string,string> calls = new()
        {
            ["read_csv"]="读取 CSV 表格", ["read_excel"]="读取 Excel 表格", ["read_parquet"]="读取 Parquet 表格",
            ["to_csv"]="导出 CSV 表格", ["to_excel"]="导出 Excel 表格", ["to_parquet"]="写入 Parquet 文件",
            ["read_text"]="读取文本文件", ["read_bytes"]="读取二进制文件", ["readFileSync"]="读取文件",
            ["write_text"]="写入文本文件", ["write_bytes"]="写入二进制文件", ["writeFileSync"]="写入文件",
            ["listdir"]="列出目录内容", ["rglob"]="递归匹配文件", ["glob"]="按模式匹配路径",
            ["unlink"]="删除文件", ["rmtree"]="递归删除目录", ["unlinkSync"]="删除文件", ["rmSync"]="删除指定路径",
            ["replace"]="替换内容", ["splitlines"]="按行拆分文本", ["groupby"]="按条件分组",
            ["loads"]="解析序列化数据", ["dumps"]="生成序列化数据", ["plot"]="绘制曲线", ["scatter"]="绘制散点图",
            ["savefig"]="保存图形", ["train_test_split"]="划分训练集与测试集", ["backward"]="执行反向传播",
            ["is_available"]="检查组件可用性", ["print"]="打印结果", ["fetch"]="请求网络资源",
            ["connect"]="建立连接", ["execute"]="执行数据操作", ["execFileSync"]="运行外部程序"
        };
        static readonly Regex functions = new(@"\b([a-zA-Z_]\w{0,48})\s*\(", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(40));
        void Inline(string code, bool python, int line, string scope)
        {
            partial = true;
            var mask = Mask(code,python);
            int before = steps.Count;
            var seen = new HashSet<string>();
            foreach (Match m in functions.Matches(mask))
            {
                var name=m.Groups[1].Value;
                if (!calls.TryGetValue(name, out var description) || !seen.Add(name)) continue;
                bool risk=name is "unlink" or "rmtree" or "rmSync" or "unlinkSync" or "write_text" or "write_bytes" or "writeFileSync";
                Add(line,scope,description,risk);
            }
            if (steps.Count==before) Add(line,scope,python?"运行内嵌 Python 代码":"运行内嵌 JavaScript 代码");
        }
        bool Language(string op, string[] args, string? input, int line, string scope)
        {
            string First(int n) => n<args.Length ? args[n] : "";
            string sub=First(1);
            if (op is "npm" or "pnpm" or "yarn" or "bun" or "npx")
            {
                if (op=="npx")
                {
                    Add(line,scope,sub switch { "tsc"=>"调用 TypeScript 编译器", "playwright"=>"调用 Playwright 浏览器工具",
                        "eslint"=>"检查前端源码", _=>"运行 Node.js 包提供的命令" });
                    return true;
                }
                var task=sub=="run"?First(2):sub;
                string? note=task switch
                {
                    "test"=>"运行项目测试", "dev"=>"运行项目的开发脚本", "start"=>"运行项目启动脚本",
                    "build"=>"执行前端构建脚本", "lint"=>"检查代码规范", "install" or "i" or "add"=>"安装 JavaScript 项目依赖",
                    "ci"=>"按锁文件重新安装项目依赖", "publish"=>"发布软件包",
                    "remove" or "uninstall"=>"移除项目依赖", "list" or "ls"=>"列出已安装依赖",
                    _ when sub=="run"=>"调用自定义项目脚本", _=>null
                };
                if (note==null) return false;
                Add(line,scope,note,task is "publish" or "remove" or "uninstall"); return true;
            }
            if (op is "psql" or "mysql" or "sqlite3")
            {
                string query = Option(args,"-c","-e","--command","--execute");
                if (op=="sqlite3") query=args.LastOrDefault() ?? "";
                if (input!=null) query=input;
                string sql = Mask(query,false).Trim().ToUpperInvariant();
                var kind = sql.Split([' ','\n','\t'],2)[0];
                bool dangerous = Regex.IsMatch(sql,@"(?:^|;)\s*(?:DELETE|TRUNCATE|DROP|UPDATE|ALTER)\b");
                if (!dangerous && kind is not ("SELECT" or "INSERT" or "EXPLAIN" or "CREATE" or "WITH")) return false;
                Add(line,scope,dangerous?"包含可能修改或删除数据的 SQL 操作":kind switch
                    { "SELECT"=>"查询数据库记录", "EXPLAIN"=>"查看查询执行计划", "INSERT"=>"向数据库写入记录", "CREATE"=>"创建数据库对象", _=>"执行 SQL 查询" },dangerous);
                partial |= sql.TrimEnd(';').Contains(';'); return true;
            }
            var python=op is "python" or "py" or "python3" or "python2" || op.StartsWith("python3.",StringComparison.Ordinal);
            if (!python && op is not ("node" or "nodejs" or "deno")) return false;
            if (sub is "--version" or "-V" || !python && sub=="-v") { Add(line,scope,"查看解释器版本");return true; }
            if (sub is "--help" or "-h") { Add(line,scope,"查看解释器帮助");return true; }
            int j=1;
            while(j<args.Length && (args[j] is "-B" or "-u" or "-I" or "-O" || op=="py" && args[j].StartsWith("-3"))) j++;
            string arg = First(j);
            if (python && arg=="-m")
            {
                string module=First(j+1);
                string? note=module switch
                {
                    "pytest" or "unittest"=>"运行 Python 测试", "venv"=>"创建 Python 虚拟环境", "http.server"=>"启动 Python HTTP 文件服务",
                    "compileall" or "py_compile"=>"编译 Python 字节码", "pip"=>extra.GetValueOrDefault("pip "+First(j+2)) ?? "管理 Python 软件包",
                    "json.tool"=>"校验并格式化 JSON", _=>"运行 Python 模块"
                };
                Add(line,scope,note);return true;
            }
            if (arg is "-c" or "-e" or "--eval" or "-p") Inline(First(j+1),python,line,scope);
            else if (input!=null && arg is "" or "-") Inline(input,python,line,scope);
            else if (arg.Length==0) Add(line,scope,python?"调用 Python 解释器":"调用 JavaScript 运行时");
            else if (arg=="-") { Add(line,scope,python?"运行标准输入中的 Python 代码":"运行标准输入中的 JavaScript 代码");partial=true; }
            else if (!python && arg=="--check") Add(line,scope,"检查 JavaScript 语法");
            else if (!python && arg=="--test") Add(line,scope,"运行 Node.js 测试");
            else if (arg.StartsWith('-')) return false;
            else Add(line,scope,python?"运行 Python 脚本":"运行 JavaScript 脚本");
            return true;
        }
    }
}
