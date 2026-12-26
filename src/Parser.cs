namespace CodexMonitor;

public static class Parser
{
    static readonly Regex rc = new(@"(?im)^(?:Process exited with code|Exit code:|Process finished with exit code)\s*(-?\d+)\s*$");
    static readonly Regex pid = new(@"(?im)^Process running with session ID\s+([\w-]+)");
    static readonly Regex wall = new(@"(?im)^Wall time:\s*([\d.]+)\s*(?:s|seconds)");
    static readonly Regex boundary = new(@"(?m)^Output:\s*?\r?\n");
    static Phase State(string s) => s.ToLowerInvariant() switch
    {
        "completed" or "succeeded" or "success" => Phase.Success,
        "failed" or "error" => Phase.Failed,
        "denied" or "declined" or "rejected" => Phase.Denied,
        "cancelled" or "canceled" or "interrupted" or "aborted" => Phase.Cancelled,
        "running" or "inprogress" or "in_progress" => Phase.Running,
        "pending_approval" or "pendingapproval" => Phase.Approval,
        _ => Phase.Unknown
    };
    public static List<Item> Parse(ReadOnlyMemory<byte> bytes, Cursor cur, DateTime fallback)
    {
        try
        {
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 128 });
            var root = doc.RootElement;
            var p = root.Get("payload"); string type = root.S("type", "method");
            if (type == "session_meta")
            {
                cur.Session = p.S("id", "session_id"); cur.Dir = Privacy.Clean(p.S("cwd")); cur.Valid++; return [];
            }
            if (type == "turn_context")
            {
                cur.Turn = p.S("turn_id"); if (p.S("cwd") != "") cur.Dir = Privacy.Clean(p.S("cwd")); cur.Valid++; return [];
            }
            if (type.StartsWith("item/") || type.StartsWith("turn/")) p = root.Get("params");
            else if (type is "response_item" or "event_msg") type = p.S("type");
            else p = root;
            if (type is "message" or "reasoning" or "agent_message" or "user_message" or "token_count" or "additional_tools") return [];
            var obj = p.Get("item");
            string id = p.S("call_id", "itemId", "item_id", "callId", "id"); if (id == "") id = obj.S("id");
            string turn = p.S("turnId", "turn_id"); if (turn == "") turn = cur.Turn;
            string session = p.S("threadId", "thread_id", "session_id_thread"); if (session == "") session = cur.Session;
            DateTimeOffset at = DateTimeOffset.TryParse(root.S("timestamp", "time"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time : new DateTimeOffset(fallback.ToUniversalTime());
            var a = new Item { Id = id, At = at, Turn = turn, Session = session, Dir = cur.Dir, EventId = root.S("event_id", "eventId") };
            List<Item> result = [];
            switch (type)
            {
                case "task_complete":
                case "turn_completed":
                case "turn/completed":
                    if (p.Get("turn").S("id") is { Length: > 0 } tid) a.Turn = tid;
                    if (a.Turn == "") return [];
                    a.Kind = p.Get("turn").S("status") == "interrupted" ? Kind.Abort : Kind.End;
                    result.Add(a); break;
                case "task_started": case "turn_started": cur.Turn = turn; cur.Valid++; return [];
                case "turn_aborted": case "turn/aborted": a.Kind = Kind.Abort; a.Status = Phase.Cancelled; result.Add(a); break;
                case "function_call":
                case "custom_tool_call":
                case "exec_command":
                case "shell":
                case "shell_command":
                case "write_stdin":
                    var name = p.S("name").Split('.').Last(); if (name == "") name = type;
                    if (name is "exec" or "code_mode" or "codemode")
                    {
                        var script = p.S("input", "arguments", "code");
                        if (script.StartsWith('{')) { try { using var code = JsonDocument.Parse(script); script = code.RootElement.S("code", "input"); } catch (JsonException) { } }
                        result = CodeMode.Read(script, a);
                        if (result.Count == 0) cur.Ignored.Add(id);
                        if (result.Count > 1) cur.Parallel[id] = result.Count;
                        break;
                    }
                    if (name is not ("exec_command" or "shell" or "shell_command" or "write_stdin")) { cur.Ignored.Add(id); return []; }
                    var v = p.Get("arguments"); if (v.ValueKind == JsonValueKind.Undefined) v = p.Get("input");
                    using (var arg = v.ValueKind == JsonValueKind.String ? JsonDocument.Parse(v.ToString()) : null)
                    {
                        var data = arg?.RootElement ?? (v.ValueKind == JsonValueKind.Object ? v : p);
                        a.Cmd = data.Command(); a.Pid = data.S("session_id", "sessionId");
                        a.Kind = name == "write_stdin" ? Kind.Poll : Kind.Start;
                        if (a.Kind == Kind.Poll) a.Body = data.S("chars");
                        if (data.S("workdir", "cwd") is { Length: > 0 } dir) a.Dir = dir;
                        if (a.Cmd != "" || a.Pid != "") result.Add(a);
                    }
                    break;
                case "function_call_output":
                case "custom_tool_call_output":
                    if (cur.Ignored.Remove(id)) return [];
                    var output = p.Get("output");
                    string raw = output.ValueKind == JsonValueKind.Object ? output.GetRawText() : output.Content();
                    if (type == "custom_tool_call_output")
                    {
                        var cut = boundary.Match(raw);
                        if (cut.Success && cut.Index < 300 && (raw.TrimStart().StartsWith("Script ") || raw.TrimStart().StartsWith("Wall time:"))) raw = raw[(cut.Index + cut.Length)..];
                        a.Wrapped = true;
                    }
                    if (cur.Parallel.TryGetValue(id, out var count))
                    {
                        // Only split an ordered result vector. An arbitrary printout has no reliable mapping.
                        if (raw.TrimStart().StartsWith('['))
                        {
                            try
                            {
                                using var arr = JsonDocument.Parse(raw);
                                if (arr.RootElement.GetArrayLength() == count)
                                {
                                    int n = 0; foreach (var x in arr.RootElement.EnumerateArray())
                                        result.AddRange(Return(a with { Id = id + "#" + n++ }, x.ToString()));
                                }
                            }
                            catch (JsonException) { }
                        }
                        if (result.Count == 0) for (int i = 0; i < count; i++) result.Add(a with { Id = id + "#" + i, Kind = Kind.Result, Body = "并行返回缺少对应标识，无法分配输出。" });
                        foreach (var part in result) part.ParallelCalls = count;
                    }
                    else if (output.ValueKind == JsonValueKind.Object && (output.S("stdout", "stderr") != "")) result = Structured(a, output);
                    else result.AddRange(Return(a, raw));
                    break;
                case "exec_command_begin":
                case "item/started":
                case "item_started":
                case "exec_command_end":
                case "item/completed":
                case "item_completed":
                    bool starting = type is "exec_command_begin" or "item/started" or "item_started";
                    if (type is not ("exec_command_begin" or "exec_command_end"))
                    {
                        // Rollout event_msg records and app-server notifications use different
                        // casing. A Code Mode call may contain many independent item IDs.
                        if (obj.S("type") is not ("CommandExecution" or "commandExecution" or "command_execution")) return [];
                        if (obj.S("id", "item_id", "itemId") is { Length: > 0 } executionId) a.Id = executionId;
                        a.Execution = true;
                        a.StartedAt = Milliseconds(p, "started_at_ms", "startedAtMs") ?? Milliseconds(obj, "started_at_ms", "startedAtMs");
                        a.At = starting ? a.StartedAt ?? at :
                            Milliseconds(p, "completed_at_ms", "completedAtMs") ?? Milliseconds(obj, "completed_at_ms", "completedAtMs") ?? at;
                        if (a.StartedAt > a.At) a.StartedAt = null;
                        p = obj;
                    }
                    a.Cmd = ExecutionCommand(p); if (p.S("cwd", "workdir") is { Length: > 0 } wd) a.Dir = wd;
                    a.Pid = p.S("processId", "process_id", "session_id");
                    if (starting) { a.Kind = Kind.Start; a.Status = Phase.Running; result.Add(a); }
                    else { a.Summary = true; result = Structured(a, p); }
                    break;
                case "item/commandExecution/outputDelta":
                case "exec_command_output_delta":
                case "output_delta":
                    a.Kind = Kind.Delta; a.Body = p.S("delta", "text"); a.Stream = p.S("stream").ToLowerInvariant();
                    if (a.Body == "" && p.S("chunk", "deltaBase64") is { Length: > 0 } b64) a.Body = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                    a.Status = Phase.Running; result.Add(a); break;
                case "item/commandExecution/requestApproval":
                case "exec_approval_request":
                    a.Kind = Kind.State; a.Status = Phase.Approval; a.Cmd = p.Command(); result.Add(a); break;
                case "exec_approval_response":
                case "command_status":
                    a.Kind = Kind.State; a.Status = State(p.S("status", "decision")); result.Add(a); break;
                case "item/commandExecution/terminalInteraction":
                case "terminal_interaction":
                    a.Kind = Kind.Input; a.Pid = p.S("processId", "session_id"); a.Body = p.S("stdin", "chars"); result.Add(a); break;
                default: return [];
            }
            foreach (var ev in result)
            {
                if (ev.Id == "") ev.Id = "offset-" + cur.Offset;
                ev.Cmd = Privacy.Clean(ev.Cmd); ev.Dir = Privacy.Clean(ev.Dir);
                ev.Truncated = ev.Body.Contains("tokens truncated", StringComparison.OrdinalIgnoreCase) || ev.Body.Contains("output truncated", StringComparison.OrdinalIgnoreCase) || ev.Body.Contains("Output exceeded");
                if (ev.Kind is Kind.Input or Kind.Poll) ev.Body = ev.Body.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\x03", "[Ctrl+C]\n");
                ev.Body = Privacy.Clean(ev.Body);
                var inputKey = ev.Pid == "" ? "item:" + ev.Id : "process:" + ev.Pid;
                if (ev.Kind is Kind.Input or Kind.Poll)
                {
                    if (ev.Body.Length > 0 && (cur.ProtectedInput.Contains(inputKey) || cur.ProtectedInput.Contains("item:" + ev.Id)))
                    {
                        if (ev.Body.Contains('\n'))
                        {
                            cur.ProtectedInput.Remove(inputKey); cur.ProtectedInput.Remove("item:" + ev.Id);
                        }
                        ev.Body = "[敏感输入已隐藏]\n";
                    }
                }
                else if (ev.Body.Length > 0 && Regex.IsMatch(ev.Body[^Math.Min(180, ev.Body.Length)..], @"(?i)(password|passphrase|verification code|one.time code|密码|验证码)(?: for [^\n]{1,100})?\s*[:：]\s*$"))
                {
                    cur.ProtectedInput.Add(inputKey);
                    if (ev.Pid == "") cur.ProtectedInput.Add("item:" + ev.Id);
                }
            }
            cur.Valid++; cur.Hits += result.Count; return result;
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException or ArgumentException) { cur.Bad++; return []; }
    }

