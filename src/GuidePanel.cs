using System.Windows.Automation;

namespace CodexMonitor;

internal static class GuidePanel
{
    internal static void Attach(StackPanel target, string command, Job? job = null, Options? options = null)
    {
        var analysis = CommandGuide.Analyze(command, Locale.Code);
        var guide = job != null && options != null ? GuideRule.Apply(options, job, analysis?.Summary) : analysis?.Summary;
        if (guide == null) return;
        var block = target.Add(new StackPanel().M(0, 6, 0, 10));
        var heading = block.Add(T(guide.Display, 14, guide.Caution ? Amber : Blue));
        heading.TextWrapping = TextWrapping.Wrap;
        heading.TextTrimming = TextTrimming.None;
        AutomationProperties.SetAutomationId(heading, "CommandExplanation");
        if (analysis == null || analysis.Steps.Length <= 1) return;

        var steps = new StackPanel { Visibility = Visibility.Collapsed };
        Button expand = null!;
        expand = block.Add(B("", Toggle).M(0, 4));
        expand.Padding = new(3, 4, 8, 4);
        expand.HorizontalAlignment = HorizontalAlignment.Left;
        block.Add(steps);
        Caption(false);
        void Caption(bool open)
        {
            var label = L(open ? "guideClose" : "guideSteps");
            var row = H();
            row.Add(Icon(open ? "\uE70D" : "\uE76C", 11).M(0,0,7));
            row.Add(T(label, 13, Muted));
            expand.Content = row;
            AutomationProperties.SetName(expand, label);
        }
        void Toggle()
        {
            bool open = steps.Visibility != Visibility.Visible;
            Caption(open);
            steps.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            heading.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
            if (!open || steps.Children.Count > 0) return;
            int n=0;
            foreach (var action in analysis.Steps)
            {
                var row = steps.Add(new DockPanel().M(3, 3, 0, 4));
                int index = ++n;
                row.Add(T(index.ToString("00", CultureInfo.InvariantCulture), 13, Muted, false, true)).Width = 34;
                var label = row.Add(T(action.Action, 14, action.Caution ? Amber : action.Setup ? Muted : Paper));
                label.TextWrapping = TextWrapping.Wrap;
                label.TextTrimming = TextTrimming.None;
            }
            if (guide.Partial) steps.Add(T(L("partialGuide"),13,Muted).M(37,4)).TextWrapping = TextWrapping.Wrap;
        }
    }
}
