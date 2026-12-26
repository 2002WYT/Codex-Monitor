namespace CodexMonitor;

internal static partial class CommandGuide
{
    // These mappings describe the invocation. They do not claim to know what
    // a user's binary implements or imply the target exists or succeeded.
    static readonly Dictionary<string,string> extensions = MakeMap("""
Python py pyw pyz
JavaScript js mjs cjs
TypeScript ts mts cts tsx
PowerShell ps1
Shell sh
Bash bash
Zsh zsh
Fish fish
CMD bat cmd
Ruby rb
Perl pl
PHP php
Lua lua
Julia jl
R r
MATLAB m
Groovy groovy
Kotlin kts
C# csx
F# fsx
Scala sc scala
Swift swift
Dart dart
Elixir exs
Erlang escript
Tcl tcl
AWK awk
Haskell hs
OCaml ml
SQL sql
Clojure clj
Racket rkt
Scheme scm
VBScript vbs
AutoHotkey ahk
Nushell nu
Deno deno
""");
    static readonly Dictionary<string,string> compilers = MakeMap("""
C gcc cc tcc icc icx
C++ g++ c++ icpc icpx clang++ cl
C/C++ clang zig-cc
Objective-C objc
CUDA nvcc
HIP hipcc
Fortran gfortran ifort ifx flang nvfortran
MPI/C mpicc
MPI/C++ mpicxx mpic++
MPI/Fortran mpifort mpif90
Rust rustc
Java javac
Kotlin kotlinc
Scala scalac
C# csc mcs
F# fsc
VisualBasic vbc
Swift swiftc
Zig zig
Haskell ghc
OCaml ocamlc ocamlopt
Pascal fpc
D dmd ldc2 gdc
Nim nim
Erlang erlc
Elixir elixirc
WebAssembly emcc em++ wat2wasm
Go go-build
Solidity solc
VHDL ghdl
Verilog iverilog
GLSL glslangvalidator
Sass sass
Less lessc
CoffeeScript coffee
Protobuf protoc
""");
    static readonly Dictionary<string,string> runtimes = MakeMap("""
Ruby ruby irb
Lua lua luajit lua5.4 lua5.3
Perl perl
PHP php
R rscript
Julia julia
Scala scala
Kotlin kotlin
Groovy groovy
Tcl tclsh wish
Swift swift
Elixir elixir iex-ex
Erlang escript erl
Haskell runhaskell runghc
OCaml ocaml
Clojure clojure clj bb
Racket racket
Scheme guile
Lisp sbcl clisp
Dart dart
MATLAB matlab
Octave octave octave-cli
SAS sas
Wolfram wolframscript
F# fsi
C# csi dotnet-script
.NET mono
WebAssembly wasmtime wasmer
Prolog swipl
Nushell nu
Deno deno
Rebol rebol
Fortran fpm
""");
    static Dictionary<string,string> MakeMap(string table)
    {
        var result = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in table.Split('\n',StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split(' ',StringSplitOptions.RemoveEmptyEntries);
            foreach (var command in parts.Skip(1)) result.Add(command,parts[0]);
        }
        return result;
    }

