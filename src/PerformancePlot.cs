using System.Windows.Shapes;
namespace CodexMonitor;

internal sealed record SeriesPoint(DateTimeOffset Time, double? A, double? B = null, string? Switch = null);

// X values are timestamps. A pause or missing counter creates a gap in the line.
internal sealed class PerformancePlot : FrameworkElement
{
    readonly string primary, secondary;
    SeriesPoint[] points = [];
    double maxY = 100;
    double seconds = 120, gap;
    int hover = -1;
    bool percentage;
    double left;
    readonly string aName, bName;
    public PerformancePlot(string color, string other, string first, string second)
    {
        primary = color; secondary = other; ClipToBounds = true;
        aName = first; bName = second;
        MouseMove += (_, e) => InspectAt(e.GetPosition(this).X);
        MouseLeave += (_, _) => { hover = -1; InvalidateVisual(); };
    }
    internal void InspectAt(double x)
    {
        if (points.Length == 0 || ActualWidth < left + 8) return;
        double target = (ActualWidth - 4 - x) / (ActualWidth - left - 8) * seconds;
        int index = -1; double min = double.MaxValue;
        for (int i = 0; i < points.Length; i++)
        {
            double distance = Math.Abs((points[^1].Time - points[i].Time).TotalSeconds - target);
            if (distance < min) { index = i; min = distance; }
        }
        if (x < left || min > seconds * .08) index = -1;
        if (hover != index) { hover = index; InvalidateVisual(); }
    }
    static double Scale(double peak)
    {
        var unit = peak >= 1073741824 ? 1073741824 : peak >= 1048576 ? 1048576 : peak >= 1024 ? 1024 : 1;
        var target = Math.Max(1, peak / unit * 1.04);
        var mag = Math.Pow(10, Math.Floor(Math.Log10(target)));
        return unit * mag * new[] { 1d, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10 }.First(n => mag * n >= target);
    }
    public void Plot(SeriesPoint[] data, bool percent, int cadence)
    {
        percentage = percent;
        gap = Math.Max(1, cadence) * 2.5;
        seconds = data.Length < 2 ? cadence * 60 : Math.Clamp((data[^1].Time - data[0].Time).TotalSeconds, cadence * 6, cadence * 60);
        var stamp = hover >= 0 && hover < points.Length ? points[hover].Time : default;
        points = data;
        hover = stamp == default ? -1 : Array.FindIndex(data, p => p.Time == stamp);
        maxY = 100;
        if (!percent)
        {
            var peak = points.Select(p => Math.Max(p.A ?? 0, p.B ?? 0)).DefaultIfEmpty(0).Max();
            maxY = Scale(peak);
        }

        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 6 || h < 6) return;
        dc.DrawRectangle(Brushes.Transparent, null, new(0, 0, w, h));
        var grid = new Pen(C("#282F35"), 1);
        const int pad = 10;
        var floor = h - pad;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        FormattedText Text(string s, double size, string color) => new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Sans, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), size, C(color), dpi);
        int steps = h >= 120 ? 4 : 2;
        string Label(double value) => percentage ? $"{value:0}%" : value == 0 ? "0" : DesktopStats.Speed(value);
        var ticks = Enumerable.Range(0, steps + 1).Select(n => Text(Label(maxY * (1d - (double)n / steps)), 12, Muted)).ToArray();
        left = Math.Ceiling(ticks.Max(t => t.Width)) + 11;
        for (int n = 0; n <= steps; n++)
        {
            double y = pad + (floor - pad) * n / steps;
            var note = ticks[n]; dc.DrawText(note, new Point(left - 11 - note.Width, y - note.Height / 2));
            dc.DrawLine(grid, new(left, y), new(w, y));
        }
        dc.DrawLine(grid, new(left, pad), new(left, floor));
        if (points.Length == 0 || w <= left + 8) return;
        double X(int index) => w - 4 - (points[^1].Time - points[index].Time).TotalSeconds / seconds * (w - left - 8);
        double Y(double value) => floor - Math.Clamp(value / maxY, 0, 1) * (floor - pad);
        void Line(string hue, bool alternate)
        {
            var b = C(hue);
            var path = new List<Point>();
            var pen = new Pen(b, 1.9) { LineJoin = PenLineJoin.Round };
            var fill = new LinearGradientBrush(Color.FromArgb(56, b.Color.R, b.Color.G, b.Color.B), Color.FromArgb(4, b.Color.R, b.Color.G, b.Color.B), 90);
            void Flush()
            {
                if (path.Count == 0) return;
                if (path.Count > 1)
                {
                    var blob = new StreamGeometry();
                    using (var writer = blob.Open())
                    {
                        writer.BeginFigure(new(path[0].X, floor), true, true);
                        writer.PolyLineTo(path, false, false);
                        writer.LineTo(new(path[^1].X, floor), false, false);
                    }
                    dc.DrawGeometry(fill, null, blob);
                    for (int i = 1; i < path.Count; i++) dc.DrawLine(pen, path[i - 1], path[i]);
                }
                dc.DrawEllipse(b, null, path[^1], 2.8, 2.8);
                path.Clear();
            }
            for (int i = 0; i < points.Length; i++)
            {
                if (i > 0 && (points[i].Switch != null || (points[i].Time - points[i - 1].Time).TotalSeconds > gap)) Flush();
                if ((alternate ? points[i].B : points[i].A) is not double y) { Flush(); continue; }
                path.Add(new(X(i), Y(y)));
            }
            Flush();
            if (hover >= 0 && (alternate ? points[hover].B : points[hover].A) is double point)
                dc.DrawEllipse(b, new Pen(C(Design.Panel), 1.5), new(X(hover), Y(point)), 4, 4);
        }
        dc.PushClip(new RectangleGeometry(new Rect(left, 0, w - left, h)));
        int change = Array.FindLastIndex(points, p => !string.IsNullOrEmpty(p.Switch));
        if (change >= 0 && X(change) >= left)
        {
            double x = X(change);
            dc.DrawLine(new Pen(C(Amber), 1) { DashStyle = DashStyles.Dash }, new(x, pad), new(x, floor));
            var marker = Text(points[change].Switch!, 11, Amber);
            marker.MaxTextWidth = Math.Max(1, (w - left) * .52); marker.MaxLineCount = 1; marker.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(marker, new(Math.Max(left + 5, Math.Min(x + 6, w - marker.Width - 6)), pad));
        }
        if (hover >= 0) dc.DrawLine(new Pen(C(Muted), 1), new(X(hover), pad), new(X(hover), floor));
        if (points.Any(p => p.B != null)) Line(secondary, true);
        Line(primary, false);
        dc.Pop();
        if (hover >= 0 && X(hover) >= left)
        {
            var record = points[hover];
            string time = record.Time.LocalDateTime.ToString("HH:mm:ss");
            string display = percentage ? ResourceText.Percent(record.A) :
                aName + " " + DesktopStats.Speed(record.A) + "   " + bName + " " + DesktopStats.Speed(record.B);
            var label = Text(time + "    " + display, 13, Paper);
            if (label.Width > w - 22) label = Text(time + "\n" + display, 13, Paper);
            var width = Math.Min(label.Width + 18, w - 2);
            double x = X(hover) + 12 + width <= w ? X(hover) + 12 : X(hover) - width - 12;
            x = Math.Clamp(x, 1, Math.Max(1, w - 1 - width));
            var rect = new Rect(x, 2, width, label.Height + 10);
            dc.DrawRoundedRectangle(C(Raised), new Pen(C(BorderColor), 1), rect, 5, 5);
            dc.DrawText(label, new Point(x + 9, 7));
        }
    }
}

