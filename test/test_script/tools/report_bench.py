"""Summarize independently checked data. Never copy HEX, flash dumps or identity data."""
from pathlib import Path
import argparse, json, hashlib, re, zipfile

PRODUCTS = {
    166: 'Timer', 224:'ARED 3 路', 225:'ARED 6 路', 222:'ARED 3 路', 223:'ARED 6 路',
    94:'RS485/232', 93:'RS485/232', 159:'DALI-2 单路', 158:'DALI-2 双路',
    157:'DALI-2 单路', 155:'DALI-2 双路'
}
def sha(file):
    return hashlib.sha256(file.read_bytes()).hexdigest()
def require(test, detail):
    if not test:
        raise ValueError(detail)
def read(file):
    data=file.read_bytes()
    return data.decode('utf-16' if data.startswith((b'\xff\xfe',b'\xfe\xff')) else 'utf-8-sig')
def get(file):
    return json.loads(read(file))

def profile(root, n, ledger):
    folder=root/str(n)
    meta=get(folder/'profile.json')
    report=get(folder/'default-check.json')
    log=read(folder/'default.log')
    require(meta['number']==report['number']==n and meta['application']==report['app'], 'wrong pair')
    require(meta['secure']==(n in {222,223,93,157,155}), 'variant')
    require(sha(root/f'read-{n}.bin')==meta['flash_sha256']==sha(folder/'demo.bin'), 'firmware readback')
    require(report['flash_matches'] and report['knx_checked'] and report['loaded']==[1]*4 and report['running']==1, 'status')
    marker=['PROGRAM_CONFIRMED 1.1.1 automatic','PROGRAM_OFF 1.1.1',' EVENT object=', ' REQUEST_APP_RESTART',' FINAL OBJECT 1',' RUN 1',f'DEMO_PASS {n} default']
    positions=[log.index(m) for m in marker]
    require(positions==sorted(positions),'event order')
    require(f'IDENTITY 1.1.1 app={n} order={int(meta["order"])} DD0=07B0' in log,'identity')
    ms=int(re.findall(r'CASE_PASS '+str(n)+r' (\d+) ms',ledger)[-1])
    flash=(folder/'default-flash.bin').read_bytes()
    for i in range(4):
        data=(folder/'default'/f'{i+1}.bin').read_bytes()
        offset=meta['mem']['eeprom']-0x08000000+meta['offsets'][i]
        require(data==flash[offset:offset+len(data)] and hashlib.sha256(data).hexdigest()==report['segments_sha256'][i],'memory mismatch')
    return dict(report,project_sha256=meta['project_sha256'],hex_sha256=meta['hex_sha256'],
                secure=meta['secure'],ms=ms,programming='automatic',pointers=meta['pointers'])

