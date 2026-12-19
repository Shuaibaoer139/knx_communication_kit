"""Exercise the offline CLI on real captures and isolated negative controls."""
import json
from html.parser import HTMLParser
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

ROOT=Path(__file__).resolve().parents[1]


class Replay(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root=Path(tmp.name)
        self.data=self.root/"recorded"
        shutil.copytree(ROOT/"tests"/"recorded",self.data)

    def run_set(self,name,queue,*options,status=0):
        dest=self.root/name
        call=subprocess.run([sys.executable,"-B",ROOT/"scripts"/"regression-queue.py",self.data/queue,dest,*options],
            stdout=subprocess.PIPE,stderr=subprocess.STDOUT)
        self.assertEqual(call.returncode,status,call.stdout)
        return {r["id"]:r for r in json.loads((dest/"results.json").read_text("utf8"))}

    def modify(self,edit):
        f=self.data/"reference.json"
        data=json.loads(f.read_text(encoding="utf-8-sig"))
        edit(data["jobs"])
        f.write_text(json.dumps(data),encoding="utf8")

    def test_real_captures_and_retry(self):
        ref=self.run_set("ref","reference.json")
        self.assertEqual(ref["pir-runtime"]["intervals_ms"],[30083,30026])
        comparison=self.run_set("new","startup.json","--compare",self.root/"ref/results.json",status=1)
        failure=comparison["pir-runtime"]
        self.assertEqual((failure["status"],failure["step"],failure["change"]),("FAIL","count","REGRESSION"))
        self.assertTrue(failure["condition_changed"] and not failure["version_changed"])
        self.assertEqual((failure["responses"],failure["requests"]),(28,82))
        self.assertEqual(sum(r["same_recording"] for r in comparison.values()),4)
        class Cards(HTMLParser):
            def __init__(self):
                super().__init__()
                self.cases=[]
                self.filters=[]
            def handle_starttag(self,tag,attrs):
                if tag=="details": self.cases.append(dict(attrs)["data-state"])
                if tag=="button": self.filters.append(dict(attrs)["data-filter"])
        cards=Cards()
        text=(self.root/"new/report.html").read_text("utf8")
        cards.feed(text)
        cards.close()
        self.assertEqual(cards.cases,["FAIL"]+["PASS"]*4)
        self.assertEqual(cards.filters,["all","PASS","FAIL","ERROR"])
        for title in ("30083","30026","28/82","测试条件不同","重用同一份记录"):
            self.assertIn(title,text)
        self.assertNotIn("{{",text)
        rerun=self.run_set("rerun","startup.json","--failed",self.root/"new/results.json",status=1)
        self.assertEqual(list(rerun),["pir-runtime"])
        self.assertEqual(rerun["pir-runtime"]["change"],"STILL_FAILED")
        self.assertEqual(len(json.loads((self.root/"rerun/comparison.json").read_text("utf8"))["skipped"]),4)
        restored=self.run_set("back","reference.json","--failed",self.root/"new/results.json")
        self.assertEqual(restored["pir-runtime"]["change"],"RECOVERED")

    def test_incomplete_runtime(self):
        src=self.data/"runtime-startup.txt"
        src.write_text(src.read_text("utf8").split("SUMMARY")[0],encoding="utf8")
        rows=self.run_set("broken","startup.json",status=1)
        self.assertEqual(rows["pir-runtime"]["status"],"ERROR")
        self.assertEqual(sum(r["status"]=="PASS" for r in rows.values()),4)

    def test_different_contract(self):
        self.run_set("ref","reference.json")
        self.modify(lambda jobs:jobs[1]["assert"].update(sequence=[7]))
        rows=self.run_set("other","reference.json","--compare",self.root/"ref/results.json",status=1)
        self.assertEqual(rows["pir-window-presence"]["change"],"INCOMPARABLE")

    def test_version_and_timing(self):
        self.run_set("ref","reference.json")
        self.modify(lambda jobs:jobs[2].update(version="synthetic-B"))
        data=self.data/"switch.json"
        data.write_text(data.read_text("utf8").replace("1.109","1.150"),encoding="utf8")
        changes=self.run_set("v2","reference.json","--compare",self.root/"ref/results.json")
        self.assertEqual(changes["ch1-switch-18"]["change"],"TIMING_CHANGED")
        self.assertTrue(changes["ch1-switch-18"]["version_changed"])
        self.assertFalse(changes["ch1-switch-18"]["version_verified"])
        self.modify(lambda jobs:jobs[0].update(version="0337/0081/01"))
        invalid=self.run_set("wrong","reference.json",status=1)
        self.assertEqual(invalid["pir-runtime"]["status"],"ERROR")

    def test_missing_case_and_escape(self):
        self.run_set("ref","reference.json")
        self.modify(lambda jobs:(jobs.pop(),jobs[2].update(version="<b>synthetic</b>")))
        self.run_set("less","reference.json","--compare",self.root/"ref/results.json")
        self.assertEqual(json.loads((self.root/"less/comparison.json").read_text("utf8"))["removed"],["ch1-switch-24"])
        text=(self.root/"less/report.html").read_text("utf8")
        self.assertIn("&lt;b&gt;synthetic&lt;/b&gt;",text)
        self.assertNotIn("<b>synthetic</b>",text)

    def test_sequence_drift(self):
        self.run_set("ref","queue.json")
        data=self.data/"pir.json"
        data.write_text(data.read_text("utf8").replace("00 80 03","00 80 04",1),encoding="utf8")
        changes=self.run_set("bad","queue.json","--compare",self.root/"ref/results.json",status=1)
        self.assertEqual(changes["pir-window-presence"]["step"],"sequence")
        self.assertEqual(changes["pir-window-presence"]["change"],"REGRESSION")


if __name__=="__main__":
    unittest.main()
