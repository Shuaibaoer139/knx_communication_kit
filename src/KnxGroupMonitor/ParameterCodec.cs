using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace KnxGroupMonitor
{
    // Database BitOffset starts at the MSB. All offsets are relative to the approved segment.
    internal sealed class ParameterLocation
    {
        internal int Offset, Bit, Width;
        internal bool Signed, Float;
        internal int Bytes { get { return (Width+7)/8; } }
        internal int Shift { get { return Width<8 ? 8-Bit-Width : 0; } }
        internal byte Mask { get { return Width>=8?(byte)255:(byte)(((1<<Width)-1)<<Shift); } }

        internal string Decode(byte[] data)
        {
            if (data==null || Offset<0 || Offset>data.Length-Bytes) return null;
            long v=0;
            for(int i=0;i<Bytes;i++) v=(v<<8)|data[Offset+i];
            if(Width<8) v=(v&Mask)>>Shift;
            if(Float)
            {
                if(v==0x7fff) return null;
                int mantissa=(int)(v&2047);
                if((v&32768)!=0) mantissa-=2048;
                return (mantissa*(1<<((int)(v>>11)&15))/100m).ToString("G29",CultureInfo.InvariantCulture);
            }
            if(Signed && (v&(1L<<(Width-1)))!=0) v-=1L<<Width;
            return v.ToString(CultureInfo.InvariantCulture);
        }

        internal void Encode(byte[] data,string raw)
        {
            if (Offset<0 || Offset>data.Length-Bytes) throw new InvalidDataException("参数地址超界。");
            long v;
            if(Float)
            {
                decimal n=Decimal.Parse(raw,NumberStyles.Float,CultureInfo.InvariantCulture)*100;
                int exp=0;
                while((n < -2048 || n>2047) && exp<15) { n/=2; exp++; }
                int m=(int)Decimal.Round(n,0,MidpointRounding.AwayFromZero);
                if(m < -2048 || m>2047) throw new InvalidDataException("DPT 9 超出范围。");
                v=(m<0?32768:0)|(exp<<11)|(m&2047);
                if(v==32767) throw new InvalidDataException("DPT 9 无效编码。");
            }
            else
            {
                v=Int64.Parse(raw,CultureInfo.InvariantCulture);
                long limit=1L<<(Signed?Width-1:Width);
                if (v >= limit || v < (Signed?-limit:0)) throw new InvalidDataException("数值超过位宽。");
            }
            if(Width<8) data[Offset]=(byte)((data[Offset]&~Mask)|(((int)v<<Shift)&Mask));
            else for(int i=Bytes-1;i>=0;i--) { data[Offset+i]=(byte)v; v>>=8; }
        }
    }

    internal sealed class ParameterPlan
    {
        internal byte[] Before, After;
        internal int ByteCount, FieldCount;
        internal readonly List<string> Reasons=new List<string>();
        internal readonly List<string> Lines=new List<string>();
        internal bool Allowed { get { return ByteCount>0 && Reasons.Count==0; } }
        internal string Summary()
        {
            StringBuilder b=new StringBuilder();
            b.AppendLine(FieldCount+" 项设定    ·    "+ByteCount+" 个字节变化");
            foreach(var reason in Reasons) b.AppendLine("未就绪    "+reason);
            foreach(var line in Lines) b.AppendLine(line);
            if (Before!=null && After!=null)
                for(int i=0;i<Before.Length;i++)
                    if(Before[i]!=After[i]) b.AppendFormat("0x{0:X4}     {1:X2} → {2:X2}\r\n",0x2298+i,Before[i],After[i]);
            return b.ToString();
        }
    }

    internal sealed partial class DynamicModel
    {
        private string segment;
        private readonly Dictionary<string,int> positions=new Dictionary<string,int>();
        private readonly Dictionary<string,string> liveValues=new Dictionary<string,string>();
        private readonly HashSet<string> computed=new HashSet<string>();
        private readonly HashSet<string> activeObjects=new HashSet<string>();
        private HashSet<string> baselineObjects;
        private HashSet<string> baselineFields;
        private bool useNewDefaults;
        internal string SourceHash;
        internal bool VerifiedSource { get { return SourceHash=="c915ddb6597831e089d390a57c345c763c36f4b7de3199269939546c8e758679" ||
            SourceHash=="0ce40d2fc2eb4d3dc142ba8d2f42e1869b013bb574d4d91e89c559c32ce484de"; } }

        internal bool CombinedDimmer {
            get {return AppId=="M-0337_A-F023-02-31B3" &&
                (SourceHash=="adf62184ea76950d633d9692fe8ecda5f3d462c9de66c661f0867af6e5ffacb0" ||
                 SourceHash=="4f292eb6bd50898b122bf5722d2b7a3bc7a39ee59e40baea5836f7098214da25");}
        }
        internal bool IsDimmer {
            get {return CombinedDimmer || AppId=="M-0337_A-F023-01-EA18" &&
                SourceHash=="7ee7596ff877eeed8815ef408e3c10e9aa57313b2df41549c0313a2a3042e169";}
        }

        // F023 has a complete 275- or 547-byte product image, with MSB-first sub-byte fields.
        // Do not expose PIR's parameter editor, memory map or recovery commands here.
        internal ApplicationImage DimmerImage(ApplicationSummary app,bool partial){
            bool dual=CombinedDimmer;
            int slots=dual?89:45;
            string digest=dual?"599CDE7E4DEEDC241EEC9A0B4D7F42F026FFB597A28DC908386ECA7321EFB20C":
                "90AE33AB7A0A05300060E54D95DAFB14975225A62525AE69CA0AD004910FAC80";
            if(!IsDimmer || app.Model!=this || app.Mask!="MV-07B0" || app.Style!="MergedProcedure" ||
                AddressLimit!=slots || AssociationLimit!=slots || MaxObject!=slots || productData==null ||
                productData.Length!=(dual?547:275) || ApplicationImage.Digest(productData)!=digest)
                throw new InvalidDataException("调光器 F023 的工程版本或参数布局未通过核对。");
            if(Project!=null && !String.IsNullOrEmpty(Project.Address) && Project.Address!="1.1.1")
                throw new InvalidDataException("工程设备不是 1.1.1，未开始下载。");
            if(partial && Downloaded==null)throw new InvalidDataException("请先在本窗口完成一次全部下载。");
            Recalculate(null);
            if(Unsupported!=0)throw new InvalidDataException("存在未解析的调光器配置条件。");
            var values=new Dictionary<string,string>();
            var pending=new HashSet<string>(Draft.Keys);
            foreach(var f in Fields){
                if(!f.Visible)continue;
                if(pending.Remove(f.Id) && (f.Locked || f.Location==null && f.Type.Kind!="TypeText"))
                    throw new InvalidDataException(f.Definition.Key+" 当前不能下载。");
                if(f.Location==null)continue;
                string previous;
                if(values.TryGetValue(f.Definition.Id,out previous) && previous!=f.Value)
                    throw new InvalidDataException(f.Definition.Key+" 有不同的活动值。");
                values[f.Definition.Id]=f.Value;
            }
            if(pending.Count>0)throw new InvalidDataException("请先核对已隐藏的修改："+String.Join("、",pending));
            var par=(byte[])productData.Clone();
            var used=new byte[par.Length];
            int count=0;
            foreach(var def in definitions.Values){
                if(def.Segment!=segment)continue;
                var loc=Resolve(def,"");
                if(loc==null || loc.Offset+loc.Bytes>par.Length || loc.Decode(productData)!=def.Default)
                    throw new InvalidDataException(def.Key+" 的地址或出厂编码与签名工程不符。");
                // Keep inactive fields from the last known image for incremental changes.
                if(!values.ContainsKey(def.Id) && Downloaded!=null)
                    values[def.Id]=loc.Decode(Downloaded.Parameters);
                EncodeProductField(def,"",values,par,used);
                count++;
            }
            if(count!=(dual?805:405) || ((par[0]&63)!=0x22 && !(dual && (par[0]&63)==0x23)))throw new InvalidDataException("调光器参数数量、产品类型或输出制式不符。");
            var issues=new List<string>();
            var links=StagedLinks??(Downloaded==null?ProjectBindings(issues):BindingTables.Parse(Downloaded.Tables).Links);
            if(issues.Count!=0)throw new InvalidDataException(issues[0]);
            var t=BindingTables.Compile(this,links);
            if(t.Cot.Length!=2+slots*2)throw new InvalidDataException("通信对象表应为 "+slots+" 个槽位。");
            return new ApplicationImage{Parameters=par,Tables=t.Adt.Concat(t.Ast).Concat(t.Cot).ToArray(),
                Original=Downloaded,Source=AppId};
        }

        internal ParameterLocation Resolve(ParameterDefinition p,string scope)
        {
            int start,bit,width;
            ValueTypeInfo t;
            if(String.IsNullOrEmpty(segment) || p.Segment!=segment || !types.TryGetValue(p.Type,out t)
                || !Int32.TryParse(p.Offset,out start) || !Int32.TryParse(p.Bit,out bit) || start<0 || bit<0) return null;
            int limit=IsRegisteredMerged && productData!=null?productData.Length:4096;
            bool fp=t.Kind=="TypeFloat" && t.EncodingName=="DPT 9";
            if(fp) width=16;
            else if(!Int32.TryParse(t.Bits,out width) || (width!=1 && width!=4 && width!=8 && width!=16 && width!=24 && width!=32 && !((IsDimmer || IsRegisteredMerged) && width>=2 && width<=7))) return null;
            if(width>=8 ? bit!=0 : bit>8-width) return null;
            if(p.Base!=null)
            {
                int off;
                if(scope.Length==0 || !positions.TryGetValue(scope+p.Base,out off) || off<0 || off>=limit || start>=limit-off) return null;
                start+=off;
            }
            if(start>limit-(width+7)/8) return null;
            return new ParameterLocation{Offset=start,Bit=bit,Width=width,Signed=t.Signed,Float=fp};
        }

        internal ApplicationImage Downloaded;
        internal string ReadValue(ParameterDefinition p,string scope,bool allowDownloaded=false)
        {
            var bytes=sample??(allowDownloaded && Downloaded!=null?Downloaded.Parameters:null);
            if (bytes==null) return null;
            string key=scope+p.Id,raw;
            if(liveValues.TryGetValue(key,out raw)) return raw;
            var loc=Resolve(p,scope);
            raw=loc==null?null:loc.Decode(bytes);
            if(raw!=null)
            {
                try { raw=types[p.Type].Validate(raw); }
                catch(InvalidDataException) { raw=null; }
            }
            liveValues[key]=raw;
            return raw;
        }

        internal void Recalculate(byte[] bytes)
        {
            // The visible draft can hide other fields. Evaluate the unedited device separately.
            var copy=new Dictionary<string,string>(Draft);
            Draft.Clear();
            try {
                Evaluate(bytes);
                baselineObjects=new HashSet<string>(activeObjects);
                baselineFields=new HashSet<string>();
                foreach(var f in Fields) if(f.Visible) baselineFields.Add(f.Id);
            }
            finally { foreach(var p in copy) Draft[p.Key]=p.Value; }
            if(copy.Count>0){
                useNewDefaults=true;
                try { Evaluate(bytes); }
                finally { useNewDefaults=false; }
            }
        }

        private static readonly string[] Begin={"P-47","P-63","P-79","P-358","P-372","P-510"};
        private static readonly string[] End={"P-100","P-115","P-131","P-368","P-421","P-515"};
        private static readonly string[] On={"UP-212","UP-28","UP-352","UP-574","UP-255","UP-362","UP-395","UP-444"};
        private static readonly string[] Off={"UP-213","UP-349","UP-361","UP-575","UP-256","UP-394","UP-443","UP-505"};
        private static bool PirRuleField(string k)
        {
            return Array.IndexOf(Begin,k)>=0 || Array.IndexOf(End,k)>=0 || Array.IndexOf(On,k)>=0 || Array.IndexOf(Off,k)>=0
                || k=="P-62" || k=="P-78" || k=="P-95" || k=="P-179" || k=="P-180" || k=="P-224" || k=="P-225";
        }
        private void CheckPirRules(ParameterPlan plan)
        {
            // Only implement known PIR constraints. Never run script text from the package.
            var values=new Dictionary<string,int>();
            foreach(var f in Fields) {
                if(!f.Visible)continue;
                int v;
                if(Int32.TryParse(f.Value,out v)) values[f.Definition.Key]=v;
            }
            foreach(string[] limits in new[]{new[]{"P-179","P-180"},new[]{"P-224","P-225"},new[]{"P-280","P-281"}})
                if(values.ContainsKey(limits[0]) && values.ContainsKey(limits[1]) && values[limits[0]]>=values[limits[1]])
                    plan.Reasons.Add(limits[0]+" 必须小于 "+limits[1]);
            if(values.ContainsKey("P-95"))
                foreach(string delay in new[]{"P-62","P-78"})
                    if(values.ContainsKey(delay) && values[delay]>=values["P-95"])
                        plan.Reasons.Add(delay+" 延时必须小于 P-95 保持时间。");
            foreach(var pair in new[]{Tuple.Create(On,Begin),Tuple.Create(Off,End)})
                foreach(string name in pair.Item1){
                    int trigger;
                    if(!values.TryGetValue(name,out trigger) || trigger==0)continue;
                    if(trigger<1 || trigger>pair.Item2.Length) {plan.Reasons.Add(name+" 触发源超出范围。");continue;}
                    string source=pair.Item2[trigger-1];
                    if(values.ContainsKey(source) && values[source]==0)
                        plan.Reasons.Add(name+" 选择的触发源 "+source+" 已停用。");
                }
        }

        // Build from a verified database. The segment data supplies padding, not encoded defaults.
        internal byte[] ProductParameters()
        {
            if(!VerifiedSource || productData==null || productData.Length!=4096 || Unsupported!=0)
                throw new InvalidDataException("该数据库缺少已核对的 PIR 参数段，未开始下载。");
            var rules=new ParameterPlan();
            CheckPirRules(rules);
            if(rules.Reasons.Count>0)throw new InvalidDataException(String.Join("\r\n",rules.Reasons));
            var pending=new HashSet<string>(Draft.Keys);
            foreach(var f in Fields){
                if(!f.Visible || !pending.Remove(f.Id))continue;
                if(f.Locked || f.Location==null || (computed.Contains(f.Id.Substring(f.Id.LastIndexOf('/')+1)) && !PirRuleField(f.Definition.Key)))
                    throw new InvalidDataException(f.Definition.Key+" 缺少可直接下载的存储位置或依赖产品脚本。");
            }
            if(pending.Count>0)throw new InvalidDataException("存在已隐藏或未解析的参数更改，请还原或重新启用。");
            byte[] image=(byte[])productData.Clone(), masks=new byte[4096];
            try{
                // Storage choices are evaluated before UI visibility is filtered. A Union
                // has one active representation. Ordinary fields retain their static defaults.
                permitted=null;presented=new HashSet<string>();EvaluatePass(null);
                if(Unsupported!=0)throw new InvalidDataException("无法解析参数存储条件。");
                var active=new Dictionary<string,string>();
                var instances=new HashSet<string>();
                foreach(var f in Fields){
                    if(!f.Visible)continue;
                    string scope=f.Id.Substring(0,f.Id.LastIndexOf('/')+1);
                    if(scope.Length>0)instances.Add(scope);
                    string key=scope+f.Definition.Id;
                    string value;
                    if(active.TryGetValue(key,out value) && value!=f.Value)
                        throw new InvalidDataException(f.Definition.Key+" 的活动引用值冲突。");
                    active[key]=f.Value;
                }
                foreach(var def in definitions.Values){
                    if(def.Segment!=segment)continue;
                    if(def.Base==null)EncodeProductField(def,"",active,image,masks);
                    else foreach(string scope in instances)
                        if(positions.ContainsKey(scope+def.Base))EncodeProductField(def,scope,active,image,masks);
                }
                return image;
            }finally{Recalculate(null);}
        }

        private void EncodeProductField(ParameterDefinition def,string scope,Dictionary<string,string> active,byte[] image,byte[] masks)
        {
            string value;
            if(!active.TryGetValue(scope+def.Id,out value)){
                if(def.InUnion)return;
                value=def.Default;
            }
            var loc=Resolve(def,scope);
            if(loc==null)throw new InvalidDataException(def.Key+" 未解析存储位置。");
            for(int i=loc.Offset;i<loc.Offset+loc.Bytes;i++){
                if((masks[i]&loc.Mask)!=0)throw new InvalidDataException(def.Key+" 的活动存储位重叠。");
                masks[i]|=loc.Mask;
            }
            try{
                var t=types[def.Type];
                string raw=t.Validate(value);
                loc.Encode(image,raw);
                if(t.Validate(loc.Decode(image))!=raw)throw new InvalidDataException("无法精确编码。");
            }catch(InvalidDataException e){throw new InvalidDataException(def.Key+" "+e.Message,e);}
        }

        internal ParameterPlan Compile(bool complete=false)
        {
            var plan=new ParameterPlan();
            if(sample==null || sample.Length!=4096 || baselineObjects==null)
            { plan.Reasons.Add("请先完整读取设备参数。"); return plan; }
            if(!VerifiedSource) plan.Reasons.Add("未核对应用定义文件版本。");
            if(Unsupported!=0) plan.Reasons.Add("存在未解析的页面规则。");
            if(!complete && !activeObjects.SetEquals(baselineObjects)) plan.Reasons.Add("通信对象集合将变化，需要同步更新对象与绑定表。");
            if(VerifiedSource) CheckPirRules(plan);
            plan.Before=(byte[])sample.Clone(); plan.After=(byte[])sample.Clone();
            byte[] masks=new byte[4096];
            var pending=new HashSet<string>(Draft.Keys);
            foreach(var f in Fields)
            {
                if(!f.Visible) continue;
                bool explicitChange=pending.Remove(f.Id);
                bool initialize=complete && !baselineFields.Contains(f.Id) && f.Location!=null;
                if(!explicitChange && !initialize)continue;
                var l=f.Location;
                string name=f.Definition.Key+" "+f.Label;
                if((f.Locked && !initialize) || l==null || (!complete && (f.Live==null || !baselineFields.Contains(f.Id))))
                { plan.Reasons.Add(name+" 没有可核对的设备原值。"); continue; }
                if(computed.Contains(f.Id.Substring(f.Id.LastIndexOf('/')+1)) && !initialize && !PirRuleField(f.Definition.Key))
                { plan.Reasons.Add(name+" 依赖产品计算或校验脚本。"); continue; }
                if(f.Live==f.Value) continue;
                try
                {
                    string raw=f.Type.Validate(f.Value);
                    for(int i=l.Offset;i<l.Offset+l.Bytes;i++)
                    {
                        if((masks[i]&l.Mask)!=0) throw new InvalidDataException("与另一修改的存储位重叠。");
                        masks[i]|=l.Mask;
                    }
                    l.Encode(plan.After,raw);
                    string represented=l.Decode(plan.After);
                    if(represented==null || f.Type.Validate(represented)!=raw)
                        throw new InvalidDataException("无法精确编码，可表示的值为 "+represented);
                    plan.Lines.Add(name+"\r\n"+f.Type.Format(f.Live,f.Unit)+" → "+f.Type.Format(represented,f.Unit));
                    plan.FieldCount++;
                }
                catch(Exception ex) { plan.Reasons.Add(name+" "+ex.Message); }
            }
            if(pending.Count>0) plan.Reasons.Add(pending.Count+" 项更改已隐藏或未解析，请还原或重新启用。");
            for(int i=0;i<4096;i++) if(sample[i]!=plan.After[i]) plan.ByteCount++;
            if(plan.ByteCount==0 && plan.Reasons.Count==0) plan.Lines.Add("没有需要下载的字节。");
            return plan;
        }
    }
}
