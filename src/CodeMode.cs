namespace CodexMonitor;

// A literal-only lexer. Never evaluate the script or follow references into user files.
public static class CodeMode
{
    record Token(string Value, bool Literal = false);
    static IEnumerable<Token> Lex(string s)
    {
        for (int i = 0; i < s.Length;)
        {
            char c = s[i++];
            if (char.IsWhiteSpace(c)) continue;
            if (c == '/' && i < s.Length && s[i] == '/') { while (i < s.Length && s[i] != '\n') i++; continue; }
            if (c == '/' && i < s.Length && s[i] == '*') { int end = s.IndexOf("*/", i, StringComparison.Ordinal); i = end < 0 ? s.Length : end + 2; continue; }
            if (c is '"' or '\'' or '`')
            {
                StringBuilder val = new();
                while (i < s.Length && s[i] != c)
                {
                    char b = s[i++];
                    if (b == '\\' && i < s.Length)
                    {
                        b = s[i++];
                        if (b == 'u' && i + 4 <= s.Length && ushort.TryParse(s.AsSpan(i, 4), NumberStyles.HexNumber, null, out var n)) { i += 4; b = (char)n; }
                        else b = b switch { 'n' => '\n', 't' => '\t', 'r' => '\r', _ => b };
                    }
                    val.Append(b);
                }
                i++; yield return new(val.ToString(), true);
            }
            else if (char.IsLetterOrDigit(c) || c is '_' or '$')
            {
                int a = i - 1; while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] is '_' or '$')) i++;
                yield return new(s[a..i]);
            }
            else yield return new(c.ToString());
        }
    }
    public static List<Item> Read(string script, Item seed)
    {
        var t = Lex(script).ToArray(); List<Item> results = new();
        Dictionary<string, string> vars = new();
        for (int i = 0; i + 2 < t.Length; i++)
        {
            if (t[i].Literal) continue;
            if (t[i + 1].Value == "=" && t[i + 2].Literal) vars[t[i].Value] = t[i + 2].Value;
            if (t[i].Value is not ("exec_command" or "shell" or "shell_command" or "write_stdin") || t[i + 1].Value != "(" || t[i + 2].Value != "{") continue;
            var a = seed with { Wrapped = true, Kind = t[i].Value == "write_stdin" ? Kind.Poll : Kind.Start };
            int depth = 1;
            for (int k = i + 3; k + 2 < t.Length && depth > 0; k++)
            {
                if (!t[k].Literal && t[k].Value == "{") { depth++; continue; }
                if (!t[k].Literal && t[k].Value == "}") { depth--; continue; }
                if (depth != 1 || t[k + 1].Value != ":") continue;
                var v = t[k + 2]; string val = v.Literal ? v.Value : vars.GetValueOrDefault(v.Value, v.Value);
                if (v.Value == "[" && !v.Literal)
                {
                    List<string> parts = new();
                    for (int j = k + 3; j < t.Length && (t[j].Literal || t[j].Value != "]"); j++)
                        if (t[j].Literal) parts.Add(t[j].Value.Contains(' ') ? "\"" + t[j].Value + "\"" : t[j].Value);
                    val = string.Join(" ", parts);
                }
                switch (t[k].Value)
                {
                    case "cmd": case "command": a.Cmd = val; break;
                    case "cwd": case "workdir": a.Dir = val; break;
                    case "session_id": a.Pid = val; break;
                    case "chars": a.Body = val; break;
                }
            }
            if (a.Cmd.Length > 0 || a.Pid.Length > 0) results.Add(a);
        }
        if (results.Count > 1) for (int i = 0; i < results.Count; i++) results[i].Id += "#" + i;
        return results;
    }
}
