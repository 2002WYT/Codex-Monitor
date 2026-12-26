using CodexMonitor;

partial class Test
{
    static void ActivityChecks()
    {
        var t = DateTimeOffset.UtcNow;
        var settings = new Options { HideAfter = 60 };
        var live = new CodexMonitor.Activity(t);
        var wsl = "WSL · Ubuntu";
        var ssh = "SSH · lab";
        Job JobAt(string key, int seconds, bool done) => new() { Route = new(key, key, ""), Start = t.AddSeconds(seconds), Updated = t.AddSeconds(seconds), Status = done ? Phase.Success : Phase.Running, Done = done };
        string[] Keys(int seconds, params Job[] jobs) => live.Panels(settings, jobs.Select(j => j.AsOf(t.AddSeconds(seconds))), j => j.Route.Host, t.AddSeconds(seconds), _ => false).Keys.ToArray();
        var old = JobAt(wsl, -86400 * 34, false);
        Check(Keys(0, old, JobAt(ssh, -2, true)).SequenceEqual(["Windows"]), "only Windows after startup despite history");
        Check(old.AsOf(t).Status == Phase.Unknown && old.AsOf(t).Exit == null && old.AsOf(t).Unconfirmed, "34-day-old open session has no invented exit status");
        Check(Keys(10, JobAt(wsl, 2, true), JobAt(ssh, 3, false)).Length == 3, "WSL and SSH appear only on activity");
        live.Dismiss(wsl, t.AddSeconds(7));
        Check(!Keys(13, JobAt(wsl, 4, true)).Contains(wsl) && Keys(15, JobAt(wsl, 12, true)).Contains(wsl), "dismiss current panel until next invocation");
        Check(Keys(73, JobAt(wsl, 12, true)).Length == 1, "idle panel timeout");
        settings.HideAfter = 0;
        Check(Keys(86400, JobAt(wsl, 12, true), JobAt(ssh, 84, true)).Length == 3 && live.NextChange == DateTimeOffset.MaxValue, "never hide preserves panels without a timer");
        Check(Keys(86400, JobAt(ssh, -86400, true)).Length == 1, "never hide does not import old activity");
        var resumed = JobAt(ssh, -15, false); resumed.Key = "test-resume";
        Check(Keys(1, resumed).Length == 2 && Keys(86400, resumed).Length == 2, "never hide keeps resumed panel after its running state expires");
        live.Dismiss(ssh, t.AddSeconds(90));
        Check(Keys(86400, JobAt(ssh, 84, true)).Length == 1, "never hide respects manual dismissal");
        settings.HideAfter = 60;
        settings.Pinned.Add(ssh);
        Check(Keys(1000, JobAt(ssh, 14, true)).Contains(ssh), "manual pin outlives idle timeout");
        settings.AutoSsh = false; settings.AutoWsl = false;
        Check(Keys(1000, JobAt(wsl, 995, false), JobAt(ssh, 995, true)).Length == 1, "independent WSL/SSH display switches");
        live.Open(wsl); live.Open(ssh);
        Check(Keys(1000).Length == 3, "manual opening works with no records and automation off");
        live.Dismiss(wsl, t.AddSeconds(1000)); live.Dismiss(ssh, t.AddSeconds(1000));
        Check(Keys(1000).Length == 1, "closing manual panes removes blank panels");
        var catalog = new Options { Favorites = ["SSH · host127"], RecentPanels = ["SSH · host200"] };
        var aliases = Enumerable.Range(0, 300).Select(n => "host" + n);
        var entries = PanelDirectory.Build("SSH", aliases, ["SSH · HOST127", "WSL · Other"], catalog, ["SSH · host0"]);
        Check(entries.Length == 300 && entries[0].Favorite && entries[1].Label == "SSH · host200", "300 servers: deduplicate, favorites and recents");
        Check(PanelDirectory.Build("SSH", aliases, [], catalog, [], "HoSt29").Length == 11, "filter server list case-insensitively");
        Job[] history = Enumerable.Range(0, 200).Select(i => JobAt("Windows", i, true)).ToArray();
        Check(CodexMonitor.Activity.Recent(history, 8, history[^1]).Length == 8, "compact feed respects visible limit");
        history[0].Done = false;
        Check(CodexMonitor.Activity.Recent(history, 1, history[4]).SequenceEqual(new[] { history[0], history[4], history[^1] }), "visible limit retains running and late output");
        Check(CodexMonitor.Activity.Recent(history, 0, null).Length == 200, "unrestricted view restores all recent records");
        var stopped = Make(Call("q", "run") + Out("q", new { session_id = 72, output = "sample" }) + Line(new { type = "task_complete", turn_id = "t" })).Single();
        Check(stopped.Done && stopped.Unconfirmed && stopped.Status == Phase.Unknown && stopped.Exit == null, "task completion retires missing poll without faking success");
        var confirmed = Make(Call("r", "run") + Out("r", new { exit_code = 7, output = "bad" }) + Line(new { type = "task_complete", turn_id = "t" })).Single();
        Check(confirmed.Exit == 7 && confirmed.Status == Phase.Failed, "explicit result preserved on turn completion");
    }
}
