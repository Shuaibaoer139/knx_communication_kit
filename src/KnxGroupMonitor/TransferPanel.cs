using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace KnxGroupMonitor
{
    internal sealed partial class ParameterEditor
    {
        private readonly Button readFull=new Button(),download=new Button(),restore=new Button(),folder=new Button();
        private readonly TextBox planText=new TextBox(),transferLog=new TextBox();
        private readonly Label transferStatus=new Label();
        private readonly ProgressBar progressBar=new ProgressBar();
        private string profile;
        private byte[] tables;
        private byte[] previous;
        private bool transferring;
        internal bool AutoFull { get; set; }
        private bool Full { get { return sample!=null && sample.Length==4096 && !String.IsNullOrEmpty(profile); } }

        private void SetupTransfer()
        {
            var tab=new TabPage("差异下载");
            panels.TabPages.Add(tab);
            var area=LayoutGrid(new int[]{0},new int[]{37,38,0,43,38,12,105,39});
            area.BackColor=Color.White;
            area.Padding=new Padding(10,6,10,6);
            tab.Controls.Add(area);
            Label heading=Caption("应用参数区   ·   PIR 0081-00");
            heading.Font=new Font(Font,FontStyle.Bold);
            Put(area,heading,0,0);
            transferStatus.TextAlign=ContentAlignment.MiddleLeft;
            transferStatus.ForeColor=accent;
            Put(area,transferStatus,0,1);
            foreach(var text in new[]{planText,transferLog})
            {
                text.ReadOnly=text.Multiline=true;
                text.BackColor=BackColor;
                text.BorderStyle=BorderStyle.None;
                text.ScrollBars=ScrollBars.Vertical;
            }
            Put(area,planText,0,2);
            Style(download,"确认差异并下载",true);
            Style(restore,"恢复上次下载前的参数",false);
            Style(folder,"查看备份与日志",false);
            Put(area,download,0,3); Put(area,restore,0,4);
            Put(area,progressBar,0,5); progressBar.Maximum=4096;
            Put(area,transferLog,0,6); Put(area,folder,0,7);
            download.Click+=delegate { Transfer(true); };
            restore.Click+=delegate { Transfer(true,true); };
            folder.Click+=delegate { if(lastLog!=null) Process.Start("explorer.exe","\""+Path.GetDirectoryName(lastLog)+"\""); };
        }

        private void RefreshTransfer()
        {
            bool ready=!HasSession && Eligible && Model!=null && Model.VerifiedSource;
            readFull.Enabled=!busy && ready;
            folder.Enabled=!busy && lastLog!=null && File.Exists(lastLog);
            restore.Enabled=!busy && Full && previous!=null && ready;
            download.Enabled=false;
            if (busy) return;
            if(!ready || !Full)
            {
                transferStatus.Text=ready?"等待完整读取":"当前应用不可在线下载";
                planText.Text=ready?"点击上方「完整读取」获取 4,096 字节基线。\r\n\r\n编辑草稿后，在这里检查参数变化、地址和原始字节。"
                    :"仅为已核对的 PIR 应用定义启用差异下载。请确认所选产品、目标 1.1.1 和 USB 接口。";
                return;
            }
            int visible=Model.Fields.Count(f=>f.Visible);
            int mapped=Model.Fields.Count(f=>f.Visible && f.Live!=null);
            transferStatus.Text="设备实值  "+mapped+" / "+visible+" 个可见项    ·    4,096 B";
            var plan=Model.Compile();
            planText.Text=plan.Summary();
            download.Enabled=plan.Allowed;
        }

        private ParameterPlan Reverse()
        {
            var plan=new ParameterPlan {Before=(byte[])sample.Clone(),After=(byte[])previous.Clone()};
            for(int i=0;i<plan.Before.Length;i++) if(plan.Before[i]!=plan.After[i]) plan.ByteCount++;
            plan.Lines.Add("恢复上次下载前的参数。未写入的草稿仍然保留。");
            return plan;
        }

        private void Transfer(bool write,bool reverse=false)
        {
            if (busy || HasSession || transferring || !Eligible || !Model.VerifiedSource) return;
            ParameterPlan plan=null;
            if(write)
            {
                if(!Full || (reverse && previous==null)) return;
                plan=reverse?Reverse():Model.Compile();
                if(!plan.Allowed) { RefreshTransfer(); return; }
                string body="PIR 1.1.1   ·   将"+(reverse?"恢复":"修改")+" "+plan.ByteCount+" 个字节。\r\n\r\n"
                    +"先复核设备并备份，再写入差异，最后比对完整参数区。不会更新 ETS 工程或重启设备。\r\n"
                    +"回读一致不能代替功能验证。确认继续？";
                if (MessageBox.Show(this,body,"确认设备变更",MessageBoxButtons.YesNo,MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
                planText.Text=plan.Summary();
            }
            panels.SelectedIndex=2;
            transferring=true;
            SetBusy(true,"正在核对 PIR 设备信息，请保持 USB 连接。");
            progressBar.Value=0;
            transferStatus.Text=write?"下载前核对":"读取设备参数";
            transferLog.Text="核对设备、应用、表地址及加载状态…\r\n";
            var session=new ParameterTransfer {Tables=tables};
            string identity=profile;
            var worker=new BackgroundWorker {WorkerReportsProgress=true};
            worker.DoWork+=delegate(object s, DoWorkEventArgs e) {
                e.Result=session.Run(java,cp,plan,identity,line=>worker.ReportProgress(0,line));
            };
            worker.ProgressChanged+=delegate(object s, ProgressChangedEventArgs e) {
                if(IsDisposed) return;
                string line=(string)e.UserState;
                status.Text=transferStatus.Text=line;
                if(line.Contains(" / 4096"))
                {
                    int count;
                    var parts=line.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
                    if(parts.Length>1 && Int32.TryParse(parts[1],out count)) progressBar.Value=Math.Max(0,Math.Min(4096,count));
                }
                else transferLog.AppendText(line+"\r\n");
            };
            worker.RunWorkerCompleted+=delegate(object s, RunWorkerCompletedEventArgs e) {
                worker.Dispose();
                if(IsDisposed) return;
                lastLog=session.Prefix+".log";
                bool passed=e.Error==null && (bool)e.Result;
                if(session.Checked)
                {
                    if(write) previous=reverse?null:plan.Before;
                    else if(!Full || !session.Result.SequenceEqual(sample) || session.Identity!=profile) previous=null;
                    Model.Downloaded=null;
                    sample=session.Result;
                    profile=session.Identity;
                    tables=session.Tables;
                    if(write && !reverse) { Model.Draft.Clear(); Model.Unsaved=false; }
                }
                else { sample=null; profile=null; previous=null; tables=null; }
                choice.SelectedIndex=Period==15?0:Period==30?1:-1;
                liveOnly.Checked=false;
                RebuildTree(false);
                transferring=false;
                string message=passed?(write?(reverse?"已恢复，完整回读一致。":"差异下载完成，完整回读一致。"):"已读取 4,096 字节，可查看设备实值。")
                    :(e.Error!=null?e.Error.Message:session.Error??"操作未完成，请检查日志并重新读取。");
                if(session.UsbWarning) transferLog.AppendText("USB 初始化有校验提示，详见日志。\r\n");
                if(session.Started && !session.Checked) transferLog.AppendText("写入可能部分生效，未自动重试。请保留备份并重新读取。\r\n");
                if(session.TimingPassed) transferLog.AppendText("连续两个上报间隔达标。\r\n");
                transferLog.AppendText(message);
                SetBusy(false,message);
            };
            worker.RunWorkerAsync();
        }
    }
}
