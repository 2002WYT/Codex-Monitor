namespace CodexMonitor;
public static class Demo
{
    public static Job[] Replay()
    {
        var state = new Correlator();
        var src = new Source { Id = "demo" };
        var now = DateTimeOffset.Now;
        void Sample(int n, int ago, string wd, string cmd, string output, int? code, double time, bool stream = false)
        {
            var c = new Cursor { Session = "demo-session-" + (120400 + n / 3), Turn = "demo", Dir = wd };
            string id = "demo-" + n;
            void Send(object obj)
            {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(obj);
                foreach (var a in Parser.Parse(bytes, c, DateTime.UtcNow)) state.Apply(src, new Entry(src.Id, Guid.NewGuid().ToString(), a, null));
            }
            var start = now.AddSeconds(-ago);
            Send(new { timestamp = start, type = "response_item", payload = new { type = "function_call", name = "exec_command", call_id = id, arguments = new { cmd, workdir = wd } } });
            if (stream) Send(new { timestamp = start.AddSeconds(time), type = "event_msg", payload = new { type = "exec_command_output_delta", call_id = id, delta = output, stream = "stdout" } });
            else Send(new { timestamp = start.AddSeconds(time), type = "function_call_output", call_id = id, output = new { output, exit_code = code, wall_time_seconds = time, session_id = code == null ? "218" : null } });
        }
        Sample(0, 114, @"D:\Lab\solver", "git status --short", " M src/solver.cpp\n M CMakeLists.txt", 0, .12);
        Sample(1, 89, @"D:\Lab\solver", "dotnet build -c Release", "生成成功。  0 个警告，0 个错误", 0, 2.61);
        Sample(2, 18, @"D:\Lab\solver", "dotnet test --no-build -c Release", "通过  86    失败  0    跳过  2\nTest Run Successful.", 0, 4.28);
        Sample(3, 98, "~/petsc", "wsl.exe -d Ubuntu-22.04 -- bash -lc \"git branch --show-current\"", "feature/ksp", 0, .2);
        Sample(4, 62, "~/petsc", "wsl -d Ubuntu-22.04 -- bash -lc \"cmake -S . -B build -G Ninja\"", "-- Found MPI 3.1\n-- Build files written to: /work/petsc/build", 0, 1.42);
        Sample(5, 26, "~/petsc", "wsl -d Ubuntu-22.04 -- bash -lc \"cmake --build build -j 8\"", "[ 71%] Building CXX object ksp/solver.cpp.o\n[ 78%] Linking static library libpetsc.a", null, 20, true);
        Sample(6, 110, "~/cuda-bench", "ssh gpu01 \"nvidia-smi -L\"", "GPU 0: NVIDIA A100 80GB PCIe", 0, .8);
        Sample(7, 52, "~/cuda-bench", "ssh gpu01 \"nvcc -O3 stencil.cu -o stencil\"", "stencil.cu(82): error: identifier 'gridN' is undefined", 1, 1.34);
        Sample(8, 12, "~/cuda-bench", "ssh gpu01 \"./stencil --size 4096 --verify\"", "Kernel  2.38 ms     Bandwidth  918 GB/s\nVerification PASSED", 0, 3.69);
        Sample(9, 108, "~/mpi-case", "ssh cpu02 \"hostname && nproc\"", "cpu02\n128", 0, .54);
        Sample(10, 46, "~/mpi-case", "ssh cpu02 \"mpirun --version\"", "mpirun (Open MPI) 4.1.5", 0, .41);
        Sample(11, 16, "~/mpi-case", "ssh -J login cpu02 \"mpirun -np 16 ./solve -ksp_monitor\"", " 12 KSP Residual norm  3.462832e-05\n 13 KSP Residual norm  8.704831e-06", null, 12);
        return state.Snapshot().OrderBy(x => x.Start).ToArray();
    }
}
