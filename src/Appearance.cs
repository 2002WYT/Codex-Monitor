using Microsoft.Win32;
using System.Windows.Shapes;

namespace CodexMonitor;
public static partial class Design
{
    internal sealed record AccentChoice(string Key, string Dark, string DarkTint, string Light, string LightTint)
    {
        internal string Label => L(Key);
    }
    internal static readonly AccentChoice[] Accents = [
        new("mint","#73DAB3","#20392F","#067052","#D9F4EA"),
        new("sky","#75C6FA","#1B3549","#00689A","#DDEFFC"),
        new("indigo","#A5ADFF","#2E3152","#464AB7","#E7E8FF"),
        new("lilac","#D4AAFF","#402A53","#7D3FA5","#F1E3FC"),
        new("rose","#FFA8C9","#4B2A38","#A82B60","#FDE4EF")
    ];
    static readonly Dictionary<string, string> daylight = new()
    {
        ["#4ACECB"] = "#057A77",
        ["#BAA5FF"] = "#7550B6",
        [Ink] = "#F2F4F7",
        [Panel] = "#FFFFFF",
        [Raised] = "#EDF0F4",
        [BorderColor] = "#D8DEE5",
        [Muted] = "#586477",
        [Paper] = "#182130",
        [Blue] = "#175DB1",
        [Amber] = "#8D5104",
        [Pink] = "#B52943",
        ["#FFAA49"] = "#8D5104",
        [Lilac] = "#365F95",
        ["#101315"] = "#F6F8FA",
        ["#141619"] = "#F8FAFC",
        ["#191B1E"] = "#FBFCFD",
        ["#1B1E22"] = "#FFFFFF",
        ["#1D2A3C"] = "#F3F6FA",
        ["#1E2126"] = "#F1F4F7",
        ["#1F2226"] = "#F2F5F9",
        ["#22252A"] = "#EEF1F5",
        ["#233044"] = "#DDE3EB",
        ["#262A2F"] = "#E6EDF5",
        ["#282F35"] = "#DDE3EB",
        ["#292C30"] = "#E4E8EE",
        ["#2A3335"] = "#DBE3EA",
        ["#FF6666"] = "#C42B1C",
        ["#303337"] = "#E5EAF0",
        ["#34383F"] = "#C7CFD9",
        ["#343A3B"] = "#DFE5ED",
        ["#354559"] = "#BECAD8",
        ["#3B3E43"] = "#D1D8E1",
        ["#3D424B"] = "#D3D9E1",
        ["#3E4349"] = "#CFD6E0",
        ["#414448"] = "#D7DFEA",
        ["#44484F"] = "#9AA7B9",
        ["#454852"] = "#CDD5DF",
        ["#484D55"] = "#A6B0BC",
        ["#4877B1"] = "#97B9E4",
        ["#6394DA"] = "#2668BA",
        ["#74552D"] = "#FFE0A1",
        ["#95A3AD"] = "#556879",
        ["#B1B7C1"] = "#445260",
        ["#B4C8E1"] = "#344E66",
        ["#C1C6CD"] = "#38475A",
        ["#C7D2D9"] = "#384C5C",
        ["#D0D5DD"] = "#384353",
        ["#DBE9FB"] = "#263749",
        ["#DFE9F5"] = "#203048",
        ["#F7A1A1"] = "#B42E3D",
        ["#FFACAB"] = "#9B2735",
        ["#FFF2C9"] = "#542E00",
        ["#0CFFFFFF"] = "#0F143B59",
        ["#13291F"] = "#FFFFFF",
        ["#D8FFF1"] = "#FFFFFF"
    };
    internal static string Mode { get; private set; } = "dark";
    internal static AccentChoice Accent { get; private set; } = Accents[0];
    internal static bool Light { get; private set; }
    static readonly HashSet<string> styleColors = [];
    static bool WindowsLight()
    {
        try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0) is 1; }
        catch { return false; }
    }
    static Color Resolve(string key)
    {
        string value = key switch
        {
            Mint or "#70DDB8" or "#95F6DA" => Light ? Accent.Light : Accent.Dark,
            "#20392F" or "#203C34" or "#162D2A" => Light ? Accent.LightTint : Accent.DarkTint,
            _ => Light ? daylight.GetValueOrDefault(key, key) : key
        };
        return (Color)ColorConverter.ConvertFromString(value);
    }
    static void SetStyleColor(string hex)
    {
        var brush = new SolidColorBrush(Resolve(hex));
        brush.Freeze();
        Application.Current.Resources["cm_" + hex[1..]] = brush;
    }
    internal static string ThemeXaml(string xaml) => Regex.Replace(xaml.Replace("\"White\"", "\"#F1F3F5\""), @"#[a-fA-F0-9]{6,8}", m =>
    {
        if (styleColors.Add(m.Value)) SetStyleColor(m.Value);
        return "{DynamicResource cm_" + m.Value[1..] + "}";
    });
    internal static void ApplyTheme(string mode, string accent)
    {
        var choice = Accents.FirstOrDefault(x => x.Key == accent) ?? Accents[0];
        mode = mode is "light" or "system" ? mode : "dark";
        bool light = mode == "light" || mode == "system" && WindowsLight();
        if (Mode == mode && Light == light && Accent == choice) return;
        Light = light; Mode = mode; Accent = choice;
        foreach (var (key, b) in palette.ToArray())
        {
            if (!b.IsFrozen) b.Color = Resolve(key);
        }
        foreach (var key in styleColors) SetStyleColor(key);
        foreach (var frame in Application.Current.Windows.OfType<FrameWindow>()) frame.UpdateChrome();
    }
    internal static void WindowsThemeChanged(object sender, UserPreferenceChangedEventArgs args)
    {
        Application.Current?.Dispatcher.InvokeAsync(() => { if (Mode == "system") ApplyTheme(Mode, Accent.Key); });
    }
}

