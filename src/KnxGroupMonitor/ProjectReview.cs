using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Xml;

namespace KnxGroupMonitor
{
    internal sealed partial class PackageSummary
    {
        private readonly Dictionary<string,List<LoadStep>> masterProcedures=new Dictionary<string,List<LoadStep>>();
        private void ParseMaster(Stream stream)
        {
            using(var x=XmlReader.Create(stream,new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit,
                XmlResolver=null,MaxCharactersInDocument=Limit,IgnoreWhitespace=true }))
            {
                string mask=null;
                int depth=-1,maskDepth=-1,legacy=-1;
                List<LoadStep> list=null;
                while(x.Read()){
                    if(x.NodeType!=XmlNodeType.Element)continue;
                    if(x.Depth<=depth)list=null;
                    if(x.Depth<=maskDepth)mask=null;
                    if(x.Depth<=legacy)legacy=-1;
                    if(x.LocalName=="Manufacturer"){
                        var id=x.GetAttribute("Id");
                        if(!String.IsNullOrEmpty(id))vendorNames[id]=ShortText(x.GetAttribute("Name"));
                    }
                    if(x.LocalName=="MaskVersion") {mask=x.GetAttribute("Id");maskDepth=x.Depth;}
                    if(mask==null)continue;
                    if(x.LocalName=="HawkConfigurationData" && x.GetAttribute("LegacyVersion")!=null)legacy=x.Depth;
                    if(legacy>=0)continue;
                    if(x.LocalName=="Procedure" && x.GetAttribute("ProcedureType")=="Load"
                        && (" "+x.GetAttribute("Access")+" ").Contains(" remote "))
                    {
                        string key=mask+"/"+x.GetAttribute("ProcedureSubType");
                        if(!masterProcedures.ContainsKey(key)) {
                            list=masterProcedures[key]=new List<LoadStep>();
                            depth=x.Depth;
                        }
                    }
                    else if(list!=null && x.Depth==depth+1) list.Add(new LoadStep(x));
                }
            }
        }
    }

    internal sealed class LoadStep
    {
        internal string Kind,Merge,Applies,Details;
        readonly Dictionary<string,string> attributes=new Dictionary<string,string>();
        internal string Index { get { return Field("LsmIdx")??Field("ObjIdx")??""; } }
        internal string Fill { get {return Field("Fill")??"";} }
        internal string Field(string key){string value;return attributes.TryGetValue(key,out value)?value:null;}
        internal bool Is(string kind,params string[] values){
            if(Kind!="LdCtrl"+kind || attributes.Count*2!=values.Length)return false;
            for(int i=0;i<values.Length;i+=2)if(Field(values[i])!=values[i+1])return false;
            return true;
        }
        internal LoadStep(XmlReader x)
        {
            Kind=x.LocalName;
            if(x.MoveToFirstAttribute()){
                do{if(x.Prefix!="xmlns" && x.Name!="xmlns")attributes[x.Name]=x.Value;}while(x.MoveToNextAttribute());
                x.MoveToElement();
            }
            Merge=x.GetAttribute("MergeId")??"";
            Applies=x.GetAttribute("AppliesTo")??"";
            List<string> a=new List<string>();
            foreach(var name in new[]{"LsmIdx","ObjIdx","PropId","Offset","Size","Mode","Fill","Verify","InlineData"})
            {
                string value=x.GetAttribute(name);
                if(value!=null)a.Add(name+"="+value.Substring(0,Math.Min(value.Length,32)));
            }
            Details=String.Join("  ",a);
        }
    }
    internal sealed partial class LoadRecipe
    {
        private readonly Dictionary<string,List<LoadStep>> parts=new Dictionary<string,List<LoadStep>>();
        private readonly Dictionary<string,List<LoadStep>> system=new Dictionary<string,List<LoadStep>>();
        internal void Add(string id,XmlReader x)
        {
            if(!parts.ContainsKey(id))parts[id]=new List<LoadStep>();
            parts[id].Add(new LoadStep(x));
        }
        internal void Bind(Dictionary<string,List<LoadStep>> master,string mask)
        {
            foreach(var pair in master)
                if(pair.Key.StartsWith(mask+"/",StringComparison.Ordinal))system[pair.Key.Substring(mask.Length+1)]=pair.Value;
        }
        internal List<LoadStep> Expand(string mode)
        {
            var result=new List<LoadStep>();
            List<LoadStep> procedure;
            if(!system.TryGetValue(mode,out procedure))return result;
            string[] selected=mode=="all" || mode=="ap1"?new[]{"full"}:mode.Split(',');
            foreach(var step in procedure)
            {
                if(step.Kind!="LdCtrlMerge"){result.Add(step);continue;}
                List<LoadStep> insert;
                if(!parts.TryGetValue(step.Merge,out insert))continue;
                foreach(var item in insert)
                    if(item.Applies=="" || item.Applies.Split(',').Intersect(selected).Any())result.Add(item);
            }
            return result;
        }

        internal string Report(string mode)
        {
            var steps=Expand(mode);
            if(steps.Count==0)return "文件中未找到匹配的系统加载流程。仅有 MTXML 或产品目录时可能缺少主数据。";
            var b=new StringBuilder();
            b.AppendLine("加载计划预览    "+mode+"    ·    "+steps.Count+" 步    ·    不执行总线操作");
            b.AppendLine("以下是系统主数据与应用定义合并后的模板。地址、长度和内联数据可能为占位值，不能直接作为总线命令。");
            b.AppendLine("完整加载含卸载步骤。此处只展示模板，已验证的基线可通过单独的重载窗口操作。");
            b.AppendLine();
            int i=0;
            foreach(var step in steps)b.AppendFormat("{0:00}    {1}    {2}\r\n",++i,step.Kind,step.Details);
            return b.ToString();
        }
    }

    internal sealed class ProjectReview : Form
    {
        private readonly ApplicationSummary app;
        private readonly DynamicModel model;
        private readonly byte[] sample,rawTables;
        private readonly Dictionary<string,string> changes=new Dictionary<string,string>();
        private readonly TextBox report=new TextBox();
        private readonly ComboBox mode=new ComboBox();
        private readonly Button stage=new Button(),compare=new Button();
        internal bool Imported;
        internal bool OpenReload;

        internal ProjectReview(ApplicationSummary application,byte[] data,byte[] tables)
        {
            app=application;model=app.Model;sample=data;rawTables=tables;
            Text="工程核对  ·  "+app.Id;
            ClientSize=new Size(940,610);MinimumSize=new Size(770,425);
            BackColor=Color.FromArgb(242,246,248);
            Font=new Font("Microsoft YaHei UI",9.5F);
            StartPosition=FormStartPosition.CenterParent;
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(12),ColumnCount=1,RowCount=3};
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,38));Controls.Add(layout);
            var tools=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,AutoScroll=true};
            mode.Width=210; mode.DropDownStyle=ComboBoxStyle.DropDownList;
            mode.Items.AddRange(new object[]{"工程与在线差异","完整加载计划 · all","应用加载计划 · ap1","参数加载计划 · par","组地址加载计划 · grp","参数和组地址 · par,grp","参数区十六进制视图"});
            mode.Margin=new Padding(3,7,12,3);
            tools.Controls.Add(mode);
            var export=new Button{Text="保存报告",Width=110,Height=33};
            stage.Text="将工程差异加入草稿";stage.Width=165;stage.Height=33;
            compare.Text="比较另一版本…";compare.Width=140;compare.Height=33;
            tools.Controls.Add(stage);tools.Controls.Add(compare);tools.Controls.Add(export);
            var reload=new Button{Text="下载与卸载…",Width=139,Height=33};
            reload.Enabled=app.Model.VerifiedSource;
            reload.Click+=delegate {OpenReload=true;Close();};
            tools.Controls.Add(reload);
            layout.Controls.Add(tools);
            report.Dock=DockStyle.Fill;report.Multiline=true;report.ReadOnly=true;report.WordWrap=false;
            report.ScrollBars=ScrollBars.Both;report.BackColor=Color.White;
            layout.Controls.Add(report);
            layout.Controls.Add(new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,
                Text="仅比较实例显式覆盖的参数。没有覆盖值的产品模板不会把设备值重置成默认值。此窗口不写设备。"});
            mode.SelectedIndexChanged+=delegate { ShowReport(); };
            mode.SelectedIndex=0;
            stage.Click+=delegate {
                if(changes.Count==0 || MessageBox.Show(this,"将 "+changes.Count+" 项加入本地草稿？已有手工改动优先。",
                    Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
                foreach(var pair in changes)if(!model.Draft.ContainsKey(pair.Key))model.Draft[pair.Key]=pair.Value;
                model.Unsaved=Imported=true;
                Close();
            };
            export.Click+=delegate {
                using(var f=new SaveFileDialog{Filter="文本报告|*.txt",FileName="KNX-review.txt"})
                {
                    if(f.ShowDialog(this)!=DialogResult.OK)return;
                    try{File.WriteAllText(f.FileName,report.Text,new UTF8Encoding(true));}
                    catch(Exception ex){MessageBox.Show(this,ex.Message);}
                }
            };
            compare.Click+=delegate {
                using(var f=new OpenFileDialog{Filter="KNX 文件|*.knxprod;*.knxproj;*.mtxml"})
                {
                    if(f.ShowDialog(this)!=DialogResult.OK)return;
                    try {
                        var pack=PackageSummary.Read(f.FileName);
                        if(pack.Applications.Count==0)throw new InvalidDataException("没有应用定义。");
                        var b=new StringBuilder();
                        foreach(var other in pack.Applications) b.AppendLine(Compare(app,other));
                        mode.SelectedIndex=-1;
                        stage.Enabled=false;report.Text=b.ToString();
                    }catch(Exception ex){MessageBox.Show(this,ex.Message);}
                }
            };
        }

        private void ShowReport()
        {
            stage.Enabled=false;
            if(mode.SelectedIndex<0)return;
            if(mode.SelectedIndex==0){
                report.Text=Analyze(app,sample,rawTables,changes);
                stage.Enabled=changes.Count>0;
            } else if(mode.SelectedIndex==6) {
                if(sample==null){report.Text="请先完整读取设备。";return;}
                var b=new StringBuilder();
                b.AppendLine("参数区地址     +00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F");
                for(int i=0;i<sample.Length;i+=16)b.AppendFormat("0x{0:X4}          {1}\r\n",0x2298+i,BitConverter.ToString(sample,i,Math.Min(16,sample.Length-i)).Replace("-"," "));
                report.Text=b.ToString();
            } else report.Text=app.Recipe.Report(new[]{"","all","ap1","par","grp","par,grp"}[mode.SelectedIndex]);
        }

        internal static string Analyze(ApplicationSummary a,byte[] bytes,byte[] tables,Dictionary<string,string> pending)
        {
            pending.Clear();
            var model=a.Model;
            var b=new StringBuilder();
            b.AppendLine(a.Name+"   "+a.Id+"  "+a.Mask);
            b.AppendLine("应用定义 SHA-256    "+model.SourceHash);
            b.AppendLine("工程设备    "+(model.Project==null?"未选择":model.Project.ToString()));
            b.AppendLine("参数定义 "+a.Parameters+"    可见 "+model.Fields.Count(f=>f.Visible)+"    设备实值 "+model.Fields.Count(f=>f.Visible&&f.Live!=null)
                +"    活动对象 "+model.Objects.Count+"    本地更改 "+model.Draft.Count);
            b.AppendLine("设备基线    "+(bytes==null?"未完整读取":"1.1.1    4,096 字节"));
            if(model.Project!=null)
            {
                if(model.Project.Store!=null)
                {
                    b.AppendLine("本地 ETS 下载时间（UTC）    "+model.Project.Downloaded);
                    b.AppendLine("下载记录 · 参数段    "+EtsInstance.Compare(model.Project.ParamImage,bytes));
                    b.AppendLine("下载记录 · 对象表    "+EtsInstance.Compare(model.Project.CotImage,tables==null?null:BindingTables.Parse(tables).Cot));
                    b.AppendLine("仅比较记录中存在的字节。其余区域未经 ETS 记录核对。");
                }
                var visible=model.Fields.Where(f=>f.Visible).GroupBy(f=>f.Id).ToDictionary(g=>g.Key,g=>g.First());
                int unmatched=0, same=0;
                foreach(var p in model.Project.Values)
                {
                    FieldItem f;
                    if(!visible.TryGetValue(p.Key,out f) || f.Locked || f.Location==null || f.Live==null) {unmatched++;continue;}
                    string v;
                    try { v=f.Type.Validate(p.Value); }catch(InvalidDataException){unmatched++;continue;}
                    if(v==f.Live){same++;continue;}
                    if(!model.Draft.ContainsKey(f.Id))pending[f.Id]=v;
                    b.AppendLine(f.Definition.Key+"  "+f.Label+"    在线 "+f.Live+"  →  工程 "+v+
                        (model.Draft.ContainsKey(f.Id)?"  （保留手工草稿）":""));
                }
                b.AppendLine("已核对一致 "+same+"    可加入草稿 "+pending.Count+"    未核对 "+unmatched);
            }
            var warnings=new List<string>();
            var links=model.ProjectBindings(warnings);
            b.AppendLine();
            b.AppendLine("工程有效性");
            b.AppendLine("链接到未启用对象的条目    "+links.Where(v=>!model.Objects.Exists(o=>o.Number==v.Key)).Sum(v=>v.Value.Count));
            foreach(string msg in warnings)b.AppendLine(msg);
            if(tables!=null)
            {
                var bas=BindingTables.Parse(tables);
                b.AppendLine("设备与工程的绑定差异");
                foreach(int n in links.Keys.Union(bas.Links.Keys).OrderBy(i=>i))
                    if(BindingTables.Display(links,n)!=BindingTables.Display(bas.Links,n))
                        b.AppendLine("CO "+n+"    设备 ["+BindingTables.Display(bas.Links,n)+"]    工程 ["+BindingTables.Display(links,n)+"]");
                b.AppendLine("本地待写差异");
                b.AppendLine(model.Compile().Summary());
            }
            return b.ToString();
        }

        internal static string Compare(ApplicationSummary left,ApplicationSummary right)
        {
            var before=left.Catalog.Entries.GroupBy(p=>p.Key).ToDictionary(g=>g.Key,g=>g.First());
            var after=right.Catalog.Entries.GroupBy(p=>p.Key).ToDictionary(g=>g.Key,g=>g.First());
            var b=new StringBuilder();
            b.AppendLine(left.Id+"   →   "+right.Id);
            b.AppendLine("掩码  "+left.Mask+" → "+right.Mask+"    对象定义 "+left.Objects+" → "+right.Objects);
            Func<ParameterDefinition,string> desc=p=>p.Label+"    默认编码 "+p.Default+"    位置 "+p.Offset+"."+p.Bit+"    "+p.Unit;
            int count=0;
            foreach(string key in before.Keys.Union(after.Keys))
            {
                ParameterDefinition a,z;
                if(!before.TryGetValue(key,out a)){b.AppendLine("+ "+key+" "+desc(after[key]));count++;}
                else if(!after.TryGetValue(key,out z)){b.AppendLine("- "+key+" "+desc(a));count++;}
                else if(desc(a)!=desc(z) || left.Catalog.Width(a)!=right.Catalog.Width(z) ||
                    a.Type.Replace(left.Id,"")!=z.Type.Replace(right.Id,""))
                { b.AppendLine(key+"    "+desc(a)+"    →    "+desc(z));count++; }
            }
            b.AppendLine("按参数编号核对，共 "+count+" 项增删改。未比较脚本、枚举项内容或动态树。");
            return b.ToString();
        }
    }
}
