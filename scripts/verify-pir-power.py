"""Offline validation of PIR power-cycle captures. Does not open COM or KNX interfaces."""
import argparse
import binascii
import hashlib
import json
import re
from datetime import datetime
from pathlib import Path


def require(ok, message):
    if not ok:
        raise ValueError(message)


def stamp(raw):
    t=datetime.fromisoformat(raw.replace("Z","+00:00"))
    require(t.tzinfo is not None, "missing timezone")
    return t


def read_log(path):
    data=path.read_bytes()
    return data.decode("utf-16" if data.startswith(b"\xff\xfe") else "utf-8-sig").replace("\r\n","\n")


def trace(log, event):
    return [stamp(t) for t in re.findall(r"^(\S+) "+event+r"(?:\s|$)",log,re.M)]


def one(log,event):
    times=trace(log,event)
    require(len(times)==1, "missing or duplicate "+event)
    return times[0]


def verify(root):
    relay=read_log(root/"relay.log")
    before=read_log(root/"before.log")
    after=read_log(root/"after.log")
    offline=read_log(root/"offline.log")
    off=one(relay,"SENT R01OFF;")
    on=one(relay,"SENT R01ON;")
    require("COM14 9600 8N1" in relay and one(before,"PIR_READY before")<off<on<one(after,"PIR_READY after"),"power sequence")
    require(54.9 <= (on-off).total_seconds() <= 60,"unexpected off duration")
    requests=trace(offline,"PROBE")
    misses=trace(offline,"NO_RESPONSE")
    require(len(requests)==len(misses)==3 and "STILL_ONLINE" not in offline,"missing offline proof")
    t=off
    for request,miss in zip(requests,misses):
        require(t<request<miss<on,"probe outside off window")
        t=miss
    require(t<=one(offline,"OFFLINE_CONFIRMED")<on,"offline marker")
    def saved(name):
        data=(root/"before"/name).read_bytes()
        require(data==(root/"after"/name).read_bytes(),name+" changed")
        return data
    identity=saved("identity.txt").decode("ascii")
    require(identity.startswith("1.1.1|07B0|0337|0|") and "|application4=01,0337008100,01,?|" in identity,"device or app")
    require("|ga=0001,0001|links=0001,00010001|" in identity,"heartbeat group")
    par=saved("parameters.bin")
    tables=saved("bindings.bin")
    sha=lambda data: hashlib.sha256(data).hexdigest().upper()
    require(sha(par)=="8C55B1946806E12ED254575E6091C3F2BDA075CF77ECE21A09FFCBF0ADD6CA53","wrong PIR parameters")
    require(sha(tables)=="C49269D188FB9046081AC14B881B89645806E58CAD17F70F6B62F2B33E5CC0B9","wrong PIR tables")
    blocks=[]
    pos=0
    for stride in [2,4,2]:
        end=pos+2+int.from_bytes(tables[pos:pos+2],"big")*stride
        require(end<=len(tables),"bad table length")
        blocks.append(tables[pos:end])
        pos=end
    require(pos==len(tables) and len(par)==4096 and par[1]==30,"layout")
    blocks.append(par)
    control=[]
    for i,block in enumerate(blocks,1):
        crc=binascii.crc_hqx(block,0x1d0f)
        raw=len(block).to_bytes(4,"big")+b"\0\xff"+crc.to_bytes(2,"big")
        require(raw==saved("mcb%d.bin"%i),"control block "+str(i))
        record="OBJECT %d state=1 mcb=%s"%(i,raw.hex().upper())
        require(record in before and record in after,"load state "+str(i))
        control.append({"object":i,"size":len(block),"crc":"%04X"%crc})
    rx=re.findall(r" RX (\S+) 1\.1\.1 -> 0/0/1 GroupValueWrite 00 81 interval_ms=(\d+)",after)
    require(len(rx)>=3 and all(on<stamp(time) for time,_ in rx),"heartbeat missing")
    gaps=[]
    for (a,_),(b,ms) in zip(rx,rx[1:]):
        measured=round((stamp(b)-stamp(a)).total_seconds()*1000)
        require(abs(measured-int(ms))<20,"inconsistent clocks")
        gaps.append(measured)
    require(all(29500<=n<=30500 for n in gaps[-2:]),"unexpected heartbeat cadence")
    return dict(status="PASS",address="1.1.1",application="0337/0081/00",off=off.isoformat(),on=on.isoformat(),
                relay_off_seconds=round((on-off).total_seconds(),3),no_response=[t.isoformat() for t in misses],
                parameters_sha256=sha(par),tables_sha256=sha(tables),loaded=control,group="0/0/1",
                heartbeat_times=[t for t,_ in rx],interval_ms=gaps,monotonic_ms=[int(ms) for _,ms in rx[1:]],
                scope="Relay commands, KNX nonresponse and post-start readback. No independent voltage measurement.")


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("run",type=Path)
    args=parser.parse_args()
    try:
        print(json.dumps(verify(args.run),indent=2))
    except (OSError, ValueError) as error:
        print(json.dumps(dict(status="UNVERIFIED",reason=str(error)),ensure_ascii=False))
        raise SystemExit(1)
