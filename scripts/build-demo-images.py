"""Generate bench images from the signed PIR bench projects. No USB access."""
from pathlib import Path
from collections import defaultdict,Counter
import sys,json,hashlib,struct,zipfile,base64,re,csv,binascii,math
from lxml import etree as ET
from elftools.elf.elffile import ELFFile

secure_models={222,223,93,157,155}
profiles = {
224:('SwitchActuator-ARED-NonSecure/3F-0060','M-0337_A-00E0-00-D3D8','0000000060',2048,117,400,400),
225:('SwitchActuator-ARED-NonSecure','M-0337_A-00E1-00-02F4','0000000061',2048,219,400,400),
222:('SwitchActuator-ARED-Secure/3F-0060','M-0337_A-00DE-00-F40E','0000000060',2048,117,400,400),
223:('SwitchActuator-ARED-Secure','M-0337_A-00DF-00-578D','0000000061',2048,219,400,400),
93:('Gateway-BTPG-Secure','M-0337_A-005D-00-89BD','0000000070',27648,2049,4000,4000),
157:('Gateway-DALI2-Secure/1F-0080','M-0337_A-009D-00-AC96','0000000080',6144,1902,2500,2500),
155:('Gateway-DALI2-Secure','M-0337_A-009B-00-E35C','0000000081',11264,3803,4500,4500),
166:('Timer-BATM82','M-0337_A-00A6-00-C7AC','0000000050',4096,227,253,253),
94:('Gateway-BTPG-NonSecure','M-0337_A-005E-00-0330','0000000070',27648,2049,4000,4000),
159:('Gateway-DALI2-NonSecure/1F-0080','M-0337_A-009F-00-84F1','0000000080',6144,1902,2500,2500),
158:('Gateway-DALI2-NonSecure','M-0337_A-009E-00-65BF','0000000081',11264,3803,4500,4500)}
def check(ok,msg):
    if not ok:raise ValueError(msg)
def sha(b):return hashlib.sha256(b).hexdigest()
def crc(b):return '%04X'%binascii.crc_hqx(b,0x1d0f)
def local(e):return ET.QName(e).localname
def expand(path):
    image=bytearray(b'\xff'*131072)
    used=bytearray(len(image))
    high=0;last=0;done=False
    for row in path.read_text(encoding='ascii').strip().splitlines():
        check(not done and row.startswith(':'),'HEX structure')
        raw=bytes.fromhex(row[1:])
        check(len(raw)==raw[0]+5 and not sum(raw)%256,'HEX checksum')
        off=int.from_bytes(raw[1:3],'big'); kind=raw[3]; data=raw[4:-1]
        if kind==4:high=int.from_bytes(data,'big')<<16
        elif kind==2:high=int.from_bytes(data,'big')<<4
        elif kind==0:
            pos=high+off-0x08000000;end=pos+len(data)
            check(0<=pos and end<=len(image) and not any(used[pos:end]),'HEX outside main flash or overlapping')
            image[pos:end]=data;used[pos:end]=b'\x01'*len(data)
            last=max(last,end)
        elif kind==1:done=True
        elif kind not in (3,5):raise ValueError('HEX record type')
    sp,reset=struct.unpack_from('<II',image)
    check(done and 0x20000000<=sp<=0x20009000 and 0x08000001<=reset<0x08020000,'vector table')
    return bytes(image),last,sum(used)