internal sealed class PerformanceChart : Border
{
    readonly TextBlock title, sub, value, aux;
    readonly PerformancePlot plot;
    readonly string suffixA, suffixB;
    readonly bool percent;
    public PerformanceChart(string name, string color, string glyph, string unitA = "", string unitB = "", string other = Blue, Action? open = null, Action<Button>? select = null)
    {
        suffixA = unitA; suffixB = unitB; percent = unitA == "";
        Background = C(Design.Panel); BorderThickness = new(1); BorderBrush = C(BorderColor); CornerRadius = new(8);
        Padding = new(17, 12, 17, 12); MinHeight = 162;
        var body = new DockPanel(); Child = body;
        var line = body.Add(new DockPanel().M(0, 0, 0, 5), Dock.Top);
        line.Add(Icon(glyph, 16, color).M(0, 0, 9));
        title = line.Add(T(name, 16, Paper, true));
        if (open != null)
        {
            line.Add(Icon("\uE76C", 12, Muted).M(8), Dock.Right);
            Cursor = Cursors.Hand;
            MouseEnter += (_, _) => BorderBrush = C(color);
            MouseLeave += (_, _) => BorderBrush = C(BorderColor);
            MouseLeftButtonUp += (_, e) => { open(); e.Handled = true; };
        }
        sub = T("", 13, Muted); sub.TextAlignment = TextAlignment.Right;
        if (select == null) line.Add(sub.M(14));
        else
        {
            Button change = null!;
            change = line.Add(B(L("selectAdapter"), () => select(change)), Dock.Right);
            change.HorizontalAlignment = HorizontalAlignment.Right; change.Padding = new(8, 2, 8, 2);
            var label = H(); sub.MaxWidth = 290;
            label.Add(sub); label.Add(Icon("\uE70D", 11, Muted).M(9));
            change.Content = label;
        }
        var numbers = H();
        body.Add(new Viewbox
        {
            Child = numbers,
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Left,
            Height = 30
        }.M(0, 0, 0, 7), Dock.Top);
        value = numbers.Add(T("—", 22, color, true));
        aux = numbers.Add(T("", 19, other, true).M(21));
        plot = body.Add(new PerformancePlot(color, other, unitA, unitB));
    }
    internal HashSet<DateTimeOffset>? Interruptions { get; set; }
    public void Set(string description, SeriesPoint[] samples, int seconds)
    {
        sub.Text = description; sub.ToolTip = description;
        if (Interruptions?.Count > 0)
            for (int i=0;i<samples.Length;i++)
                if (Interruptions.Contains(samples[i].Time) && samples[i].Switch == null)
                    samples[i] = samples[i] with { Switch = "" };
        plot.Plot(samples, percent, seconds);
        var sample = samples.LastOrDefault();
        value.Text = percent ? ResourceText.Percent(sample?.A) : suffixA + " " + DesktopStats.Speed(sample?.A);
        aux.Text = suffixB == "" ? "" : suffixB + " " + DesktopStats.Speed(sample?.B);
    }
}
