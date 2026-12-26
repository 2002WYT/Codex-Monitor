namespace CodexMonitor;

public static partial class Design
{
    // Share editing commands between Ctrl+X/C/V and the localized menu.
    internal static TControl Editor<TControl>(TControl editor) where TControl : Control
    {
        _ = new EditorClipboard(editor);
        var menu = new ContextMenu
        {
            HasDropShadow = false,
            Template = (ControlTemplate)Application.Current.FindResource("EditMenu")
        };
        editor.ContextMenu = menu;
        menu.Opened += (_, _) =>
        {
            menu.Background = C(Raised); menu.Foreground = C(Paper);
            menu.FontFamily = Sans; menu.FontSize = 14;
            menu.BorderBrush = C(BorderColor); menu.Padding = new(4);
            menu.Items.Clear();
            void Item(string id, RoutedUICommand command, string keys)
            {
                var row = new DockPanel { MinWidth = 188 };
                row.Add(T(keys, 12, Muted).M(18), Dock.Right);
                row.Add(T(L(id), 14));
                var item = new MenuItem
                {
                    Header = row,
                    Command = command,
                    CommandTarget = editor,
                    Template = (ControlTemplate)Application.Current.FindResource("EditMenuItem")
                };
                System.Windows.Automation.AutomationProperties.SetName(item, L(id));
                menu.Items.Add(item);
            }
            if (editor is TextBox)
            {
                Item("undo", ApplicationCommands.Undo, "Ctrl+Z");
                Item("redo", ApplicationCommands.Redo, "Ctrl+Y");
                Item("cut", ApplicationCommands.Cut, "Ctrl+X");
                Item("copy", ApplicationCommands.Copy, "Ctrl+C");
            }
            Item("paste", ApplicationCommands.Paste, "Ctrl+V");
            Item("selectAll", ApplicationCommands.SelectAll, "Ctrl+A");
        };
        return editor;
    }
    internal static bool Prompt(Window owner, string message, string title = "Codex Monitor", bool confirm = true)
    {
        var popup = new DialogWindow(title, 514, 238)
        {
            Owner = owner,
            MinHeight = 200,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false
        };
        popup.Brand(title);
        var buttons = popup.Root.Add(H().M(20, 10, 20, 18), Dock.Bottom);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        if (confirm) buttons.Add(B(L("cancel"), popup.Close)).IsCancel = true;
        var ok = buttons.Add(B(L("ok"), () => popup.DialogResult = true, active: true).M(12));
        ok.MinWidth = 92;
        ok.IsDefault = !confirm;
        var text = T(message, 15).M(23, 4, 23, 6);
        text.TextWrapping = TextWrapping.Wrap; text.TextTrimming = TextTrimming.None;
        popup.Root.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = text });
        return popup.ShowDialog() == true;
    }
}
