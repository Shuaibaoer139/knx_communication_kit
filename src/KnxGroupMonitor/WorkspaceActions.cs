using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace KnxGroupMonitor
{
    internal sealed partial class ParameterEditor
    {
        private void ShowWorkspaceActions(Button sourceButton)
        {
            var menu=new ContextMenuStrip();
            bool selected=App!=null;
            if(coBindings!=null && coBindings.Hidden(false).Length>0)
                menu.Items.Add("核对隐藏对象的绑定…",null,delegate{ReviewHidden();});
            menu.Items.Add("保存本地工程…",null,delegate{ SaveWorkspace(); }).Enabled=selected;
            if(selected && Model.VerifiedSource)
                menu.Items.Add("参数内存与导出…",null,delegate{ShowMemory(null);});
            if(selected && Model.AppId==ChannelTemplate.ApplicationId)
                menu.Items.Add("通道模板与批量复制…",null,delegate{ ShowChannels(); }).Enabled=ChannelTemplate.Supported(Model);
            menu.Items.Add("批量设置同类参数…",null,delegate{ BatchEdit(); }).Enabled=selected && field!=null && field.Visible && !field.Locked;
            menu.Items.Add("撤销上次编辑",null,delegate{
                Model.RestoreDraft(Model.UndoSnapshot); Model.UndoSnapshot=null; RebuildTree(false);
                status.Text="已撤销上次编辑，未改动设备。";
            }).Enabled=selected && Model.UndoSnapshot!=null;
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(HasSession?"停止调试后可下载":"下载、卸载与恢复…",null,delegate { ShowDownload(); }).Enabled=!HasSession && selected && Eligible && Model.VerifiedSource;
            menu.Closed+=delegate {BeginInvoke(new Action(menu.Dispose));};
            menu.Show(sourceButton,new Point(0,sourceButton.Height));
        }
        internal void ShowMemory(string plan)
        {
            if(busy || Model==null || !Model.VerifiedSource)return;
            try{
                MemoryMap view=null;
                if(!String.IsNullOrEmpty(plan))view=MemoryMap.FromDirectory(App,sample,plan);
                else if(Full)view=new MemoryMap(App,sample,sample,sample,"本次设备读取","原始值");
                using(var window=new MemoryWindow(App,sample,view))window.ShowDialog(this);
            }catch(Exception ex){status.Text=ex.Message;}
            finally{RebuildTree(false);UpdateActions();}
        }
        internal void ShowChannels()
        {
            if(busy || !ChannelTemplate.Supported(Model))return;
            try{
                using(var form=new ChannelWindow(Model)){
                    if(form.ShowDialog(this)==DialogResult.OK)
                        status.Text="已应用通道模板。原有组地址保持不变，请复核隐藏对象的绑定。";
                }
            }catch(Exception ex){status.Text=ex.Message;}
            finally{RebuildTree(false);UpdateActions();}
        }

        private void ShowDownload()
        {
            if(busy || HasSession || !Eligible)return;
            using(var window=new ReloadWindow(App,Full?sample:null,Full?tables:null,java,cp))
            {
                window.ShowDialog(this);
                if(!window.Started)return;
                sample=null; tables=null; profile=null; previous=null;choice.SelectedIndex=-1;
                Model.UndoSnapshot=null;
                RebuildTree(false); UpdateActions();
                status.Text=window.Unloaded?"应用已卸载。请在工程工具 → 下载、卸载与恢复中选择备份恢复。":"应用管理已结束。请完整读取最新数据后再编辑。";
            }
        }

        private void SaveWorkspace()
        {
            if(App==null || busy)return;
            using(var dlg=new SaveFileDialog{Filter="KNX 本地工程|*.knxwork",DefaultExt="knxwork",FileName=App.Id+".knxwork"}){
                if(dlg.ShowDialog(this)!=DialogResult.OK)return;
                try {
                    PackageSummary.SaveWorkspace(dlg.FileName,App,Model.MergedLayout(App)?CurrentMergedAddress:address,Full?tables:null);
                    history.Remember(dlg.FileName,new[]{App.Mask+"/"+Model.Layout.Application});
                    UpdateSummary();status.Text="本地工程已保存    "+dlg.FileName;
                } catch(Exception e){status.Text="保存失败    "+e.Message;}
            }
        }

        private void BatchEdit()
        {
            if(busy || field==null || field.Locked || !field.Visible)return;
            FieldItem original=field;
            var opt=optionValue.SelectedItem as Option;
            string value;
            try{value=original.Type.Validate(original.Type.Options.Count>0 ? (opt==null?null:opt.Value):textValue.Text);}
            catch(Exception e){status.Text=e.Message;return;}
            var options=Model.Fields.Where(f=>f.Visible && !f.Locked && f.Definition.Type==original.Definition.Type
                && f.Unit==original.Unit).GroupBy(f=>f.Id).Select(g=>g.First()).ToList();
            using(var form=new Form{Text="批量编辑 · 仅修改草稿",StartPosition=FormStartPosition.CenterParent,
                ClientSize=new Size(830,500),MinimumSize=new Size(650,380),Font=Font}){
                var box=LayoutGrid(new int[]{0},new int[]{54,0,52});
                box.Padding=new Padding(12);
                form.Controls.Add(box);
                Put(box,Caption("目标    "+original.Type.Format(value,original.Unit)+"    ·    请选择用途一致的行。列表只包含同类型、同单位且可编辑的可见项。"),0,0);
                var list=new CheckedListBox{CheckOnClick=true,HorizontalScrollbar=true,IntegralHeight=false};
                foreach(var f in options)list.Items.Add(f.Path+"   /   "+f.Label+"    "+f.Type.Format(f.Value,f.Unit)+" → "+f.Type.Format(value,f.Unit),f.Id==original.Id);
                Put(box,list,0,1);
                var bar=LayoutGrid(new int[]{180,0,145,110},new int[]{45});
                var similar=new Button(); Style(similar,"选择相同模块字段",false);
                similar.Enabled=original.Id.Contains("/");
                similar.Click+=delegate{
                    for(int i=0;i<options.Count;i++)list.SetItemChecked(i,options[i].Id.Contains("/") && options[i].Definition.Id==original.Definition.Id);
                };
                Put(bar,similar,0,0);
                var yes=new Button(); Style(yes,"应用到草稿",true); yes.DialogResult=DialogResult.OK;
                var no=new Button(); Style(no,"取消",false);no.DialogResult=DialogResult.Cancel;
                Put(bar,yes,2,0);Put(bar,no,3,0);Put(box,bar,0,2);form.CancelButton=no;
                if(form.ShowDialog(this)!=DialogResult.OK || list.CheckedIndices.Count==0)return;
                var old=new Dictionary<string,string>(Model.Draft);
                try {
                    foreach(int index in list.CheckedIndices)Model.Set(options[index],value);
                    Model.UndoSnapshot=old; RebuildTree(false);
                    status.Text="已批量设置 "+list.CheckedIndices.Count+" 项。可通过工程工具撤销。";
                }catch(Exception ex){Model.RestoreDraft(old);RebuildTree(false);status.Text=ex.Message;}
            }
        }
    }
}
