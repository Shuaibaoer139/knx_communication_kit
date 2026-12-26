using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;

namespace KnxGroupMonitor
{
    internal sealed partial class DynamicModel
    {
        internal Dictionary<string,string> WorkspaceValues=new Dictionary<string,string>();
        internal readonly Dictionary<int,GroupObject> PreviouslyVisible=new Dictionary<int,GroupObject>();
        internal bool InBase(string id){return baselineFields!=null && baselineFields.Contains(id);}
        internal Dictionary<string,string> UndoSnapshot;
        internal void RestoreDraft(Dictionary<string,string> earlier)
        {
            Draft.Clear();
            foreach(var p in earlier)Draft[p.Key]=p.Value;
            Unsaved=true;
        }
    }

    internal sealed partial class PackageSummary
    {
        internal string FilePath;

        private static byte[] ArchiveBytes(ZipArchiveEntry e,long limit)
        {
            if(e==null || e.Length<1 || e.Length>limit)throw new InvalidDataException("缺少工程数据或文件过大。");
            byte[] b=new byte[(int)e.Length];
            using(var input=e.Open())
            {
                int at=0;
                while(at<b.Length)
                {
                    int n=input.Read(b,at,b.Length-at);
                    if(n==0)throw new InvalidDataException("工程条目不完整。");
                    at+=n;
                }
                if(input.ReadByte()!=-1)throw new InvalidDataException("工程条目长度错误。");
            }
            return b;
        }

        private static void AddEntry(ZipArchive archive,string name,byte[] bytes)
        {
            using(var stream=archive.CreateEntry(name,CompressionLevel.Optimal).Open())
                stream.Write(bytes,0,bytes.Length);
        }

        private static void Map(XmlWriter w, string entry, string id,string value)
        {
            w.WriteStartElement(entry);
            w.WriteAttributeString("id",id);
            w.WriteAttributeString("value",value);
            w.WriteEndElement();
        }

