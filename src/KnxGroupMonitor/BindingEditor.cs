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
    internal sealed partial class BindingEditor : Form
    {
        private readonly DynamicModel model;
        private BindingTables device;
        private readonly Dictionary<int,List<int>> project;
        private readonly Dictionary<int,GroupObject> active = new Dictionary<int,GroupObject>();
        private readonly List<string> warnings = new List<string>();
        private Dictionary<int,List<int>> draft;
        private readonly DataGridView grid=new DataGridView();
        private readonly TextBox search=new TextBox(),start=new TextBox(),edit=new TextBox();
        private readonly Label status=new Label(),summary=new Label(),target=new Label();
        private readonly CheckBox hidden=new CheckBox();
        private readonly Button accept=new Button(), export=new Button();
        private bool dirty;
        private readonly Color accent=Color.FromArgb(0,99,105);
        private static Dictionary<int,List<int>> Copy(Dictionary<int,List<int>> source)
        { return source.ToDictionary(p=>p.Key,p=>new List<int>(p.Value)); }

        private Button ActionButton(string text,int width,Action action)
        {
            var b=new Button{Text=text,Width=width,Height=33,FlatStyle=FlatStyle.Flat,BackColor=Color.White};
            b.FlatAppearance.BorderColor=Color.FromArgb(189,207,216);
            b.Click+=delegate { Try(action); };
            return b;
        }
        private void Try(Action action)
        {
            try { action(); }
            catch(Exception e) { status.Text=e.Message; status.ForeColor=Color.Firebrick; }
        }
        private FlowLayoutPanel Bar()
        { return new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty,AutoScroll=true}; }
        private Label LabelFor(string text,int width)
        { return new Label{Text=text,TextAlign=ContentAlignment.MiddleLeft,Width=width,Height=32,AutoEllipsis=true}; }

        public BindingEditor(DynamicModel data,byte[] raw)
        {
            model=data;
            if(raw!=null) device=BindingTables.Parse(raw);
            project=model.ProjectBindings(warnings);
            draft=Copy(model.StagedLinks ?? (device==null ? project : device.Links));
            foreach(var co in model.Objects) active[co.Number]=co;
            Text="通信对象与组地址  ·  "+model.AppId;
            Font=new Font("Microsoft YaHei UI",9.5F);
            BackColor=Color.FromArgb(242,246,248); ForeColor=Color.FromArgb(28,50,70);
            StartPosition=FormStartPosition.CenterParent; ClientSize=new Size(1170,655); MinimumSize=new Size(1010,550);
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=6,Padding=new Padding(14)};
            foreach(int h in new[]{40,47,0,46,48,43})layout.RowStyles.Add(h==0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,h));
            Controls.Add(layout);
            summary.Dock=DockStyle.Fill; summary.TextAlign=ContentAlignment.MiddleLeft;
            summary.Font=new Font(Font.FontFamily,10F,FontStyle.Bold);
            layout.Controls.Add(summary);
            var toolbar=Bar();
            search.Width=185;search.Margin=new Padding(3,7,8,3);
            hidden.Text="仅看失效项";hidden.Width=115;hidden.Height=32;
            toolbar.Controls.Add(LabelFor("搜索",44));toolbar.Controls.Add(search);toolbar.Controls.Add(hidden);
            toolbar.Controls.Add(ActionButton("采用工程绑定",127,()=>Replace(project)));
            var fromDevice=ActionButton("采用设备绑定",127,()=>Replace(device.Links));
            fromDevice.Enabled=device!=null;
            toolbar.Controls.Add(fromDevice);
            toolbar.Controls.Add(ActionButton("移除失效绑定",123,RemoveHidden));
            toolbar.Controls.Add(ActionButton("载入方案",97,Import));
            toolbar.Controls.Add(ActionButton("保存方案",97,Save));
            layout.Controls.Add(toolbar);
            grid.Dock=DockStyle.Fill;grid.ReadOnly=true;
            grid.BackgroundColor=Color.White;grid.BorderStyle=BorderStyle.None;
            grid.RowHeadersVisible=grid.AllowUserToAddRows=grid.AllowUserToDeleteRows=grid.MultiSelect=false;
            grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect;
            grid.RowTemplate.Height=30;
            grid.EnableHeadersVisualStyles=false;grid.ColumnHeadersHeight=35;
            grid.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(227,236,240);
            grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(203,237,232);
            grid.DefaultCellStyle.SelectionForeColor=ForeColor;
            grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
            grid.GridColor=Color.FromArgb(224,233,236);
            string[] titles={"CO","状态","功能","DPT","工程绑定","设备绑定","绑定草稿","设备描述符"};
            int[] widths={63,88,0,91,118,123,147,110};
            for(int i=0;i<titles.Length;i++)
            {
                var col=new DataGridViewTextBoxColumn{ HeaderText=titles[i],SortMode=DataGridViewColumnSortMode.NotSortable};
                if(widths[i]==0){col.MinimumWidth=200;col.AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;} else col.Width=widths[i];
                grid.Columns.Add(col);
            }
            grid.CurrentCellChanged+=delegate { Selected(); };
            layout.Controls.Add(grid);
            var inputs=Bar();target.Width=106;target.Height=34;target.TextAlign=ContentAlignment.MiddleLeft;
            edit.Width=288;edit.Margin=new Padding(3,7,3,3);
            inputs.Controls.Add(target);inputs.Controls.Add(edit);
            accept.Text="更新草稿";accept.Width=105;accept.Height=33;accept.BackColor=accent;accept.ForeColor=Color.White;
            accept.FlatStyle=FlatStyle.Flat;
            accept.Click+=delegate{Try(Change);}; inputs.Controls.Add(accept);
            inputs.Controls.Add(LabelFor("多个地址用逗号分隔，第一个为发送地址。留空解除绑定。",454));
            layout.Controls.Add(inputs);
            var actions=Bar();start.Text="0/0/1";start.Width=105;start.Margin=new Padding(4,7,3,3);
            actions.Controls.Add(LabelFor("起始地址",79));actions.Controls.Add(start);
            actions.Controls.Add(ActionButton("补齐未绑定对象",143,Allocate));
            export=ActionButton("导出配置表",136,Export);
            actions.Controls.Add(export);
            send=ActionButton("下载绑定",145,StartReplacement);
            actions.Controls.Add(send);
            actions.Controls.Add(ActionButton("加入本地工程",142,delegate {
                BindingTables.Compile(model,draft);
                model.StagedLinks=Copy(draft);model.LinksUnsaved=true;
                dirty=false;RefreshGrid();status.Text="已加入本地工程，设备未写入。回到参数编辑可保存工程或预览完整下载。";
            }));
            actions.Controls.Add(ActionButton("撤回工程绑定",127,delegate {
                if(!Discard())return;
                model.StagedLinks=null;model.LinksUnsaved=true;
                draft=Copy(device==null ? project : device.Links);dirty=false;RefreshGrid();
            }));
            layout.Controls.Add(actions);
            status.Dock=DockStyle.Fill;status.TextAlign=ContentAlignment.MiddleLeft;status.AutoEllipsis=true;
            layout.Controls.Add(status);
            search.TextChanged+=delegate{RefreshGrid();};
            hidden.CheckedChanged+=delegate{RefreshGrid();};
            FormClosing+=delegate(object s,FormClosingEventArgs e){if(sending || !Discard())e.Cancel=true;};
            RefreshGrid();
        }

        private bool Discard()
        {
            return !dirty || MessageBox.Show(this,"放弃未保存的组地址方案？","通信对象",MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        }
        private void Replace(Dictionary<int,List<int>> entries)
        {
            if(!Discard())return;
            draft=Copy(entries);dirty=true;RefreshGrid();
        }
        private void RefreshGrid()
        {
            int selected=grid.CurrentRow==null ? -1 : (int)grid.CurrentRow.Tag;
            var all=new SortedSet<int>(active.Keys);
            all.UnionWith(project.Keys); all.UnionWith(draft.Keys);
            if(device!=null)all.UnionWith(device.Links.Keys);
            grid.Rows.Clear();
            int prior=-1;
            foreach(int n in all)
            {
                GroupObject co;
                bool enabled=active.TryGetValue(n,out co);
                string ets=BindingTables.Display(project,n);
                string online=device==null?"—":BindingTables.Display(device.Links,n);
                string plan=BindingTables.Display(draft,n);
                bool expired=!enabled && plan.Length>0;
                if(hidden.Checked && !expired)continue;
                string label=enabled?co.Label:"未被当前参数启用";
                string dpt=enabled?co.Dpt:"";
                if((n+" "+label+" "+dpt+" "+ets+" "+online+" "+plan).IndexOf(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)<0)continue;
                string descriptor=device!=null && n>0 && n*2+1<device.Cot.Length?BitConverter.ToString(device.Cot,2*n,2).Replace("-"," "):"—";
                int row=grid.Rows.Add(n,expired?"失效":!enabled?"隐藏":plan.Length>0?"已分配":"未分配",label,dpt,ets,online,plan,descriptor);
                grid.Rows[row].Tag=n;
                if(n==selected) prior=row;
                if(expired) grid.Rows[row].DefaultCellStyle.ForeColor=Color.Firebrick;
                if(plan!=(device==null?ets:online)) grid.Rows[row].Cells[6].Style.BackColor=Color.FromArgb(255,242,205);
            }
            if(prior>=0)grid.CurrentCell=grid.Rows[prior].Cells[2];
            Selected();
            int missing=draft.Keys.Count(k=>!active.ContainsKey(k));
            summary.Text="有效对象 "+active.Count+"     工程关联 "+project.Values.Sum(v=>v.Count)+"     设备关联 "+
                (device==null?"未读":device.Links.Values.Sum(v=>v.Count).ToString())+"     草稿关联 "+draft.Values.Sum(v=>v.Count)
                +"     失效 "+missing+(dirty?"     ·  未保存":"");
            status.ForeColor=accent; export.Enabled=false;
            send.Enabled=false;
            try
            {
                var compiled=BindingTables.Compile(model,draft);
                export.Enabled=warnings.Count==0 && model.Unsupported==0;
                send.Enabled=export.Enabled && CanTransfer(compiled);
                status.Text=warnings.Count>0?warnings[0]:model.Unsupported>0?"含未解析规则，不能导出。":
                    "校验通过    ·    "+(compiled.Adt.Length-2)/2+" 个地址    "+(compiled.Ast.Length-2)/4+" 个关联    "+(compiled.Cot.Length-2)/2+" 个对象槽";
                if(device!=null && export.Enabled)
                    status.Text+="    ·    与设备比较   ADT "+Equal(compiled.Adt,device.Adt)+"   AST "+Equal(compiled.Ast,device.Ast)+"   COT "+Equal(compiled.Cot,device.Cot);
            }
            catch(InvalidDataException ex){status.ForeColor=Color.Firebrick;status.Text=ex.Message;}
        }

        private static string Equal(byte[] a,byte[] b){return a.SequenceEqual(b)?"一致":"不同";}
        private void Selected()
        {
            if(grid.CurrentRow==null || grid.CurrentRow.Tag==null){accept.Enabled=false;edit.Clear();target.Text="请选择对象";return;}
            int n=(int)grid.CurrentRow.Tag; target.Text="CO "+n;
            edit.Text=BindingTables.Display(draft,n);
            accept.Enabled=true;
        }
        private void Change()
        {
            int n=(int)grid.CurrentRow.Tag;
            var values=edit.Text.Split(new[]{',','，',';',' '},StringSplitOptions.RemoveEmptyEntries).Select(BindingTables.ParseGa).ToList();
            if(values.Count>0 && !active.ContainsKey(n))throw new InvalidDataException("隐藏对象只能解除绑定。");
            if(values.Count!=values.Distinct().Count())throw new InvalidDataException("请去掉重复的地址。");
            if(values.Count==0)draft.Remove(n);else draft[n]=values;
            dirty=true;RefreshGrid();
        }
        private void RemoveHidden()
        {
            int[] obsolete=draft.Keys.Where(k=>!active.ContainsKey(k)).ToArray();
            if(obsolete.Length==0)return;
            if(MessageBox.Show(this,"从草稿移除 "+obsolete.Length+" 个未启用对象的绑定？原工程保持不变。","解除绑定",
                MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            foreach(int n in obsolete)draft.Remove(n);
            dirty=true;RefreshGrid();
        }
        private void Allocate()
        {
            int n=BindingTables.ParseGa(start.Text);
            var pending=Copy(draft);
            var used=new HashSet<int>(draft.Values.SelectMany(l=>l));
            foreach(int k in active.Keys.OrderBy(v=>v))
            {
                if(pending.ContainsKey(k))continue;
                while(used.Contains(n))n++;
                if(n>65535)throw new InvalidDataException("剩余地址不足。");
                pending[k]=new List<int>{n};used.Add(n++);
            }
            BindingTables.Compile(model,pending);
            draft=pending;dirty=true;RefreshGrid();
        }

        private void Save()
        {
            using(var picker=new SaveFileDialog {Filter="KNX 组地址方案|*.knxlinks",DefaultExt="knxlinks",FileName=model.AppId+".knxlinks"})
            {
                if(picker.ShowDialog(this)!=DialogResult.OK)return;
                if(!picker.FileName.EndsWith(".knxlinks",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("请选择 .knxlinks 文件。");
                using(var writer=XmlWriter.Create(picker.FileName,new XmlWriterSettings{Indent=true,Encoding=new UTF8Encoding(false)}))
                {
                    writer.WriteStartElement("KnxLinks");writer.WriteAttributeString("application",model.AppId);
                    foreach(int n in draft.Keys.OrderBy(k=>k))
                    {
                        writer.WriteStartElement("Object");writer.WriteAttributeString("number",n.ToString());
                        if(active.ContainsKey(n)) writer.WriteAttributeString("dpt",active[n].Dpt);
                        writer.WriteAttributeString("addresses",BindingTables.Display(draft,n));writer.WriteEndElement();
                    }
                    writer.WriteEndElement();
                }
                dirty=false; RefreshGrid();
            }
        }
        private void Import()
        {
            using(var picker=new OpenFileDialog {Filter="KNX 组地址方案|*.knxlinks"})
            {
                if(picker.ShowDialog(this)!=DialogResult.OK || !Discard())return;
                var result=new Dictionary<int,List<int>>();
                using(var reader=XmlReader.Create(picker.FileName,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=1024*1024}))
                {
                    reader.MoveToContent();
                    if(reader.Name!="KnxLinks" || reader.GetAttribute("application")!=model.AppId)throw new InvalidDataException("应用编号不一致。");
                    while(reader.Read())
                    {
                        if(reader.NodeType!=XmlNodeType.Element)continue;
                        int n;
                        if(reader.Name!="Object" || !Int32.TryParse(reader.GetAttribute("number"),out n) || n<1 || n>65535)
                            throw new InvalidDataException("无效对象。");
                        string dpt=reader.GetAttribute("dpt");
                        if(active.ContainsKey(n) && dpt!=null && active[n].Dpt!=dpt)throw new InvalidDataException("CO "+n+" 的 DPT 不匹配。");
                        result.Add(n,(reader.GetAttribute("addresses")??"").Split(',').Select(BindingTables.ParseGa).ToList());
                    }
                }
                draft=result;dirty=false;RefreshGrid();
            }
        }
        private void Export()
        {
            var compiled=BindingTables.Compile(model,draft);
            using(var picker=new FolderBrowserDialog{Description="在所选目录中新建组地址导出目录"})
            {
                if(picker.ShowDialog(this)!=DialogResult.OK)return;
                string dir=Path.Combine(picker.SelectedPath,"KNX-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir,"ADT.bin"),compiled.Adt);
                File.WriteAllBytes(Path.Combine(dir,"AST.bin"),compiled.Ast);
                File.WriteAllBytes(Path.Combine(dir,"COT.bin"),compiled.Cot);
                using(var writer=XmlWriter.Create(Path.Combine(dir,"GroupAddresses.xml"),new XmlWriterSettings{Indent=true,Encoding=new UTF8Encoding(false)}))
                {
                    const string ns="http://knx.org/xml/ga-export/01";
                    writer.WriteStartElement("GroupAddress-Export",ns);
                    foreach(var main in draft.Values.SelectMany(l=>l).Distinct().OrderBy(x=>x).GroupBy(v=>v>>11))
                    {
                        Range(writer,ns,"主组 "+main.Key,main.Key<<11,2048);
                        foreach(var middle in main.GroupBy(v=>v>>8))
                        {
                            Range(writer,ns,"中组 "+(middle.Key&7),middle.Key<<8,256);
                            foreach(int addr in middle)
                            {
                                GroupObject co=active[draft.First(pair=>pair.Value.Contains(addr)).Key];
                                writer.WriteStartElement("GroupAddress",ns);
                                writer.WriteAttributeString("Name","CO "+co.Number+" "+co.Label);
                                writer.WriteAttributeString("Address",BindingTables.Ga(addr));
                                var parts=co.Dpt.Split('.');
                                int t;
                                if(parts.Length==2 && Int32.TryParse(parts[1],out t))writer.WriteAttributeString("DPTs","DPST-"+parts[0]+"-"+t);
                                writer.WriteEndElement();
                            }
                            writer.WriteEndElement();
                        }
                        writer.WriteEndElement();
                    }
                    writer.WriteEndElement();
                }
                ExportShortcuts(Path.Combine(dir,"QuickSend.xml"),compiled,active,model.AppId);
                File.WriteAllText(Path.Combine(dir,"README.txt"),model.AppId+"\r\n逻辑表和组地址 XML 不含设备身份、MCB 或加载流程，不能作为完整下载镜像。\r\nQuickSend.xml 可从快捷发送窗口载入。空值项不预设写值。仅监视对象未必响应组读取。\r\n",Encoding.UTF8);
                status.Text="已导出 "+dir;
            }
        }
        internal static void ExportShortcuts(string file,BindingTables tables,Dictionary<int,GroupObject> objects,string app=null)
        {
            QuickSendStore.Save(file,ProjectShortcuts.Generate(tables,objects,app));
        }
        private static void Range(XmlWriter w,string ns,string name,int start,int count)
        {
            w.WriteStartElement("GroupRange",ns);w.WriteAttributeString("Name",name);
            w.WriteAttributeString("RangeStart",Math.Max(1,start).ToString());
            w.WriteAttributeString("RangeEnd",(start+count-1).ToString());
        }
    }
}
