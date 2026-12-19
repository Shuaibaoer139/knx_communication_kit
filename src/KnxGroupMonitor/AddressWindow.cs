using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace KnxGroupMonitor
{
    internal sealed class AddressWindow: Form
    {
        private readonly string java,cp,tool;
        private string verified;
        private bool busy;
        private readonly TextBox source=new TextBox(), target=new TextBox(), notes=new TextBox();
        private readonly Button inspect=new Button(), apply=new Button();
        internal string Confirmed { get; private set; }
        internal AddressWindow(string java,string cp,string tool,string oldAddress)
        {
            this.java=java; this.cp=cp; this.tool=tool;
            Font=new Font("Microsoft YaHei UI",10);
            Text="物理地址分配 · KNX TP";
            ClientSize=new Size(600,360);
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.FixedDialog;
            MaximizeBox=false;
            var area=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(18),ColumnCount=2,RowCount=5};
            area.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            area.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            foreach(int h in new[]{70,32,45,0,50})area.RowStyles.Add(h==0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,h));
            Controls.Add(area);
            var hint=new Label{Text="仅在单台设备的独立测试线上操作。先按目标设备的编程键，再检查地址。写入前会重新检测编程设备和地址占用。",Dock=DockStyle.Fill};
            area.Controls.Add(hint,0,0);area.SetColumnSpan(hint,2);
            area.Controls.Add(new Label{Text="当前物理地址",Dock=DockStyle.Fill},0,1);
            area.Controls.Add(new Label{Text="新物理地址",Dock=DockStyle.Fill},1,1);
            source.Text=oldAddress;
            source.Dock=target.Dock=notes.Dock=inspect.Dock=apply.Dock=DockStyle.Fill;
            area.Controls.Add(source,0,2);area.Controls.Add(target,1,2);
            notes.Multiline=notes.ReadOnly=true;
            notes.BackColor=Color.White;notes.ScrollBars=ScrollBars.Vertical;
            notes.Text="只检查当前设备和新地址。通过检查后才可确认写入。";
            area.Controls.Add(notes,0,3);area.SetColumnSpan(notes,2);
            inspect.Text="检查地址"; apply.Text="写入并回读";apply.Enabled=false;
            area.Controls.Add(inspect,0,4);area.Controls.Add(apply,1,4);
            source.TextChanged+=InvalidateCheck;target.TextChanged+=InvalidateCheck;
            inspect.Click+=delegate{Run(false);};
            apply.Click+=delegate{Run(true);};
            FormClosing+=delegate(object s,FormClosingEventArgs e){if(busy && e.CloseReason==CloseReason.UserClosing)e.Cancel=true;};
        }
        private void InvalidateCheck(object s,EventArgs e){verified=null;apply.Enabled=false;notes.Clear();}
        private void Run(bool write)
        {
            string from=source.Text.Trim(),to=target.Text.Trim();
            if(busy || (write && verified==null))return;
            if(!MainForm.IsRemoteAddress(from,tool) || !MainForm.IsRemoteAddress(to,tool)
                || !MainForm.IsRemoteAddress(tool,"") || from==to || to.EndsWith(".0") || from.EndsWith(".0") || to=="15.15.255")
            {notes.Text="请检查两个地址。地址必须不同，且不能使用接口地址、耦合器地址或将出厂地址用作新地址。";return;}
            if(write && MessageBox.Show(this,"确认总线上只有一台目标设备处于编程模式？\r\n"+from+" → "+to+
                "\r\n将更改物理地址，原 ETS 工程不会同步。当前 PIR 参数功能仍定位 1.1.1。",
                "确认地址变更",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            string operation=write?verified:"check";
            verified=null; busy=true;source.Enabled=target.Enabled=apply.Enabled=inspect.Enabled=false;
            notes.Text="正在检查总线，请稍候…";
            var worker=new BackgroundWorker();
            worker.DoWork+=delegate(object s,DoWorkEventArgs e){
                var start=new ProcessStartInfo(java,"-cp \""+cp+"\" KnxAddressTask "+operation+" "+tool+" "+from+" "+to) {
                    CreateNoWindow=true,UseShellExecute=false,RedirectStandardError=true,RedirectStandardOutput=true};
                using(var proc=Process.Start(start)){
                    var output=proc.StandardOutput.ReadToEndAsync();var errors=proc.StandardError.ReadToEndAsync();
                    if(!proc.WaitForExit(60000)){proc.Kill();throw new TimeoutException("未确认结果，请先核实设备当前地址。");}
                    string log=output.Result+"\r\n"+errors.Result;
                    File.WriteAllText(ParameterTransfer.NewPrefix("ia")+".log",log);
                    if(proc.ExitCode!=0) throw new InvalidOperationException(log.Contains("ADDRESS_WRITE|")?
                        "已尝试写入但未确认，请重新读取新旧地址，不要直接重试。":log.Contains("NOT_UNIQUE")?
                        "未检测到唯一且匹配的编程设备。":log.Contains("OCCUPIED")?"新地址已占用。":
                        log.Contains("CHANGED_DEVICE")?"设备身份变化，已停止。":"接口或设备未就绪，检查未通过。");
                    e.Result=log;
                }
            };
            worker.RunWorkerCompleted+=delegate(object s, RunWorkerCompletedEventArgs e) {
                worker.Dispose();busy=false;source.Enabled=target.Enabled=inspect.Enabled=true;
                if(e.Error!=null){notes.Text=e.Error.Message;return;}
                var match=Regex.Match((string)e.Result,@"(?m)^CHECKED\|([0-9A-F]+)\r?$");
                if(!write && match.Success){
                    verified=match.Groups[1].Value;apply.Enabled=true;
                    notes.Text="发现一台匹配的编程设备，新地址未检测到占用。\r\nDD0 "+verified.Substring(0,4)+
                        "    厂商 "+verified.Substring(4,4)+"\r\n序列号 "+verified.Substring(8,12);
                    if(verified.Substring(8,12)=="FFFFFFFFFFFF")notes.AppendText("（全 FF，不能作为唯一标识）");
                }
                else if(write && ((string)e.Result).Contains("CONFIRMED|"+to)){
                    Confirmed=to;DialogResult=DialogResult.OK;
                }
                else notes.Text="地址状态未确认，已停止。";
            };
            worker.RunWorkerAsync();
        }
    }
}
