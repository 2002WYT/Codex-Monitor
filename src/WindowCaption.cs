using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Shell;

namespace CodexMonitor;

public partial class FrameWindow
{
    const int SquareWindow = 1, NoBorder = -2;
    [StructLayout(LayoutKind.Sequential)] struct RectPixels { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct DisplayInfo { public int Size; public RectPixels Screen, Work; public int Flags; }
    [DllImport("user32.dll")] static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfoW(nint monitor, ref DisplayInfo info);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint window, out RectPixels rect);

    internal Button ZoomAction { get; private set; } = null!;
    internal Button CloseAction { get; private set; } = null!;
    internal Button MinimizeAction { get; private set; } = null!;
    bool useNativeCorners = NativeCorners;
    void SetupCaption(string? closeHint)
    {
        var controls = Bar.Add(H().M(8), Dock.Right);
        controls.VerticalAlignment = VerticalAlignment.Stretch;
        WindowChrome.SetIsHitTestVisibleInChrome(controls, true);
        Button Caption(string name, string glyph, string hint, Action action)
        {
            var b = controls.Add(B("", action, hint: hint));
            b.Template = (ControlTemplate)Application.Current.FindResource("CaptionAction");
            if (glyph.Length > 0) b.Content = Icon(glyph, 11);
            b.VerticalAlignment = VerticalAlignment.Stretch;
            b.Cursor = Cursors.Arrow;
            b.Foreground = C(Paper);
            b.Padding = new(0);
            b.Width = 46;
            b.Focusable = false;
            AutomationProperties.SetAutomationId(b, name);
            return b;
        }
        MinimizeAction = Caption("MinimizeWindow", "\uE921", L("minimize"), () => WindowState = WindowState.Minimized);
        ZoomAction = Caption("MaximizeWindow", "\uE922", L("maximizeWindow"), Maximize);
        CloseAction = Caption("CloseWindow", "", closeHint ?? L("close"), Close);
        CloseAction.Template = (ControlTemplate)Application.Current.FindResource("CloseAction");

        StateChanged += (_, _) => UpdateChrome();
        Loaded += (_, _) => UpdateChrome();
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(UpdateInsets, DispatcherPriority.Loaded);
        LocationChanged += (_, _) => { if (WindowState == WindowState.Maximized) UpdateInsets(); };
        SizeChanged += (_, _) => { if (WindowState == WindowState.Maximized) UpdateInsets(); };
    }

    // The invisible resize frame can extend beyond rcWork. Use the actual per-monitor
    // pixel offsets so fractional scale factors and taskbar positions remain aligned.
    void UpdateInsets()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var insets = new Thickness();
        if (WindowState == WindowState.Maximized && handle != 0)
        {
            var info = new DisplayInfo { Size = Marshal.SizeOf<DisplayInfo>() };
            if (GetMonitorInfoW(MonitorFromWindow(handle, 2), ref info) && GetWindowRect(handle, out var bounds))
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                var work = info.Work;
                double Gap(int value, double scale) => value > 0 && value < 64 * scale ? value / scale : 0;
                insets = new(Gap(work.Left - bounds.Left, dpi.DpiScaleX), Gap(work.Top - bounds.Top, dpi.DpiScaleY),
                    Gap(bounds.Right - work.Right, dpi.DpiScaleX), Gap(bounds.Bottom - work.Bottom, dpi.DpiScaleY));
            }
        }
        if (Root.Margin != insets) Root.Margin = insets;
    }

    internal void UpdateChrome()
    {
        var handle = new WindowInteropHelper(this).Handle;
        bool max = WindowState == WindowState.Maximized;
        if (ZoomAction != null && WindowState != WindowState.Minimized)
        {
            MinimizeAction.Visibility = this is DialogWindow || ResizeMode == ResizeMode.NoResize ? Visibility.Collapsed : Visibility.Visible;
            ZoomAction.Visibility = this is DialogWindow || ResizeMode is ResizeMode.NoResize or ResizeMode.CanMinimize ? Visibility.Collapsed : Visibility.Visible;
            string hint = max ? L("restoreWindow") : L("maximizeWindow");
            ((TextBlock)ZoomAction.Content).Text = max ? "\uE923" : "\uE922";
            ZoomAction.ToolTip = hint;
            AutomationProperties.SetName(ZoomAction, hint);
        }
        if (handle != IntPtr.Zero)
        {
            int dark = Light ? 0 : 1;
            DwmSetWindowAttribute(handle, DarkModeAttribute, ref dark, sizeof(int));
            if (useNativeCorners)
            {
                int preference = max ? SquareWindow : RoundWindow;
                if (DwmSetWindowAttribute(handle, CornerPreferenceAttribute, ref preference, sizeof(int)) != 0)
                    useNativeCorners = false;
                var border = C(BorderColor).Color;
                int color = max ? NoBorder : border.R | border.G << 8 | border.B << 16;
                DwmSetWindowAttribute(handle, BorderColorAttribute, ref color, sizeof(int));
            }
        }
        if (WindowState != WindowState.Minimized && WindowChrome.GetWindowChrome(this) is { } chrome)
        {
            bool resize = !max && ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip;
            chrome.ResizeBorderThickness = new(resize ? 6 : 0);
            chrome.CornerRadius = new(max ? 0 : 10);
            chrome.GlassFrameThickness = new(!max && useNativeCorners ? 1 : 0);
            UpdateInsets();
        }
        InvalidateVisual();
    }
}


// A modal owner is disabled until its dialog closes. Never send that dialog to
// the taskbar, including through the caption double click and the system menu.
public class DialogWindow : FrameWindow
{
    const int StyleIndex = -16, MinimizeBox = 0x20000, MaximizeBox = 0x10000;
    [DllImport("user32.dll")] static extern int GetWindowLongW(nint hwnd, int index);
    [DllImport("user32.dll")] static extern int SetWindowLongW(nint hwnd, int index, int value);

    public DialogWindow(string title, double width, double height) : base(title, width, height)
    {
        ShowInTaskbar = false;
        MinimizeAction.Visibility = ZoomAction.Visibility = Visibility.Collapsed;
        MinimizeAction.IsEnabled = ZoomAction.IsEnabled = false;
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            SetWindowLongW(hwnd, StyleIndex, GetWindowLongW(hwnd, StyleIndex) & ~(MinimizeBox | MaximizeBox));
            HwndSource.FromHwnd(hwnd)?.AddHook(GuardDialog);
        };
    }
    static nint GuardDialog(nint hwnd, int message, nint w, nint l, ref bool handled)
    {
        const int systemCommand = 0x112, captionDoubleClick = 0xA3, caption = 2;
        if (message == systemCommand && (w.ToInt64() & 0xfff0) is 0xf020 or 0xf030
            || message == captionDoubleClick && w == caption)
            handled = true;
        return 0;
    }
}
