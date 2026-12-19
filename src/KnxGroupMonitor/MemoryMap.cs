using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace KnxGroupMonitor
{
    internal sealed partial class DynamicModel
    {
        internal IEnumerable<FieldItem> StoredFields(){
            var mapped=new HashSet<string>();
            foreach(var f in Fields){
                if(f.Location==null)continue;
                mapped.Add(f.Definition.Id);
                yield return f;
            }
            foreach(var p in definitions.Values){
                if(mapped.Contains(p.Id) || p.Base!=null || p.Key.StartsWith("MD-",StringComparison.Ordinal))continue;
                var loc=Resolve(p,"");
                if(loc==null)continue;
                yield return new FieldItem{Id=p.Id,Definition=p,Location=loc,Unit=p.Unit,Type=types[p.Type],
                    Label=p.Label,Visible=false,Locked=true};
            }
        }
    }
    internal sealed class MemoryMap
    {
        internal sealed class Field
        {
            internal string Key,Name,Id,OldValue,NewValue;
            internal bool Before,After,StaticOnly;
            internal ParameterLocation Place;
            internal string Visibility {
                get{return StaticOnly?"仅存储定义":Before && After?"前后启用":Before?"目标隐藏":After?"目标启用":"均未启用";}
            }
            internal string Position{
                get{return Place.Offset+"."+Place.Bit+"   "+Place.Width+" 位   掩码 "+Place.Mask.ToString("X2");}
            }
        }
        internal sealed class Cell
        {
            internal int Offset,Address;
            internal string Segment,Old,New,Meaning;
            internal int Xor;
            internal List<Field> Fields;
            internal bool Changed{get{return Old!=New;}}
            internal string Hex{get{return "0x"+Address.ToString("X4");}}
            internal string Bits{get{return Xor<0?"—":Convert.ToString(Xor,2).PadLeft(8,'0');}}
            internal string Summary{
                get{
                    if(Segment!="PAR")return Meaning;
                    if(Fields==null)return "无字段映射";
                    var parts=Fields.Where(f=>!Changed || (f.Place.Mask & Xor)!=0)
                        .OrderByDescending(f=>f.After).ThenByDescending(f=>f.Before)
                        .Select(f=>f.Key+" "+f.Name+(f.After?"":f.StaticOnly?"（仅定义）":f.Before?"（目标隐藏）":"（未启用）")).Distinct();
                    string names=String.Join("  /  ",parts);
                    return names.Length==0?"无字段覆盖变化位":names;
                }
            }
            internal int Unmapped{
                get{
                    if(!Changed || Segment!="PAR")return 0;
                    int mask=0;
                    if(Fields!=null)foreach(var f in Fields)if(f.Before || f.After)mask|=f.Place.Mask;
                    return Xor & ~mask;
                }
            }
            internal string Detail(){
                var s=new StringBuilder();
                s.AppendLine(Segment+"  "+Hex+"    偏移 "+Offset+"    "+Old+" → "+New+"    变化位 "+Bits);
                if(Fields==null)s.AppendLine(Summary);
                else foreach(var f in Fields.OrderByDescending(f=>f.After).ThenByDescending(f=>f.Before)){
                    string change=(Xor & f.Place.Mask)!=0?"本字节有变化":"本字节未变化";
                    s.AppendLine(f.Key+"  "+f.Name+"    "+f.Position+"    "+f.Visibility+"    "+change);
                    s.AppendLine("    "+f.OldValue+"  →  "+f.NewValue+"    "+f.Id);
                }
                if(Unmapped!=0)s.AppendLine("未被启用字段覆盖的变化位    0x"+Unmapped.ToString("X2"));
                return s.ToString();
            }
            internal bool Matches(string q){
                if(q.StartsWith("0x",StringComparison.OrdinalIgnoreCase))return Hex.Equals(q,StringComparison.OrdinalIgnoreCase);
                if(System.Text.RegularExpressions.Regex.IsMatch(q,@"^[A-Za-z]+-\d+$"))
                    return Fields!=null && Fields.Any(f=>f.Key.Equals(q,StringComparison.OrdinalIgnoreCase));
                if(System.Text.RegularExpressions.Regex.IsMatch(q,@"^[0-9]+$"))return Offset.ToString()==q;
                if(System.Text.RegularExpressions.Regex.IsMatch(q,@"^CO \d+$",System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    return Meaning!=null && Meaning.IndexOf(q+" ",StringComparison.OrdinalIgnoreCase)>=0;
                return q.Length==0 || Hex.Equals(q,StringComparison.OrdinalIgnoreCase) ||
                    Offset.ToString()==q || Summary.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0 ||
                    (Fields!=null && Fields.Any(f=>f.Id.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0 ||
                        f.Key.Equals(q,StringComparison.OrdinalIgnoreCase) || f.Name.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0));
            }
        }
        internal readonly List<Cell> Cells=new List<Cell>();
        internal readonly List<Field> Fields=new List<Field>();
        internal readonly string AppId,Source,Target,DefinitionHash;
        internal readonly byte[] Original,Result;
        private readonly Dictionary<string,Field> byId=new Dictionary<string,Field>();
        internal readonly Dictionary<string,byte[]> From=new Dictionary<string,byte[]>(),To=new Dictionary<string,byte[]>();
        internal int ChangedCount {get{return Cells.Count(c=>c.Changed);}}
        internal int UnmappedCount {get{return Cells.Count(c=>c.Unmapped!=0);}}
        static void Check(bool ok,string message){if(!ok)throw new InvalidDataException(message);}
        internal static byte[] ReadParameterFile(string path){
            using(var stream=File.OpenRead(path)){
                Check(stream.Length==4096,"请选择完整的 4,096 字节 PIR 参数快照。");
                using(var reader=new BinaryReader(stream)){
                    var value=reader.ReadBytes(4096);
                    Check(value.Length==4096,"文件读取不完整。");
                    return value;
                }
            }
        }
        internal static MemoryMap FromDirectory(ApplicationSummary app,byte[] restore,string dir){
            string before=Path.Combine(dir,"original");
            if(!Directory.Exists(before))before=Path.Combine(dir,"expected");
            string after=Path.Combine(dir,"target");
            var a=ReadImage(before);var b=ReadImage(after);
            return new MemoryMap(app,restore,a.Parameters,b.Parameters,Path.GetFileName(dir)+" / "+Path.GetFileName(before),
                Path.GetFileName(dir)+" / target（计划）",a.Tables,b.Tables);
        }
        static ApplicationImage ReadImage(string folder){
            var data=ReadParameterFile(Path.Combine(folder,"parameters.bin"));
            string file=Path.Combine(folder,"bindings.bin");
            Check(new FileInfo(file).Length<=4758,"表文件过大。");
            var tables=File.ReadAllBytes(file);
            string digest=Path.Combine(folder,"digest.txt");
            Check(File.Exists(digest) && new FileInfo(digest).Length<512 &&
                String.Equals(File.ReadAllText(digest).Trim(),ApplicationImage.Digest(data)+" "+ApplicationImage.Digest(tables),StringComparison.OrdinalIgnoreCase),
                "快照摘要缺失或不匹配。");
            return new ApplicationImage{Parameters=data,Tables=tables};
        }
        private static string Format(FieldItem f,byte[] data){
            string raw=f.Location.Decode(data);
            if(raw==null)return "无效编码";
            try{
                var display=f.Type.Format(f.Type.Validate(raw),f.Unit);
                return display==raw?raw:display+" ["+raw+"]";
            }catch(Exception){return raw+"（未通过字段校验）";}
        }
        private void Capture(DynamicModel m,bool before){
            Check(m.Unsupported==0,"存在无法解析的动态规则。");
            foreach(var f in m.StoredFields()){
                var l=f.Location;
                if(l==null)continue;
                string id=f.Id+"@"+l.Offset+"."+l.Bit+"/"+l.Width;
                Field field;
                if(!byId.TryGetValue(id,out field)){
                    field=new Field{Key=f.Definition.Key,Name=f.Label,Place=l,Id=f.Id,StaticOnly=f.Id==f.Definition.Id,
                        OldValue=Format(f,Original),NewValue=Format(f,Result)};
                    byId.Add(id,field);Fields.Add(field);
                    for(int i=l.Offset;i<l.Offset+l.Bytes;i++){
                        var c=Cells[i];
                        if(c.Fields==null)c.Fields=new List<Field>();
                        c.Fields.Add(field);
                    }
                }
                if(before)field.Before|=f.Visible;else field.After|=f.Visible;
            }
        }
        private static int Word(byte[] b,int offset){return (b[offset]<<8)|b[offset+1];}
        private static string Meaning(BindingTables tables,string segment,int pos,Dictionary<int,string> names){
            byte[] b=segment=="ADT"?tables.Adt:segment=="AST"?tables.Ast:tables.Cot;
            if(pos>=b.Length)return "未占用";
            if(pos<2)return "表项数 "+Word(b,0);
            int slot=(pos-2)/(segment=="AST"?4:2)+1;
            if(segment=="ADT")return "地址 #"+slot+"   "+BindingTables.Ga(Word(b,slot*2));
            if(segment=="AST"){
                int start=2+4*(slot-1),idx=Word(b,start);
                return "关联 #"+slot+"   CO "+Word(b,start+2)+" → "+BindingTables.Ga(Word(tables.Adt,idx*2));
            }
            string label;
            return "CO "+slot+"   "+(names.TryGetValue(slot,out label)?label:"未启用")+"   "+(pos%2==0?"标志":"大小");
        }
        private void Segment(string name,int address,byte[] a,byte[] b,Func<int,string> explain){
            From.Add(name,a);To.Add(name,b);
            for(int i=0;i<Math.Max(a.Length,b.Length);i++)
                Cells.Add(new Cell{Segment=name,Address=address+i,Offset=i,Old=i<a.Length?a[i].ToString("X2"):"—",
                    New=i<b.Length?b[i].ToString("X2"):"—",Xor=i<a.Length && i<b.Length?a[i]^b[i]:-1,
                    Meaning=explain==null?null:explain(i)});
        }
        // With a null target, compile a new parameter image from the user's draft.
        // Imported data never becomes the editor's live snapshot.
        internal MemoryMap(ApplicationSummary app,byte[] restore,byte[] original,byte[] target,string source,string label,
            byte[] previousTables=null,byte[] targetTables=null)
        {
            var m=app.Model;
            Check(m.VerifiedSource && app.Mask=="MV-07B0","未验证此应用的参数布局。");
            Check(original!=null && original.Length==4096 && (target==null || target.Length==4096),"参数区长度不符。");
            Check((previousTables==null)==(targetTables==null),"表对照缺少原始值或目标值。");
            DefinitionHash=m.SourceHash;AppId=app.Id;Source=source;Target=label;
            Original=(byte[])original.Clone();
            var draft=new Dictionary<string,string>(m.Draft);
            try{
                if(target==null){
                    m.Recalculate(Original);
                    var plan=m.Compile(true);
                    Check(plan.After!=null && plan.Reasons.Count==0,String.Join("\r\n",plan.Reasons));
                    target=plan.After;
                }
                Result=(byte[])target.Clone();
                Segment("PAR",0x2298,Original,Result,null);
                m.Draft.Clear();
                m.Recalculate(Original);Capture(m,true);
                var prior=m.Objects.GroupBy(o=>o.Number).ToDictionary(g=>g.Key,g=>g.First().Label);
                m.Recalculate(Result);Capture(m,false);
                var next=m.Objects.GroupBy(o=>o.Number).ToDictionary(g=>g.Key,g=>g.First().Label);
                if(previousTables!=null){
                    var a=BindingTables.Parse(previousTables);var b=BindingTables.Parse(targetTables);
                    foreach(var t in new[]{a,b})Check(t.Cot.Length==554 && t.Adt.Length<=1402 && t.Ast.Length<=2802,"PIR 表长度超界。");
                    Action<string,int,byte[],byte[]> add=(key,address,x,y)=>Segment(key,address,x,y,i=>{
                        string left=Meaning(a,key,i,prior),right=Meaning(b,key,i,next);
                        return left==right?left:left+" → "+right;
                    });
                    add("COT",0x206e,a.Cot,b.Cot);add("AST",0x157c,a.Ast,b.Ast);add("ADT",0x1002,a.Adt,b.Adt);
                }
            }finally{
                m.Draft.Clear();foreach(var p in draft)m.Draft[p.Key]=p.Value;
                m.Recalculate(restore);
            }
        }
        private static string Csv(params object[] data){
            return String.Join(",",data.Select(x=>{
                string v=Convert.ToString(x)??"";
                if(v.Length>0 && "=+-@\t\r".Contains(v[0]))v="'"+v;
                return "\""+v.Replace("\"","\"\"")+"\"";
            }));
        }
        internal string Export(string parent){
            var dir=Path.Combine(parent,"PIR-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,5));
            Directory.CreateDirectory(dir);
            var meta=new StringBuilder();
            meta.AppendLine("PIR 只读对照。未验证设备身份，不能直接用于下载。");
            meta.AppendLine(AppId+"    定义 SHA-256 "+DefinitionHash);
            meta.AppendLine("原始    "+Source+"\r\n目标    "+Target);
            foreach(string seg in From.Keys){
                foreach(bool before in new[]{true,false}){
                    var data=before?From[seg]:To[seg];
                    string name=seg+(before?"-before.bin":"-after.bin");
                    File.WriteAllBytes(Path.Combine(dir,name),data);
                    meta.AppendLine(name+"    "+data.Length+" B    CRC "+ApplicationImage.Crc(data).ToString("X4")+
                        "    SHA-256 "+ApplicationImage.Digest(data));
                }
            }
            meta.AppendLine("变化位置 "+ChangedCount+"    含未映射变化位的位置 "+UnmappedCount);
            File.WriteAllText(Path.Combine(dir,"summary.txt"),meta.ToString(),Encoding.UTF8);
            using(var output=new StreamWriter(Path.Combine(dir,"bytes.csv"),false,Encoding.UTF8)){
                output.WriteLine("段,地址,十进制偏移,原始HEX,目标HEX,变化位MSB优先,未映射变化位,关联字段或对象");
                foreach(var c in Cells)output.WriteLine(Csv(c.Segment,c.Hex,c.Offset,c.Old,c.New,c.Bits,"0x"+c.Unmapped.ToString("X2"),c.Summary));
            }
            using(var output=new StreamWriter(Path.Combine(dir,"fields.csv"),false,Encoding.UTF8)){
                output.WriteLine("参数编号,名称,地址,偏移,起始位MSB优先,位宽,每字节掩码,启用情况,原始解码,目标解码,实例引用");
                foreach(var f in Fields)output.WriteLine(Csv(f.Key,f.Name,Cells[f.Place.Offset].Hex,f.Place.Offset,
                    f.Place.Bit,f.Place.Width,"0x"+f.Place.Mask.ToString("X2"),f.Visibility,f.OldValue,f.NewValue,f.Id));
            }
            return dir;
        }
    }
}
