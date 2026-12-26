using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Shell;

namespace CodexMonitor;
public static partial class Verification
{
    [StructLayout(LayoutKind.Sequential)] struct WindowRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out WindowRect rect);
    [DllImport("user32.dll")] static extern nint SendMessageW(nint hwnd, uint message, nint w, nint l);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
    [DllImport("gdi32.dll")] static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("user32.dll")] static extern int GetWindowRgn(nint hwnd, nint region);
    [DllImport("gdi32.dll")] static extern bool PtInRegion(nint region, int x, int y);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint region);
    static void CheckRegion(IntPtr hwnd)
    {
        var region = CreateRectRgn(0, 0, 1, 1);
        try
        {
            if (region == 0 || GetWindowRgn(hwnd, region) != 3 || PtInRegion(region, 0, 0) || !PtInRegion(region, 40, 40))
                throw new Exception("fallback region was not rounded");
        }
        finally { if (region != 0) DeleteObject(region); }
    }
    [DllImport("user32.dll")] static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int Size; public WindowRect Display, Work; public int Flags; }
    [DllImport("user32.dll")] static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] static extern int ReadBounds(nint hwnd, int attribute, out WindowRect rect, int size);
    static async Task CheckFrames(Dashboard win, string folder)
    {
        const uint hitTest = 0x84;
        var report = Path.Combine(folder, "frames.txt");
        File.WriteAllText(report, "Window corners and non-client hit tests\n");
        async Task Check(FrameWindow frame, string name)
        {
            await Task.Delay(250);
            var hwnd = new WindowInteropHelper(frame).Handle;
            if (!GetWindowRect(hwnd, out var bounds)) throw new Exception("missing frame " + name);
            var chrome = WindowChrome.GetWindowChrome(frame);
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfoW(MonitorFromWindow(hwnd, 2), ref info)) throw new Exception("missing monitor info");
            ReadBounds(hwnd, 9, out var visible, 16);
            var start = frame.Root.PointToScreen(new Point(0, 0));
            var end = frame.Root.PointToScreen(new Point(frame.Root.ActualWidth, frame.Root.ActualHeight));
            string Describe(WindowRect r) => $"{r.Left},{r.Top}-{r.Right},{r.Bottom}";
            DwmGetWindowAttribute(hwnd, 34, out int border, 4);
            File.AppendAllText(report, $"work={Describe(info.Work)} frame={Describe(bounds)} visible={Describe(visible)} root={start}-{end} border={border:x}\n");
            var attribute = DwmGetWindowAttribute(hwnd, 33, out int preference, 4);
            var radius = chrome.CornerRadius.TopLeft;
            nint Hit(int x, int y) => SendMessageW(hwnd, hitTest, 0, (nint)((y << 16) | (x & 65535)));
            var midX = (bounds.Right + bounds.Left) / 2;
            var midY = (bounds.Bottom + bounds.Top) / 2;
            nint[] edges = [Hit(bounds.Left + 2, midY), Hit(bounds.Right - 3, midY),
                Hit(midX, bounds.Top + 2), Hit(midX, bounds.Bottom - 3)];
            File.AppendAllText(report, $"{name} {frame.WindowState} hwnd={hwnd} radius={radius} DWM={attribute}/{preference} edges={string.Join(',', edges)}\n");
            if (frame is DialogWindow)
            {
                var state = win.WindowState;
                if (frame.MinimizeAction.IsVisible || frame.ZoomAction.IsVisible || frame.ShowInTaskbar)
                    throw new Exception("modal controls " + name);
                SendMessageW(hwnd, 0x112, 0xf020, 0);
                SendMessageW(hwnd, 0x112, 0xf030, 0);
                SendMessageW(hwnd, 0xa3, 2, 0);
                if (frame.WindowState != WindowState.Normal || win.WindowState != state)
                    throw new Exception("modal ownership " + name);
            }
            else
            {
                bool max = frame.WindowState == WindowState.Maximized;
                if (((TextBlock)frame.ZoomAction.Content).Text != (max ? "\uE923" : "\uE922") ||
                    frame.ZoomAction.ToolTip as string != L(max ? "restoreWindow" : "maximizeWindow"))
                    throw new Exception("caption glyph " + name);
                var closeGlyph = Find<TextBlock>(frame.CloseAction) ?? throw new Exception("missing close icon");
                var expected = frame.CloseAction.IsMouseOver ? Colors.White : C(Paper).Color;
                if (closeGlyph.Foreground is not SolidColorBrush color || color.Color != expected)
                    throw new Exception("wrong close icon color " + name);
                var titleEdge = frame.CloseAction.PointToScreen(new Point(frame.CloseAction.ActualWidth, 0));
                if (Math.Abs(titleEdge.X - end.X) > 1 || Math.Abs(titleEdge.Y - start.Y) > 1) throw new Exception("caption edge " + name);
                Probe.Capture((FrameworkElement)frame.ZoomAction.Parent, Path.Combine(folder, "caption-" + name + ".png"));
            }
            if (frame.WindowState == WindowState.Normal)
            {
                if (radius < 7) throw new Exception("square frame " + name);
                if (chrome.GlassFrameThickness.Left > 0 && (attribute != 0 || preference != 2)) throw new Exception("native rounding " + name);
                if (frame.ResizeMode == ResizeMode.CanResize && !edges.SequenceEqual(new nint[] { 10, 11, 12, 15 }))
                    throw new Exception("resize border " + name);
            }
            else
            {
                if (edges.Any(n => n is 10 or 11 or 12 or 15)) throw new Exception("maximized resize border " + name);
                if (radius != 0 || chrome.GlassFrameThickness.Bottom != 0 || attribute == 0 && preference == 2)
                    throw new Exception("maximized frame still rounded");
                var rgn = CreateRectRgn(0, 0, 1, 1);
                try
                {
                    if (rgn != 0 && GetWindowRgn(hwnd, rgn) != 0)
                    {
                        foreach (var x in new[] { info.Work.Left, info.Work.Right - 1 })
                            foreach (var y in new[] { info.Work.Top, info.Work.Bottom - 1 })
                                if (!PtInRegion(rgn, x - bounds.Left, y - bounds.Top)) throw new Exception("gap at maximized corner " + name);
                    }
                }
                finally { if (rgn != 0) DeleteObject(rgn); }
                if (Math.Abs(start.X - info.Work.Left) > 1 || Math.Abs(start.Y - info.Work.Top) > 1 ||
                    Math.Abs(end.X - info.Work.Right) > 1 || Math.Abs(end.Y - info.Work.Bottom) > 1)
                    throw new Exception("maximized content outside work area");
            }
            await Task.Delay(340);
        }
        win.Width = 1120; win.Height = 788;
        win.SetDemo(true);
        await Check(win, "main");
        await Press(win.ZoomAction); await Check(win, "maximized");
        if (WindowChrome.GetWindowChrome(win).CornerRadius.TopLeft != 0) throw new Exception("maximized retains rounded frame");
        await Press(win.ZoomAction); await Check(win, "restored");
        await Press(win.MinimizeAction);
        if (win.WindowState != WindowState.Minimized) throw new Exception("main minimize");
        win.WindowState = WindowState.Normal; await Check(win, "after-minimize");
        var pref = new Preferences(win, PreferencePage.Look); pref.Show();
        await Check(pref, "preferences"); pref.Close();
        var finder = new CodexFinder(win, ""); finder.Show();
        await Check(finder, "finder"); finder.Close();
        var pane = win.Panes["Windows"];
        var detail = new Detail(win, pane.Rows.Last().Job, "Windows"); detail.Show();
        await Check(detail, "details");
        await Press(detail.MinimizeAction);
        if (detail.WindowState != WindowState.Minimized || win.WindowState != WindowState.Normal) throw new Exception("detail minimize");
        detail.WindowState = WindowState.Normal;
        detail.Close();
        var terminal = new Terminal(win, null, ""); terminal.Show();
        await Check(terminal, "terminal");
        await Press(terminal.MinimizeAction);
        if (terminal.WindowState != WindowState.Minimized || win.WindowState != WindowState.Normal) throw new Exception("terminal minimize");
        terminal.WindowState = WindowState.Normal;
        terminal.Close();
        var editor = new ServerEditor(win, null, [], false); editor.Show();
        await Check(editor, "server");
        Probe.Capture(editor, Path.Combine(folder, "add-server-161.png"));
        editor.Close();
        var modal = new ServerEditor(win, null, [], false);
        Exception? modalFailure = null;
        modal.ContentRendered += async (_, _) =>
        {
            try
            {
                await Check(modal, "add-modal");
                var fields = Controls<TextBox>(modal).ToArray();
                var secret = Controls<PasswordBox>(modal).Single();
                var identity = fields.Single(t => System.Windows.Automation.AutomationProperties.GetName(t) == L("identityFile"));
                var host = fields.Single(t => System.Windows.Automation.AutomationProperties.GetName(t) == L("sshHost"));
                secret.Password = "dummy";
                if (!identity.IsEnabled || !secret.IsEnabled) throw new Exception("credentials must stay independent");
                identity.Text = report;
                host.Text = "example.invalid";
                if (modal.Read() is not { UsePasswordWithKey: true }) throw new Exception("combined credentials not retained");
                if (!secret.IsEnabled || !identity.IsEnabled) throw new Exception("second credential blocked");
                identity.Clear();
                if (modal.Read() is not { UsePasswordWithKey: false, IdentityFile: "" }) throw new Exception("password only");
                secret.Clear(); host.Text = "example.invalid";
                identity.Text = Path.Combine(folder, "missing-test-key");
                await Press(ButtonNamed(modal, L("save")));
                if (!secret.IsEnabled || !VisualText(modal).Contains(L("missingIdentity"))) throw new Exception("identity validation");
                await Press(ButtonNamed(modal, L("clearIdentity")));
                if (!secret.IsEnabled || modal.Read() is not { IdentityFile: "", UsePasswordWithKey: false }) throw new Exception("default login");
                identity.Text = report;
                var save = ButtonNamed(modal, L("save"));
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (modal.IsVisible) throw new Exception("modal failed to close");
            }
            catch (Exception ex) { modalFailure = ex; if (modal.IsVisible) modal.Close(); }
        };
        if (modal.ShowDialog() != true || modal.Result?.IdentityFile != report || win.WindowState != WindowState.Normal)
            throw modalFailure ?? new Exception("server editor identity did not persist");
        var edited = new ServerEditor(win, modal.Result.Connection(), [], true);
        edited.Show(); await Task.Delay(140);
        if (!Controls<TextBox>(edited).Any(t => t.Text == report) || !Controls<PasswordBox>(edited).Single().IsEnabled)
            throw new Exception("restored identity missing");
        edited.Close();
        var dialog = new DialogWindow(L("sshCredentials"), 530, 310) { Owner = win, ResizeMode = ResizeMode.NoResize };
        dialog.Show();
        await Check(dialog, "credentials");
        dialog.Close();
        win.Detach(pane);
        var detached = win.Detached[pane.Key];
        await Check(detached, "detached");
        await Press(ButtonNamed(detached, L("compact")));
        await Check(detached, "compact");
        await Press(ButtonNamed(detached, L("dockWindow")));
        if (win.Detached.ContainsKey(pane.Key)) throw new Exception("close failed to dock panel");
        ApplyTheme("light", "indigo"); await Check(win, "light");
        win.Maximize(); await Check(win, "light-max");
        await Press(win.MinimizeAction);
        if (win.WindowState != WindowState.Minimized) throw new Exception("maximize to minimize");
        win.WindowState = WindowState.Maximized; await Check(win, "re-max");
        win.Maximize(); await Check(win, "after-light");
        var chrome = WindowChrome.GetWindowChrome(win);
        chrome.GlassFrameThickness = new(0);
        win.Width -= 20;
        await Check(win, "compatibility");
        CheckRegion(new WindowInteropHelper(win).Handle);
        File.AppendAllText(report, "PASS main, maximize, restore, dialogs, compact mode, theme and fallback region\n");
    }
}
