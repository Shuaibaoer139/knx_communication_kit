using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace KnxGroupMonitor
{
    internal sealed class DemoWindow: Form
    {
        private readonly ComboBox products=new ComboBox(), plans=new ComboBox();
        private readonly Label headline=new Label(),status=new Label(),counts=new Label(),selection=new Label();
        private readonly TextBox search=new TextBox(),log=new TextBox();
        private readonly Button inspect=new Button(), send=new Button(), folder=new Button(), match=new Button();
        private readonly DataGridView grid=new DataGridView();
        private readonly TabControl tabs=new TabControl();
        private readonly Color ink=Color.FromArgb(22,54,70),teal=Color.FromArgb(0,100,100);
        private readonly string java,classpath,address;
        private readonly bool interfaceOK;
        private bool busy,autoDetect;
        private string prior,lastDirectory;
        private DemoProduct Product { get {return products.SelectedItem as DemoProduct;} }
        private DemoPlan Plan { get {return plans.SelectedItem as DemoPlan;} }

        private void ButtonStyle(Button b,string text,bool primary)
        {
            b.Text=text;b.FlatStyle=FlatStyle.Flat;b.ForeColor=primary?Color.White:ink;
            b.BackColor=primary?teal:Color.White;b.FlatAppearance.BorderColor=primary?teal:Color.LightSlateGray;
            b.Cursor=Cursors.Hand;b.Dock=DockStyle.Fill;
            b.EnabledChanged+=delegate{
                b.BackColor=b.Enabled?(primary?teal:Color.White):Color.FromArgb(226,233,236);
                b.FlatAppearance.BorderColor=b.Enabled?(primary?teal:Color.LightSlateGray):Color.FromArgb(212,223,228);
            };
        }
        private Label Caption(string text)
        {
            return new Label{Text=text,TextAlign=ContentAlignment.MiddleLeft,Dock=DockStyle.Fill,ForeColor=ink};
        }
        private static TableLayoutPanel Bar(params int[] widths)
        {
            var t=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=widths.Length,RowCount=1,Margin=Padding.Empty};
            foreach(int w in widths)t.ColumnStyles.Add(w==0?new ColumnStyle(SizeType.Percent,100):new ColumnStyle(SizeType.Absolute,w));
            return t;
        }

        public DemoWindow(string java,string cp,string address,string tool,string usb,DemoProduct initial=null)
        {
            this.java=java;classpath=cp;this.address=address;
            interfaceOK=address=="1.1.1" && tool=="1.0.65" && !String.IsNullOrWhiteSpace(usb);
            Text="多产品下载 · KNX Communication Kit";
            StartPosition=FormStartPosition.CenterParent;
            ClientSize=new Size(1150,720); MinimumSize=new Size(940,590);
            BackColor=Color.FromArgb(242,246,248);ForeColor=ink;
            Font=new Font("Microsoft YaHei UI",9.5F);
            var shell=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(16,11,16,10),ColumnCount=1,RowCount=8};
            foreach (var h in new[]{44,47,57,41,0,83,48,36})
                shell.RowStyles.Add(h==0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,h));
            Controls.Add(shell);
            var header=Bar(0,220);
            var title=Caption("KNX  ·  台架应用下载");
            title.Font=new Font(Font.FontFamily,14,FontStyle.Bold);
            header.Controls.Add(title);header.Controls.Add(Caption("目标 "+address+"   ·   KNX USB"));
            shell.Controls.Add(header);
            var selectors=Bar(48,0,48,290,155);
            foreach(var combo in new[]{products,plans})
            {combo.DropDownStyle=ComboBoxStyle.DropDownList;combo.Dock=DockStyle.Fill;combo.Margin=new Padding(1,8,13,3);}
            ButtonStyle(match,"匹配项目文件…",false);
            selectors.Controls.Add(Caption("产品"));selectors.Controls.Add(products);
            selectors.Controls.Add(Caption("配置"));selectors.Controls.Add(plans);selectors.Controls.Add(match);
            shell.Controls.Add(selectors);
            headline.TextAlign=ContentAlignment.MiddleLeft;headline.Dock=DockStyle.Fill;
            headline.BackColor=Color.White;headline.Padding=new Padding(10,0,4,0);headline.AutoEllipsis=true;
            shell.Controls.Add(headline);
            var filters=Bar(370,57,0,175);
            foreach(string s in new[]{"参数字段","通信对象","存储段","文件校验"})tabs.TabPages.Add(s);
            tabs.Dock=DockStyle.Fill;tabs.SizeMode=TabSizeMode.Fixed;tabs.ItemSize=new Size(86,29);
            search.Dock=DockStyle.Fill;search.Margin=new Padding(2,7,8,3);
            counts.TextAlign=ContentAlignment.MiddleRight;counts.Dock=DockStyle.Fill;counts.ForeColor=teal;
            filters.Controls.Add(tabs);filters.Controls.Add(Caption("查找"));filters.Controls.Add(search);filters.Controls.Add(counts);
            shell.Controls.Add(filters);
            grid.Dock=DockStyle.Fill;grid.BorderStyle=BorderStyle.None;grid.ReadOnly=true;
            grid.RowHeadersVisible=grid.AllowUserToAddRows=grid.AllowUserToDeleteRows=grid.AllowUserToResizeRows=grid.MultiSelect=false;
            grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect;grid.RowTemplate.Height=29;
            grid.BackgroundColor=Color.White;grid.EnableHeadersVisualStyles=false;grid.ColumnHeadersHeight=33;
            grid.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(222,233,238);
            grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(197,234,230);grid.DefaultCellStyle.SelectionForeColor=ink;
            grid.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(248,251,252);
            grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;grid.GridColor=Color.FromArgb(221,230,235);
            shell.Controls.Add(grid);
            log.Multiline=log.ReadOnly=true;log.ScrollBars=ScrollBars.Vertical;log.Dock=DockStyle.Fill;
            log.BackColor=Color.White;log.BorderStyle=BorderStyle.FixedSingle;
            shell.Controls.Add(log);
            var actions=Bar(0,125,138,147);
            selection.Dock=DockStyle.Fill;selection.TextAlign=ContentAlignment.MiddleLeft;
            selection.AutoEllipsis=true;
            ButtonStyle(inspect,"核对设备信息",true); ButtonStyle(send,"下载配置…",true);
            ButtonStyle(folder,"查看日志",false);
            actions.Controls.Add(selection);actions.Controls.Add(folder);actions.Controls.Add(inspect);actions.Controls.Add(send);
            shell.Controls.Add(actions);
            status.Dock=DockStyle.Fill;status.TextAlign=ContentAlignment.MiddleLeft;status.AutoEllipsis=true;
            shell.Controls.Add(status);
            autoDetect=initial==null;
            products.SelectionChangeCommitted+=delegate{autoDetect=false;RefreshActions();};
            plans.SelectionChangeCommitted+=delegate{autoDetect=false;RefreshActions();};
            products.SelectedIndexChanged+=delegate {
                prior=null;plans.Items.Clear();
                if(Product!=null){foreach(var item in Product.Plans)plans.Items.Add(item);plans.SelectedIndex=0;}
            };
            plans.SelectedIndexChanged+=delegate { ResetSelection(); };
            tabs.SelectedIndexChanged+=delegate{search.Clear();RefreshGrid();};
            search.TextChanged+=delegate{RefreshGrid();};
            inspect.Click+=delegate{Execute(false);};
            send.Click+=delegate{Execute(true);};
            folder.Click+=delegate{if(lastDirectory!=null)Process.Start("explorer.exe","\""+lastDirectory+"\"");};
            match.Click+=delegate{
                using(var f=new OpenFileDialog{Filter="签名测试工程|*.knxproj"}){
                    if(f.ShowDialog(this)!=DialogResult.OK)return;
                    try {
                        var product=DemoProduct.MatchProject(f.FileName);
                        if(product==null){prior=null;RefreshActions();status.Text="文件摘要不一致，未切换配置。请使用对应的台架签名工程。";return;}
                        autoDetect=false;products.SelectedItem=product;plans.SelectedIndex=0;ResetSelection();
                        log.AppendText("\r\n项目文件匹配    "+Path.GetFileName(f.FileName));
                    }catch(Exception ex){prior=null;RefreshActions();status.Text=ex.Message;}
                }
            };
            FormClosing+=delegate(object sender,FormClosingEventArgs e){
                if(busy && e.CloseReason==CloseReason.UserClosing){e.Cancel=true;status.Text="操作正在进行，请等结束后再关闭。";}
            };
            foreach(var product in DemoProduct.Products)products.Items.Add(product);
            products.SelectedItem=initial??DemoProduct.Products[0];
        }
        private void RefreshActions()
        {
            products.Enabled=plans.Enabled=match.Enabled=!busy;
            folder.Enabled=lastDirectory!=null;
            inspect.Text=autoDetect?"识别并核对":"核对设备信息";
            inspect.Enabled=!busy && Plan!=null && interfaceOK;
            send.Enabled=inspect.Enabled && prior!=null && Plan.Id!=prior;
        }
        private void ResetSelection()
        {
            prior=null;RefreshActions();
            if(Plan==null)return;
            search.Clear();
            headline.Text=Product.AppId+"    ·    订单 "+Product.Order+"    ·    "+Plan.Slots+" 个对象槽    ·    "+
                Plan.Data[4].Length.ToString("N0")+" 字节参数区\r\n"+Plan.Summary+"    ·    "+Plan.Binding;
            selection.Text="尚未核对设备";
            log.Text="当前为已验证的签名工程配置预览。仅下载 KNX 数据，不烧录 MCU 固件。请先接入已烧录对应 Demo 的独立测试板。";
            status.ForeColor=ink;
            if(Product.Label.Contains("Secure"))log.AppendText("\r\nSecure 台架版仅执行应用配置下载，不进行安全配对或密钥下发。");
            status.Text=interfaceOK?"切换产品或配置后需要重新核对。普通 PIR 固件不允许写入 Demo 配置。":"请使用 GVS 或 LHT 接口、工具 1.0.65、设备 1.1.1。";
            RefreshGrid();
        }
        private void RefreshGrid()
        {
            if(Plan==null)return;
            var rows=new List<string[]>();
            string[] names;int[] widths;
            switch(tabs.SelectedIndex){
                case 0:
                    rows=Plan.Fields;names=new[]{"实例","参数 ID","参数名称","计划编码","偏移.位","位宽"};
                    widths=new[]{135,143,0,154,100,70};break;
                case 1:
                    rows=Plan.Objects;names=new[]{"对象","引用","DPT","绑定地址","标志 HEX","类型 HEX"};
                    widths=new[]{85,0,140,135,106,106};break;
                case 2:
                    names=new[]{"对象","存储段","地址","字节数","CRC-16","SHA-256"};widths=new[]{64,110,105,90,93,0};
                    for(int i=1;i<=4;i++)rows.Add(new[]{i.ToString(),new[]{"","组地址表","关联表","通信对象表","应用参数"}[i],
                        "0x"+Plan.Pointer[i].ToString("X4"),Plan.Data[i].Length.ToString(),Plan.Crc[i],DemoProduct.Digest(Plan.Data[i])});
                    break;
                default:
                    names=new[]{"来源","SHA-256"};widths=new[]{194,0};
                    rows.Add(new[]{"签名工程",Product.ProjectHash});rows.Add(new[]{"配套 HEX",Product.HexHash});
                    rows.Add(new[]{"四段下载数据",Plan.Digest});break;
            }
            var selected=new List<DataGridViewRow>();string q=search.Text.Trim();
            grid.SuspendLayout();
            try {
                grid.Rows.Clear();grid.Columns.Clear();
                for(int i=0;i<names.Length;i++){
                    var c=new DataGridViewTextBoxColumn{HeaderText=names[i],SortMode=DataGridViewColumnSortMode.NotSortable};
                    if(widths[i]==0){c.AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;c.MinimumWidth=210;}else c.Width=widths[i];
                    grid.Columns.Add(c);
                }
                foreach(var item in rows){
                    if(q.Length>0 && !item.Any(s=>s.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0))continue;
                    var r=new DataGridViewRow(); r.CreateCells(grid,item.Cast<object>().ToArray());r.Height=29;selected.Add(r);
                }
                if(selected.Count>0)grid.Rows.AddRange(selected.ToArray());
                counts.Text=selected.Count.ToString("N0")+" / "+rows.Count.ToString("N0")+" 项";
            }finally{grid.ResumeLayout();}
        }

        private sealed class Result
        {
            internal string Prior,Detected,Error,MatchedNumber;
            internal bool Pass,WriteStarted,UsbWarning;
            internal void Accept(string line,Action<string> notify)
            {
                if(line.StartsWith("AUTO_PRODUCT|"))MatchedNumber=line.Substring(13);
                if(line.StartsWith("DEVICE|")){
                    var f=line.Split('|');if(f.Length!=6)return;
                    Detected="在线应用 "+f[3]+"   ·   订单 "+f[4]+"   ·   "+(f[5]=="1"?"运行中":"未运行");
                    notify(Detected);
                }
                if(line.StartsWith("PRECHECK|"))Prior=line.Substring(9);
                if(line.StartsWith("SECTION|")){
                    var f=line.Split('|');
                    if(f.Length==4)notify("对象 "+f[1]+"   当前 "+f[2]+"   目标 "+f[3]+(f[2]==f[3]?"   一致":"   不同"));
                }
                if(line.StartsWith("USB|SELECTED|"))notify("已选择 "+line.Split('|').Last()+"，正在核对设备。");
                if(line.Contains(" WAIT_DEVICE "))notify("设备暂未响应，4 秒后重试一次只读核对。");
                if(line.Contains(" PROGRAM_CONFIRMED "))notify("已确认唯一编程设备 1.1.1。");
                if(line.Contains(" PROGRAM_OFF "))notify("编程模式已关闭，正在加载四个存储段。");
                if(line.Contains(" REQUEST_APP_RESTART"))notify("正在重启应用，稍后核对四段校验和运行状态。");
                if(line.StartsWith("BACKUP|"))notify("原配置备份    对象 "+line.Split('|')[1]);
                if(line.Contains(" EVENT "))WriteStarted=true;
                if(line.Contains(" DEMO_PASS "))Pass=true;
                if(line.Contains("verify write failed"))UsbWarning=true;
                if(line.Contains(" WROTE ") || line.Contains(" FINAL OBJECT ") || line.Contains(" BLOCK ")){
                    string[] parts=line.Split(' ');
                    string[] sections={"","组地址表","关联表","通信对象表","参数"};
                    int n;
                    if(parts.Length>=4 && parts[1]=="BLOCK" && Int32.TryParse(parts[2],out n) && n>=1 && n<=4)
                        notify("正在写入"+sections[n]+"    "+parts[3]+" B");
                    else if(parts.Length>=4 && parts[1]=="WROTE" && Int32.TryParse(parts[2],out n) && n>=1 && n<=4)
                        notify(sections[n]+"已写入    "+parts[3].Replace("total=","")+" B");
                    else if(parts.Length>=7 && parts[1]=="FINAL" && parts[5]==parts[6].Replace("expected=","mcb=") && parts[4]=="state=1")
                        notify("对象 "+parts[3]+" 加载完成，校验记录一致。");
                }
                if(line.Contains("IllegalStateException: order") || line.Contains("IllegalStateException: application")
                    || line.Contains("IllegalStateException: object or pointer"))Error="目标和产品不匹配。请核对板上 Demo 固件。";
                else if(line.Contains("KNXDisconnectException") || line.Contains("KNXTimeoutException")){
                    if(!line.Contains(" WAIT_DEVICE "))Error="设备通信超时或中断，请检查供电和 KNX 线路。";
                }
                else if(line.Contains("unsupported demo"))Error="当前设备与 Demo 目录不匹配。";
                else if(line.Contains("PROGRAM_") && line.Contains("Exception"))Error="编程模式确认未通过，请核对独立台架和目标设备。";
                else if(line.Contains("KNX_USB_"))Error=KitUsbChoice.Describe(line);
                else if(line.Contains("unrecognized prior"))Error="此前配置未通过校验，已停止。";
                else if(line.Contains("plan hash mismatch"))Error="配置摘要不符。";
                else if(line.Contains("changed since preview"))Error="设备状态已变化，请重新读取。";
                else if(line.Contains("Exception") && Error==null)Error="设备或接口校验失败。请查看本次日志。";
            }
        }

        private void Execute(bool write)
        {
            if(busy || !interfaceOK || Plan==null || (write && !send.Enabled))return;
            string old=prior;
            if(write && MessageBox.Show(this,"确认已接入独立 Demo 测试板 1.1.1？\r\n\r\n"+Product.AppId+"\r\n"+
                Plan.Title+"\r\n"+Plan.Summary+"\r\n"+Plan.Binding+"\r\n\r\n自动核对编程模式，重新加载四个存储段并重启。不备份旧配置。请保留相应 HEX 和恢复工程，操作期间不要断开电源或 USB。",
                "确认下载",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            prior=null;
            var product=Product;var plan=Plan;
            string directory=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"demo-logs",DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+product.Number+"-"+plan.Id);
            bool detect=autoDetect && !write && plan.Id=="default";
            try{
                if(detect){foreach(var candidate in DemoProduct.Products)candidate.Stage(directory);}
                else product.Stage(directory);
            }catch(Exception ex){status.Text=ex.Message;RefreshActions();return;}
            busy=true;lastDirectory=directory;RefreshActions();
            string args="-cp \""+classpath+"\" DemoDatabaseLoad "+(write?"apply":"inspect")+" \""+directory+"\" "+(detect?"auto":product.Number)+" "+plan.Id+(write?" "+old:"");
            status.ForeColor=ink;status.Text=write?"正在复核和下载。操作期间请保持连接。":"正在读取设备信息…";
            selection.Text="目标 "+address;log.Clear();
            var clock=Stopwatch.StartNew();
            var timer=new Timer{Interval=500};
            string stage=status.Text;
            timer.Tick+=delegate{if(!IsDisposed)status.Text=stage+"    ·    已用时 "+clock.Elapsed.ToString(@"mm\:ss");};
            timer.Start();
            Result result=new Result();
            var worker=new BackgroundWorker {WorkerReportsProgress=true};
            worker.DoWork+=delegate(object sender,DoWorkEventArgs e){
                var start=new ProcessStartInfo(java,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
                using(var writer=new StreamWriter(Path.Combine(directory,"session.log"),false,Encoding.UTF8))
                using(var proc=Process.Start(start)){
                    writer.AutoFlush=true;
                    var errors=proc.StandardError.ReadToEndAsync();
                    string line;
                    while((line=proc.StandardOutput.ReadLine())!=null){
                        writer.WriteLine(line);result.Accept(line,text=>worker.ReportProgress(0,text));
                    }
                    proc.WaitForExit();
                    foreach(string msg in errors.Result.Split('\n')){writer.WriteLine(msg);result.Accept(msg.Trim(),text=>worker.ReportProgress(0,text));}
                    var matched=detect?DemoProduct.Products.SingleOrDefault(p=>p.Number==result.MatchedNumber):product;
                    e.Result=proc.ExitCode==0 && matched!=null && (write?result.Pass:
                        (result.Prior=="factory"||matched.Plans.Any(p=>p.Id==result.Prior)));
                }
            };
            worker.ProgressChanged+=delegate(object s,ProgressChangedEventArgs e){if(!IsDisposed){stage=(string)e.UserState;log.AppendText(stage+"\r\n");}};
            worker.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e){
                timer.Stop();timer.Dispose();clock.Stop();worker.Dispose();busy=false;
                if(IsDisposed)return;
                bool ok=e.Error==null && (bool)e.Result;
                if(ok && detect){
                    string messages=log.Text;
                    products.SelectedItem=DemoProduct.Products.Single(p=>p.Number==result.MatchedNumber);
                    plans.SelectedIndex=0;
                    log.Text=messages;
                }
                if(ok && !write)prior=result.Prior;
                selection.Text=result.Detected??"设备信息未确认";
                status.ForeColor=ok?teal:Color.Firebrick;
                status.Text=ok?(write?"下载成功，四个控制块、关键字节和应用运行状态已复核。":
                    prior==Plan.Id?"四段控制块与目标一致，无需重复下载。":
                    prior=="factory"?"设备控制块均为空。请确认已烧录对应 Demo，首次下载前需保留原 HEX。":"已匹配。写入前会复核应用与存储布局，不备份原配置。"):
                    (e.Error==null?result.Error??"设备核对未完成。":e.Error.Message);
                status.Text+="    用时 "+clock.Elapsed.ToString(@"mm\:ss");
                if(result.UsbWarning)log.AppendText("USB 初始化出现校验提示，详见日志。\r\n");
                if(!ok && result.WriteStarted)status.Text="加载未完成，请保留日志并核对状态，不要直接重试。";
                RefreshActions();
            };
            worker.RunWorkerAsync();
        }
    }
}
