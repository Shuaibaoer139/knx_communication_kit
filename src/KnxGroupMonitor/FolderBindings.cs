using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace KnxGroupMonitor
{
    internal sealed partial class DefaultBindings
    {
        internal readonly Dictionary<string,int> Addresses=new Dictionary<string,int>();
        private readonly HashSet<string> specific=new HashSet<string>();
        internal static int Bits(GroupObject co){return co.Size<0?0:co.Size<=6?co.Size+1:(co.Size-6)*8;}
        static string Signature(GroupObject co){return co.Number+"/"+co.Dpt+"/"+Bits(co);}
        internal static string Identity(GroupObject co){
            return Signature(co)+"/"+co.RefId;
        }
        internal bool Find(GroupObject co,out int address){
            var key=Signature(co);
            if(specific.Contains(key)){
                var m=Regex.Match(co.RefId??"",@"_R-(\d+)$");
                if(!m.Success){address=0;return false;}
                key+="/"+m.Groups[1].Value;
            }
            return Addresses.TryGetValue(key,out address);
        }
        internal string Name,Application;
        internal static string Family(string id){return Regex.Replace(id,@"-[A-Fa-f0-9]{4}$","");}
        internal static string BuiltIn(string app){
            string name=Family(app)=="M-0337_A-0081-00"?"PIR-default.xml":
                Family(app)=="M-0337_A-0001-01"?"Switch-12-default.xml":null;
            if(name==null)return null;
            var p=new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            for(int i=0;i<=3 && p!=null;i++,p=p.Parent){
                string file=Path.Combine(p.FullName,"profiles",name);
                if(File.Exists(file))return file;
            }
            return null;
        }
        internal static DefaultBindings Read(string path,string app){
            using(var input=File.OpenRead(path))return Read(input,app,Path.GetFileName(path));
        }
        internal static DefaultBindings Read(Stream input,string app,string name){
            var doc=new XmlDocument{XmlResolver=null};
            using(var reader=XmlReader.Create(input,new XmlReaderSettings{XmlResolver=null,MaxCharactersInDocument=4194304,
                DtdProcessing=DtdProcessing.Prohibit}))doc.Load(reader);
            var root=doc.DocumentElement;
            if(root.Name!="Bindings" || (root.GetAttribute("app")!=Family(app) && root.GetAttribute("app")!=app))
                throw new InvalidDataException("默认地址 XML 与当前应用不匹配。");
            var result=new DefaultBindings{Application=app,Name=name,Document=doc};
            var used=new HashSet<int>();
            foreach(XmlElement e in root.SelectNodes(".//*")){
                if(e.Name=="Folder")continue;
                int n,bits;
                string dpt=e.GetAttribute("dpt"),reference=e.GetAttribute("ref");
                if(e.Name!="CO" || !Int32.TryParse(e.GetAttribute("id"),out n) || n<1 || n>65535 ||
                    !Int32.TryParse(e.GetAttribute("bits"),out bits) || bits<1 || bits>112 ||
                    !Regex.IsMatch(dpt,@"^(\d+\.\d{3}|DPT-\d+)$") || !Regex.IsMatch(reference,@"^\d*$"))
                    throw new InvalidDataException("请核对默认地址 XML 的 CO 编号、DPT、位数和引用。");
                int ga=BindingTables.ParseGa(e.GetAttribute("address"));
                int count=1,step=0,stride=0;
                var parent=(XmlElement)e.ParentNode;
                if(parent.HasAttribute("instances") && (!Int32.TryParse(parent.GetAttribute("instances"),out count) ||
                    count<1 || count>256 || !Int32.TryParse(parent.GetAttribute("coStep"),out step) || step<=0 ||
                    !Int32.TryParse(parent.GetAttribute("addressStep"),out stride) || stride<=0))
                    throw new InvalidDataException("模块实例或步长无效。");
                for(int i=0;i<count;i++){
                    int index=checked(n+i*step),value=checked(ga+i*stride);
                    string key=index+"/"+dpt+"/"+bits;
                    if(index>65535 || value>65535 || !used.Add(value))throw new InvalidDataException("默认地址重复或越界 "+BindingTables.Ga(value));
                    if(result.Addresses.ContainsKey(key) || (reference=="" && result.specific.Contains(key)))
                        throw new InvalidDataException("同一 CO 有多种预设，请用 ref 区分。");
                    if(reference!=""){result.specific.Add(key);key+="/"+reference;}
                    if(result.Addresses.ContainsKey(key))throw new InvalidDataException("重复的对象引用 "+key);
                    result.Addresses.Add(key,value);
                    result.Rows.Add(new Preset{Key=key,Folder=parent.GetAttribute("name")+(count>1?" "+(i+1):""),
                        Number=index,Title=e.GetAttribute("name"),Dpt=dpt,Bits=bits,Reference=reference,
                        Address=value,Element=e,Instance=i});
                }
            }
            if(result.Addresses.Count==0)throw new InvalidDataException("默认地址表为空。");
            return result;
        }
    }

    internal sealed class FolderBindings
    {
        internal Dictionary<int,List<int>> Base,Current;
        internal DefaultBindings Defaults;
        internal readonly DynamicModel Model;
        internal readonly List<string> Warnings=new List<string>();
        internal string Message;
        internal readonly Dictionary<int,GroupObject> Known=new Dictionary<int,GroupObject>();
        internal readonly HashSet<int> Active=new HashSet<int>();
        internal readonly bool FromDevice;
        internal readonly Dictionary<string,List<int>> History=new Dictionary<string,List<int>>();
        internal readonly ProjectDevice Device;
        Dictionary<int,List<int>> previous;
        bool hadStage,priorUnsaved;
        internal bool CanUndo {get{return previous!=null;}}
        internal static Dictionary<int,List<int>> Copy(Dictionary<int,List<int>> input){
            return input.ToDictionary(p=>p.Key,p=>new List<int>(p.Value));
        }
        internal FolderBindings(DynamicModel m,byte[] tables,DefaultBindings xml){
            Model=m;Defaults=xml;
            byte[] source=tables??(m.Downloaded==null?null:m.Downloaded.Tables);
            Base=source==null?m.ProjectBindings(Warnings):BindingTables.Parse(source).Links;
            Current=Copy(m.StagedLinks??Base);
            Device=m.Project;
            FromDevice=tables!=null;
            foreach(var co in m.Objects){Known[co.Number]=co;Active.Add(co.Number);}
            foreach(var pair in m.PreviouslyVisible)
                if(!Active.Contains(pair.Key) && Current.ContainsKey(pair.Key))Known[pair.Key]=pair.Value;
        }
        internal int[] Hidden(bool recentOnly){
            return Current.Where(p=>p.Value.Count>0 && !Active.Contains(p.Key) && (!recentOnly || Known.ContainsKey(p.Key)))
                          .Select(p=>p.Key).OrderByDescending(n=>Known.ContainsKey(n)).ThenBy(n=>n).ToArray();
        }
        internal void RemoveInactive(IEnumerable<int> numbers){
            var selected=numbers.Distinct().ToArray();
            if(selected.Length==0)return;
            if(Model.Project!=Device || !Active.SetEquals(Model.Objects.Select(c=>c.Number)) ||
                selected.Any(n=>!Current.ContainsKey(n) || Active.Contains(n)))
                throw new InvalidDataException("对象已变化，请重新核对隐藏绑定。");
            var next=Copy(Current);
            foreach(int n in selected)next.Remove(n);
            Set(next);
        }
        internal void ReplaceDefaults(DefaultBindings replacement){
            if(replacement.Application!=Model.AppId)throw new InvalidDataException("地址表应用不匹配。");
            // Keep hand-entered addresses. Forget only cached suggestions from the previous table.
            if(Defaults!=null){
                foreach(var key in History.Keys.ToList()){
                    var values=History[key];
                    if(values.Count!=1)continue;
                    string[] parts=key.Split(new[]{'/'},4);
                    int number,bits,address;
                    if(parts.Length!=4 || !Int32.TryParse(parts[0],out number) || !Int32.TryParse(parts[2],out bits))continue;
                    var co=new GroupObject{Number=number,Dpt=parts[1],RefId=parts[3],Size=bits<8?bits-1:bits/8+6};
                    if(Defaults.Find(co,out address) && address==values[0])History.Remove(key);
                }
            }
            Defaults=Model.CustomDefaults=replacement;
            Model.PresetsUnsaved=true;
        }
        internal void UpdateTypes(FolderBindings old){
            if(old==null || old.Model!=Model || old.Device!=Device)return;
            foreach(var pair in old.History)History[pair.Key]=pair.Value;
            var changes=new List<string>();
            foreach(var pair in old.Known){
                int n=pair.Key;
                GroupObject co;
                if(!Active.Contains(n)){
                    Known[n]=pair.Value;
                    if(Current.ContainsKey(n))Model.PreviouslyVisible[n]=pair.Value;
                    continue;
                }
                co=Known[n];
                Model.PreviouslyVisible.Remove(n);
                var prior=DefaultBindings.Identity(pair.Value);
                var key=DefaultBindings.Identity(co);
                if(key==prior)continue;
                if(!old.Active.Contains(n) && !old.Current.ContainsKey(n))continue;
                List<int> former,values;
                if(!old.Current.TryGetValue(n,out former))former=new List<int>();
                History[prior]=new List<int>(former);
                Current.Remove(n);
                if(!History.TryGetValue(key,out values)){
                    int ga;
                    values=Defaults!=null && Defaults.Find(co,out ga)?new List<int>{ga}:new List<int>();
                }
                if(values.Count>0 && !values.Intersect(former).Any() && !values.Intersect(Current.Values.SelectMany(v=>v)).Any())
                    Current[n]=new List<int>(values);
                changes.Add("CO "+n+"  "+pair.Value.Dpt+" → "+co.Dpt+"    "+Address(n));
            }
            if(changes.Count==0)return;
            Model.StagedLinks=Copy(Current);Model.LinksUnsaved=true;
            Message=String.Join("，",changes);
        }
        internal bool Changed(int n){
            return BindingTables.Display(Current,n)!=BindingTables.Display(Base,n);
        }
        internal string Address(int n){
            List<int> values;
            if(!Current.TryGetValue(n,out values)||values.Count==0)return "未绑定";
            return BindingTables.Ga(values[0])+(values.Count>1?" +"+(values.Count-1):"");
        }
        private void Set(Dictionary<int,List<int>> next){
            if(Model.Unsupported!=0 || Warnings.Count>0)throw new InvalidDataException(Warnings.FirstOrDefault()??"存在未解析的规则，请核对工程。");
            var active=new HashSet<int>(Model.Objects.Select(o=>o.Number));
            BindingTables.Compile(Model,next.Where(p=>active.Contains(p.Key)).ToDictionary(p=>p.Key,p=>p.Value));
            previous=Current;hadStage=Model.StagedLinks!=null;priorUnsaved=Model.LinksUnsaved;
            Current=next;Model.StagedLinks=Copy(next);Model.LinksUnsaved=true;
        }
        internal void Undo(){
            if(previous==null)return;
            Current=previous;previous=null;
            Model.StagedLinks=hadStage?Copy(Current):null;Model.LinksUnsaved=priorUnsaved;
        }
        internal void Bind(int n,string value){
            if(!Model.Objects.Any(o=>o.Number==n))throw new InvalidDataException("当前对象未启用。");
            var next=Copy(Current);
            if(String.IsNullOrWhiteSpace(value))next.Remove(n);
            else {
                var parsed=Regex.Split(value.Trim(),@"[,，;；\s]+").Select(BindingTables.ParseGa).ToList();
                // Adding an alias or pasting in a different order must not silently switch the sender.
                List<int> prior;
                if(Current.TryGetValue(n,out prior) && prior.Count>0 && parsed.Remove(prior[0]))parsed.Insert(0,prior[0]);
                next[n]=parsed;
            }
            if(BindingTables.Display(next,n)==BindingTables.Display(Current,n))return;
            Set(next);
        }
        internal void SetSending(int number,int ga,bool unlink){
            List<int> addresses;
            if(!Model.Objects.Any(o=>o.Number==number) || !Current.TryGetValue(number,out addresses) || !addresses.Contains(ga))
                throw new InvalidDataException("该地址没有关联当前对象。");
            if(!unlink && addresses[0]==ga)return;
            var next=Copy(Current);
            next[number].Remove(ga);
            if(!unlink)next[number].Insert(0,ga);
            if(next[number].Count==0)next.Remove(number);
            Set(next);
        }
        internal int Fill(IEnumerable<GroupObject> selected){
            if(Defaults==null || Defaults.Application!=Model.AppId)throw new InvalidDataException("请先选择当前产品的默认地址 XML。");
            var next=Copy(Current);var occupied=new HashSet<int>(next.Values.SelectMany(x=>x));
            int added=0,kept=0;
            var skipped=new List<string>();
            foreach(var co in selected.OrderBy(c=>c.Number)){
                if(!Model.Objects.Contains(co))throw new InvalidDataException("对象已变化，请重新选择文件夹。");
                int n=co.Number,ga;
                if(next.ContainsKey(n) && next[n].Count>0){kept++;continue;}
                if(!Defaults.Find(co,out ga)){skipped.Add("CO "+n+" 无匹配类型的默认地址");continue;}
                if(!occupied.Add(ga)){skipped.Add("CO "+n+" 的 "+BindingTables.Ga(ga)+" 已被使用");continue;}
                next[n]=new List<int>{ga};added++;
            }
            if(added>0)Set(next);
            Message="已绑定 "+added+" 个，保留 "+kept+" 个"+(skipped.Count==0?"":"，跳过 "+skipped.Count+" 个    "+String.Join("，",skipped));
            return added;
        }
    }
}
