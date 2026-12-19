"""Build a deterministic offline catalog. Does not open USB or include any MCU firmware."""
from pathlib import Path
from xml.etree import ElementTree as ET
import csv, json, hashlib, argparse, base64, zipfile, binascii, re


def check(ok, message):
    if not ok:
        raise ValueError(message)


def generate(images, output, backend):
    # The loader has an independent list of the exact tested byte streams.
    approved=dict(re.findall(r'Map\.entry\("(\d+/\w+)","([0-9A-F]{64})"\)',backend.read_text('utf-8')))
    catalog=ET.Element('DemoCatalog', version='1')
    names={166:'Timer 定时器',94:'RS485 / RS232 网关',159:'DALI-2 单路',158:'DALI-2 双路',
           224:'ARED 3 路 20A',225:'ARED 6 路 20A',222:'ARED 3 路 20A · Secure',223:'ARED 6 路 20A · Secure',
           93:'RS485 / RS232 网关 · Secure',157:'DALI-2 单路 · Secure',155:'DALI-2 双路 · Secure'}
    for code,label in names.items():
        root=images/str(code)
        meta=json.loads((root/'profile.json').read_text(encoding='utf-8-sig'))
        check(meta['number']==code and meta['application'].startswith('M-0337_A-%04X-00-'%code),'product id')
        product=ET.SubElement(catalog,'Product', number=str(code), label=label, application=meta['application'],
                              order=meta['order'], project=meta['project_sha256'], firmware=meta['hex_sha256'])
        for name in ('default','custom','max'):
            if f'{code}/{name}' not in approved:continue
            src=root/name
            segments=[(src/f'{i}.bin').read_bytes() for i in range(1,5)]
            key=f'{code}/{name}'
            digest=hashlib.sha256(b''.join(segments)).hexdigest().upper()
            check(approved.get(key)==digest,'unverified data '+key)
            plan=ET.SubElement(product,'Plan',id=name,digest=digest)
            for i,data in enumerate(segments,1):
                segment=ET.SubElement(plan,'Segment',index=str(i),pointer=str(meta['pointers'][i-1]),
                                      crc='%04X'%binascii.crc_hqx(data,0x1d0f))
                segment.text=base64.b64encode(data).decode('ascii')
            for file,tag in [('fields','Field'),('objects','Object')]:
                with (src/(file+'.csv')).open(encoding='utf-8-sig') as f:
                    for row in csv.DictReader(f):
                        ET.SubElement(plan,tag,**row)
    data=ET.tostring(catalog,encoding='utf-8',xml_declaration=True)
    output.parent.mkdir(parents=True,exist_ok=True)
    with zipfile.ZipFile(output,'w') as target:
        target.writestr(zipfile.ZipInfo('catalog.xml',(2026,1,1,0,0,0)),data,compress_type=zipfile.ZIP_DEFLATED)
    print('Catalog:',len(catalog.findall('.//Plan')),'plans;',len(data),'XML bytes;',hashlib.sha256(data).hexdigest().upper())


if __name__=='__main__':
    cli=argparse.ArgumentParser()
    cli.add_argument('images',type=Path)
    cli.add_argument('output',type=Path)
    args=cli.parse_args()
    generate(args.images,args.output,Path(__file__).resolve().parents[1]/'src/CalimeroGroupMonitor/DemoDatabaseLoad.java')
