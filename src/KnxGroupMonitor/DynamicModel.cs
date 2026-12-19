using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace KnxGroupMonitor
{
    internal sealed class Option
    {
        public string Id, Value, Text;
        public override string ToString() { return Text + "  (" + Value + ")"; }
    }

    internal sealed class ValueTypeInfo
    {
        public string Kind, Min, Max, Bits, Unit, EncodingName;
        public bool Signed;
        public readonly List<Option> Options = new List<Option>();
        public bool Editable { get { return Options.Count > 0 || Kind == "TypeNumber" || Kind == "TypeTime"
            || Kind == "TypeText" || Kind == "TypeFloat"; } }
        public string Format(string value, string unit)
        {
            Option option = Options.Find(o => o.Value == value);
            if (option != null) return option.Text;
            if (String.IsNullOrEmpty(value)) return "—";
            return value + (String.IsNullOrEmpty(unit) ? "" : " " + unit);
        }

        public string Validate(string input)
        {
            if (!Editable || input == null) throw new InvalidDataException("当前类型只读。");
            if (Options.Count > 0)
            {
                if (Options.Exists(o => o.Value == input)) return input;
                throw new InvalidDataException("请选择有效选项。");
            }
            if (Kind == "TypeText")
            {
                int bits;
                if (!Int32.TryParse(Bits, out bits) || Encoding.UTF8.GetByteCount(input) > bits / 8)
                    throw new InvalidDataException("文本超过字段字节数。");
                return XmlConvert.VerifyXmlChars(input);
            }
            decimal n, min, max;
            var style = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
            if (!Decimal.TryParse(input.Trim(),style,CultureInfo.InvariantCulture,out n)
                || (Kind != "TypeFloat" && n != Decimal.Truncate(n)))
                throw new InvalidDataException(Kind == "TypeFloat" ? "请输入数值。" : "请输入整数。");
            if (!Decimal.TryParse(Min,style,CultureInfo.InvariantCulture,out min)
                || !Decimal.TryParse(Max,style,CultureInfo.InvariantCulture,out max) || n < min || n > max)
                throw new InvalidDataException("允许范围为 " + Min + " 至 " + Max + "。");
            return n.ToString("G29", CultureInfo.InvariantCulture);
        }
    }

    internal sealed class PageItem
    {
        internal string Id, Label, Path, ParentId;
        internal bool Visible;
        internal readonly List<object> Content=new List<object>();
    }

    internal sealed class SectionItem { internal string Text,Hint; }
    internal sealed class FieldItem
    {
        internal string Id, Label, Page, Path, Original, Value, Unit, Live;
        internal ParameterLocation Location;
        internal ParameterDefinition Definition;
        internal ValueTypeInfo Type;
        internal bool Visible, Locked;
        internal bool Changed { get { return Value != Original; } }
    }

    // Reading the declarative dynamic tree never executes a product's scripts.
    internal sealed partial class DynamicModel
    {
        private sealed class Ref { internal string DefinitionId, Value, Text, Access; }
        internal Dictionary<string,string> Chinese = new Dictionary<string,string>();
        private readonly Dictionary<string,ParameterDefinition> definitions = new Dictionary<string,ParameterDefinition>();
        private readonly Dictionary<string,string> access = new Dictionary<string,string>();
        private readonly Dictionary<string,Ref> refs = new Dictionary<string,Ref>();
        private readonly Dictionary<string,ValueTypeInfo> types = new Dictionary<string,ValueTypeInfo>();
        private readonly Dictionary<string,XmlElement> modules = new Dictionary<string,XmlElement>();
        private readonly Dictionary<string,string> arguments = new Dictionary<string,string>();
        private XmlElement root;
        private string module;
        private ValueTypeInfo type;
        private int typeDepth, segmentDepth=-1;
        private byte[] productData;
        internal bool Available { get { return root != null; } }
        internal readonly List<PageItem> Pages = new List<PageItem>();
        internal readonly List<FieldItem> Fields = new List<FieldItem>();
        internal readonly Dictionary<string,string> Draft = new Dictionary<string,string>();
        internal bool Unsaved;
        internal int Unsupported;
        private int budget;
        private byte[] sample;
        private readonly HashSet<string> shown = new HashSet<string>();

        internal void Define(ParameterDefinition p,string permission)
        {
            definitions[p.Id] = p;
            access[p.Id] = permission;
        }

        internal void Parse(XmlReader x, int appDepth)
        {
            string tag = x.LocalName;
            string id = x.GetAttribute("Id") ?? "";
            if(tag=="ComObject" || tag=="ComObjectRef" || tag=="AddressTable" || tag=="AssociationTable") ObjectElement(x);
            if(x.Depth<=segmentDepth)segmentDepth=-1;
            if (tag=="RelativeSegment" && x.GetAttribute("LoadStateMachine")=="4" && x.GetAttribute("Offset")=="0"
                && x.GetAttribute("Size")=="4096"){segment=id;segmentDepth=x.Depth;productData=null;}
            if(tag=="Data" && segmentDepth>=0 && x.Depth==segmentDepth+1){
                string data=x.ReadString();
                if(data.Length<=8192)try{productData=Convert.FromBase64String(data);}catch(FormatException){productData=null;}
            }
            if (tag=="ParameterRefRef" && x.GetAttribute("AliasName")!=null) computed.Add(x.GetAttribute("RefId"));
            if (tag == "ModuleDef") module = id;
            if (tag == "Argument") arguments[id] = x.GetAttribute("Name") ?? "";
            if (tag == "Dynamic")
            {
                XmlDocument doc = new XmlDocument { XmlResolver = null };
                using (var subtree = x.ReadSubtree()) doc.Load(subtree);
                if (x.Depth == appDepth + 1) root = doc.DocumentElement;
                else if (module != null) modules[module] = doc.DocumentElement;
                return;
            }
            if (tag == "ParameterRef")
                refs[id] = new Ref {DefinitionId=x.GetAttribute("RefId") ?? "", Value=x.GetAttribute("Value"),
                    Text=x.GetAttribute("Text"), Access=x.GetAttribute("Access")};
            if (typeDepth >= x.Depth) type = null;
            if (tag == "ParameterType")
            {
                type = new ValueTypeInfo(); types[id] = type; typeDepth = x.Depth;
            }
            else if (type != null && x.Depth == typeDepth + 1)
            {
                type.Kind = tag; type.Bits = x.GetAttribute("SizeInBit");
                type.Signed=x.GetAttribute("Type")=="signedInt"; type.EncodingName=x.GetAttribute("Encoding");
                type.Min = x.GetAttribute("minInclusive"); type.Max = x.GetAttribute("maxInclusive");
                type.Unit = x.GetAttribute("Unit");
                if (x.GetAttribute("UIHint") == "CheckBox" && type.Min == "0" && type.Max == "1")
                {
                    type.Options.Add(new Option {Text="关闭",Value="0"});
                    type.Options.Add(new Option {Text="启用",Value="1"});
                }
            }
            else if (type != null && tag == "Enumeration")
                type.Options.Add(new Option {Id=id,Text=x.GetAttribute("Text") ?? "",Value=x.GetAttribute("Value") ?? ""});
        }

        private string Translate(string id, string fallback)
        {
            string s;
            return id != null && Chinese.TryGetValue(id,out s) && !String.IsNullOrWhiteSpace(s) ? s : fallback;
        }
        private static string Substitute(string s, Dictionary<string,string> args)
        {
            if (s == null) return "";
            foreach (var a in args) s = s.Replace("{{" + a.Key + "}}", a.Value);
            return Regex.Replace(s, @"\{\{0:([^{}]*)\}\}", "$1").Trim();
        }

        private string Original(string rid, string instance)
        {
            Ref r; ParameterDefinition p;
            if (!refs.TryGetValue(rid,out r) || !definitions.TryGetValue(r.DefinitionId,out p)) return null;
            string v=useNewDefaults && baselineFields!=null && !baselineFields.Contains(instance+rid)
                ? null : ReadValue(p,instance,true);
            if(v!=null) return v;
            string projectValue;
            if(WorkspaceValues.TryGetValue(instance+rid,out projectValue))return projectValue;
            if (instance.Length==0 && Project!=null && Project.Values.TryGetValue(rid,out projectValue)) return projectValue;
            return r.Value ?? p.Default ?? "";
        }
        private string Value(string rid, string instance)
        {
            string v;
            return Draft.TryGetValue(instance + rid,out v) ? v : Original(rid,instance);
        }
        internal static bool Test(string raw, string condition)
        {
            if (raw == null || String.IsNullOrWhiteSpace(condition)) return false;
            foreach (string token in Regex.Split(condition.Trim(),@"[,\s;]+"))
            {
                var m = Regex.Match(token,@"^(<=|>=|!=|=|<|>)?(-?\d+(?:\.\d+)?)$");
                decimal a,b;
                if (!m.Success || !Decimal.TryParse(raw,NumberStyles.Float,CultureInfo.InvariantCulture,out a)
                    || !Decimal.TryParse(m.Groups[2].Value,NumberStyles.Float,CultureInfo.InvariantCulture,out b)) continue;
                switch(m.Groups[1].Value) {
                    case "<": if(a<b) return true; break;
                    case ">": if(a>b) return true; break;
                    case "<=": if(a<=b) return true; break;
                    case ">=": if(a>=b) return true; break;
                    case "!=": if(a!=b) return true; break;
                    default: if(a==b) return true; break;
                }
            }
            return false;
        }
        private HashSet<string> permitted, presented;
        internal void Evaluate(byte[] live)
        {
            // A choose may sit outside the branch that shows its controlling reference.
            // Iterate until hidden controls no longer activate dependent branches.
            permitted=null;
            for(int pass=0;pass<16;pass++)
            {
                presented=new HashSet<string>();
                EvaluatePass(live);
                if(permitted!=null && permitted.SetEquals(presented)) return;
                permitted=presented;
            }
            Unsupported++;
        }
        private void EvaluatePass(byte[] live)
        {
            sample = live;
            positions.Clear(); liveValues.Clear(); activeObjects.Clear();
            Objects.Clear();
            Pages.Clear(); Fields.Clear(); shown.Clear(); Unsupported = 0; budget = 100000;
            foreach (var t in types.Values) foreach (var o in t.Options) o.Text = Translate(o.Id,o.Text);
            if (root != null) Walk(root,null,"",new Dictionary<string,string>(),true,false,0);
        }
        private void Walk(XmlElement parent, PageItem page,string scope,Dictionary<string,string> args,
            bool visible,bool locked,int depth)
        {
            if (depth > 64) { Unsupported++; return; }
            foreach (XmlNode node in parent.ChildNodes)
            {
                var e = node as XmlElement;
                if (e == null) continue;
                if (--budget < 0) { Unsupported++; return; }
                string id=e.GetAttribute("Id"), rid=e.GetAttribute("RefId");
                bool enabled = visible && e.GetAttribute("Access") != "None";
                bool readOnly = locked || e.GetAttribute("Access") == "Read";
                switch(e.LocalName)
                {
                    case "Channel":
                    case "ChannelIndependentBlock":
                    case "ParameterBlock":
                        string title=Translate(id,e.HasAttribute("Text") ? e.GetAttribute("Text") : e.GetAttribute("Name"));
                        title=Substitute(title,args);
                        string textRef=e.GetAttribute("TextParameterRefId");
                        if (textRef.Length>0 && !String.IsNullOrWhiteSpace(Value(textRef,scope))) title=Value(textRef,scope);
                        if (String.IsNullOrWhiteSpace(title)) title="通用参数";
                        var group=new PageItem { Id=scope+(id.Length>0?id:"page-"+budget), ParentId=page==null?"":page.Id,
                            Label=title, Path=page==null?title:page.Path+" / "+title, Visible=enabled };
                        Pages.Add(group);
                        Walk(e,group,scope,args,enabled,readOnly,depth+1);
                        break;
                    case "choose":
                        string controller=e.GetAttribute("ParamRefId");
                        string val=Value(controller,scope);
                        if(permitted!=null && !permitted.Contains(scope+controller)) enabled=false;
                        if (val==null) Unsupported++;
                        bool matched=false;
                        foreach(XmlNode branch in e.ChildNodes)
                        {
                            var w=branch as XmlElement;
                            if(w==null || w.LocalName!="when") continue;
                            bool ok=w.GetAttribute("default")=="true" ? val!=null && !matched : Test(val,w.GetAttribute("test"));
                            matched |= ok;
                            Walk(w,page,scope,args,enabled && ok,readOnly,depth+1);
                        }
                        break;
                    case "Module":
                        XmlElement moduleTree;
                        if (!modules.TryGetValue(rid,out moduleTree) || scope.Length>0) { Unsupported++; break; }
                        var moduleArgs=new Dictionary<string,string>();
                        foreach (XmlNode child in e.ChildNodes)
                        {
                            var arg=child as XmlElement; string key;
                            int number;
                            if(arg!=null && arg.LocalName=="NumericArg" && Int32.TryParse(arg.GetAttribute("Value"),out number))
                                positions[id+"/"+arg.GetAttribute("RefId")]=number;
                            if (arg!=null && arguments.TryGetValue(arg.GetAttribute("RefId"),out key))
                                moduleArgs[key]=Translate(arg.GetAttribute("Id"),arg.GetAttribute("Value"));
                        }
                        Walk(moduleTree,page,id+"/",moduleArgs,enabled,readOnly,depth+1);
                        break;
                    case "ParameterRefRef":
                        if(enabled) presented.Add(scope+rid);
                        Ref r; ParameterDefinition p; ValueTypeInfo t;
                        if (!refs.TryGetValue(rid,out r) || !definitions.TryGetValue(r.DefinitionId,out p))
                        { Unsupported++; break; }
                        string permission=r.Access ?? access[p.Id];
                        if (permission=="None") break;
                        if (!types.TryGetValue(p.Type,out t)) t=new ValueTypeInfo();
                        string fieldId=scope+rid;
                        if (enabled && !shown.Add((page == null ? "" : page.Id)+"|"+fieldId)) break;
                        string label=Substitute(Translate(rid, r.Text ?? p.Label),args);
                        Fields.Add(new FieldItem { Id=fieldId, Definition=p, Type=t, Label=label.Length>0?label:p.Label,
                            Unit=String.IsNullOrEmpty(p.Unit) && t.Unit=="Seconds" ? "s" : p.Unit,
                            Page=page==null?"":page.Id, Path=page==null?"":page.Path, Visible=enabled,
                            Locked=readOnly || permission=="Read" || !t.Editable,
                            Location=Resolve(p,scope), Live=ReadValue(p,scope), Original=Original(rid,scope),Value=Value(rid,scope) });
                        if(enabled && page!=null)page.Content.Add(Fields[Fields.Count-1]);
                        break;
                    case "ComObjectRefRef":
                        if(enabled && activeObjects.Add(scope+rid)) AddObject(rid,scope,args,page);
                        break;
                    case "ParameterSeparator":
                        if(enabled && page!=null)page.Content.Add(new SectionItem{
                            Text=Substitute(Translate(id,e.GetAttribute("Text")),args),Hint=e.GetAttribute("UIHint")});
                        break;
                    default: Unsupported++; break;
                }
            }
        }

        internal void Set(FieldItem field,string value)
        {
            if (field==null || !field.Visible || field.Locked || !Fields.Contains(field)) throw new InvalidOperationException("此项当前不可编辑。");
            string normalized=field.Type.Validate(value);
            if (normalized==field.Original) Draft.Remove(field.Id);
            else Draft[field.Id]=normalized;
            Unsaved=true;
        }
        internal void Save(string file,string appId)
        {
            using (var w=XmlWriter.Create(file,new XmlWriterSettings{Indent=true,Encoding=new UTF8Encoding(false)}))
            {
                w.WriteStartElement("KnxParameterDraft");
                w.WriteAttributeString("application",appId);
                foreach(var pair in Draft)
                {
                    w.WriteStartElement("Set"); w.WriteAttributeString("ref",pair.Key);
                    w.WriteAttributeString("value",pair.Value); w.WriteEndElement();
                }
                w.WriteEndElement();
            }
            Unsaved=false;
        }
        internal void Load(string file,string appId)
        {
            var d=new XmlDocument{XmlResolver=null};
            using(var reader=XmlReader.Create(file,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,
                XmlResolver=null,MaxCharactersInDocument=4*1024*1024})) d.Load(reader);
            XmlElement rootNode=d.DocumentElement;
            if (rootNode.Name!="KnxParameterDraft" || rootNode.GetAttribute("application")!=appId)
                throw new InvalidDataException("此草稿与当前应用 ID 不匹配。");
            var entries=new Dictionary<string,FieldItem>();
            foreach(var f in Fields) if (!f.Locked) entries[f.Id]=f;
            var pending=new Dictionary<string,string>();
            foreach(XmlNode node in rootNode.ChildNodes)
            {
                var e=node as XmlElement;
                if(e==null) continue;
                FieldItem f;
                if(e.Name!="Set" || !entries.TryGetValue(e.GetAttribute("ref"),out f)
                    || !e.HasAttribute("value") || pending.ContainsKey(f.Id)) throw new InvalidDataException("草稿含无效、重复或只读参数。");
                pending.Add(f.Id,f.Type.Validate(e.GetAttribute("value")));
            }
            Draft.Clear();
            foreach(var pair in pending) if(pair.Value!=entries[pair.Key].Original) Draft.Add(pair.Key,pair.Value);
            Unsaved=false;
        }
    }
}
