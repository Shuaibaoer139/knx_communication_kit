"""Independent audit for the single-device 31C5 EITT fixture. Offline, no project edits."""
from collections import Counter,defaultdict
import argparse
import csv
from pathlib import Path
from xml.etree import ElementTree as ET
from zipfile import ZipFile

APP="M-0337_A-0001-01-31C5"


def require(ok,reason):
    if not ok:raise ValueError(reason)


def parse(z,name):
    require(z.getinfo(name).file_size<32*1024*1024,"size")
    root=ET.fromstring(z.read(name))
    for element in root.iter():element.tag=element.tag.split("}")[-1]
    return root


def matches(raw,rule):
    value=int(raw)
    if rule.isdigit():return int(rule)==value
    if rule=="!=0":return value!=0
    if rule==">=1":return value>=1
    if rule=="<=2":return value<=2
    if rule=="=2":return value==2
    raise ValueError(rule)


def address(n):
    return f"{n>>11}/{(n>>8)&7}/{n&255}"


def audit(project,xml,output):
    with ZipFile(project) as z:
        app=parse(z,"M-0337/"+APP+".xml")
        p=parse(z,"P-0001/0.xml")
    device,=p.iter("DeviceInstance")
    params={e.get("RefId"):e.get("Value") for e in device.iter("ParameterInstanceRef") if "Value" in e.attrib}
    groups={e.get("Id").split("_")[-1]:e for e in p.iter("GroupAddress")}
    links={APP+"_"+e.get("RefId"):e.get("Links").split() for e in device.iter("ComObjectInstanceRef") if e.get("Links")}
    defs={e.get("Id"):e for e in app.iter() if "Id" in e.attrib}
    def value(k):
        ref=defs[k]
        return params.get(k,ref.get("Value",defs[ref.get("RefId")].get("Value")))
    def visit(e,reason=""):
        if e.get("Access")=="None" and not reason:reason="Access=None"
        if e.tag=="ParameterRefRef" and not reason:fields.add(e.get("RefId"))
        if e.tag=="ComObjectRefRef":paths[e.get("RefId")].append(reason)
        if e.tag=="choose":
            k=e.get("ParamRefId")
            raw=value(k)
            label=k.removeprefix(APP+"_").split("_R-")[0]
            if visible is not None and k not in visible and not reason:reason=label+" 未显示"
            matched=False
            for w in e:
                require(w.tag=="when","unsupported branch")
                rule=w.get("test","")
                default=w.get("default")=="true"
                take=not matched if default else matches(raw,rule)
                matched|=take
                why="其他分支已匹配" if default else "分支要求 "+rule
                visit(w,reason or ("" if take else f"{label} 实值 {raw}，{why}"))
        else:
            for c in e:visit(c,reason)
    visible=None
    for _ in range(16):
        fields=set()
        paths=defaultdict(list)
        visit(app.find(".//Dynamic"))
        if visible==fields:break
        visible=fields
    else:raise ValueError("unresolved field set")
    rows=[]
    expected=Counter()
    active=set()
    for rid,keys in links.items():
        require(rid in paths,rid)
        enabled="" in paths[rid]
        if enabled:active.add(rid)
        ref=defs[rid]
        attrs={**defs[ref.get("RefId")].attrib,**ref.attrib}
        flags=3
        for bit,key in enumerate(("Communication","Read","Write","ReadOnInit","Transmit","Update"),2):
            if attrs.get(key+"Flag")=="Enabled":flags|=1<<bit
        _,major,minor=attrs["DatapointType"].split("-")
        dpt=f"{int(major)}.{int(minor):03d}"
        values=[""]
        if flags&20==20:
            if major=="1":values=["0","1"]
            elif dpt=="5.001":values=["0","50","100"]
            elif dpt=="20.102":values=["1","2","3","4"]
        for key in keys:
            ga=address(int(groups[key].get("Address")))
            require(groups[key].get("DatapointType",attrs["DatapointType"])==attrs["DatapointType"],rid+" DPT")
            if enabled:
                for val in values:expected[(rid,attrs["Number"],ga,dpt,str(flags),val,APP)]+=1
            rows.append([int(attrs["Number"]),attrs["Name"],ga,dpt,"启用" if enabled else "未启用",
                len(values) if enabled else 0,"" if enabled else " | ".join(dict.fromkeys(paths[rid])),rid])
    actual=Counter(tuple(e.get(k) for k in ("ref","co","address","dpt","flags","value","app")) for e in ET.parse(xml).getroot().findall("item"))
    require(actual==expected,f"extra {actual-expected}, missing {expected-actual}")
    require(len(links)==303 and len(active)==29 and actual.total()==45,"unexpected fixture")
    require(value(APP+"_P-34_R-34")=="1" and not any(k[2]=="0/1/1" for k in actual),"inactive CH1 status")
    output.parent.mkdir(exist_ok=True,parents=True)
    with output.open("w",encoding="utf-8-sig",newline="") as f:
        writer=csv.writer(f)
        writer.writerow(["对象编号","工程名称","组地址","DPT","当前状态","快捷项数","排除条件","工程引用"])
        writer.writerows(sorted(rows))
    print(f"SHORTCUT_AUDIT_PASS active={len(active)} inactive={len(links)-len(active)} generated={actual.total()}")


if __name__=="__main__":
    cli=argparse.ArgumentParser()
    cli.add_argument("project",type=Path)
    cli.add_argument("shortcuts",type=Path)
    cli.add_argument("output",type=Path)
    args=cli.parse_args()
    audit(args.project,args.shortcuts,args.output)
