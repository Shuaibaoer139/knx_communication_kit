using System;
using System.IO;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace KnxGroupMonitor
{
    internal sealed class ReloadWindow : Form
    {
        private readonly Button run=new Button(), recover=new Button(), folder=new Button(), cancel=new Button(), memory=new Button();
        private readonly ComboBox source=new ComboBox();
        private readonly ComboBox operation=new ComboBox();
        private string pendingRestore;
        internal bool Unloaded { get { return pendingRestore!=null; } }
        private string cancelFile;
        private readonly TextBox logBox=new TextBox();
        private readonly CheckBox isolated=new CheckBox();
        private readonly Label progress=new Label();
        private readonly string java,cp;
        private ApplicationImage image;
        private bool busy;
        internal bool Started;

        internal ReloadWindow(ApplicationSummary app,byte[] live,byte[] tables,string executable,string classPath)
        {
            java=executable;cp=classPath;
            Text="PIR 应用管理 · 1.1.1";
            Font=new Font("Microsoft YaHei UI",9.5F);
            StartPosition=FormStartPosition.CenterParent;
            ClientSize=new Size(855,650);MinimumSize=new Size(720,520);
            var panel=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=1,RowCount=6,Padding=new Padding(16) };
            foreach(int h in new[]{75,40,44,0,44,53})
                panel.RowStyles.Add(h==0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,h));
            Controls.Add(panel);
            panel.Controls.Add(new Label {Dock=DockStyle.Fill,ForeColor=Color.DarkRed,TextAlign=ContentAlignment.MiddleLeft,
                Text="仅用于独立台架。操作前会重新核对设备和配置并保存备份。下载会重启应用；单独卸载会停止应用，须另行恢复。不会更改物理地址或 MCU 固件。请保持供电和 USB 连接。"});
            source.DropDownStyle=ComboBoxStyle.DropDownList; source.Dock=DockStyle.Top;
            source.Items.Add("当前设备 + 参数草稿 + 已加入本地工程的绑定");
            if(app.Model.Project!=null && app.Model.Project.ParamImage!=null)source.Items.Add("本地 ETS 下载记录 + 参数草稿 + 工程绑定");
            var selectors=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=1};
            selectors.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,190));
            selectors.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            operation.DropDownStyle=ComboBoxStyle.DropDownList;
            operation.Dock=DockStyle.Top;
            operation.Items.AddRange(new object[]{"完整下载","部分下载","单独卸载应用"});
            operation.SelectedIndex=0;
            selectors.Controls.Add(operation,0,0);selectors.Controls.Add(source,1,0);
            panel.Controls.Add(selectors);
            isolated.Dock=DockStyle.Fill;
            isolated.Text="已确认独立台架、目标 1.1.1，并可用 ETS 恢复当前配置";
            panel.Controls.Add(isolated);
            logBox.Multiline=logBox.ReadOnly=true;logBox.BackColor=Color.White;
            logBox.Dock=DockStyle.Fill;logBox.ScrollBars=ScrollBars.Vertical;
            panel.Controls.Add(logBox);
            progress.Dock=DockStyle.Fill;progress.TextAlign=ContentAlignment.MiddleLeft;
            panel.Controls.Add(progress);
            var bar=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,AutoScroll=true};
            run.Text="确认完整下载";recover.Text="从备份恢复…";folder.Text="打开记录目录";
            cancel.Text="取消并恢复";cancel.Enabled=false;
            memory.Text="内存对照…";
            foreach(var button in new[]{run,cancel,recover,memory,folder}){button.Width=127;button.Height=38;bar.Controls.Add(button);}
            memory.Click+=delegate{
                if(busy || Started || image==null)return;
                isolated.Checked=false;
                try{
                    var map=new MemoryMap(app,live,image.Original.Parameters,image.Parameters,"读取快照",image.Source,
                        image.Original.Tables,image.Tables);
                    using(var window=new MemoryWindow(app,live,map))window.ShowDialog(this);
                }catch(Exception ex){progress.Text=ex.Message;}
            };
            run.Enabled=recover.Enabled=false;panel.Controls.Add(bar);
            EventHandler update=delegate {
                isolated.Checked=false;image=null;memory.Enabled=false;
                bool onlyUnload=operation.SelectedIndex==2;
                run.Enabled=false;
                source.Enabled=!onlyUnload;
                run.Text=onlyUnload?"确认卸载应用":operation.SelectedIndex==1?"确认部分下载":"确认完整下载";
                try {
                    if(onlyUnload) {
                        if(live==null || live.Length!=4096 || tables==null || !app.Model.VerifiedSource)
                            throw new InvalidDataException("请完整读取设备后再卸载。");
                        image=new ApplicationImage{Parameters=live,Tables=tables,Source="当前设备"};
                        image.Original=image;
                        logBox.Text="卸载目标    1.1.1   ·   "+app.Id+"\r\n\r\n先备份设备原配置。保持物理地址、订货号和序列号。\r\n\r\n依次卸载：应用参数、通信对象表、关联表、组地址表。\r\n分别核对四项加载状态为 0，再重建连接复核。\r\n\r\n完成后样机将停止正常运行，不自动恢复。请使用「恢复本次卸载」或从备份恢复。";
                        progress.Text="不会应用草稿。单独卸载后需手动恢复应用。";
                        return;
                    }
                    image=ApplicationImage.Compose(app,live,tables,source.SelectedIndex==1);
                    logBox.Text="已核对    "+app.Id+"\r\n来源    "+image.Source+"\r\n\r\n"+image.Difference;
                    if(operation.SelectedIndex==1){
                        bool param=ApplicationImage.Digest(live)!=ApplicationImage.Digest(image.Parameters);
                        bool group=ApplicationImage.Digest(tables)!=ApplicationImage.Digest(image.Tables);
                        string scope=param?(group?"参数段和三张表":"仅参数段"):(group?"仅三张表":"无内容差异，仅核对校验记录");
                        logBox.Text="部分下载   ·   "+scope+"\r\n若设备的 CRC 已过期，将同时更新对应加载记录。全部一致时不写入、不重启、不计时。\r\n\r\n"+logBox.Text+
                            "\r\n"+image.PartialPreview();
                    }
                    memory.Enabled=true;
                    progress.Text="请检查目标配置和绑定。下载前会再次核对基线并备份。";
                }catch(Exception ex){image=null;logBox.Text=ex.Message;progress.Text="当前操作条件未满足。";}
            };
            source.SelectedIndexChanged+=update;operation.SelectedIndexChanged+=update;
            source.SelectedIndex=0;
            cancel.Click+=delegate {
                if(!busy || cancelFile==null)return;
                try{
                    File.WriteAllText(cancelFile,"cancel");cancel.Enabled=false;
                    progress.Text="已申请取消。若已卸载应用，将先恢复原始备份。请保持连接。";
                }catch(Exception ex){progress.Text=ex.Message;}
            };
            isolated.CheckedChanged+=delegate {run.Enabled=isolated.Checked && image!=null && !Started;recover.Enabled=isolated.Checked;};
            run.Click+=delegate { Start(null); };
            recover.Click+=delegate {
                if(pendingRestore!=null){Start(pendingRestore);return;}
                using(var dialog=new FolderBrowserDialog{Description="选择含 started 标记的卸载或中断会话目录",SelectedPath=Root})
                    if(dialog.ShowDialog(this)==DialogResult.OK) Start(dialog.SelectedPath);
            };
            folder.Click+=delegate {Directory.CreateDirectory(Root);Process.Start("explorer.exe","\""+Root+"\"");};
            FormClosing+=delegate(object s,FormClosingEventArgs e) {if(busy && e.CloseReason==CloseReason.UserClosing) e.Cancel=true;};
        }
        private string Root {get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"application-logs");}}
        private void Start(string previous)
        {
            if(!isolated.Checked || busy)return;
            bool resume=previous!=null;
            if(resume && (!File.Exists(Path.Combine(previous,"started")) || File.Exists(Path.Combine(previous,"finished"))))
            {progress.Text="请选择已中断且尚未完成的会话。";return;}
            bool unload=!resume && operation.SelectedIndex==2;
            bool partial=!resume && operation.SelectedIndex==1;
            string mode=resume?"recover":unload?"unload":partial?"partial":"download";
            if(MessageBox.Show(this,"确认让 PIR 1.1.1 暂停工作，并执行"+(resume?"恢复":operation.Text)+"？\r\n"+
                (unload?"卸载后应用将保持停止，直到恢复备份。\r\n":"")+"失败时可能需要 ETS 重新下载。",
                Text,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            string prefix=Path.Combine(Root,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            string session=previous??prefix;
            try {
                Directory.CreateDirectory(Root);
                if(!resume)image.SaveTransaction(prefix+".plan");
                if(partial)File.WriteAllText(Path.Combine(prefix+".plan","partial-preview.txt"),image.PartialPreview(),Encoding.UTF8);
            }
            catch(Exception ex){progress.Text=ex.Message;return;}
            bool legacy=resume && !Directory.Exists(Path.Combine(previous,"original"));
            var info=new ProcessStartInfo(java,"-cp \""+cp+"\" "+(legacy?"PirApplicationLoad":"PirProjectLoad")+" "+mode+" \""+session+"\"")
                {UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};
            busy=Started=true;isolated.Enabled=run.Enabled=recover.Enabled=memory.Enabled=false;
            operation.Enabled=source.Enabled=false;cancelFile=resume?null:session+".cancel";cancel.Enabled=!resume;
            progress.Text="正在连接，总线操作期间不能关闭此窗口。";
            logBox.Text="会话    "+session+"\r\n";
            bool cancelled=false,timing=false,noChanges=false,stale=false,baselineChanged=false,cancelledEarly=false;
            var worker=new BackgroundWorker{WorkerReportsProgress=true};
            worker.DoWork+=delegate(object sender,DoWorkEventArgs e){
                using(var output=new StreamWriter(prefix+".log",false,new UTF8Encoding(false)))
                using(var proc=Process.Start(info)){
                    output.AutoFlush=true;
                    var errors=proc.StandardError.ReadToEndAsync();
                    bool passed=false;
                    for(;;){
                        string line=proc.StandardOutput.ReadLine();
                        if(line==null)break;
                        output.WriteLine(line);
                        if(line.Contains(" FULL_RELOAD_PASS"))passed=true;
                        if(line.Contains(" UNLOAD_PASS") || line.Contains(" PARTIAL_DOWNLOAD_PASS"))passed=true;
                        if(line.Contains(" NO_CHANGES_VERIFIED"))noChanges=passed=true;
                        if(line.Contains("STALE_MCB"))stale=true;
                        if(line.Contains(" RECOVERY_PASS"))passed=true;
                        if(line.Contains(" TIMING_PASS") || line.Contains(" PASS consecutive"))timing=true;
                        if(line.Contains(" CANCELLED_AND_RESTORED"))cancelled=true;
                        if(line.Contains(" CANCELLED_BEFORE_WRITE"))cancelledEarly=true;
                        if(line.Contains(" STATE ") || line.Contains(" UNLOAD_") || line.Contains(" PARTIAL_") ||
                            line.Contains(" EVENT ") || line.Contains(" PREFLIGHT_PASS") || line.Contains(" MCB ") ||
                            line.Contains(" WRITE_SEGMENT ") || line.Contains(" VERIFIED_SEGMENT ") ||
                            line.Contains(" COMPLETED_MCB ") || line.Contains(" REQUEST_APP_RESTART") ||
                            line.Contains(" RX ") || line.Contains("PASS") || line.Contains("CANCEL") || line.StartsWith("PROGRESS "))
                            worker.ReportProgress(0,line);
                    }
                    proc.WaitForExit();output.Write(errors.Result);
                    cancelledEarly=cancelledEarly || (errors.Result.Contains("CancellationException") && !File.Exists(Path.Combine(session,"started")));
                    stale=stale || errors.Result.Contains("STALE_MCB");
                    baselineChanged=errors.Result.Contains("STALE_BASELINE") || errors.Result.Contains("STALE_PARAMETER_HEAD") ||
                        errors.Result.Contains("BASELINE_CHANGED") || errors.Result.Contains("TABLE_CHANGED") ||
                        errors.Result.Contains("PARTIAL_STATE_CHANGED");
                    e.Result=passed && proc.ExitCode==0 && File.Exists(Path.Combine(session,unload?"unloaded":"finished"));
                }
            };
            worker.ProgressChanged+=delegate(object s,ProgressChangedEventArgs e){logBox.AppendText(e.UserState+"\r\n");};
            worker.RunWorkerCompleted+=delegate(object s,RunWorkerCompletedEventArgs e){
                worker.Dispose();busy=false;isolated.Checked=false;isolated.Enabled=true;cancel.Enabled=false;
                if(cancelledEarly){progress.Text="已在写入前取消，设备配置未更改。";return;}
                if(baselineChanged && !File.Exists(Path.Combine(session,"started"))){
                    progress.Text="设备内容或加载状态已变化，未执行卸载或写入。请关闭此窗口，重新完整读取。";
                    return;
                }
                if(stale){
                    progress.Text="校验记录与设备内容不一致。请确认当前值，再用部分下载同步 CRC。";
                    return;
                }
                if(e.Error==null && (bool)e.Result) {
                    if(unload) {
                        pendingRestore=session;
                        recover.Text="恢复本次卸载";
                        progress.Text="四项卸载已确认。设备已停用，恢复前请重新勾选台架确认。";
                        return;
                    }
                    if(noChanges){progress.Text="配置和四段 CRC 已一致，未写入或重启。";return;}
                    pendingRestore=null;recover.Text="从备份恢复…";
                }
                progress.Text=cancelled?"已取消并恢复原配置。":e.Error==null && (bool)e.Result?
                    (timing?"通过。已核对配置、应用和周期上报。":"已核对四段配置及运行状态，未执行报文计时。"):
                    "未通过。请查看日志和设备状态，保留备份；不要盲目重试。";
            };
            worker.RunWorkerAsync();
        }
    }
}
