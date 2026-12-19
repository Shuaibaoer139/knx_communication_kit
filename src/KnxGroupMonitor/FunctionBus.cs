using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace KnxGroupMonitor
{
    internal sealed partial class ParameterEditor
    {
        internal Func<string,string> GroupTransport {get;set;}
        private bool ReadyForGroup(){
            var co=SelectedCo;
            return !busy && interfaceOk && (HasSession?debugging.Ready:GroupTransport!=null) && coBindings!=null && co!=null && gaChoice.SelectedIndex>=0 &&
                !String.IsNullOrWhiteSpace(co.Dpt) && (co.Flags&4)!=0 &&
                gaDraft.Text==BindingTables.Display(coBindings.Current,co.Number);
        }
        private void RefreshIo(){
            debugToggle.Enabled=!busy && !advanced && interfaceOk && (!HasSession || !debugging.Closing);
            bool ready=ReadyForGroup();
            bool linked=!busy && coBindings!=null && SelectedCo!=null && gaChoice.SelectedIndex>=0 &&
                    gaDraft.Text==BindingTables.Display(coBindings.Current,SelectedCo.Number);
            sendingLabel.Text=gaChoice.Items.Count==0?"发送地址    未绑定":"发送地址    "+gaChoice.Items[0];
            makeSending.Text="设为发送地址"+(linked?"    "+gaChoice.Text:"");
            unlinkAddress.Text="解除关联"+(linked?"    "+gaChoice.Text:"");
            hints.SetToolTip(gaChoice,sendingLabel.Text+"。下拉选择本次测试目标。");
            hints.SetToolTip(linkMenu,sendingLabel.Text+"。可调整主发地址或解除关联。");
            makeSending.Enabled=linked && gaChoice.SelectedIndex>0;
            unlinkAddress.Enabled=linked;
            bool writable=ready && (SelectedCo.Flags&16)!=0;
            busValue.Enabled=writable;
            readCo.Enabled=ready && (SelectedCo.Flags&8)!=0;
            writeCo.Enabled=writable && !String.IsNullOrWhiteSpace(busValue.Text);
            writeCo.BackColor=writeCo.Enabled?accent:Color.FromArgb(224,231,235);
            hints.SetToolTip(readCo,!connected?"点击 Open 连接总线":readCo.Enabled?"发送组读取，等待响应":"需先绑定，并启用对象读取标志");
            hints.SetToolTip(writeCo,!connected?"点击 Open 连接总线":writeCo.Enabled?"向所选组地址发送写报文":"需绑定、启用写标志并填写值");
        }
        private void SendCo(bool write){
            if(!ReadyForGroup() || !(write?writeCo.Enabled:readCo.Enabled))return;
            var co=SelectedCo;
            string ga=gaChoice.Text,value=write?busValue.Text.Trim():"";
            if(value.IndexOfAny(new[]{'\r','\n','|'})>=0 || value.Length>128){
                coNote.Text="发送值格式不合法。";return;
            }
            string line=(write?"WRITE":"READ")+"|"+ga+"|"+co.Dpt+"|"+value;
            if(!write){
                string source=Model.Project==null?null:Model.Project.Address;
                if(!String.IsNullOrEmpty(source) && System.Text.RegularExpressions.Regex.IsMatch(source,@"^\d+\.\d+\.\d+$"))
                    line+=gaChoice.Items[0]+"|"+source;
            }
            var transport=GroupTransport;
            if(HasSession)transport=debugging.Exchange;
            SetBusy(true,"正在"+(write?"写入 ":"读取 ")+ga+"   ·   DPT "+co.Dpt);
            coNote.Text=write?"正在发送写报文…":"等待组地址响应…";
            var worker=new BackgroundWorker();
            worker.DoWork+=delegate(object s,DoWorkEventArgs e){e.Result=transport(line);};
            Action<RunWorkerCompletedEventArgs> complete=delegate(RunWorkerCompletedEventArgs e){
                worker.Dispose();if(IsDisposed)return;
                string reply=e.Error==null?(string)e.Result:"";
                var fields=reply.Split(new[]{'|'},3);
                string message;
                bool ok=false;
                if(e.Error!=null)message=e.Error.Message;
                else if(fields.Length<3 || fields[0]!="RESULT")message="未取得有效通信结果。";
                else if(!write && fields[1]=="READ"){message="请求 "+ga+"    响应 "+fields[2];ok=true;}
                else if(write && fields[1]=="WRITE"){message="已发送    "+ga+" = "+value+"    数据 "+fields[2];ok=true;}
                else if(fields[1]=="USB")message=KitUsbChoice.Describe(fields.Length>2?"KNX_USB_"+fields[2]:"");
                else if(fields[1]=="TIMEOUT")message=write?"接口超时，写入结果未知。":"组读取超时，没有收到响应。";
                else if(fields[1]=="INVALID")message="数据类型或数值不支持。"+fields[2];
                else message="通信未确认。"+fields.Last();
                SetBusy(false,message);RefreshIo();
                coNote.Text=message;coNote.ForeColor=ok?accent:Color.Firebrick;
                hints.SetToolTip(coNote,message);
            };
            worker.RunWorkerCompleted+=delegate(object s,RunWorkerCompletedEventArgs e){
                if(IsDisposed || Disposing){worker.Dispose();return;}
                if(InvokeRequired)BeginInvoke(complete,e);
                else complete(e);
            };
            worker.RunWorkerAsync();
        }
    }
}
