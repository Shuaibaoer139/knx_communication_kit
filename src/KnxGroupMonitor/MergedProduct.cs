using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace KnxGroupMonitor
{
    internal sealed partial class DynamicModel
    {
        internal string MergedIdentity;
        private readonly Dictionary<string,string> assigned=new Dictionary<string,string>();
        internal bool IsRegisteredMerged {
            get {return AppId=="M-0085_A-00B3-10-A999" &&
                SourceHash=="2b6d27fae42e6e4ec2f74c5c58fab2f150fb03572706b8e34ffdf1b3b0d184a1";}
        }
        internal bool MergedLayout(ApplicationSummary app) {
            return IsRegisteredMerged && app.Model==this && app.Id==AppId &&
                Layout.Problem(app)==null && Layout.Slots==MaxObject && Layout.Parameters==6144 &&
                segment==AppId+"_RS-04-00000" && productData!=null && productData.Length==6144 &&
                comparisons.Count==101 && MaxObject==444 && AddressLimit==700 && AssociationLimit==700;
        }

        // Pure selectors for CS24FA (combination 0). Bind inputs and outputs by the
        // database's aliases. These affect which objects may actually receive a GA.
        private readonly Dictionary<string,Func<string,string>> selectors=new Dictionary<string,Func<string,string>>();
        private void ReadSelector(System.Xml.XmlReader reader,string id){
            string calc=id.Substring("M-0085_A-00B3-10-A999_".Length);
            var refsByName=new Dictionary<string,string>();
            using(var subtree=reader.ReadSubtree())
                while(subtree.Read())if(subtree.NodeType==System.Xml.XmlNodeType.Element && subtree.LocalName=="ParameterRefRef"){
                    string alias=subtree.GetAttribute("AliasName");
                    if(alias!=null)refsByName[alias]=subtree.GetAttribute("RefId");
                }
            Func<string,string,string> input=(alias,scope)=>Value(refsByName[alias],scope);
            switch(calc){
                case "PC-1": case "PC-2": case "PC-3": case "PC-4": case "PC-5": case "PC-6":
                case "PC-7": case "PC-8": case "PC-19": case "PC-20":
                    selectors[refsByName["p3"]]=s=>input("p0",s)=="1"?input("p2",s):input("p1",s);
                    break;
                case "PC-24": case "PC-25": case "PC-26": case "PC-28":
                    selectors[refsByName["p0"]]=s=>input("p1",s)=="1"?input("p2",s):input("p3",s);
                    break;
                case "PC-9": case "MD-4_PC-1":
                    for(int i=0;i<5;i++){
                        string a="p"+(i*2+1),b="p"+(i*2+2);
                        selectors[refsByName["p"+(11+i)]]=s=>input(a,s)=="0" || input(b,s)=="0"?"1":"0";
                    }
                    break;
                case "PC-10":
                    selectors[refsByName["p3"]]=s=>input("p1",s)=="1" || input("p2",s)=="1"?"1":"0";
                    break;
            }
        }

        // Read named, numeric constraints from the registered XML. Never run script from a package.
        private sealed class Comparison {
            internal string Function,Name;
            internal readonly SortedDictionary<string,string> References=new SortedDictionary<string,string>();
            internal bool Accept(int[] v){
                switch(Function){
                    case "ModeCompare": return v[0]<=v[1];
                    case "ThreeParaCompare_1": return v[0]<=v[2] && v[2]<=v[1];
                    case "RTCSetTempInitialCompare":
                        return 2*v[1]<=20+v[0] && 20+v[0]<=2*v[2];
                    case "MinMaxCompare":case "FanCompare":case "ThreeParaCompare":
                    case "FourParaCompare":case "FiveParaCompare":case "SixParaCompare":
                        for(int i=1;i<v.Length;i++)if(v[i-1]>=v[i])return false;
                        return true;
                    default:throw new InvalidDataException("未支持的参数校验 "+Function);
                }
            }
        }
        private readonly List<Comparison> comparisons=new List<Comparison>();
        private void ReadComparison(System.Xml.XmlReader reader){
            var rule=new Comparison{Function=reader.GetAttribute("ValidationFunc"),Name=reader.GetAttribute("Name")};
            using(var x=reader.ReadSubtree())
                while(x.Read())if(x.NodeType==System.Xml.XmlNodeType.Element && x.LocalName=="ParameterRefRef")
                    rule.References.Add(x.GetAttribute("AliasName"),x.GetAttribute("RefId"));
            comparisons.Add(rule);
        }
        private void CheckMergedRules(HashSet<string> instances){
            var shownFields=Fields.Where(x=>x.Visible).GroupBy(x=>x.Id).ToDictionary(g=>g.Key,g=>g.First());
            foreach(var rule in comparisons){
                foreach(var scope in instances.Concat(new[]{""})){
                    var keys=rule.References.Values.Select(x=>scope+x).ToArray();
                    if(!keys.All(shownFields.ContainsKey))continue;
                    var args=keys.Select(k=>Int32.Parse(shownFields[k].Value,CultureInfo.InvariantCulture)).ToArray();
                    if(!rule.Accept(args))
                        throw new InvalidDataException("参数组合不符合产品约束："+rule.Name+" ("+
                            String.Join(", ",keys.Select(k=>shownFields[k].Definition.Key+"="+shownFields[k].Value))+")");
                }
            }
            // The B/C warning is a calculation, separate from the validation collection.
            var main=Fields.Where(f=>f.Visible && !f.Id.Contains("/")).GroupBy(f=>f.Definition.Key)
                .ToDictionary(g=>g.Key,g=>g.First().Value);
            Func<string,int> number=k=>main.ContainsKey(k)?Int32.Parse(main[k],CultureInfo.InvariantCulture):0;
            if(number("P-88")>0 && ((number("P-57")>0 && number("P-71")>=number("P-88")) ||
                (number("P-72")>0 && number("P-86")>=number("P-88"))))
                throw new InvalidDataException("请核对 B/C 延迟和存在保持时间。");
        }

        // Read snapshots and downloads share a baseline only if the editor can reproduce
        // every byte. A default value or a hidden parameter must never silently replace data.
        internal void AcceptSnapshot(ApplicationSummary app,string address,string reply){
            string[] parts=reply.Split('|');
            if(!MergedLayout(app) || parts.Length!=9 || parts[0]!="RESULT" || parts[1]!="IMAGE" ||
               parts[2]!=address || parts[3]!=Layout.Application ||
               !System.Text.RegularExpressions.Regex.IsMatch(parts[4],@"\A0085[0-9A-F]{8}\z"))
                throw new InvalidDataException("读取未完成，请核对设备、应用与连接。");
            if(Draft.Count!=0 || StagedLinks!=null)
                throw new InvalidDataException("请先保存本地修改，再读取设备。");
            var par=Convert.FromBase64String(parts[8]);
            var tables=Convert.FromBase64String(parts[5]).Concat(Convert.FromBase64String(parts[6]))
                .Concat(Convert.FromBase64String(parts[7])).ToArray();
            if(par.Length!=Layout.Parameters)throw new InvalidDataException("设备参数长度不匹配。");
            var previous=Downloaded;
            try{
                Downloaded=new ApplicationImage{Parameters=par,Tables=tables,Source="设备读取"};
                var rebuilt=MergedImage(app,false);
                if(!par.SequenceEqual(rebuilt.Parameters) || !tables.SequenceEqual(rebuilt.Tables))
                    throw new InvalidDataException("当前库不能完整还原实机配置。已保留原页面，未替换下载基线。");
                MergedIdentity=address+"|07B0|"+parts[3]+"|"+parts[4];
            }catch{
                Downloaded=previous;Recalculate(null);throw;
            }
        }

        // Materialize the database image. Non-union fields have static defaults;
        // only active union members and instantiated module slots own storage.
        internal ApplicationImage MergedImage(ApplicationSummary app,bool partial){
            if(!MergedLayout(app))throw new InvalidDataException("未核对的产品或段布局。");
            if(partial && Downloaded==null)throw new InvalidDataException("请先完成本窗口的全部下载。");
            Recalculate(null);
            if(Unsupported!=0 || CatalogError!=null)throw new InvalidDataException(CatalogError??"存在未解析的产品条件。");
            var pending=new HashSet<string>(Draft.Keys);
            var active=new Dictionary<string,string>();
            var instances=new HashSet<string>();
            foreach(var field in Fields.Where(f=>f.Visible)){
                var scope=field.Id.Substring(0,field.Id.LastIndexOf('/')+1);
                if(scope.Length!=0)instances.Add(scope);
                var def=field.Definition;
                string key=scope+def.Id,old;
                if(active.TryGetValue(key,out old) && old!=field.Value)
                    throw new InvalidDataException("引用取值冲突 "+def.Key);
                active[key]=field.Value;
                if(pending.Remove(field.Id) && (field.Locked || def.Segment!=segment))
                    throw new InvalidDataException("参数不可写 "+def.Key);
            }
            if(pending.Count!=0)throw new InvalidDataException("存在已隐藏的参数更改，请先撤销。");
            CheckMergedRules(instances);
            var bytes=(byte[])productData.Clone();
            var masks=new byte[bytes.Length];
            foreach(var def in definitions.Values){
                if(def.Segment!=segment)continue;
                if(def.Base==null)PutMerged(def,"",active,bytes,masks);
                else foreach(var scope in instances)
                    if(positions.ContainsKey(scope+def.Base))PutMerged(def,scope,active,bytes,masks);
            }
            var issues=new List<string>();
            var links=StagedLinks??(Downloaded==null?ProjectBindings(issues):BindingTables.Parse(Downloaded.Tables).Links);
            if(issues.Count!=0)throw new InvalidDataException(issues[0]);
            var tables=BindingTables.Compile(this,links);
            return new ApplicationImage{Parameters=bytes,Tables=tables.Adt.Concat(tables.Ast).Concat(tables.Cot).ToArray(),
                Original=Downloaded,Source=AppId};
        }
        private void PutMerged(ParameterDefinition def,string scope,Dictionary<string,string> active,byte[] bytes,byte[] masks){
            string value;
            if(!active.TryGetValue(scope+def.Id,out value)){
                if(def.InUnion)return;
                value=def.Default;
            }
            var t=types[def.Type];
            if(t.Kind=="TypeText"){
                int size=Int32.Parse(t.Bits,CultureInfo.InvariantCulture)/8;
                int offset=Int32.Parse(def.Offset,CultureInfo.InvariantCulture)+(def.Base==null?0:positions[scope+def.Base]);
                var utf=Encoding.UTF8.GetBytes(t.Validate(value));
                if(offset<0 || def.Bit!="0" || size<=0 || offset>bytes.Length-size || utf.Length>size)
                    throw new InvalidDataException("文本地址或长度错误 "+def.Key);
                for(int j=0;j<size;j++){
                    if(masks[offset+j]!=0)throw new InvalidDataException("文本存储重叠 "+def.Key);
                    masks[offset+j]=255;bytes[offset+j]=j<utf.Length?utf[j]:(byte)0;
                }
                return;
            }
            if(t.Kind=="TypeFloat"){
                var loc=Resolve(def,scope);
                if(loc==null || !loc.Float || masks[loc.Offset]!=0 || masks[loc.Offset+1]!=0)
                    throw new InvalidDataException("无效浮点位置 "+def.Key);
                string v=Decimal.Parse(value,NumberStyles.Float,CultureInfo.InvariantCulture).ToString("G29",CultureInfo.InvariantCulture);
                loc.Encode(bytes,v);
                if(loc.Decode(bytes)!=v)throw new InvalidDataException("浮点值无法精确表示 "+def.Key);
                masks[loc.Offset]=masks[loc.Offset+1]=255;
                return;
            }
            EncodeProductField(def,scope,active,bytes,masks);
        }
    }
}
