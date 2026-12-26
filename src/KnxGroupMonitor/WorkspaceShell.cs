using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace KnxGroupMonitor
{
    internal sealed partial class ParameterEditor
    {
        readonly Button projectTab=new Button(),communicationsTab=new Button(),downloadMenu=new Button(),
            saveLocal=new Button(),more=new Button();
        readonly Label connectionState=new Label(),projectFile=new Label();
        readonly ComboBox instance=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
        readonly ToolStripMenuItem fromEts=new ToolStripMenuItem("载入本地 ETS 实例…"),
            objectsButton=new ToolStripMenuItem("对象与组地址表…"),review=new ToolStripMenuItem("工程核对…");
        readonly ContextMenuStrip toolsMenu=new ContextMenuStrip();
        Panel rightHost;
        TableLayoutPanel workspaceShell,projectTools;
        Control configurationView,communicationView;
        bool communication,verifyDownload;
        static readonly Color NavInk=Color.FromArgb(24,49,66);
        void SetupWorkspaceHeader(TableLayoutPanel shell){
            workspaceShell=shell;
            commissionTimer.Tick+=delegate{ShowCommissionProgress();};
            Disposed+=delegate{commissionTimer.Dispose();};
            var nav=LayoutGrid(new[]{123,173,103,0,175,105},new[]{58});
            nav.BackColor=Color.White;nav.Padding=new Padding(13,0,14,0);
            var logo=Caption("  KNX");logo.Font=new Font("Segoe UI",18,FontStyle.Bold|FontStyle.Italic);logo.ForeColor=accent;
            Put(nav,logo,0,0);
            StyleTab(projectTab,"工程配置与下载",false);StyleTab(communicationsTab,"通信",true);
            Put(nav,projectTab,1,0);Put(nav,communicationsTab,2,0);
            projectFile.AutoEllipsis=true;projectFile.ForeColor=Color.SlateGray;projectFile.TextAlign=ContentAlignment.MiddleRight;
            projectFile.Padding=new Padding(14,0,0,0);Put(nav,projectFile,3,0);
            connectionState.TextAlign=ContentAlignment.MiddleRight;connectionState.Padding=new Padding(0,0,8,0);
            Put(nav,connectionState,4,0);
            Style(debugToggle,"Open",true);debugToggle.Margin=new Padding(4,11,3,11);
            hints.SetToolTip(debugToggle,"打开或关闭 KNX USB。切换页面保持连接。");
            Put(nav,debugToggle,5,0);Put(shell,nav,0,0);

            var commands=projectTools=LayoutGrid(new[]{102,88,0,222,120,119,55},new[]{56});
            commands.Padding=new Padding(12,0,12,0);
            Style(open,"打开  ▾",false);Style(saveLocal,"保存",false);
            saveLocal.Click+=delegate{SaveWorkspace();};
            apps.DropDownStyle=ComboBoxStyle.DropDownList;
            apps.Margin=new Padding(9,15,8,4);instance.Margin=new Padding(3,15,10,4);
            apps.DropDownWidth=525;instance.DropDownWidth=405;
            instance.FormattingEnabled=true;
            instance.Format+=delegate(object sender,ListControlConvertEventArgs e){
                var device=e.ListItem as ProjectDevice;
                if(device!=null)e.Value=(String.IsNullOrEmpty(device.Store)?"":device.Store+"   ·   ")+
                    (String.IsNullOrEmpty(device.Address)?(Model!=null && Model.IsDimmer?"未分配 · 目标 "+address:"地址未分配"):device.Address)+(device.Id=="local"?"   ·   本地工程":"");
            };
            hints.SetToolTip(apps,"当前产品及应用版本");hints.SetToolTip(instance,"工程设备实例");
            Style(xmlButton,"地址 XML",false);xmlButton.Click+=delegate{ChooseDefaults();};
            hints.SetToolTip(xmlButton,"一键生成、导入或导出预置组地址");
            Style(downloadMenu,"下载   ▾",true);downloadMenu.Click+=delegate{if(Commissioning)CancelCommission();else ShowPrimaryDownloads();};
            Style(more,"···",false);more.Font=new Font("Segoe UI",14,FontStyle.Bold);
            hints.SetToolTip(more,"更多工程工具");
            more.Click+=delegate{ShowTools();};
            foreach(Button b in new[]{open,saveLocal,xmlButton,downloadMenu,more})b.Margin=new Padding(3,10,3,9);
            Put(commands,open,0,0);Put(commands,saveLocal,1,0);Put(commands,apps,2,0);Put(commands,instance,3,0);
            Put(commands,xmlButton,4,0);Put(commands,downloadMenu,5,0);Put(commands,more,6,0);Put(shell,commands,0,1);
            readFull.Click+=delegate{Transfer(false);};
            toolsMenu.Font=Font;
            toolsMenu.Items.Add("完整读取设备",null,delegate{ReadCurrentDevice();});
            toolsMenu.Items.Add("快速读取设备",null,delegate{Execute(0);});
            toolsMenu.Items.Add(new ToolStripSeparator());
            toolsMenu.Items.Add(fromEts);toolsMenu.Items.Add(objectsButton);toolsMenu.Items.Add(review);
            toolsMenu.Items.Add("高级表格",null,delegate{ShowAdvanced(!advanced);});
            toolsMenu.Items.Add("更多工程操作…",null,delegate{BeginInvoke(new Action(()=>ShowWorkspaceActions(more)));});
            toolsMenu.Items.Add("多产品下载…",null,delegate{
                if(!busy && !HasSession)using(var d=new DemoWindow(java,cp,address,configuredTool,configuredUsb))d.ShowDialog(this);
            });
            toolsMenu.Items.Add("识别存储布局…",null,delegate{InspectLayout();});
            Disposed+=delegate{toolsMenu.Dispose();toggleView.Dispose();source.Dispose();read.Dispose();readFull.Dispose();sendingLabel.Dispose();};
            source.TextChanged+=delegate{projectFile.Text=source.Text;hints.SetToolTip(projectFile,source.Text);};
            source.Text="";PaintTabs();
        }
        void StyleTab(Button b,string text,bool comm){
            b.Text=text;b.Font=new Font(Font.FontFamily,11,FontStyle.Bold);b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderSize=0;
            b.FlatAppearance.MouseOverBackColor=Color.FromArgb(237,247,247);b.Cursor=Cursors.Hand;b.Margin=Padding.Empty;
            b.Click+=delegate{SwitchWorkspace(comm);};
            b.Paint+=delegate(object sender,PaintEventArgs e){
                if(communication==comm && !advanced)
                    using(var line=new SolidBrush(accent))e.Graphics.FillRectangle(line,12,b.ClientSize.Height-3,b.ClientSize.Width-24,3);
            };
        }
        void PaintTabs(){
            projectTab.ForeColor=!communication?accent:NavInk;communicationsTab.ForeColor=communication?accent:NavInk;
            projectTab.BackColor=communicationsTab.BackColor=Color.White;
            projectTab.Invalidate();communicationsTab.Invalidate();
        }
        private void SwitchWorkspace(bool comm){
            if((busy && !Commissioning) || rightHost==null)return;
            if(advanced)ShowAdvanced(false);
            communication=comm;
            workspaceShell.SuspendLayout();
            rightHost.SuspendLayout();
            try{
                projectTools.Visible=!comm;
                workspaceShell.RowStyles[1].Height=comm?10:56;
                var target=comm?communicationView:configurationView;
                target.Visible=true;target.BringToFront();
                (comm?configurationView:communicationView).Visible=false;
            }finally{rightHost.ResumeLayout(true);workspaceShell.ResumeLayout(true);}
            PaintTabs();
            ApplyHome();
            if(Commissioning){FilterFrames();ShowCommissionProgress();return;}
            if(comm){FilterFrames();status.Text=connected?"正在监听。切换到工程页后仍会接收报文。":"点击右上角 Open 连接总线。";}
            else status.Text=connected?"通信保持打开，左侧可直接读写。":"本地工程    ·    需要收发报文时点击 Open。";
        }
        private void SyncWorkspaceHeader(){
            bool idle=!busy && !HasSession;
            instance.Enabled=App!=null && idle;
            saveLocal.Enabled=App!=null && !busy;xmlButton.Enabled=App!=null && !busy && coBindings!=null;
            projectTab.Enabled=communicationsTab.Enabled=!busy || Commissioning;
            more.Enabled=!busy;
            downloadMenu.Text=Commissioning?(writing?"下载中":"取消下载"):"下载   ▾";
            bool supported=ProjectDownload || (App!=null && App.Demo!=null && interfaceOk && address=="1.1.1");
            downloadMenu.Enabled=Commissioning?!writing:(!busy && supported && (!HasSession || connected && !debugging.Closing));
            if(!busy && App!=null && !supported)downloadMenu.Text="下载未适配";
            downloadMenu.BackColor=downloadMenu.Enabled?accent:Color.FromArgb(218,226,231);
            hints.SetToolTip(downloadMenu,Commissioning?(writing?"正在写入或校验，请保持供电":"可在开始写入前取消"):
                !supported?"当前应用版本、接口或目标布局未通过核对，不会写入设备。":
                App!=null && Model.MergedLayout(App)?"下载到 "+CurrentMergedAddress+"，在菜单中可改目标，不分配地址。":
                App!=null && App.Demo!=null?"打开此产品已验证的下载方案，不写入当前草稿。":"选择全部下载或部分下载");
            debugToggle.Enabled=!busy && !advanced && interfaceOk && (!HasSession || !debugging.Closing);
            debugToggle.Text=!HasSession?"Open":debugging.Closing?"关闭中":connected?"Close":"取消";
            connectionState.Text=Commissioning?"●  正在下载":HasSession?(debugging.Closing?"●  关闭中":connected?"●  "+debugging.Model+" 已连接":"●  连接中"):lastDebugError==null?"●  未连接":"●  "+KitUsbChoice.Summary(lastDebugError);
            hints.SetToolTip(connectionState,connected && HasSession?debugging.Model+" "+debugging.AdapterId:
                lastDebugError??"点击 Open 识别 GVS 或 LHT 接口。");
            HomeActions();
            if(showingHome && !communication)projectFile.Text="";
            else if(!Commissioning && App!=null){
                string origin=Model.Downloaded!=null?(Model.Downloaded.Source=="设备读取"?"设备读值":"上次下载"):
                    Full?"设备读值":Model.Project==null?"产品默认值":"工程设定值";
                if(Model.Draft.Count!=0 || Model.LinksUnsaved)origin+=" · 已修改";
                projectFile.Text=source.Text+"  ·  "+origin;
            }
            connectionState.ForeColor=connected?accent:lastDebugError==null?Color.SlateGray:Color.Firebrick;
        }
        private void ShowTools(){
            if(busy)return;
            bool offline=!HasSession && App!=null;
            toolsMenu.Items[1].Enabled=offline && Eligible;
            toolsMenu.Items[0].Enabled=offline && Eligible || (App!=null && Model.MergedLayout(App) && interfaceOk &&
                (!HasSession || debugging.Ready));
            fromEts.Enabled=objectsButton.Enabled=review.Enabled=offline;
            toolsMenu.Items[6].Enabled=offline;toolsMenu.Items[6].Text=advanced?"返回功能视图":"高级表格";
            toolsMenu.Items[7].Enabled=offline;toolsMenu.Items[8].Enabled=!HasSession;
            toolsMenu.Items[9].Enabled=App!=null;
            toolsMenu.Show(more,new Point(more.Width,more.Height),ToolStripDropDownDirection.BelowLeft);
        }
        void ShowPrimaryDownloads(){
            if(!downloadMenu.Enabled)return;
            if(App!=null && App.Demo!=null){
                if(Model.Draft.Count!=0 || Model.StagedLinks!=null){
                    if(MessageBox.Show(this,"本产品当前支持已验证的下载方案。参数草稿与自定义绑定不会写入设备。继续查看方案？",
                        "下载方案",MessageBoxButtons.YesNo,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                }
                if(HasSession){
                    queuedDemo=App.Demo;
                    commissionUsb=debugging.PinnedSelector;
                    reopenMonitor=connected;
                    debugging.Stop();SetBusy(true,"正在释放通信接口…");
                }else ShowDemoPlans(App.Demo,configuredUsb);
                return;
            }
            var menu=new ContextMenuStrip{Font=Font};
            ToolStripTextBox target=null;
            if(Model.MergedLayout(App)){
                menu.Items.Add(new ToolStripLabel("目标物理地址（不改址）"));
                target=new ToolStripTextBox{Text=CurrentMergedAddress,AutoSize=false,Width=155};
                menu.Items.Add(target);
                menu.Items.Add(new ToolStripSeparator());
            }
            Action<bool> start=partial=>{
                if(target!=null && !ChooseMergedTarget(target.Text,partial))return;
                StartCommission(partial);
            };
            menu.Items.Add("全部下载",null,delegate{start(false);});
            menu.Items.Add("部分下载",null,delegate{start(true);});
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("识别存储布局…",null,delegate{
                if(target!=null && !ChooseMergedTarget(target.Text,false))return;
                InspectLayout();
            });
            var verify=new ToolStripMenuItem("下载后回读校验"){Checked=verifyDownload,CheckOnClick=true};
            verify.ToolTipText="重启后逐字节比对参数和三张表。未勾选时只检查加载状态、运行状态及 CRC。";
            verify.Click+=delegate{verifyDownload=verify.Checked;status.Text=verifyDownload?"已开启下载后回读校验，本窗口内持续生效。":"已关闭下载后回读校验。";};
            menu.Items.Add(verify);
            menu.Closed+=delegate{BeginInvoke(new Action(menu.Dispose));};
            menu.Show(downloadMenu,new Point(downloadMenu.Width,downloadMenu.Height),ToolStripDropDownDirection.BelowLeft);
        }
    }
}
