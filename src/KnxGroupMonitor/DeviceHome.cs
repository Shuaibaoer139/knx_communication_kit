using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KnxGroupMonitor
{
    internal sealed partial class ParameterEditor
    {
        readonly ProductHistory history;
        readonly TextBox searchTarget=new TextBox();
        readonly Button findDevices=new Button(), homeFile=new Button(),backToProject=new Button();
        readonly DataGridView deviceList=new DataGridView(),recentList=new DataGridView();
        readonly Label deviceHint=new Label(),recentHint=new Label();
        readonly Dictionary<string,FoundDevice> online=new Dictionary<string,FoundDevice>();
        readonly HashSet<string> heard=new HashSet<string>();
        Control homePage;
        bool showingHome,searching,searchOnReady;

        static void HomeGrid(DataGridView g,params string[] titles){
            g.AllowUserToAddRows=g.AllowUserToDeleteRows=g.AllowUserToResizeRows=g.MultiSelect=g.RowHeadersVisible=false;
            g.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
            g.BackgroundColor=Color.White;g.ReadOnly=true;g.BorderStyle=BorderStyle.None;
            g.EnableHeadersVisualStyles=false;g.SelectionMode=DataGridViewSelectionMode.FullRowSelect;
            g.GridColor=Color.FromArgb(223,232,236);g.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
            g.ColumnHeadersVisible=titles.Length>2;g.ColumnHeadersHeight=36;g.RowTemplate.Height=46;
            g.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(230,237,242);
            g.DefaultCellStyle.SelectionBackColor=Color.FromArgb(219,241,240);
            g.DefaultCellStyle.SelectionForeColor=Color.FromArgb(0,83,97);
            g.DefaultCellStyle.Padding=new Padding(7,0,4,0);
            foreach(var title in titles){
                var column=g.Columns.Add("col"+g.Columns.Count,title);
                g.Columns[column].SortMode=DataGridViewColumnSortMode.NotSortable;
            }
            g.Columns[g.ColumnCount-1].DefaultCellStyle.ForeColor=Color.FromArgb(0,103,111);
            g.Columns[g.ColumnCount-1].FillWeight=52;
            g.CellMouseEnter+=delegate(object sender,DataGridViewCellEventArgs e){g.Cursor=e.RowIndex<0?Cursors.Default:Cursors.Hand;};
        }

        void SetupHome(Control host){
            var page=LayoutGrid(new[]{0},new[]{66,55,38,0,54,190});
            page.Dock=DockStyle.Fill;page.BackColor=Color.White;page.Padding=new Padding(30,12,30,14);
            homePage=page;page.Visible=false;host.Controls.Add(page);
            var bar=LayoutGrid(new[]{0,118,132},new[]{0});
            var title=Caption("选择设备");title.Font=new Font(Font.FontFamily,17,FontStyle.Bold);
            Put(bar,title,0,0);
            Style(backToProject,"返回配置",false);Style(homeFile,"打开文件…",false);
            backToProject.Margin=homeFile.Margin=new Padding(5,14,0,13);
            Put(bar,backToProject,1,0);Put(bar,homeFile,2,0);Put(page,bar,0,0);
            var find=LayoutGrid(new[]{134,190,142,0},new[]{0});
            Put(find,Caption("线路或物理地址"),0,0);
            searchTarget.Text=history.LastAddress??"1.1";
            searchTarget.Margin=new Padding(0,13,10,0);
            searchTarget.Font=new Font(Font.FontFamily,11);
            Put(find,searchTarget,1,0);
            Style(findDevices,"查找设备",true);findDevices.Margin=new Padding(0,7,6,7);
            Put(find,findDevices,2,0);
            var tip=Caption("  例如 1.1 查整条线路，1.1.2 只查一台。");tip.ForeColor=Color.SlateGray;
            Put(find,tip,3,0);Put(page,find,0,1);
            deviceHint.TextAlign=ContentAlignment.MiddleLeft;deviceHint.AutoEllipsis=true;deviceHint.ForeColor=accent;
            Put(page,deviceHint,0,2);
            HomeGrid(deviceList,"物理地址","厂商","产品名称","型号 / 订货号","状态","操作");
            deviceList.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.None;
            deviceList.Columns[0].FillWeight=58;deviceList.Columns[1].FillWeight=70;
            deviceList.Columns[2].FillWeight=162;deviceList.Columns[3].FillWeight=98;
            deviceList.Columns[4].FillWeight=78;deviceList.Columns[5].FillWeight=82;
            deviceList.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
            Put(page,deviceList,0,3);
            recentHint.TextAlign=ContentAlignment.MiddleLeft;recentHint.Font=boldUi;Put(page,recentHint,0,4);
            HomeGrid(recentList,"名称","操作");recentList.Columns[0].FillWeight=360;
            Put(page,recentList,0,5);
            homeFile.Click+=delegate{PickProduct(null);};
            backToProject.Click+=delegate{DisplayHome(false);};
            findDevices.Click+=delegate{RequestSearch();};
            searchTarget.KeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;RequestSearch();}
            };
            deviceList.CellClick+=delegate(object s,DataGridViewCellEventArgs e){
                if(e.RowIndex>=0)OpenDeviceRow(e.RowIndex);
            };
            deviceList.KeyDown+=delegate(object s,KeyEventArgs e){
                if(e.KeyCode!=Keys.Enter || deviceList.CurrentCell==null)return;
                e.SuppressKeyPress=true;
                OpenDeviceRow(deviceList.CurrentCell.RowIndex);
            };
            recentList.CellClick+=delegate(object s,DataGridViewCellEventArgs e){
                if(e.RowIndex>=0 && !busy && !searching){
                    var path=(string)recentList.Rows[e.RowIndex].Tag;
                    if(!File.Exists(path)){deviceHint.Text="文件已移动，请重新打开。";return;}
                    if(ConfirmDiscard())LoadProduct(path);
                }
            };
        }
        void DisplayHome(bool value){
            if(homePage==null)return;
            if(value && advanced)ShowAdvanced(false);
            showingHome=value;
            if(value){
                backToProject.Visible=App!=null;
                recentList.Rows.Clear();
                foreach(var entry in history.Entries.Take(4)){
                    var row=recentList.Rows[recentList.Rows.Add(Path.GetFileName(entry.File),"打开 →")];
                    row.Tag=entry.File;row.Cells[0].ToolTipText=entry.File;
                }
                recentList.ClearSelection();
                recentHint.Text=recentList.Rows.Count==0?"首次使用，可直接打开 .knxprod、.knxproj 或 .knxwork 文件。":"最近打开";
                deviceHint.Text=HasSession?"选择设备，或输入线路号查找更多设备。":"查找时自动连接 USB。只读设备身份，不改动现场配置。";
                RenderDevices();
            }
            ApplyHome();
            SyncWorkspaceHeader();
        }
        void ApplyHome(){
            if(homePage==null)return;
            bool active=showingHome && !communication;
            functionBody.Visible=!active && !advanced;
            homePage.Visible=active;
            if(active)homePage.BringToFront();
            projectTools.Visible=!communication && !active;
            workspaceShell.RowStyles[1].Height=(communication || active)?10:56;
        }
        void HomeActions(){
            if(homePage==null)return;
            bool idle=!busy && !searching && !searchOnReady;
            findDevices.Enabled=interfaceOk && idle && (!HasSession || connected && !debugging.Closing);
            findDevices.Text=searching?"查找中…":searchOnReady?"连接中…":"查找设备";
            homeFile.Enabled=searchTarget.Enabled=backToProject.Enabled=recentList.Enabled=idle;
            deviceList.Enabled=idle;
            open.Enabled=!busy && !Commissioning && !pendingSnapshot;
            if(pendingSnapshot){
                more.Enabled=downloadMenu.Enabled=apps.Enabled=instance.Enabled=saveLocal.Enabled=xmlButton.Enabled=false;
            }
            if(searching || searchOnReady)communicationsTab.Enabled=false;
            if(showingHome && !communication && !busy)
                status.Text=HasSession?"当前连接可用于发现设备和查看报文。":"也可以直接打开本地文件，离线配置。";
        }
        async void PickProduct(FoundDevice device){
            if(busy || searching || searchOnReady)return;
            using(var f=new OpenFileDialog{Filter="KNX 产品和工程|*.knxprod;*.knxproj;*.knxwork;*.mtxml"}){
                f.Multiselect=device==null;
                f.Title=device==null?"打开工程，或多选 .knxprod 文件加入产品库":"选择与 "+device.Address+" 匹配的产品";
                if(f.ShowDialog(this)!=DialogResult.OK)return;
                if(f.FileNames.Length==1){if(ConfirmDiscard())LoadProduct(f.FileName,device);return;}
                if(f.FileNames.Any(path=>!path.EndsWith(".knxprod",StringComparison.OrdinalIgnoreCase))){
                    MessageBox.Show(this,"批量导入只支持 .knxprod，工程请单独打开。","打开文件");return;
                }
                if(f.FileNames.Length>512){MessageBox.Show(this,"一次最多选择 512 个产品文件。","打开文件");return;}
                if(!showingHome)DisplayHome(true);
                var failed=new List<string>();
                int completed=0;
                SetBusy(true,"正在读取产品目录…");
                try{
                    foreach(var path in f.FileNames){
                        deviceHint.Text="正在导入 "+(++completed)+" / "+f.FileNames.Length+"    "+Path.GetFileName(path);
                        try{
                            var file=await Task.Run(()=>PackageSummary.Read(path));
                            if(IsDisposed)return;
                            if(file.Applications.Count==0)throw new InvalidDataException("未找到应用定义");
                            history.Remember(file);
                        }catch(Exception ex){failed.Add(Path.GetFileName(path)+" · "+ex.GetBaseException().Message);}
                    }
                }finally{if(!IsDisposed)SetBusy(false,null);}
                DisplayHome(true);
                deviceHint.Text="已导入 "+(completed-failed.Count)+" 份产品库。"+(failed.Count==0?"":"另有 "+failed.Count+" 份未导入。");
                if(failed.Count!=0)MessageBox.Show(this,String.Join("\r\n",failed.Take(10)),"未导入的产品库");
            }
        }
        void OpenOptions(){
            if(busy)return;
            var menu=new ContextMenuStrip{Font=Font};
            menu.Items.Add("查找设备…",null,delegate{DisplayHome(true);});
            menu.Items.Add("打开本地文件…",null,delegate{PickProduct(null);});
            menu.Closed+=delegate{BeginInvoke(new Action(menu.Dispose));};
            menu.Show(open,0,open.Height);
        }
        void RenderDevices(){
            if(!showingHome || IsDisposed)return;
            deviceList.Rows.Clear();
            foreach(string ia in heard.Concat(online.Keys).Distinct().OrderBy(x=>x)){
                FoundDevice unit;
                if(!online.TryGetValue(ia,out unit)){
                    var seen=deviceList.Rows[deviceList.Rows.Add(ia,"—","收到总线报文","—","待识别","读取身份")];
                    seen.Tag=ia;continue;
                }
                string[] files=history.Candidates(unit);
                var card=history.Catalog.Resolve(unit,history.Details(unit));
                string action=unit.Conflict || unit.Program=="" || unit.Maker==""?"核对身份":
                    files.Length==0?"导入产品库":files.Length==1?"打开配置":"选择文件";
                var row=deviceList.Rows[deviceList.Rows.Add(ia,card.Vendor,card.Product,card.Model,card.Status,action)];
                row.Tag=ia;
                row.Cells[4].Style.ForeColor=card.Conflict?Color.Firebrick:card.Reason==null?accent:Color.DarkGoldenrod;
                string details=unit.Label+"    掩码 "+unit.Mask+"\r\n硬件类型  "+(unit.Hardware==""?"未读到":unit.Hardware)+
                    "\r\n订货原码  "+(unit.OrderHex==""?"未读到":unit.OrderHex);
                if(unit.Maker=="0337" && card.Rules!=null)details+="\r\n"+card.Rules;
                if(files.Length>0)details+="\r\n"+String.Join("\r\n",files);
                foreach(DataGridViewCell cell in row.Cells)cell.ToolTipText=details;
            }
            deviceList.ClearSelection();
        }
        void OpenDeviceRow(int index){
            if(busy || searching || index>=deviceList.Rows.Count)return;
            string ia=(string)deviceList.Rows[index].Tag;
            FoundDevice unit;
            if(!online.TryGetValue(ia,out unit)){searchTarget.Text=ia;RequestSearch();return;}
            if(unit.Conflict || unit.Maker=="" || unit.Program==""){
                deviceHint.Text="身份不完整或存在冲突，未自动选择产品库。请悬停查看设备原始信息。";return;
            }
            var paths=history.Candidates(unit);
            if(paths.Length==0){PickProduct(unit);return;}
            if(paths.Length==1){if(ConfirmDiscard())LoadProduct(paths[0],unit);return;}
            var menu=new ContextMenuStrip{Font=Font};
            foreach(string path in paths){
                string selected=path;
                menu.Items.Add(selected,null,delegate{if(ConfirmDiscard())LoadProduct(selected,unit);});
            }
            menu.Items.Add("其他文件…",null,delegate{PickProduct(unit);});
            menu.Closed+=delegate{BeginInvoke(new Action(menu.Dispose));};
            menu.Show(deviceList,deviceList.PointToClient(Cursor.Position));
        }
        bool pendingSnapshot;
        void ReadCurrentDevice(){
            if(busy || App==null)return;
            if(!Model.MergedLayout(App)){Transfer(false);return;}
            if(Model.Draft.Count!=0 || Model.StagedLinks!=null){
                status.Text="本地有参数或绑定修改，请先保存并重新打开产品库。";return;
            }
            if(!ChooseMergedTarget(CurrentMergedAddress,false))return;
            if(HasSession){
                if(debugging.Ready)ReadSnapshot(debugging);
                return;
            }
            pendingSnapshot=true;
            OpenMonitor(configuredUsb);
            if(!HasSession)pendingSnapshot=false;
            HomeActions();
        }
        async void ReadSnapshot(DebugSession link){
            pendingSnapshot=false;
            string ia=CurrentMergedAddress;
            var app=App;
            link.ReadProgress=null;
            SetBusy(true,"正在核对 "+ia+" 的应用、硬件和存储布局…");
            var timer=new Timer{Interval=200};
            timer.Tick+=delegate{if(!IsDisposed && link.ReadProgress!=null)status.Text=ia+"    "+link.ReadProgress;};
            timer.Start();
            string message="读取未完成。";
            try{
                string response=await Task.Run(()=>link.Exchange("SNAPSHOT "+ia,120000));
                if(IsDisposed)return;
                if(link!=debugging || !link.Ready || app!=App)throw new IOException("读取期间连接或目标发生变化。");
                app.Model.AcceptSnapshot(app,ia,response);
                RebuildTree(true);
                message=ia+"  设备参数和绑定已读取并核对，可直接修改后部分下载。";
            }catch(Exception error){message=error.GetBaseException().Message;}
            finally{timer.Dispose();if(!IsDisposed)SetBusy(false,message);}
        }

        void RequestSearch(){
            if(busy || searching || searchOnReady || !findDevices.Enabled)return;
            string input=searchTarget.Text.Trim();
            bool line=input.Split('.').Length==2;
            if(!SystemBDefinition.ValidTarget(line?input+".1":input,configuredTool)){
                deviceHint.Text="请输入线路号（例如 1.1）或目标物理地址（例如 1.1.2）。";return;
            }
            if(HasSession){if(debugging.Ready)Search(debugging,input,line);return;}
            searchOnReady=true;HomeActions();
            OpenMonitor(configuredUsb);
            if(!HasSession){searchOnReady=false;deviceHint.Text=status.Text;HomeActions();}
        }
        void ReadyForSearch(DebugSession session){
            if(pendingSnapshot){ReadSnapshot(session);return;}
            if(!searchOnReady)return;
            searchOnReady=false;
            string input=searchTarget.Text.Trim();
            Search(session,input,input.Split('.').Length==2);
        }
        void SearchDisconnected(){
            pendingSnapshot=false;searchOnReady=false;heard.Clear();online.Clear();
            if(showingHome){deviceHint.Text=lastDebugError??"已断开连接，可重新查找。";RenderDevices();}
            HomeActions();
        }
        async void Search(DebugSession session,string input,bool line){
            if(searching || !session.Ready)return;
            searching=true;HomeActions();
            var watch=System.Diagnostics.Stopwatch.StartNew();
            string action=line?"正在查找线路 "+input+" 上的设备":"正在读取 "+input;
            var timer=new Timer{Interval=1000};
            timer.Tick+=delegate{
                if(session==debugging && !IsDisposed)deviceHint.Text=action+"    "+watch.Elapsed.ToString(@"mm\:ss")+"    ·    Close 可停止";
            };
            timer.Start();
            Func<bool> valid=()=>!IsDisposed && session==debugging && session.Ready;
            try{
                string[] targets={input};
                deviceHint.Text=action+"…";
                if(line){
                    string reply=await Task.Run(()=>session.Exchange("FIND "+input,120000));
                    if(!valid())return;
                    if(!reply.StartsWith("RESULT|FOUND|"))throw new InvalidDataException("线路查找没有完成，请核对线路或直接输入设备地址。");
                    heard.RemoveWhere(a=>a.StartsWith(input+"."));
                    targets=reply.Substring("RESULT|FOUND|".Length).Split(',').Where(t=>t.StartsWith(input+".") &&
                        SystemBDefinition.ValidTarget(t,configuredTool)).Distinct().ToArray();
                    foreach(var previous in online.Keys.Where(a=>a.StartsWith(input+".")).ToArray())online.Remove(previous);
                    foreach(var a in targets)heard.Add(a);
                    RenderDevices();
                    await Task.Delay(600);
                }else{online.Remove(input);heard.Remove(input);RenderDevices();}
                int found=0;
                foreach(string address in targets){
                    if(!valid())return;
                    action="正在读取 "+address+" 的设备身份";
                    deviceHint.Text=action+"…";
                    string result=await Task.Run(()=>session.Exchange("IDENTIFY "+address));
                    if(!valid())return;
                    if(result=="RESULT|TIMEOUT|" || result=="RESULT|ERROR|KNXDisconnectException"){
                        await Task.Delay(600);
                        if(!valid())return;
                        result=await Task.Run(()=>session.Exchange("IDENTIFY "+address));
                    }
                    if(!valid())return;
                    var unit=FoundDevice.Parse(address,result);
                    if(unit==null)continue;
                    await Task.Run(()=>history.RefreshCatalog(unit));
                    if(!valid())return;
                    online[address]=unit;found++;
                    if(!line){history.LastAddress=address;history.Save();}
                    RenderDevices();
                }
                if(valid())deviceHint.Text=found==0?(targets.Length==0?"这条线路没有设备回应。请核对线路号和供电。":
                    "未能确认设备身份。请核对地址和连接后重试。"):
                    "已识别 "+found+" 台设备。"+(found<targets.Length?"另有 "+(targets.Length-found)+" 台未确认。":"")+
                    (online.Values.Any(d=>history.Candidates(d).Length>0)?"点击设备行打开配置。":"首次匹配请导入对应的产品库。");
            }catch(Exception error){
                if(valid())deviceHint.Text=error.GetBaseException().Message;
            }finally{
                timer.Dispose();searching=false;
                if(!IsDisposed)SyncWorkspaceHeader();
            }
        }
    }
}
