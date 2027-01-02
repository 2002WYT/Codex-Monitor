using System.Windows.Markup;

namespace CodexMonitor;
public sealed partial class Dashboard
{
    internal static readonly (string Font, string Name)[] recommended = [
        ("Consolas","Consolas"),("Cascadia Mono","Cascadia Mono"),("JetBrains Mono","JetBrains Mono"),
        ("Fira Code","Fira Code"),("Sarasa Mono SC","更纱黑体 Mono"),("Microsoft YaHei UI","微软雅黑"),
        ("DengXian","等线"),("Segoe UI","Segoe UI"),("Courier New","Courier New"),("Lucida Console","Lucida Console")
    ];
    internal static readonly Lazy<HashSet<string>> installed = new(() => Fonts.SystemFontFamilies.SelectMany(f => f.FamilyNames.Values.Append(f.Source)).ToHashSet(StringComparer.OrdinalIgnoreCase));
    FontFamily? typeFace;
    string faceName = "";
    public FontFamily CodeFace
    {
        get
        {
            if (typeFace == null || faceName != Opt.Typeface)
            {
                faceName = Opt.Typeface;
                typeFace = new FontFamily((recommended.Any(f => f.Font == faceName) ? faceName : "Consolas") + ", Microsoft YaHei UI, Segoe UI Symbol");
            }
            return typeFace;
        }
    }
    bool redrawScheduled;
    DispatcherTimer? typographySave;
    internal void AppearanceChanged()
    {
        if (redrawScheduled) return;
        redrawScheduled = true;
        Dispatcher.InvokeAsync(() =>
        {
            redrawScheduled = false;
            foreach (var pane in Panes.Values) pane.UpdateAppearance();
            foreach (var detail in Application.Current.Windows.OfType<Detail>().Where(d => d.Owner == this)) detail.Reflow();
            if (typographySave == null)
            {
                typographySave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
                typographySave.Tick += (_, _) => { typographySave.Stop(); TrySave(); };
            }
            typographySave.Stop(); typographySave.Start();
        }, DispatcherPriority.Render);
    }
    public void SetSize(int value, Pane? pane)
    {
        int n = Math.Clamp(value, 11, 30);
        if (pane == null) { Opt.TextSize = n; Opt.Fonts.Clear(); }
        else Opt.Fonts[pane.Key] = n;
        foreach (var p in Panes.Values) p.Size = Math.Clamp(Opt.Fonts.GetValueOrDefault(p.Key, Opt.TextSize), 11, 30);
        AppearanceChanged();
    }
    bool ResizeShortcut(KeyEventArgs e, Pane? pane)
    {
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return false;
        int step = e.Key switch { Key.OemPlus or Key.Add => 1, Key.OemMinus or Key.Subtract => -1, Key.D0 or Key.NumPad0 => 0, _ => 99 };
        if (step == 99) return false;
        int current = pane?.Size ?? Opt.TextSize;
        SetSize(step == 0 ? 16 : current + step, pane);
        return e.Handled = true;
    }
    internal void Typography(Pane? pane) => new Preferences(this, PreferencePage.Fonts, pane).ShowDialog();
}

public enum PreferencePage { General, Look, Fonts, Commands, About }