        // Persist the selected application only. Never copy the ETS project store, unrelated devices or credentials.
        internal static void SaveWorkspace(string file,ApplicationSummary app,string address,byte[] onlineTables)
        {
            if(!file.EndsWith(".knxwork",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请选择 .knxwork 文件。");
            byte[] application=null,master=null;
            var m=app.Model;
            using(var input=File.OpenRead(app.SourceFile))
            {
                if(Path.GetExtension(app.SourceFile).Equals(".mtxml",StringComparison.OrdinalIgnoreCase))
                {
                    if(input.Length>Limit)throw new InvalidDataException("应用过大。");
                    using(var copy=new MemoryStream()){input.CopyTo(copy);application=copy.ToArray();}
                }
                else using(var lib=new ZipArchive(input,ZipArchiveMode.Read))
                {
                    if(lib.Entries.Count>4096)throw new InvalidDataException("工程过大。");
                    foreach(var entry in lib.Entries)
                    {
                        string n=entry.FullName.ToUpperInvariant();
                        if(n=="KNX_MASTER.XML")master=ArchiveBytes(entry,Limit);
                        if(n=="APPLICATION.XML" || (n.Contains("_A-") && n.EndsWith(".XML")))
                        {
                            byte[] b=ArchiveBytes(entry,Limit);
                            if(ApplicationImage.Digest(b).Equals(m.SourceHash,StringComparison.OrdinalIgnoreCase))application=b;
                        }
                    }
                }
            }
            if(application==null || !ApplicationImage.Digest(application).Equals(m.SourceHash,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("源文件已变化，请重新载入。");
            byte[] description;
            using(var data=new MemoryStream())
            {
                using(var w=XmlWriter.Create(data,new XmlWriterSettings{Encoding=new UTF8Encoding(false),Indent=true}))
                {
                    w.WriteStartElement("KnxWorkspace");
                    w.WriteAttributeString("format","1");w.WriteAttributeString("application",app.Id);
                    w.WriteAttributeString("hash",m.SourceHash);w.WriteAttributeString("mask",app.Mask);
                    w.WriteAttributeString("address",m.Project!=null && !String.IsNullOrEmpty(m.Project.Address) ? m.Project.Address:address);
                    foreach(string id in m.HardwareIds)Map(w,"Hardware",id,"");
                    var values=new Dictionary<string,string>(m.WorkspaceValues);
                    if(m.Project!=null)foreach(var pair in m.Project.Values)values[pair.Key]=pair.Value;
                    foreach(var f in m.Fields)if(m.InBase(f.Id)){
                        if(f.Live!=null)values[f.Id]=f.Live;
                        else if(m.Downloaded!=null && f.Location!=null)values[f.Id]=f.Original;
                    }
                    if(onlineTables==null && m.Downloaded!=null)onlineTables=m.Downloaded.Tables;
                    foreach(var pair in values)Map(w,"Base",pair.Key,pair.Value);
                    foreach(var pair in m.Draft)Map(w,"Change",pair.Key,pair.Value);
                    var issues=new List<string>();
                    var links=m.StagedLinks??(onlineTables==null?m.ProjectBindings(issues):BindingTables.Parse(onlineTables).Links);
                    if(issues.Count!=0)throw new InvalidDataException(issues[0]);
                    var active=new HashSet<int>(m.Objects.Select(o=>o.Number));
                    foreach(int number in links.Keys.OrderBy(n=>n)){
                        w.WriteStartElement("Binding");
                        w.WriteAttributeString("id",number.ToString());
                        w.WriteAttributeString("value",BindingTables.Display(links,number));
                        GroupObject previous;
                        if(!active.Contains(number) && m.PreviouslyVisible.TryGetValue(number,out previous)){
                            w.WriteAttributeString("hiddenRef",previous.RefId);
                            w.WriteAttributeString("hiddenLabel",previous.Label);
                            w.WriteAttributeString("hiddenDpt",previous.Dpt);
                            w.WriteAttributeString("hiddenLength",previous.Length);
                        }
                        w.WriteEndElement();
                    }
                    w.WriteEndElement();
                }
                description=data.ToArray();
            }
            string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                using(var target=new ZipArchive(new FileStream(temp,FileMode.CreateNew),ZipArchiveMode.Create))
                {
                    AddEntry(target,"application.xml",application);
                    AddEntry(target,"workspace.xml",description);
                    if(m.CustomDefaults!=null)AddEntry(target,"default-bindings.xml",m.CustomDefaults.Bytes());
                    if(master!=null)AddEntry(target,"knx_master.xml",master);
                }
                var check=new PackageSummary {FilePath=temp};
                check.LoadWorkspace(temp);
                if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
                m.Unsaved=m.LinksUnsaved=m.PresetsUnsaved=false;
            } finally { if(File.Exists(temp))File.Delete(temp); }
        }

        private PackageSummary LoadWorkspace(string path)
        {
            using(var zip=new ZipArchive(File.OpenRead(path),ZipArchiveMode.Read))
            {
                if(zip.Entries.Count>4 || zip.Entries.GroupBy(e=>e.FullName).Any(g=>g.Count()>1) ||
                    zip.Entries.Any(e=>!new[]{"application.xml","workspace.xml","knx_master.xml","default-bindings.xml"}.Contains(e.FullName)))
                    throw new InvalidDataException("工程包含多余或重复文件。");
                var master=zip.GetEntry("knx_master.xml");
                if(master!=null)using(var stream=new MemoryStream(ArchiveBytes(master,Limit)))ParseMaster(stream);
                using(var stream=new MemoryStream(ArchiveBytes(zip.GetEntry("application.xml"),Limit)))ParseAndIdentify(stream,false);
                var doc=new XmlDocument{XmlResolver=null};
                using(var text=new MemoryStream(ArchiveBytes(zip.GetEntry("workspace.xml"),4*1024*1024)))
                using(var reader=XmlReader.Create(text,new XmlReaderSettings {DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=4194304}))
                    doc.Load(reader);
                XmlElement root=doc.DocumentElement;
                if(root.Name!="KnxWorkspace" || root.GetAttribute("format")!="1")throw new InvalidDataException("不支持的本地工程版本。");
                Applications.RemoveAll(a=>a.Id!=root.GetAttribute("application") || a.Mask!=root.GetAttribute("mask") ||
                    a.Model.SourceHash!=root.GetAttribute("hash"));
                if(Applications.Count!=1)throw new InvalidDataException("应用定义与保存的工程不一致。");
                MatchDevices();
                var app=Applications[0];var m=app.Model;
                var addressBook=zip.GetEntry("default-bindings.xml");
                if(addressBook!=null)using(var input=new MemoryStream(ArchiveBytes(addressBook,4*1024*1024)))
                    m.CustomDefaults=DefaultBindings.Read(input,app.Id,"工程自定义地址表");
                var project=new ProjectDevice { Id="local",Address=root.GetAttribute("address"),Part=new ProjectPart() };
                m.Devices.Add(project);m.Project=project;
                m.StagedLinks=new Dictionary<int,List<int>>();
                m.Evaluate(null);
                var fields=m.Fields.GroupBy(f=>f.Id).ToDictionary(g=>g.Key,g=>g.First());
                foreach(XmlElement el in root.ChildNodes.OfType<XmlElement>())
                {
                    string id=el.GetAttribute("id"),value=el.GetAttribute("value");
                    if(el.Name=="Hardware") {m.HardwareIds.Add(id);continue;}
                    if(el.Name=="Binding"){
                        int n;
                        if(!Int32.TryParse(id,out n) || n<=0 || n>65535)throw new InvalidDataException("无效对象编号。");
                        var addresses=value.Split(',').Select(BindingTables.ParseGa).ToList();
                        if(addresses.Count!=addresses.Distinct().Count())throw new InvalidDataException("绑定重复。");
                        m.StagedLinks.Add(n,addresses);
                        if(el.HasAttribute("hiddenRef")){
                            string rid=el.GetAttribute("hiddenRef"),length=el.GetAttribute("hiddenLength");
                            if(!rid.StartsWith(app.Id+"_",StringComparison.Ordinal) || GroupObject.SizeCode(length)<0)
                                throw new InvalidDataException("隐藏对象的来源或长度无效。");
                            m.PreviouslyVisible.Add(n,new GroupObject{Number=n,RefId=rid,Label=el.GetAttribute("hiddenLabel"),
                                Dpt=el.GetAttribute("hiddenDpt"),Length=length,Size=GroupObject.SizeCode(length)});
                        }
                        continue;
                    }
                    if(el.Name=="Base"){
                        if(!id.StartsWith(app.Id+"_",StringComparison.Ordinal))throw new InvalidDataException("引用来自其他应用。");
                        m.WorkspaceValues.Add(id,value);project.Values.Add(id,value);continue;
                    }
                    FieldItem f;
                    if(el.Name!="Change" || !fields.TryGetValue(id,out f) || f.Locked)throw new InvalidDataException("无效的草稿项。");
                    m.Draft.Add(id,f.Type.Validate(value));
                }
                m.Recalculate(null);
                Project=true;Devices=1;LinkedObjects=m.StagedLinks.Count;Addresses=m.StagedLinks.Values.SelectMany(l=>l).Distinct().Count();
                HasTopology=true;
                return this;
            }
        }
    }
}
