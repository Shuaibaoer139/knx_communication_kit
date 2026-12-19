"""Distill the existing GA plan, checking each typed reference against the PIR product."""
import argparse
from collections import Counter,defaultdict
from pathlib import Path
import re
from xml.etree import ElementTree as ET
from zipfile import ZipFile


def generate(project,output,source):
    app_id="M-0337_A-0081-00-5D55"
    with ZipFile(project) as z:
        db=ET.fromstring(z.read(f"M-0337/{app_id}.xml"))
    for e in db.iter():e.tag=e.tag.split("}")[-1]
    app=db.find(".//ApplicationProgram")
    index={e.get("Id"):e for e in app.iter() if "Id" in e.attrib}
    bases=defaultdict(list)
    for mod in app.find("Dynamic").iter("Module"):
        bases[mod.get("RefId")].append(int(next(x.get("Value") for x in mod if x.get("RefId").endswith("_A-2"))))
    root=ET.Element("Bindings",app="M-0337_A-0081-00")
    folders={}
    rows=[]
    for group in ET.parse(source).getroot():
        for item in group:
            _,label,ref,*_=item.get("Description").split(" | ")
            rid=ref.replace("M-0337_A-0081-00-3121",app_id)
            entry=index[rid]
            co=index[entry.get("RefId")]
            attrs={**co.attrib,**entry.attrib}
            n=int(co.get("Number"))
            if not label.startswith(f"CO {n} ") or attrs["DatapointType"]!=item.get("DPTs"):
                raise ValueError("reference mismatch "+rid)
            module=rid.split("_O-")[0]
            number=n+(bases[module][0] if module in bases else 0)
            size,unit=attrs["ObjectSize"].split()
            bits=int(size)*(8 if unit.startswith("Byte") else 1)
            dpt=re.sub(r"^DPST-(\d+)-(\d+)$",lambda m:f"{m[1]}.{int(m[2]):03d}",attrs["DatapointType"])
            folder=group.get("Name")
            if module in bases:folder=index[module].get("Name")
            rows.append((folder,(number,dpt,bits),label.split(" ",2)[2],item.get("Address"),rid,module))
    counts=Counter(key for _,key,*_ in rows)
    used=set()
    for folder,key,name,ga,rid,module in sorted(rows,key=lambda r:(r[0] in ("Logic","Scene Group"),r[0]=="Scene Group",r[1][0])):
        number,dpt,bits=key
        if folder not in folders:
            node=ET.SubElement(root,"Folder",name={"Logic":"逻辑","Scene Group":"场景"}.get(folder,folder))
            folders[folder]=node
            if module in bases:
                b=bases[module]
                if b!=list(range(b[0],b[-1]+1,b[1]-b[0])):raise ValueError("irregular offsets")
                node.attrib.update(instances=str(len(b)),coStep=str(b[1]-b[0]),addressStep="256")
        kind=dict(id=str(number),dpt=dpt,bits=str(bits))
        if counts[key]>1:kind["ref"]=rid.split("_R-")[-1]
        ET.SubElement(folders[folder],"CO",**kind,address=ga,name=name)
        a,b,c=map(int,ga.split("/"))
        for j in range(len(bases[module]) if module in bases else 1):
            address=a*2048+b*256+c+j*256
            if address in used or not 0<address<=65535:raise ValueError(ga)
            used.add(address)
    if set(x[4] for x in rows)!={e.get("Id") for e in app.iter("ComObjectRef")}:
        raise ValueError("incomplete PIR reference list")
    ET.indent(root,space="  ")
    ET.ElementTree(root).write(output,encoding="utf-8",xml_declaration=True)
    print("XML rows",len(rows),"resolved addresses",len(used))


if __name__=="__main__":
    cli=argparse.ArgumentParser()
    cli.add_argument("project",type=Path)
    cli.add_argument("output",type=Path)
    cli.add_argument("--source",type=Path,default=Path(__file__).resolve().parents[1]/"profiles"/"MotionSensor-PIR_GA.ets-import.zh-CN.xml")
    args=cli.parse_args()
    generate(args.project,args.output,args.source)