def prepare(p,number,folder):
    name,app_id,order,size,objects,ga,assoc=profiles[number]
    verified=json.loads((p/'verified.json').read_text(encoding='utf-8-sig'))
    proj,=p.glob('*.knxproj')
    elf,=(p/'demo/build/Debug').glob('*.elf')
    hx=elf.with_suffix('.hex')
    check(sha(hx.read_bytes())==verified['hex_sha256'] and sha(proj.read_bytes())==verified['project_sha256'],'signed pair hash')
    check(verified['app']==app_id and verified['order']==order,'incorrect application')
    with zipfile.ZipFile(proj) as z:
        raw=z.read('M-0337/'+app_id+'.xml')
        parser=ET.XMLParser(resolve_entities=False,load_dtd=False,no_network=True)
        app=ET.fromstring(raw,parser).find('.//{*}ApplicationProgram')
        check(app.get('Id')==app_id and int(app.get('ApplicationNumber'))==number and int(app.get('ApplicationVersion'))==0 and app.get('MaskVersion')=='MV-07B0','application mismatch')
        secure=number in secure_models
        check(bool(verified.get('secure'))==secure and app.get('IsSecureEnabled','false')==str(secure).lower() and app.get('LoadProcedureStyle')=='MergedProcedure','not applicable')
        instance=ET.fromstring(z.read('P-0001/0.xml'),parser).find('.//{*}DeviceInstance')
        check(instance.get('Hardware2ProgramRefId').endswith(app_id.split('_A-')[-1]) and len(instance)==int(secure),'unexpected overrides')
        if secure:
            child=instance[0]
            check(local(child)=='Security' and not child.attrib and not len(child) and not (child.text or '').strip(),'nonempty security settings')
    segment=app.find('.//{*}RelativeSegment')
    check(int(segment.get('Size'))==size and segment.get('LoadStateMachine')=='4','segment')
    initial=base64.b64decode(segment.findtext('{*}Data'))
    check(len(initial)==size,'initial image length')
    flash,last,written=expand(hx)
    print(number,'firmware',last,written,sha(flash[:last]),'expected',verified['expanded_hex_sha256'],flush=True)
    check(sha(flash[:last])==verified['expanded_hex_sha256'],'expanded flash')
    with elf.open('rb') as f:
        ef=ELFFile(f);symbols=ef.get_section_by_name('.symtab')
        def addr(key):
            s=symbols.get_symbol_by_name(key)[0]
            return s['st_value']
        def extract(key,n):
            i=addr(key)-0x08000000
            check(0<=i<len(flash)-n,'symbol')
            return flash[i:i+n]
        ee=extract('EEvariables',56)
        dev=extract('DM_deviceConst',22)
        offsets=[2,4+2*ga,6+2*ga+4*assoc,8+2*ga+4*assoc+2*objects]
        pointers=[4096+j for j in offsets]
        check(list(struct.unpack_from('>IIII',ee,4))==pointers and ee[28:33]==struct.pack('>HHB',823,number,0),'firmware mapping')
        check(dev[12:22].decode()==order and extract('DM_eeprom',2)==b'\x11\x01','order or address')
        check(extract('DM_eeprom',offsets[3]+size)[offsets[3]:]==initial,'firmware source differs')
        mem={'ram':addr('DM_sysRam'),'eeprom':addr('DM_eeprom'),'ee':addr('EEvariables'),
             'mcbs':[addr(n+'_mcbTableControl') for n in ['ADT','AST','COT','DM']]}
        for k in ['eeprom','ee']:
            check(0x8000000<=mem[k]<0x8020000,'invalid target')
    folder.mkdir(parents=True,exist_ok=True)
    (folder/'demo.bin').write_bytes(flash)
    meta=dict(number=number,secure=secure,application=app_id,order=order,parameter_size=size,capacity=objects,offsets=offsets,
              addresses=ga,associations=assoc,pointers=pointers,mem=mem,hex_sha256=sha(hx.read_bytes()),
              hex_bytes=written,project_sha256=sha(proj.read_bytes()),flash_sha256=sha(flash),application_sha256=sha(raw))
    (folder/'profile.json').write_text(json.dumps(meta,indent=2))
    return app,initial,meta

def active(v,expr):
    expr=expr.strip()
    if expr.startswith('>='):return v>=int(expr[2:])
    if expr.startswith('<='):return v<=int(expr[2:])
    if expr.startswith('>'):return v>int(expr[1:])
    if expr.startswith('<'):return v<int(expr[1:])
    return v in [int(x) for x in expr.split()]
