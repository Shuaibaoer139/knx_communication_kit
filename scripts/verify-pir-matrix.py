"""Recheck a completed PIR trial from device readbacks and structured log lines (no USB)."""
import argparse
import binascii
import csv
from datetime import datetime, timezone, timedelta
from hashlib import sha256
from html import escape as esc
from pathlib import Path
import re

NAMES = ["variant-1", "variant-2", "variant-3", "variant-3-restore"]
TITLES = ["传感与存在检测", "夜间、照度与扩展功能", "切换为从机", "ETS 原配置恢复"]
OBJECTS = {1:"组地址表",2:"关联表",3:"通信对象表",4:"应用参数"}
TZ = timezone(timedelta(hours=8))

def check(ok, desc):
    if not ok:
        raise ValueError(desc)

def time_text(raw):
    return datetime.fromisoformat(raw.replace("Z","+00:00")).astimezone(TZ).strftime("%H:%M:%S.%f")[:-3]

def split_tables(data):
    parts={}
    for obj,stride in [(1,2),(2,4),(3,2)]:
        check(len(data)>=2,"Table header incomplete")
        length=2+stride*int.from_bytes(data[:2],"big")
        check(length<=len(data),"Invalid table length")
        parts[obj],data=data[:length],data[length:]
    check(not data,"Unexpected trailing table data")
    return parts

def field(data,row):
    pos,bit,width = [int(row[k]) for k in ("offset","bit","width")]
    n=(width+7)//8
    check(0<=pos and pos+n<=len(data) and 0<=bit<n*8 and width+bit<=n*8,"invalid offset")
    raw=int.from_bytes(data[pos:pos+n],"big")
    value=(raw>>(n*8-width-bit))&((1<<width)-1)
    if min(int(row["origin"]),int(row["planned"]))<0 and value>=1<<(width-1):value-=1<<width
    return value

def save_csv(out,filename,header,rows):
    with (out/filename).open("w",encoding="utf-8-sig",newline="") as f:
        w=csv.writer(f);w.writerow(header);w.writerows(rows)

def verify(root):
    cycles, transitions,fields, summary,proof = [],[],[],[],[]
    before=(root/"variant-1"/"original"/"parameters.bin").read_bytes()
    links=(root/"variant-1"/"original"/"bindings.bin").read_bytes()
    check(len(before)==4096,"baseline size")
    prev=(before,links)
    keys=set()
    for k,name in enumerate(NAMES,1):
        folder=root/name
        log=(root/(name+".log")).read_text(encoding="utf-8-sig",errors="replace")
        check("FULL_RELOAD_PASS" in log and "TIMING_PASS" in log and "MEMORY_AND_STATE_PASS" in log,name+" not passed")
        check((folder/"finished").read_text().startswith("VERIFIED "),name+" incomplete")
        originals=tuple((folder/"original"/x).read_bytes() for x in ["parameters.bin","bindings.bin"])
        check(originals==prev,name+" discontinuity before test")
        par=(folder/"target"/"parameters.bin").read_bytes()
        tbl=(folder/"target"/"bindings.bin").read_bytes()
        check(len(par)==4096,"parameter length")
        target=split_tables(tbl)
        target[4]=par
        reads=list(folder.glob("readback-*"))
        check(len(reads)==1,name+" ambiguous reads")
        read=reads[0]
        for obj in (4,3,2,1):
            val=(read/("object-%d.bin"%obj)).read_bytes()
            mcb=(read/("mcb-%d.bin"%obj)).read_bytes()
            check(val==target[obj],name+" read mismatch object "+str(obj))
            crc=binascii.crc_hqx(val,0x1d0f)
            check(mcb==len(val).to_bytes(4,"big")+b"\x00\xff"+crc.to_bytes(2,"big"),"MCB mismatch")
            prior=re.findall(r"(?m)^(\S+) BEFORE_UNLOAD %d (\d+)"%obj,log)
            states=re.findall(r"(?m)^(\S+) STATE %d (\d+)"%obj,log)
            check(len(prior)==1 and prior[0][1]=="1" and [s for _,s in states]==["0","2","2","1"],name+" load states")
            transitions.append([k,obj,OBJECTS[obj],time_text(prior[0][0]),time_text(states[0][0]),time_text(states[1][0]),
                                time_text(states[2][0]),time_text(states[3][0]),"1→0→2→2→1",len(val),"%04X"%crc,sha256(val).hexdigest()])
        check("REQUEST_APP_RESTART" in log and "RECONNECTED ALL_SEGMENTS_OK" in log,"reconnect missing")
        group="0/0/1" if k==4 else "0/0/2"
        goal=30 if k==4 else 15
        events=re.findall(r" RX (\S+) 1\.1\.1 -> (\S+) GroupValueWrite 00 81 interval_ms=(\d+)",log)
        check(len(events)>=3 and all(addr==group for _,addr,_ in events),"wrong group")
        gaps=[int(ms) for _,_,ms in events[-2:]]
        check(all(abs(ms-goal*1000)<=500 for ms in gaps),"wrong cycle")
        for i,(time,addr,ms) in enumerate(events):
            cycles.append([k,time_text(time),"1.1.1",addr,"GroupValueWrite","00 81",goal,ms if i else ""])
        records=[]
        if k<4:
            with (root/"plans"/(name+".csv")).open(encoding="utf-8-sig") as src:records=list(csv.DictReader(src))
            for row in records:
                val=field((read/"object-4.bin").read_bytes(),row)
                check(val==int(row["planned"]) and val!=int(row["origin"]) and field(before,row)==int(row["origin"]),row["key"])
                fields.append([k,row["key"],row["label"],"0x%04X"%(0x2298+int(row["offset"])),row["bit"],row["width"],
                              row["origin"],row["planned"],val,"一致"])
                keys.add(row["key"])
        summary.append((k,len(records),group,goal,*gaps))
        proof.append((k,sha256(par).hexdigest(),sha256(tbl).hexdigest()))
        prev=(par,tbl)
    check(prev==(before,links),"final configuration differs")
    check(len(keys)==50,"expected 50 distinct original fields")
    return summary,fields,transitions,cycles,proof

