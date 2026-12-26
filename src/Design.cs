global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Media;
global using System.Windows.Input;
global using System.Windows.Threading;
global using System.Windows.Controls.Primitives;
global using static CodexMonitor.Design;
using System.Windows.Markup;
using System.Windows.Shell;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Windows.Documents;
namespace CodexMonitor;

public static partial class Design
{
    public const string Ink = "#0F1012", Panel = "#17191C", Raised = "#24272B", BorderColor = "#323539", Muted = "#A0A6AF", Paper = "#F1F3F5", Mint = "#73DAB3", Blue = "#8DBEFF", Amber = "#F6C77C", Pink = "#FF8B97", Lilac = "#98C3F0";
    public static readonly FontFamily Sans = new("Segoe UI, Microsoft YaHei UI");
    public static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Microsoft YaHei UI");
    public static readonly FontFamily Symbols = new("Segoe MDL2 Assets");
    static readonly Dictionary<string, SolidColorBrush> palette = new();
    public static SolidColorBrush C(string hex)
    {
        if (!palette.TryGetValue(hex, out var b)) { b = new(Resolve(hex)); palette[hex] = b; }
        return b;
    }
    public static void Theme()
    {
        var xaml = """
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
  <Style TargetType="Button">
    <Setter Property="HorizontalContentAlignment" Value="Center"/>
    <Setter Property="Foreground" Value="#C1C6CD"/><Setter Property="Background" Value="Transparent"/>
    <Setter Property="Padding" Value="11,7"/><Setter Property="MinHeight" Value="28"/><Setter Property="Cursor" Value="Hand"/>
    <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Button">
      <Border Name="Frame" CornerRadius="5" BorderThickness="1" BorderBrush="Transparent" Padding="{TemplateBinding Padding}" Background="{TemplateBinding Background}">
        <ContentPresenter HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" VerticalAlignment="Center" RecognizesAccessKey="False"/>
      </Border>
      <ControlTemplate.Triggers>
        <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Frame" Property="Background" Value="#303337"/><Setter Property="Foreground" Value="White"/></Trigger>
        <Trigger Property="IsPressed" Value="True"><Setter TargetName="Frame" Property="Background" Value="#414448"/></Trigger>
        <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Frame" Property="BorderBrush" Value="#8DBEFF"/><Setter TargetName="Frame" Property="BorderThickness" Value="1"/></Trigger>
        <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.46"/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <ControlTemplate x:Key="BareAction" TargetType="Button">
    <Border Background="Transparent" Padding="{TemplateBinding Padding}" BorderThickness="1" BorderBrush="Transparent" CornerRadius="5" x:Name="Bare">
      <ContentPresenter HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" VerticalAlignment="Center"/>
    </Border>
    <ControlTemplate.Triggers>
      <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Bare" Property="BorderBrush" Value="#8DBEFF"/></Trigger>
      <Trigger Property="IsEnabled" Value="False"><Setter TargetName="Bare" Property="Opacity" Value="0.46"/></Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate>
  <ControlTemplate x:Key="CaptionAction" TargetType="Button">
    <Border Background="{TemplateBinding Background}" x:Name="Hit">
      <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
    </Border>
    <ControlTemplate.Triggers>
      <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Hit" Property="Background" Value="#303337"/></Trigger>
      <Trigger Property="IsPressed" Value="True"><Setter TargetName="Hit" Property="Background" Value="#414448"/></Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate>
  <ControlTemplate x:Key="CloseAction" TargetType="Button">
    <Border Background="Transparent" x:Name="Hit">
      <TextBlock x:Name="Cross" Text="&#xE8BB;" FontFamily="Segoe MDL2 Assets" FontSize="11"
                 Foreground="{TemplateBinding Foreground}" HorizontalAlignment="Center" VerticalAlignment="Center"/>
    </Border>
    <ControlTemplate.Triggers>
      <Trigger Property="IsMouseOver" Value="True">
        <Setter TargetName="Hit" Property="Background" Value="#C42B1C"/>
        <Setter TargetName="Cross" Property="Foreground" Value="#FFFFFF"/>
      </Trigger>
      <Trigger Property="IsPressed" Value="True">
        <Setter TargetName="Hit" Property="Background" Value="#A12419"/>
        <Setter TargetName="Cross" Property="Foreground" Value="#FFFFFF"/>
      </Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate>
  <Style TargetType="Button" x:Key="CommandBody">
    <Setter Property="Cursor" Value="Hand"/>
    <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Button">
      <Border Name="Body" Background="Transparent" CornerRadius="3">
        <ContentPresenter VerticalAlignment="Center" HorizontalAlignment="Stretch"/>
      </Border>
      <ControlTemplate.Triggers>
        <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Body" Property="Background" Value="#0CFFFFFF"/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <ControlTemplate x:Key="EditMenu" TargetType="ContextMenu">
    <Border CornerRadius="7" Padding="{TemplateBinding Padding}" BorderThickness="1"
            BorderBrush="{TemplateBinding BorderBrush}" Background="{TemplateBinding Background}">
      <ItemsPresenter KeyboardNavigation.DirectionalNavigation="Cycle" SnapsToDevicePixels="True"/>
    </Border>
  </ControlTemplate>
  <ControlTemplate x:Key="EditMenuItem" TargetType="MenuItem">
    <Border Name="Row" Background="Transparent" Padding="12,7" CornerRadius="4">
      <ContentPresenter ContentSource="Header"/>
    </Border>
    <ControlTemplate.Triggers>
      <Trigger Property="IsHighlighted" Value="True"><Setter TargetName="Row" Property="Background" Value="#303337"/></Trigger>
      <Trigger Property="IsEnabled" Value="False"><Setter TargetName="Row" Property="Opacity" Value="0.46"/></Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate>
  <ControlTemplate x:Key="SecretField" TargetType="PasswordBox">
    <Border x:Name="Frame" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" CornerRadius="5" BorderThickness="1">
      <ScrollViewer x:Name="PART_ContentHost" VerticalAlignment="Center"/>
    </Border>
    <ControlTemplate.Triggers>
      <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Frame" Property="BorderBrush" Value="#6394DA"/></Trigger>
      <Trigger Property="IsEnabled" Value="False"><Setter TargetName="Frame" Property="Opacity" Value="0.46"/></Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate>
  <Style TargetType="TextBox">
    <Setter Property="Foreground" Value="#DFE9F5"/><Setter Property="Background" Value="#191B1E"/><Setter Property="BorderBrush" Value="#34383F"/><Setter Property="CaretBrush" Value="#73DAB3"/>
    <Setter Property="BorderThickness" Value="1"/><Setter Property="Padding" Value="8,5"/><Setter Property="VerticalContentAlignment" Value="Center"/>
    <Setter Property="SelectionBrush" Value="#4877B1"/>
    <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="TextBox">
      <Border Name="Frame" CornerRadius="5" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}">
        <ScrollViewer x:Name="PART_ContentHost"/></Border>
      <ControlTemplate.Triggers><Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Frame" Property="BorderBrush" Value="#6394DA"/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType="ListBox">
    <Setter Property="Background" Value="Transparent"/><Setter Property="BorderThickness" Value="0"/>
    <Setter Property="ScrollViewer.HorizontalScrollBarVisibility" Value="Disabled"/>
    <Setter Property="ScrollViewer.VerticalScrollBarVisibility" Value="Auto"/>
    <Setter Property="VirtualizingPanel.IsVirtualizing" Value="True"/><Setter Property="VirtualizingPanel.VirtualizationMode" Value="Recycling"/>
    <Setter Property="VirtualizingPanel.ScrollUnit" Value="Pixel"/>
    <Setter Property="ScrollViewer.CanContentScroll" Value="True"/>
  </Style>
  <Style TargetType="ListBoxItem">
    <Setter Property="Padding" Value="0"/><Setter Property="HorizontalContentAlignment" Value="Stretch"/>
    <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ListBoxItem">
      <Border x:Name="Row" Background="Transparent"><ContentPresenter/></Border>
      <ControlTemplate.Triggers>
        <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Row" Property="Background" Value="#1F2226"/></Trigger>
        <Trigger Property="IsSelected" Value="True"><Setter TargetName="Row" Property="Background" Value="#262A2F"/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType="ScrollBar">
    <Setter Property="Width" Value="9"/><Setter Property="Background" Value="Transparent"/>
    <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ScrollBar">
      <Track Name="PART_Track" IsDirectionReversed="True" Margin="1,2">
        <Track.Thumb><Thumb><Thumb.Template><ControlTemplate><Border Background="#484D55" CornerRadius="4" Margin="1"/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
        <Track.DecreaseRepeatButton><RepeatButton Opacity="0" Command="ScrollBar.PageUpCommand"/></Track.DecreaseRepeatButton>
        <Track.IncreaseRepeatButton><RepeatButton Opacity="0" Command="ScrollBar.PageDownCommand"/></Track.IncreaseRepeatButton>
      </Track>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType="CheckBox">
    <Setter Property="Foreground" Value="#DBE9FB"/><Setter Property="Cursor" Value="Hand"/>
    <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="CheckBox">
      <StackPanel Orientation="Horizontal" Background="Transparent">
        <ContentPresenter VerticalAlignment="Center" Margin="0,0,9,0"/>
        <Border x:Name="Track" Width="42" Height="24" CornerRadius="12" Background="#44484F" BorderThickness="1" BorderBrush="Transparent">
           <Ellipse x:Name="Thumb" Fill="#F1F3F5" Width="16" Height="16" Margin="3,0" HorizontalAlignment="Left"/>
        </Border>
      </StackPanel>
      <ControlTemplate.Triggers>
        <Trigger Property="IsChecked" Value="True">
            <Setter TargetName="Track" Property="Background" Value="#73DAB3"/>
            <Setter TargetName="Thumb" Property="HorizontalAlignment" Value="Right"/>
            <Setter TargetName="Thumb" Property="Fill" Value="#13291F"/>
        </Trigger>
        <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Track" Property="BorderBrush" Value="White"/></Trigger>
        <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Track" Property="BorderBrush" Value="#8DBEFF"/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType="ToolTip"><Setter Property="Background" Value="#1D2A3C"/><Setter Property="Foreground" Value="#F1F3F5"/><Setter Property="BorderBrush" Value="#354559"/><Setter Property="Padding" Value="9,6"/></Style>
</ResourceDictionary>
""";
        Application.Current.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(ThemeXaml(xaml)));
        ToolTipService.InitialShowDelayProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(500));
        EventManager.RegisterClassHandler(typeof(FrameworkElement), ToolTipService.ToolTipOpeningEvent,
            new ToolTipEventHandler(HoverHint.Open));
    }
    public static TextBlock T(string text, double size = 14, string color = Paper, bool bold = false, bool mono = false)
    {
        return new() { Text = text, FontFamily = mono ? Mono : Sans, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, FontSize = size, Foreground = C(color), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    }
    public static TextBlock Highlight(string text, string query, int size, string color)
    {
        var block = T("", size, color, false, true);
        if (query.Length == 0) { block.Text = text; return block; }
        int last = 0;
        for (int i = 0; i < 120; i++)
        {
            int next = text.IndexOf(query, last, StringComparison.OrdinalIgnoreCase); if (next < 0) break;
            block.Inlines.Add(new Run(text[last..next]));
            block.Inlines.Add(new Run(text.Substring(next, query.Length)) { Background = C("#74552D"), Foreground = C("#FFF2C9") }); last = next + query.Length;
        }
        block.Inlines.Add(new Run(text[last..])); return block;
    }
    public static TElement M<TElement>(this TElement obj, double l, double top = 0, double r = 0, double b = 0) where TElement : FrameworkElement { obj.Margin = new(l, top, r, b); return obj; }
    public static TElement Add<TElement>(this System.Windows.Controls.Panel p, TElement e, Dock dock = Dock.Left) where TElement : UIElement { DockPanel.SetDock(e, dock); p.Children.Add(e); return e; }
    public static StackPanel H() => new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    public static Border Box(UIElement? child, string bg = Panel, double r = 6, double pad = 0, string? line = null) => new() { Background = C(bg), Child = child, CornerRadius = new(r), Padding = new(pad), BorderThickness = new(line == null ? 0 : 1), BorderBrush = line == null ? null : C(line) };
    public static TextBlock Icon(string glyph, double size = 15, string? color = null)
    {
        var b = new TextBlock { FontFamily = Symbols, FontSize = size, Text = glyph, VerticalAlignment = VerticalAlignment.Center };
        if (color != null) b.Foreground = C(color); return b;
    }
    public static Button B(string label, Action act, string glyph = "", string? hint = null, bool active = false)
    {
        var b = new Button { ToolTip = hint, FontSize = 14, FontFamily = Sans, VerticalAlignment = VerticalAlignment.Center };
        if (glyph == "") b.Content = label;
        else
        {
            var p = H(); p.Add(Icon(glyph, 15));
            if (label != "") p.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }.M(7));
            b.Content = p;
        }
        System.Windows.Automation.AutomationProperties.SetName(b, label.Length > 0 ? label : hint ?? L("action"));
        b.Click += (_, _) => act(); if (active) Active(b, true); return b;
    }
    public static void Active(Button b, bool on) { b.Background = C(on ? "#20392F" : "Transparent"); b.Foreground = C(on ? Mint : "#C1C6CD"); }
    public static TextBox Field(string text = "", double width = double.NaN) => Editor(new TextBox { Text = text, FontFamily = Sans, FontSize = 14, Width = width, MinHeight = 34 });
    public static void Choices(FrameworkElement anchor, params (string name, Action act)[] choices) => ShowChoices(anchor, null, choices);
    internal static void ShowChoices(FrameworkElement anchor, string? selected, (string name, Action act)[] choices,
        Func<int, FrameworkElement>? leading = null)
    {
        if (MenuPopup.ToggleOff(anchor) || choices.Length == 0) return;
        var list = new StackPanel { MinWidth = Math.Clamp(anchor.ActualWidth - 10, 156, 370), MaxWidth = 380 };
        var pop = new Popup
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.Bottom,
            AllowsTransparency = true,
            VerticalOffset = 4,
            Child = Box(new ScrollViewer { Content = list, MaxHeight = Math.Min(490, SystemParameters.WorkArea.Height * .68), VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, Raised, 7, 5, "#3B3E43")
        };
        int index = 0;
        foreach (var (name, act) in choices)
        {
            bool chosen = selected == name;
            if (chosen) index = list.Children.Count;
            var button = B(name, () => { pop.IsOpen = false; act(); }, active: chosen);
            button.MinHeight = 36; button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var row = new DockPanel();
            if (selected != null) row.Add(Icon(chosen ? "\uE73E" : "", 14, Mint).M(12), Dock.Right).Width = 14;
            if (leading != null) row.Add(leading(list.Children.Count).M(0, 0, 8));
            var label = row.Add(T(name, 14, chosen ? Mint : Paper));
            if (name.Length > 22) label.ToolTip = name;
            button.Content = row; list.Add(button);
        }
        pop.Child.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Up or Key.Down or Key.Home or Key.End)) return;
            index = e.Key switch { Key.Home => 0, Key.End => choices.Length - 1, _ => (index + (e.Key == Key.Down ? 1 : -1) + choices.Length) % choices.Length };
            var target = (Button)list.Children[index]; target.Focus(); target.BringIntoView(); e.Handled = true;
        };
        MenuPopup.Track(pop, anchor);
        pop.Opened += (_, _) => { if (pop.IsOpen) { var target = (Button)list.Children[index]; target.Focus(); target.BringIntoView(); } };
        pop.IsOpen = true;
    }
    public static Button Pick(string label, IEnumerable<string> values, Action<string> choose)
    {
        var options = values.ToArray(); var current = label;
        var caption = T(label, 14, Paper); caption.MaxWidth = 205;
        Button b = null!;
        b = B(label, () => ShowChoices(b, Locale.Resolve(current), options.Select(s => (Locale.Resolve(s), (Action)(() =>
        {
            current = Locale.Resolve(s); caption.Text = current; choose(current);
        }))).ToArray()));
        var content = new DockPanel();
        content.Add(Icon("\uE70D", 11, Muted).M(12), Dock.Right);
        content.Add(caption); b.Content = content;
        b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        b.Background = C(Raised); b.MinWidth = 106;
        return b;
    }
    public static void Copy(string val, Button b) => CopyFrom(b, () => Task.FromResult(val));
    internal static async void CopyFrom(FrameworkElement b, Func<Task<string>> read)
    {
        var window = Window.GetWindow(b);
        if (window == null) return;
        HoverHint.Close();
        CopyResult result;
        try { result = await ((window as FrameWindow)?.Transfers ?? ClipboardWriter.SystemWriter).Write(new WindowInteropHelper(window).Handle, read); }
        catch (Exception) { result = CopyResult.Failed; }
        if (!b.IsVisible || !window.IsActive || result is CopyResult.Superseded or CopyResult.Copied) return;
        HoverHint.Show(b, result switch
        {
            CopyResult.Empty => L("emptyCopy"),
            CopyResult.Locked => L("lockedClipboard"),
            _ => L("failedCopy")
        }, result);
    }
    public static TChild? Find<TChild>(DependencyObject? obj) where TChild : DependencyObject
    {
        if (obj == null) return null;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(obj); i++)
        {
            var child = VisualTreeHelper.GetChild(obj, i);
            if (child is TChild result) return result;
            if (Find<TChild>(child) is { } found) return found;
        }
        return null;
    }
    public static string Hue(Phase status) => status switch { Phase.Success => Mint, Phase.Running => Blue, Phase.Failed or Phase.Denied => Pink, Phase.Approval or Phase.Sent => Amber, _ => Muted };
    public static string Glyph(Phase status) => status switch { Phase.Success => "\uE73E", Phase.Running => "\uE768", Phase.Failed or Phase.Denied => "\uE783", Phase.Approval => "\uE72E", Phase.Cancelled => "\uE711", Phase.Sent => "\uE724", _ => "\uE9CE" };
    public static ImageSource Mark() => BrandArt.Create();
}
// A pane can move to another HWND while hovered. Detach the hint from its
// owner before that window disappears, without retaining WPF's hover geometry.
internal static class HoverHint
{
    static FrameworkElement? owner;
    static Popup? hint;
    static bool feedback;
    static readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(7) };
    static HoverHint() { timer.Tick += (_, _) => Close(); }
    public static void Open(object sender, ToolTipEventArgs args)
    {
        if (feedback && ReferenceEquals(owner, sender)) { args.Handled = true; return; }
        if (sender is not FrameworkElement element || element.ToolTip is not string text) return;
        args.Handled = true;
        Close();
        if (!element.IsVisible || !element.IsMouseOver || string.IsNullOrWhiteSpace(text)) return;
        Show(element, text);
    }
    internal static bool Showing => hint?.IsOpen == true;
    internal static void Show(FrameworkElement element, string text, CopyResult? result = null)
    {
        Close();
        owner = element;
        feedback = result.HasValue;
        timer.Interval = TimeSpan.FromMilliseconds(feedback ? 1700 : 7000);
        var message = T(text, 13, result == null ? Paper : Amber); message.MaxWidth = 440; message.TextWrapping = TextWrapping.Wrap;
        hint = new Popup
        {
            PlacementTarget = owner,
            Placement = feedback ? PlacementMode.Bottom : PlacementMode.Mouse,
            VerticalOffset = 5,
            AllowsTransparency = true,
            StaysOpen = true,
            IsHitTestVisible = false,
            Child = Box(message, Raised, 6, 9, "#454852")
        };
        if (!feedback) owner.MouseLeave += Leave;
        owner.Unloaded += Unload;
        owner.PreviewMouseDown += Click;
        hint.IsOpen = true; timer.Start();
    }
    static void Click(object sender, MouseButtonEventArgs args) => Close();
    static void Unload(object sender, RoutedEventArgs args) => Close();
    static void Leave(object sender, MouseEventArgs args) => Close();
    public static void Close()
    {
        timer.Stop();
        feedback = false;
        if (owner != null)
        {
            owner.MouseLeave -= Leave;
            owner.Unloaded -= Unload;
            owner.PreviewMouseDown -= Click;
            owner = null;
        }
        var popup = hint; hint = null;
        if (popup != null) { popup.IsOpen = false; popup.PlacementTarget = null; }
    }
}
public partial class FrameWindow : Window
{
    const int DarkModeAttribute = 20, CornerPreferenceAttribute = 33, BorderColorAttribute = 34;
    const int RoundWindow = 2;
    static bool NativeCorners => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && !SystemParameters.IsRemoteSession;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, uint flags);
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
    internal ClipboardWriter Transfers { get; init; } = ClipboardWriter.SystemWriter;
    public readonly DockPanel Root = new() { LastChildFill = true };
    public readonly DockPanel Bar = new() { Height = 54, Background = C("#0F1012"), LastChildFill = true };
    public readonly StackPanel Right = H();
    public FrameWindow(string title, double width, double height, bool header = true, string? closeHint = null)
    {
        Language = XmlLanguage.GetLanguage(Locale.Code);
        Title = title; Width = width; Height = height; MinWidth = 390; MinHeight = 280;
        FontFamily = Sans; FontSize = 13; Background = C(Ink); Foreground = C(Paper); Icon = Mark();
        UseLayoutRounding = true; TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Content = Root;
        Closing += (_, _) => HoverHint.Close();
        Deactivated += (_, _) => HoverHint.Close();
        SourceInitialized += (_, _) =>
        {
            UpdateChrome();
            // Keep the action bar reachable on small displays and with high DPI.
            if (this is Dashboard { Isolated: true } || Owner is Dashboard { Isolated: true }) return;
            var work = SystemParameters.WorkArea;
            if (work.Width > 0 && work.Height > 0)
            {
                MinWidth = Math.Min(MinWidth, work.Width);
                MinHeight = Math.Min(MinHeight, work.Height);
                if (WindowState == WindowState.Normal && WindowStartupLocation != WindowStartupLocation.Manual)
                {
                    Width = Math.Max(MinWidth, Math.Min(Width, work.Width - 12));
                    Height = Math.Max(MinHeight, Math.Min(Height, work.Height - 12));
                }
            }
        };
        if (!header) return;
        // A thin DWM frame keeps native antialiasing and shadows on Windows 11.
        // With no glass, WPF uses a rounded window region and squares maximized windows.
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 49,
            ResizeBorderThickness = new(6),
            CornerRadius = new(10),
            GlassFrameThickness = NativeCorners ? new(1) : new(0),
            UseAeroCaptionButtons = false
        });
        Root.Add(Bar, Dock.Top);
        SetupCaption(closeHint);
        Bar.Add(Right, Dock.Right); WindowChrome.SetIsHitTestVisibleInChrome(Right, true);
    }
    public void Maximize() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    public void Brand(string name)
    {
        Bar.Add(new Image { Source = Mark(), Width = 30, Height = 30 }.M(15, 0, 10));
        Bar.Add(T(name, 17, Paper, true).M(0, 0, 22));
    }
    public Bounds SaveRect(bool mini = false)
    {
        var r = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        return new(r.X, r.Y, r.Width, r.Height, Topmost, mini, WindowState == WindowState.Maximized);
    }
    public void Restore(Bounds? b)
    {
        if (b == null)
        {
            Width = Math.Min(Width, SystemParameters.WorkArea.Width * 0.94); Height = Math.Min(Height, SystemParameters.WorkArea.Height * 0.94); return;
        }
        Width = Math.Max(b.W, MinWidth); Height = Math.Max(b.H, MinHeight); Topmost = b.Top;
        WindowStartupLocation = WindowStartupLocation.Manual; Left = b.X; Top = b.Y;
        SourceInitialized += (_, _) => Recover();
        if (b.Max) WindowState = WindowState.Maximized;
    }
    public void Recover()
    {
        if (!IsInitialized || WindowState != WindowState.Normal || double.IsNaN(Left)) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        if (MonitorFromPoint(new() { x = (int)((Left + 75) * dpi.DpiScaleX), y = (int)((Top + 18) * dpi.DpiScaleY) }, 0) == IntPtr.Zero)
        {
            var area = SystemParameters.WorkArea; Width = Math.Min(area.Width, Width); Height = Math.Min(area.Height, Height);
            Left = area.Left + (area.Width - Width) / 2; Top = area.Top + (area.Height - Height) / 2;
        }
    }
}
