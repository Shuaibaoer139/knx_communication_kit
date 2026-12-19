"""Evidence and comparison helpers for the offline queue. No link or serial dependency."""
from datetime import datetime
import hashlib
import json
import re


def check(ok, message):
    if not ok:
        raise ValueError(message)


def stamp(value):
    t=datetime.fromisoformat(value.replace("Z","+00:00"))
    check(t.tzinfo is not None,"timestamp without timezone")
    return t


def runtime(job,raw,result):
    # The Java startup trace has a fixed subscription. Never infer a different GA.
    check((job["source"],job["ga"])==("1.1.1","0/0/1"),"unexpected target")
    lines=raw.decode("utf-8-sig").splitlines()
    def records(token):
        return [line.split(maxsplit=2) for line in lines if len(line.split())>=2 and line.split()[1]==token]
    times=[]
    if records("START_SAMPLING"):
        result["condition"]="独立上电跟踪"
        starts,stops=records("START_SAMPLING"),records("SUMMARY")
        check(len(starts)==len(stops)==1 and not records("RX"),"incomplete or mixed startup trace")
        first,last=stamp(starts[0][0]),stamp(stops[0][0])
        duration=round((last-first).total_seconds()*1000)
        check(duration>=90000,"observation shorter than 90 seconds")
        result["window_ms"]=duration
        summary=re.fullmatch(r"DD0=(\d+)/(\d+) fields=(\d+)/(\d+)",stops[0][2])
        check(summary,"invalid capture summary")
        yes,total,n,expected=map(int,summary.groups())
        replies,misses=records("DD0"),records("NO_RESPONSE")
        check(len(replies)==yes and yes+len(misses)==total and total>0 and n==expected==15,"incomplete samples")
        check(all(row[2]=="07B0" for row in replies),"unexpected mask")
        check(all(first<=stamp(row[0])<=last for row in replies+misses+records("OBJECT")+records("SAMPLE")),"outside window")
        result.update(responses=yes,requests=total)
        fields={}
        for _,key,record in records("SAMPLE")+records("OBJECT"):
            name,value=record.rsplit(" ",1)
            check(key+" "+name not in fields,"duplicate field")
            fields[key+" "+name]=value
        check(len(fields)==15 and fields.get("SAMPLE 1002")=="00010001"
              and fields.get("SAMPLE 157c")=="000100010001","unconfirmed binding")
        app=fields["OBJECT 4 PID 13"]
        params=fields["SAMPLE 2298"]
        times=[stamp(row[2]) for row in records("HEARTBEAT")]
        check(all(first<=t<=last for t in times),"heartbeat outside window")
        result["capture_start"]=first.isoformat()
    else:
        result["condition"]="完整读回后的周期检查"
        profiles=records("PROFILE_MATCH")
        check(len(profiles)==1 and not records("HEARTBEAT"),"missing or ambiguous profile")
        identity=profiles[0][2]
        check(identity.startswith("1.1.1|07B0|0337|") and "|ga=0001,0001|links=0001,00010001|" in identity,
              "identity or binding")
        info=dict(x.split("=",1) for x in identity.split("|") if "=" in x)
        app=info["application4"].split(",")[1]
        params=info["params"]
        for _,_,frame in records("RX"):
            match=re.fullmatch(r"(\S+) 1\.1\.1 -> 0/0/1 GroupValueWrite 00 81 interval_ms=(\d+)",frame)
            check(match,"unrecognized heartbeat")
            t=stamp(match[1])
            delta=round((t-times[-1]).total_seconds()*1000) if times else 0
            check(abs(delta-int(match[2]))<=20,"interval disagrees with timestamp")
            times.append(t)
        check(times,"missing heartbeat evidence")
        result["capture_start"]=times[0].isoformat()
    check(re.fullmatch("[0-9A-F]{10}",app) and job["version"]==f"{app[:4]}/{app[4:8]}/{app[8:]}","application mismatch")
    check(len(params)==24 and bytes.fromhex(params)[1]==30,"unexpected P-2")
    check(all(b>a for a,b in zip(times,times[1:])),"non-increasing heartbeat times")
    result["version_verified"]=True
    return [(round((t-times[0]).total_seconds()*1000),1) for t in times]


def digest(value):
    return hashlib.sha256(json.dumps(value,ensure_ascii=False,sort_keys=True,separators=(",",":")).encode()).hexdigest()


def load_previous(path):
    entries=json.loads(path.read_text(encoding="utf-8-sig"))
    check(isinstance(entries,list) and entries,"invalid previous results")
    by_id={}
    for entry in entries:
        check(isinstance(entry,dict) and isinstance(entry.get("id"),str) and entry["id"] not in by_id
              and entry.get("status") in ("PASS","FAIL","ERROR"),"invalid result or duplicate case")
        by_id[entry["id"]]=entry
    return by_id


def comparison(current,old):
    if old is None:
        return {"change":"NEW"}
    row={"before":old["status"],"before_version":old.get("version",""),"before_count":old.get("count"),
         "before_values":old.get("values",[]),"before_times":old.get("times_ms",[]),
         "before_intervals":old.get("intervals_ms",[]),"before_condition":old.get("condition",""),
         "before_sha256":old.get("sha256",""),"before_step":old.get("step","")}
    row["version_changed"]=current["version"]!=row["before_version"]
    row["same_recording"]=bool(row["before_sha256"]) and current.get("sha256")==row["before_sha256"]
    row["condition_changed"]=current.get("condition","")!=row["before_condition"]
    if current["contract"]!=old.get("contract"):
        change="INCOMPARABLE"
    elif "ERROR" in (old["status"],current["status"]):
        change="EVIDENCE_ERROR"
    elif old["status"]!=current["status"]:
        change="REGRESSION" if old["status"]=="PASS" else "RECOVERED"
    elif current["status"]!="PASS":
        change="STILL_FAILED"
    elif old.get("values")!=current.get("values"):
        change="VALUES_CHANGED"
    elif old.get("times_ms")!=current.get("times_ms"):
        change="TIMING_CHANGED"
    else:
        change="UNCHANGED"
    row["change"]=change
    return row
