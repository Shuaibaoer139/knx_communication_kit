using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Xml;
using System.Security.Cryptography;

namespace KnxGroupMonitor
{
    internal sealed class ProjectShortcuts
    {
        internal string FileName,FileHash,Application,Address;
        internal readonly List<string> Inactive=new List<string>();
        internal List<QuickSendItem> Items;
        internal int ObjectCount;
        internal static string Digest(string file){
            using(var input=File.OpenRead(file))
            using(var hash=SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(input));
        }
        internal void CheckSource(){
            if(!File.Exists(FileName) || Digest(FileName)!=FileHash)
                throw new InvalidDataException("工程已更改或移走。请重新从工程生成快捷项。");
        }
        internal sealed class Instance
        {
            internal ApplicationSummary App;
            internal ProjectDevice Device;
            public override string ToString(){
                return (Device.Address??"地址未分配")+"   ·   "+App.Id+"   ·   "+Device.Id;
            }
        }
        internal static ProjectShortcuts Load(string file,Func<List<Instance>,Instance> choose){
            var hash=Digest(file);
            var package=PackageSummary.Read(file);
            var choices=package.Applications.SelectMany(a=>a.Model.Devices.Select(d=>new Instance{App=a,Device=d})).ToList();
            if(choices.Count==0)throw new InvalidDataException("未找到与应用匹配的工程实例，请先保存本地工程。");
            Instance choice=choices.Count==1?choices[0]:choose(choices);
            if(choice==null)return null;
            var m=choice.App.Model;
            m.Project=choice.Device;m.Recalculate(null);
            var result=Create(m);
            result.FileName=file;result.FileHash=hash;result.CheckSource();
            return result;
        }
        internal static ProjectShortcuts Create(DynamicModel m){
            if(m.Unsupported!=0)throw new InvalidDataException("存在未解析的参数规则，不能确认对象是否启用。");
            var result=new ProjectShortcuts{Application=m.AppId,Address=m.Project==null?null:m.Project.Address};
            var active=m.Objects.GroupBy(x=>x.Number).ToDictionary(g=>g.Key,g=>g.First());
            var issues=new List<string>();
            var links=m.StagedLinks??m.ProjectBindings(issues,result.Inactive);
            if(issues.Count!=0)throw new InvalidDataException(issues[0]);
            var filtered=new Dictionary<int,List<int>>();
            foreach(var entry in links){
                if(!active.ContainsKey(entry.Key)){result.Inactive.Add("CO "+entry.Key);continue;}
                if(entry.Value.Count>0)filtered.Add(entry.Key,entry.Value);
            }
            var tables=BindingTables.Compile(m,filtered);
            result.ObjectCount=filtered.Count;
            result.Items=Generate(tables,active,m.AppId);
            return result;
        }
        internal static List<QuickSendItem> Generate(BindingTables tables,Dictionary<int,GroupObject> objects,string app){
            var items=new List<QuickSendItem>();
            foreach(var pair in tables.Links.OrderBy(v=>v.Key)){
                var co=objects[pair.Key];
                bool writable=(co.Flags&20)==20;
                string[] values={""};
                if(writable && co.Dpt.StartsWith("1."))values=new[]{"0","1"};
                else if(writable && co.Dpt=="20.102")values=new[]{"1","2","3","4"};
                else if(writable && co.Dpt=="5.001")values=new[]{"0","50","100"};
                foreach(int address in pair.Value)foreach(string value in values){
                    var item=new QuickSendItem{Number=co.Number,Flags=co.Flags,Application=app,
                        Reference=co.RefId,Address=BindingTables.Ga(address),Dpt=co.Dpt,Value=value};
                    item.Name="CO "+co.Number+" "+co.Label+(writable?(value==""?" · 填值后发送":" · "+value):" · "+item.Permission);
                    items.Add(item);
                }
            }
            return items;
        }
    }

    internal sealed class QuickSendItem
    {
        public string Name { get; set; }
        public string Address { get; set; }
        public string Dpt { get; set; }
        public string Value { get; set; }
        internal int Number, Flags;
        internal string Application, Reference;
        internal bool Generated { get { return Number>0; } }
        internal bool CanRead { get { return !Generated || (Flags & 12)==12; } }
        internal bool CanWrite { get { return !Generated || (Flags & 20)==20; } }
        internal string Permission {
            get { return !Generated?"手工":CanWrite?(CanRead?"可读写":"可写"):(CanRead?"可读":"仅监视"); }
        }
    }