public sealed partial class Preferences
{
    string draftFont = "Consolas";
    int draftSize;
    Dictionary<string, int> draftOverrides = new();
    bool draftCompact, draftImportance;
    string draftGuide = "hover";
    bool draftExplanations;
    int draftLimit;
    readonly Pane? scope;
    internal Slider? SizeSlider;
    void ReadDraft()
    {
        draftMode = Mode; draftAccent = Accent.Key;
        draftFont = main.Opt.Typeface;
        draftSize = main.Opt.TextSize;
        draftOverrides = new(main.Opt.Fonts);
        draftCompact = main.Opt.Compact;
        draftImportance = main.Opt.ShowImportance;
        draftExplanations = main.Opt.ShowExplanations;
        draftGuide = main.Opt.GuideMode;
        useRules = main.Opt.UseLexicon; rules = [.. main.Opt.Lexicon];
        draftLimit = main.Opt.RecentLimit;
    }
    void SaveDraft()
    {
        main.Opt.ColorMode = draftMode; main.Opt.Accent = draftAccent;
        main.Opt.Typeface = draftFont;
        main.Opt.TextSize = draftSize;
        main.Opt.Fonts = draftOverrides;
        main.Opt.Compact = draftCompact;
        main.Opt.RecentLimit = draftLimit;
        main.Opt.ShowExplanations = draftExplanations;
        main.Opt.GuideMode = draftGuide;
        main.Opt.UseLexicon = useRules; main.Opt.Lexicon = [.. rules];
        main.Opt.ShowImportance = draftImportance;
    }
    void ApplyDraft(bool resetImportance)
    {
        if (resetImportance) main.SetImportance(null);
        foreach (var p in main.Panes.Values) p.Size = Math.Clamp(draftOverrides.GetValueOrDefault(p.Key, draftSize), 11, 30);
        main.AppearanceChanged();
    }
    static Slider SliderControl(int value)
    {
        var slider = new Slider { Minimum = 11, Maximum = 30, Value = value, TickFrequency = 1, IsSnapToTickEnabled = true, IsMoveToPointEnabled = true, Height = 36, VerticalAlignment = VerticalAlignment.Center };
        slider.Template = (ControlTemplate)XamlReader.Parse(ThemeXaml("""
<ControlTemplate TargetType="Slider" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
  <Grid Background="Transparent">
    <Border Background="#3E4349" CornerRadius="2" Height="4" VerticalAlignment="Center"/>
    <Track x:Name="PART_Track">
      <Track.DecreaseRepeatButton><RepeatButton Command="Slider.DecreaseLarge"><RepeatButton.Template><ControlTemplate><Grid Background="Transparent"><Border Height="4" CornerRadius="2" Background="#70DDB8"/></Grid></ControlTemplate></RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>
      <Track.Thumb><Thumb Width="20" Cursor="SizeWE"><Thumb.Template><ControlTemplate><Ellipse Width="18" Height="18" Stroke="#D8FFF1" Fill="#70DDB8"/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
      <Track.IncreaseRepeatButton><RepeatButton Command="Slider.IncreaseLarge" Opacity="0"/></Track.IncreaseRepeatButton>
    </Track>
  </Grid>
</ControlTemplate>
"""));
        System.Windows.Automation.AutomationProperties.SetName(slider, L("fontSize"));
        return slider;
    }

