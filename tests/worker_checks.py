"""Run the shipped read-only Slurm worker against isolated scheduler fixtures.
No SSH, credentials, live scheduler, or user logs are used.
"""
import io
import json
import pathlib
import sys
from types import SimpleNamespace
import time
import unittest
from unittest.mock import patch

SOURCE = pathlib.Path(__file__).resolve().parents[1] / "src" / "LinuxMetrics.cs"
WORKER = SOURCE.read_text(encoding="utf-8-sig").split('const string Python = """', 1)[1].split('""";', 1)[0]

class QueueTests(unittest.TestCase):
    def setUp(self):
        pwd = SimpleNamespace(getpwuid=lambda uid: SimpleNamespace(pw_name="tester"))
        state = {"json": json, "os": SimpleNamespace(cpu_count=lambda:8, getuid=lambda:15)}
        with patch.dict(sys.modules, {"pwd":pwd}):
            exec(compile(WORKER, "linux-probe", "exec"), state)
        self.clock = 1800000000
        self.raw = {"squeue":"43|solve|RUNNING|01:00|10:00|1|4|cpu|n01|n01|a|b|c|9:00|2G\n",
                    "sacct":"43|solve|RUNNING|01:00|10:00|1|4|cpu|n01|cpu=4|a|b|c|0:0|00:03:00|2G\n",
                    "sstat":"43.0|4|00:13|100M|120M\n"}
        def proc(path):
            return io.StringIO({"/proc/stat":"cpu 123 4 8 1000 0 0 0 0\n",
                                "/proc/meminfo":"MemTotal: 16384 kB\nMemAvailable: 4096 kB\n"}[path])
        state.update(time=SimpleNamespace(time=lambda:self.clock,localtime=time.localtime,strftime=time.strftime),
                     shutil=SimpleNamespace(which=lambda name:name if name in self.raw else None),
                     open=proc, capture=lambda args,*a:self.raw[args[0]])
        self.calls=[]
        self.err=b""
        self.expired=False
        def run(argv,**kwargs):
            self.calls.append(argv)
            if self.expired: raise TimeoutError()
            if self.err and "%O" in argv[-1]:
                return SimpleNamespace(returncode=1,stdout=b"",stderr=self.err)
            data=self.raw.get(argv[0])
            return SimpleNamespace(returncode=int(data is None),stdout=(data or "").encode(),stderr=b"")
        state["subprocess"]=SimpleNamespace(run=run,TimeoutExpired=TimeoutError,PIPE=-1)
        self.sample=lambda **r:json.loads(state["metrics"](r))
        self.nodes=lambda:json.loads(state["nodes"]())

    def test_compute_nodes_queried_only_on_request(self):
        self.raw["sinfo"]="n1|p|idle|0/4/0/4|0.15|4096|3762|(null)\n"
        self.assertNotIn("nodes",self.sample())
        self.assertIn("n1|",self.nodes()["nodes"])
        self.raw["sinfo"]=""
        self.clock+=2
        self.assertIn("n1|",self.nodes()["nodes"])
        self.clock+=61
        self.assertEqual("",self.nodes()["nodes"])

    def test_compute_nodes_failed_refresh_is_stale(self):
        self.raw["sinfo"]="n1|p|idle|0/4/0/4|0.15|4096|3762|(null)\n"
        first=self.nodes()
        self.clock+=61
        self.raw["sinfo"]=None
        self.assertIn("n1|",self.nodes()["nodes"])
        self.assertEqual(first["at"],self.nodes()["at"])
        self.assertNotEqual("已更新",self.nodes()["status"])

    def test_compute_nodes_unavailable(self):
        self.assertIn("sinfo",self.nodes()["status"])

    def test_node_format_fallback_and_cache(self):
        self.err=b"sinfo: Invalid node format specification: O"
        self.raw["sinfo"]="n1|cpu|idle|8|65536"
        self.assertEqual(self.nodes()["status"],"已更新")
        self.assertEqual(len(self.calls),2)
        self.assertEqual(self.calls[1][-1],"%N|%P|%T|%c|%m")
        self.clock+=61
        self.nodes()
        self.assertEqual(len(self.calls),3)
        self.assertEqual(self.calls[-1][-1],self.calls[1][-1])

    def test_node_access_denied_no_retry(self):
        self.err=b"Access denied: confidential detail"
        self.raw["sinfo"]=""
        result=self.nodes()
        self.assertEqual(result["status"],"nodeAccess")
        self.assertNotIn("confidential",str(result))
        self.assertEqual(len(self.calls),1)

    def test_node_timeout_retains_previous_values(self):
        self.raw["sinfo"]="n1|cpu|idle|8|65536"
        first=self.nodes()
        self.expired=True
        self.clock+=61
        later=self.nodes()
        self.assertEqual(later["status"],"nodeTimeout")
        self.assertEqual(first["at"],later["at"])
        self.assertEqual(first["nodes"],later["nodes"])
        self.assertEqual(len(self.calls),2)

    def test_explicit_refresh_bypasses_regular_cache_but_not_rapid_repeats(self):
        self.sample()
        self.raw["squeue"]=""
        self.clock+=1
        self.assertIn("solve",self.sample(refresh=True)["queue"])
        self.clock+=11
        self.assertEqual("",self.sample(refresh=True)["queue"])

    def test_end_gets_accounting_and_discards_live_steps(self):
        self.assertIn("43.0",self.sample(job="43")["steps"])
        self.raw["squeue"]=""
        self.raw["sacct"]=self.raw["sacct"].replace("RUNNING","COMPLETED")
        self.clock+=31
        result=self.sample(job="43")
        self.assertIn("COMPLETED",result["account"])
        self.assertEqual("",result["steps"])

    def test_failed_refresh_preserves_last_queue_and_time_then_recovers(self):
        first=self.sample()
        self.raw["squeue"]=None
        self.clock+=31
        failed=self.sample()
        self.assertNotEqual("已更新",failed["scheduler"])
        self.assertEqual(first["queueAt"],failed["queueAt"])
        self.assertEqual(first["queue"],failed["queue"])
        self.raw["squeue"]=""
        self.clock+=31
        self.assertEqual("",self.sample()["queue"])

    def test_initial_failure_has_no_success_time(self):
        self.raw["squeue"]=None
        self.assertFalse(self.sample()["queueAt"])

    def test_step_data_not_reused_between_jobs(self):
        self.sample(job="43")
        self.assertEqual("",self.sample(job="99")["steps"])

    def test_job_name_keeps_field_boundaries(self):
        for delimiter in ("|","\x1f"):
            self.raw["squeue"]="43|sample|RUNNING|01:00|10:00|1|4|cpu|n01|n01|a|b|c|9:00|2G\n".replace("|",delimiter).replace("sample","x|y")
            self.clock+=31
            packet=self.sample(job="43")
            self.assertEqual(["43","x|y","RUNNING"],packet["queueRows"][0][:3])
            self.assertIn("43.0",packet["steps"])

    def test_new_allocation_does_not_inherit_cached_steps(self):
        self.sample(job="43")
        self.raw["squeue"]=self.raw["squeue"].replace("|a|b|","|a|new-start|")
        self.raw["sstat"]="43.1|8|00:01|1M|2M\n"
        self.clock+=11
        packet=self.sample(job="43",refresh=True)
        self.assertIn("43.1",packet["steps"])
        self.assertNotIn("43.0",packet["steps"])

    def test_history_survives_accounting_outage(self):
        self.sample()
        self.raw["sacct"]=None
        self.clock+=121
        result=self.sample()
        self.assertIn("solve",result["account"])
        self.assertNotEqual("已更新",result["accountState"])
    def test_queue_alone_never_invokes_gpu_tools(self):
        self.raw["nvidia-smi"]="0, fixture, 70, 1, 3, 55"
        queue=self.sample(resources=False)
        self.assertEqual("",queue["devices"])
        self.assertEqual(0,queue["total"])
        self.assertTrue(queue["queue"])
        node=self.sample(resources=True)
        self.assertTrue(node["devices"])
        self.assertGreater(node["total"],0)

if __name__=="__main__":
    unittest.main()
