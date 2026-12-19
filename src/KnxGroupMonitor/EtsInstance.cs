using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;

namespace KnxGroupMonitor
{
    // Read-only adapter for the local, unencrypted ETS6 XML layout observed in the PIR test project.
    internal static class EtsInstance
    {
        private static XmlDocument Open(string file)
        {
            var doc=new XmlDocument{ XmlResolver=null };
            using(var reader=XmlReader.Create(file,new XmlReaderSettings {DtdProcessing=DtdProcessing.Prohibit,
                XmlResolver=null,MaxCharactersInDocument=16000000}))doc.Load(reader);
            return doc;
        }

        private static IEnumerable<XmlElement> Nodes(XmlNode node,string name)
        { return node.SelectNodes(".//*[local-name()='"+name+"']").OfType<XmlElement>(); }

        private static string Ancestor(XmlNode node,string name)
        {
            for(XmlNode p=node.ParentNode;p!=null;p=p.ParentNode)
                if(p.LocalName==name)return ((XmlElement)p).GetAttribute("Address");
            return "";
        }

        internal static ProjectDevice Read(string directory,ApplicationSummary app,string address)
        {
            if(!app.Model.VerifiedSource || app.Id!="M-0337_A-0081-00-5D55")
                throw new InvalidDataException("本地 ETS 适配器仅支持已核对的 PIR 5D55 工程。");
            string projectId=Path.GetFileName(directory.TrimEnd(Path.DirectorySeparatorChar));
            if(!System.Text.RegularExpressions.Regex.IsMatch(projectId,"^P-[0-9A-Fa-f]{4}$"))
                throw new InvalidDataException("请选择 ETS6 的 P-xxxx 工程目录。");
            var meta=Open(Path.Combine(directory,"P"));
            if(meta.DocumentElement.GetAttribute("Id")!=projectId)throw new InvalidDataException("工程标识不匹配。");
            var data=new ProjectPart();
            foreach(var g in Nodes(Open(Path.Combine(directory,"G")),"GA"))
            {
                int n;
                if(!Int32.TryParse(g.GetAttribute("Address"),out n) || n<1 || n>65535)continue;
                string id=g.GetAttribute("Id");
                var group=new ProjectGroup{Address=n,Name=g.GetAttribute("Name"),Dpt=g.GetAttribute("DatapointType")};
                data.Groups[id]=group;
                int i=id.LastIndexOf("_GA-",StringComparison.Ordinal);
                if(i>=0)data.Groups[id.Substring(i+1)]=group;
            }
            ProjectDevice selected=null;
            foreach(var file in Directory.GetFiles(directory,projectId+"-*_A-*"))
            {
                if(Path.HasExtension(file))continue;
                foreach(var d in Nodes(Open(file),"DI"))
                {
                    string dest=Ancestor(d,"Area")+"."+Ancestor(d,"Line")+"."+d.GetAttribute("Address");
                    string hw=d.GetAttribute("Hardware2ProgramRefId");
                    if(dest!=address || !app.Model.HardwareIds.Contains(hw))continue;
                    if(selected!=null)throw new InvalidDataException("工程中存在多个相同地址和型号的实例。");
                    selected=new ProjectDevice{Part=data,Address=dest,Hardware=hw,Product=d.GetAttribute("ProductRefId"),
                        Id=d.GetAttribute("Id"),Store=projectId,Downloaded=d.GetAttribute("LastDownload")};
                    foreach(var pi in Nodes(d,"PI"))if(pi.HasAttribute("Value"))selected.Values[pi.GetAttribute("RefId")]=pi.GetAttribute("Value");
                    foreach(var ci in Nodes(d,"CI"))if(!String.IsNullOrEmpty(ci.GetAttribute("Links")))selected.Links[ci.GetAttribute("RefId")]=ci.GetAttribute("Links");
                    if(d.HasAttribute("LoadedImage"))Decode(d.GetAttribute("LoadedImage"),selected);
                }
            }
            if(selected==null)throw new InvalidDataException("没有与目标地址及当前硬件应用匹配的设备。");
            return selected;
        }

        // Restrict recognition to the observed pair of relative segments. Never replay an ETS image.
        private static void Decode(string encoded,ProjectDevice item)
        {
            if(encoded.Length>256000)return;
            try{
                using(var data=new MemoryStream(Convert.FromBase64String(encoded)))
                using(var deflate=new DeflateStream(data,CompressionMode.Decompress))
                using(var output=new MemoryStream())
                {
                    byte[] buf=new byte[4096];
                    int n;
                    while((n=deflate.Read(buf,0,buf.Length))>0){if(output.Length+n>65536)return;output.Write(buf,0,n);}
                    var bytes=output.ToArray();
                    if(bytes.Length<8 || BitConverter.ToInt32(bytes,0)!=65537 || BitConverter.ToInt32(bytes,4)!=2)return;
                    var chunks=new Dictionary<int,byte[]>();
                    int p=8;
                    for(int i=0;i<2;i++)
                    {
                        if(p+17>bytes.Length || BitConverter.ToInt32(bytes,p)!=12 || BitConverter.ToInt16(bytes,p+6)!=7 ||
                           BitConverter.ToInt32(bytes,p+8)!=0 || bytes[p+16]!=3)return;
                        int index=BitConverter.ToInt16(bytes,p+4),size=BitConverter.ToInt32(bytes,p+12);
                        if((index!=3 && index!=4) || size<=0 || size>4096 || p+17+2*size>bytes.Length || chunks.ContainsKey(index))return;
                        byte[] chunk=new byte[size]; Buffer.BlockCopy(bytes,p+17,chunk,0,size); chunks[index]=chunk;
                        p+=17+2*size;
                    }
                    if(p==bytes.Length && chunks.ContainsKey(3) && chunks.ContainsKey(4))
                    { item.CotImage=chunks[3];item.ParamImage=chunks[4]; }
                }
            }catch(FormatException){}catch(InvalidDataException){}
        }
        internal static string Compare(byte[] record,byte[] actual)
        {
            if(record==null || actual==null || actual.Length<record.Length)return "无可比记录";
            int wrong=0; var first=new List<string>();
            for(int i=0;i<record.Length;i++)if(record[i]!=actual[i]){
                wrong++;
                if(first.Count<8)first.Add("+"+i+" "+record[i].ToString("X2")+"→"+actual[i].ToString("X2"));
            }
            return record.Length+" 字节，"+(wrong==0?"全部一致":wrong+" 字节不同    "+String.Join("  ",first));
        }
    }
}
