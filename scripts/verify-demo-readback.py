"""Validate each isolated bench demo from collected bus logs, MCU readbacks and generated signed-project artifacts."""
from pathlib import Path
import sys,hashlib,struct,json,csv,binascii,re
def check(ok,what):
    if not ok:raise ValueError(what)
def sha(b):return hashlib.sha256(b).hexdigest()
def verify(root,n,label,plan):
    folder=root/str(n);pr=json.loads((folder/'profile.json').read_text(encoding="utf-8-sig"));m=pr['mem']
    raw=(folder/(label+'-flash.bin')).read_bytes()
    ram=(folder/(label+'-ram.bin')).read_bytes()
    log=(folder/(label+'.log')).read_text(encoding='utf-8-sig',errors='replace')
    dst=folder/plan
    check(len(raw)==131072 and len(ram)==2 and ram[0]==1,'RAM run state')
    check('DEMO_PASS '+str(n)+' '+plan in log and ' RUN 1' in log,'KNX run state')
    check(sha((root/f'read-{n}.bin').read_bytes())==pr['flash_sha256'],'original flash verification')
    ee=m['ee']-0x8000000;bank=m['eeprom']-0x8000000
    check(raw[ee+28:ee+33]==struct.pack('>HHB',823,n,0),'application ID')
    check(raw[bank:bank+2]==b'\x11\x01','individual address')
    check(list(struct.unpack_from('>IIII',raw,ee+4))==pr['pointers'],'table locations')
    crcs=[];lengths=[];hashes=[]
    for i in range(1,5):
        wanted=(dst/f'{i}.bin').read_bytes()
        a=bank+pr['offsets'][i-1];actual=raw[a:a+len(wanted)]
        check(wanted==actual,f'section {i} data differs')
        crc=binascii.crc_hqx(actual,0x1d0f)
        c=m['mcbs'][i-1]-0x8000000
        control=len(wanted).to_bytes(4,'big')+b'\0\xff'+crc.to_bytes(2,'big')
        check(raw[c:c+8]==control,'MCB control')
        check(('FINAL OBJECT %d state=1 mcb=%s'%(i,control.hex().upper())) in log,'state or CRC')
        crcs.append('%04X'%crc);lengths.append(len(wanted));hashes.append(sha(actual))
    par=actual
    table_count=int.from_bytes((dst/'3.bin').read_bytes()[:2],'big')
    check(lengths[2]==2+2*table_count,'COT size')
    check(lengths[3]==pr['parameter_size'],'PAR size')
    check(bank+pr["offsets"][3]+len(par)<=len(raw),"application tail")
    field_count=0
    audit=[]
    with (dst/'fields.csv').open(encoding='utf-8-sig')as f:
        for item in csv.DictReader(f):
            pos=int(item['offset']);w=int(item['width']);bit=int(item['bit'])
            check(pos>=0 and pos+(w+7)//8<=len(par) and bit>=0,'mapping')
            width=(w+7)//8
            data=par[pos:pos+width]
            expected=item['value']
            if expected.lstrip('-').isdigit():
                got=(int.from_bytes(data,'big',signed=expected.startswith('-')) if w%8==0 else
                     (int.from_bytes(data,'big')>>(width*8-w-bit))&((1<<w)-1))
                ok=int(expected)==got
            else:
                got=data.rstrip(b'\x00').decode('utf-8')
                ok=expected==got
            check(ok,'field '+item['scope']+' '+item['id'])
            field_count+=1
            audit.append([item['scope'],item['id'],item['name'],pos,bit,w,expected,got,data.hex().upper(),'PASS'])
    with (folder/(label+'-fields.csv')).open('w',encoding='utf-8-sig',newline='') as f:
        w=csv.writer(f);w.writerow(['Scope','ID','Field','Offset','Bit','Width','Expected','Actual','Hex','Result']);w.writerows(audit)
    check(table_count==(pr['capacity']-48 if n in (155,157,158,159) else pr['capacity'])+({ 'default':0, 'custom':6, 'max':48}[plan] if n in (155,157,158,159) else 0),'COT plan length')
    if plan=='default':
        check(lengths[0]==lengths[1]==2 and (dst/'1.bin').read_bytes()==(dst/'2.bin').read_bytes()==b'\0\0','unexpected links')
    else:
        obj=44 if n==166 else 1
        check((dst/'1.bin').read_bytes()==struct.pack('>HH',1,obj) and
              (dst/'2.bin').read_bytes()==struct.pack('>HHH',1,1,obj) and
              (dst/'3.bin').read_bytes()[obj*2]&4,'link check')
    result=dict(app=pr['application'],order=pr['order'],number=n,label=label,plan=plan,fields=field_count,
        cot_count=table_count,lengths=lengths,crc=crcs,segments_sha256=hashes,loaded=[1]*4,running=ram[0],
        flash_matches=True,knx_checked=True,reset_warning='negative confirmation' in log,usb_warning='verify write failed' in log)
    (folder/(label+'-check.json')).write_text(json.dumps(result,indent=2),encoding='utf-8')
    print(n,label,'PASS',table_count,lengths[3],field_count,','.join(crcs),'RAM+KNX=running')
    return result
if __name__=='__main__':verify(Path(sys.argv[1]),int(sys.argv[2]),sys.argv[3],sys.argv[4])
