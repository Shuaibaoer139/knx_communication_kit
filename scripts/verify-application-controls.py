"""Verify archived evidence independently of the Java state machine. No hardware I/O."""
from pathlib import Path
from datetime import datetime
import argparse
import binascii
import hashlib
import re


def require(test,message):
    if not test:
        raise ValueError(message)


def capture(folder,name="original"):
    p=(folder/name/"parameters.bin").read_bytes()
    t=(folder/name/"bindings.bin").read_bytes()
    result={}
    for i,size in enumerate((2,4,2),1):
        end=2+int.from_bytes(t[:2],"big")*size
        require(end<=len(t),"table length")
        result[i]=t[:end]
        t=t[end:]
    require(not t and len(p)==4096,"unexpected configuration size")
    result[4]=p
    return result


def content(path):
    binary=path.read_bytes()
    return binary.decode("utf-16" if binary.startswith(b"\xff\xfe") else "utf-8-sig")


def check_readback(folder,prefix,expected):
    dirs=list(folder.glob(prefix+"-*"))
    require(len(dirs)==1,"proof count "+str(folder))
    for i,ref in expected.items():
        data=(dirs[0]/("object-%d.bin"%i)).read_bytes()
        mcb=(dirs[0]/("mcb-%d.bin"%i)).read_bytes()
        require(ref==data,"content mismatch "+str(i))
        require(mcb==len(data).to_bytes(4,"big")+b"\x00\xff"+binascii.crc_hqx(data,0x1d0f).to_bytes(2,"big"),"MCB "+str(i))


def intervals(log,goal):
    events=re.findall(r" RX (\S+) 1\.1\.1 -> 0/0/1 GroupValueWrite 00 81 interval_ms=(\d+)",log)
    require(len(events)>=3 and "TIMING_PASS" in log,"missing heartbeat")
    gaps=[]
    for (previous,_),(actual,ms) in zip(events[-3:-1],events[-2:]):
        seconds=(datetime.fromisoformat(actual.replace("Z","+00:00"))-datetime.fromisoformat(previous.replace("Z","+00:00"))).total_seconds()
        require(abs(seconds-int(ms)/1000)<.05 and abs(seconds-goal)<=.5,"interval")
        gaps.append(int(ms))
    return gaps


def verify(unload,partial):
    ul=content(unload/"unload.log")
    second=content(unload/"independent.log")
    proof=content(unload/"recover.log")
    original=capture(unload/"test")
    require("UNLOAD_PASS" in ul and "UNLOAD_RUN_STATE 0" in ul,"unload")
    require("RECOVERY_PASS" in proof and "RECONNECTED ALL_SEGMENTS_OK" in proof,"restore")
    require(content(unload/"test"/"finished").strip()=="RECOVERED","restore marker")
    for i in range(1,5):
        require("BEFORE_UNLOAD %d 1"%i in ul and "STATE %d 0"%i in ul,"unload "+str(i))
        require(len(re.findall(r" INDEPENDENT_STATE %d 0\b"%i,second))==2,"independent recheck")
    require(second.count("INDEPENDENT_RUN 0")==2,"run state")
    start=re.search(r"(\S+) WAIT_HEARTBEAT 40",second)
    end=re.search(r"(\S+) NO_HEARTBEAT_40S",second)
    require(start and end and (datetime.fromisoformat(end[1])-datetime.fromisoformat(start[1])).total_seconds()>=40,"no silence proof")
    check_readback(unload/"test","restored",original)
    print("UNLOAD_RESTORE_PASS",intervals(proof,30))
    previous=original
    for name,goal in [("test",15),("restore",30)]:
        log=content(partial/(name+".log"))
        session=partial/name
        require(previous==capture(session),"stale trial")
        expected=capture(session,"target")
        require("PARTIAL_DOWNLOAD_PASS" in log and "RECONNECTED ALL_SEGMENTS_OK" in log,"partial proof")
        require(content(session/"finished").startswith("VERIFIED "),"completion marker")
        require(re.findall(r" PARTIAL_WRITE (\d+) offset=(\d+) bytes=(\d+)",log)==[("4","1","1")],"wrong write scope")
        require(re.findall(r" STATE (\d+) (\d+)",log)==[("4","0"),("4","2"),("4","2"),("4","1")],"wrong state trace")
        require(previous[4][1]!=expected[4][1] and expected[4][1]==goal,"target value")
        require(previous[4][:1]+previous[4][2:]==expected[4][:1]+expected[4][2:],"neighbor changed")
        require(all(expected[i]==original[i] for i in (1,2,3)),"table changed")
        check_readback(session,"readback",expected)
        print("PARTIAL_PASS",name,goal,intervals(log,goal),"%04X"%binascii.crc_hqx(expected[4],0x1d0f))
        previous=expected
    require(previous==original,"final state")
    print("RESTORED",hashlib.sha256(original[4]).hexdigest(),hashlib.sha256(original[1]+original[2]+original[3]).hexdigest())


if __name__=="__main__":
    p=argparse.ArgumentParser()
    p.add_argument("unload",type=Path)
    p.add_argument("partial",type=Path)
    args=p.parse_args()
    verify(args.unload,args.partial)
