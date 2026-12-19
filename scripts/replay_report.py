"""Render a portable local report. All capture text is escaped before rendering."""
import html
import xml.etree.ElementTree as ET
from datetime import datetime
from pathlib import Path


def e(value):
    return html.escape(str(value),quote=True)


labels={"PASS":"通过","FAIL":"失败","ERROR":"证据不足","REGRESSION":"由通过变为失败","STILL_FAILED":"仍失败",
        "RECOVERED":"恢复通过","UNCHANGED":"结果相同","VALUES_CHANGED":"数值变化","TIMING_CHANGED":"时序变化",
        "NEW":"新增","EVIDENCE_ERROR":"证据不足","INCOMPARABLE":"规则或对象已变","":"未对比"}
steps={"complete":"完成","load":"载入文件","parse":"解析记录","sequence":"数值顺序","count":"报文数量",
       "contains":"必需值","alternates":"电平交替","time_windows":"响应窗口","interval_ms":"相邻报文间隔"}


def values(seq):
    seq=seq or []
    if not any(x is not None for x in seq):
        return "—"
    return " · ".join(e(x) for x in seq[:60])+(" …" if len(seq)>60 else "")


def show_version(version):
    if "application revision not recorded" in version:
        return "版本未知 · "+e(version.split(",")[0].replace("archive ",""))
    return e(version) or "版本未知"


def timing(row):
    if row.get("count") is None:return '<p>未能解析输入文件。</p>'
    if not row["count"]:return '<p>没有匹配的运行状态报文。</p>'
    seq=row["values"]
    times=row["times_ms"]
    rows=[]
    for i,(v,t) in enumerate(zip(seq,times)):
        gap=t-times[i-1] if i and t is not None and times[i-1] is not None else None
        rows.append(f'<tr><td>{i+1}</td><td>{e(v)}</td><td>{e(t) if t is not None else "未记录"}</td><td>{e(gap) if gap is not None else "—"}</td></tr>')
    return '<div class="frames"><table><thead><tr><th>序号</th><th>解码值</th><th>相对时间 / ms</th><th>间隔 / ms</th></tr></thead><tbody>'+"".join(rows)+'</tbody></table></div>'


def card(row):
    state=row["status"]
    old=row.get("before","")
    name={"pir":"PIR · 温控模式","switch":"12 路开关 · 通道 1","runtime":"PIR · 运行状态"}.get(row["type"],row["device"])
    step=steps.get(row["step"],row["step"])
    change=labels[row.get("change","")]
    summary=f'{row.get("count","—")} 帧'
    if row.get("window_ms"):summary+=f' / {row["window_ms"]/1000:.1f} 秒'
    before=""
    if old:
        tags=[]
        if row["condition_changed"]:tags.append("测试条件不同")
        if row["version_changed"]:tags.append("版本标注不同")
        if row["same_recording"]:tags.append("重用同一份记录")
        if tags:change+=" · "+" · ".join(tags)
        before=f"""<section><h3>上次记录</h3><p>{labels[old]} · {show_version(row["before_version"])} · {e(row.get("before_count") if row.get("before_count") is not None else "—")} 帧</p>
        <p>{e(row.get("before_condition",""))}</p><p>数值　{values(row["before_values"])}</p>
        <p>间隔（ms）　{values(row["before_intervals"])}</p></section>"""
    meta=[]
    if row.get("condition"):meta.append(row["condition"])
    if "responses" in row:meta.append(f'设备描述符响应 {row["responses"]}/{row["requests"]}')
    if row.get("capture_start"):meta.append(row["capture_start"])
    rules="".join(f'<p>{e(steps.get(key,key))}　{e(val)}</p>' for key,val in row.get("rules",{}).items()) if isinstance(row.get("rules"),dict) else ""
    reason=row.get("reason","")
    if reason.startswith("expected "):reason="期望 "+reason[9:]
    if row["type"]=="runtime" and row.get("count")==0:
        reason="完整跟踪窗口内没有收到符合源地址、组地址和载荷条件的运行状态报文。"
    source=row.get("source") or "未记录"
    if source=="not recorded":source="来源未记录"
    return f"""<details data-state="{e(state)}" {'open' if state!='PASS' else ''}>
    <summary><span><b>{e(name)}</b><small>{e(row['case'])}</small></span>
    <span>{e(row["ga"])}<small>{e(source)}</small></span>
    <span>{e(summary)}<small>{e(step)}</small></span>
    <span><strong class="{e(state)}">{labels[state]}</strong><small>{e(change)}</small></span></summary>
    <article>{('<div class="reason">'+e(reason)+'</div>') if reason else ''}
    <div class="columns">{before}<section><h3>本次记录</h3>
    <p>{show_version(row["version"])} · {"已核对应用编号" if row.get("version_verified") else "未核对应用版本"}</p>
    <p>{e(" · ".join(meta))}</p><p>数值　{values(row.get("values"))}</p>
    <p>间隔（ms）　{values(row.get("intervals_ms"))}</p></section>
    <section><h3>判定规则</h3>{rules}</section></div>{timing(row)}
    <footer>{e(row["id"])}　·　{e(row.get("capture",""))}<br>SHA-256　{e(row.get("sha256","—"))}</footer>
    </article></details>"""