    void FontPage()
    {
        var title = editor.Add(new DockPanel());
        var slider = SizeSlider = SliderControl(scope == null ? draftSize : draftOverrides.GetValueOrDefault(scope.Key, draftSize));
        title.Add(B(scope == null ? L("defaults") : L("inheritSize"), () =>
        {
            if (scope == null) { draftFont = "Consolas"; draftSize = 16; draftOverrides.Clear(); }
            else draftOverrides.Remove(scope.Key);
            SelectPage(PreferencePage.Fonts);
        }), Dock.Right);
        title.Add(T(L("fonts"), 21, Paper, true));
        var preview = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var sample = preview.Add(T("›  git status --short", 16, Paper, false, true));
        var result = preview.Add(T(L("cleanTree"), 15, Muted, false, true).M(0, 5));
        var example = editor.Add(Box(preview, Ink, 7, 16, BorderColor).M(0, 16, 0, 18)); example.MinHeight = 103;
        var size = editor.Add(new DockPanel { Height = 42 });
        var label = size.Add(T(scope == null ? L("defaultSize") : L("sizeOf", main.PanelName(scope.Key)), 15, Paper, true).M(0, 0, 16)); label.MaxWidth = 160;
        var stepper = H();
        var down = stepper.Add(B("", () => slider.Value--, "\uE738", L("smaller")));
        var number = stepper.Add(T("16", 16, Paper, true, true)); number.Width = 44; number.TextAlignment = TextAlignment.Center;
        var up = stepper.Add(B("", () => slider.Value++, "\uE710", L("larger")));
        down.Width = up.Width = 36;
        down.Height = up.Height = 34;
        down.Padding = up.Padding = new(0);
        size.Add(Box(stepper, Raised, 6).M(16), Dock.Right);
        size.Add(slider);
        editor.Add(T(scope == null ? L("commandFont") : L("allFonts"), 15, Paper, true).M(0, 21, 0, 10));
        var familyGrid = editor.Add(new UniformGrid { Columns = 2 }.M(-4, 0, -4, 0));
        List<(Button Button, TextBlock Check, string Name)> buttons = [];
        void Paint()
        {
            number.Text = ((int)slider.Value).ToString();
            down.IsEnabled = slider.Value > slider.Minimum;
            up.IsEnabled = slider.Value < slider.Maximum;
            sample.FontFamily = result.FontFamily = new FontFamily(draftFont + ", Microsoft YaHei UI, Segoe UI Symbol");
            sample.FontSize = slider.Value; result.FontSize = Math.Max(11, slider.Value - 1);
            foreach (var (button, mark, name) in buttons)
            {
                var chosen = draftFont == name;
                button.Background = C(chosen ? "#203C34" : "#22252A");
                mark.Visibility = chosen ? Visibility.Visible : Visibility.Hidden;
            }
        }
        foreach (var font in Dashboard.recommended.Where(f => Dashboard.installed.Value.Contains(f.Font) || f.Font is "Consolas" or "Microsoft YaHei UI"))
        {
            var face = Locale.Code == "zh-CN" ? font.Name : font.Font;
            var b = familyGrid.Add(B(face, () => { draftFont = font.Font; Paint(); }).M(4));
            b.Height = 38; b.Padding = new(12, 0, 12, 0); b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var cell = new DockPanel();
            var selected = cell.Add(Icon("\uE73E", 14, Mint), Dock.Right);
            cell.Add(T(face, 14, Paper));
            b.Content = cell;
            buttons.Add((b, selected, font.Font));
        }
        slider.ValueChanged += (_, _) =>
        {
            if (scope == null) { draftSize = (int)slider.Value; draftOverrides.Clear(); }
            else draftOverrides[scope.Key] = (int)slider.Value;
            Paint();
        };
        Paint();
        editor.Add(note.M(0, 8));
    }

