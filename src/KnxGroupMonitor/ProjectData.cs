using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace KnxGroupMonitor
{
    internal sealed class ProjectDevice
    {
        internal string Id,Address,Hardware,Product;
        internal string Store, Downloaded;
        internal byte[] ParamImage, CotImage;
        internal ProjectPart Part;
        internal Dictionary<string,string> Values=new Dictionary<string,string>();
        internal Dictionary<string,string> Links=new Dictionary<string,string>();
        public override string ToString() { return (Store==null?"":Store+"  ")+(Address??"未分配地址")+"  ·  "+Values.Count+" 项参数 / "+Links.Count+" 个关联对象"; }
    }
    internal sealed class ProjectGroup
    {
        internal int Address;
        internal string Name, Dpt;
    }
    internal sealed class ProjectPart
    {
        private int area=-1,line=-1,areaDepth=-1,lineDepth=-1,deviceDepth=-1,hwDepth=-1;
        private string hw;
        private ProjectDevice device;
        internal Dictionary<string,ProjectGroup> Groups=new Dictionary<string,ProjectGroup>();
        private static int Number(XmlReader x,int maximum)
        {
            int n;
            return Int32.TryParse(x.GetAttribute("Address"),out n) && n>=0 && n<=maximum?n:-1;
        }
        internal void Element(XmlReader x,bool topology,PackageSummary file)
        {
            string tag=x.LocalName;
            if(!topology)
            {
                if(x.Depth<=hwDepth) hw=null;
                if(tag=="Hardware2Program"){hw=x.GetAttribute("Id");hwDepth=x.Depth;}
                else if(hw!=null && tag=="ApplicationProgramRef")
                {
                    string a=x.GetAttribute("RefId");
                    if(a!=null) file.Hardware.Add(new KeyValuePair<string,string>(hw,a));
                }
                return;
            }
            if(x.Depth<=areaDepth) area=-1;
            if(x.Depth<=lineDepth) line=-1;
            if(x.Depth<=deviceDepth) device=null;
            string id=x.GetAttribute("Id")??"", rid=x.GetAttribute("RefId")??"";
            if(tag=="Area"){ area=Number(x,15);areaDepth=x.Depth; }
            if(tag=="Line"){ line=Number(x,15);lineDepth=x.Depth; }
            if(tag=="DeviceInstance")
            {
                int n=Number(x,255);
                deviceDepth=x.Depth;
                device=new ProjectDevice {Id=id,Part=this,Hardware=x.GetAttribute("Hardware2ProgramRefId"),
                    Product=x.GetAttribute("ProductRefId"),Address=area<0||line<0||n<0?null:area+"."+line+"."+n};
                file.Instances.Add(device);
            }
            if(tag=="GroupAddress")
            {
                int n=Number(x,65535);
                if(n>0)
                {
                    var g=new ProjectGroup{ Address=n,Name=x.GetAttribute("Name"),Dpt=x.GetAttribute("DatapointType") };
                    Groups[id]=g;
                    int i=id.LastIndexOf("_GA-",StringComparison.Ordinal);
                    if(i>=0) Groups[id.Substring(i+1)]=g;
                }
            }
            if(device!=null && rid.Length>0)
            {
                if(tag=="ParameterInstanceRef" && x.GetAttribute("Value")!=null) device.Values[rid]=x.GetAttribute("Value");
                if(tag=="ComObjectInstanceRef" && !String.IsNullOrWhiteSpace(x.GetAttribute("Links"))) device.Links[rid]=x.GetAttribute("Links");
            }
        }
    }

    internal sealed partial class PackageSummary
    {
        internal List<ProjectDevice> Instances=new List<ProjectDevice>();
        internal List<KeyValuePair<string,string>> Hardware=new List<KeyValuePair<string,string>>();
        private void MatchDevices()
        {
            foreach(var a in Applications)
            {
                a.Model.AppId=a.Id;
                a.SourceFile=FilePath;
                a.Recipe.Bind(masterProcedures,a.Mask);
                var matches=new HashSet<string>(Hardware.Where(h=>h.Value==a.Id).Select(h=>h.Key));
                a.Model.HardwareIds=matches;
                foreach(var device in Instances)
                    if(matches.Contains(device.Hardware)) a.Model.Devices.Add(device);
                if(a.Model.Devices.Count==1) a.Model.Project=a.Model.Devices[0];
            }
        }
    }

    internal sealed class GroupObject
    {
        internal int Number,Flags,Size;
        internal PageItem Page;
        internal string RefId,Label,Dpt,Length;
        internal static int SizeCode(string size)
        {
            if(String.IsNullOrEmpty(size)) return -1;
            var m=Regex.Match(size,@"^(\d+)\s+(Bit|Byte)s?$",RegexOptions.IgnoreCase);
            int n;
            if(!m.Success || !Int32.TryParse(m.Groups[1].Value,out n)) return -1;
            if(m.Groups[2].Value.StartsWith("Bit",StringComparison.OrdinalIgnoreCase)) return n>=1&&n<=7?n-1:-1;
            return n>=1&&n<=14?n+6:-1;
        }
        internal static string DptName(string raw)
        {
            var m=Regex.Match(raw??"",@"^DPST-(\d+)-(\d+)$");
            return m.Success ? m.Groups[1].Value+"."+m.Groups[2].Value.PadLeft(3,'0'):raw??"";
        }
    }

    internal sealed partial class DynamicModel
    {
        internal string AppId;
        internal List<ProjectDevice> Devices=new List<ProjectDevice>();
        internal HashSet<string> HardwareIds=new HashSet<string>();
        internal ProjectDevice Project;
        internal Dictionary<int,List<int>> StagedLinks;
        internal bool LinksUnsaved;
        internal int AddressLimit, AssociationLimit, MaxObject;
        internal readonly List<GroupObject> Objects=new List<GroupObject>();
        private readonly Dictionary<string,Dictionary<string,string>> objectDefs=new Dictionary<string,Dictionary<string,string>>();
        private void ObjectElement(XmlReader x)
        {
            if(x.LocalName=="AddressTable" || x.LocalName=="AssociationTable")
            {
                int n;
                if(Int32.TryParse(x.GetAttribute("MaxEntries"),out n))
                {
                    if(x.LocalName=="AddressTable") AddressLimit=n; else AssociationLimit=n;
                }
                return;
            }
            string id=x.GetAttribute("Id");
            int objectNumber;
            if(x.LocalName=="ComObject" && Int32.TryParse(x.GetAttribute("Number"),out objectNumber))
                MaxObject=Math.Max(MaxObject,objectNumber);
            if(id==null) return;
            var data=new Dictionary<string,string>();
            if(x.MoveToFirstAttribute()) { do { data[x.LocalName]=x.Value; } while(x.MoveToNextAttribute()); x.MoveToElement(); }
            objectDefs[id]=data;
        }
        internal GroupObject Describe(string rid,string scope,Dictionary<string,string> args)
        {
            Dictionary<string,string> r,o;
            if(!objectDefs.TryGetValue(rid,out r) || !r.ContainsKey("RefId") || !objectDefs.TryGetValue(r["RefId"],out o)) return null;
            Func<string,string> attr=k=>r.ContainsKey(k)?r[k]:o.ContainsKey(k)?o[k]:"";
            int n,baseNum;
            if(!Int32.TryParse(attr("Number"),out n)) return null;
            if(attr("BaseNumber")!="")
            {
                if(!positions.TryGetValue(scope+attr("BaseNumber"),out baseNum)) return null;
                n=checked(n+baseNum);
            }
            string function=Translate(rid+"@function",Translate(r["RefId"]+"@function",attr("FunctionText")));
            string section=Translate(rid,Translate(r["RefId"],attr("Text")));
            string label=Substitute(section+" · "+(function==""?attr("Name"):function),args);
            int flags=3;
            string[] keys={"CommunicationFlag","ReadFlag","WriteFlag","ReadOnInitFlag","TransmitFlag","UpdateFlag"};
            for(int j=0;j<keys.Length;j++) if(attr(keys[j])=="Enabled") flags|=4<<j;
            return new GroupObject {Number=n,RefId=scope+rid,Label=label,Length=attr("ObjectSize"),
                Flags=flags, Dpt=GroupObject.DptName(attr("DatapointType")), Size=GroupObject.SizeCode(attr("ObjectSize"))};
        }
        private void AddObject(string rid,string scope,Dictionary<string,string> args,PageItem page)
        {
            var o=Describe(rid,scope,args);
            if(o!=null){o.Page=page; Objects.Add(o);}else Unsupported++;
        }

        internal GroupObject InactiveDescription(int number){
            if(Project==null)return null;
            foreach(var id in Project.Links.Keys){
                string rid=id.StartsWith("M-",StringComparison.Ordinal)?id:AppId+"_"+id;
                var co=Describe(rid,"",new Dictionary<string,string>());
                if(co!=null && co.Number==number)return co;
            }
            return null;
        }
        internal Dictionary<int,List<int>> ProjectBindings(List<string> issues, List<string> inactive=null)
        {
            var result=new Dictionary<int,List<int>>();
            if(Project==null) return result;
            foreach(var link in Project.Links)
            {
                string rid=link.Key.StartsWith("M-",StringComparison.Ordinal)?link.Key:AppId+"_"+link.Key;
                var co=Objects.Find(c=>c.RefId==rid);
                if(co==null && inactive!=null){
                    var unused=Describe(rid,"",new Dictionary<string,string>());
                    string reason=unused==null?"未解析":("未启用 CO "+unused.Number+"   "+unused.Label);
                    var names=new List<string>();
                    foreach(string key in link.Value.Split(new[]{' ','\t','\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
                        ProjectGroup address;
                        names.Add(Project.Part.Groups.TryGetValue(key,out address)?BindingTables.Ga(address.Address):key);
                    }
                    inactive.Add(reason+"    "+String.Join(", ",names)+"    "+link.Key);
                    continue;
                }
                if(co==null)co=Describe(rid,"",new Dictionary<string,string>());
                if(co==null) {issues.Add("工程对象未解析 "+link.Key); continue;}
                List<int> addresses;
                if(!result.TryGetValue(co.Number,out addresses)) result[co.Number]=addresses=new List<int>();
                foreach(string id in link.Value.Split(new[]{' ','\t','\r','\n'},StringSplitOptions.RemoveEmptyEntries))
                {
                    ProjectGroup ga;
                    if(!Project.Part.Groups.TryGetValue(id,out ga)){issues.Add("缺少工程组地址 "+id);continue;}
                    if(!String.IsNullOrEmpty(ga.Dpt) && !String.IsNullOrEmpty(co.Dpt) && co.Dpt!=GroupObject.DptName(ga.Dpt))
                        issues.Add("工程 DPT 不一致 CO "+co.Number+" "+co.Dpt+" / "+GroupObject.DptName(ga.Dpt));
                    if(!addresses.Contains(ga.Address))addresses.Add(ga.Address);
                }
            }
            return result;
        }
    }

    internal sealed class BindingTables
    {
        internal readonly Dictionary<int,List<int>> Links=new Dictionary<int,List<int>>();
        internal byte[] Adt, Ast, Cot;
        private static int Word(byte[] b,int pos) { return (b[pos]<<8)|b[pos+1]; }
        private static void Word(List<byte> b,int n) { b.Add((byte)(n>>8)); b.Add((byte)n); }
        public static string Ga(int n) { return (n>>11)+"/"+((n>>8)&7)+"/"+(n&255); }
        internal static int ParseGa(string input)
        {
            var p=input.Trim().Split('/');
            int a,b,c;
            if(p.Length!=3 || !Int32.TryParse(p[0],out a) || !Int32.TryParse(p[1],out b)
                || !Int32.TryParse(p[2],out c) || a<0 || b<0 || c<0 || a>31 || b>7 || c>255 || (a+b+c)==0)
                throw new InvalidDataException("无效组地址 "+input+"，请使用三级地址，例如 0/0/1。");
            return (a<<11)|(b<<8)|c;
        }
        internal static string Display(Dictionary<int,List<int>> map,int number)
        {
            List<int> links;
            return map.TryGetValue(number,out links) ? String.Join(", ",links.Select(Ga)):"";
        }
        internal static BindingTables Parse(byte[] data)
        {
            var t=new BindingTables();
            int pos=0;
            Func<int,byte[]> next=stride=>{
                if(pos+2>data.Length) throw new InvalidDataException("缺少表头。");
                int length=2+stride*Word(data,pos);
                if(pos+length>data.Length) throw new InvalidDataException("表长度超界。");
                byte[] bytes=new byte[length]; Buffer.BlockCopy(data,pos,bytes,0,length);pos+=length;return bytes;
            };
            t.Adt=next(2);t.Ast=next(4);t.Cot=next(2);
            if(pos!=data.Length)throw new InvalidDataException("表尾长度不符。");
            for(int i=2;i<t.Ast.Length;i+=4)
            {
                int index=Word(t.Ast,i), obj=Word(t.Ast,i+2);
                if(index<1 || obj<1 || index>Word(t.Adt,0) || obj>Word(t.Cot,0))throw new InvalidDataException("关联索引越界。");
                if(!t.Links.ContainsKey(obj))t.Links[obj]=new List<int>();
                t.Links[obj].Add(Word(t.Adt,2*index));
            }
            return t;
        }
        internal static BindingTables Compile(DynamicModel m,Dictionary<int,List<int>> links)
        {
            var objects=new Dictionary<int,GroupObject>();
            foreach(var o in m.Objects)
            {
                if(o.Number<1 || o.Number>65535 || o.Size<0)throw new InvalidDataException("不支持的对象编号或大小 CO "+o.Number);
                if(objects.ContainsKey(o.Number) && objects[o.Number].RefId!=o.RefId)throw new InvalidDataException("重复的活动对象 CO "+o.Number);
                objects[o.Number]=o;
            }
            var ga=new SortedSet<int>();
            var used=new Dictionary<int,string>();
            int count=0;
            foreach(var pair in links)
            {
                GroupObject o;
                if(!objects.TryGetValue(pair.Key,out o))throw new InvalidDataException("CO "+pair.Key+" 已隐藏，需先解除失效绑定。");
                if(pair.Value.Count!=pair.Value.Distinct().Count()) throw new InvalidDataException("CO "+pair.Key+" 存在重复地址。");
                if(String.IsNullOrEmpty(o.Dpt))throw new InvalidDataException("CO "+pair.Key+" 缺少 DPT。");
                foreach(int n in pair.Value)
                {
                    if(n<1 || n>65535) throw new InvalidDataException("组地址越界。");
                    string signature=o.Dpt+" / "+o.Size;
                    if(used.ContainsKey(n) && used[n]!=signature)throw new InvalidDataException(Ga(n)+" 的对象数据类型冲突。");
                    used[n]=signature;ga.Add(n);count++;
                }
            }
            if(count>Math.Min(65535,m.AssociationLimit) || ga.Count>Math.Min(65535,m.AddressLimit))
                throw new InvalidDataException("超出产品地址表或关联表容量。");
            var adt=new List<byte>();var ast=new List<byte>();
            var index=new Dictionary<int,int>();
            Word(adt,ga.Count); Word(ast,count);
            foreach(int n in ga) {index[n]=index.Count+1;Word(adt,n);}
            foreach(int n in links.Keys.OrderBy(i=>i))foreach(int addr in links[n]){Word(ast,index[addr]);Word(ast,n);}
            int capacity=m.VerifiedSource ? 276 : Math.Max(objects.Keys.DefaultIfEmpty().Max(),m.MaxObject);
            if(capacity<1 || capacity>65535)throw new InvalidDataException("未识别对象表容量。");
            var cot=new byte[2+capacity*2];cot[0]=(byte)(capacity>>8);cot[1]=(byte)capacity;
            foreach(var o in objects.Values)
            {
                if(o.Number>capacity)throw new InvalidDataException("对象表超界。");
                bool bound=links.ContainsKey(o.Number) && links[o.Number].Count>0;
                cot[o.Number*2]=(byte)(bound ? o.Flags : o.Flags & ~4);
                cot[o.Number*2+1]=(byte)o.Size;
            }
            return Parse(adt.Concat(ast).Concat(cot).ToArray());
        }
    }
}