def table(columns,rows,extra=""):
    head="".join("<th>"+esc(str(c))+"</th>" for c in columns)
    body="".join("<tr>"+"".join("<td>"+esc(str(c))+"</td>" for c in row)+"</tr>" for row in rows)
    return '<div class="scroll"><table '+extra+'><thead><tr>'+head+"</tr></thead><tbody>"+body+"</tbody></table></div>"

def generate(root,out):
    result,rows,states,cycles,hashes=verify(root)
    out.mkdir(exist_ok=True,parents=True)
    fieldcols=["组","参数","名称","地址","位偏移","位宽","原始编码","计划编码","重启后回读","结果"]
    statecols=["组","对象","存储段","卸载前","已卸载","开始加载","分配完成","已加载","状态序列","字节","CRC","SHA-256"]
    cyclecols=["组","上海时间","源","组地址","服务","APDU","目标秒数","间隔 ms"]
    save_csv(out,"PIR-fields.csv",fieldcols,rows)
    save_csv(out,"PIR-load-states.csv",statecols,states)
    save_csv(out,"PIR-telegrams.csv",cyclecols,cycles)
    summary=[[TITLES[k-1],n if k<4 else "恢复",ga,str(goal)+" s","%.3f s"%(a/1000),"%.3f s"%(b/1000),"通过"] for k,n,ga,goal,a,b in result]
    report="""<!doctype html><html lang="zh-CN"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>PIR 参数回归验收</title><style>
*{box-sizing:border-box}body{margin:auto;max-width:1140px;padding:36px 25px 70px;font:15px/1.7 'Microsoft YaHei UI',sans-serif;color:#152e3c;background:#fbfcfc}
header{border-top:5px solid #006d6c;padding-top:18px}header small{color:#006d6c;font-weight:700;letter-spacing:1px}
h1{font-size:32px;line-height:1.3;margin:10px 0}h2{font-size:21px;line-height:1.5;margin:34px 0 8px}
p{margin:6px 0 17px}code,td{font-variant-numeric:tabular-nums}code{overflow-wrap:anywhere}
.metrics{background:#123c48;color:white;display:grid;grid-template-columns:repeat(auto-fit,minmax(155px,1fr));gap:12px;padding:21px;margin:24px 0}.metrics b{display:block;font-size:28px;color:#9be4d3}.scroll{overflow:auto}table{border-collapse:collapse;width:100%;background:white;white-space:nowrap;font-size:14px}
td,th{padding:9px 11px;border-bottom:1px solid #d9e3e5;text-align:left}th{background:#e9f1f1;color:#1b535a}#fields td:nth-child(3){white-space:normal;min-width:210px}#fields td:last-child{color:#00705b}input,select{font:inherit;padding:4px 12px;border:1px solid #bbced0;background:white;margin:0 8px 15px 0;max-width:100%}summary{cursor:pointer;color:#006d6c;font-weight:bold;margin:18px 0}tr:hover{background:#eff9f5}
@media print{.scroll{overflow:visible}body{padding:0}td,th{padding:3px;font-size:10px}input,select{display:none}tr{break-inside:avoid}}
</style><header><small>KNX COMMUNICATION KIT　 /　 PIR　 /　 实机验收</small>
<h1>可写参数已逐项读回，样机恢复原配置</h1>
<p>MotionSensor-PIR　·　1.1.1　·　应用 0337 / 0081-00　·　DD0 07B0</p></header>
<div class="metrics"><div><b>50 / 50</b>原页面可写项</div><div><b>4 / 4</b>加载及重启复核</div><div><b>16 / 16</b>存储段 CRC 一致</div><div><b>30 秒</b>恢复后周期</div></div>
<p>原始配置有 52 个可见参数。P-353 是只读检测参考方式，P-504 是无设备存储映射的说明，两个项目均未写入。50 项是这次起始页面的可写范围；产品定义库有 1,148 项，含隐藏分支和重复模块。单项核验以重启后设备字节为准，功能层另核对 CO 1 的实际地址和发送周期。</p>
<h2>下载与报文验证</h2><p>前三组使用产品 XML 和本地改动，最后一组使用本地 ETS 工程记录恢复。周期项在每组复用，因此逐项表有 52 行记录。接收时间使用上海时区，时差使用单调时钟。</p>"""
    report+=table(["配置","原可写项改动","组地址","目标","间隔 1","间隔 2","结论"],summary)
    report+="""<h2>卸载、加载和重启</h2>
<p>每次先确认 4 个对象均已加载，再依次卸载。每行状态均为 1 → 0 → 2 → 2 → 1，表示已加载、已卸载、进入加载、分配后仍在加载、完成。没有清除物理地址，也没有做恢复出厂。此处是应用重启复核，未做断电循环。</p>"""
    report+=table(["组","段","已卸载","开始加载","分配完成","已加载","字节","CRC"],[[r[0],r[2],*r[4:8],r[9],r[10]] for r in states])
    report+='<details><summary>查看运行状态原始报文</summary>'+table(cyclecols,cycles)+'</details>'
    report+="""<h2>参数改动与实际编码</h2><p>原始编码来自起始配置，枚举编码可能与面板显示的工程值不同。位偏移从高位起算。可按参数名称或编号搜索。</p>
<input id="q" placeholder="例如 P-95、亮度、夜间" aria-label="查找参数"><select id="g" aria-label="选择组"><option value="">全部组</option><option value="1">第一组</option><option value="2">第二组</option><option value="3">第三组</option></select><span id="count"></span>"""
    report+=table(fieldcols,rows,'id="fields"')
    report+="<h2>恢复记录</h2><p>结束时参数区和三张表与试验前逐字节相等。原始与恢复后参数 SHA-256</p><code>"+hashes[-1][1]+"</code><p>原始与恢复后三表 SHA-256</p><code>"+hashes[-1][2]+"</code>"
    report+="""<p>USB 本地初始化出现校验提示，重启服务可能有负确认。判定以重连读取、实际 CRC、应用运行状态和总线报文为依据。温湿度、照度、人体检测和控制输出没有逐项施加物理激励。</p>
<script>
const q=document.querySelector('#q'),g=document.querySelector('#g');
function update(){let n=0;document.querySelectorAll('#fields tbody tr').forEach(r=>{r.hidden=!!((g.value&&r.cells[0].textContent!==g.value)||!r.textContent.toLowerCase().includes(q.value.trim().toLowerCase()));if(!r.hidden)n++});document.querySelector('#count').textContent=n+' 条记录'}
q.oninput=g.onchange=update;update();
</script></html>"""
    (out/"PIR-report.html").write_text(report,encoding="utf-8")
    print("50 unique fields, 16 verified segments, 4 complete cycles, original baseline restored")

if __name__=="__main__":
    cli=argparse.ArgumentParser()
    cli.add_argument("run",type=Path);cli.add_argument("output",type=Path)
    args=cli.parse_args()
    generate(args.run,args.output)
