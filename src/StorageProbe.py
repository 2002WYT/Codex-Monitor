"""Read the caller's storage limits. No directory walk or scheduler requests."""
def storage():
    import json, os, pwd, re, shutil, subprocess, time
    home = os.path.normpath(os.path.expanduser("~"))
    uid = os.getuid()
    account = pwd.getpwuid(uid).pw_name
    deadline = time.monotonic() + 7
    env = dict(os.environ, LANG="C", LC_ALL="C")
    system = "/usr/local/bin:/usr/local/sbin:/usr/bin:/usr/sbin:/bin:/sbin:/usr/lpp/mmfs/bin"
    delayed = False
    volumes, quotas = [], []
    mounts = {}
    try:
        with open("/proc/self/mountinfo", encoding="utf-8", errors="replace") as f:
            for line in f:
                a = line.split()
                if len(a)<10 or "-" not in a: continue
                path = re.sub(r"\\([0-7]{3})", lambda m:chr(int(m[1],8)),a[4])
                typ = a[a.index("-")+1]
                if typ not in ("autofs","proc","sysfs","devtmpfs","tmpfs","cgroup","cgroup2"):
                    mounts.setdefault(a[2],[]).append((path,typ))
    except OSError:
        pass

    def tool(name):
        return shutil.which(name,path=system)

    def run(name,*args):
        nonlocal delayed
        exe = tool(name)
        if not exe: return ""
        left = deadline-time.monotonic()
        if left<=0.1:
            delayed=True
            return ""
        try:
            p=subprocess.run([exe]+list(args),stdin=subprocess.DEVNULL,stdout=subprocess.PIPE,
                             stderr=subprocess.PIPE,env=env,timeout=min(left,2.5))
            # Linux quota can return a nonzero exit status when the quota is exceeded.
            data=p.stdout
            if name=="slurm-storage-notice" and p.returncode==0: data+=b"\n"+p.stderr
            return data[:65536].decode("utf-8","replace")
        except subprocess.TimeoutExpired:
            delayed=True
        except OSError:
            pass
        return ""

    def count(text,unit=1):
        m=re.fullmatch(r"([0-9]+(?:\.[0-9]+)?)([KMGTPE]?)(?:i?B)?",text.strip().rstrip("*+"),re.I)
        if not m: return None
        factor=1024**("KMGTPE".index(m[2].upper())+1) if m[2] else unit
        value=int(float(m[1])*factor)
        return value if 0<=value<=9223372036854775807 else None

    def row(kind,area,source,used,soft,hard,files=None,fileSoft=None,fileHard=None):
        if (used is None or not (soft or hard)) and (files is None or not (fileSoft or fileHard)):return
        quotas.append(dict(Kind=kind,Area=area,Source=source,Used=used,Soft=soft or None,Total=hard or None,
                           Files=files,FileSoft=fileSoft or None,FileTotal=fileHard or None))

    def report(raw,kind,area,provider):
        # Both Lustre and Linux quota may wrap a long filesystem name onto its own line.
        for line in raw.splitlines():
            cols=line.split()
            if not cols: continue
            if count(cols[0]) is None: cols=cols[1:]
            if len(cols)<6:continue
            sizes=[count(c,1024) for c in cols[:3]]
            if None in sizes: continue
            pos=4 if len(cols)>=8 or count(cols[3]) is None else 3
            if len(cols)<pos+3:continue
            files=[count(c) for c in cols[pos:pos+3]]
            row(kind,area,provider,*(sizes+files))
            return

    notice=run("slurm-storage-notice")
    measured=set()
    for m in re.finditer(r"(?i)(?<![\w/])(home|~(?:/(?:data|work|scratch))?|data|work|scratch)\s*[:：]?\s*([\d.]+)\s*([kmgtpe]?i?b)\s*/\s*([\d.]+)\s*([kmgtpe]?i?b)",notice):
        label=m[1].lower()
        area="~" if label in ("home","~") else "~/"+label.split("/")[-1]
        used=count(m[2]+m[3])
        total=count(m[4]+m[5])
        if area not in measured and used is not None and total:
            row("personal",area,"slurm-storage-notice",used,None,total)
            measured.add(area)

    paths=[(home,"~")]+[(os.path.join(home,d),"~/"+d) for d in ("data","scratch","work","project")]
    paths.extend((os.environ[k],"$"+k) for k in ("SCRATCH","WORK","DATA","PROJECT","PROJECTS") if os.environ.get(k,"").startswith("/"))
    # Only already mounted storage roots. Never discover other users' directories.
    for values in mounts.values():
        for mount,typ in values:
            if re.fullmatch(r"/(?:data|scratch|work|project|projects|lustre|storage|gpfs)[0-9]*",mount):
                paths.append((mount,mount))
    paths.append(("/","/"))
    devs=set()
    projects=set()
    checked=set()
    nfsTried=False
    for path,area in paths[:22]:
        try:
            real=os.path.realpath(path)
            if real in checked or not os.path.isdir(real): continue
            checked.add(real)
            st=os.stat(real)
            device=st.st_dev
            devkey=str(os.major(device))+":"+str(os.minor(device))
            matches=[p for p in mounts.get(devkey,[]) if real==p[0] or real.startswith(p[0].rstrip("/")+"/")]
            mount,typ=max(matches,key=lambda x:len(x[0])) if matches else (area,"")
            typ=typ.lower()
            if device not in devs:
                f=os.statvfs(real)
                scale=f.f_frsize or f.f_bsize
                if f.f_blocks<=0 or scale<=0: continue
                total=f.f_blocks*scale
                used=max(0,f.f_blocks-f.f_bfree)*scale
                available=max(0,f.f_bavail)*scale
                files=f.f_files if 0<f.f_files<9223372036854775808 else None
                fileUsed=files-f.f_ffree if files and 0<=f.f_ffree<=files else None
                fileFree=f.f_favail if files and 0<=f.f_favail<=files else None
                safe=mount.replace(home,"~").replace(account,"…")
                if total<=9223372036854775807:
                    volumes.append(dict(Kind="volume",Area=area,Mount=safe[:180],Source=typ[:35],Used=used,Total=total,
                                        Available=available,Files=fileUsed,FileTotal=files,FileFree=fileFree))
                devs.add(device)
                if area=="/" or area in measured:continue
                if typ=="lustre" and tool("lfs"):
                    report(run("lfs","quota","-u",str(uid),real),"personal",area,"lfs")
                elif tool("quota") and (not typ.startswith("nfs") or not nfsTried):
                    if typ.startswith("nfs"): nfsTried=True
                    report(run("quota","-v","-w","-f",mount),"personal",area,"quota")
                elif typ=="xfs" and tool("xfs_quota"):
                    numbers=[]
                    for metric in ("b","i"):
                        raw=run("xfs_quota","-c","quota -u -"+metric+" "+str(uid),mount)
                        m=re.search(r"(?m)^\s*(?:\S+\s+)?(\d+)\*?\s+(\d+)\s+(\d+)(?:\s|$)",raw)
                        numbers.extend([count(v,1024 if metric=="b" else 1) for v in m.groups()] if m else [None]*3)
                    row("personal",area,"xfs_quota",*numbers)
            if typ=="lustre" and area!="/" and area not in measured and tool("lfs"):
                project=re.match(r"\s*([0-9]+)\s+",run("lfs","project","-d",real))
                if project and int(project[1]) and (device,project[1]) not in projects:
                    projects.add((device,project[1]))
                    report(run("lfs","quota","-p",project[1],real),"project",area,"lfs")
        except (OSError,ValueError,OverflowError):
            continue
    return json.dumps(dict(Quotas=quotas,Volumes=volumes,Delayed=delayed),separators=(",",":")).encode()
