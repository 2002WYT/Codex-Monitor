using System.Diagnostics;

namespace CodexMonitor;
public sealed partial class ResourcesView
{
    internal Trail? InspectedTrail => selected != null && jobId != "" ? journal.Get(selected.Scope,jobId) : null;
}

public static partial class Verification
{
    // Explicit opt-in. Inspect an existing allocation with the same controls as the desktop UI.
    // This path never submits a job and never modifies saved preferences or the user's journal.
    static async Task RemoteJob(Dashboard win, string folder, string name, string id, bool useReceipt)
    {
        if (!win.Isolated || !Regex.IsMatch(id, @"^[0-9]{1,18}(?:_[0-9]{1,12})?\z")) throw new ArgumentException();
        var saved = Options.Load();
        var site = saved.Servers.SingleOrDefault(s => s.Name == name);
        if (site == null)
        {
            if (!SshLogin.Aliases().Contains(name)) throw new ArgumentException();
            var entry = saved.Sources.FirstOrDefault(s => s.Type == "SSH" && s.ServerName == name);
            site = entry == null ? new(name,name) : new(name,entry.Host,entry.User,entry.Port,entry.IdentityFile,entry.UsePasswordWithKey);
        }
        var timer = Stopwatch.StartNew();
        var report = Path.Combine(folder,"live-job.txt");
        void Log(string s) => File.AppendAllText(report,$"{DateTimeOffset.Now:O}  {s}\n");
        async Task Until(Func<bool> done, int seconds, string label)
        {
            double deadline = timer.Elapsed.TotalSeconds + seconds;
            while (!done())
            {
                if (timer.Elapsed.TotalSeconds > deadline) throw new Exception("timeout: "+label);
                await Task.Delay(120);
            }
        }
        win.Opt.Servers.Add(site);
        win.OpenResources();
        await Task.Delay(250);
        var farm = Find<ResourcesView>(win)!;
        await Press(ButtonNamed(farm,name));
        var server = farm.CurrentWatch!;
        try
        {
            await Until(() => server.Last != null || server.Disconnected,45,"connect");
            if (server.Disconnected || server.WorkerId == null || server.Last?.Scheduler != "已更新")
                throw new Exception("queue unavailable");
            using var worker = Process.GetProcessById(server.WorkerId.Value);
            var initial = server.Last;
            Log($"SSH={worker.ProcessName} queue=ok controllerOnly={initial.ControllerOnly} history={initial.Accounting} rejected={initial.RejectedRows}");
            if (useReceipt)
            {
                string cmd=File.ReadAllText("command.txt").Trim(), stdout=File.ReadAllText("receipt.txt").Trim();
                if (Submission.Receipt(cmd,stdout)!=id) throw new Exception("receipt mismatch");
                var job = new Job { Command=cmd, Origin=site.Connection().Label, Route=Routing.Detect(site.Connection().Label,cmd),
                    Done=true, Status=Phase.Success, Exit=0, Start=DateTimeOffset.Now, Updated=DateTimeOffset.Now };
                job.Parts.Add(new Entry("review","output",new Item {Body=stdout,Kind=Kind.Result,Stream="stdout"},null));
                var detail = new Detail(win,job,job.Origin);
                detail.Show();
                await Until(() => VisualText(detail).Contains(L("job",id)),10,"receipt link");
                await Press(ButtonNamed(detail,L("job",id)));
                Log("Clicked actual submission receipt in command details");
            }
            else farm.LocateReceipt(site.Connection(),id);
            await Until(() => farm.InspectedTrail?.Id == id,70,"select job");
            if (farm.CurrentWatch != server || farm.SessionCount != 1) throw new Exception("incorrect server");
            var trail = farm.InspectedTrail!;
            Log("Opened exact job "+id+" state="+trail.Events[^1].State);
            await Press(ButtonNamed(farm,L("watchJob")));
            if (!trail.Watch) throw new Exception("watch disabled");
            Log("Watch on");
            if (useReceipt)
            {
                string previous="";
                await Until(() =>
                {
                    var latest = trail.Events[^1];
                    var current = server.Last?.Queue.FirstOrDefault(j=>j.Id==id);
                    string status = $"{latest.State} alert={latest.Alert} visible={current!=null} steps={current?.Steps.Count} rejected={server.Last?.RejectedRows}";
                    if (status != previous)
                    {
                        Log(status); previous=status;
                        if (current!=null) Probe.Capture(win,Path.Combine(folder,latest.State+".png"));
                    }
                    return SlurmJournal.Finished(latest.State);
                },600,"terminal state");
                await Task.Delay(1200);
                Log("Timeline: "+string.Join(" -> ", trail.Events.Select(e=>e.State))+" alerts="+trail.Events.Count(e=>e.Alert));
                if (trail.Events[^1].State != "COMPLETED" || !trail.Events[^1].Alert ||
                    !trail.Events.Any(e=>e.State=="RUNNING")) throw new Exception("transition evidence missing");
            }
            else if (trail.Events.Any(e=>e.Alert)) throw new Exception("history alert");
            await Press(ButtonNamed(farm,L("unwatchJob")));
            if (trail.Watch) throw new Exception("watch still enabled");
            await Press(ButtonNamed(farm,L("disconnect")));
            await Until(()=>worker.HasExited && server.IsStopped && farm.SessionCount==0,15,"disconnect");
            Log("PASS exact job, watch toggle, timeline and SSH disconnect");
        }
        finally { await farm.DisconnectEverything(); }
    }
}
