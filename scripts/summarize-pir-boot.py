"""Summarize a diagnostic trace, independently of the full retention test."""
import argparse
import binascii
import csv
import hashlib
import json
import re
from datetime import datetime
from pathlib import Path


def check(ok,what):
    if not ok:
        raise ValueError(what)


def log_text(path):
    raw=path.read_bytes()
    return raw.decode("utf-16" if raw.startswith(b"\xff\xfe") else "utf-8-sig").replace("\r\n","\n")


def stamp(raw):
    t=datetime.fromisoformat(raw.replace("Z","+00:00"))
    check(t.tzinfo is not None,"timezone")
    return t


def build(run,baseline):
    raw=log_text(run/"boot.log")
    relay=log_text(run/"relay.log")
    outage=log_text(run/"offline.log")
    events=re.findall(r"^(\S+) SENT R01(OFF|ON);",relay,re.M)
    check([name for t,name in events]==["OFF","ON"],"relay sequence")
    off,on=(stamp(t) for t,name in events)
    checks=[stamp(t) for t in re.findall(r"^(\S+) NO_RESPONSE ",outage,re.M)]
    check(len(checks)==3 and all(off<t<on for t in checks) and "OFFLINE_CONFIRMED" in outage,"outage")
    samples=[(stamp(t),status) for t,status in re.findall(r"^(\S+) (DD0 07B0|NO_RESPONSE)\b",raw,re.M)]
    summary=re.findall(r"^(\S+) SUMMARY DD0=(\d+)/(\d+) fields=(\d+)/(\d+)",raw,re.M)
    check(len(summary)==1,"missing completed trace")
    stop,good,total,fields,expected=summary[0]
    check(len(samples)==int(total) and sum(s=="DD0 07B0" for t,s in samples)==int(good),"sample count")
    check(on<samples[0][0] and samples==sorted(samples) and stamp(stop)>=samples[-1][0],"order")
    par=(baseline/"parameters.bin").read_bytes()
    tables=(baseline/"bindings.bin").read_bytes()
    check(hashlib.sha256(par).hexdigest().upper()=="8C55B1946806E12ED254575E6091C3F2BDA075CF77ECE21A09FFCBF0ADD6CA53","parameters")
    check(hashlib.sha256(tables).hexdigest().upper()=="C49269D188FB9046081AC14B881B89645806E58CAD17F70F6B62F2B33E5CC0B9","tables")
    values={"OBJECT 4 PID 13":"0337008100","OBJECT 4 PID 7":"00002298","OBJECT 4 PID 6":"01",
            "SAMPLE 2298":par[:12].hex().upper(),"SAMPLE 1002":tables[:4].hex().upper(),
            "SAMPLE 157c":tables[4:10].hex().upper(),"SAMPLE 206e":tables[10:14].hex().upper()}
    for i,b in enumerate([tables[:4],tables[4:10],tables[10:],par],1):
        values[f"OBJECT {i} PID 5"]="01"
        values[f"OBJECT {i} PID 27"]=f"{len(b):08X}00FF{binascii.crc_hqx(b,0x1d0f):04X}"
    found={k:v for k,v in re.findall(r"^\S+ (OBJECT \d+ PID \d+|SAMPLE [a-f0-9]+) ([0-9A-F]+)$",raw,re.M)}
    check(len(found)==int(fields) and len(values)==int(expected),"field count")
    beats=re.findall(r"^\S+ HEARTBEAT (\S+)",raw,re.M)
    since=lambda t:round((t-on).total_seconds(),3)
    with (run/"timeline.csv").open("w",encoding="utf-8-sig",newline="") as stream:
        w=csv.writer(stream)
        w.writerow(["上海时间","上电后秒数","设备描述符读取"])
        for t,s in samples:
            w.writerow([t.isoformat(),since(t),s])
    return dict(mode="diagnostic only",off=off.isoformat(),on=on.isoformat(),off_seconds=round((on-off).total_seconds(),3),
                probes_while_off=len(checks),duration_after_on=since(stamp(stop)),dd0_matches=int(good),dd0_requests=int(total),
                response_seconds=[since(t) for t,s in samples if s=="DD0 07B0"],
                timeout_seconds=[since(t) for t,s in samples if s=="NO_RESPONSE"],heartbeats=beats,
                matches=[k for k,v in values.items() if found.get(k)==v],
                missing_or_different=[k for k,v in values.items() if found.get(k)!=v],actual=found,
                complete_image_verified=False)


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("run",type=Path)
    parser.add_argument("baseline",type=Path)
    args=parser.parse_args()
    text=json.dumps(build(args.run,args.baseline),indent=2)
    (args.run/"summary.json").write_text(text,encoding="utf-8")
    print(text)
