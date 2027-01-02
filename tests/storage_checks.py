"""Offline contract tests for the exact storage script embedded in the desktop app."""
import io
import json
from pathlib import Path
import posixpath
import re
import sys
import unittest
import subprocess
from types import SimpleNamespace as Obj
from unittest.mock import patch

SOURCE = (Path(__file__).resolve().parents[1] / "src" / "StorageProbe.py").read_text(encoding="utf-8-sig")

class StorageTests(unittest.TestCase):
    def setUp(self):
        self.calls=[]
        self.commands={}
        self.mounts={"/home/example":(2,"/home","nfs"),"/":(1,"/","ext4")}
        self.usage=Obj(f_blocks=1000,f_bfree=210,f_bavail=190,f_frsize=4096,f_bsize=4096,
                       f_files=2000,f_ffree=160,f_favail=130)

    def snapshot(self):
        mounts="\n".join("1 0 1:%s / %s rw - %s device rw"%i for i in self.mounts.values())
        paths=Obj(normpath=posixpath.normpath,expanduser=lambda s:"/home/example",realpath=lambda s:s,
                  isdir=lambda s:s in self.mounts,join=posixpath.join)
        os=Obj(environ={},path=paths,getuid=lambda:123,major=lambda _:1,minor=lambda d:d,
               stat=lambda p:Obj(st_dev=self.mounts[p][0]),statvfs=lambda p:self.usage)
        util=Obj(which=lambda cmd,path=None:cmd if cmd in self.commands else None)
        def run(args,**kwargs):
            self.assertIn(args[0],{"slurm-storage-notice","quota","lfs","xfs_quota"})
            self.assertLessEqual(kwargs["timeout"],2.5)
            self.assertNotIn("shell",kwargs)
            self.calls.append(args)
            response=self.commands[args[0]]
            result=response(args) if callable(response) else response
            if result is None: raise subprocess.TimeoutExpired(args,1)
            return Obj(stdout=result.encode(),stderr=b"",returncode=0)
        state={"open":lambda p,*a,**kw:io.StringIO(mounts)}
        exec(compile(SOURCE,"storage", "exec"),state)
        with patch.dict(sys.modules,{"os":os,"shutil":util,"subprocess":Obj(run=run,PIPE=-1,DEVNULL=-2,TimeoutExpired=subprocess.TimeoutExpired),
                                    "pwd":Obj(getpwuid=lambda id:Obj(pw_name="example"))}):
            return json.loads(state["storage"]())

    def test_notice_personal_and_data(self):
        self.commands["slurm-storage-notice"]="存储提醒  home 9.25 GiB / 20 GiB | ~/data 87 GiB / 100 GiB"
        self.mounts["/home/example/data"]=(3,"/data","virtiofs")
        q=self.snapshot()["Quotas"]
        self.assertEqual(["~","~/data"],[e["Area"] for e in q])
        self.assertEqual(9.25*2**30,q[0]["Used"])
        self.assertEqual(100*2**30,q[1]["Total"])

    def test_lustre_distinguishes_project_and_user(self):
        self.mounts["/home/example"]=(2,"/home","lustre")
        self.mounts["/home/example/work"]=(2,"/home","lustre")
        def lfs(a):
            if a[1]=="project":return "  45 P "+a[-1]
            if a[2]=="-p":return "/test   50 100 100 - 5 20 30 -"
            self.assertEqual(a[3],"123")
            return "Disk quotas for usr demo\n /test\n  40 500 510 - 4 0 0 -"
        self.commands["lfs"]=lfs
        result=self.snapshot()
        user,project=result["Quotas"]
        self.assertEqual((500*1024,510*1024,None),(user["Soft"],user["Total"],user["FileTotal"]))
        self.assertEqual(("project",100*1024,20,30),(project["Kind"],project["Total"],project["FileSoft"],project["FileTotal"]))
        self.assertEqual(2,len(result["Volumes"]))

    def test_nfs_timeout_is_not_a_personal_quota(self):
        self.commands["quota"]=None
        snapshot=self.snapshot()
        self.assertTrue(snapshot["Delayed"])
        self.assertEqual([],snapshot["Quotas"])
        self.assertEqual(190*4096,snapshot["Volumes"][0]["Available"])
        self.assertEqual(790*4096,snapshot["Volumes"][0]["Used"])
        self.assertEqual(1840,snapshot["Volumes"][0]["Files"])

    def test_linux_quota_optional_grace_and_asterisk(self):
        for data in ("/dev/vdb 983* 900 1000 6days 120* 110 140 28hours", "/dev/vdb 983 900 1000 120 110 140"):
            self.commands["quota"]=data
            q=self.snapshot()["Quotas"][0]
            self.assertEqual((983*1024,120,140),(q["Used"],q["Files"],q["FileTotal"]))

    def test_user_file_limit_only(self):
        self.commands["quota"]="volume 0 0 0 13 0 20"
        q=self.snapshot()["Quotas"][0]
        self.assertIsNone(q["Total"])
        self.assertEqual(20,q["FileTotal"])

    def test_xfs(self):
        self.mounts["/home/example"]=(2,"/home","xfs")
        self.commands["xfs_quota"]=lambda args:"/dev/test 100 200 300 00 [-----] /home" if "-b" in args[2] else "/dev/test 5 10 20 00 [-----] /home"
        item=self.snapshot()["Quotas"][0]
        self.assertEqual((102400,200*1024,5,20),(item["Used"],item["Soft"],item["Files"],item["FileTotal"]))

    def test_unreported_and_unknown_inode_count(self):
        self.commands["quota"]="Access denied"
        self.usage.f_files=0
        snapshot=self.snapshot()
        self.assertIsNone(snapshot["Volumes"][0]["Files"])
        self.assertFalse(snapshot["Quotas"])

    def test_no_scheduler_or_directory_walk(self):
        for token in ("squeue","sinfo","sacct","sbatch","srun","sstat","du -","os.walk(","shell=True"):
            self.assertNotIn(token,SOURCE)
        self.snapshot()
        self.assertFalse(self.calls)

if __name__=="__main__":
    unittest.main()
