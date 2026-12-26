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
            var attribute = DwmGetWindowAttribute(hwnd, 33, out int preference, 4);
            var radius = chrome.CornerRadius.TopLeft;
            nint Hit(int x, int y) => SendMessageW(hwnd, hitTest, 0, (nint)((y << 16) | (x & 65535)));
            var midX = (bounds.Right + bounds.Left) / 2;
            var midY = (bounds.Bottom + bounds.Top) / 2;
            nint[] edges = [Hit(bounds.Left + 2, midY), Hit(bounds.Right - 3, midY),
                Hit(midX, bounds.Top + 2), Hit(midX, bounds.Bottom - 3)];
            File.AppendAllText(report, $"{name} {frame.WindowState} hwnd={hwnd} radius={radius} DWM={attribute}/{preference} edges={string.Join(',', edges)}\n");
            if (frame.WindowState == WindowState.Normal)
            {
                if (radius < 7) throw new Exception("square frame " + name);
                if (chrome.GlassFrameThickness.Left > 0 && (attribute != 0 || preference != 2)) throw new Exception("native rounding " + name);
                if (frame.ResizeMode == ResizeMode.CanResize && !edges.SequenceEqual(new nint[] { 10, 11, 12, 15 }))
                    throw new Exception("resize border " + name);
            }
            else if (edges.Any(n => n is 10 or 11 or 12 or 15)) throw new Exception("maximized resize border " + name);
            await Task.Delay(340);
        }
        win.Width = 1120; win.Height = 788;
        win.SetDemo(true);
        await Check(win, "main");
        win.Maximize(); await Check(win, "maximized");
        win.Maximize(); await Check(win, "restored");
        var pref = new Preferences(win, PreferencePage.Look); pref.Show();
        await Check(pref, "preferences"); pref.Close();
        var pane = win.Panes["Windows"];
        var detail = new Detail(win, pane.Rows.Last().Job, "Windows"); detail.Show();
        await Check(detail, "details"); detail.Close();
        var terminal = new Terminal(win, null, ""); terminal.Show();
        await Check(terminal, "terminal"); terminal.Close();
        var editor = new ServerEditor(win, null, [], false); editor.Show();
        await Check(editor, "server"); editor.Close();
        win.Detach(pane);
        var detached = win.Detached[pane.Key];
        await Check(detached, "detached");
        await Press(ButtonNamed(detached, L("compact")));
        await Check(detached, "compact");
        await Press(ButtonNamed(detached, L("dockWindow")));
        if (win.Detached.ContainsKey(pane.Key)) throw new Exception("close failed to dock panel");
        ApplyTheme("light", "indigo"); await Check(win, "light");
        var chrome = WindowChrome.GetWindowChrome(win);
        chrome.GlassFrameThickness = new(0);
        win.Width -= 20;
        await Check(win, "compatibility");
        CheckRegion(new WindowInteropHelper(win).Handle);
        File.AppendAllText(report, "PASS main, maximize, restore, dialogs, compact mode, theme and fallback region\n");
    }
}