    sealed partial class Reader
    {
        static readonly Regex safeName = new(@"\A[\p{L}\p{Nd}][\p{L}\p{Nd}_.+ -]{0,39}\z", RegexOptions.CultureInvariant);
        static readonly Regex privateName = new(@"(?i)password|passwd|credential|secret|token|^sk-|^gh[pousr]_|[\da-f]{20}", RegexOptions.CultureInvariant);
        bool Program(string op, string[] args, int line, string scope)
        {
            string sub = args.Length > 1 ? args[1] : "";
            bool Say(string operation, string value)
            {
                AddLabel(line, scope, operation, value);
                return true;
            }
            if (args.Length == 2 && sub is "--version" or "-V" && (runtimes.ContainsKey(op) || compilers.ContainsKey(op)))
            { Add(line,scope,"查看工具版本"); return true; }
            string? family = op switch
            {
                "mvn" or "mvnw" => "Maven", "gradle" or "gradlew" => "Gradle", "sbt" => "Scala",
                "bazel" or "bazelisk" => "Bazel", "meson" => "Meson", "xcodebuild" => "Xcode",
                "mix" => "Elixir", "cabal" or "stack" => "Haskell", "zig" => "Zig", "swift" => "Swift",
                "dart" => "Dart", "flutter" => "Flutter", "julia" => "Julia", "fpm" => "Fortran",
                "composer" => "PHP", "gem" or "bundle" => "Ruby", "pip3" => "Python",
                "luarocks" => "Lua", "brew" => "Homebrew", "conda" => "Conda",
                "ant" => "Ant", "v" => "V", "nim" => "Nim", "scala-cli" => "Scala", _ => null
            };
            if (family != null)
            {
                if (args.Contains("test") || args.Contains("check") || args.Contains("verify")) return Say("@test",family);
                if (sub is "run" or "start" or "exec") return Say("@run",family);
                if (sub is "build" or "compile" or "package" or "assemble" or "setup" || args.Contains("build")) return Say("@build",family);
                if (sub is "add" or "install" or "require") return Say("@install",family);
            }
            if (op=="ts-node" || op=="tsx") return Say("@run","TypeScript");
            if (op=="java" && sub=="-jar") return Say("@run","Java JAR");
            if (op=="dotnet" && sub.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)) return Say("@run",".NET");
            if (op=="dotnet" && sub=="fsi") return Say("@run","F#");
            if (compilers.TryGetValue(op,out var lang) && op!="nvcc") return Say("@compile",lang);
            if (runtimes.TryGetValue(op,out lang)) return Say("@run",lang);
            if (op is "perl6" or "raku") return Say("@run","Raku");
            if (op is "clippy-driver" or "rust-analyzer") return Say("@check","Rust");
            return false;
        }

        void LaunchedProgram(string[] args, int line)
        {
            int j=1;
            while (j < args.Length && args[j].StartsWith('-'))
            {
                string flag=args[j++];
                if (flag=="--") break;
                if (flag is "-np" or "-n" or "--ntasks" or "--np" or "--n" or "-c" or "-N" or "--nodes"
                    or "--host" or "-H" or "--hostfile" or "--bind-to" or "--map-by" or "--cpus-per-task"
                    or "--gres" or "-p" or "--partition" or "-t" or "--time" or "--gpus" or "--mem") j++;
                else if (flag is not ("--oversubscribe" or "--allow-run-as-root" or "--exclusive" or "--pty")
                         && !flag.Contains('=') && !char.IsAsciiDigit(flag[^1])) return;
            }
            if (j<args.Length) ByPath(args[j],args[j..],line,"",true);
        }

        bool ByPath(string executable, string[] args, int line, string scope, bool launched=false)
        {
            string path = executable.Replace('\\','/');
            string name = path[(path.LastIndexOf('/')+1)..];
            if (name.Length == 0 || name.Contains('$') || name.Contains('*') || name.Contains('?') ||
                path.Contains("://") || path.Contains((char)96)) return false;
            int dot = name.LastIndexOf('.');
            string extension = dot < 0 ? "" : name[(dot+1)..].ToLowerInvariant();
            bool local = path.StartsWith("./",StringComparison.Ordinal);
            if (extensions.TryGetValue(extension,out var script))
            {
                AddLabel(line,scope,"@script",script);
                return true;
            }
            if (!path.Contains('/') && extension is not ("exe" or "com" or "appimage" or "bin" or "run")) return false;
            if (safeName.IsMatch(name) && !privateName.IsMatch(name))
                AddLabel(line,scope,local && path.LastIndexOf('/')==1 ? "@local" : "@binary", name);
            else AddLabel(line,scope,"@unnamed","");
            if (Digits(args,"--size") is {Length:>0} n) AddLabel(line,"","@size",n);
            if (Digits(args,"--threads") is {Length:>0} threads) AddLabel(line,"","@threads",threads);
            if (args.TakeWhile(x=>x!="--").Contains("--verify")) AddLabel(line,"","@verify","");
            if (!launched && Hpc(args,out _) is { } note) Add(line,"",note);
            return true;
        }
    }
}
