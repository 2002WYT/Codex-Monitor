namespace CodexMonitor;

// Use the same toggle contract for pointer, keyboard and automation. Dismissing
// at native mouse-down (Popup.StaysOpen=false) races with Button's Click on mouse-up.
internal static class MenuPopup
{
    static Popup? current;
    internal static bool ToggleOff(FrameworkElement anchor)
    {
        if (current is not { IsOpen: true } menu || menu.PlacementTarget != anchor) return false;
        menu.IsOpen = false;
        return true;
    }
    internal static bool Dismiss(Window owner)
    {
        if (current is not { IsOpen: true } popup || Window.GetWindow(popup.PlacementTarget) != owner) return false;
        popup.IsOpen = false;
        return true;
    }
    internal static void Track(Popup popup, FrameworkElement anchor, bool keepOnFocusLoss = false)
    {
        if (current != null) current.IsOpen = false;
        current = popup;
        popup.StaysOpen = true;
        var window = Window.GetWindow(anchor);
        void Hide(object? sender, EventArgs e) => popup.IsOpen = false;
        static bool Within(object original, UIElement target)
        {
            if (original is not DependencyObject origin) return false;
            return origin == target || origin is Visual visual && target.IsAncestorOf(visual);
        }
        void Outside(object sender, MouseButtonEventArgs e)
        {
            if (Within(e.OriginalSource, popup.Child) || e.ChangedButton == MouseButton.Left && Within(e.OriginalSource, anchor)) return;
            popup.IsOpen = false;
        }
        void Scroll(object sender, MouseWheelEventArgs e)
        {
            if (!Within(e.OriginalSource, popup.Child)) popup.IsOpen = false;
        }
        void KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape && e.Key != Key.Tab) return;
            popup.IsOpen = false;
            anchor.Focus();
            e.Handled = e.Key == Key.Escape;
        }
        anchor.Unloaded += Hide;
        popup.Child.PreviewKeyDown += KeyDown;
        if (window != null)
        {
            window.PreviewMouseDown += Outside;
            window.PreviewMouseWheel += Scroll;
            window.PreviewKeyDown += KeyDown;
            window.LocationChanged += Hide;
            window.SizeChanged += Hide;
            // Unattended acceptance windows are frequently deactivated by the desktop host.
            if (!keepOnFocusLoss && window is not Dashboard { Isolated: true } && window.Owner is not Dashboard { Isolated: true })
                window.Deactivated += Hide;
        }
        popup.Closed += (_, _) =>
        {
            if (current == popup) current = null;
            anchor.Unloaded -= Hide;
            popup.Child.PreviewKeyDown -= KeyDown;
            if (window == null) return;
            window.PreviewMouseDown -= Outside;
            window.PreviewMouseWheel -= Scroll;
            window.PreviewKeyDown -= KeyDown;
            window.LocationChanged -= Hide;
            window.SizeChanged -= Hide;
            window.Deactivated -= Hide;
        };
        HoverHint.Close();
    }
}