sizes={'1 Bit':0,'2 Bit':1,'3 Bit':2,'4 Bit':3,'5 Bit':4,'6 Bit':5,'7 Bit':6,'1 Byte':7,'2 Bytes':8,'3 Bytes':9,'4 Bytes':10,'6 Bytes':11,'8 Bytes':12,'10 Bytes':13,'14 Bytes':14}
def compile_image(app,meta,initial,n,custom=False,sensors=0):
    n={93:94,157:159,155:158}.get(n,n)
    aid=app.get('Id')+'_'
    def index(tag):return {e.get('Id'):e for e in app.iter('{*}'+tag)}
    refs,types,params,alloc,defs,obs,orefs=map(index,['ParameterRef','ParameterType','Parameter','Allocator','ModuleDef','ComObject','ComObjectRef'])
    expected=bytearray(initial);used=bytearray(len(expected));co={};changes={};entries=[];spans={}
    if n in (158,159):changes[aid+('P-47' if n==159 else 'P-48')]=str(sensors)
    if custom:
        changes[aid+{166:'P-131',94:'P-1',159:'P-4',158:'P-4'}[n]]=str({166:7,94:9,159:7,158:7}[n])
    if custom and n in (158,159):changes[aid+'P-5']='30'
    def visit(md,name,base,span,arguments,parent):
        static=md.find('{*}Static')
        loc={p.get('Id'):p for p in static.iter('{*}Parameter')}
        vals=parent.copy()
        vals.update({k:changes.get(k,p.get('Value','')) for k,p in loc.items()})
        def pid(r):return refs[r].get('RefId')
        def val(r):return vals[pid(r)]
        active_refs=set();mods=[];obj=set(); permitted=None; shown=set()
        def walk(e):
            for c in e:
                if not isinstance(c.tag,str):continue
                tag=local(c)
                if tag=='choose':
                    if permitted is not None and c.get('ParamRefId') not in permitted:continue
                    v=int(val(c.get('ParamRefId')));matched=False
                    for w in c:
                        if local(w)!='when':continue
                        match=not matched if w.get('default')=='true' else active(v,w.get('test',''))
                        if match:matched=True;walk(w)
                elif tag=='ParameterRefRef':
                    r=c.get('RefId');shown.add(r);key=pid(r);active_refs.add(key)
                    if refs[r].get('Value') is not None and key not in changes:vals[key]=refs[r].get('Value')
                elif tag=='Assign':
                    k=pid(c.get('TargetParamRefRef'))
                    if k not in changes: vals[k]=val(c.get('SourceParamRefRef')) if c.get('SourceParamRefRef') else c.get('Value')
                elif tag=='ComObjectRefRef':obj.add(c.get('RefId'))
                elif tag=='Repeat':
                    for m in c.iter('{*}Module'):mods.append((m,int(val(c.get('ParameterRefId')))))
                elif tag=='Module':mods.append((c,1))
                else:walk(c)
        for _ in range(12):
            previous=vals.copy();active_refs.clear();mods.clear();obj.clear();shown.clear()
            walk(md.find('{*}Dynamic'))
            if previous==vals:break
        else:raise ValueError('unstable storage defaults')
        storage_refs=active_refs.copy();saved=vals.copy();saved_mods=mods.copy()
        for _ in range(12):
            previous=vals.copy();active_refs.clear();mods.clear();obj.clear();shown.clear()
            walk(md.find('{*}Dynamic'))
            if previous==vals and permitted==shown:break
            permitted=shown.copy()
        else:raise ValueError("unstable selections")
        vals=saved; active_refs=storage_refs;mods=saved_mods
        for key,p in loc.items():
            parentNode=p.getparent()
            union=local(parentNode)=='Union'
            m=(parentNode if union else p).find('{*}Memory')
            if m is None or (union and key not in active_refs):continue
            off=base+int(m.get('Offset','0'))+int(p.get('Offset','0'))
            bit=int(m.get('BitOffset','0'))+int(p.get('BitOffset','0'))
            tp=types[p.get('ParameterType')][0]; width=int(tp.get('SizeInBit','0'));v=vals[key]
            kind=local(tp)
            if kind=='TypeText':
                data=v.encode('utf8').ljust(width//8,b'\0')
            elif kind in ('TypeNumber','TypeRestriction','TypeTime'):
                data=int(v).to_bytes(max(1,width//8),'big',signed=tp.get('Type')=='signedInt')
            elif kind=='TypeFloat' and tp.get('Encoding')=='DPT 9':
                width=16;mant=round(float(v)*100);exp=0
                while mant>2047 or mant< -2048:mant=round(mant/2);exp+=1
                check(exp<16,'float range'); data=((0x8000 if mant<0 else 0)|(exp<<11)|(mant&2047)).to_bytes(2,'big')
            else:raise ValueError((key,kind,width,v))
            check(base<=off and off+len(data)<=base+span and off+len(data)<=len(expected),(key,off,base,span))
            if 0<width<8:
                shift=8-bit-width; mask=((1<<width)-1)<<shift
                check(data[0]<(1<<width) and not used[off]&mask,(key,off,width,bit,v,'overlap'))
                used[off]|=mask
                expected[off]=(expected[off]&~mask)|(data[0]<<shift)
            else:
                check(bit==0 and width==len(data)*8 and not any(used[off:off+len(data)]),(key,off,width,bit,v,'overlap'))
                used[off:off+len(data)]=bytes([255])*len(data)
                expected[off:off+len(data)]=data
            entries.append([name,key[len(aid):],off,bit,width,v,p.get('Name','')])
        for refid in sorted(obj):
            r=orefs[refid];o=obs[r.get('RefId')]
            def at(k):return r.get(k,o.get(k,''))
            nr=int(at("Number"))+arguments.get(at('BaseNumber'),0)
            flags={'Low':3,'Normal':1,'High':2,'System':0,'Alert':2,'':3}.get(at('Priority'),3)
            for k,byte in [('ReadFlag',8),('WriteFlag',16),('ReadOnInitFlag',32),('TransmitFlag',64),('UpdateFlag',128)]:
                if at(k)=='Enabled':flags|=byte
            code=sizes[at("ObjectSize")]
            if nr in co and co[nr][:2]!=(flags,code):raise ValueError(('duplicate',nr,refid,co[nr]))
            co[nr]=(flags,code,refid[len(aid):],at('DatapointType'))
        allocated={}
        for mod,count in mods:
            child=defs[mod.get('RefId')]
            args={arg.get('Id'):arg for arg in child.iter('{*}Argument')}
            limits={}
            for c in mod:
                if local(c)!='NumericArg':continue
                r=c.get('RefId');arg=args[r]
                if c.get('AllocatorRefId') is None:limits[r]=(int(c.get('Value')),0);continue
                key=c.get('AllocatorRefId')
                al=alloc[key];s=allocated.get(key,int(al.get('Start')));stride=int(arg.get('Allocates'))
                allocated[key]=s+stride*count
                check(s+stride*count<=int(al.get('maxInclusive'))+1,(arg.get('Name'),count))
                limits[r]=(s,stride)
                if arg.get("Name")=="ParamOffsBase":
                    param=r;alias=al.get('Name');instance=(s-int(al.get('Start')))//stride
            for j in range(count):
                local_args={k:x+y*j for k,(x,y) in limits.items()}
                visit(child,alias+'_'+str(instance+j+1),local_args[param],limits[param][1],local_args,vals)
    visit(app,'root',0,len(expected),{}, {})
    slots=meta['capacity']-(8-sensors)*6 if n in (158,159) else meta['capacity']
    check(co and min(co)>=1 and max(co)<=slots,(slots,max(co)))
    cot=bytearray(slots.to_bytes(2,'big')+bytes(slots*2))
    objNr=44 if n==166 else 1
    for nr,(flags,code,ref,dpt) in co.items():cot[2*nr:2*nr+2]=bytes([flags | (4 if custom and nr==objNr else 0),code])
    if custom:
        check(objNr in co,'test object disabled')
        ga=1 if n!=166 else 44
        adt=struct.pack('>HH',1,ga)
        ast=struct.pack('>HHH',1,1,objNr)
    else:adt=ast=b'\0\0'
    return [adt,ast,bytes(cot),bytes(expected)],entries,co

def generate(root,dest,n):
    folder=dest/str(n)
    app,initial,meta=prepare(root/profiles[n][0],n,folder)
    cases=[('default',False,0)]
    if n in (166,94,159,158):cases.append(('custom',True,1))
    if n in (159,158):cases.append(('max',True,8))
    for label,custom,count in cases:
        segments,fields,co=compile_image(app,meta,initial,n,custom,count)
        td=folder/label;td.mkdir(exist_ok=True)
        for j,b in enumerate(segments,1):(td/f'{j}.bin').write_bytes(b)
        with (td/'fields.csv').open('w',encoding='utf-8-sig',newline='') as f:
            w=csv.writer(f);w.writerow(['scope','id','offset','bit','width','value','name']);w.writerows(fields)
        with (td/'objects.csv').open('w',encoding='utf-8-sig',newline='') as f:
            w=csv.writer(f);w.writerow(['number','flags','type','ref','dpt']);w.writerows([k,*v] for k,v in sorted(co.items()))
        print(n,label,'fields',len(fields),'active CO',len(co),'slots',int.from_bytes(segments[2][:2],'big'),'CRC',[crc(b) for b in segments],'nonFF',sum(b!=255 for b in segments[3]),flush=True)

if __name__=='__main__':
    root=Path(sys.argv[1]);dest=Path(sys.argv[2]);dest.mkdir(parents=True,exist_ok=True)
    for n in list(map(int,sys.argv[3:])) or list(profiles):generate(root,dest,n)
