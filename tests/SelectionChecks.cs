using CodexMonitor;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Media;

partial class Test
{
    static void SelectionChecks()
    {
        var sample = Make(Call("credential","curl -u demo:EXAMPLE_ONLY https://example.test")).Single();
        Check(!sample.Command.Contains("EXAMPLE_ONLY") && !Privacy.Clean("mysql -pEXAMPLE_ONLY").Contains("EXAMPLE_ONLY") &&
            Privacy.Clean("ssh -p 2222 demo") == "ssh -p 2222 demo" && Privacy.Clean("mysql -P3306") == "mysql -P3306",
            "B01 option masking preserves program-specific port flags");
        Check(!Privacy.Clean("curl -u user:\"a;b cc\" url").Contains("b cc") &&
            !Privacy.Clean("curl --user 'guest:ssh'").Contains("guest:ssh"),"B01 quoted and compound credentials");
        var wrap = Line(new {type="custom_tool_call", name="exec", call_id="outer", input="text(await tools.exec_command({cmd:'Get-Date'}))"}) +
            Line(new {type="custom_tool_call_output",call_id="outer",output="ok"});
        var real = Line(new { type="item_completed",thread_id="s",turn_id="t",item=new {type="CommandExecution",id="actual",
            command=new[]{"pwsh","-Command","Get-Process"},status="completed",exit_code=0,aggregated_output="ok"}});
        var jobs = Make(wrap + real);
        Check(jobs.Length == 2 && jobs.Single(j=>j.Command=="Get-Date") is {Fallback:true,Unconfirmed:true,Done:true,Status:Phase.Unknown} &&
            Make(wrap + real.Replace("Get-Process","Get-Date")).Length == 1,"B03 mixed native + unmatched fallback, no extra running process");

        const string q="42|a|b|RUNNING|00:30|10:00|1|8|cpu|None|n01|t1|t2|t3|9:30|1G";
        foreach(var status in new[]{"OUT_OF_MEMORY","NODE_FAIL","CANCELLED by 1000","TIMEOUT","FAILED"})
        {
            var step="42.0|step|"+status+"|00:28|10:00|1|8|cpu|n01|na|t1|t2|t3|1:0|00:01|1G";
            Check(ResourceText.Jobs(q,step,"42.0|4|00:05|2M|3M").Single().Steps.Single().State==status.Split(' ')[0],
                "B05 final accounting step " + status);
        }
        var parsed=ResourceText.ParseJobs(q+"\nbroken|bad","","",false,out int bad);
        Check(parsed.Length==1 && parsed[0] is {Name:"a|b",NodeList:"n01",Running:true} && bad==1,
            "B11 malformed row isolated and embedded delimiter preserved");
        Check(ComputeSnapshot.Assigned("n[9-12]","n10") && ComputeSnapshot.Assigned("rack[01-03]n[01-04],other","rack02n01")
            && !ComputeSnapshot.Assigned("n[1-3]","n01") && !ComputeSnapshot.Assigned("n[01-03]","n1"),
            "B12 padded, unpadded, mixed and variable-width host ranges");
        string Explain(string s)=>CommandGuide.Explain(s)?.Display ?? "";
        Check(!Explain("srun ./solver -n 4096").Contains("4096") && Explain("srun -n 8 ./solver -n 4096").Contains("8 个任务")
            && !Explain("srun mpirun -np 4 ./solver -n 4096").Contains("4096"), "B09 launcher vs solver flags");
        Check(!Explain("./rm --size 16").Contains("删除") && !Explain(@".\rm.exe x").Contains("删除")
            && Explain("/bin/rm x").Contains("删除") && Explain("rm x").Contains("删除"),"B10 project binary vs system command");
        var dir = Path.Combine("evidence", "review-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,"options.json");
        var config=new Options {Language="zh-CN",NetworkKey="adapter", Servers=[new("local-demo","fixture")], Windows=new(){["demo"]=new(0,0,920,600)}};
        config.Save(file);config.Language="es";config.Save(file);
        File.WriteAllText(file,"broken");
        bool blocked=false;
        try { Options.LoadFile(file).Save(file); } catch(IOException) { blocked=true; }
        Check(blocked && File.ReadAllText(file)=="broken","R01 corrupt settings cannot be overwritten");
        var restored=Options.RestoreBackup(file);
        Check(restored.Language=="zh-CN" && restored.Servers.Count==1 && restored.Windows["demo"].W==920 && restored.NetworkKey=="adapter",
            "R01/U07 recover language, SSH profiles, layout and network");
        using(var locked=new FileStream(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            Check(Options.LoadFile(file).ReadFailed,"R01 sharing violation not treated as first run");
        foreach (var kind in new[]{"installed","portable"})
        {
            var original=Path.Combine(dir,kind+".original");
            var destination=Path.Combine(dir,kind+".app");
            File.WriteAllText(original,"old-"+kind); File.WriteAllText(destination,"new-"+kind);
            Updates.RestoreProgram(original,destination);
            Check(File.ReadAllText(destination)=="old-"+kind, "R05 verified recovery of "+kind+" executable in isolation");
        }
        var fake=new Fake();using var db=new IndexDb(":memory:");
        var state=new Correlator();var collector=new Collector(src,fake,db,state,30);
        fake.Replace(Call("one","Get-Process"));
        collector.Scan(default).GetAwaiter().GetResult();
        fake.Data=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(fake.Data).Replace("Get-Process","Get-Service"));
        collector.Scan(default).GetAwaiter().GetResult();
        collector.Scan(default).GetAwaiter().GetResult();
        Check(state.Snapshot() is [{ Command: "Get-Service" }],"B06 equal length/time replacement exactly once");
        var replay = new Correlator(); db.Replay(e => replay.Apply(src,e));
        Check(replay.Snapshot().Single().Command=="Get-Service","B06 updated command survives restart with reused ID");
        var old=now.AddDays(-98);
        for (int i=0;i<10000;i++)
            state.Apply(src,new Entry(src.Id,i.ToString(),new Item{Id=i.ToString(),At=old,Session="s",Cmd="sample",Kind=Kind.Start},null));
        state.Trim(30);
        db.Save(src.Id,"gone",new CodexMonitor.Cursor { Modified=old.UtcDateTime },[]);
        db.Save(src.Id,"active",new CodexMonitor.Cursor { Modified=old.UtcDateTime },[]);
        db.PruneFiles(src.Id,["active"],30);
        Check(state.SeenCount==2 && db.Get(src.Id,"gone")==null && db.Get(src.Id,"active")!=null,"R03 bounded replay keys and vanished files");
        var rules=new Options {Lexicon=[new("A","./solver","first","-n = grid"),new("B","solver","second",""),new("","rm","safe","")]};
        Job project=new(){Command="./solver -n 8",Dir="/demo/A"};
        Check(project.Explain(rules)?.Display.Contains("grid")==true && new Job{Command="./solver",Dir="/demo/B"}.Explain(rules)?.Display.Contains("second")==true &&
            new Job{Command="rm x"}.Explain(rules)?.Caution==true,"F08 local rule scope and non-overridable caution");
        rules.UseLexicon=false;
        Check(project.Explain(rules)==project.Guide,"F08 dictionary off restores built in descriptions");
        Check(Submission.Receipt("sbatch run.sh","Submitted batch job 145")=="145" &&
            Submission.Receipt("sbatch --parsable a.sh","145_7;cluster")=="145_7" &&
            Submission.Receipt("echo sbatch","Submitted batch job 145")==null && Submission.Receipt("sbatch a.sh","145")==null &&
            Submission.Matches("145","145_8") && !Submission.Matches("145","1456"), "F02 Slurm-only submission and array matching");
        var options = new Options();
        var trailFile=Path.Combine(dir,"trails.json");var journal=new SlurmJournal(trailFile);
        var machine=MachineWatch.Example(39);var job=parsed[0];
        MachineSample Snapshot(BatchJob item)=>machine with {Queue=[item]};
        var pending=job with { State="PENDING" };
        var final=job with { State="COMPLETED",Current=false };
        journal.Observe("a",Snapshot(pending),options);
        journal.Follow("a",job.Id,true);
        Check(journal.Observe("b",Snapshot(job),options).Count==0 && journal.Observe("a",Snapshot(job),options).Count==1 &&
            journal.Observe("a",Snapshot(job),options).Count==0,"F01 status change once per server, no initial alert");
        Check(journal.Observe("a",Snapshot(final) with {Accounting="failed"},options).Count==0 &&
            journal.Observe("a",Snapshot(final),options).Count==1 && journal.Observe("a",Snapshot(final),options).Count==0,
            "F01 no stale or duplicate notifications");
        journal.Observe("a",Snapshot(pending),options);journal.Gap("a");
        Check(journal.Observe("a",Snapshot(job),options).Count==0 && journal.Get("a","42")?.Events.Count==5,
            "F03 requeue, disconnect, no guessed intermediate events");
        var reloaded=new SlurmJournal(trailFile);
        Check(reloaded.Get("a","42")?.Events.Count==5 && reloaded.Get("b","42")?.Watch==false,"F03 private local timeline reload");
        reloaded.Clear("a","42");
        Check(reloaded.Get("a","42")==null && reloaded.Get("b","42")!=null,"F03 per-job clear");
        reloaded=new SlurmJournal(trailFile);
        reloaded.Observe("a",Snapshot(job),options);
        Check(reloaded.Get("a","42")==null,"F03 clearing cannot be undone by replay of the same sample");
        options.QuietFrom=22;options.QuietTo=7;
        Check(SlurmJournal.Quiet(options,0) && !SlurmJournal.Quiet(options,8) && !options.SystemAlerts, "F01 overnight quiet hours and default opt out");
        MachineSample Adapter(string name)=>machine with {Desktop=new DesktopStats("",[],null,null,null,null,null,null,[],
            [new NetworkRate(name,100,200,1000,true)],TimeSpan.Zero)};
        var net = new[]{Adapter("A"),Adapter("A"),Adapter("B")};
        Check(PerformancePage.NetworkPoints(net,null)[2].Switch=="B" && PerformancePage.NetworkPoints(net,"A")[2].A==null,
            "U07 explicit discontinuity and missing adapter");
        ReviewWindows(dir);
    }

    sealed class SlowRead : ITransport
    {
        internal byte[] Data=[];
        internal int Reads;
        public Task<List<LogFile>> List(CancellationToken token)=>Task.FromResult(new List<LogFile>());
        public async Task<byte[]> Read(string path,long pos,int size,CancellationToken token)
        { Reads++; await Task.Delay(90,token);return Data; }
    }
    static void ReviewWindows(string dir)
    {
        var app = new Application();
        Design.Theme();
        const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
        T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,flags)!.GetValue(o)!;
        void Wait(Task t)
        {
            if(!t.IsCompleted)
            {
                var frame=new DispatcherFrame();
                var d=Dispatcher.CurrentDispatcher;
                _=t.ContinueWith(_=>d.BeginInvoke(new Action(()=>frame.Continue=false)));
                Dispatcher.PushFrame(frame);
            }
            t.GetAwaiter().GetResult();
        }
        var win=new Dashboard("isolated-review");
        win.SetDemo(true);win.Switch(true);
        new System.Windows.Interop.WindowInteropHelper(win).EnsureHandle();
        var pane=win.Panes["全部环境"];pane.Failed=true;win.Refresh();
        string file=Path.Combine(dir,"rows.json");
        Wait(win.ExportTo(file,true,win.HistoryRows));
        using(var doc=JsonDocument.Parse(File.ReadAllText(file)))
            Check(pane.Rows.Count==1&&doc.RootElement.GetArrayLength()==1&&win.HistoryRows.Length==1,"B02 WPF filtered view = export");
        string before=File.ReadAllText(file);bool threw=false;
        try{Wait(win.ExportTo(file,true,Demo.Replay(),default,n=>{if(n==2)throw new IOException();}));}catch(IOException){threw=true;}
        Check(threw&&File.ReadAllText(file)==before,"R02 interrupted export leaves existing file intact");
        using var cts=new CancellationTokenSource();
        try{Wait(win.ExportTo(file,false,Demo.Replay(),cts.Token,n=>cts.Cancel()));}catch(OperationCanceledException){}
        Check(File.ReadAllText(file)==before && !Directory.EnumerateFiles(dir,"*.tmp").Any(),"R02 cancel leaves no temporary output");
        var raw=Make(Call("raw","curl -u example:EXAMPLE_ONLY example.test")).Single();
        Wait(win.ExportTo(file,true,[raw]));
        Check(!File.ReadAllText(file).Contains("EXAMPLE_ONLY"),"B01 JSON export final mask");
        var detail=new Detail(win,raw,"Windows");
        var s=new string('a',11998)+"LEFT_RIGHT"+new string('a',35986)+"LEFT_RIGHT";
        typeof(Detail).GetMethod("Add",flags)!.Invoke(detail,[s,"#ffffff"]);
        typeof(Detail).GetField("searchable",flags)!.SetValue(detail,s);
        detail.FindText("LEFT_RIGHT");detail.NextMatch();
        Check(detail.Hits==2 && detail.CurrentHit==1,"B08 across 12k and page boundaries with next hit");
        Check(SearchResult.Find(raw,"tail","hitOutput",new string('x',1000)+"tail") is {Field:"hitOutput",Preview:"…xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxtail"},
            "U05 search context for long outputs");
        using var view=new ResourcesView(win);
        view.Start();var watch=view.CurrentWatch!;var live=watch.Last!.Queue.First(j=>j.Current && j.Running);
        view.Inspect(new AllocationRow(watch,live));view.OnLeave();bool stopped=watch.SelectedJob=="";
        view.Start();Check(stopped&&watch.SelectedJob==live.Id,"B04 leave and return restores steps");
        var queued=watch.Last!.Queue.First(j=>j.Current&&j.Pending);
        view.Inspect(new AllocationRow(watch,queued));
        watch.History.Add(watch.Last with {Queue=[queued with {State="RUNNING"}]});
        typeof(ResourcesView).GetMethod("Draw",flags)!.Invoke(view,null);
        Check(watch.SelectedJob==queued.Id,"B04 pending to running activates steps");
        view.Back();Check(watch.SelectedJob=="","B04 back stops steps");
        int Segments(int period,bool pause)
        {
            var plot=new PerformancePlot("#00AA00","#0000FF","CPU","GPU");
            plot.Measure(new Size(480,150));plot.Arrange(new Rect(0,0,480,150));
            plot.Plot([new(now,22),new(now.AddSeconds(period*(pause?10:1)),35)],true,period);
            var drawing=new DrawingGroup();
            using(var dc=drawing.Open())typeof(PerformancePlot).GetMethod("OnRender",flags)!.Invoke(plot,[dc]);
            IEnumerable<Drawing> Flatten(DrawingGroup g)
            {
                foreach(var entry in g.Children)
                    if(entry is DrawingGroup nested){foreach(var a in Flatten(nested))yield return a;}
                    else yield return entry;
            }
            return Flatten(drawing).OfType<GeometryDrawing>().Count(g=>g.Pen?.Thickness==1.9);
        }
        Check(new[]{1,2,5}.All(n=>Segments(n,false)==1&&Segments(n,true)==0),"B07 actual WPF line from sample two, gap after pause");
        using var signal = new EventWaitHandle(false,EventResetMode.ManualReset);
        using var self = Process.GetCurrentProcess();
        int attempts = 0;
        Check(Updates.AwaitReady(self,signal,100,()=>{attempts++;signal.Set();return true;}) && attempts==1,
            "R05 live process alone is insufficient, slow start signals ready");
        using var child=Process.Start(new ProcessStartInfo("cmd.exe","/d /c exit 0"){UseShellExecute=false,CreateNoWindow=true})!;
        signal.Reset();child.WaitForExit();
        Check(!Updates.AwaitReady(child,signal,100,()=>false),"R05 closed child cannot report success");
        pane.Failed=false;win.Refresh();pane.TogglePause();
        var original=win.HistoryRows;long start=win.Revision;
        for(int i=0;i<100;i++) {var old=original[0].Snapshot();old.Revision=start+i+1;pane.Render([old]);}
        var jump=Field<System.Windows.Controls.Button>(pane,"jump");
        Check(jump.Content.ToString()==Locale.Text("latest"),"U08 100 updates on same command count once at most");
        pane.Render(Enumerable.Range(1,3).Select(i=>new Job{Key="new"+i,FirstRevision=start+i,Revision=start+i,Command="test",Done=true}).ToArray());
        Check(jump.Content.ToString()==Locale.Format("jumpToLatest",[3]),"U08 three new invocations");
        pane.TogglePause();
        var slow=new SlowRead();
        var readers=Field<Dictionary<string,ITransport>>(win.Engine,"readers");
        readers[src.Id]=slow;
        var slowJob=Make(Call("slow","echo early")+Out("slow",new {exit_code=0,output=new string('x',450)+"hidden-target"})).Single();
        slowJob.Source=src.Id;
        var bytes=Encoding.UTF8.GetBytes(Out("slow",new {exit_code=0,output=new string('x',450)+"hidden-target"}).TrimEnd());
        slow.Data=bytes;
        slowJob.Parts[0]=slowJob.Parts[0] with {Link=new Link("test",0,bytes.Length,0,Entry.Hash(bytes),1)};
        slowJob.Preview="";
        var q=Field<System.Windows.Controls.TextBox>(win,"search");
        var data=typeof(Dashboard).GetField("data",flags)!;
        data.SetValue(win,new[]{slowJob});
        var search=typeof(Dashboard).GetMethod("Search",flags)!;
        Task Find(bool changed)=>(Task)search.Invoke(win,[changed])!;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        q.Text="hidden-target";
        var run=Find(false);
        for(int i=0;i<20;i++)
        {
            var more=Make(Call("later"+i,"later")).Single();
            data.SetValue(win,new[]{slowJob,more}); Wait(Find(true));
        }
        Wait(run);
        Check(slow.Reads==1 && win.HistoryRows.SingleOrDefault()?.Key==slowJob.Key,"R04 slow historical hit survives continuous changes with a single read");
        q.Text="old-search";run=Find(false); q.Text="later";Wait(Find(false));Wait(run);
        Check(win.HistoryRows.Length==1&&win.HistoryRows[0].Command=="later","R04 stale generation cannot publish after replacement");
        SynchronizationContext.SetSynchronizationContext(null);
    }
}
