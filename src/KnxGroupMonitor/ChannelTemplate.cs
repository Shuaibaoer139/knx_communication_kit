using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;

namespace KnxGroupMonitor
{
    // The 31C5 product uses CH1_WorkMode ... CH12_WorkMode. Numbering of P-IDs is not linear.
    internal sealed class ChannelTemplate
    {
        internal const string ApplicationId="M-0337_A-0001-01-31C5";
        internal class Setting
        {
            public string Type,Unit,Value;
        }
        internal readonly Dictionary<string,Setting> Values=new Dictionary<string,Setting>();
        internal string Hash;
        internal int Source;
        internal static string Letter(int channel){return ((char)('A'+channel-1)).ToString();}
        static void Check(bool ok,string why){if(!ok)throw new InvalidDataException(why);}
        static string Prefix(int channel){
            Check(channel>=1 && channel<=12,"通道超出范围。");
            return "CH"+channel+"_";
        }
        static Dictionary<string,FieldItem> Active(DynamicModel m,int channel){
            var prefix=Prefix(channel);
            var map=new Dictionary<string,FieldItem>();
            foreach(var f in m.Fields.Where(f=>f.Visible && !f.Locked && f.Definition.Symbol!=null &&
                    f.Definition.Symbol.StartsWith(prefix,StringComparison.Ordinal))){
                var key=f.Definition.Symbol.Substring(prefix.Length);
                if(key=="Description")continue;
                Check(!map.ContainsKey(key) || map[key].Id==f.Id,"通道字段重复 "+key);
                map[key]=f;
            }
            return map;
        }
        internal static bool Supported(DynamicModel m){
            return m!=null && m.AppId==ApplicationId && !String.IsNullOrEmpty(m.SourceHash) && m.Unsupported==0;
        }
        internal static int[] Channels(DynamicModel m){
            if(!Supported(m))return new int[0];
            return Enumerable.Range(1,12).Where(n=>Active(m,n).ContainsKey("WorkMode")).ToArray();
        }
        internal static ChannelTemplate Capture(DynamicModel m,int channel){
            Check(Supported(m),"当前应用不支持此通道模板。");
            var result=new ChannelTemplate{Hash=m.SourceHash,Source=channel};
            foreach(var p in Active(m,channel)){
                var f=p.Value;
                result.Values.Add(p.Key,new Setting{Type=f.Definition.Type,Unit=f.Unit??"",Value=f.Type.Validate(f.Value)});
            }
            Check(result.Values.ContainsKey("WorkMode"),"通道未启用。");
            return result;
        }
        internal void Save(string path){
            if(!path.EndsWith(".knxchannel",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("请选择 .knxchannel 文件。");
            using(var w=XmlWriter.Create(path,new XmlWriterSettings{Indent=true,Encoding=new UTF8Encoding(false)})){
                w.WriteStartElement("ChannelTemplate");w.WriteAttributeString("format","1");
                w.WriteAttributeString("app",ApplicationId);w.WriteAttributeString("hash",Hash);
                w.WriteAttributeString("source",Source.ToString());
                foreach(var p in Values.OrderBy(p=>p.Key,StringComparer.Ordinal)){
                    w.WriteStartElement("Value");w.WriteAttributeString("key",p.Key);
                    w.WriteAttributeString("type",p.Value.Type);w.WriteAttributeString("unit",p.Value.Unit);
                    w.WriteAttributeString("raw",p.Value.Value);w.WriteEndElement();
                }
                w.WriteEndElement();
            }
        }
        internal static ChannelTemplate Load(string path,DynamicModel m){
            var doc=new XmlDocument{XmlResolver=null};
            using(var reader=XmlReader.Create(path,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=524288}))
                doc.Load(reader);
            var top=doc.DocumentElement;
            Check(Supported(m) && top.Name=="ChannelTemplate" && top.GetAttribute("format")=="1" &&
                top.GetAttribute("app")==m.AppId && top.GetAttribute("hash")==m.SourceHash,"模板与当前应用版本或源文件不一致。");
            var template=new ChannelTemplate{Hash=m.SourceHash};
            Check(Int32.TryParse(top.GetAttribute("source"),out template.Source) && template.Source>=1 && template.Source<=12,"源通道无效。");
            foreach(XmlElement row in top.ChildNodes.OfType<XmlElement>()){
                var key=row.GetAttribute("key");
                Check(row.Name=="Value" && key!="" && key!="Description" && !template.Values.ContainsKey(key) &&
                    row.HasAttribute("raw") && row.HasAttribute("type") && row.HasAttribute("unit"),"无效或重复的模板字段。");
                template.Values.Add(key,new Setting{Value=row.GetAttribute("raw"),Type=row.GetAttribute("type"),Unit=row.GetAttribute("unit")});
            }
            Check(template.Values.ContainsKey("WorkMode"),"模板缺少工作模式。");
            return template;
        }
        internal sealed class Plan
        {
            internal Dictionary<string,string> Before,After;
            internal string Preview;
            internal int Changes;
            internal string[] Hidden,Enabled;
            internal DynamicModel Owner;
            internal ProjectDevice Device;
            internal void Apply(DynamicModel m){
                Check(Owner==m && Device==m.Project && Before.Count==m.Draft.Count &&
                    Before.All(p=>m.Draft.ContainsKey(p.Key) && m.Draft[p.Key]==p.Value),"编辑状态已变化，请重新预览。");
                Check(Changes>0,"没有可应用的差异。");
                m.RestoreDraft(After);
                m.UndoSnapshot=Before;
                m.Recalculate(null);
            }
        }
        internal Plan Preview(DynamicModel m,IEnumerable<int> destinations){
            Check(Supported(m) && Hash==m.SourceHash,"模板或工程不匹配。");
            var targets=destinations.Distinct().OrderBy(x=>x).ToList();
            var valid=Channels(m);
            Check(targets.Count>0 && targets.All(valid.Contains),"请选择当前启用的目标通道。");
            var old=new Dictionary<string,string>(m.Draft);
            var before=m.Fields.Where(f=>f.Visible).GroupBy(f=>f.Id).ToDictionary(g=>g.Key,g=>g.First());
            var oldObjects=m.Objects.ToDictionary(o=>o.RefId);
            bool unsaved=m.Unsaved;
            var lines=new StringBuilder();
            var preview=new Plan{Before=old,Owner=m,Device=m.Project};
            try{
                // Re-evaluate after each layer. WorkMode can replace a complete branch.
                for(int pass=0;pass<16;pass++){
                    bool changed=false;
                    foreach(int ch in targets){
                        var current=Active(m,ch);
                        foreach(var pair in Values){
                            FieldItem f;
                            if(!current.TryGetValue(pair.Key,out f))continue;
                            var target=pair.Value;
                            Check(f.Definition.Type==target.Type && (f.Unit??"")==target.Unit,"字段类型或单位不同 "+pair.Key);
                            var raw=f.Type.Validate(target.Value);
                            if(f.Value==raw)continue;
                            m.Set(f,raw);changed=true;
                        }
                    }
                    if(!changed)break;
                    m.Recalculate(null);
                    Check(m.Unsupported==0 && pass!=15,"无法稳定解析联动参数。");
                }
                foreach(int ch in targets){
                    var fields=Active(m,ch);
                    Check(Values.Keys.All(fields.ContainsKey) && fields.Keys.All(Values.ContainsKey),
                        Letter(ch)+" 通道的有效字段与模板不一致，未应用。");
                    foreach(var pair in fields){
                        var f=pair.Value;
                        Check(f.Value==Values[pair.Key].Value,"无法复现模板值 "+pair.Key);
                        FieldItem prior;
                        bool visible=before.TryGetValue(f.Id,out prior);
                        if(visible && prior.Value==f.Value)continue;
                        bool newDraft=m.Draft.ContainsKey(f.Id);
                        if(!visible && !newDraft)continue;
                        lines.AppendLine(Letter(ch)+"   "+f.Definition.Key+"   "+f.Label+"    "+
                            (visible?f.Type.Format(prior.Value,f.Unit):"原先隐藏")+" → "+f.Type.Format(f.Value,f.Unit));
                    }
                }
                var enabledFields=new HashSet<string>(m.Fields.Where(f=>f.Visible).Select(f=>f.Id));
                foreach(var k in old.Keys)
                    if(before.ContainsKey(k) && !enabledFields.Contains(k))
                        throw new InvalidDataException("切换模式会隐藏已修改的 "+before[k].Definition.Key+"，请先处理该草稿项。");
                preview.After=new Dictionary<string,string>(m.Draft);
                preview.Changes=old.Keys.Union(m.Draft.Keys).Count(k=>!old.ContainsKey(k)||!m.Draft.ContainsKey(k)||old[k]!=m.Draft[k]);
                var currentObjects=m.Objects.ToDictionary(o=>o.RefId);
                var issues=new List<string>();
                var links=m.StagedLinks??m.ProjectBindings(issues);
                Check(issues.Count==0,issues.FirstOrDefault());
                Func<GroupObject,string> describe=o=>"CO "+o.Number+"   "+o.Label+"   ["+BindingTables.Display(links,o.Number)+"]";
                preview.Hidden=oldObjects.Where(x=>!currentObjects.ContainsKey(x.Key)).Select(x=>describe(x.Value)).ToArray();
                preview.Enabled=currentObjects.Where(x=>!oldObjects.ContainsKey(x.Key)).Select(x=>describe(x.Value)).ToArray();
                if(preview.Hidden.Length>0)lines.AppendLine("\r\n将隐藏，原有绑定保留\r\n"+String.Join("\r\n",preview.Hidden));
                if(preview.Enabled.Length>0)lines.AppendLine("\r\n将启用，请核对绑定\r\n"+String.Join("\r\n",preview.Enabled));
                preview.Preview=lines.ToString();
                return preview;
            }finally{
                m.RestoreDraft(old);m.Unsaved=unsaved;m.Recalculate(null);
            }
        }
    }
}
