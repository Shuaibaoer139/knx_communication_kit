using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace KnxGroupMonitor
{
    internal sealed partial class ParameterEditor
    {
        private readonly Button toggleView=new Button(),linkMenu=new Button(),bindCo=new Button(),
            readCo=new Button(),writeCo=new Button(),xmlButton=new Button();
        private readonly TreeView coTree=new TreeView(),pageTree=new TreeView();
        private readonly ComboBox gaChoice=new ComboBox(),busValue=new ComboBox();
        private readonly TextBox gaDraft=new TextBox();
        private readonly ToolStripMenuItem makeSending=new ToolStripMenuItem("将所选地址设为发送地址"),unlinkAddress=new ToolStripMenuItem("解除所选地址"),
            fillFolder=new ToolStripMenuItem("一键绑定本组"),undoFolder=new ToolStripMenuItem("撤销上次绑定");
        private readonly Label sendingLabel=new Label();
        private readonly Button hiddenLinks=new Button();
        private readonly Label pageTitle=new Label(),coTitle=new Label(),coNote=new Label(),deviceName=new Label();
        private readonly Panel formPage=new FieldSurface();
        private readonly ToolTip hints=new ToolTip{AutoPopDelay=18000};
        private readonly Color blue=Color.FromArgb(0,99,163),paleBlue=Color.FromArgb(224,241,252);
        private SplitContainer functionBody;
        private TableLayoutPanel advancedBody;
        private FolderBindings coBindings;
        private DefaultBindings defaults;
        private bool advanced,refreshing;
        private Font boldUi;
        private string defaultError="";
        private Dictionary<string,PageItem> pageIndex;
        private Dictionary<string,TreeNode> coNodes=new Dictionary<string,TreeNode>();
        private Dictionary<string,TreeNode> pageNodes=new Dictionary<string,TreeNode>();
        private GroupObject SelectedCo{get{return coTree.SelectedNode==null?null:coTree.SelectedNode.Tag as GroupObject;}}
        private void ShowAdvanced(bool enabled){
            advanced=enabled;
            SyncWorkspaceHeader();
            toggleView.Text=enabled?"功能视图":"高级表格";
            advancedBody.Visible=enabled;functionBody.Visible=!enabled;
            if(enabled && Model!=null)RebuildTree(false);
            else if(!enabled)RefreshFunctions(false);
        }
        private void Heading(Label text,string caption){
            text.Text=caption;text.Font=boldUi;text.TextAlign=ContentAlignment.MiddleLeft;
            text.Padding=new Padding(9,0,3,0);text.AutoEllipsis=true;
            text.BackColor=Color.FromArgb(230,237,242);
        }
        private void SetupFunctions(Control host){
            boldUi=new Font(Font,FontStyle.Bold);
            functionBody=new SplitContainer{
                Size=ClientSize,Dock=DockStyle.Fill,Margin=Padding.Empty,FixedPanel=FixedPanel.Panel1,
                Panel1MinSize=285,Panel2MinSize=620,SplitterWidth=9,SplitterDistance=364
            };
            functionBody.Paint+=delegate(object sender,PaintEventArgs e){
                var r=functionBody.SplitterRectangle;
                int x=r.Left+r.Width/2,y=r.Top+r.Height/2;
                using(var pen=new Pen(Color.FromArgb(159,181,194),2))
                    e.Graphics.DrawLine(pen,x,y-18,x,y+18);
            };
            functionBody.SplitterMoved+=delegate{coTree.Invalidate();};
            functionBody.DoubleClick+=delegate{
                functionBody.SplitterDistance=Math.Max(functionBody.Panel1MinSize,Math.Min(364,
                    functionBody.ClientSize.Width-functionBody.Panel2MinSize-functionBody.SplitterWidth));
            };
            hints.SetToolTip(functionBody,"拖动调整通信对象栏宽度，双击恢复默认宽度。");
            host.Controls.Add(functionBody);
            var left=LayoutGrid(new[]{0},new[]{44,0,38,38,40,38});
            left.BackColor=Color.White;
            functionBody.Panel1.Controls.Add(left);Heading(deviceName,"通信对象");Put(left,deviceName,0,0);
            foreach(var t in new[]{coTree,pageTree}){
                t.HideSelection=false;t.FullRowSelect=true;t.ShowLines=false;t.ShowNodeToolTips=true;
                t.BorderStyle=BorderStyle.None;t.Indent=14;t.ItemHeight=32;t.ForeColor=ink;
                t.BackColor=Color.White;
            }
            coTree.DrawMode=TreeViewDrawMode.OwnerDrawAll;
            coTree.ItemHeight=31;
            coTree.DrawNode+=DrawCo;
            coTree.AfterSelect+=delegate{if(!refreshing)SelectCo(true);};
            coTree.MouseDown+=delegate(object sender,MouseEventArgs e){
                if(e.Button!=MouseButtons.Left || e.X<coTree.ClientSize.Width-82)return;
                for(var n=coTree.TopNode;n!=null;n=n.NextVisibleNode){
                    if(n.Bounds.Top>e.Y)break;
                    if(n.Tag is string && n.Bounds.Bottom>e.Y && n.Nodes.Count>0){
                        coTree.SelectedNode=n;FillSelected();return;
                    }
                }
            };
            Put(left,coTree,0,1);
            var strip=LayoutGrid(new[]{0,46},new[]{38});strip.BackColor=Color.FromArgb(234,241,246);
            Heading(coTitle,"请选择通信对象");Put(strip,coTitle,0,0);
            Style(linkMenu,"···",false);Put(strip,linkMenu,1,0);Put(left,strip,0,2);
            hints.SetToolTip(linkMenu,"设置发送地址、解除地址、撤销绑定");
            var menu=new ContextMenuStrip{Font=Font};
            menu.Items.AddRange(new ToolStripItem[]{makeSending,unlinkAddress,new ToolStripSeparator(),fillFolder,undoFolder});
            linkMenu.Click+=delegate{menu.Show(linkMenu,new Point(0,linkMenu.Height));};
            Disposed+=delegate{menu.Dispose();};
            undoFolder.Click+=delegate{if(coBindings!=null){coBindings.Undo();RefreshObjectList();UpdateSummary();status.Text="已撤销上次绑定，设备未更改。";}};
            fillFolder.Click+=delegate{FillSelected();};
            makeSending.Click+=delegate{ChangeSending(false);};
            unlinkAddress.Click+=delegate{ChangeSending(true);};
            var bind=LayoutGrid(new[]{0,78},new[]{38});
            gaDraft.Margin=new Padding(9,8,4,3);Style(bindCo,"绑定",false);
            Put(bind,gaDraft,0,0);Put(bind,bindCo,1,0);Put(left,bind,0,3);
            bindCo.Click+=delegate{BindSelected();};
            gaDraft.KeyDown+=delegate(object s,KeyEventArgs e){if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;BindSelected();}};
            hints.SetToolTip(gaDraft,"输入全部关联地址，用逗号、分号或空格分隔。首项为发送地址。");
            sendingLabel.TextAlign=ContentAlignment.MiddleLeft;sendingLabel.ForeColor=blue;
            var io=LayoutGrid(new[]{112,0,60,60},new[]{39});
            gaChoice.DropDownStyle=ComboBoxStyle.DropDownList;gaChoice.Margin=new Padding(8,7,3,2);
            busValue.Margin=new Padding(2,7,2,2);
            Style(readCo,"读",false);Style(writeCo,"写",true);
            Put(io,gaChoice,0,0);Put(io,busValue,1,0);Put(io,readCo,2,0);Put(io,writeCo,3,0);Put(left,io,0,4);
            hints.SetToolTip(gaChoice,"本次组报文的目标地址");hints.SetToolTip(busValue,"写入值。DPT 5.001 使用 0 到 100 的百分比。");
            readCo.Click+=delegate{SendCo(false);};writeCo.Click+=delegate{SendCo(true);};
            gaDraft.TextChanged+=delegate{RefreshIo();};gaChoice.SelectedIndexChanged+=delegate{
                RefreshIo();
                if(gaChoice.SelectedIndex>=0){
                    coNote.ForeColor=blue;
                    coNote.Text=gaChoice.SelectedIndex>0?"测试目标 "+gaChoice.Text+"    ·    读响应可能发往 "+gaChoice.Items[0]:
                        "本次测试目标为发送地址 "+gaChoice.Text;
                }
            };
            busValue.TextChanged+=delegate{RefreshIo();};
            coNote.Padding=new Padding(7,0,3,0);coNote.AutoEllipsis=true;coNote.ForeColor=blue;
            coNote.TextAlign=ContentAlignment.MiddleLeft;Put(left,coNote,0,5);
            var right=LayoutGrid(new[]{0},new[]{44,0});
            rightHost=new Panel{Margin=Padding.Empty,BackColor=Color.White};
            rightHost.Dock=DockStyle.Fill;functionBody.Panel2.Controls.Add(rightHost);
            configurationView=right;rightHost.Controls.Add(right);
            var top=LayoutGrid(new[]{0,178},new[]{39});
            top.BackColor=Color.FromArgb(230,237,242);
            Heading(pageTitle,"参数");Put(top,pageTitle,0,0);
            Style(hiddenLinks,"隐藏绑定",false);
            hiddenLinks.Click+=delegate{ReviewHidden();};
            Put(top,hiddenLinks,1,0);Put(right,top,0,0);
            var split=LayoutGrid(new[]{216,0},new[]{0});
            Put(right,split,0,1);
            pageTree.ItemHeight=36;pageTree.BackColor=Color.FromArgb(247,249,251);
            pageTree.AfterSelect+=delegate(object sender,TreeViewEventArgs e){
                if(refreshing || foldingPage || e.Node==null)return;
                if(!IsContentPage(e.Node))return;
                RenderPage(e.Node);HighlightFolder();
            };
            pageTree.BeforeCollapse+=delegate{foldingPage=true;};
            pageTree.AfterCollapse+=delegate{foldingPage=false;};
            Put(split,pageTree,0,0);
            formPage.AutoScroll=true;formPage.BackColor=Color.White;formPage.Margin=new Padding(2,3,0,0);
            Put(split,formPage,1,0);
            SetupMonitor();
            configurationView.BringToFront();
            advancedBody.Visible=false;functionBody.BringToFront();
            Disposed+=delegate{boldUi.Dispose();hints.Dispose();};
            RefreshFunctions(true);
        }
        private void DrawCo(object sender,DrawTreeNodeEventArgs e){
            if(e.Node==null || e.Bounds.Height<=0)return;
            int y=e.Bounds.Top,w=coTree.ClientSize.Width,h=coTree.ItemHeight;
            bool selection=coTree.SelectedNode==e.Node;
            var co=e.Node.Tag as GroupObject;
            var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix;
            using(var brush=new SolidBrush(selection?paleBlue:co==null?Color.FromArgb(244,247,249):Color.White))
                e.Graphics.FillRectangle(brush,0,y,w,h);
            if(co==null){
                TextRenderer.DrawText(e.Graphics,e.Node.Nodes.Count==0?"":e.Node.IsExpanded?"−":"+",boldUi,new Rectangle(5,y,19,h),ink,flags);
                using(var brush=new SolidBrush(Color.FromArgb(217,163,67))){
                    e.Graphics.FillRectangle(brush,26,y+7,8,4);
                    e.Graphics.FillRectangle(brush,26,y+10,16,10);
                }
                TextRenderer.DrawText(e.Graphics,e.Node.Text,boldUi,new Rectangle(47,y,w-135,h),ink,flags);
                if(e.Node.Nodes.Count>0)TextRenderer.DrawText(e.Graphics,"一键绑定",Font,new Rectangle(w-81,y,76,h),blue,flags|TextFormatFlags.HorizontalCenter);
                return;
            }
            bool bound=coBindings!=null && coBindings.Current.ContainsKey(co.Number) && coBindings.Current[co.Number].Count>0;
            bool pending=coBindings!=null && coBindings.Changed(co.Number) && coBindings.Model.LinksUnsaved;
            var color=pending?Color.FromArgb(163,88,0):bound?blue:Color.FromArgb(118,132,144);
            TextRenderer.DrawText(e.Graphics,(pending?"*":"")+(coBindings==null?"":coBindings.Address(co.Number)),Font,
                new Rectangle(6,y,98,h),color,flags);
            string text=co.Number+" · "+co.Label;
            text=System.Text.RegularExpressions.Regex.Replace(text,@"人体存在检测 (\d+) · 人体存在","通道 $1 · 存在");
            text=System.Text.RegularExpressions.Regex.Replace(text,@"人体存在检测 (\d+) · ","通道 $1 · ");
            TextRenderer.DrawText(e.Graphics,text,Font,new Rectangle(106,y,w-109,h),selection?blue:ink,flags);
        }
        private PageItem RootPage(PageItem page){
            PageItem parent;
            while(page!=null && page.ParentId!=null && pageIndex.TryGetValue(page.ParentId,out parent))page=parent;
            return page;
        }
        private string GroupKey(GroupObject co){
            if(Model.IsDimmer)return DefaultBindings.DimmerFolder(co.Number);
            if(Model.AppId==ChannelTemplate.ApplicationId)return co.Number<=3?"通用":"通道 "+ChannelTemplate.Letter((co.Number-4)/25+1);
            var p=RootPage(co.Page);return p==null?"通用":p.Label;
        }
        private void RefreshFunctions(bool reset){
            if(functionBody==null)return;
            refreshing=true;
            string current=reset||pageTree.SelectedNode==null?null:pageTree.SelectedNode.Name;
            bool repaint=false;
            TreeNode show=null;
            try{
                if(Model==null || !Model.Available){
                    pageNodes.Clear();pageTree.Nodes.Clear();
                    coBindings=null;defaults=null;coTree.Nodes.Clear();coNodes.Clear();pageIndex=null;
                    deviceName.Text="通信对象";pageTitle.Text="请先打开产品或工程";
                    ClearForm();SelectCo(false);RefreshRoutes();return;
                }
                if(reset || coBindings==null || coBindings.Model!=Model){
                    defaults=Model.CustomDefaults;defaultError="";
                    try{
                        string file=DefaultBindings.BuiltIn(Model.AppId);
                        if(defaults==null && file!=null)defaults=DefaultBindings.Read(file,Model.AppId);
                    }catch(Exception e){defaultError=e.Message;}
                }
                try{
                    var old=coBindings;
                    coBindings=new FolderBindings(Model,Full?tables:null,defaults);
                    if(!reset || Model.Draft.Count>0)coBindings.UpdateTypes(old);
                }
                catch(Exception e){status.Text=e.Message;coBindings=null;coTree.Nodes.Clear();ClearForm();SelectCo(false);return;}
                deviceName.Text=(Model.Project==null||String.IsNullOrEmpty(Model.Project.Address)?"":Model.Project.Address+"   ")+
                    (Model.VerifiedSource?"人体移动传感器（PIR）":Model.CombinedDimmer?"4/8 路调光器":Model.IsDimmer?"四路调光器":Model.AppId==ChannelTemplate.ApplicationId?"开关执行器":"通信对象")+"    ·    "+Model.Objects.Count+" CO";
                var visible=Model.Pages.Where(p=>p.Visible).GroupBy(p=>p.Id).Select(g=>g.First()).ToList();
                pageIndex=visible.ToDictionary(p=>p.Id);
                repaint=reset || pageNodes.Count!=visible.Count || visible.Any(p=>!pageNodes.ContainsKey(p.Id) ||
                    ((PageItem)pageNodes[p.Id].Tag).ParentId!=p.ParentId);
                string top=reset || pageTree.TopNode==null?null:pageTree.TopNode.Name;
                if(repaint){
                    var expanded=new HashSet<string>(pageNodes.Values.Where(n=>n.IsExpanded).Select(n=>n.Name));
                    pageTree.BeginUpdate();
                    pageNodes.Clear();pageTree.Nodes.Clear();
                    foreach(var p in visible){
                        TreeNode parent;
                        var list=p.ParentId!=null && pageNodes.TryGetValue(p.ParentId,out parent)?parent.Nodes:pageTree.Nodes;
                        var n=list.Add(p.Id,p.Label);n.ToolTipText=p.Path;n.Tag=p;pageNodes[p.Id]=n;
                        if(n.Level==0){n.NodeFont=boldUi;n.ForeColor=ink;}
                    }
                    if(!reset)foreach(var n in pageNodes.Values.Where(n=>expanded.Contains(n.Name)).OrderByDescending(n=>n.Level))n.Expand();
                }else{
                    foreach(var p in visible){
                        var n=pageNodes[p.Id];n.Tag=p;
                        if(n.Text!=p.Label)n.Text=p.Label;
                        if(n.ToolTipText!=p.Path)n.ToolTipText=p.Path;
                    }
                }
                if(!reset && renderedPage!=null)pageNodes.TryGetValue(renderedPage.Id,out show);
                if(show==null)show=pageNodes.Values.FirstOrDefault(n=>((PageItem)n.Tag).Content.OfType<FieldItem>().Any())??pageNodes.Values.FirstOrDefault();
                if(repaint && show!=null){
                    TreeNode choice;
                    if(current==null || !pageNodes.TryGetValue(current,out choice))choice=show;
                    if(!reset)for(var parent=choice.Parent;parent!=null;parent=parent.Parent)if(!parent.IsExpanded)choice=parent;
                    pageTree.SelectedNode=choice;
                    if(reset)choice.EnsureVisible();
                    else if(top!=null && pageNodes.ContainsKey(top) && pageNodes[top].IsVisible)pageTree.TopNode=pageNodes[top];
                }
                if(reset || !ReuseObjectNodes())RefreshObjectList(reset);
            }finally{if(repaint)pageTree.EndUpdate();refreshing=false;}
            RenderPage(show);
        }
        private bool ReuseObjectNodes(){
            if(coNodes.Values.Count(n=>n.Tag is GroupObject)!=Model.Objects.Count)return false;
            foreach(var co in Model.Objects){
                TreeNode node;
                if(!coNodes.TryGetValue("co:"+co.Number,out node) || (string)node.Parent.Tag!=GroupKey(co))return false;
                var prior=(GroupObject)node.Tag;
                if(prior.RefId!=co.RefId || prior.Label!=co.Label || prior.Dpt!=co.Dpt || prior.Flags!=co.Flags ||
                    node.ToolTipText!=CoTip(co))return false;
            }
            foreach(var co in Model.Objects)coNodes["co:"+co.Number].Tag=co;
            undoFolder.Enabled=coBindings.CanUndo;
            UpdateHidden();RefreshIo();RefreshRoutes();
            return true;
        }
        private string CoTip(GroupObject co){
            return co.Label+"\r\nDPT "+co.Dpt+"    首项为发送地址\r\n"+BindingTables.Display(coBindings.Current,co.Number);
        }
        private void RefreshObjectList(bool reset=false){
            bool hold=refreshing;refreshing=true;
            string key=reset||coTree.SelectedNode==null?"":coTree.SelectedNode.Name;
            string previousGroup=key.Length>0 && FolderNode()!=null?FolderNode().Name:"";
            string previousTarget=key.Length>0?gaChoice.Text:"";
            var collapsed=new HashSet<string>(coTree.Nodes.Cast<TreeNode>().Where(n=>!n.IsExpanded).Select(n=>n.Name));
            coTree.BeginUpdate();
            try{
                coTree.Nodes.Clear();coNodes.Clear();
                var groups=new Dictionary<string,TreeNode>();
                Action<string> group=name=>{
                    if(!groups.ContainsKey(name)){
                        var node=coTree.Nodes.Add("group:"+name,name);node.Tag=name;
                        groups.Add(name,node);coNodes.Add(node.Name,node);
                    }
                };
                if(Model.IsDimmer && Model.Objects.Count==0)group("在「通用」启用通道");
                if(Model.AppId!=ChannelTemplate.ApplicationId && !Model.IsDimmer)
                    foreach(var top in pageTree.Nodes.Cast<TreeNode>())group(top.Text);
                foreach(var co in Model.Objects.OrderBy(o=>o.Number)){
                    string name=GroupKey(co);group(name);
                    var node=groups[name].Nodes.Add("co:"+co.Number,co.Number+" · "+(co.Label.Length>19?co.Label.Substring(0,19):co.Label));
                    node.Tag=co;node.ToolTipText=CoTip(co);
                    coNodes[node.Name]=node;
                }
                foreach(var node in groups.Values){
                    if(Model.IsDimmer && node.Nodes.Count==0)continue;
                    node.Text+="   "+node.Nodes.Count;
                    if(!collapsed.Contains(node.Name)||reset)node.Expand();
                }
                TreeNode selected;
                if(!coNodes.TryGetValue(key,out selected) && !coNodes.TryGetValue(previousGroup,out selected)){
                    // A just-hidden object should not silently redirect the read/write controls.
                    selected=key.Length==0?coNodes.Values.FirstOrDefault(n=>n.Tag is GroupObject):null;
                    if(selected==null)selected=coTree.Nodes.Cast<TreeNode>().FirstOrDefault();
                }
                coTree.SelectedNode=selected;
                if(selected!=null)selected.EnsureVisible();
            }finally{coTree.EndUpdate();refreshing=hold;}
            SelectCo(false);
            if(coTree.SelectedNode!=null && coTree.SelectedNode.Name==key && gaChoice.Items.Contains(previousTarget))
                gaChoice.SelectedItem=previousTarget;
            RefreshRoutes();
        }
        private TreeNode FolderNode(){
            var n=coTree.SelectedNode;return n!=null && n.Parent!=null?n.Parent:n;
        }
        private void HighlightFolder(){
            var n=pageTree.SelectedNode;if(n==null || coBindings==null)return;
            while(n.Parent!=null)n=n.Parent;
            TreeNode target;
            if(coNodes.TryGetValue("group:"+n.Text,out target) && FolderNode()!=target){
                refreshing=true;coTree.SelectedNode=target;refreshing=false;SelectCo(false);
            }
        }
        private void SelectCo(bool navigate){
            UpdateHidden();
            var co=SelectedCo;var group=FolderNode();
            bool valid=co!=null && coBindings!=null;
            undoFolder.Enabled=coBindings!=null && coBindings.CanUndo;
            fillFolder.Enabled=coBindings!=null && group!=null && group.Nodes.Count>0;
            xmlButton.Enabled=coBindings!=null;
            hints.SetToolTip(xmlButton,defaults==null?"生成、导入或导出预置组地址 XML":defaults.Name);
            fillFolder.ToolTipText=group==null?"":group.Text+"，只补齐未绑定对象。";
            coTitle.Text=valid?"CO "+co.Number+"   ·   "+co.Dpt+"   ·   "+DefaultBindings.Bits(co)+" 位   "+ObjectFlags(co.Flags):"选择通信对象";
            hints.SetToolTip(coTitle,"C 通信   R 读响应   W 接收写   T 主动发送   U 响应更新   I 初始化读");
            bindCo.Enabled=gaDraft.Enabled=valid;
            gaChoice.Items.Clear();busValue.Items.Clear();busValue.Text="";
            gaDraft.Text=valid?BindingTables.Display(coBindings.Current,co.Number):"";
            if(valid){
                List<int> addresses;
                if(coBindings.Current.TryGetValue(co.Number,out addresses))foreach(int a in addresses)gaChoice.Items.Add(BindingTables.Ga(a));
                if(gaChoice.Items.Count>0)gaChoice.SelectedIndex=0;
                if(co.Dpt.StartsWith("1."))busValue.Items.AddRange(new object[]{"0","1"});
                if(co.Dpt=="5.001")busValue.Items.AddRange(new object[]{"0","50","100"});
                if(co.Dpt=="20.102")busValue.Items.AddRange(new object[]{"1","2","3","4"});
            }
            RefreshIo();coTree.Invalidate();FilterFrames();
            int addressValue;
            coNote.ForeColor=blue;
            coNote.Text=defaultError.Length>0?defaultError:!valid?"选文件夹一键绑定，或选择单个 CO。":
                (co.Flags&24)==0?(HasSession?"仅监听上报，未启用读写。":"仅上报，点击 Open 开始监听。"):
                defaults!=null && defaults.Find(co,out addressValue)?"预置 "+BindingTables.Ga(addressValue)+
                   (gaChoice.Items.Count>0?(connected?"    ·    读写使用所选组地址":"    ·    Open 后可读写"):"    ·    可直接点绑定"):
                   gaChoice.Items.Count>0?"读写使用所选组地址。":"输入组地址后点绑定。";
            if(navigate){
                TreeNode target=null;
                if(valid && co.Page!=null)pageNodes.TryGetValue(co.Page.Id,out target);
                else if(group!=null)target=pageTree.Nodes.Cast<TreeNode>().FirstOrDefault(n=>n.Text==(string)group.Tag);
                if(target!=null && valid){
                    refreshing=true;pageTree.SelectedNode=target;target.EnsureVisible();refreshing=false;RenderPage(target);
                }
            }
        }
        private void ChooseDefaults(){
            if(busy || coBindings==null)return;
            using(var window=new PresetWindow(coBindings,SelectedCo)){
                if(window.ShowDialog(this)!=DialogResult.OK)return;
                if(window.Result==defaults)return;
                coBindings.ReplaceDefaults(window.Result);defaults=window.Result;defaultError="";
                SelectCo(false);UpdateSummary();
                status.Text="已应用预置表，原有绑定保持不变。请保存工程以保留此表。";
            }
        }
        private void FillSelected(){
            var n=FolderNode();if(busy || coBindings==null || n==null || n.Nodes.Count==0)return;
            try{
                if(defaults==null){ChooseDefaults();if(defaults==null)return;}
                coBindings.Fill(n.Nodes.Cast<TreeNode>().Select(node=>(GroupObject)node.Tag));
                RefreshObjectList();UpdateSummary();status.Text=coBindings.Message+"    ·    仅更新本地工程，未下载。";
                hints.SetToolTip(status,status.Text);
            }catch(Exception e){status.Text=e.Message;}
        }
        private void BindSelected(){
            if(busy || SelectedCo==null)return;
            try{
                int n=SelectedCo.Number;
                string value=gaDraft.Text;int ga;
                if(String.IsNullOrWhiteSpace(value) && !coBindings.Current.ContainsKey(n)){
                    if(defaults==null || !defaults.Find(SelectedCo,out ga))throw new InvalidDataException("请先填写组地址。");
                    value=BindingTables.Ga(ga);
                }
                coBindings.Bind(n,value);RefreshObjectList();UpdateSummary();
                status.Text="CO "+n+"    "+coBindings.Address(n)+"    ·    已更新本地工程，未下载。";
            }catch(Exception e){status.Text=e.Message;}
        }
        private void UpdateHidden(){
            int total=coBindings==null?0:coBindings.Hidden(false).Length;
            int recent=total==0?0:coBindings.Hidden(true).Length;
            hiddenLinks.Visible=total>0;
            if(total==0)return;
            hiddenLinks.Text=recent>0?"待处理绑定  "+recent+"  ›":"原有隐藏绑定  "+total+"  ›";
            hiddenLinks.ForeColor=recent>0?Color.FromArgb(148,66,12):ink;
            hiddenLinks.BackColor=recent>0?Color.FromArgb(255,237,211):Color.White;
            hints.SetToolTip(hiddenLinks,"关闭功能后隐藏 "+recent+" 个，工程原有 "+(total-recent)+" 个。点击核对或解除。");
        }
        private void ReviewHidden(){
            if(busy || coBindings==null || coBindings.Hidden(false).Length==0)return;
            using(var review=new HiddenBindingsWindow(coBindings)){
                if(review.ShowDialog(this)!=DialogResult.OK)return;
                try{
                    coBindings.RemoveInactive(review.SelectedNumbers);
                    RefreshObjectList();UpdateSummary();
                    status.Text="已解除 "+review.SelectedNumbers.Length+" 个隐藏对象的本地绑定，可撤销。设备未更改。";
                }catch(Exception e){status.Text=e.Message;}
            }
        }
        private static string ObjectFlags(int flags){
            return String.Join(" ",new[]{"C","R","W","T","U","I"}.Where((x,i)=>(flags&new[]{4,8,16,64,128,32}[i])!=0));
        }
        private void ChangeSending(bool remove){
            if(busy || SelectedCo==null || !(remove?unlinkAddress.Enabled:makeSending.Enabled))return;
            try{
                int n=SelectedCo.Number;
                string ga=gaChoice.Text;
                coBindings.SetSending(n,BindingTables.ParseGa(ga),remove);
                RefreshObjectList();UpdateSummary();
                status.Text="CO "+n+(remove?" 已解除 "+ga:" 已调整发送地址")+"    ·    "+sendingLabel.Text+"    ·    仅更新本地工程，未下载。";
            }catch(Exception ex){status.Text=ex.Message;}
        }
    }
}
