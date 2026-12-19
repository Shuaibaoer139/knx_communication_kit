using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace KnxGroupMonitor
{
    internal sealed class ParameterTransfer
    {
        internal string Prefix, Identity, Error;
        internal bool Started, UsbWarning, Checked, TimingRequested, TimingPassed;
        internal byte[] Result;
        internal byte[] Tables;
        private string phase="读取";

        internal static string NewPrefix(string operation)
        {
            string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"parameter-logs");
            Directory.CreateDirectory(folder);
            return Path.Combine(folder,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+operation+"-"+Guid.NewGuid().ToString("N").Substring(0,6));
        }
        private void Handle(string text,Action<string> progress)
        {
            if (text.Contains("verify write failed")) UsbWarning=true;
            if (text.Contains("KNX_USB_")) Error=KitUsbChoice.Describe(text);
            else if (text.Contains("PROFILE_") || text.Contains("BAD_IDENTITY") || text.Contains("TABLES_CHANGED")) Error="设备标识、应用、绑定或布局不匹配。";
            else if (text.Contains("BASELINE_CHANGED") || text.Contains("STALE")) Error="设备数据已变更，需重新读取。";
            else if (text.Contains("POSTCHECK_FAILED") || text.Contains("VERIFY_FAILED")) Error="写入后比对不一致。";
            else if (text.Contains("SHORT_READ")) Error="返回数据长度不完整。";
            else if (text.Contains("cycle not confirmed")) Error="参数已回读，报文周期尚未确认。";
            if (text=="PHASE AFTER") phase="写后复核";
            if (text.StartsWith("PROGRESS ")) progress(phase+"  "+text.Substring(9)+" / 4096 字节");
            if (text.StartsWith("WRITING ")) { Started=true; progress("写入差异，段内偏移 "+text.Split(' ')[1]); }
            if (text.StartsWith("VERIFIED ")) progress("局部回读一致，偏移 "+text.Split(' ')[1]);
            if (text=="COMPLETE 4096") progress("参数区 4096 字节核对完成。");
            if (text.StartsWith("LISTEN ")) { TimingRequested=true; progress("正在验证运行状态上报间隔…"); }
            if (text.Contains(" RX ")) progress(text.EndsWith("interval_ms=0") ? "收到首条上报。" : "收到上报，间隔 "+text.Substring(text.LastIndexOf('=')+1)+" ms");
            if (text.Contains(" PASS consecutive intervals")) TimingPassed=true;
        }

        internal bool Run(string java,string cp,ParameterPlan plan,string expected,Action<string> progress)
        {
            bool write=plan!=null;
            string mode=write?"apply":"read";
            Prefix=NewPrefix(write?"diff":"full");
            if(write)
            {
                if(!plan.Allowed || String.IsNullOrEmpty(expected)) throw new InvalidDataException("没有有效的下载计划。");
                File.WriteAllText(Prefix+".expected",expected,new UTF8Encoding(false));
                if(Tables==null) throw new InvalidDataException("缺少在线表基线。");
                File.WriteAllBytes(Prefix+".expected-tables",Tables);
                File.WriteAllBytes(Prefix+".base.bin",plan.Before);
                File.WriteAllBytes(Prefix+".target.bin",plan.After);
                File.WriteAllText(Prefix+".summary.txt",plan.Summary(),Encoding.UTF8);
            }
            var start=new ProcessStartInfo(java,"-cp \""+cp+"\" PirParameters "+mode+" \""+Prefix+"\"") {
                CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true
            };
            using(var log=new StreamWriter(Prefix+".log",false,new UTF8Encoding(false)))
            using(var process=new Process {StartInfo=start})
            {
                log.AutoFlush=true;
                process.Start();
                var errors=process.StandardError.ReadToEndAsync();
                for(;;)
                {
                    var next=process.StandardOutput.ReadLineAsync();
                    if(!next.Wait(145000))
                    {
                        if(!process.HasExited) process.Kill();
                        Error="通信中断，状态需重新读取。"; return false;
                    }
                    string line=next.Result;
                    if(line==null) break;
                    log.WriteLine(line); Handle(line,progress);
                }
                process.WaitForExit();
                foreach(var line in errors.Result.Split('\n')) { log.WriteLine(line); Handle(line.Trim(),progress); }
                if(File.Exists(Prefix+".result.bin"))
                {
                    byte[] data=File.ReadAllBytes(Prefix+".result.bin");
                    if(data.Length==4096 && (!write || data.SequenceEqual(plan.After)))
                    {
                        Identity=File.ReadAllText(Prefix+".identity").Trim();
                        Tables=File.ReadAllBytes(Prefix+".tables");
                        Result=data; Checked=true;
                    }
                }
                return process.ExitCode==0 && Checked && (!TimingRequested || TimingPassed);
            }
        }
    }
}