    internal static class QuickSendStore
    {
        public static string DefaultPath
        {
            get
            {
                return Path.Combine(
                    Path.GetDirectoryName(Application.ExecutablePath),
                    "quick-sends.xml");
            }
        }

        public static string ProfilesDirectory
        {
            get
            {
                return Path.Combine(
                    Path.GetDirectoryName(Application.ExecutablePath),
                    "quick-send-configs");
            }
        }

        public static List<QuickSendItem> Load()
        {
            return Load(DefaultPath);
        }

        public static List<QuickSendItem> Load(string path)
        {
            List<QuickSendItem> items = new List<QuickSendItem>();
            if (!File.Exists(path)) return items;

            XmlDocument document = new XmlDocument {XmlResolver=null};
            using(var reader=XmlReader.Create(path,new XmlReaderSettings{
                MaxCharactersInDocument=16*1024*1024,XmlResolver=null,DtdProcessing=DtdProcessing.Prohibit}))
                document.Load(reader);
            if(document.DocumentElement.Name!="quick-sends")throw new InvalidDataException("请选择快捷发送配置。");
            XmlNodeList nodes = document.SelectNodes("/quick-sends/item");
            for (int i = 0; i < nodes.Count; i++)
            {
                XmlElement element = nodes[i] as XmlElement;
                if (element == null) continue;
                QuickSendItem item = new QuickSendItem();
                item.Name = element.GetAttribute("name");
                item.Address = element.GetAttribute("address");
                item.Dpt = element.GetAttribute("dpt");
                item.Value = element.GetAttribute("value");
                if(element.HasAttribute("co") || element.HasAttribute("flags") || element.HasAttribute("ref")){
                    if(!Int32.TryParse(element.GetAttribute("co"),out item.Number) || item.Number<1 || item.Number>65535 ||
                       !Int32.TryParse(element.GetAttribute("flags"),out item.Flags) || item.Flags<0 || item.Flags>255)
                        throw new InvalidDataException("快捷项的对象编号或标志无效。");
                    item.Application=element.GetAttribute("app");
                    item.Reference=element.GetAttribute("ref");
                }
                else if(item.Name.StartsWith("CO ",StringComparison.Ordinal) &&
                    (item.Name.EndsWith(" · 仅监视",StringComparison.Ordinal) || item.Name.EndsWith(" · 可读",StringComparison.Ordinal))){
                    // Older generated profiles only included the operation in the label.
                    string[] words=item.Name.Split(' ');
                    int co;
                    if(words.Length>=3 && Int32.TryParse(words[1],out co) && co>0 && co<=65535){
                        item.Number=co;item.Flags=item.Name.EndsWith(" · 可读",StringComparison.Ordinal)?12:4;
                    }
                }
                if (!String.IsNullOrWhiteSpace(item.Address))
                {
                    items.Add(item);
                }
            }
            return items;
        }

        public static void Save(List<QuickSendItem> items)
        {
            Save(DefaultPath, items);
        }

        public static void Save(string path, List<QuickSendItem> items)
        {
            string directory = Path.GetDirectoryName(path);
            if (!String.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }
            XmlDocument document = new XmlDocument();
            XmlDeclaration declaration =
                document.CreateXmlDeclaration("1.0", "utf-8", null);
            document.AppendChild(declaration);
            XmlElement root = document.CreateElement("quick-sends");
            document.AppendChild(root);
            for (int i = 0; i < items.Count; i++)
            {
                QuickSendItem item = items[i];
                XmlElement element = document.CreateElement("item");
                element.SetAttribute("name", item.Name ?? "");
                element.SetAttribute("address", item.Address ?? "");
                element.SetAttribute("dpt", item.Dpt ?? "");
                element.SetAttribute("value", item.Value ?? "");
                if(item.Generated){
                    element.SetAttribute("co",item.Number.ToString());
                    element.SetAttribute("flags",item.Flags.ToString());
                    element.SetAttribute("app",item.Application??"");
                    element.SetAttribute("ref",item.Reference??"");
                }
                root.AppendChild(element);
            }
            document.Save(path);
        }
    }
}
