using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace CodexMonitor;
public static class Probe
{
    public static string LocalRoot => CodexDiscovery.DefaultRoot();
    public static void Capture(FrameworkElement view, string path)
    {
        view.UpdateLayout();
        var img = new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth), (int)Math.Ceiling(view.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        if (view is Window || VisualTreeHelper.GetParent(view) == null) img.Render(view);
        else
        {
            var layer = new DrawingVisual();
            using (var canvas = layer.RenderOpen())
            {
                var bounds = new Rect(0, 0, view.ActualWidth, view.ActualHeight);
                if (view is StopAction) canvas.DrawRectangle(C(Design.Panel), null, bounds);
                canvas.DrawRectangle(new VisualBrush(view) { Stretch = Stretch.Fill }, null, bounds);
            }
            img.Render(layer);
        }
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(img));
        using var f = File.Create(path); png.Save(f);
    }
}
