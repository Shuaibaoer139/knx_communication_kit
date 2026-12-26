using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Collections.Generic;

namespace KnxGroupMonitor
{
    internal sealed partial class ParameterEditor
    {
        DemoProduct queuedDemo;
        void ShowDemoPlans(DemoProduct product,string usb){
            using(var w=new DemoWindow(java,cp,address,configuredTool,usb,product))w.ShowDialog(this);
        }
        bool ProjectDownload {
            get{return App!=null && (Eligible && Model.VerifiedSource || interfaceOk && Model.MergedLayout(App) ||
                (interfaceOk && address=="1.1.1" && Model.IsDimmer &&
                 (Model.Project==null || String.IsNullOrEmpty(Model.Project.Address) || Model.Project.Address==address)));}
        }
        string mergedAddress;
        string CurrentMergedAddress {
            get {
                if(Model.Project!=null && !String.IsNullOrEmpty(Model.Project.Address))return Model.Project.Address;
                return mergedAddress??address;
            }
        }
        bool ChooseMergedTarget(string text,bool partial){
            string value=text.Trim();
            if(!SystemBDefinition.ValidTarget(value,configuredTool)){
                status.Text="请输入有效的目标物理地址，例如 1.1.2，不能与接口地址相同。";return false;
            }
            if(Model.Project!=null && !String.IsNullOrEmpty(Model.Project.Address) && Model.Project.Address!=value){
                status.Text="目标与工程实例地址不一致。";return false;
            }
            if(partial && (Model.MergedIdentity==null || !Model.MergedIdentity.StartsWith(value+"|"))){
                status.Text="此目标缺少已确认的配置，请先完整读取设备或使用全部下载。";return false;
            }
            mergedAddress=value;
            if(instance.SelectedIndex==0 && !Object.Equals(instance.Items[0],"产品默认配置 · 目标 "+value)){
                loadingInstance=true;
                try{instance.Items[0]="产品默认配置 · 目标 "+value;}finally{loadingInstance=false;}
            }
            return true;
        }
        bool? queuedCommission;
        bool queuedCancel;
        string commissionPrefix;
        bool reopenMonitor;
        string commissionUsb;
        bool Commissioning {get{return commissionPrefix!=null || queuedCommission.HasValue;}}
        bool FromDatabase {get{return Model.Downloaded==null && !(Full && tables!=null) && (Model.Project==null || Model.Project.Store==null);}}
        const string NeedsBaseline="还没有可核对的下载记录。请先全部下载，或在「···」中完整读取设备，再进行部分下载。";
        void StartCommission(bool partial){
            if(busy || Commissioning || !ProjectDownload)return;
            if(coBindings!=null && coBindings.Hidden(false).Length!=0){
                status.Text="请先核对已隐藏的通信对象和绑定。";ReviewHidden();return;
            }
            if(partial && FromDatabase && !Model.IsDimmer){status.Text=NeedsBaseline;return;}
            string sourceText=Model.Downloaded!=null?"上次下载配置与当前草稿":Full && tables!=null?"本次已核对的配置与当前草稿":FromDatabase?
                "产品默认值、当前参数和绑定。将覆盖设备上的原配置。":"ETS 下载记录与当前草稿";
            sourceText+=verifyDownload?"    ·    下载后回读校验":"    ·    仅状态和 CRC 确认";
            string body="PIR  1.1.1    ·    0337 / 0081 / 00\r\n"+sourceText+
                "\r\n参数更改 "+Model.Draft.Count+" 项    ·    "+(Model.StagedLinks==null?"无本地绑定方案":"使用本地绑定方案")+
                (partial?"\r\n\r\n核对设备校验记录，只写变化的块，不修改地址。":
                "\r\n\r\n匹配时自动确认编程模式。若 1.1.1 没有响应，请按目标 PIR 的编程键。核对通过后会将该设备改为 1.1.1 并继续下载。")+
                "\r\n\r\n请确认线路只接这台测试 PIR，且可用 ETS 恢复。设备序列号全为 FF，无法区分两台同型号设备。下载不备份旧配置。开始写入后不能取消，请保持供电。";
            if(Model.MergedLayout(App)){
                if(!ChooseMergedTarget(CurrentMergedAddress,partial))return;
                string selected;
                try{
                    var candidate=CompileCommission(partial);
                    selected=LoadRecipe.Select(candidate,partial);
                    App.Recipe.Commands(App,candidate,partial);
                }catch(Exception ex){status.Text=ex.GetBaseException().Message;return;}
                body=App.Name+"    ·    "+App.Id+"    ·    目标 "+CurrentMergedAddress+"\r\n"+
                    "本次流程："+LoadRecipe.Label(selected)+(selected=="none"?"，仅核对设备，不写入或重启。":"，不会改址、配对或改写出厂信息。")+"\r\n"+
                    (partial?"先比对上次设备身份和四段校验记录。":"全部下载会覆盖原配置和绑定，请确认目标及可恢复性。")+
                    (verifyDownload?"下载后逐字节回读。":"下载后检查运行状态和 CRC。");
            }else if(Model.IsDimmer){
                if(partial && Model.Downloaded==null){status.Text="请先在本窗口完成一次全部下载，再使用部分下载。";return;}
                var channelCount=Model.Fields.FirstOrDefault(x=>x.Visible && x.Definition.Key=="P-409");
                string channels=Model.CombinedDimmer && channelCount!=null && channelCount.Value=="3"?"八路":"四路";
                body=channels+" 1–10 V 调光器    ·    0337 / F023 / "+(Model.CombinedDimmer?"02":"01")+"    ·    目标 1.1.1\r\n"+
                    "参数 "+(Model.CombinedDimmer?547:275)+" 字节    ·    "+Model.Objects.Count+" 个当前对象    ·    "+Model.Draft.Count+" 项修改\r\n"+
                    (partial?"核对上次下载的四段校验记录，仅更新变化部分。":"全部下载将替换现场配置和绑定，先核对身份和编程状态。")+
                    (verifyDownload?"下载后逐字节校验。":"检查加载状态、运行状态和 CRC。")+
                    "\r\n仅用于独立台架验证。请确认只有这台设备且可恢复，下载不会分配或修改物理地址。";
            }
            if(MessageBox.Show(this,body,partial?"确认部分下载":"确认全部下载",MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            BeginCommission(partial);
        }
        void BeginCommission(bool partial){
            if(busy || Commissioning || !ProjectDownload)return;
            if(partial && FromDatabase){status.Text=NeedsBaseline;return;}
            reopenMonitor=HasSession && connected;
            commissionUsb=HasSession?debugging.PinnedSelector:configuredUsb;
            if(HasSession){
                queuedCommission=partial;
                debugging.Stop();
                SetBusy(true,"正在释放通信接口，准备下载…");return;
            }
            RunCommission(partial);
        }
        private string monitorResult;
        private void EndCommission(string message){
            bool resume=reopenMonitor;
            reopenMonitor=false;
            SetBusy(false,message);FilterFrames();
            if(resume && !IsDisposed && !HasSession){
                monitorResult=message;
                OpenMonitor(commissionUsb);
                if(HasSession)status.Text=message+"    正在恢复监听…";
                else{status.Text=message+"    "+status.Text;monitorResult=null;}
            }
        }
        void ResumeAfterRelease(){
            if(queuedDemo!=null){
                var product=queuedDemo;queuedDemo=null;
                try{if(lastDebugError==null)ShowDemoPlans(product,commissionUsb);}
                finally{EndCommission(lastDebugError??"已返回工程，草稿保持不变。");}
                return;
            }
            if(!queuedCommission.HasValue)return;
            bool? partial=queuedCancel?(bool?)null:queuedCommission.Value;queuedCancel=false;
            queuedCommission=null;
            if(!partial.HasValue){EndCommission("已取消下载。");return;}
            if(lastDebugError!=null){
                EndCommission("通信异常，已取消下载。");return;
            }
            RunCommission(partial.Value);
        }
        void CancelCommission(){
            try{
                if(queuedCommission.HasValue){
                    queuedCancel=true;downloadMenu.Enabled=false;status.Text="正在取消并恢复监听…";return;
                }
                if(commissionPrefix==null || writing)return;
                File.WriteAllText(commissionPrefix+".cancel","cancel");
                downloadMenu.Enabled=false;RunProgress("正在取消，请保持供电");
            }catch(Exception e){status.Text=e.Message;}
        }
        static string CommissionError(string error){
            if(error.Contains("PROCEDURE"))return "设备加载流程与本次配置不匹配，已停止。";
            if(error.Contains("MODE_ACTIVE"))return "请退出目标设备的编程模式后重试。";
            if(error.Contains("F023"))return "调光器配置或设备布局不符，请核对 F023 应用版本和日志。";
            if(error.Contains("DISCONNECT_UNCONFIRMED") || error.Contains("DISCONNECT_NEGATIVE"))return "GVS 未确认断开管理连接，已停止。请核对设备状态和日志。";
            if(error.Contains("READ_TIMEOUT_PROFILE"))return "1.1.1 设备身份复核超时，已重试一次，未写入应用。";
            if(error.Contains("READ_TIMEOUT_MODE"))return "读取编程状态超时，已重试一次，请核对设备。";
            if(error.Contains("KNXTimeoutException") || error.Contains("KNXDisconnectException"))return "等待设备响应超时或通信中断，请核对总线与设备。";
            if(error.Contains("PEI_PRESENT"))return "设备的 PEI 对象 5 与已验证的 PIR 配置不符，已停止。";
            if(error.Contains("MULTIPLE_PROGRAMMING"))return "多台设备处于编程模式，已停止。";
            if(error.Contains("TARGET_OCCUPIED"))return "目标地址 1.1.1 已占用，未改址。";
            if(error.Contains("KNX_USB_"))return KitUsbChoice.Describe(error);
            if(error.Contains("PROGRAM_EXIT_FAILED") || error.Contains("PROGRAM_STILL_ACTIVE"))return "退出编程模式未确认，请核对设备。";
            if(error.Contains("PROGRAM_NOT_CONFIRMED") || error.Contains("KEY_CHANGED") || error.Contains("PROGRAM_ALREADY_ON"))return "编程状态或目标已变化，已停止。";
            if(error.Contains("WRONG_TARGET") || error.Contains("PROFILE_MISMATCH") || error.Contains("LAYOUT"))return "设备身份、地址或布局不匹配，未继续下载。";
            if(error.Contains("KEY_TIMEOUT"))return "等待编程键超时，已停止。";
            if(error.Contains("CancellationException"))return "下载已取消。";
            if(error.Contains("FINAL_MISMATCH"))return "重启后的配置与目标不一致，请核对设备。";
            if(error.Contains("STALE_MCB") || error.Contains("STALE_WRITE"))return "设备与本地记录不一致，部分下载已停止。请先手动读取，或确认后使用全部下载。";
            if(error.Contains("COT_LINK_MISMATCH"))return "工程通信对象与组地址绑定不一致，已停止。";
            if(error.Contains("STALE"))return "基线已变化，请重新读取设备。";
            return "未确认下载结果，请保留日志并检查设备。";
        }
        ApplicationImage CompileCommission(bool partial){
            if(Model.MergedLayout(App))return Model.MergedImage(App,partial);
            if(Model.IsDimmer)return Model.DimmerImage(App,partial);
            // Never fetch a full image implicitly. The ETS record contains PAR and COT only.
            if(Full && tables!=null)return ApplicationImage.Compose(App,sample,tables,false);
            if(Model.Downloaded!=null)return ApplicationImage.Compose(App,Model.Downloaded.Parameters,Model.Downloaded.Tables,false);
            if(FromDatabase){
                if(partial)throw new InvalidDataException(NeedsBaseline);
                return ApplicationImage.FromProduct(App);
            }
            var m=Model;
            var project=m.Project;
            if(project==null || project.Address!="1.1.1" || project.ParamImage==null ||
               project.ParamImage.Length==0 || project.ParamImage.Length>4096 || project.CotImage==null ||
               project.CotImage.Length!=554)
                throw new InvalidDataException("缺少完整配置，请先载入 1.1.1 的 ETS 下载记录或手动读取设备。");
            var par=Enumerable.Repeat((byte)255,4096).ToArray();
            Buffer.BlockCopy(project.ParamImage,0,par,0,project.ParamImage.Length);
            var draft=new Dictionary<string,string>(m.Draft);
            var staged=m.StagedLinks;
            byte[] baseline;
            try{
                m.Draft.Clear();m.StagedLinks=null;m.Recalculate(par);
                var issues=new List<string>();
                var links=m.ProjectBindings(issues);
                if(issues.Count!=0)throw new InvalidDataException(issues[0]);
                var t=BindingTables.Compile(m,links);
                if(!project.CotImage.SequenceEqual(t.Cot))
                    throw new InvalidDataException("工程的对象表与下载记录不一致，请先核对工程。");
                baseline=t.Adt.Concat(t.Ast).Concat(t.Cot).ToArray();
            }finally{
                foreach(var pair in draft)m.Draft[pair.Key]=pair.Value;
                m.StagedLinks=staged;m.Recalculate(null);
            }
            try{return ApplicationImage.Compose(App,par,baseline,true);}
            finally{m.Recalculate(null);}
        }

        bool writing;
        readonly Stopwatch commissionClock=new Stopwatch();
        readonly Timer commissionTimer=new Timer{Interval=500};
        string commissionStage;
        void ShowCommissionProgress(){
            if(commissionPrefix==null)return;
            string time=commissionClock.Elapsed.ToString(@"mm\:ss");
            projectFile.Text=commissionStage;
            connectionState.Text="●  下载中  "+time;
            status.Text=commissionStage+"    ·    已用时 "+time;
        }
        void RunProgress(string stage){
            commissionStage=stage;
            ShowCommissionProgress();
        }
        void RunCommission(bool partial){
            string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"application-logs");
            try{Directory.CreateDirectory(folder);}
            catch(Exception ex){EndCommission(ex.Message);return;}
            string prefix=Path.Combine(folder,DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,6));
            ApplicationImage image;
            string flowLabel=null;
            try{
                image=CompileCommission(partial);
                if(partial && Model.MergedLayout(App) && String.IsNullOrEmpty(Model.MergedIdentity))
                    throw new InvalidDataException("请先对本设备执行全部下载。");
                if(partial)image.Original.Save(Path.Combine(prefix+".plan","expected"));
                if(partial && Model.MergedLayout(App))File.WriteAllText(Path.Combine(prefix+".plan","expected","identity.txt"),Model.MergedIdentity);
                string procedure=Model.MergedLayout(App)?App.Recipe.Commands(App,image,partial):null;
                if(procedure!=null)flowLabel=LoadRecipe.Label(LoadRecipe.Select(image,partial));
                image.Save(Path.Combine(prefix+".plan","target"));
                if(procedure!=null)File.WriteAllText(Path.Combine(prefix+".plan","procedure.txt"),procedure,new UTF8Encoding(false));
            }catch(Exception ex){EndCommission(ex.GetBaseException().Message);return;}
            commissionPrefix=prefix;writing=false;
            bool verify=verifyDownload;
            bool dimmer=Model.IsDimmer,merged=Model.MergedLayout(App);
            string target=merged?CurrentMergedAddress:"1.1.1";
            if(merged && !ChooseMergedTarget(target,partial)){EndCommission(status.Text);return;}
            lastDebugError=null;debugScope.SelectedIndex=3;FilterFrames();
            SetBusy(true,"正在连接接口…");
            commissionClock.Restart();commissionTimer.Start();
            RunProgress((partial?"部分下载":"全部下载")+"  ·  正在连接 USB");
            var worker=new BackgroundWorker{WorkerReportsProgress=true};
            string error=null,verifiedProfile=null;bool moved=false,started=false,done=false,unchanged=false,modePending=false;
            worker.DoWork+=delegate(object sender,DoWorkEventArgs e){
                var psi=new ProcessStartInfo(java,"-cp \""+cp+"\" "+(merged?"MergedCommission ":"PirCommission ")+(dimmer?"f023-":"")+(partial?"partial":"full")+" "+target+" \""+prefix+"\""+(verify?" --verify":"")){
                    CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
                psi.EnvironmentVariables[KitUsbChoice.Variable]=commissionUsb;
                using(var log=new StreamWriter(prefix+".log",false,new UTF8Encoding(false)))
                using(var proc=Process.Start(psi)){
                    log.AutoFlush=true;
                    var errors=proc.StandardError.ReadToEndAsync();
                    string line;
                    while((line=proc.StandardOutput.ReadLine())!=null){
                        if(line.StartsWith("DEVICE_FRAME|") || line.StartsWith("FRAME|")){
                            var frame=GroupSample.Parse(line);
                            if(frame!=null)worker.ReportProgress(0,frame);
                            continue;
                        }
                        log.WriteLine(line);
                        if(line=="COMMISSION|COMMIT"){
                            bool go=(bool)Invoke(new Func<bool>(delegate{
                                if(File.Exists(prefix+".cancel"))return false;
                                writing=true;SyncWorkspaceHeader();RunProgress("正在准备写入，请保持供电");
                                return true;
                            }));
                            proc.StandardInput.WriteLine(go?"GO":"STOP");
                            proc.StandardInput.Close();
                        }
                        if(line.StartsWith("COMMISSION|ASSIGN|"))moved=true;
                        if(line=="COMMISSION|AUTO_ON")modePending=true;
                        if(line=="COMMISSION|MODE_OFF")modePending=false;
                        if(line.Contains(" EVENT "))started=true;
                        if(line.Contains(" NO_CHANGES_VERIFIED"))unchanged=true;
                        if(line.Contains(partial?" PARTIAL_DOWNLOAD_PASS":" FULL_RELOAD_PASS"))done=true;
                        string msg=CommissionStep(line);
                        if(msg!=null)worker.ReportProgress(0,msg);
                    }
                    proc.WaitForExit();log.Write(errors.Result);
                    if(!File.Exists(prefix+".cancel") && proc.ExitCode!=0 && error==null)error=CommissionError(errors.Result);
                    started=started || File.Exists(Path.Combine(prefix,"started"));
                    string receipt=Path.Combine(prefix,"finished");
                    if(!File.Exists(receipt) || proc.ExitCode!=0 || image==null || error!=null){
                        done=unchanged=false;
                    }else if(done || unchanged){
                        string expected=(done?(verify?"VERIFIED ":"COMMITTED "):"NO_CHANGE ")+ApplicationImage.Digest(image.Parameters)+" "+ApplicationImage.Digest(image.Tables);
                        if(File.ReadAllText(receipt).Trim()!=expected){
                            error="下载结果和目标摘要不一致。";done=unchanged=false;
                        }else if(verify || merged){
                            verifiedProfile=File.ReadAllText(Path.Combine(prefix,"verified.identity")).Trim();
                            if(!verifiedProfile.StartsWith(merged?target+"|07B0|008500B310|":"1.1.1|07B0|0337|0|")){
                                error="设备回读身份不符。";done=unchanged=false;
                            }
                        }
                    }
                }
            };
            worker.ProgressChanged+=delegate(object s,ProgressChangedEventArgs e){
                if(IsDisposed || commissionPrefix!=prefix)return;
                var frame=e.UserState as GroupSample;
                if(frame!=null){CaptureFrame(frame);if(communication && !frozen)FilterFrames();return;}
                if(!File.Exists(prefix+".cancel"))RunProgress((string)e.UserState);
            };
            worker.RunWorkerCompleted+=delegate(object s,RunWorkerCompletedEventArgs e){
                worker.Dispose();if(IsDisposed)return;
                commissionPrefix=null;commissionTimer.Stop();commissionClock.Stop();writing=false;projectFile.Text=source.Text;
                bool passed=e.Error==null && (done || unchanged);
                string message=passed?((unchanged?"无变化，未写入":(partial?"部分下载":"全部下载")+"完成")+
                    (verify?"，回读校验通过。":"，状态和 CRC 已确认。")):
                    e.Error!=null?e.Error.GetBaseException().Message:error??
                    (File.Exists(prefix+".cancel")?"已取消下载。":"下载未完成。");
                message+="    用时 "+commissionClock.Elapsed.ToString(@"mm\:ss");
                if(merged && passed && !unchanged)message="["+flowLabel+"]  "+message;
                if(moved)message+="    已尝试改址，请以回读结果为准。";
                if(modePending)message+="    请检查编程模式。";
                if(started && !passed)message+="    应用状态未确认。请检查设备，必要时用 ETS 恢复。";
                if(passed || started || moved){
                    Model.Downloaded=null;sample=null;profile=null;previous=null;tables=null;choice.SelectedIndex=-1;
                    if(merged)Model.MergedIdentity=passed?verifiedProfile:null;
                    if(passed){
                        if(verify && !dimmer && !merged){sample=image.Parameters;tables=image.Tables;profile=verifiedProfile;}
                        else Model.Downloaded=new ApplicationImage{Parameters=image.Parameters,Tables=image.Tables};
                        Model.Draft.Clear();Model.UndoSnapshot=null;
                    }
                }
                lastLog=prefix+".log";
                RebuildTree(false);EndCommission(message);
            };
            worker.RunWorkerAsync();
        }
        static string CommissionStep(string s){
            if(s.StartsWith("COMMISSION|PROCEDURE|"))return "自动选择加载流程 · "+LoadRecipe.Label(s.Split('|')[2]);
            if(s.StartsWith("COMMISSION|TARGET|"))return "正在核对 "+s.Split('|')[2]+" 的厂商、硬件、应用和存储布局";
            if(s=="COMMISSION|WAIT_KEY")return "请按目标 PIR 的编程键。正在等待唯一设备…";
            if(s=="COMMISSION|RELEASE_KEY")return "已有其他地址处于编程模式，请先退出，等待提示后重新按目标设备的编程键。";
            if(s=="COMMISSION|OCCUPIED_WAIT")return "1.1.1 身份不符，请核对地址并按目标 PIR 编程键。不会覆盖占用地址。";
            if(s=="COMMISSION|AUTO_ON")return "目标身份匹配，正在自动设置并核对编程模式…";
            if(s.StartsWith("COMMISSION|ASSIGN|"))return "已确认实体按键，正在分配 1.1.1 并回读…";
            if(s.StartsWith("COMMISSION|RETRY|"))return s.Contains("|MODE|")?"编程状态读取超时，正在重试一次":"设备身份复核超时，正在重试一次";
            if(s=="COMMISSION|MODE_OFF")return "已退出编程模式，正在复核目标";
            if(s=="COMMISSION|MATCH")return "设备与应用匹配，正在核对运行状态";
            if(s=="COMMISSION|CHECK")return "正在核对 1.1.1 的掩码、厂商、应用版本和存储布局";
            if(s=="COMMISSION|COMPARE")return "部分下载  ·  正在比对变化的字节和新增表项";
            if(s=="COMMISSION|CRC")return "部分下载  ·  正在核对参数和三张表的校验记录";
            if(s.StartsWith("COMMISSION|SEGMENTS|"))return "正在更新 "+s.Split('|')[2]+" 个存储段";
            if(s=="COMMISSION|PARTIAL_RESTART")return "部分下载已写入，正在等待应用启动";
            if(s=="COMMISSION|WAIT_READY")return "应用尚未就绪，稍后再次核对";
            if(s=="COMMISSION|RESTART")return "设备重启中，等待 9 秒后检查运行状态";
            if(s=="COMMISSION|VERIFY")return "正在逐字节回读校验";
            if(s=="COMMISSION|FINAL")return "正在确认应用运行状态和四段校验记录";
            if(s.StartsWith("COMMISSION|BLOCK|")){
                var f=s.Split('|');
                int i;
                if(f.Length==5 && Int32.TryParse(f[3],out i) && i>=1 && i<=4)
                    return (f[2]=="VERIFY"?"正在回读":"正在写入")+"  "+new[]{"","组地址表","关联表","通信对象表","参数"}[i]+"    "+f[4]+" B";
            }
            if(s.Contains(" EVENT ")){
                if(s.Contains(" event=4 "))return "正在卸载待更新的存储段";
                if(s.Contains(" event=2 "))return "正在核对写入后的段校验码";
                return "正在分配目标存储段";
            }
            return null;
        }
    }
}