    static DateTimeOffset? Milliseconds(JsonElement p, string key, string alternate) =>
        long.TryParse(p.S(key, alternate), CultureInfo.InvariantCulture, out var ms) && ms is > 0 and <= 253402300799999
            ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;

    static string ExecutionCommand(JsonElement p)
    {
        // The last argument of a shell -Command/-c invocation is the script verbatim.
        // Avoid flattening it into a quoted argv string and then parsing that string again.
        var argv = p.Get("command");
        if (argv.ValueKind == JsonValueKind.Array && argv.GetArrayLength() >= 3)
        {
            int last = argv.GetArrayLength() - 1;
            var shell = Path.GetFileNameWithoutExtension(argv[0].ToString()).ToLowerInvariant();
            var flag = argv[last - 1].ToString().ToLowerInvariant();
            if ((shell is "pwsh" or "powershell" && flag is "-command" or "-c" ||
                shell == "cmd" && flag == "/c" ||
                shell is "sh" or "bash" or "zsh" or "dash" or "fish" or "ksh" && flag is "-c" or "-lc" or "-ic" or "-ilc")
                && argv[last].ToString() is { Length: > 0 } script) return script;
        }
        return p.Command();
    }

    static List<Item> Structured(Item a, JsonElement v)
    {
        a.Kind = Kind.Result;
        if (v.S("session_id", "sessionId") is { Length: > 0 } process) a.Pid = process;
        var meta = v.Get("metadata"); var code = v.S("exit_code", "exitCode"); if (code == "") code = meta.S("exit_code");
        if (int.TryParse(code, out var n)) a.Exit = n;
        if (double.TryParse(v.S("wall_time_seconds", "duration_seconds"), CultureInfo.InvariantCulture, out var seconds)) a.Seconds = seconds;
        else if (double.TryParse(v.S("durationMs", "duration_ms"), CultureInfo.InvariantCulture, out var ms)) a.Seconds = ms / 1000;
        else if (double.TryParse(meta.S("duration_seconds"), CultureInfo.InvariantCulture, out var elapsed)) a.Seconds = elapsed;
        else if (double.TryParse(v.Get("duration").S("secs"), out var secs)) a.Seconds = secs + (int.TryParse(v.Get("duration").S("nanos"), out var ns) ? ns / 1e9 : 0);
        a.Status = State(v.S("status"));
        if (a.Exit != null && a.Status is not (Phase.Cancelled or Phase.Denied)) a.Status = a.Exit == 0 ? Phase.Success : Phase.Failed;
        else if (a.Pid != "" && a.Status == Phase.Unknown && !a.Summary) a.Status = Phase.Running;
        string stdout = v.S("stdout"), stderr = v.S("stderr");
        if (stdout != "" || stderr != "")
        {
            List<Item> list = [];
            if (stdout != "") list.Add(a with { Stream = "stdout", Body = stdout });
            if (stderr != "") list.Add(a with { Stream = "stderr", Body = stderr });
            return list;
        }
        a.Body = v.S("output", "aggregatedOutput", "aggregated_output"); return [a];
    }
    static List<Item> Return(Item a, string raw)
    {
        a.Kind = Kind.Result;
        if (raw.TrimStart().StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(raw); var v = doc.RootElement;
                if (v.Get("output").ValueKind != JsonValueKind.Undefined || v.S("exit_code", "exitCode", "stdout", "stderr", "session_id", "sessionId") != "") return Structured(a, v);
            }
            catch (JsonException) { }
        }
        var sep = boundary.Match(raw);
        var head = sep.Success ? raw[..sep.Index] : raw[..Math.Min(500, raw.Length)];
        // Printed shell transcripts often include someone else's "Exit code" line.
        // Parse this prefix only when it consists entirely of tool metadata.
        var header = head.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (header.Any(line => !rc.IsMatch(line) && !pid.IsMatch(line) && !wall.IsMatch(line)
            && !line.StartsWith("Chunk ID:") && !line.StartsWith("Original token count:")))
            head = "";
        var code = rc.Match(head); var running = pid.Match(head);
        if (code.Success && int.TryParse(code.Groups[1].Value, out var n)) { a.Exit = n; a.Status = n == 0 ? Phase.Success : Phase.Failed; }
        else if (running.Success) { a.Pid = running.Groups[1].Value; a.Status = Phase.Running; }
        else if (Regex.IsMatch(raw, @"(?i)^\s*(?:exec_command failed: )?.{0,50}(?:rejected by user|user rejected|permission denied by user)")) a.Status = Phase.Denied;
        else if (Regex.IsMatch(raw, @"(?i)^\s*(?:aborted by user|interrupted|cancelled by user)")) a.Status = Phase.Cancelled;
        if (double.TryParse(wall.Match(head).Groups[1].Value, CultureInfo.InvariantCulture, out var seconds)) a.Seconds = seconds;
        a.Body = sep.Success && (code.Success || running.Success || wall.IsMatch(head)) ? raw[(sep.Index + sep.Length)..] : raw;
        return [a];
    }
}
