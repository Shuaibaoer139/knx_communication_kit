using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace KnxGroupMonitor
{
    internal sealed partial class ParameterEditor
    {
        private readonly TreeView pages = new TreeView();
        private readonly TabControl panels = new TabControl();
        private readonly TabPage draftPane = new TabPage("编辑草稿");
        private readonly Button apply = new Button(), undo = new Button(), save = new Button(), load = new Button();
        private readonly Label editTitle = new Label(), editPath = new Label(), editMeta = new Label(),
            editNote = new Label(), fieldSummary = new Label(), draftSummary = new Label();
        private readonly Panel input = new Panel();
        private readonly TextBox textValue = new TextBox();
        private readonly ComboBox optionValue = new ComboBox();
        private readonly LinkLabel toDevice = new LinkLabel();
        private TableLayoutPanel draftBar;
        private bool updating;
        private FieldItem field;
        private string selectedPage = "all";
        private readonly Dictionary<string,TreeNode> nodes = new Dictionary<string,TreeNode>();
        private DynamicModel Model { get { return App == null ? null : App.Model; } }

        private void SetupDynamic(TableLayoutPanel body,Control hardware)
        {
            var nav = LayoutGrid(new int[]{0}, new int[]{43,0,43});
            nav.BackColor=Color.White;
            nav.Margin=new Padding(0,0,12,0);
            var title=Caption("  参数分类");
            title.Font=new Font(Font,FontStyle.Bold);
            Put(nav,title,0,0);
            pages.HideSelection=false;
            pages.FullRowSelect=true;
            pages.ShowLines=false;
            pages.ShowNodeToolTips=true;
            pages.BorderStyle=BorderStyle.None;
            pages.ForeColor=ink;
            pages.ItemHeight=30;
            pages.Indent=14;
            Put(nav,pages,0,1);
            pages.AfterSelect+=delegate {
                if (updating || pages.SelectedNode==null) return;
                updating=true;
                selectedPage=pages.SelectedNode.Name;
                query.Clear(); liveOnly.Checked=false;
                updating=false;
                RefreshRows();
            };
            draftBar=LayoutGrid(new int[]{0,105},new int[]{42});
            Style(load,"载入草稿",false); Style(save,"保存草稿",false);
            Put(draftBar,load,0,0); Put(draftBar,save,1,0);
            Put(nav,draftBar,0,2);
            Put(body,nav,0,0);
            panels.TabPages.Add(draftPane);
            var devicePane = new TabPage("周期验证");
            panels.TabPages.Add(devicePane);
            SetupTransfer();
            devicePane.Controls.Add(hardware);
            Put(body,panels,2,0);
            var layout=LayoutGrid(new int[]{0},new int[]{49,60,60,54,35,43,50,36,0,49});
            layout.Padding=new Padding(11,8,11,5);
            layout.BackColor=Color.White;
            draftPane.Controls.Add(layout);
            foreach (var label in new[]{editTitle,editPath,editMeta,editNote,fieldSummary,draftSummary})
            {
                label.TextAlign=ContentAlignment.MiddleLeft;
                label.AutoEllipsis=true;
                label.ForeColor=ink;
            }
            editTitle.Font=new Font(Font.FontFamily,11,FontStyle.Bold);
            editPath.ForeColor=Color.SlateGray;
            fieldSummary.ForeColor=accent;
            Put(layout,editPath,0,0); Put(layout,editTitle,0,1);
            Put(layout,fieldSummary,0,2); Put(layout,editMeta,0,3);
            Put(layout,Caption("草稿设定"),0,4);
            textValue.Dock=optionValue.Dock=DockStyle.Top;
            optionValue.DropDownStyle=ComboBoxStyle.DropDownList;
            optionValue.DropDownWidth=364;
            input.Controls.Add(textValue); input.Controls.Add(optionValue);
            Put(layout,input,0,5);
            var actions=LayoutGrid(new int[]{0,96},new int[]{45});
            Style(apply,"应用到草稿",true); Style(undo,"还原此项",false);
            Put(actions,apply,0,0); Put(actions,undo,1,0);
            Put(layout,actions,0,6);
            toDevice.Text="转到 P-2 周期验证";
            toDevice.TextAlign=ContentAlignment.MiddleLeft;
            toDevice.LinkColor=accent;
            Put(layout,toDevice,0,7);
            Put(layout,editNote,0,8);
            draftSummary.BackColor=BackColor;
            Put(layout,draftSummary,0,9);
            apply.Click+=delegate { ChangeField(false); };
            panels.SelectedIndexChanged+=delegate {
                if(panels.SelectedIndex==1 && !busy && Model!=null && Period!=0)
                {
                    var pending=Model.Fields.Find(f=>f.Visible && f.Definition.Key=="P-2" && Model.Draft.ContainsKey(f.Id));
                    if(pending!=null && (pending.Value=="15" || pending.Value=="30"))
                        choice.SelectedIndex=pending.Value=="15"?0:1;
                    else if(pending!=null) { choice.SelectedIndex=Period==15?0:Period==30?1:-1; diff.Text="快速验证只支持 15 或 30 秒。其他值请使用差异下载。"; }
                }
            };
            undo.Click+=delegate { ChangeField(true); };
            textValue.KeyDown+=delegate(object s,KeyEventArgs e) {
                if(e.KeyCode==Keys.Enter && apply.Enabled) { e.SuppressKeyPress=true; ChangeField(false); }
            };
            save.Click+=delegate { SaveDraft(); };
            load.Click+=delegate { LoadDraft(); };
            toDevice.Click+=delegate {
                if (field!=null && field.Definition.Key=="P-2" && Period>0)
                {
                    if(field.Value=="15" || field.Value=="30") choice.SelectedIndex=field.Value=="15"?0:1;
                    else { editNote.Text="快速验证只支持 15 或 30 秒。其他值请使用差异下载。"; return; }
                }
                panels.SelectedIndex=1;
            };
            grid.CurrentCellChanged+=delegate { if (!updating) ShowField(); };
            grid.CellDoubleClick+=delegate { panels.SelectedIndex=0; if (input.Enabled) { if (optionValue.Visible) optionValue.Focus(); else textValue.Focus(); } };
            ShowField();
        }

        private bool ConfirmDiscard()
        {
            foreach (var app in apps.Items)
                if (((ApplicationSummary)app).Model.Unsaved || ((ApplicationSummary)app).Model.LinksUnsaved || ((ApplicationSummary)app).Model.PresetsUnsaved)
                    return MessageBox.Show(this,"有未保存的参数、绑定或预置地址表。放弃修改并继续？","参数编辑",
                        MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
            return true;
        }
        private void SaveDraft()
        {
            if (Model==null) return;
            using(var dialog=new SaveFileDialog { Filter="KNX 参数草稿|*.knxdraft",FileName=App.Id+".knxdraft",DefaultExt="knxdraft" })
            {
                if(dialog.ShowDialog(this)!=DialogResult.OK) return;
                try {
                    if(!String.Equals(Path.GetExtension(dialog.FileName),".knxdraft",StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("请选择 .knxdraft 文件。");
                    Model.Save(dialog.FileName,App.Id); UpdateSummary();
                    status.Text="已保存本地草稿    "+dialog.FileName;
                } catch(Exception ex) { status.Text="保存失败    "+ex.Message; }
            }
        }
        private void LoadDraft()
        {
            if (Model==null) return;
            using(var dialog=new OpenFileDialog { Filter="KNX 参数草稿|*.knxdraft" })
            {
                if(dialog.ShowDialog(this)!=DialogResult.OK) return;
                if(Model.Unsaved && MessageBox.Show(this,"替换当前应用未保存的草稿？","载入草稿",
                    MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
                try {
                    Model.Load(dialog.FileName,App.Id);
                    RebuildTree(true);
                    status.Text="已载入本地草稿。设备和工程文件未更改。";
                } catch(Exception ex) { status.Text="载入失败    "+ex.Message; }
            }
        }
        private void RebuildTree(bool reset)
        {
            if (reset) selectedPage="all";
            var expanded=new HashSet<string>();
            foreach(var pair in nodes) if(pair.Value.IsExpanded) expanded.Add(pair.Key);
            updating=true; pages.BeginUpdate();
            try
            {
                pages.Nodes.Clear(); nodes.Clear();
                if(Model!=null)
                {
                    Model.Recalculate(Eligible ? sample : null);
                    // A freshly read value may now agree with the pending P-2 change.
                    if (sample != null && Eligible)
                    {
                        foreach (var f in Model.Fields)
                            if (f.Definition.Key=="P-2" && f.Original==f.Value && Model.Draft.Remove(f.Id))
                                Model.Unsaved=true;
                    }
                    if(Model.Available)
                    {
                        nodes["all"]=pages.Nodes.Add("all","全部可见参数");
                        nodes["changed"]=pages.Nodes.Add("changed","草稿更改  ·  "+Model.Draft.Count);
                        foreach(var page in Model.Pages)
                        {
                            if(!page.Visible) continue;
                            TreeNode parent;
                            TreeNodeCollection list=nodes.TryGetValue(page.ParentId,out parent) ? parent.Nodes : pages.Nodes;
                            TreeNode n=list.Add(page.Id,page.Label);
                            n.ToolTipText=page.Path;
                            nodes[page.Id]=n;
                        }
                    }
                    nodes["raw"]=pages.Nodes.Add("raw","全部定义  ·  "+App.Parameters);
                    foreach(var pair in nodes)
                        if(pair.Value.Level==0 || expanded.Contains(pair.Key)) pair.Value.Expand();
                    if(!nodes.ContainsKey(selectedPage)) selectedPage=Model.Available?"all":"raw";
                    pages.SelectedNode=nodes[selectedPage];
                    if(pages.Nodes.Count>0 && selectedPage=="all") pages.TopNode=pages.Nodes[0];
                }
            }
            finally { pages.EndUpdate(); updating=false; }
            RefreshRows();
            UpdateSummary();
            RefreshTransfer();
            RefreshFunctions(reset);
        }

        private void UpdateSummary()
        {
            load.Enabled=save.Enabled=Model!=null && Model.Available;
            int hidden=0;
            if(Model!=null)
            {
                var ids=new HashSet<string>(Model.Draft.Keys);
                foreach(var f in Model.Fields) if(f.Visible) ids.Remove(f.Id);
                hidden=ids.Count;
            }
            draftSummary.Text=Model==null ? "  尚未载入应用" :
                "  草稿 " + Model.Draft.Count + " 项   ·   隐藏 " + hidden + " 项" + (Model.Unsaved ? "   ·   未保存" : "")
                + (Model.LinksUnsaved?"   ·   绑定未存":"")
                + (Model.PresetsUnsaved?"   ·   预置未存":"")
                + (Model.Unsupported>0?"\r\n  部分动态规则未展开":"");
            if(coTree!=null)coTree.Invalidate();
        }
        private bool WithinPage(string key)
        {
            TreeNode n;
            if(!nodes.TryGetValue(key,out n)) return false;
            for(;n!=null;n=n.Parent) if(n.Name==selectedPage) return true;
            return false;
        }

        private bool ShowDynamicRows()
        {
            if(updating) return true;
            if(Model==null || !Model.Available || (liveOnly.Checked && !Full) || selectedPage=="raw")
            {
                grid.Columns[2].HeaderText="默认编码";
                return false;
            }
            grid.Columns[2].HeaderText="设定值";
            string filter=query.Text.Trim();
            string previous=field==null ? null : field.Id;
            updating=true; grid.SuspendLayout();
            try
            {
                grid.Rows.Clear();
                var rows=new List<DataGridViewRow>();
                var added=new HashSet<string>();
                int selected=0;
                foreach(var f in Model.Fields)
                {
                    if(selectedPage=="changed")
                    {
                        if(!Model.Draft.ContainsKey(f.Id) || !added.Add(f.Id)) continue;
                    }
                    else if(!f.Visible || (selectedPage!="all" && filter.Length==0 && !WithinPage(f.Page))) continue;
                    var p=f.Definition;
                    if(liveOnly.Checked && f.Live==null) continue;
                    if(filter.Length>0 && (p.Key+" "+p.Name+" "+f.Path+" "+f.Label).IndexOf(filter,StringComparison.OrdinalIgnoreCase)<0) continue;
                    var row=new DataGridViewRow {Tag=f, Height=31};
                    string formatted=f.Type.Format(f.Value,f.Unit);
                    string online=f.Live==null ? "—" : f.Type.Format(f.Live,f.Unit);
                    row.CreateCells(grid,p.Key,(f.Visible?"":"[隐藏] ")+f.Label,formatted,online);
                    row.Cells[1].ToolTipText=f.Path+"\r\n"+f.Label+"\r\n"+f.Id;
                    row.Cells[2].ToolTipText=formatted+"  ·  编码 "+f.Value;
                    if(Model.Draft.ContainsKey(f.Id))
                    {
                        row.DefaultCellStyle.BackColor=Color.FromArgb(255,242,205);
                        row.Cells[2].Style.ForeColor=Color.FromArgb(146,76,5);
                    }
                    if(online!="—") row.Cells[3].Style.ForeColor=accent;
                    if(f.Id==previous) selected=rows.Count;
                    rows.Add(row);
                }
                if(rows.Count>0)
                {
                    grid.Rows.AddRange(rows.ToArray());
                    grid.CurrentCell=grid.Rows[selected].Cells[1];
                }
                counter.Text=rows.Count+" 项    ·    "+(filter.Length>0?"搜索结果":"按页面条件显示")+"    ·    黄色为草稿更改，— 为未读取";
            }
            finally { grid.ResumeLayout(); updating=false; }
            ShowField();
            return true;
        }

        private void ShowField()
        {
            field=grid.CurrentRow==null ? null : grid.CurrentRow.Tag as FieldItem;
            bool editable=field!=null && field.Visible && !field.Locked;
            input.Enabled=apply.Enabled=editable;
            undo.Enabled=field!=null && Model!=null && Model.Draft.ContainsKey(field.Id);
            toDevice.Visible=field!=null && field.Definition.Key=="P-2" && Eligible;
            textValue.Clear(); optionValue.Items.Clear();
            editNote.ForeColor=Color.SlateGray;
            if(field==null)
            {
                editPath.Text=editMeta.Text=fieldSummary.Text="";
                editTitle.Text=App==null?"打开产品或工程":"选择一个可见参数";
                editNote.Text=App==null?"支持 KNX 产品包、工程和 MTXML。":
                    "全部定义和已读取列表仅供查阅。选择左侧分类可编辑可见参数。";
                return;
            }
            var f=field;
            var p=f.Definition;
            editPath.Text=f.Path;
            editTitle.Text=p.Key+"   "+f.Label;
            fieldSummary.Text="原值    "+f.Type.Format(f.Original,f.Unit)+"\r\n设定    "+f.Type.Format(f.Value,f.Unit);
            string range=f.Type.Options.Count>0? f.Type.Options.Count+" 个选项" :
                f.Type.Kind=="TypeText" ? "文本，UTF-8 字节数受限" : f.Type.Min+" 至 "+f.Type.Max+" "+f.Unit;
            editMeta.Text=range+"\r\n"+(p.Base!=null?"模块相对偏移":p.Offset==null?"未指定直接偏移":"偏移 "+p.Offset+"."+p.Bit)
                +"    "+(String.IsNullOrEmpty(f.Type.Bits)?"":f.Type.Bits+" 位");
            optionValue.Visible=f.Type.Options.Count>0;
            textValue.Visible=f.Type.Options.Count==0;
            if(f.Type.Options.Count>0)
            {
                foreach(var o in f.Type.Options) { optionValue.Items.Add(o); if(o.Value==f.Value) optionValue.SelectedItem=o; }
            }
            else textValue.Text=f.Value;
            editNote.Text=!f.Visible?"当前条件已隐藏此项。更改仍保留，可还原。":
                f.Locked?"此项为只读或暂不支持编辑。":
                "应用后立即重算可见页面。完整读取后，可在「差异下载」核对改动。";
        }

        private void ChangeField(bool revert)
        {
            if(field==null || busy) return;
            try
            {
                var prior=new Dictionary<string,string>(Model.Draft);
                if(revert) { Model.Draft.Remove(field.Id); Model.Unsaved=true; }
                else
                {
                    var selection=optionValue.SelectedItem as Option;
                    Model.Set(field, field.Type.Options.Count>0 ? (selection==null ? null : selection.Value) : textValue.Text);
                }
                Model.UndoSnapshot=prior;
                string key=field.Definition.Key;
                RebuildTree(false);
                status.Text=key+(revert?" 已还原。":" 已更新本地草稿。")+"    设备未更改。";
            }
            catch(Exception ex) { editNote.ForeColor=Color.Firebrick; editNote.Text=ex.Message; }
        }
    }
}
