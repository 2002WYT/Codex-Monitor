namespace CodexMonitor;

internal static partial class CommandGuide
{
    // Only a static reader. In particular, command substitutions and quoted data
    // must never be passed to a shell, an interpreter or a path resolver.
    enum Form { Word, Quoted, Expression, Block, Data }
    readonly record struct Word(string Value, Form Kind = Form.Word);
    readonly record struct Segment(int Line, string Join, Word[] Words);
    const int MaxDepth = 6, MaxParts = 256, MaxChars = 65536, MaxWords = 256;

    sealed partial class Reader
    {
        int remaining = MaxParts;
        bool partial;
        readonly List<GuideStep> steps = new();
        readonly HashSet<string> prepares = new(StringComparer.Ordinal);

        static int QuotedEnd(string s, int start, bool unix)
        {
            char boundary = s[start];
            for (int i = start + 1; i < s.Length; i++)
            {
                if (s[i] == boundary)
                {
                    if (!unix && i + 1 < s.Length && s[i+1] == boundary) { i++; continue; }
                    return i;
                }
                if (boundary != '\'' && (s[i] == (unix ? '\\' : (char)96) ||
                    s[i] == '\\' && i + 1 < s.Length && s[i+1] == '"')) i++;
            }
            return -1;
        }

        static int GroupEnd(string s, int start, bool unix)
        {
            int depth = 1;
            char open = s[start], close = open == '(' ? ')' : '}';
            for (int i = start + 1; i < s.Length; i++)
            {
                if (s[i] is '"' or '\'')
                {
                    i = QuotedEnd(s, i, unix);
                    if (i < 0) return -1;
                }
                else if (s[i] == (unix ? '\\' : (char)96)) i++;
                else if (s[i] == open) depth++;
                else if (s[i] == close && --depth == 0) return i;
            }
            return -1;
        }

        static int Lines(string script, int begin, int end) => script.AsSpan(begin, end - begin).Count('\n');

        IEnumerable<Segment> Scan(string s, int line, bool unix)
        {
            var words = new List<Word>();
            var word = new StringBuilder();
            bool quoted = false;
            string join = "";
            int first = line;
            void Push()
            {
                if (word.Length == 0 && !quoted) return;
                words.Add(new(word.ToString(), quoted ? Form.Quoted : Form.Word));
                word.Clear(); quoted = false;
            }
            for (int i = 0; i <= s.Length; i++)
            {
                if (remaining <= 0) { partial = true; yield break; }
                char c = i == s.Length ? '\0' : s[i];
                char next = i + 1 < s.Length ? s[i + 1] : '\0';
                if (words.Count >= MaxWords) { partial = true; yield break; }
                if (c == '#' && word.Length == 0 && !quoted)
                {
                    int end = s.IndexOf('\n', i);
                    i = end < 0 ? s.Length : end;
                    c = '\n';
                }
                if (!unix && c == '<' && next == '#')
                {
                    int end = s.IndexOf("#>", i + 2, StringComparison.Ordinal);
                    if (end < 0) { partial = true; yield break; }
                    line += Lines(s, i, end); i = end + 1; continue;
                }
                if (c is '\n' or '\0' or ';' or '|' or '&')
                {
                    if (c == '&' && word.Length == 0 && words.Count == 0 && next != '&' && i < s.Length)
                    {
                        words.Add(new("&")); continue;
                    }
                    Push();
                    bool emitted = words.Count > 0;
                    if (emitted)
                    {
                        remaining--;
                        yield return new(first, join, words.ToArray());
                        words.Clear();
                    }
                    if (c == '\n') line++;
                    if (c is '|' or '&' && c == next) { join = s.Substring(i, 2); i++; }
                    else if (emitted || c != '\n' || join is not ("|" or "&&" or "||")) join = c.ToString();
                    first = line; continue;
                }
                if (char.IsWhiteSpace(c)) { Push(); continue; }
                if (c == (unix ? '\\' : (char)96) && next != '\0')
                {
                    i++;
                    if (next == '\r' && i+1 < s.Length && s[i+1] == '\n') { i++; line++; }
                    else if (next == '\n') line++;
                    else word.Append(next);
                    continue;
                }
                if (unix && c == (char)96) { partial = true; yield break; }
                if (c == '@' && next is '"' or '\'' && i+2 < s.Length && s[i+2] is '\r' or '\n')
                {
                    Push();
                    int end = s.IndexOf("\n" + next + "@", i+2, StringComparison.Ordinal);
                    if (end < 0) { partial = true; yield break; }
                    words.Add(new(s[(i+2)..end], Form.Data));
                    line += Lines(s, i, end + 1);
                    i = end + 2; continue;
                }
                if (c == '<' && next == '<')
                {
                    Push();
                    int lf = s.IndexOf('\n', i+2);
                    if (lf < 0) { partial = true; yield break; }
                    var tag = s[(i+2)..lf].Trim().Trim('\'','"');
                    if (tag.Length is < 1 or > 48 || tag.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch != '_'))
                    { partial = true; yield break; }
                    int end = s.IndexOf("\n" + tag, lf, StringComparison.Ordinal);
                    if (end < 0 || end + 1 + tag.Length < s.Length && s[end+1+tag.Length] is not ('\r' or '\n'))
                    { partial = true; yield break; }
                    words.Add(new(s[lf..end], Form.Data));
                    line += Lines(s, i, end + 1); i = end + tag.Length; continue;
                }
                if (c is '\'' or '"')
                {
                    int end = QuotedEnd(s, i, unix);
                    if (end < 0) { partial = true; yield break; }
                    if (word.Length == 0) quoted = true;
                    var value = s[(i+1)..end];
                    if (c == '"' && (value.Contains("$(") || unix && value.Contains((char)96))) partial = true;
                    word.Append(c == '"' ? value.Replace("\\\"", "\"").Replace(((char)96) + "\"","\"") : value.Replace("''","'"));
                    line += Lines(s, i, end); i = end; continue;
                }
                if (c is '(' or '{')
                {
                    int end = GroupEnd(s, i, unix);
                    if (end < 0) { partial = true; yield break; }
                    Push();
                    words.Add(new(s[(i+1)..end], c == '(' ? Form.Expression : Form.Block));
                    line += Lines(s, i, end); i = end; continue;
                }
                if (c == '=' && word.Length > 1 && word[0] == '$' && !quoted)
                {
                    word.Append(c); Push(); continue;
                }
                if (c == '>')
                {
                    if (word.Length == 1 && char.IsAsciiDigit(word[0])) word.Clear();
                    Push();
                    if (next == '&' && i + 2 < s.Length && char.IsAsciiDigit(s[i+2])) { i+=2; continue; }
                    words.Add(new(next == '>' ? ">>" : ">"));
                    if (next == '>') i++;
                    continue;
                }
                word.Append(c);
            }
        }
    }
}
