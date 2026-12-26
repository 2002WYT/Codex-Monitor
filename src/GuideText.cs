namespace CodexMonitor;

// Only translates fixed phrases from the command grammar. Never translate text
// from stdout, user arguments or paths, including arguments equal to our keys.
internal static class GuideText
{
    static readonly Dictionary<string, string[]> catalog = Load();
    static Dictionary<string,string[]> Load()
    {
        using var stream = typeof(GuideText).Assembly.GetManifestResourceStream("CodexMonitor.GuideLabels")!;
        using var reader = new StreamReader(stream);
        var labels = new Dictionary<string,string[]>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            var fields = line.Split('\t');
            if (fields.Length != 9 || fields.Any(string.IsNullOrWhiteSpace)) throw new InvalidDataException("Invalid guide translation");
            labels.Add(fields[0], fields);
        }
        return labels;
    }
    static readonly Regex values = new(@"(?<![a-zA-Z0-9])\d+(?:\.\d+)?(?:[Ee][+-]?\d+|(?:-\d+)?(?::\d+){1,2}|[KMGT]| MiB| 分钟)?(?![a-zA-Z0-9])",
        RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(60));
    static int Column(string language) => language switch
    {
        "zh-CN"=>1, "en"=>2, "zh-TW"=>3, "ja"=>4, "ko"=>5, "de"=>6, "fr"=>7, "es"=>8, _=>2
    };
    internal static string Label(string key,string language,string value="") =>
        catalog[key][Column(language)].Replace("#",value, StringComparison.Ordinal);
    internal static string Joiner(string language) => language switch
    {
        "zh-CN" or "zh-TW" => "，", "ja" => "、", _=>" · "
    };
    internal static string Partial(string language) => Label("@partial",language)+" · ";
    internal static string Context(string context, string language)
    {
        if (context=="" || language=="zh-CN") return context;
        string result="";
        while(context.Length>0)
        {
            int size = Math.Min(10,context.Length);
            while(size>0 && !catalog.ContainsKey(context[..size])) size--;
            if (size==0) break;
            result+=Label(context[..size],language)+" · ";
            context=context[size..];
        }
        return result;
    }
    internal static string? Phrase(string text,string language)
    {
        if (language=="zh-CN") return text;
        int col=Column(language);
        if (catalog.TryGetValue(text,out var exact)) return exact[col];
        if (text.Any(char.IsAsciiDigit) && catalog.TryGetValue(values.Replace(text,"#"), out var row))
        {
            string template=row[col];
            int from=0;
            foreach (Match value in values.Matches(text))
            {
                int index=template.IndexOf('#',from);
                if (index<0) return null;
                string n=value.Value.Replace(" 分钟"," min");
                template=template[..index]+n+template[(index+1)..];
                from=index+n.Length;
            }
            return template;
        }
        if (text.Contains('，'))
        {
            var parts = text.Split('，');
            for (int i=0;i<parts.Length;i++)
            {
                var translated = Phrase(parts[i],language);
                if (translated==null) return null;
                parts[i]=translated;
            }
            return string.Join(Joiner(language),parts);
        }
        if (text.EndsWith("统计") && catalog.TryGetValue(text[..^2],out var diff))
            return diff[col]+" · "+Label("统计",language);
        if (text=="仅列出文件名") return Label("，仅列出文件名",language);
        return null;
    }
}
