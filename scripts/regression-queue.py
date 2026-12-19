"""Offline KNX group-write replay. Each queue item is independent and never uses USB."""
import argparse
import csv
import hashlib
import json
import re
import time
from datetime import datetime, timezone
from pathlib import Path
from replay_details import comparison, digest, load_previous, runtime


def checked_file(folder, name):
    path=(folder / name).resolve()
    if folder not in path.parents or not path.is_file() or path.stat().st_size>32*1024*1024:
        raise ValueError("invalid local recording")
    return path.read_bytes()


def frames(job, raw):
    document=json.loads(raw.decode("utf-8-sig"))
    if job["type"]=="pir":
        if document.get("caseId")!=job["case"]:raise ValueError("case ID mismatch")
        for entry in document["frames"]:
            if entry.get("source")!=job["source"] or entry.get("destination")!=job["ga"]:continue
            data=bytes.fromhex(entry["payload"])
            if len(data)!=3 or data[:2]!=b"\x00\x80":raise ValueError("not a one-byte group write")
            yield None,data[2]
    elif job["type"]=="switch":
        records=[e for e in document if e["id"]==job["case"]]
        if len(records)!=1:raise ValueError("case missing or ambiguous")
        last=-1
        for entry in records[0]["frames"]:
            if entry["dst"]!=job["ga"]:continue
            data=bytes.fromhex(entry["npdu"])
            if data not in (b"\x00\x80",b"\x00\x81"):raise ValueError("not a boolean group write")
            at=round(float(entry["t"])*1000)
            if at<last:raise ValueError("frames out of order")
            last=at
            yield at,data[1]&1
    else:raise ValueError("unsupported replay schema")


def run(job,folder):
    result={k:job.get(k,"") for k in ("id","device","version","case","source","ga","capture","type")}
    result["contract"]=digest({k:v for k,v in job.items() if k not in ("version","capture","description")})
    result["rules"]=job.get("assert",{})
    result["version_verified"]=False
    result.update(status="ERROR",step="load",started=datetime.now(timezone.utc).isoformat(),mode="recorded frames")
    start=time.monotonic_ns()
    try:
        raw=checked_file(folder,job["capture"])
        result["sha256"]=hashlib.sha256(raw).hexdigest()
        result["step"]="parse"
        decoded=runtime(job,raw,result) if job["type"]=="runtime" else list(frames(job,raw))
        values=[v for _,v in decoded]
        times=[t for t,_ in decoded]
        gaps=[b-a for a,b in zip(times,times[1:]) if a is not None and b is not None]
        result.update(values=values,times_ms=times,count=len(values),intervals_ms=gaps)
        if not values and job["type"]!="runtime":raise ValueError("no matching writes")
        assertions=job["assert"]
        if not isinstance(assertions,dict) or not assertions:raise ValueError("no assertions")
        if not set(assertions)<=set(("sequence","count","contains","alternates","time_windows","interval_ms")):
            raise ValueError("unsupported assertion")
        for key,expected in assertions.items():
            result["step"]=key
            if key=="sequence": good=values==expected
            elif key=="count":good=expected[0]<=len(values)<=expected[1]
            elif key=="contains":good=expected in values
            elif key=="alternates":good=len(values)>1 and all(a!=b for a,b in zip(values,values[1:]))==expected
            elif key=="interval_ms":
                good=len(gaps)>=2 and len(gaps)==len(values)-1 and all(expected[0]<=n<=expected[1] for n in gaps)
            elif key=="time_windows":
                good=all(any(t is not None and lo<=t<=hi and v==expected_value for t,v in decoded)
                         for lo,hi,expected_value in expected)
            else:raise ValueError("unsupported assertion: "+key)
            if not good:
                result.update(status="FAIL",reason="expected "+json.dumps(expected,ensure_ascii=False))
                break
        else: result.update(status="PASS",step="complete")
    except (KeyError,TypeError,IndexError,ValueError,OSError,AttributeError,OverflowError) as error:
        result["reason"]=str(error)
    result["elapsed_ms"]=(time.monotonic_ns()-start)//1000000
    return result


def main():
    cli=argparse.ArgumentParser(description="Replay KNX evidence without accessing the bus")
    cli.add_argument("queue",type=Path)
    cli.add_argument("out",type=Path)
    cli.add_argument("--only",action="append",help="run one or more specific case ids")
    cli.add_argument("--failed",type=Path,help="retry failed cases from results.json")
    cli.add_argument("--compare",type=Path,help="previous results.json, matched by job ID and rule set")
    args=cli.parse_args()
    jobs=json.loads(args.queue.read_text(encoding="utf-8-sig"))["jobs"]
    ids=[j["id"] for j in jobs]
    if len(ids)!=len({i.casefold() for i in ids}) or not all(re.fullmatch("[A-Za-z0-9_-]+",i) and i.lower() not in ("results","comparison") for i in ids):
        raise ValueError("invalid case id")
    wanted=set(args.only or ids)
    if wanted-set(ids):raise ValueError("unknown case")
    previous=load_previous(args.compare or args.failed) if args.compare or args.failed else {}
    if args.failed:
        failed={k for k,v in load_previous(args.failed).items() if v["status"]!="PASS"}
        if failed-set(ids):raise ValueError("failed case absent from queue")
        wanted &= failed
    if not wanted or not wanted.issubset(set(ids)):raise ValueError("no cases selected or unknown case")
    results=[]
    root=args.out
    if any(p and p.resolve().parent==root.resolve() for p in (args.failed,args.compare,args.queue)):
        raise ValueError("use a separate result directory")
    root.mkdir(parents=True,exist_ok=True)
    for job in jobs:
        if job["id"] not in wanted:continue
        report=run(job,args.queue.resolve().parent)
        if previous:report.update(comparison(report,previous.get(job["id"])))
        results.append(report)
        print(job["id"],report["status"],report["step"])
        (root/(job["id"]+".json")).write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding="utf-8")
        (root/"results.json").write_text(json.dumps(results,ensure_ascii=False,indent=2),encoding="utf-8")
    with (root/"replay.csv").open("w",encoding="utf-8-sig",newline="") as f:
        keys=["id","mode","device","version","case","ga","count","values","times_ms","status","step","reason","sha256",
              "source","condition","capture_start","window_ms","intervals_ms","before_version","before","before_count",
              "before_intervals","change","same_recording","version_changed","condition_changed","responses","requests"]
        writer=csv.DictWriter(f,fieldnames=keys,extrasaction="ignore")
        writer.writeheader()
        for result in results:
            row={k:("'"+v if isinstance(v,str) and v.startswith(("=","@","-","+")) else v) for k,v in result.items()}
            writer.writerow(row)
    from replay_report import write_report
    removed=sorted(set(previous)-set(ids))
    skipped=sorted(set(ids)-wanted)
    (root/"comparison.json").write_text(json.dumps(dict(removed=removed,skipped=skipped,
        reference=str(args.compare or args.failed or ""),queue=str(args.queue),selected=[r["id"] for r in results]),
        ensure_ascii=False,indent=2),encoding="utf-8")
    write_report(root,results,removed,skipped)
    if any(r["status"]!="PASS" for r in results):raise SystemExit(1)


if __name__=="__main__":main()