def generate(root,pir,out):
    out.mkdir(exist_ok=True,parents=True)
    ledger='\n'.join(read(f) for f in sorted(root.glob('run-*.txt')))
    results=[]
    for n in PRODUCTS:
        try:
            results.append(profile(root,n,ledger))
        except (OSError,IndexError,ValueError) as why:
            print(n,'PENDING',why)
    print('Verified',len(results),'of',len(PRODUCTS))
    if len(results)!=len(PRODUCTS):
        return False
    backup=sha(root/'before-a.bin')
    require(backup==sha(root/'before-b.bin')==sha(root/'gate.bin')==sha(root/'read-pir.bin'),'restoration')
    log=read(root/'restore.log')
    require('PIR_RESTORE_AND_TIMING_PASS' in log and ' RUNNING_OK' in log,'restore runtime')
    periods=re.findall(r'interval_ms=(\d+)',log)[-2:]
    require(len(periods)==2 and all(abs(int(x)-30000)<=500 for x in periods),'heartbeat')
    runs=[]
    for case in ('C-FULL','C-PARTIAL','C-RESTORE','C-SAME'):
        d=sorted(pir.glob('*-'+case))[-1]
        row=get(d/'result.json')
        require(row['case']==case and row['result']=='TRANSFER_PASS','PIR receipt')
        text=read(d/'transfer.log')
        if case in ('C-PARTIAL','C-RESTORE'):
            require(' PARTIAL_BYTES 1' in text,'P-2 byte count')
        if case=='C-SAME':
            require(' EVENT ' not in text and 'REQUEST_APP_RESTART' not in text,'no-op was not empty')
        runs.append(row)
    require(runs[0]['receipt']==runs[2]['receipt']==runs[3]['receipt'].replace('NO_CHANGE','VERIFIED'),'PIR target')
    data=dict(demos=results,pir=runs,restore_sha256=backup,interval_ms=periods)
    (out/'bench-results.json').write_text(json.dumps(data,ensure_ascii=False,indent=2),encoding='utf8')
    lines=['# KNX 下载实测记录','',f'本次独立台架使用 STM32G070RB、J-Link 和 LHT 7660:0002，目标 1.1.1，工具 1.0.65。11 套签名工程的默认配置均通过。','',
           '每项先烧录对应 HEX 并逐字节核对，再通过 KNX 进入编程模式、确认唯一响应并退出。随后下载四段，软件重启后核对四段校验、关键字节和运行状态，并独立读取 Flash 与 RAM。用时从启动 KNX 下载进程至核验完成，不含烧录和 SWD 复核。','',
           '| 产品 | 应用 | 订单尾号 | 版本 | 参数字节 | 核对字段 | 对象表项数 | 秒 | 结果 |',
           '|---|---:|---|---|---:|---:|---:|---:|---|']
    for row in results:
        n=row['number']
        lines.append(f'| {PRODUCTS[n]} | {n} | {row["order"][-4:]} | {"Secure 台架" if row["secure"] else "非安全"} | {row["lengths"][3]} | {row["fields"]} | {row["cot_count"]} | {row["ms"]/1000:.1f} | 通过 |')
    if (root/'attempt-3'/'boot-155-2.log').exists():
        lines+=['','## 155 首次失败与修复','',
                '原版 155 连续三轮无法读取编程状态，未写入应用配置。烧录回读一致。两次启动采样均停在 SysTick 的栈检查循环，PC 为 0x08006870。旧标记地址 0x20003C00 位于 DM_ram 内，静态区结束于 0x20004930。根据链接脚本将 RAM 和栈设置为 36 KiB 与 2 KiB，新标记为 0x20008800。未关闭栈检查。签名工程与四段目标数据没有变化。修正后重新烧录，验证通过。','',
                '使用修正后的本机 155 固件。原版 HEX 保存在 demo/build/prior-155-16K-20261216。']
    warned=[str(r['number']) for r in results if r['reset_warning']]
    lines+=['','## PIR 与恢复','']
    for label,row in zip(('全部下载','P-2 从 30 秒改为 15 秒','P-2 恢复为 30 秒','无变更检查'),runs):
        lines.append(f'- {label}通过，用时 {row["elapsedMs"]/1000:.1f} 秒。')
    lines+=['',f'已恢复切换 Demo 前的 PIR 镜像。烧录回读与两份原件的 SHA-256 相同。重启后四段和运行状态通过，1.1.1 发往 0/0/1 的连续上报间隔为 {periods[0]} ms 和 {periods[1]} ms。','',
            '## 结果边界','',
            '应用 '+ '、'.join(warned)+' 的重启请求记录过负确认。重连后的设备读数及独立存储核验均通过。' if warned else '未记录重启负确认。','',
            'Secure 台架仅验证相应固件和工程的四段应用数据。未验证密钥配置、安全配对、业务功能、物理按键触点或硬断电保持。编程模式由程序自动置位并从总线确认。本次针对 11 项默认配置的实测不覆盖其他预设。']
    (out/'KNX-bench.md').write_text('\n'.join(lines)+'\n',encoding='utf8')
    with zipfile.ZipFile(out/'KNX-bench-evidence.zip','w',zipfile.ZIP_DEFLATED) as z:
        z.write(out/'KNX-bench.md','KNX-bench.md')
        z.write(out/'bench-results.json','bench-results.json')
        for n in PRODUCTS:
            base=root/str(n)
            z.write(base/'default-fields.csv',f'{n}/fields.csv')
            selected=[v for v in read(base/'default.log').splitlines() if re.match(r'^\d{4}-\d\d-\d\dT',v) or v.startswith('USB|SELECTED|')]
            z.writestr(f'{n}/transfer.log','\n'.join(selected)+'\n')
    return True

if __name__=='__main__':
    p=argparse.ArgumentParser()
    for arg in ('root','pir','out'):p.add_argument(arg,type=Path)
    args=p.parse_args()
    raise SystemExit(0 if generate(args.root,args.pir,args.out) else 1)
