using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace KnxGroupMonitor
{
    internal sealed partial class ParameterEditor : Form
    {
        private readonly Color ink = Color.FromArgb(28, 50, 70), accent = Color.FromArgb(0, 99, 105);
        private readonly Button open = new Button(), read = new Button(), run = new Button(), logs = new Button();
        private readonly ComboBox apps = new ComboBox(), choice = new ComboBox();
        private readonly TextBox query = new TextBox(), eventsBox = new TextBox();
        private readonly CheckBox liveOnly = new CheckBox();
        private readonly Label counter = new Label(), status = new Label(), current = new Label(), diff = new Label(), source = new Label();
        private readonly DataGridView grid = new DataGridView();
        private readonly string java, cp, defaultAddress, configuredTool, configuredUsb;
        private string address;
        private readonly bool interfaceOk;
        private bool loadingInstance;
        private string lastLog;
        private byte[] sample;
        private bool busy;
        internal bool ReadOnOpen;
        internal string StoreOnOpen;
        private ApplicationSummary App { get { return apps.SelectedItem as ApplicationSummary; } }
        private int Period { get { return sample == null ? 0 : sample[1]; } }
        private int Goal { get { return choice.SelectedIndex == 0 ? 15 : choice.SelectedIndex == 1 ? 30 : 0; } }
        private bool Eligible { get { return interfaceOk && address == "1.1.1" && App != null && App.Catalog.CanEdit(App)
            && (App.Model.Project==null || App.Model.Project.Address==null || App.Model.Project.Address==address); } }

        private TableLayoutPanel LayoutGrid(int[] widths, int[] heights)
        {
            TableLayoutPanel panel = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty,
                ColumnCount = widths.Length, RowCount = heights.Length };
            foreach (int w in widths) panel.ColumnStyles.Add(w == 0 ?
                new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.Absolute, w));
            foreach (int h in heights) panel.RowStyles.Add(h == 0 ?
                new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, h));
            return panel;
        }

        private static void Put(TableLayoutPanel parent, Control control, int x, int y)
        {
            control.Dock = DockStyle.Fill;
            parent.Controls.Add(control, x, y);
        }

        private Label Caption(string text)
        {
            return new Label { Text = text, TextAlign = ContentAlignment.MiddleLeft, ForeColor = ink };
        }

        private void Style(Button button, string text, bool primary)
        {
            button.Text = text;
            button.BackColor = primary ? accent : Color.White;
            button.ForeColor = primary ? Color.White : ink;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderColor = primary ? accent : Color.FromArgb(193, 207, 216);
            button.Cursor = Cursors.Hand;
        }

        public ParameterEditor(string java, string cp, string address, string tool, string usb, string initial)
            : this(java,cp,address,tool,usb,initial,new ProductHistory(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"KnxCommunicationKit","recent.txt"))){}
        internal ParameterEditor(string java,string cp,string address,string tool,string usb,string initial,ProductHistory storage)
        {
            history=storage;
            this.java = java; this.cp = cp; this.address = defaultAddress = address;
            configuredTool=tool;configuredUsb=usb;
            interfaceOk = tool == "1.0.65" && !String.IsNullOrWhiteSpace(usb);
            Text = "KNX  ·  设备配置";
            Font = new Font("Microsoft YaHei UI", 9.5F);
            ForeColor = ink;
            BackColor = Color.FromArgb(241,244,246);
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1340, 810);
            MinimumSize = new Size(1060, 680);
            var shell = LayoutGrid(new int[]{0}, new int[]{58,56,0,32});
            Controls.Add(shell);
            SetupWorkspaceHeader(shell);
            toggleView.Click+=delegate{ShowAdvanced(!advanced);};
            fromEts.Click+=delegate {
                if(busy || App==null)return;
                if(Model.Draft.Count>0){status.Text="请先保存并关闭当前草稿，再切换实例。";return;}
                using(var picker=new FolderBrowserDialog{Description="选择 ETS6 ProjectStore 下的 P-xxxx 工程目录",
                    SelectedPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"KNX","ETS6","ProjectStore")})
                {
                    if(picker.ShowDialog(this)!=DialogResult.OK)return;
                    try {
                        var local=EtsInstance.Read(picker.SelectedPath,App,address);
                        instance.SelectedIndex=instance.Items.Add(local);
                        status.Text="已只读载入 "+local.Store+"，完整读取后可在「工程核对」中比较。";
                    }catch(Exception ex){status.Text=ex.Message;}
                }
            };
            review.Click+=delegate {
                if(busy || App==null)return;
                try {
                    using(var check=new ProjectReview(App,Full?sample:null,Full?tables:null))
                    {
                        check.ShowDialog(this);
                        if(check.OpenReload && Eligible) ShowDownload();
                        if(check.Imported) { RebuildTree(true); pages.SelectedNode=nodes["changed"]; }
                    }
                } catch(Exception ex) {status.Text="工程核对失败    "+ex.Message;}
            };
            instance.SelectedIndexChanged+=delegate {
                if(loadingInstance || Model==null) return;
                if(Model.Draft.Count>0 || Model.StagedLinks!=null)
                {
                    loadingInstance=true;
                    instance.SelectedIndex=Model.Project==null?0:Model.Devices.IndexOf(Model.Project)+1;
                    loadingInstance=false;
                    status.Text="当前有参数草稿。请先保存并重新打开工程，再切换实例。";
                    return;
                }
                if(Model.Project!=instance.SelectedItem)Model.PreviouslyVisible.Clear();
                Model.Project=instance.SelectedItem as ProjectDevice;
                ResetSample(); RebuildTree(true); UpdateActions();
            };
            objectsButton.Click+=delegate {
                if(busy || Model==null) return;
                try {
                    using(var viewer=new BindingEditor(Model,Full?tables:null))
                    {
                        if(Eligible && Full && Model.VerifiedSource)
                            viewer.Configure(java,cp,profile);
                        viewer.ShowDialog(this);
                        RefreshFunctions(false);
                        if(viewer.Touched)
                        {
                            if(viewer.VerifiedTables!=null)
                            {
                                profile=viewer.VerifiedProfile;
                                tables=viewer.VerifiedTables;
                                previous=null;
                                status.Text="绑定已回读，完整配置表已更新。";
                            }
                            else
                            {
                                sample=null;profile=null;previous=null;tables=null;
                                choice.SelectedIndex=-1;
                                status.Text="绑定更新结果未确认，请完整读取后再操作。";
                            }
                            RebuildTree(false);UpdateActions();
                        }
                    }
                } catch(Exception ex) { status.Text="对象列表加载失败    "+ex.Message; }
            };
            var body = LayoutGrid(new int[]{215,0,340}, new int[]{0});
            advancedBody=body;
            var host=new Panel{Margin=new Padding(12,0,12,0)};
            Put(shell,host,0,2);
            host.Controls.Add(body);
            SetupFunctions(host);
            SetupHome(host);
            var left = LayoutGrid(new int[]{0}, new int[]{43,0,35});
            left.Margin = new Padding(0,0,11,0);
            Put(body, left, 1, 0);
            var filter = LayoutGrid(new int[]{54,0,135},new int[]{40});
            query.Margin = new Padding(0,7,10,5);
            liveOnly.Text = "仅显示已读取";
            Put(filter,Caption("搜索"),0,0); Put(filter,query,1,0); Put(filter,liveOnly,2,0);
            Put(left,filter,0,0);
            SetupGrid();
            Put(left,grid,0,1);
            counter.TextAlign = ContentAlignment.MiddleLeft;
            Put(left,counter,0,2);
            var side = LayoutGrid(new int[]{0},new int[]{36,30,31,36,50,45,31,0,38});
            side.Padding = new Padding(13,8,13,10);
            side.BackColor = Color.White;
            SetupDynamic(body,side);
            var heading = Caption("仅下载 P-2 · 运行状态周期");
            heading.Font = new Font(Font.FontFamily, 12, FontStyle.Bold);
            Put(side,heading,0,0);
            current.TextAlign = diff.TextAlign = ContentAlignment.MiddleLeft;
            current.ForeColor = accent;
            Put(side,current,0,1);
            Put(side,Caption("目标周期   ·   已验证的两个值"),0,2);
            choice.DropDownStyle = ComboBoxStyle.DropDownList;
            choice.Items.AddRange(new object[]{"15 秒","30 秒"});
            Put(side,choice,0,3);
            Put(side,diff,0,4);
            Style(run,"下载并验证",true); Put(side,run,0,5);
            Put(side,Caption("执行记录"),0,6);
            eventsBox.Multiline = eventsBox.ReadOnly = true;
            eventsBox.BackColor = BackColor;
            eventsBox.BorderStyle = BorderStyle.None;
            eventsBox.ScrollBars = ScrollBars.Vertical;
            eventsBox.Text = "先读取设备。此页仅下载 P-2，不会写入其他草稿项。";
            Put(side,eventsBox,0,7);
            Style(logs,"打开本次日志目录",false); logs.Enabled = false;
            Put(side,logs,0,8);
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.AutoEllipsis = true;
            status.Padding=new Padding(13,0,6,0);
            Put(shell,status,0,3);
            open.Click += delegate {OpenOptions();};
            apps.SelectedIndexChanged += delegate {
                if(showingHome && App!=null)DisplayHome(false);
                loadingInstance=true;
                mergedAddress=null;
                instance.Items.Clear(); instance.Items.Add(Model!=null && Model.IsRegisteredMerged?"产品默认配置 · 目标 "+address:"产品默认配置");
                if(Model!=null) foreach(var item in Model.Devices) instance.Items.Add(item);
                instance.SelectedIndex=Model==null || Model.Project==null ? 0 : Model.Devices.IndexOf(Model.Project)+1;
                loadingInstance=false;
                ResetSample(); RebuildTree(true); UpdateActions();
            };
            query.TextChanged += delegate { RefreshRows(); };
            liveOnly.CheckedChanged += delegate { RefreshRows(); };
            choice.SelectedIndexChanged += delegate { UpdateActions(); };
            read.Click += delegate { Execute(0); };
            run.Click += delegate {
                if (busy || !Eligible || (Period != 15 && Period != 30) || Goal == 0) return;
                if (Goal != Period && MessageBox.Show(this, "目标 " + address + "   ·   PIR 0081-00\r\n\r\n运行状态周期  " +
                    Period + " 秒 → " + Goal + " 秒\r\n将保存原值、写入 1 字节并核对上报间隔。\r\n其他草稿项不会写入，不会同步 ETS 工程。确认下载？",
                    "确认参数变更", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                Execute(Goal);
            };
            logs.Click += delegate { if (lastLog != null) Process.Start("explorer.exe", "\"" + Path.GetDirectoryName(lastLog) + "\""); };
            FormClosing += delegate(object s, FormClosingEventArgs e) {
                if (busy && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; status.Text = "正在执行，请等待本次操作结束。"; }
                else if (!busy && e.CloseReason == CloseReason.UserClosing && !ConfirmDiscard()) e.Cancel = true;
            };
            UpdateActions();
            Shown += delegate {
                Rectangle area = Screen.FromControl(this).WorkingArea;
                if ((Width > area.Width || Height > area.Height) && ShowInTaskbar)
                    WindowState = FormWindowState.Maximized;
                if (!String.IsNullOrWhiteSpace(initial)) LoadProduct(initial);
                else DisplayHome(true);
            };
        }

        private void SetupGrid()
        {
            grid.ReadOnly = true;
            grid.AllowUserToAddRows = grid.AllowUserToDeleteRows = grid.AllowUserToResizeRows = false;
            grid.MultiSelect = grid.RowHeadersVisible = false;
            grid.BorderStyle = BorderStyle.None;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.GridColor = Color.FromArgb(224,233,236);
            grid.BackgroundColor = Color.White;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(227,236,240);
            grid.ColumnHeadersDefaultCellStyle.ForeColor = ink;
            grid.ColumnHeadersHeight = 36;
            grid.RowTemplate.Height = 31;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(203,237,232);
            grid.DefaultCellStyle.SelectionForeColor = ink;
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(249,251,252);
            string[] names = {"编号","参数名称","设定值","设备实值"};
            int[] widths = {84,0,137,90};
            for (int i=0;i<names.Length;i++)
            {
                var col = new DataGridViewTextBoxColumn { HeaderText=names[i], SortMode=DataGridViewColumnSortMode.NotSortable };
                if (widths[i] == 0) { col.MinimumWidth = 155; col.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill; }
                else col.Width = widths[i];
                grid.Columns.Add(col);
            }
        }

        internal bool ChannelsOnOpen;
        internal string MemoryOnOpen;
        internal int PresetOnOpen;
        private void LoadProduct(string path,FoundDevice device=null)
        {
            if (busy || searching) return;
            ApplicationSummary selected=null;
            SetBusy(true,"正在读取应用和参数定义…");
            var worker = new BackgroundWorker();
            worker.DoWork += delegate(object s, DoWorkEventArgs e) {
                var file=PackageSummary.Read(path);
                if(device!=null)selected=device.Match(file);
                var demo=DemoProduct.MatchProject(path);
                if(demo!=null)foreach(var app in file.Applications)if(app.Id==demo.AppId)app.Demo=demo;
                e.Result=file;
            };
            worker.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e) {
                worker.Dispose();
                if (IsDisposed) return;
                if (e.Error == null)
                {
                    var file = (PackageSummary)e.Result;
                    if(file.Applications.Count==0){
                        SetBusy(false,"未找到应用定义，原工程已保留。");
                        if(showingHome)deviceHint.Text=status.Text;
                        return;
                    }
                    address=device==null?defaultAddress:device.Address;
                    apps.Items.Clear(); ResetSample(); RebuildTree(true);
                    source.Text=Path.GetFileName(path);
                    if(device!=null)history.LastAddress=device.Address;
                    if(ShowInTaskbar || device!=null)history.Remember(file);
                    DisplayHome(false);
                    if(!String.IsNullOrEmpty(StoreOnOpen) && file.Applications.Count==1)
                    {
                        var product=file.Applications[0];
                        try{
                            var local=EtsInstance.Read(StoreOnOpen,product,address);
                            product.Model.Devices.Add(local);product.Model.Project=local;
                        }
                        catch(Exception ex){ source.Text="本地 ETS 载入失败 · "+ex.Message; ReadOnOpen=false; }
                    }
                    StoreOnOpen=null;
                    foreach (var app in file.Applications) apps.Items.Add(app);
                    if(selected!=null)apps.SelectedItem=selected;
                    else if (apps.Items.Count == 1) apps.SelectedIndex = 0;
                }
                SetBusy(false,null);
                RefreshRows();
                if (e.Error != null) {
                    status.Text="读取失败    "+e.Error.GetBaseException().Message;
                    if(showingHome){
                        if(device!=null) {
                            history.Entries.RemoveAll(h=>String.Equals(h.File,path,StringComparison.OrdinalIgnoreCase) && h.Matches(device));
                            RenderDevices();
                        }
                        deviceHint.Text=status.Text;
                    }
                    else if(App==null){DisplayHome(true);deviceHint.Text=status.Text;}
                }
                else if (apps.Items.Count == 0) status.Text = "文件中没有应用定义，请打开含应用的工程或 ApplicationProgram MTXML。";
                else if (apps.SelectedIndex < 0) status.Text = "工程含多个应用，请从上方列表中选择。";
                else {
                    FocusCycle();
                    if(Model.IsDimmer && Model.Objects.Count==0)
                        status.Text="请在「通用」选择通道并启用输出。「地址 XML」可生成、导出全部 "+Model.MaxObject+" 个对象的地址。";
                    else if(App.Demo!=null)
                        status.Text="已识别 "+App.Demo.Label+"。下载使用已验证方案，不会把当前参数草稿写入设备。";
                    if(PresetOnOpen>0){
                        int number=PresetOnOpen;
                        BeginInvoke(new Action(delegate{
                            TreeNode entry;
                            if(coNodes.TryGetValue("co:"+number,out entry))coTree.SelectedNode=entry;
                            if(coBindings!=null)ChooseDefaults();
                        }));
                    }
                    else if(!String.IsNullOrEmpty(MemoryOnOpen)){
                        string plan=MemoryOnOpen;
                        BeginInvoke(new Action(()=>ShowMemory(plan)));
                    }
                    else if (ChannelsOnOpen && ChannelTemplate.Supported(Model)) {
                        BeginInvoke(new Action(ShowChannels));
                    }
                    else if (!ChannelsOnOpen && ReadOnOpen && Eligible) {
                        if (AutoFull && Model.VerifiedSource) Transfer(false);
                        else Execute(0);
                    }
                }
                if(selected!=null && e.Error==null){
                    status.Text=address+"  应用匹配，显示"+(Model.Project==null?"产品默认值":"工程设定值")+"，尚未读取设备参数。";
                }
                ReadOnOpen = ChannelsOnOpen = false;
                MemoryOnOpen=null;
                PresetOnOpen=0;
            };
            worker.RunWorkerAsync();
        }

        private void FocusCycle()
        {
            if (!Eligible) return;
            foreach (DataGridViewRow row in grid.Rows)
                if ((string)row.Cells[0].Value == "P-2") { grid.CurrentCell = row.Cells[1]; break; }
        }

        private void RefreshRows()
        {
            if (ShowDynamicRows()) return;
            grid.SuspendLayout();
            try
            {
                grid.Rows.Clear();
                var app = App;
                if (app == null) { counter.Text = ""; return; }
                string filter = query.Text.Trim();
                var rows = new List<DataGridViewRow>();
                foreach (var p in app.Catalog.Entries)
                {
                    string live = app.Catalog.Online(p, sample);
                    if (Full && p.Base==null && p.Key.IndexOf("UP-")<0)
                        live=Model.ReadValue(p,"") ?? "—";
                    if (liveOnly.Checked && live == "—") continue;
                    if (filter.Length != 0 && (p.Key + " " + p.Label + " " + p.Name).IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var row = new DataGridViewRow();
                    row.CreateCells(grid,p.Key,p.Label,String.IsNullOrEmpty(p.Default) ? "—" : p.Default,live);
                    row.Height = 31;
                    row.Cells[1].ToolTipText = p.Name + "\r\n" + p.Id;
                    row.Cells[2].ToolTipText = "数据库默认编码，未展开枚举或换算单位。";
                    if (live != "—") row.Cells[3].Style.ForeColor = accent;
                    if (p.Key == "P-2" && Eligible) row.DefaultCellStyle.BackColor = Color.FromArgb(220,243,240);
                    rows.Add(row);
                }
                if (rows.Count > 0) grid.Rows.AddRange(rows.ToArray());
                counter.Text = rows.Count + " / " + app.Parameters + " 条定义    ·    含未启用项    ·    — 表示未读取或未定义";
            }
            finally { grid.ResumeLayout(); ShowField(); }
        }

        private void ResetSample()
        {
            if(Model!=null){Model.Downloaded=null;Model.MergedIdentity=null;}
            profile = null;
            previous = null;
            sample = null;
            choice.SelectedIndex = -1;
            liveOnly.Checked = false;
            query.Clear();
            lastLog = null;
            eventsBox.Text = "读取后显示 P-1 至 P-4 的设备实值。\r\n此页只写入 P-2，其他草稿项保留在本地。";
        }

        private void SetBusy(bool value, string message)
        {
            busy = value;
            functionBody.Enabled=!busy || Commissioning;
            functionBody.Panel1.Enabled=!busy;
            configurationView.Enabled=!busy;
            toggleView.Enabled=!busy && !HasSession;
            open.Enabled = apps.Enabled = !busy && !HasSession;
            draftPane.Enabled = !busy;
            draftBar.Enabled = !busy;
            UpdateActions();
            if (message != null) status.Text = message;
        }

        private void UpdateActions()
        {
            bool eligible = Eligible && !HasSession;
            SyncWorkspaceHeader();
            read.Enabled = !busy && eligible;
            choice.Enabled = !busy && eligible && (Period == 15 || Period == 30);
            run.Enabled = choice.Enabled && Goal != 0;
            logs.Enabled = !busy && lastLog != null && File.Exists(lastLog);
            RefreshTransfer();
            current.Text = sample == null ? "设备实值    —" : "设备实值    " + (Period==0?"停用":Period + " 秒");
            run.Text = Goal != 0 && Goal == Period ? "仅验证上报周期" : "下载并验证";
            diff.Text = Period == 0 ? "读取前不会发送写入命令。" : Period == Goal ?
                "周期无变化。仅监听运行状态报文。" :
                String.Format("{0} 秒  →  {1} 秒     ·     1 个字节\r\n0x2299       0x{0:X2}  →  0x{1:X2}",Period,Goal);
            if(sample!=null && Period!=15 && Period!=30) diff.Text="当前值不适用快速验证，请使用差异下载。";
            if(showingHome && !communication && !busy)return;
            if (!busy) status.Text=App==null?"打开产品或工程开始配置。":HasSession?"通信接口已打开。":
                Full?"已读取设备配置。":ProjectDownload && (Model.IsDimmer || Model.MergedLayout(App))?
                (Model.Downloaded==null?"本地配置    ·    读取设备或全部下载后可部分下载。":"本窗口已有下载记录，可使用部分下载。"):!eligible?"离线配置    ·    此应用未开放在线下载。":"本地工程    ·    参数和绑定更改保存在草稿中。";
        }

        private void Execute(int target)
        {
            if (busy || HasSession || !Eligible) return;
            int before = Period;
            var session = new CycleSession(java,cp);
            SetBusy(true,target == 0 ? "读取设备并核对应用、地址和参数…" : "正在核对设备并验证上报，请保持 USB 连接。");
            eventsBox.Text = "核对 1.1.1 的应用和配置…\r\n";
            var worker = new BackgroundWorker { WorkerReportsProgress = true };
            worker.DoWork += delegate(object s, DoWorkEventArgs e) {
                e.Result = session.Run(before,target,delegate(string line) { worker.ReportProgress(0,line); });
            };
            worker.ProgressChanged += delegate(object s, ProgressChangedEventArgs e) {
                if (!IsDisposed) eventsBox.AppendText(e.UserState + "\r\n");
            };
            worker.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e) {
                worker.Dispose();
                if (IsDisposed) return;
                lastLog = session.LogFile;
                bool ok = e.Error == null && (bool)e.Result;
                sample = ok ? session.Sample : null;
                profile = null;
                previous = null;
                choice.SelectedIndex = Period == 15 ? 0 : Period == 30 ? 1 : -1;
                if (!ok) liveOnly.Checked = false;
                RebuildTree(false);
                if (target == 0) FocusCycle();
                string message = !ok ? "未通过，请重新读取设备。"
                    : target == 0 ? "读取成功，P-2 当前为 " + Period + " 秒。" : "验证通过，运行状态周期为 " + Period + " 秒。";
                if (!ok)
                {
                    eventsBox.AppendText((e.Error == null ? session.Error ?? "读取未完成，详见日志。" : e.Error.Message) + "\r\n");
                    if (session.WriteStarted) eventsBox.AppendText(session.Checked == target ?
                        "写后已回读，实际报文周期未确认。\r\n" : "已尝试写入，设备状态待核实。\r\n");
                }
                if (session.UsbWarning) eventsBox.AppendText("USB 接口初始化有校验提示，详见日志。\r\n");
                eventsBox.AppendText(message);
                SetBusy(false,message);
            };
            worker.RunWorkerAsync();
        }
    }
}
