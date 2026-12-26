namespace CodexMonitor;

// Draw at the destination scale so the window icon and the embedded shell icon share one design.
public static class BrandArt
{
    public static ImageSource Create(int pixels = 64)
    {
        bool small = pixels < 24;
        var drawing = new DrawingGroup();
        using (var g = drawing.Open())
        {
            var fill = new LinearGradientBrush
            {
                StartPoint = new(0.07, 0.01),
                EndPoint = new(0.82, 1),
                GradientStops = new() { new(C("#B5FFE3").Color, 0), new(C("#5DE5BE").Color, .44), new(C("#27AFB9").Color, 1) }
            };
            var black = C("#0B2B31");
            g.DrawRoundedRectangle(fill, null, new(0, 0, 64, 64), 16, 16);
            if (!small)
            {
                g.DrawRoundedRectangle(null, new Pen(C("#54FFFFFF"), 1.2), new(1, 1, 62, 62), 15, 15);
                g.DrawGeometry(C("#18FFFFFF"), null, Geometry.Parse("M0,36 L0,16 Q0,0 16,0 L56,0 Q63,4 64,10 L64,16 C47,30 18,21 0,36Z"));
            }
            Pen stroke = new(black, small ? 7.6 : 6.1) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            g.DrawGeometry(null, stroke, Geometry.Parse("M13,18 L25,30 L13,42"));
            stroke.Thickness = small ? 6.2 : 5;
            g.DrawGeometry(null, stroke, Geometry.Parse(small ? "M27,43 H36 L42,25 L48,43 H53" : "M26,43 H34 L40,22 L47,43 H53"));
        }
        drawing.Freeze();
        return new DrawingImage(drawing);
    }
}
