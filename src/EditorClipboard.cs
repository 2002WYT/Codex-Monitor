using System.Windows.Interop;

namespace CodexMonitor;

// Intercept the same routed commands for keyboard shortcuts and the edit menu.
// The default WPF text editor can silently abandon Cut when OLE is busy.
internal sealed class EditorClipboard
{
    readonly Control editor;
    int revision;
    internal EditorClipboard(Control control)
    {
        editor = control;
        if (control is TextBox text)
        {
            text.TextChanged += (_, _) => revision++;
            text.SelectionChanged += (_, _) => revision++;
        }
        else if (control is PasswordBox secret)
        {
            secret.PasswordChanged += (_, _) => revision++;
            secret.PreviewKeyDown += (_, _) => revision++;
            secret.PreviewMouseDown += (_, _) => revision++;
        }
        control.Unloaded += (_, _) => revision++;
        CommandManager.AddPreviewCanExecuteHandler(control, CanExecute);
        CommandManager.AddPreviewExecutedHandler(control, Execute);
    }
    ClipboardWriter Clipboard => (Window.GetWindow(editor) as FrameWindow)?.Transfers ?? ClipboardWriter.SystemWriter;

    static bool Handles(ICommand c) => c == ApplicationCommands.Copy || c == ApplicationCommands.Cut || c == ApplicationCommands.Paste;
    bool Writable => editor is not TextBox { IsReadOnly: true };
    void CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        if (!Handles(e.Command)) return;
        e.Handled = true;
        e.CanExecute = editor.IsEnabled && (e.Command == ApplicationCommands.Paste
            ? Writable && Clipboard.HasText
            : editor is TextBox { SelectionLength: > 0 } && (e.Command == ApplicationCommands.Copy || Writable));
    }
    async void Execute(object sender, ExecutedRoutedEventArgs e)
    {
        if (!Handles(e.Command)) return;
        e.Handled = true;
        if (!editor.IsEnabled || !editor.IsVisible || PresentationSource.FromVisual(editor) is not HwndSource source) return;
        bool paste = e.Command == ApplicationCommands.Paste, cut = e.Command == ApplicationCommands.Cut;
        if ((paste || cut) && !Writable) return;
        var field = editor as TextBox;
        if (!paste && (field == null || field.SelectionLength == 0)) return;
        // A context menu can be opened on a field that has never had focus.
        if (paste && editor is PasswordBox && !editor.IsKeyboardFocusWithin && !editor.Focus()) return;
        HoverHint.Close();
        var version = ++revision;
        var handle = source.Handle;
        bool Valid() => version == revision && editor.IsVisible && editor.IsEnabled && !source.IsDisposed &&
            ReferenceEquals(source, PresentationSource.FromVisual(editor)) && (Writable || !cut && !paste);
        CopyResult result;
        try
        {
            if (paste)
            {
                var content = await Clipboard.Read(handle, Valid);
                result = content.Status;
                if (result == CopyResult.Copied && Valid())
                {
                    string value = content.Text;
                    if (field != null)
                    {
                        if (!field.AcceptsReturn) value = SingleLine(value);
                        if (field.MaxLength > 0)
                        {
                            int room = field.MaxLength - (field.Text.Length - field.SelectionLength);
                            if (room <= 0) return;
                            if (value.Length > room) value = value[..(char.IsHighSurrogate(value[room - 1]) ? room - 1 : room)];
                        }
                        if (value.Length != 0) Replace(field, value);
                    }
                    else if (editor is PasswordBox secret)
                    {
                        // Let PasswordBox handle caret, selection and maximum length.
                        value = SingleLine(value);
                        if (value.Length == 0 || !secret.IsKeyboardFocusWithin) return;
                        var input = new TextComposition(InputManager.Current, secret, value);
                        var args = new TextCompositionEventArgs(Keyboard.PrimaryDevice, input) { RoutedEvent = TextCompositionManager.TextInputEvent };
                        secret.RaiseEvent(args);
                        if (!args.Handled) result = CopyResult.Failed;
                    }
                }
            }
            else
            {
                result = await Clipboard.WriteSelection(handle, field!.SelectedText, Valid);
                if (cut && result == CopyResult.Copied && Valid()) Replace(field, "");
            }
        }
        catch (Exception) { result = CopyResult.Failed; }
        if (result is CopyResult.Copied or CopyResult.Superseded or CopyResult.Empty || !Valid()) return;
        HoverHint.Show(editor, result == CopyResult.Locked ? L("lockedClipboard") :
            paste ? L("pasteFailed") : cut ? L("cutFailed") : L("failedCopy"), result);
    }
    static string SingleLine(string value)
    {
        int split = value.AsSpan().IndexOfAny('\r', '\n');
        return split < 0 ? value : value[..split];
    }
    static void Replace(TextBox box, string value)
    {
        int start = box.SelectionStart;
        using (box.DeclareChangeBlock())
        {
            box.SelectedText = value;
            box.Select(start + value.Length, 0);
        }
    }
}