def write_report(root,results,removed,skipped):
    counts={s:sum(r["status"]==s for r in results) for s in ("PASS","FAIL","ERROR")}
    template=Path(__file__).with_name("replay-template.html").read_text(encoding="utf-8")
    notes=[]
    if removed:notes.append("本轮队列已移除　"+", ".join(removed))
    if skipped:notes.append("本轮未执行　"+", ".join(skipped))
    metrics="".join(f'<button data-filter="{k}">{labels.get(k,"全部用例")} <b>{n}</b></button>' for k,n in {"all":len(results),**counts}.items())
    fields={"time":datetime.now().astimezone().strftime("%Y-%m-%d %H:%M:%S %z"),"metrics":metrics,
            "notes":"".join("<p>"+e(text)+"</p>" for text in notes),"cards":"".join(map(card,results))}
    for key,val in fields.items():
        template=template.replace("{{"+key+"}}",val)
    (root/"report.html").write_text(template,encoding="utf-8")
    # Compact display model for .NET Framework clients. Source records stay in results.json.
    index=ET.Element("Replay",skipped=str(len(skipped)),removed=str(len(removed)))
    for row in results:
        label={"pir":"PIR 温控","switch":"开关 · 通道 1","runtime":"PIR 运行状态"}.get(row["type"],row["device"])
        reason=row.get("reason","").replace("expected ","期望 ")
        if row["type"]=="runtime" and row.get("count")==0:
            reason="未收到目标运行报文。设备描述符响应 {}/{} 次。".format(row.get("responses"),row.get("requests"))
        item=ET.SubElement(index,"Case",id=row["id"],device=str(label),case=str(row["case"]),group=str(row["ga"]),
               status=row["status"],result=labels[row["status"]],step=steps.get(row["step"],row["step"]),
               count=str(row.get("count","—")),previous=labels[row.get("before","")],change=labels[row.get("change","")])
        details=["用例    "+row["id"]+"    ·    "+str(row.get("condition","")),
                 "版本    "+str(row["version"])+("    ·    已核对应用编号" if row.get("version_verified") else "    ·    未核对"),
                 "来源    "+str(row["capture"])+"    ·    "+str(row.get("source",""))]
        if reason:details.insert(0,reason)
        if "before" in row:
            details.append("对照    {}    ·    {} 帧    ·    间隔 {} ms".format(row["before_version"],row["before_count"],row["before_intervals"] or "—"))
            if row.get("same_recording"):details.append("两次使用相同记录。")
            if row.get("condition_changed"):details.append("两次测试条件不同，不能据此归因于版本。")
        details.append("本次    数值 {}    ·    间隔 {} ms".format(row.get("values",[])[:40] or "—",row.get("intervals_ms",[])[:40] or "—"))
        item.text="\n".join(details)
    ET.ElementTree(index).write(root/"index.xml",encoding="utf-8",xml_declaration=True)
