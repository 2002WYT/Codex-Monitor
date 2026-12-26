namespace CodexMonitor;

public sealed class LinuxProbe(Source source) : IMachineProbe, IComputeProbe
{
    // This fixed script never evaluates command strings or file names from logs.
    internal const string Python = """
import time,subprocess,shutil,pwd
last_cpu=None
queue_at=0
queue_ok=0
account_at=0
account_ok=0
step_at=0
last_id=""
queue_data=account_data=step_data=""
queue_state=account_state=step_state=""
def capture(argv,limit=4):
    try:
        done=subprocess.run(argv,stdout=subprocess.PIPE,stderr=subprocess.DEVNULL,timeout=limit)
        if not done.returncode: return done.stdout.decode("utf-8","replace")
    except (OSError,subprocess.TimeoutExpired): pass
    return None

nodes_at=nodes_ok=0
nodes_state=nodes_data=""
basic_nodes=False
def node_query(exe):
    global basic_nodes
    # Retry only a rejected format. Never retry a timeout or authorization failure.
    fmt="%N|%P|%T|%c|%m" if basic_nodes else "%N|%R|%T|%C|%O|%m|%e|%G"
    try:
        done=subprocess.run([exe,"-N","-h","-o",fmt],stdout=subprocess.PIPE,stderr=subprocess.PIPE,timeout=10)
    except subprocess.TimeoutExpired: return None,"nodeTimeout"
    except PermissionError: return None,"nodeAccess"
    except OSError: return None,"计算节点查询失败"
    err=done.stderr[:8192].decode("utf-8","replace").lower()
    if any(s in err for s in ("access denied","permission denied","not authorized","权限不足","无权")):
        return None,"nodeAccess"
    if not basic_nodes and "format" in err and any(s in err for s in ("invalid","unsupported","unrecognized","unknown")):
        basic_nodes=True
        return node_query(exe)
    if done.returncode: return None,"计算节点查询失败"
    return done.stdout.decode("utf-8","replace"),"已更新"

def nodes():
    global nodes_at,nodes_ok,nodes_state,nodes_data
    clock=time.time()
    if not nodes_at or clock<nodes_at or clock-nodes_at>=10:
        nodes_at=clock
        exe=shutil.which("sinfo")
        if not exe:
            nodes_state="未找到 sinfo"
        else:
            result,nodes_state=node_query(exe)
            if result is not None:
                nodes_data=result
                nodes_ok=clock
    return json.dumps(dict(nodes=nodes_data,at=int(nodes_ok),status=nodes_state)).encode()

def metrics(r):
    global last_cpu,queue_at,queue_ok,account_at,account_ok,step_at,last_id,queue_data,queue_state,account_data,account_state,step_data,step_state
    user=pwd.getpwuid(os.getuid()).pw_name
    cores=0
    cpu=None
    mem={"MemTotal":0}
    avail=0
    gpu=""
    if r.get("resources",True):
        cores=os.cpu_count() or 1
        with open("/proc/stat") as f:
            ticks=list(map(int,f.readline().split()[1:9]))
        total=sum(ticks)
        idle=ticks[3]+ticks[4]
        cpu=None
        if last_cpu and total>last_cpu[0]:
            cpu=max(0,min(100,100*(1-(idle-last_cpu[1])/(total-last_cpu[0]))))
        last_cpu=(total,idle)
        mem={}
        with open("/proc/meminfo") as f:
            for line in f:
                k,v=line.split(":",1)
                if k in ("MemTotal","MemAvailable","MemFree","Cached","Buffers"): mem[k]=int(v.split()[0])*1024
        avail=mem.get("MemAvailable",mem.get("MemFree",0)+mem.get("Buffers",0)+mem.get("Cached",0))
        gpu=""
        nvidia=shutil.which("nvidia-smi")
        if nvidia:
            gpu=capture([nvidia,"--query-gpu=index,name,utilization.gpu,memory.used,memory.total,temperature.gpu","--format=csv,noheader,nounits"]) or ""
    else:
        last_cpu=None
    clock=time.time()
    explicit=bool(r.get("refresh",False))
    departed=False
    def due(at,period):
        return not at or clock<at or clock-at>=(10 if explicit else period)
    if due(queue_at,30):
        exe=shutil.which("squeue")
        queue_at=clock
        if not exe:
            queue_state="未找到 squeue"
        else:
            result=capture([exe,"-h","-u",user,"-o","%i|%j|%T|%M|%l|%D|%C|%P|%R|%N|%V|%S|%e|%L|%m"],6)
            queue_state="队列查询失败" if result is None else "已更新"
            if result is not None:
                def ids(text): return {x.split("|",1)[0] for x in text.splitlines() if "|" in x}
                departed=bool(ids(queue_data)-ids(result))
                queue_data=result
                queue_ok=clock
    if due(account_at,30 if departed or account_state!="已更新" else 120):
        account_at=clock
        exe=shutil.which("sacct")
        account_state="未提供作业历史"
        if exe:
            since=time.strftime("%Y-%m-%dT%H:%M:%S",time.localtime(clock-604800))
            fields="JobID,JobName,State,Elapsed,Timelimit,NNodes,NCPUS,Partition,NodeList,AllocTRES,Submit,Start,End,ExitCode,TotalCPU,ReqMem"
            result=capture([exe,"-n","-P","-u",user,"-S",since,"-o",fields+",TRESUsageInAve,NTasks,AveRSS,MaxRSS"],6)
            if result is None:
                result=capture([exe,"-n","-P","-u",user,"-S",since,"-o",fields],6)
            account_state="历史查询失败" if result is None else "已更新"
            if result is not None:
                account_data="\n".join(result.splitlines()[-3000:])
                account_ok=clock
    job=r.get("job","")
    if job!=last_id:
        step_data=step_state=""
        last_id=job
        step_at=0
    active=queue_state=="已更新" and job and job.replace("_","").isdigit() and any(x.startswith(job+"|") and x.split("|")[2]=="RUNNING" for x in queue_data.splitlines() if x.count("|")>3)
    if not active:
        step_at=0
        step_data=step_state=""
    elif due(step_at,30):
        step_at=clock
        exe=shutil.which("sstat")
        step_state="没有可用的步骤统计"
        step_data=""
        if exe:
            result=capture([exe,"-n","-P","-a","-j",job,"-o","JobID,NTasks,AveCPU,AveRSS,MaxRSS,TRESUsageInAve"],6)
            step_data=result or ""
            if step_data.strip(): step_state="已更新"
    return json.dumps(dict(cores=cores,cpu=cpu,total=mem["MemTotal"],used=max(0,mem["MemTotal"]-avail),devices=gpu,queue=queue_data,scheduler=queue_state,queueAt=int(queue_ok),account=account_data,accountAt=int(account_ok),accountState=account_state,steps=step_data,stepState=step_state,stepAt=int(step_at))).encode()
""";
    readonly Remote remote = new(source);
    internal int? WorkerId => remote.WorkerId;
    public string Inspect = "";
    public bool ForceRefresh;
    public bool Resources = true;
    public async Task<MachineSample> Sample(CancellationToken ct) => Decode(await remote.Metrics(Inspect, ForceRefresh, Resources, ct));
    public async Task<ComputeSnapshot> Nodes(CancellationToken ct) => ComputeSnapshot.Read(await remote.Nodes(ct));
    public static MachineSample Decode(byte[] data)
    {
        using var doc = JsonDocument.Parse(data);
        var j = doc.RootElement;
        DateTimeOffset? Stamp(string key) => j.TryGetProperty(key, out var prop) && prop.TryGetInt64(out var seconds) && seconds > 0
            ? DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime() : null;
        var queueAt = Stamp("queueAt");
        var accountAt = Stamp("accountAt");
        bool preferFinal = j.S("scheduler") != "已更新" && accountAt > queueAt;
        return new(DateTimeOffset.Now, j.Get("cores").GetInt32(), j.Get("cpu").ValueKind == JsonValueKind.Number ? j.Get("cpu").GetDouble() : null,
            j.Get("used").GetInt64(), j.Get("total").GetInt64(), ResourceText.Cards(j.S("devices")), ResourceText.Jobs(j.S("queue"), j.S("account"), j.S("steps"), preferFinal), j.S("scheduler"),
            queueAt, j.S("accountState"), j.S("stepState"), accountAt, Stamp("stepAt"));
    }
    public void Dispose() => remote.Dispose();
}
