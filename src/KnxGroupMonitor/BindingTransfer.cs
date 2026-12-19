using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace KnxGroupMonitor
{
    internal sealed partial class BindingEditor
    {
        private Button send;
        private bool sending;
        private string java,cp,expected;
        internal bool Touched;
        internal string VerifiedProfile;
        internal byte[] VerifiedTables;

        internal void Configure(string executable,string classpath,string profile)
        {
            java=executable;cp=classpath;expected=profile;
            RefreshGrid();
        }
        private static byte[] Pack(BindingTables t) { return t.Adt.Concat(t.Ast).Concat(t.Cot).ToArray(); }

        private string SingleReplacement(BindingTables next)
        {
            if(sending || device==null || String.IsNullOrEmpty(expected) || model.Draft.Count>0
                || device.Adt.Length!=next.Adt.Length || !device.Ast.SequenceEqual(next.Ast)
                || !device.Cot.SequenceEqual(next.Cot))return null;
            int pos=-1;
            for(int i=2;i<device.Adt.Length;i+=2)
            {
                if(device.Adt[i]==next.Adt[i] && device.Adt[i+1]==next.Adt[i+1])continue;
                if(pos>=0)return null;
                pos=i;
            }
            if(pos<0)return null;
            int old=(device.Adt[pos]<<8)|device.Adt[pos+1], value=(next.Adt[pos]<<8)|next.Adt[pos+1];
            string affected=String.Join(", ",device.Links.Where(p=>p.Value.Contains(old)).Select(p=>"CO "+p.Key));
            return BindingTables.Ga(old)+" → "+BindingTables.Ga(value)+"\r\n影响对象    "+affected;
        }

        private bool CanTransfer(BindingTables next)
        {
            if(sending || device==null || String.IsNullOrEmpty(expected) || model.Draft.Count>0
                || !model.VerifiedSource || device.Cot.Length!=next.Cot.Length || Pack(device).SequenceEqual(Pack(next)))return false;
            for(int i=0;i<device.Cot.Length;i++)
            {
                if(device.Cot[i]==next.Cot[i])continue;
                if(i<2 || i%2!=0 || (device.Cot[i]^next.Cot[i])!=4 || (device.Cot[i]&0xfb)==0)return false;
            }
            return true;
        }

        private void StartReplacement()
        {
            var next=BindingTables.Compile(model,draft);
            if(!CanTransfer(next))return;
            string change=SingleReplacement(next);
            bool one=change!=null;
            if(!one)
            {
                var items=device.Links.Keys.Union(next.Links.Keys).OrderBy(n=>n)
                    .Where(n=>BindingTables.Display(device.Links,n)!=BindingTables.Display(next.Links,n))
                    .Select(n=>"CO "+n+"   "+BindingTables.Display(device.Links,n)+" → "+BindingTables.Display(next.Links,n)).ToList();
                change="更改 "+items.Count+" 个对象的绑定。更新时组通信可能短暂停止。\r\n"+
                    String.Join("\r\n",items.Take(8))+(items.Count>8?"\r\n其余变更请在草稿列核对。":"");
            }
            if(MessageBox.Show(this,"PIR 1.1.1  ·  组地址下载\r\n\r\n"+change+
                "\r\n\r\n请确认使用独立台架，地址不会触发其他设备。将备份并回读三张表。物理地址与 ETS 工程不变。继续？",
                "确认组地址下载",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            var prefix=ParameterTransfer.NewPrefix("group");
            var bytes=Pack(next);
            File.WriteAllBytes(prefix+".base.tables",Pack(device));
            File.WriteAllBytes(prefix+".target.tables",bytes);
            File.WriteAllText(prefix+".expected",expected,new System.Text.UTF8Encoding(false));
            var startInfo=new ProcessStartInfo(java,"-cp \""+cp+"\" PirBindings "+(one?"replace":"bindings")+" \""+prefix+"\"")
                {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            sending=true; Controls[0].Enabled=false; status.Text="正在核对设备身份和三张表…";
            var worker=new BackgroundWorker{WorkerReportsProgress=true};
            bool started=false, timing=false;
            worker.DoWork+=delegate(object s,DoWorkEventArgs e){
                using(var log=new StreamWriter(prefix+".log"))
                using(var proc=Process.Start(startInfo))
                {
                    var errors=proc.StandardError.ReadToEndAsync();
                    log.AutoFlush=true;
                    for(;;)
                    {
                        var task=proc.StandardOutput.ReadLineAsync();
                        if(!task.Wait(140000)){proc.Kill();throw new TimeoutException("设备操作超时。");}
                        string line=task.Result;if(line==null)break;
                        log.WriteLine(line);
                        if(line.Contains(" WRITE_GA ") || line.Contains(" TABLE_WRITE ")){started=true;worker.ReportProgress(0,"正在更新绑定并回读表数据…");}
                        if(line.Contains(" LISTEN "))worker.ReportProgress(0,"三张表回读一致，等待连续两次运行状态上报…");
                        if(line.Contains(" TIMING_OK "))timing=true;
                    }
                    proc.WaitForExit();log.Write(errors.Result);e.Result=proc.ExitCode==0;
                }
            };
            worker.ProgressChanged+=delegate(object s,ProgressChangedEventArgs e){ status.Text=(string)e.UserState; };
            worker.RunWorkerCompleted+=delegate(object s,RunWorkerCompletedEventArgs e){
                worker.Dispose();sending=false;Controls[0].Enabled=true;
                bool success=e.Error==null && (bool)e.Result;
                if(started){ Touched=true;VerifiedTables=null;VerifiedProfile=null;expected=null; }
                try
                {
                    if(started && File.Exists(prefix+".identity") && File.Exists(prefix+".result.tables")
                        && File.ReadAllBytes(prefix+".result.tables").SequenceEqual(bytes))
                    {
                        VerifiedProfile=File.ReadAllText(prefix+".identity");
                        VerifiedTables=bytes;expected=VerifiedProfile;device=next;dirty=false;
                        RefreshGrid();
                        status.ForeColor=success?accent:Color.Firebrick;
                        status.Text=!success?"表已回读一致，但运行状态报文未通过验证，请复核。":
                            timing?"绑定下载成功，三张表和上报周期均已验证。":"绑定下载成功，三张表已核对。未执行报文计时。";
                    }
                    else
                    {
                        send.Enabled=false;
                        status.ForeColor=Color.Firebrick;
                        status.Text=started?"未确认换址结果，请关闭窗口后完整读取。":"设备或基线检查未通过，请重新完整读取。";
                    }
                }
                catch(Exception ex){status.Text=ex.Message;send.Enabled=false;}
            };
            worker.RunWorkerAsync();
        }
    }
}
