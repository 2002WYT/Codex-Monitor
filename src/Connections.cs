namespace CodexMonitor;
public sealed partial class Dashboard
{
    internal void ShowConnections(Source? focus = null)
    {
        var view = new DialogWindow(L("connections"), 646, 468) { Owner=this, WindowStartupLocation=WindowStartupLocation.CenterOwner };
        view.Brand(L("connections"));
        var content = new StackPanel();
        view.Root.Add(new ScrollViewer { Content=content, VerticalScrollBarVisibility=ScrollBarVisibility.Auto }.M(20,10,20,16));
        void Paint()
        {
            content.Children.Clear();
            bool Matches(Source? s) => s != null && (focus == null || focus.Host.Equals(s.Host,StringComparison.OrdinalIgnoreCase) &&
                (focus.Port == 0 || s.Port == 0 || focus.Port == s.Port));
            void Line(string name, string usage, string label, Action action)
            {
                var row = content.Add(new DockPanel().M(0,8,0,8));
                row.Add(B(label,action).M(12,0),Dock.Right);
                var main = row.Add(new StackPanel());
                main.Add(T(name,15,Paper,true)).ToolTip=name;
                main.Add(T(usage,13,Muted).M(0,3)).TextWrapping = TextWrapping.Wrap;
                content.Add(Box(null,BorderColor,0)).Height=1;
            }
            var live = machines;
            if (live != null)
                foreach (var watch in live.Connections.Where(w => Matches(w.Source)))
                    Line(watch.Name, "Slurm  ·  " + L("disconnectAfter") + "  ·  " + live.DisconnectSchedule, L("stopSample"),
                        async () => { await live.StopSampling(watch); if (view.IsVisible) Paint(); });
            foreach (var t in Application.Current.Windows.OfType<Terminal>().Where(t => t.Owner == this && Matches(t.LiveSource)))
            {
                string name=t.LiveSource!.ServerName;
                Line(name,L("followLogs"),L("stopLog"),() => { t.DisconnectServer(name); Paint(); });
            }
            foreach (var source in Opt.Sources.Where(s => s.Type == "SSH" && s.Enabled && Matches(s)))
                Line(source.ServerName, L("independentSource") + " · " + (Engine.Health.GetValueOrDefault(source.Id)?.Message ?? L("connecting")),
                    L("settings"),() => { view.Close(); var prefs = new Preferences(this); prefs.ShowSource(source.Id); prefs.ShowDialog(); });
            if (content.Children.Count == 0) content.Add(T(L("disconnected"),15,Muted));
        }
        Paint(); view.ShowDialog();
    }
}
