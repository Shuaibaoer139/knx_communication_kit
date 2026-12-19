using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;

namespace KnxGroupMonitor
{
    internal sealed partial class DynamicModel
    {
        internal DefaultBindings CustomDefaults;
        internal bool PresetsUnsaved;
    }

    internal sealed partial class DefaultBindings
    {
        internal sealed class Preset
        {
            internal string Key,Folder,Title,Dpt,Reference;
            internal int Number,Bits,Address,Instance;
            internal XmlElement Element;
            internal string Label{get{return "CO "+Number+"  "+Dpt+"  "+Bits+" 位"+(Reference.Length>0?"  R-"+Reference:"");}}
        }
        internal readonly List<Preset> Rows=new List<Preset>();
        private XmlDocument Document;

        internal byte[] Bytes(){
            using(var output=new MemoryStream()){
                using(var w=XmlWriter.Create(output,new XmlWriterSettings{Indent=true,Encoding=new UTF8Encoding(false)}))Document.Save(w);
                return output.ToArray();
            }
        }
        internal DefaultBindings Edit(IDictionary<string,int> changes){
            if(changes.Count==0)return this;
            if(changes.Keys.Any(k=>!Addresses.ContainsKey(k)))throw new InvalidDataException("修改引用已不存在。");
            var used=new Dictionary<int,Preset>();
            foreach(var row in Rows){
                int value=changes.ContainsKey(row.Key)?changes[row.Key]:row.Address;
                if(value<1 || value>65535)throw new InvalidDataException("组地址超界。");
                Preset prior;
                if(used.TryGetValue(value,out prior))
                    throw new InvalidDataException(BindingTables.Ga(value)+" 同时分配给 "+prior.Label+" 和 "+row.Label+"。");
                used.Add(value,row);
            }
            // The built-in template stays compact. Split only module entries whose repeated addresses diverge.
            using(var stream=new MemoryStream(Bytes())){
                var copy=Read(stream,Application,Name);
                var doc=copy.Document;
                var extra=new Dictionary<string,XmlElement>();
                foreach(var group in copy.Rows.GroupBy(r=>r.Element)){
                    if(!group.Any(x=>changes.ContainsKey(x.Key)))continue;
                    var original=group.Key;
                    if(group.Count()==1){
                        original.SetAttribute("address",BindingTables.Ga(changes[group.First().Key]));
                        continue;
                    }
                    foreach(var r in group){
                        XmlElement container;
                        if(!extra.TryGetValue(r.Folder,out container)){
                            container=doc.CreateElement("Folder");
                            container.SetAttribute("name",r.Folder);
                            doc.DocumentElement.AppendChild(container);
                            extra.Add(r.Folder,container);
                        }
                        var item=(XmlElement)original.CloneNode(true);
                        item.SetAttribute("id",r.Number.ToString());
                        item.SetAttribute("address",BindingTables.Ga(changes.ContainsKey(r.Key)?changes[r.Key]:r.Address));
                        container.AppendChild(item);
                    }
                    original.ParentNode.RemoveChild(original);
                }
                using(var revised=new MemoryStream(copy.Bytes())){
                    var result=Read(revised,Application,"工程自定义地址表");
                    if(result.Addresses.Count!=Addresses.Count || used.Any(p=>result.Addresses[p.Value.Key]!=p.Key))
                        throw new InvalidDataException("地址表重新核对失败。");
                    return result;
                }
            }
        }
        internal void SaveCopy(string path){
            if(!path.EndsWith(".xml",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("请保存为 XML。");
            var builtin=BuiltIn(Application);
            if(builtin!=null && String.Equals(Path.GetFullPath(path),Path.GetFullPath(builtin),StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请为自定义表选择新文件名，保留内置地址表。");
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllBytes(temp,Bytes());
                var checkedCopy=Read(temp,Application);
                if(checkedCopy.Addresses.Count!=Addresses.Count || Addresses.Any(p=>checkedCopy.Addresses[p.Key]!=p.Value))
                    throw new InvalidDataException("保存内容与预览不匹配。");
                if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
    }
}