    void CommandPage()
    {
        editor.Add(T(L("commandList"), 21, Paper, true));
        CheckBox Toggle(string title, bool initial)
        {
            var line = editor.Add(new DockPanel { MinHeight = 46 });
            var toggle = line.Add(new CheckBox { IsChecked = initial, VerticalAlignment = VerticalAlignment.Center }, Dock.Right);
            System.Windows.Automation.AutomationProperties.SetName(toggle, title);
            var text = line.Add(T(title, 15).M(0, 6, 12, 6));
            text.TextWrapping = TextWrapping.Wrap;
            text.Cursor = Cursors.Hand;
            text.MouseLeftButtonUp += (_, _) => toggle.IsChecked = toggle.IsChecked != true;
            editor.Add(Box(null, BorderColor, 0)).Height = 1;
            return toggle;
        }
        var compact = Toggle(L("trimFinished"), draftCompact);
        var importance = Toggle(L("showImportance"), draftImportance);
        var sample = new StackPanel();
        string[] modes = ["hover", "always"];
        string[] modeLabels = [L("guideHover"), L("guideAlways")];
        var guideLine = editor.Add(new DockPanel { MinHeight = 46 });
        var toggleGuide = guideLine.Add(new CheckBox { IsChecked = draftExplanations, VerticalAlignment = VerticalAlignment.Center }, Dock.Right);
        System.Windows.Automation.AutomationProperties.SetName(toggleGuide, L("commandGuide"));
        var guideMenu = guideLine.Add(Pick(modeLabels[Array.IndexOf(modes, draftGuide)], modeLabels, value =>
        {
            int index = Array.FindIndex(modeLabels, t => Locale.Resolve(t) == value);
            if (index >= 0) { draftGuide = modes[index]; Preview(); }
        }), Dock.Right);
        guideMenu.Width = 166;
        guideMenu.Margin = new(0, 0, 8, 0);
        guideMenu.Visibility = draftExplanations ? Visibility.Visible : Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetName(guideMenu, L("guideDisplay"));
        var guideTitle = guideLine.Add(T(L("commandGuide"), 15).M(0, 6, 12, 6));
        guideTitle.TextWrapping = TextWrapping.Wrap;
        guideTitle.Cursor = Cursors.Hand;
        guideTitle.MouseLeftButtonUp += (_, _) => toggleGuide.IsChecked = toggleGuide.IsChecked != true;
        editor.Add(Box(null, BorderColor, 0)).Height = 1;
        LexiconRow();
        editor.Add(T(L("listSize"), 15, Paper, true).M(0, 15, 0, 10));
        var ranges = editor.Add(new UniformGrid { Rows = 1, Columns = 3 }.M(-4, 0, -4, 0));
        void Preview()
        {
            sample.Children.Clear();
            string[] examples = ["git status --short", "dotnet build", "dotnet test --no-build"];
            string[] results = [" M src/Monitor.cs", L("built"), L("testsPassed")];
            for (int i = draftLimit == 1 ? 2 : 0; i < 3; i++)
            {
                if (sample.Children.Count > 0) sample.Add(Box(null, BorderColor, 0).M(0, 8, 0, 8)).Height = 1;
                var row = sample.Add(new DockPanel());
                if (draftImportance)
                {
                    var level = i == 0 ? Importance.Low : Importance.Normal;
                    row.Add(new ImportanceLabel(level, CommandRank.Label(level)).M(12), Dock.Right);
                }
                var command = row.Add(T("›  " + examples[i], 14, Paper, false, true));
                if (draftExplanations && CommandGuide.Explain(examples[i], language) is { } guide)
                {
                    if (draftGuide == "hover") command.ToolTip = guide.Display;
                    else sample.Add(T(guide.Display, 13, Blue).M(21, 2));
                }
                if (!draftCompact || i == 2) sample.Add(T("   " + results[i], 13, Muted, false, true).M(0, 3));
            }
        }
        compact.Checked += Changed; compact.Unchecked += Changed;
        importance.Checked += Changed; importance.Unchecked += Changed;
        toggleGuide.Checked += Changed; toggleGuide.Unchecked += Changed;
        void Changed(object sender, RoutedEventArgs e)
        {
            draftCompact = compact.IsChecked == true;
            draftImportance = importance.IsChecked == true;
            draftExplanations = toggleGuide.IsChecked == true;
            guideMenu.Visibility = draftExplanations ? Visibility.Visible : Visibility.Collapsed;
            Preview();
        }
        foreach (var (n, name) in new[] { (1, L("latestOne")), (8, L("latestEight")), (0, L("all")) })
        {
            Button b = null!;
            b = ranges.Add(B(name, () =>
            {
                draftLimit = n;
                foreach (Button other in ranges.Children) { Active(other, other == b); if (other != b) other.Background = C(Raised); }
                Preview();
            }, active: draftLimit == n).M(4, 0, 4));
            b.Height = 38;
            if (n != draftLimit) b.Background = C(Raised);
        }
        ranges.ToolTip = L("keepRunning");
        editor.Add(T(L("listPreview"), 15, Paper, true).M(0, 16, 0, 10));
        editor.Add(Box(sample, Ink, 6, 16, BorderColor));
        Preview();
        editor.Add(note.M(0, 8));
    }
}
