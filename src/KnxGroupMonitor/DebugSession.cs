using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace KnxGroupMonitor
{
    internal static class KitUsbChoice
    {
        internal const string Variable="KNX_KIT_USB";
        internal static string Describe(string code){
            if(code.Contains("KNX_USB_NONE"))return "未检测到 KNX USB，请接入 GVS 或 LHT 后点击 Open。";
            if(code.Contains("KNX_USB_BOTH"))return "同时检测到 GVS 和 LHT，请点击 Open 选择线路。";
            if(code.Contains("KNX_USB_MULTIPLE"))return "检测到多个接口，请仅保留目标接口或在 usbDevice 指定序列号。";
            if(code.Contains("KNX_USB_UNSUPPORTED"))return "未找到支持的接口，请接入 GVS 或 LHT。";
            if(code.Contains("KNX_USB_NOT_FOUND"))return "未找到指定接口，请核对 usbDevice 或改为 auto。";
            return "无法打开 KNX USB，请检查接口是否被 ETS 或其他程序占用。";
        }
        internal static string Summary(string issue){
            if(issue.StartsWith("未检测到"))return "未检测到 USB";
            if(issue.StartsWith("未找到"))return "接口不匹配";
            if(issue.Contains("同时检测到") || issue.Contains("多个接口"))return "多个接口";
            return issue.Contains("已断开")?"连接已断开":"打开失败";
        }
    }

    internal sealed class GroupSample
    {
        internal DateTime Time;
        internal int Address;
        internal string Source,Flow,Service,Payload,Type,Value,Objects;
        internal string Individual;
        internal string Destination {get{return Individual??BindingTables.Ga(Address);}}
        internal static GroupSample Parse(string line){
            string[] fields=line.Split('|');long ms;
            bool device=fields[0]=="DEVICE_FRAME";
            if(fields.Length!=7 || (!device && fields[0]!="FRAME") || !Int64.TryParse(fields[1],out ms) ||
               ms<0 || ms>253402300799999L || fields[6].Length>1024)return null;
            try{
                return new GroupSample{Time=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddMilliseconds(ms).ToLocalTime(),
                    Flow=fields[2],Service=fields[3],Source=fields[4],
                    Address=device?-1:BindingTables.ParseGa(fields[5]),Payload=fields[6],Individual=device?fields[5]:null,
                    Value=device?fields[3]:null};
            }catch(Exception){return null;}
        }
        internal void Describe(string dpt,string objects){
            Type=dpt??"";Objects=objects??"";
            if(Service=="READ"){Value="—";return;}
            if(Type=="" || Service=="OTHER"){Value="未解码";return;}
            int length=Payload.Split(' ').Length;
            var main=Type.Split('.')[0];
            int expected=main=="1" || main=="2" || main=="3"?2:
                main=="5" || main=="6" || main=="17" || main=="18" || main=="20"?3:
                main=="7" || main=="8" || main=="9"?4:0;
            if(expected>0 && length!=expected){Value="长度不符";return;}
            Value=DptDecoder.Decode(Type,Payload);
        }
        internal string Operation{
            get{
                string service=Individual!=null?"管理":Service=="READ"?"读":Service=="RESPONSE"?"响应":Service=="WRITE"?"写":"其他";
                return (Flow=="RX"?"接收":Flow=="TX"?"发送":"未确认")+" · "+service;
            }
        }
    }

    // Only one operation may be pending. A lost response closes this channel before another request.
    internal sealed class DebugSession : IDisposable
    {
        readonly object gate=new object();
        readonly Process child;
        readonly ConcurrentQueue<GroupSample> incoming=new ConcurrentQueue<GroupSample>();
        readonly Stopwatch clock=Stopwatch.StartNew();
        TaskCompletionSource<string> pending;
        int dropped;
        volatile bool ready,closing,ended;
        volatile string issue;
        internal volatile string AdapterId;
        internal volatile string ReadProgress;
        internal volatile string Model="USB";
        internal volatile bool Both;
        internal readonly string Selector;
        internal string PinnedSelector {get{
            return String.Equals(Selector,"auto",StringComparison.OrdinalIgnoreCase) && AdapterId!=null?AdapterId:Selector;
        }}
        internal bool Ready {get{return ready && !closing && !ended;}}
        internal bool Closing {get{return closing;}}
        internal bool Ended {get{return ended;}}
        internal string Issue {get{return issue;}}
        internal int Dropped {get{return dropped;}}
        internal bool Next(out GroupSample sample){return incoming.TryDequeue(out sample);}
        internal DebugSession(string java,string cp,string selector="auto"){
            Selector=String.IsNullOrWhiteSpace(selector)?"auto":selector.Trim();
            var setup=new ProcessStartInfo(java,"-cp \""+cp+"\" WorkspaceMonitor"){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,
                RedirectStandardInput=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
            };
            setup.EnvironmentVariables[KitUsbChoice.Variable]=Selector;
            child=new Process{StartInfo=setup};
            try{
                child.Start();
                var error=child.StandardError.ReadToEndAsync();
                var thread=new Thread(()=>Receive(error)){IsBackground=true,Name="KNX group monitor"};
                thread.Start();
            }catch{child.Dispose();throw;}
        }
        void Receive(Task<string> errors){
            try{
                string line;
                while((line=child.StandardOutput.ReadLine())!=null){
                    if(line.StartsWith("USB|SELECTED|")){
                        var fields=line.Split('|');
                        if(fields.Length==4){AdapterId=fields[2];Model=fields[3];}
                        continue;
                    }
                    if(line=="MONITOR|READY"){ready=true;continue;}
                    if(line=="MONITOR|CLOSED"){
                        if(!closing)issue="USB 连接已断开，请检查接口后重新启动调试。";
                        Stop();continue;
                    }
                    if(line.StartsWith("FRAME|",StringComparison.Ordinal)){
                        var sample=GroupSample.Parse(line);
                        if(sample!=null){
                            incoming.Enqueue(sample);
                            GroupSample lost;
                            if(incoming.Count>4000 && incoming.TryDequeue(out lost))Interlocked.Increment(ref dropped);
                        }
                        continue;
                    }
                    if(line.StartsWith("READING|",StringComparison.Ordinal)){
                        var values=line.Split('|');int i;
                        if(values.Length==4 && Int32.TryParse(values[1],out i) && i>0 && i<=4)
                            ReadProgress="读取"+new[]{"","组地址表","关联表","通信对象表","参数区"}[i]+"    "+values[2]+" / "+values[3]+" 字节";
                        continue;
                    }
                    if(line.StartsWith("RESULT|",StringComparison.Ordinal)){
                        lock(gate){
                            if(pending!=null){pending.TrySetResult(line);pending=null;}
                            else if(line.StartsWith("RESULT|USB|")){
                                Both=line=="RESULT|USB|BOTH";
                                issue=KitUsbChoice.Describe("KNX_USB_"+line.Substring(11));
                            }else issue=Model+"  "+KitUsbChoice.Describe("")+" "+line.Substring(7);
                        }
                    }
                }
                child.WaitForExit();
                if(!closing && issue==null)issue="监控进程退出，请检查接口。";
                if(errors.IsCompleted && !errors.IsFaulted && errors.Result.Contains("ClassNotFoundException"))
                    issue="监控组件不完整，请重新构建。";
            }catch(Exception ex){if(!closing)issue=ex.Message;}
            finally{
                lock(gate){
                    ready=false;
                    if(pending!=null){pending.TrySetResult("RESULT|ERROR|连接中断");pending=null;}
                    ended=true;
                }
                child.Dispose();
            }
        }
        void WriteLine(string value){
            var bytes=Encoding.UTF8.GetBytes(value+"\n");
            child.StandardInput.BaseStream.Write(bytes,0,bytes.Length);
            child.StandardInput.BaseStream.Flush();
        }
        internal string Exchange(string line){return Exchange(line,15000);}
        internal string Exchange(string line,int timeout){
            TaskCompletionSource<string> action;
            lock(gate){
                if(!Ready || pending!=null)throw new InvalidOperationException("调试接口未就绪或正忙。");
                pending=action=new TaskCompletionSource<string>();
                try{WriteLine(line);}catch{pending=null;Stop();throw;}
            }
            if(action.Task.Wait(timeout))return action.Task.Result;
            issue="接口等待超时，已断开连接。";Stop();
            return "RESULT|TIMEOUT|";
        }
        internal void CheckStartup(){
            if(!ready && !closing && !ended && clock.Elapsed.TotalSeconds>18){
                issue="启动等待超时，已停止调试。";Stop();
            }
        }
        internal void Stop(){
            lock(gate){
                if(ended||closing)return;
                closing=true;
                try{WriteLine("QUIT");child.StandardInput.Close();}catch(Exception){}
                ThreadPool.QueueUserWorkItem(delegate{
                    try{if(!child.WaitForExit(3000))child.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
                });
            }
        }
        public void Dispose(){Stop();}
    }
}