public sealed partial class Preferences
{
    string draftMode = "dark", draftAccent = "mint";
    void LookPage()
    {
        var head = editor.Add(new DockPanel());
        head.Add(B(L("defaults"), () => { draftMode = "dark"; draftAccent = "mint"; SelectPage(PreferencePage.Look); }), Dock.Right);
        head.Add(T(L("appearance"), 21, Paper, true));
        editor.Add(T(L("theme"), 15, Paper, true).M(0, 19, 0, 12));
        var modes = editor.Add(new UniformGrid { Columns = 3 }.M(-5, 0, -5));
        var modeButtons = new List<(string id, Border frame, TextBlock mark)>();
        var swatches = new List<(string id, Border frame, TextBlock mark)>();
        void PaintTheme()
        {
            ApplyTheme(draftMode, draftAccent);
            foreach (var (id, frame, mark) in modeButtons.Concat(swatches))
            {
                bool on = modeButtons.Any(b => b.id == id) ? draftMode == id : draftAccent == id;
                frame.BorderBrush = C(on ? Mint : BorderColor);
                mark.Visibility = on ? Visibility.Visible : Visibility.Hidden;
            }
        }
        foreach (var (id, name) in new[] { ("dark", L("dark")), ("light", L("light")), ("system", L("system")) })
        {
            var button = modes.Add(B(name, () => { draftMode = id; PaintTheme(); }).M(5, 0, 5));
            button.Padding = new(0); button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var stack = new StackPanel();
            var frame = Box(stack, Design.Panel, 7, 5, BorderColor); frame.Padding = new(4, 10, 4, 10); frame.BorderThickness = new(2);
            var sample = stack.Add(new Grid { Height = 79 });
            // These miniature windows intentionally retain both light and dark swatches.
            SolidColorBrush Raw(string s) => new((Color)ColorConverter.ConvertFromString(s));
            void Preview(bool isLight, int col)
            {
                var pane = new DockPanel { Background = Raw(isLight ? "#E6EBF0" : "#121417"), ClipToBounds = true };
                var bar = pane.Add(H().M(7, 0, 0), Dock.Top); bar.Height = 20;
                foreach (var n in Enumerable.Range(0, 3)) bar.Add(new Ellipse { Width = 4, Height = 4, Fill = Raw(isLight ? "#7A879B" : "#8492A3") }.M(0, 0, 3));
                var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var sub = pane.Add(new Border { Child = lines, CornerRadius = new(3), Background = Raw(isLight ? "#FFFFFF" : "#24282E") }.M(6, 0, 6, 6));
                foreach (var n in new[] { .67, .93, .55 })
                {
                    var row = lines.Add(new Grid().M(8, 4, 8, 4));
                    row.ColumnDefinitions.Add(new() { Width = new(n, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new() { Width = new(1 - n, GridUnitType.Star) });
                    var dash = row.Add(new Border { CornerRadius = new(2), Height = 4, Background = n == .67 ? C(Mint) : Raw(isLight ? "#B9C3D0" : "#687485") });
                }
                sample.Add(pane); Grid.SetColumn(pane, col);
            }
            if (id == "system") { sample.ColumnDefinitions.Add(new()); sample.ColumnDefinitions.Add(new()); Preview(false, 0); Preview(true, 1); }
            else Preview(id == "light", 0);
            var label = stack.Add(new DockPanel().M(2, 9, 2, 1));
            var mark = label.Add(Icon("\uE73E", 15, Mint), Dock.Right);
            label.Add(T(name, 14, Paper, true)); button.Content = frame;
            modeButtons.Add((id, frame, mark));
        }
        editor.Add(T(L("accent"), 15, Paper, true).M(0, 23, 0, 11));
        var choices = editor.Add(new UniformGrid { Columns = 5 }.M(-4, 0, -4));
        foreach (var a in Accents)
        {
            var button = choices.Add(B(a.Label, () => { draftAccent = a.Key; PaintTheme(); }).M(4, 0, 4));
            button.Padding = new(0); button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var frame = Box(stack, Design.Panel, 7, 5, BorderColor); frame.Padding = new(4, 10, 4, 10); frame.BorderThickness = new(2);
            var spot = stack.Add(new Grid { Width = 26, Height = 26 });
            spot.Add(new Ellipse { Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(a.Dark)) });
            var tick = spot.Add(Icon("\uE73E", 14)); tick.HorizontalAlignment = HorizontalAlignment.Center;
            tick.Foreground = Brushes.Black;
            stack.Add(T(a.Label, 14)).HorizontalAlignment = HorizontalAlignment.Center;
            ((TextBlock)stack.Children[1]).Margin = new(0, 5, 0, 0);
            button.Content = frame;
            swatches.Add((a.Key, frame, tick));
        }
        PaintTheme();

        editor.Add(note.M(0, 6));
    }
}
