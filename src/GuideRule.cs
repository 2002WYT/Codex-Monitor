namespace CodexMonitor;

public sealed record GuideRule(string Project, string Program, string Meaning, string Parameters)
{
    internal bool Valid => Program is { Length: > 0 and <= 260 } && Meaning is { Length: > 0 and <= 300 } &&
        Project is { Length: <= 512 } && Parameters is { Length: <= 2000 } &&
        Parameters.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .All(p => Regex.IsMatch(p, @"^[-/][\w.-]+\s*=\s*\S"));
    static string Normalize(string path) => path.Replace('\\', '/').TrimEnd('/');
    internal static Explanation? Apply(Options options, Job j, Explanation? builtin)
    {
        if (!options.UseLexicon || options.Lexicon.Count == 0) return builtin;
        string input = j.Route.Inner.Length > 0 ? j.Route.Inner : j.Command;
        var args = Routing.Words(input);
        for (int n = 0; n < 4 && args.Length > 0 && args[0] is "srun" or "mpiexec" or "mpirun"; n++)
            args = args[CommandGuide.LaunchBoundary(args)..];
        if (args.Length == 0) return builtin;
        var compare = j.Route.Host == "Windows" ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string path = Normalize(args[0]), file = path.Split('/').Last();
        int score = 0;
        GuideRule? selected = null;
        foreach (var rule in options.Lexicon)
        {
            var project = Normalize(rule.Project);
            if (project.Length > 0 && !project.Equals(Normalize(j.Dir), compare) && !project.Equals(j.Project, compare)) continue;
            string program = Normalize(rule.Program);
            bool exact = program.Equals(path, compare);
            if (!exact && !program.Equals(file, compare)) continue;
            int rank = (project.Length == 0 ? 0 : project.Contains('/') ? 4 : 2) + (exact ? 2 : 1);
            if (rank > score) { score = rank; selected = rule; }
        }
        if (selected == null) return builtin;
        List<string> notes = [selected.Meaning];
        foreach (var line in selected.Parameters.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = line.Split('=', 2, StringSplitOptions.TrimEntries);
            if (pair.Length == 2 && args.Skip(1).TakeWhile(a => a != "--").Any(a => a == pair[0] || a.StartsWith(pair[0]+"=", StringComparison.Ordinal)))
                notes.Add(pair[0] + " " + pair[1]);
        }
        string custom = L("lexicon") + " · " + Privacy.Clean(string.Join(" · ", notes));
        return builtin == null ? new(custom, false, false, Locale.Code) :
            builtin with { Text = builtin.Caution ? builtin.Text + "\n" + custom : custom + "\n" + builtin.Text };
    }
}

public sealed partial class Preferences
{
    List<GuideRule> rules = [];
    bool useRules;
    void LexiconRow()
    {
        var row = editor.Add(new DockPanel { MinHeight = 50 });
        var enable = row.Add(new CheckBox { IsChecked = useRules, VerticalAlignment = VerticalAlignment.Center }, Dock.Right);
        System.Windows.Automation.AutomationProperties.SetName(enable, L("lexicon"));
        enable.Click += (_, _) => useRules = enable.IsChecked == true;
        row.Add(B(L("editRules"), EditRules).M(0, 0, 8), Dock.Right);
        row.Add(T(L("lexicon"), 15));
        editor.Add(Box(null, BorderColor, 0)).Height = 1;
    }
    void EditRules()
    {
        var popup = new DialogWindow(L("lexicon"), 760, 650) { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, MinWidth = 560 };
        popup.Brand(L("lexicon"));
        var local = rules.ToList();
        var footer = popup.Root.Add(new WrapPanel().M(18, 8, 18, 15), Dock.Bottom);
        var sheet = new StackPanel();
        popup.Root.Add(new ScrollViewer { Content = sheet, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }.M(20, 0, 20));
        var picks = sheet.Add(new WrapPanel());
        TextBox Input(string key, int limit, string example)
        {
            var label = sheet.Add(T(L(key), 14, Muted).M(0, 10, 0, 5));
            label.TextWrapping = TextWrapping.Wrap;
            var row = sheet.Add(new Grid());
            var field = row.Add(Field()); field.MaxLength = limit;
            var placeholder = row.Add(T(example, 14, Muted).M(10,6,8,4));
            placeholder.IsHitTestVisible = false;
            placeholder.VerticalAlignment = VerticalAlignment.Top;
            field.TextChanged += (_, _) => placeholder.Visibility = field.Text == "" ? Visibility.Visible : Visibility.Collapsed;
            System.Windows.Automation.AutomationProperties.SetName(field, L(key));
            return field;
        }
        var project = Input("project", 512, "solver");
        var name = Input("ruleProgram", 260, "./stencil");
        var meaning = Input("ruleMeaning", 300, "Stencil");
        var flags = Input("ruleParams", 2000, "--size = N");
        flags.AcceptsReturn = true; flags.VerticalContentAlignment = VerticalAlignment.Top; flags.Height = 85; flags.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        var example = Input("rulePreview", 500, "./stencil --size 64");
        var preview = sheet.Add(T("", 14, Mint).M(0, 10)); preview.TextWrapping = TextWrapping.Wrap;
        int index = -1;
        GuideRule Read() => new(project.Text.Trim(), name.Text.Trim(), meaning.Text.Trim(), flags.Text.Trim());
        void ShowPreview()
        {
            var rule = Read();
            string cmd = string.IsNullOrWhiteSpace(example.Text) ? rule.Program : example.Text;
            var explained = CommandGuide.Explain(cmd, Locale.Code);
            var job = new Job { Command = cmd, Dir = rule.Project, Route = Routing.Detect("Windows", cmd) };
            preview.Text = rule.Valid ? GuideRule.Apply(new Options { Lexicon = [rule] }, job, explained)?.Display ?? "—" : "";
        }
        foreach (var field in new[] { project, name, meaning, flags, example }) field.TextChanged += (_, _) => ShowPreview();
        bool Store()
        {
            var rule = Read();
            if (index < 0 && rule == new GuideRule("", "", "", "")) return true;
            if (!rule.Valid || local.Where((_, n) => n != index).Any(x => x.Project == rule.Project && x.Program == rule.Program))
            { preview.Text = L("invalidRule"); return false; }
            if (index >= 0) local[index] = rule; else local.Add(rule);
            return true;
        }
        void SelectRule(int i)
        {
            index = i;
            var r = i < 0 ? new GuideRule("", "", "", "") : local[i];
            project.Text = r.Project; name.Text = r.Program; meaning.Text = r.Meaning; flags.Text = r.Parameters; example.Clear();
            picks.Children.Clear();
            picks.Add(B("+", () => { if (Store()) SelectRule(-1); }, hint: L("lexicon"), active: i < 0).M(0, 4, 6, 0));
            for (int n = 0; n < local.Count; n++)
            {
                int k = n;
                var row = local[n];
                var b = picks.Add(B((row.Project == "" ? "" : row.Project + " · ") + row.Program,
                    () => { if (Store()) SelectRule(k); }, active: n == i).M(0, 4, 6, 0));
                b.MaxWidth = 245; b.ToolTip = b.Content;
            }
        }
        footer.Add(B(L("removeRule"), () => { if (index >= 0) local.RemoveAt(index); SelectRule(-1); }));
        footer.Add(B(L("cancel"), popup.Close).M(8));
        footer.Add(B(L("applyRules"), () => { if (Store()) { rules = local; popup.Close(); } }, active: true).M(8));
        SelectRule(local.Count == 0 ? -1 : 0);
        popup.ShowDialog();
    }
}
