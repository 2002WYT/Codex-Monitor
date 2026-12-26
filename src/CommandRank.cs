using System.Windows.Automation;

namespace CodexMonitor;

internal enum Importance { Low = 1, Normal = 2, High = 3 }
internal enum Purpose { General, Inspection, Change, Scheduler }

internal static class CommandRank
{
    // Classify at the command position. A filename, quoted example or console
    // output mentioning a destructive tool must not raise a job's priority.
    static readonly Regex queries = new(
        @"^(?:git\s+(?:status|diff|log|show|branch\s+--show-current|ls-files|rev-parse)|" +
        @"scontrol\s+show|squeue|sacct|sstat|sinfo|nvidia-smi|hostname|nproc|whoami|pwd|ls|dir|cat|type|head|tail|date|echo|stat|df|du|free|ps|uptime|which|where|rg|grep|wc|" +
        @"Get-[\w-]+|Test-Path|Resolve-Path|Join-Path|Split-Path|Select-(?:Object|String)|" +
        @"(?:Sort|Group|Compare|Measure|Where|ForEach)-Object|Format-(?:Table|List|Wide)|Out-String|Write-(?:Output|Host)|Start-Sleep)(?:\.exe)?(?:\s|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex variable = new(@"^\$[\w:]+\s*=");
    static readonly Regex value = new(@"^(?:\$\w+(?:\.\w+)*|[0-9]+|""[^""]*""|'[^']*')$");
    static readonly Regex changes = new(
        @"^(?:rm|rmdir|del|erase|Remove-Item|Stop-Process|Stop-Computer|Restart-Computer|kill|killall|shutdown|reboot|terraform\s+(?:apply|destroy)|" +
        @"git\s+(?:push|clean|reset|rebase)|gh\s+release\s+(?:create|edit|delete|upload)|npm\s+publish|kubectl\s+(?:apply|delete))(?=\s|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex scheduler = new(@"^(?:sbatch|srun|salloc|scancel|scontrol\s+(?:update|hold|release|requeue|suspend|resume))(?=\s|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static Purpose Identify(string script)
    {
        // Only inspect the bounded command preview. Compound and opaque scripts
        // default to normal unless an explicit high-impact operation is visible.
        bool readOnly = true, found = false;
        int start = 0;
        char quote = '\0';
        for (int i = 0; i <= script.Length; i++)
        {
            if (i < script.Length)
            {
                char c = script[i];
                if (quote != '\'' && c == '`' && i + 1 < script.Length) { i++; continue; }
                if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
                if (c is '\'' or '"') { quote = c; continue; }
                if (c == '>') readOnly = false;
                if (c is not (';' or '\n' or '|' or '&' or '{')) continue;
            }
            var part = script.AsSpan(start, i - start).Trim();
            start = i + 1;
            if (part.IsEmpty || part[0] == '#') continue;
            // Assigning the result of a query to a local variable is common in
            // PowerShell probes. Classify the command on the right of the '='.
            if (part[0] == '$' && variable.IsMatch(part))
            {
                part = part[(part.IndexOf('=') + 1)..].TrimStart().TrimStart('(').TrimStart();
                if (value.IsMatch(part)) continue;
            }
            if (part.StartsWith("$_", StringComparison.Ordinal) && part.EndsWith("}", StringComparison.Ordinal)) continue;
            if (part.StartsWith("sudo ", StringComparison.Ordinal)) part = part[5..].TrimStart();
            if (scheduler.IsMatch(part)) return Purpose.Scheduler;
            if (changes.IsMatch(part)) return Purpose.Change;
            found = true;
            readOnly &= queries.IsMatch(part);
        }
        return found && readOnly && quote == '\0' ? Purpose.Inspection : Purpose.General;
    }

    internal static Importance Level(Phase status, Purpose purpose) => status switch
    {
        Phase.Failed or Phase.Approval or Phase.Denied => Importance.High,
        _ when purpose is Purpose.Change or Purpose.Scheduler => Importance.High,
        _ when purpose == Purpose.Inspection => Importance.Low,
        _ => Importance.Normal
    };
    internal static string Label(Importance? level) => L(level switch
    {
        Importance.High => "priorityHigh", Importance.Normal => "priorityNormal",
        Importance.Low => "priorityLow", _ => "priorityAll"
    });

    internal static string Hint(Job job)
    {
        string reason = job.Status switch
        {
            Phase.Failed or Phase.Approval or Phase.Denied => job.Title,
            _ => L(job.Purpose switch
            {
                Purpose.Scheduler => "prioritySlurm", Purpose.Change => "priorityChange",
                Purpose.Inspection => "priorityRead", _ => "priorityGeneral"
            })
        };
        return Locale.Join(Label(job.Importance), " · ", reason);
    }
}

internal sealed class ImportanceLabel : Border
{
    internal static string InkFor(Importance? level) => level switch
    {
        Importance.High => Amber, Importance.Normal => Blue, _ => Muted
    };
    internal ImportanceLabel(Job job) : this(job.Importance, CommandRank.Hint(job)) { }
    internal ImportanceLabel(Importance level, string hint)
    {
        var label = L(level switch
        {
            Importance.High => "rankHigh", Importance.Normal => "rankNormal", _ => "rankLow"
        });
        var text = T(label, 12, InkFor(level), true);
        text.TextAlignment = TextAlignment.Center;
        text.TextTrimming = TextTrimming.None;
        Child = text;
        Padding = new(6, 0, 6, 0);
        MinWidth = Locale.Code switch
        {
            "zh-CN" or "zh-TW" or "ja" => 28, "ko" => 38, "fr" => 68, "es" => 50, _ => 58
        };
        Height = 21;
        CornerRadius = new(4);
        Background = C(level switch
        {
            Importance.High => "#22F6B343", Importance.Normal => "#197BA9F2", _ => "#16919AAC"
        });
        VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAutomationId(this, "CommandImportance");
        AutomationProperties.SetName(this, hint);
        ToolTip = hint;
    }
}

public sealed partial class Dashboard
{
    static readonly Geometry flag = Geometry.Parse("M 3,15 L 3,2 Q 6,0.6 9,2 T 15,2 L 15,10 Q 12,11.4 9,10 T 3,10");
    static FrameworkElement ImportanceFlag(Importance? level)
    {
        var color = C(ImportanceLabel.InkFor(level));
        return new System.Windows.Shapes.Path
        {
            Data = flag, Stroke = color, StrokeThickness = 1.35,
            StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round,
            Fill = level == null ? null : color, Width = 18, Height = 17,
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false
        };
    }
    Button importanceButton = null!;
    internal Importance? Priority { get; private set; }
    void ImportanceMenu()
    {
        if (!Opt.ShowImportance) return;
        Importance?[] values = [null, Importance.High, Importance.Normal, Importance.Low];
        ShowChoices(importanceButton, CommandRank.Label(Priority),
            values.Select(value => (CommandRank.Label(value), (Action)(() => SetImportance(value)))).ToArray(),
            i => ImportanceFlag(values[i]));
    }
    internal void SetImportance(Importance? level)
    {
        Priority = Opt.ShowImportance ? level : null;
        UpdateImportanceButton();
        page = 0;
        if (!Alternate) _ = Search();
    }
    void UpdateImportanceButton()
    {
        importanceButton.Visibility = Opt.ShowImportance && !Alternate ? Visibility.Visible : Visibility.Collapsed;
        if (!Opt.ShowImportance) return;
        var title = Priority == null ? L("importance") : CommandRank.Label(Priority);
        var label = H();
        label.Add(ImportanceFlag(Priority));
        if (ActualWidth >= 1050) label.Add(T(title, 14, Priority == null ? Paper : Mint).M(5, 0, 2));
        label.Add(Icon("\uE70D", 11).M(4));
        importanceButton.Content = label;
        importanceButton.ToolTip = title;
        AutomationProperties.SetName(importanceButton, title);
        Active(importanceButton, Priority != null);
    }
}
