using System.Windows.Automation;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace CodexMonitor;

internal sealed class StopAction : Button
{
    readonly ScaleTransform scale = new(1, 1);
    readonly Ellipse fill, ring;
    readonly Rectangle square;
    public StopAction(string label, Action action, string? hint)
    {
        Style = (Style)Application.Current.FindResource(typeof(Button));
        FontFamily = Sans; FontSize = 14;
        Padding = new(8, 5, 8, 5); MinHeight = 32; VerticalAlignment = VerticalAlignment.Center;
        ToolTip = hint;
        AutomationProperties.SetName(this, label != "" ? label : hint ?? L("disconnect"));
        var row = H();
        var glyph = row.Add(new Grid { Width = 20, Height = 20, RenderTransformOrigin = new(.5, .5), RenderTransform = scale, SnapsToDevicePixels = false });
        fill = glyph.Add(new Ellipse { Fill = C(Pink), Opacity = 0 });
        ring = glyph.Add(new Ellipse { StrokeThickness = 1.4 });
        square = glyph.Add(new Rectangle { Width = 8, Height = 8, RadiusX = 1.3, RadiusY = 1.3 });
        if (label != "") Tag = row.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }.M(8));
        Content = row; Click += (_, _) => action();
        MouseEnter += (_, _) => UpdateGlyph(); MouseLeave += (_, _) => UpdateGlyph();
        IsKeyboardFocusedChanged += (_, _) => UpdateGlyph();
        UpdateGlyph();
    }
    protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsPressedChanged(e);
        if (square != null) UpdateGlyph();
    }
    void UpdateGlyph() => Paint(IsMouseOver || IsKeyboardFocused, IsPressed);
    internal void Paint(bool hover, bool down)
    {
        ring.Stroke = C(hover || down ? Pink : Muted);
        square.Fill = C(hover || down ? Pink : "#C1C6CD");
        ring.Opacity = hover || down ? 1 : .83;
        var factor = down ? .9 : hover ? 1.08 : 1;
        var time = TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? (down ? 60 : 110) : 0);
        fill.BeginAnimation(OpacityProperty, new DoubleAnimation(down ? .32 : hover ? .14 : 0, time));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(factor, time));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(factor, time));
    }
}
