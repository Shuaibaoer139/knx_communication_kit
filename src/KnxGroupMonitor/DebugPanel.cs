using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace KnxGroupMonitor
{
    internal sealed partial class ParameterEditor
    {
        private readonly Button debugToggle=new Button(),freezeLog=new Button(),clearLog=new Button(),
            exportLog=new Button();
        private readonly Label debugState=new Label(),logCount=new Label();
        private readonly ComboBox debugScope=new ComboBox();
        private readonly DataGridView traffic=new DataGridView();
        private readonly Timer poll=new Timer{Interval=130};
        private readonly List<GroupSample> captured=new List<GroupSample>(),shownFrames=new List<GroupSample>();
        private readonly Dictionary<int,List<GroupObject>> routes=new Dictionary<int,List<GroupObject>>();
        private DebugSession debugging;
        private TableLayoutPanel debugHost;
        private readonly Label debugInfo=new Label(),emptyFrames=new Label();
        private bool frozen,connected;
        private int discarded;
        private string lastDebugError;
        private bool HasSession{get{return debugging!=null;}}
        private void SetupMonitor(){
            var area=LayoutGrid(new[]{0},new[]{44,55,0,34});area.BackColor=Color.White;
            debugHost=area;communicationView=area;
            var bar=LayoutGrid(new[]{0,142,95,73,86},new[]{44});
            bar.BackColor=Color.FromArgb(227,237,244);
            Heading(debugState,"报文监视   ·   离线");Put(bar,debugState,0,0);
            debugScope.DropDownStyle=ComboBoxStyle.DropDownList;debugScope.Margin=new Padding(1,7,4,3);
            debugScope.Items.AddRange(new object[]{"跟随当前 CO","当前文件夹","全部组地址","全部报文","设备管理"});
            debugScope.SelectedIndex=0;
            Put(bar,debugScope,1,0);
            Style(freezeLog,"暂停显示",false);Style(clearLog,"清空",false);Style(exportLog,"导出…",false);
            Put(bar,freezeLog,2,0);Put(bar,clearLog,3,0);Put(bar,exportLog,4,0);
            Put(area,bar,0,0);
            traffic.Dock=DockStyle.Fill;traffic.ReadOnly=traffic.VirtualMode=true;
            traffic.AllowUserToResizeColumns=true;
            traffic.ScrollBars=ScrollBars.Both;
            traffic.AllowUserToAddRows=traffic.AllowUserToDeleteRows=traffic.AllowUserToResizeRows=false;
            traffic.RowHeadersVisible=traffic.MultiSelect=false;traffic.SelectionMode=DataGridViewSelectionMode.FullRowSelect;
            traffic.BackgroundColor=Color.White;traffic.BorderStyle=BorderStyle.None;traffic.EnableHeadersVisualStyles=false;
            traffic.RowTemplate.Height=26;traffic.ColumnHeadersHeight=29;
            traffic.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(244,247,249);
            traffic.GridColor=Color.FromArgb(220,230,236);traffic.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
            traffic.DefaultCellStyle.SelectionBackColor=paleBlue;traffic.DefaultCellStyle.SelectionForeColor=ink;
            string[] names={"时间","收发","源地址","目标地址","CO","DPT","数值","原始报文"};
            int[] widths={109,91,84,86,68,77};
            for(int i=0;i<names.Length;i++){
                var col=new DataGridViewTextBoxColumn{HeaderText=names[i],SortMode=DataGridViewColumnSortMode.NotSortable,
                    Resizable=DataGridViewTriState.True,MinimumWidth=44};
                if(i<widths.Length)col.Width=widths[i];
                else{
                    // Two fill columns let WinForms move the shared divider and retain the user's ratio.
                    col.AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;
                    col.MinimumWidth=i==6?110:155;
                    col.FillWeight=i==6?37:63;
                    col.ToolTipText="拖动「数值」与「原始报文」之间的分隔线调整宽度";
                }
                traffic.Columns.Add(col);
            }
            traffic.CellToolTipTextNeeded+=delegate(object sender,DataGridViewCellToolTipTextNeededEventArgs e){
                if(e.RowIndex>=0 && e.RowIndex<shownFrames.Count && e.ColumnIndex==7)
                    e.ToolTipText=shownFrames[shownFrames.Count-e.RowIndex-1].Payload;
            };
            traffic.CellValueNeeded+=delegate(object sender,DataGridViewCellValueEventArgs e){
                if(e.RowIndex<0 || e.RowIndex>=shownFrames.Count)return;
                var row=shownFrames[shownFrames.Count-e.RowIndex-1];
                e.Value=new[]{row.Time.ToString("HH:mm:ss.fff"),row.Operation,row.Source,row.Destination,row.Objects,
                    row.Type,row.Value,row.Payload}[e.ColumnIndex];
            };
            traffic.CellFormatting+=delegate(object sender,DataGridViewCellFormattingEventArgs e){
                if(e.RowIndex<0 || e.RowIndex>=shownFrames.Count)return;
                var row=shownFrames[shownFrames.Count-e.RowIndex-1];
                if(row.Flow=="NAK")e.CellStyle.ForeColor=Color.Firebrick;
                else if(e.ColumnIndex==1 || e.ColumnIndex==6)e.CellStyle.ForeColor=row.Flow=="TX"?blue:accent;
            };
            debugInfo.Padding=new Padding(10,0,5,0);debugInfo.AutoEllipsis=true;debugInfo.TextAlign=ContentAlignment.MiddleLeft;
            Put(area,debugInfo,0,1);
            Put(area,traffic,0,2);
            emptyFrames.TextAlign=ContentAlignment.MiddleCenter;emptyFrames.ForeColor=Color.SlateGray;
            emptyFrames.Dock=DockStyle.Fill;emptyFrames.BackColor=Color.White;
            traffic.Controls.Add(emptyFrames);
            logCount.TextAlign=ContentAlignment.MiddleLeft;logCount.Padding=new Padding(7,0,0,0);
            logCount.ForeColor=Color.SlateGray;logCount.AutoEllipsis=true;Put(area,logCount,0,3);
            area.Visible=false;rightHost.Controls.Add(area);
            debugToggle.Click+=delegate{ToggleMonitor();};
            debugScope.SelectedIndexChanged+=delegate{FilterFrames();};
            freezeLog.Click+=delegate{
                frozen=!frozen;freezeLog.Text=frozen?"继续显示":"暂停显示";
                debugScope.Enabled=!frozen;FilterFrames();
            };
            clearLog.Click+=delegate{
                captured.Clear();shownFrames.Clear();discarded=0;traffic.RowCount=0;FilterFrames();
            };
            exportLog.Click+=delegate{
                using(var f=new SaveFileDialog{Filter="组报文记录|*.csv",DefaultExt="csv",FileName="KNX-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".csv"}){
                    if(f.ShowDialog(this)!=DialogResult.OK)return;
                    try{SaveFrames(f.FileName);status.Text="已导出全部 "+captured.Count+" 条报文。";}
                    catch(Exception ex){status.Text=ex.Message;}
                }
            };
            poll.Tick+=delegate{FlushFrames();};
            FormClosed+=delegate{poll.Stop();if(debugging!=null)debugging.Stop();};
            Disposed+=delegate{poll.Dispose();if(debugging!=null)debugging.Dispose();};
            FilterFrames();
        }
        private void RefreshRoutes(){
            routes.Clear();
            if(coBindings!=null)foreach(var co in coBindings.Model.Objects){
                List<int> list;
                if(!coBindings.Current.TryGetValue(co.Number,out list))continue;
                foreach(int ga in list){
                    List<GroupObject> owners;
                    if(!routes.TryGetValue(ga,out owners))routes.Add(ga,owners=new List<GroupObject>());
                    owners.Add(co);
                }
            }
            FilterFrames();
        }
        private void ToggleMonitor(){
            if(busy)return;
            if(HasSession){
                debugging.Stop();debugToggle.Enabled=false;debugState.Text="正在停止调试…";return;
            }
            OpenMonitor(configuredUsb);
        }
        private readonly ContextMenuStrip usbMenu=new ContextMenuStrip();
        private void ChooseMonitor(){
            if(usbMenu.Items.Count==0){
                usbMenu.Items.Add("GVS   28c2:0010",null,delegate{OpenMonitor("28c2:0010");});
                usbMenu.Items.Add("LHT   7660:0002",null,delegate{OpenMonitor("7660:0002");});
                Disposed+=delegate{usbMenu.Dispose();};
            }
            usbMenu.Show(debugToggle,0,debugToggle.Height);
        }
        private void OpenMonitor(string selector){
            if(busy || HasSession)return;
            if(!interfaceOk){status.Text="请核对 KNX USB 设置和工具地址 1.0.65。";return;}
            if(debugScope.SelectedIndex<2 && (Model==null || SelectedCo==null || gaChoice.Items.Count==0))debugScope.SelectedIndex=2;
            lastDebugError=null;connected=false;frozen=false;debugScope.Enabled=true;freezeLog.Text="暂停显示";
            try{
                debugging=new DebugSession(java,cp,selector);
                debugToggle.Text="取消连接";poll.Start();SyncMonitor();
                status.Text="正在识别 KNX USB，未发送组报文。";
            }catch(Exception e){lastDebugError=e.Message;status.Text=e.Message;SyncWorkspaceHeader();FilterFrames();}
        }
        private void SyncMonitor(){
            open.Enabled=apps.Enabled=toggleView.Enabled=!HasSession && !busy;
            debugToggle.Enabled=!busy && (!HasSession || !debugging.Closing);

            debugToggle.BackColor=HasSession?Color.FromArgb(163,63,34):accent;
            UpdateActions();RefreshIo();FilterFrames();
            if(SelectedCo!=null && (SelectedCo.Flags&24)==0)
                coNote.Text=connected?"仅监听该对象上报，未启用读写。":HasSession?"正在连接组监视器…":"仅上报，点击 Open 开始监听。";
            else if(SelectedCo!=null)coNote.Text=connected?"连接已打开，读写使用下拉框所选地址。":"点击 Open 连接后即可读写。";
        }
        private void CaptureFrame(GroupSample sample){
            if(sample.Individual==null){
                List<GroupObject> group;
                if(routes.TryGetValue(sample.Address,out group)){
                    string dpt=group.Select(x=>x.Dpt).Distinct().Count()==1?group[0].Dpt:"";
                    sample.Describe(dpt,String.Join(",",group.Select(x=>x.Number)));
                }else sample.Describe(null,null);
            }
            captured.Add(sample);
            if(captured.Count>5000){captured.RemoveAt(0);discarded++;}
        }
        private void FlushFrames(){
            var s=debugging;if(s==null)return;
            s.CheckStartup();
            if(!connected && s.Ready){
                connected=true;SyncMonitor();
                status.Text=monitorResult==null?s.Model+" "+s.AdapterId+" 已连接。可在左侧读写，切换到通信页查看报文。":
                    monitorResult+"    "+s.Model+" 监听已恢复。";
                monitorResult=null;
                if(showingHome && !communication)status.Text=s.Model+" 已连接，查找设备或切换到通信页查看报文。";
                ReadyForSearch(s);
            }
            GroupSample sample;int received=0;
            bool newSource=false;
            while(received<4000 && s.Next(out sample)){
                if(sample.Flow=="RX" && SystemBDefinition.ValidTarget(sample.Source,configuredTool) && heard.Add(sample.Source))newSource=true;
                CaptureFrame(sample);received++;
            }
            if(newSource && showingHome)RenderDevices();
            if(received>0)FilterFrames();
            if(s.Ended){
                poll.Stop();discarded+=s.Dropped;lastDebugError=s.Issue;debugging=null;connected=false;
                frozen=false;debugScope.Enabled=true;freezeLog.Text="暂停显示";SyncMonitor();
                status.Text=(monitorResult==null?"":monitorResult+"    ")+(lastDebugError??"已关闭连接，保留当前报文。");
                monitorResult=null;
                SearchDisconnected();
                ResumeAfterRelease();
                if(s.Both && !s.Closing && !busy && !IsDisposed)ChooseMonitor();
            }
        }
        private void FilterFrames(){
            if(debugHost==null)return;
            HashSet<int> selected=new HashSet<int>();
            string target=debugScope.SelectedIndex==3?"全部报文":debugScope.SelectedIndex==4?"设备管理":"全部组地址";
            if(debugScope.SelectedIndex<2 && coBindings!=null){
                IEnumerable<int> numbers=new int[0];
                if(debugScope.SelectedIndex==0 && SelectedCo!=null){
                    target="CO "+SelectedCo.Number;
                    numbers=new[]{SelectedCo.Number};
                }else if(debugScope.SelectedIndex==1 && FolderNode()!=null){
                    target=(string)FolderNode().Tag;
                    numbers=FolderNode().Nodes.Cast<TreeNode>().Select(n=>((GroupObject)n.Tag).Number);
                }
                foreach(int n in numbers){
                    List<int> addresses;
                    if(coBindings.Current.TryGetValue(n,out addresses))selected.UnionWith(addresses);
                }
            }
            if(!frozen){
                shownFrames.Clear();
                shownFrames.AddRange(captured.Where(r=>target=="全部报文" || (r.Individual!=null?
                    target=="设备管理":target=="全部组地址" || selected.Contains(r.Address))));
                traffic.RowCount=shownFrames.Count;traffic.Invalidate();
            }
            string mode=Commissioning?(frozen?"暂停显示":"下载监听中"):lastDebugError!=null?"连接失败":!HasSession?"离线":!connected?"连接中":frozen?"显示暂停":"监听中";
            debugState.Text="报文监视  ·  "+mode+"    "+shownFrames.Count+" / "+captured.Count;
            debugState.ForeColor=lastDebugError!=null?Color.Firebrick:connected?accent:ink;
            hints.SetToolTip(debugState,lastDebugError??"当前筛选 / 已保留报文。最多保留最近 5,000 条。");
            string desc=target;
            if(debugScope.SelectedIndex<2 && target!="全部组地址")desc+="    "+(selected.Count==0?"未绑定，切换「全部组地址」查看总线":String.Join(", ",selected.OrderBy(x=>x).Select(BindingTables.Ga)));
            int lost=discarded+(debugging==null?0:debugging.Dropped);
            var co=SelectedCo;
            debugInfo.Text=Commissioning?"正在下载至 1.1.1，接收报文中。下载期间暂停手动读写。":co==null?"从左侧选择通信对象，或直接监听全部组地址。":
                "CO "+co.Number+"    "+co.Label+"\r\nDPT "+co.Dpt+"   ·   "+DefaultBindings.Bits(co)+" 位   ·   "+ObjectFlags(co.Flags)+"    ·    "+sendingLabel.Text;
            hints.SetToolTip(debugInfo,debugInfo.Text);
            emptyFrames.Visible=shownFrames.Count==0;
            emptyFrames.Text=Commissioning?"等待下载报文…":lastDebugError??(!HasSession?"尚未连接\r\n\r\n点击右上角 Open 开始监听组报文。":
                !connected?"正在连接…":selected.Count==0 && debugScope.SelectedIndex<2 && target!="全部组地址"?"当前对象没有绑定地址，可切换到全部组地址。":"正在等待匹配的组报文…");
            logCount.Text= (frozen?"已暂停显示，仍在接收    ":"")+desc+
                (lost>0?"    ·    已移出 "+lost+" 条":"");
            hints.SetToolTip(logCount,logCount.Text);
            exportLog.Enabled=clearLog.Enabled=captured.Count>0;
            freezeLog.Enabled=Commissioning || (HasSession && connected);
        }
        private void SaveFrames(string file){
            using(var w=new StreamWriter(file,false,new UTF8Encoding(true))){
                w.WriteLine("时间,方向,服务,源地址,目标地址,CO,DPT,数值,原始报文");
                foreach(var row in captured){
                    var fields=new[]{row.Time.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"),row.Flow,row.Service,row.Source,row.Destination,
                        row.Objects,row.Type,row.Value,row.Payload};
                    w.WriteLine(String.Join(",",fields.Select(v=>"\""+(v??"").Replace("\"","\"\"")+"\"")));
                }
            }
        }
    }
}
