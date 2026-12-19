using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using KnxGroupMonitor;

class FunctionViewTest
{
    const BindingFlags Hidden=BindingFlags.NonPublic|BindingFlags.Instance;
    static T Get<T>(ParameterEditor w,string key){return (T)typeof(ParameterEditor).GetField(key,Hidden).GetValue(w);}
    static void Call(ParameterEditor w,string method,params object[] args){
        typeof(ParameterEditor).GetMethod(method,Hidden).Invoke(w,args);
    }
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    static void Capture(ParameterEditor w,string path){
        if(path=="-")return;
        Application.DoEvents();
        using(var b=new Bitmap(w.Width,w.Height)){
            w.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));
            b.Save(path,System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    [STAThread]
    static int Main(string[] args){
        try{
            Application.EnableVisualStyles();
            Control.CheckForIllegalCrossThreadCalls=true;
            var a=PackageSummary.Read(args[0]).Applications.Single();
            if(args[1]!="-"){
                a.Model.Project=EtsInstance.Read(args[1],a,"1.1.1");
                a.Model.Devices.Add(a.Model.Project);
            }
            var m=a.Model;
            using(var w=new ParameterEditor("unused","unused","1.1.1","1.0.65","auto",null)){
                w.ShowInTaskbar=false;w.StartPosition=FormStartPosition.Manual;w.Location=new Point(-5500,-5500);w.Show();Application.DoEvents();
                var apps=Get<ComboBox>(w,"apps");
                apps.Items.Add(a);apps.SelectedItem=a;Application.DoEvents();
                var tree=Get<TreeView>(w,"coTree");
                var page=Get<TreeView>(w,"pageTree");
                Console.WriteLine("page="+page.SelectedNode.Text+" co="+tree.Nodes.Count);
                Capture(w,args[2]);
                Check(Get<SplitContainer>(w,"functionBody").Visible && !Get<TableLayoutPanel>(w,"advancedBody").Visible,"default view");
                if(args[1]!="-"){
                    Check(m.Objects.Count==9 && tree.Nodes.Count==4,"PIR groups");
                    Check(tree.Nodes[0].Nodes[0].Tag is GroupObject,"CO tree");
                    var ui=Get<Panel>(w,"formPage");
                    var light=page.Nodes.Cast<TreeNode>().Single(n=>n.Text=="照明控制");
                    var basic=page.Nodes[0];var original=basic.Nodes[0];
                    light.Expand();page.SelectedNode=light.Nodes[0];Application.DoEvents();
                    var controlPage=ui.Controls[0];light.Collapse();Application.DoEvents();
                    Check(!light.IsExpanded && !controlPage.IsDisposed,"collapse lighting while child selected");
                    light.Expand();page.SelectedNode=light.Nodes[0];Application.DoEvents();
                    Check(ReferenceEquals(controlPage,ui.Controls[0]),"reselect page without rebuilding controls");
                    for(int click=0;click<4;click++){
                        page.SelectedNode=light;
                        light.Collapse();Application.DoEvents();
                        Check(!light.IsExpanded && ReferenceEquals(controlPage,ui.Controls[0]),"collapse retained "+click);
                        light.Expand();page.SelectedNode=light.Nodes[0];Application.DoEvents();
                    }
                    var motion=page.Nodes.Cast<TreeNode>().Single(n=>n.Text=="移动与存在检测");
                    motion.Expand();motion.Nodes[0].Expand();
                    light.Collapse();Application.DoEvents();
                    basic.Expand();page.SelectedNode=original;Application.DoEvents();
                    var night=(CheckBox)ui.Controls.Find("P-4",true).Single();
                    night.Checked=true;Application.DoEvents();
                    Check(!light.IsExpanded && motion.IsExpanded && motion.Nodes[0].IsExpanded,"different folder states retained during parameter branch change");
                    ((CheckBox)ui.Controls.Find("P-4",true).Single()).Checked=false;Application.DoEvents();
                    light.Expand();
                    basic.Expand();page.SelectedNode=original;Application.DoEvents();
                    var firstNumber=(NumericUpDown)ui.Controls.Find("P-1",true).Single();
                    decimal prior=firstNumber.Value;
                    firstNumber.Value=prior+1;Application.DoEvents();
                    Check(!firstNumber.IsDisposed && light.IsExpanded && page.SelectedNode==original,"keep page and expanded folders on edit");
                    firstNumber.Value=prior;Application.DoEvents();
                    Check(!firstNumber.IsDisposed && !m.Draft.Keys.Any(k=>k.EndsWith("_P-1_R-5")),"continued edit on same control");
                    light.Collapse();Application.DoEvents();
                    Get<ToolStripMenuItem>(w,"fillFolder").PerformClick();Application.DoEvents();
                    Console.WriteLine(Get<Label>(w,"status").Text);
                    if(args[2]!="-")Capture(w,args[2]+".bound.png");
                    var fb=Get<FolderBindings>(w,"coBindings");
                    Check(fb.Defaults.Addresses.Count==1355 && fb.Address(3)=="0/0/3" && fb.Address(1)=="0/0/1" &&
                        fb.Address(8)=="0/0/8" && fb.Address(149)=="未绑定","folder binds XML / other folders untouched");
                    int ga;
                    Check(fb.Defaults.Find(new GroupObject{Number=149,Dpt="1.001",Size=0,RefId="test_R-71"},out ga) &&
                        BindingTables.Ga(ga)=="0/1/9","same DPT different reference");
                    Check(!fb.Defaults.Find(new GroupObject{Number=3,Dpt="7.013",Size=7},out ga),"wrong size has no fallback");
                    Check(fb.Defaults.Find(new GroupObject{Number=149,Dpt="5.001",Size=7},out ga) &&
                        BindingTables.Ga(ga)=="0/1/3","different size has its own address");
                    Get<ToolStripMenuItem>(w,"undoFolder").PerformClick();
                    Check(fb.Address(3)=="未绑定" && fb.Address(1)=="0/0/1" && !m.LinksUnsaved,"undo");
                    Get<ToolStripMenuItem>(w,"fillFolder").PerformClick();
                    var form=Get<Panel>(w,"formPage");
                    Action<int> pick=n=>{tree.SelectedNode=tree.Nodes.Find("co:"+n,true).Single();Application.DoEvents();};
                    Action<string,string> change=(key,v)=>{
                        var f=m.Fields.First(z=>z.Visible && z.Definition.Key==key);
                        Call(w,"CommitField",f,v);Application.DoEvents();
                    };
                    pick(3);
                    Check(page.SelectedNode.Text=="传感器测量" && form.Controls.Find("P-25",true).Length==1,"navigate by CO");
                    var sensorContent=form.Controls[0];
                    form.AutoScrollPosition=new Point(0,80);
                    int scroll=form.AutoScrollPosition.Y;
                    pick(5);
                    Check(ReferenceEquals(form.Controls[0],sensorContent) && form.AutoScrollPosition.Y==scroll,"same-page selection preserves controls and scroll");
                    pick(3);
                    change("P-25","0");
                    Check(m.Objects.Single(c=>c.Number==3).Dpt=="7.013" && Get<FolderBindings>(w,"coBindings").Address(3)=="0/0/2","same length DPT transition");
                    var file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"type-change.knxwork");
                    PackageSummary.SaveWorkspace(file,a,"1.1.1",null);
                    var opened=PackageSummary.Read(file).Applications.Single().Model;
                    Check(opened.StagedLinks[3].Single()==2 && opened.Objects.Single(o=>o.Number==3).Dpt=="7.013","type & GA after reopen");
                    if(args[2]!="-")Capture(w,args[2]+".lux.png");
                    change("P-25","1");
                    Check(Get<FolderBindings>(w,"coBindings").Address(3)=="0/0/3","type roundtrip");
                    pick(1);
                    var address=Get<TextBox>(w,"gaDraft");var bind=Get<Button>(w,"bindCo");
                    address.Text="0/0/1,0/0/2";bind.PerformClick();
                    Check(Get<FolderBindings>(w,"coBindings").Address(1)=="0/0/1 +1","multiple GA");
                    change("P-25","0");
                    Check(Get<FolderBindings>(w,"coBindings").Address(3)=="未绑定" &&
                        Get<FolderBindings>(w,"coBindings").Address(1)=="0/0/1 +1","collision removes stale assignment");
                    change("P-25","1");
                    var calls=new List<string>();
                    w.GroupTransport=cmd=>{calls.Add(cmd);return cmd.StartsWith("READ")?"RESULT|READ|on":"RESULT|WRITE|01";};
                    Action<Button> send=b=>{
                        Check(b.Enabled,"button enabled "+b.Text);
                        // The test uses DoEvents instead of the desktop application's persistent message loop.
                        System.Threading.SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                        b.PerformClick();var end=DateTime.UtcNow.AddSeconds(3);
                        while(Get<bool>(w,"busy") && DateTime.UtcNow<end){Application.DoEvents();System.Threading.Thread.Sleep(10);}
                        Check(!Get<bool>(w,"busy"),"operation completed");
                    };
                    var gaList=Get<ComboBox>(w,"gaChoice");
                    gaList.SelectedIndex=1;
                    send(Get<Button>(w,"readCo"));Check(calls.Single()=="READ|0/0/2|1.001|0/0/1|1.1.1","read selected alias");
                    Check(m.StagedLinks[1].SequenceEqual(new[]{1,2}),"testing alias leaves sender unchanged");
                    address.Text="0/0/2; 0/0/1 0/0/23";bind.PerformClick();
                    Check(m.StagedLinks[1].SequenceEqual(new[]{1,2,23}),"multi paste keeps existing sender");
                    var make=Get<ToolStripMenuItem>(w,"makeSending");
                    Check(gaList.Text=="0/0/2" && make.Enabled,"preserve selected test alias when still linked");
                    gaList.SelectedIndex=0;
                    Check(!make.Enabled,"cannot re-promote first address");
                    gaList.SelectedIndex=2;Check(make.Enabled,"can promote alias");make.PerformClick();
                    Check(m.StagedLinks[1].SequenceEqual(new[]{23,1,2}) && Get<Label>(w,"sendingLabel").Text.Contains("0/0/23"),
                        "single sender promoted, non-sender order retained");
                    var actual=BindingTables.Compile(m,m.StagedLinks);
                    Check(actual.Links[1].SequenceEqual(new[]{23,1,2}),"sending address first in compiled AST");
                    var staged=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"multi-address.knxwork");
                    PackageSummary.SaveWorkspace(staged,a,"1.1.1",null);
                    var saved=PackageSummary.Read(staged).Applications.Single().Model;
                    Check(saved.StagedLinks[1].SequenceEqual(new[]{23,1,2}),"sender preserved on reopen");
                    gaList.SelectedIndex=1;
                    if(args[2]!="-")Capture(w,args[2]+".sender.png");
                    gaList.SelectedIndex=0;
                    Get<ToolStripMenuItem>(w,"unlinkAddress").PerformClick();
                    Check(m.StagedLinks[1].SequenceEqual(new[]{1,2}),"next address promoted on sender removal");
                    Get<ToolStripMenuItem>(w,"undoFolder").PerformClick();
                    Check(m.StagedLinks[1].SequenceEqual(new[]{23,1,2}),"undo removed link and sender");
                    Check(calls.Count==1,"link operations send no telegrams");
                    pick(156);Get<ToolStripMenuItem>(w,"fillFolder").PerformClick();
                    var selected=Get<FolderBindings>(w,"coBindings");
                    Check(selected.Address(149)=="0/1/2" && selected.Address(156)!="未绑定","specific reference and folder");
                    Get<ComboBox>(w,"busValue").Text="1";
                    send(Get<Button>(w,"writeCo"));
                    Check(calls[1]=="WRITE|"+selected.Address(156)+"|1.017|1","write selected address");
                    pick(1);
                    var control=(CheckBox)form.Controls.Find("P-4",true).Single();
                    control.Checked=!control.Checked;Application.DoEvents();
                    Check(m.Objects.Any(o=>o.Number==275),"dynamic night mode");
                    Check(form.Controls.Find("P-2",true).Single() is NumericUpDown,"numeric form control");
                    if(args[2]!="-")Capture(w,args[2]+".night.png");
                    var period=(NumericUpDown)form.Controls.Find("P-2",true).Single();
                    period.Value=0;Application.DoEvents();
                    var warning=Get<Button>(w,"hiddenLinks");
                    Check(warning.Visible && warning.Text.Contains("待处理") &&
                        Get<FolderBindings>(w,"coBindings").Hidden(true).Contains(1),"hidden sender warning");
                    Check(!(tree.SelectedNode.Tag is GroupObject) && !Get<Button>(w,"readCo").Enabled &&
                        !Get<Button>(w,"writeCo").Enabled,"no silent redirection after selected CO disappears");
                    if(args[2]!="-")Capture(w,args[2]+".hidden.png");
                    ((NumericUpDown)form.Controls.Find("P-2",true).Single()).Value=30;Application.DoEvents();
                    Check(!warning.Visible && Get<FolderBindings>(w,"coBindings").Address(1)=="0/0/23 +2","unhide preserves sender and clears warning");
                }else if(m.AppId==ChannelTemplate.ApplicationId){
                    Check(tree.Nodes.Count==13 && Get<FolderBindings>(w,"coBindings").Defaults.Addresses.Count==303,"switch folders");
                    Check(Get<Button>(w,"hiddenLinks").Text.Contains("原有隐藏绑定  274"),"initial legacy links not flagged as changes");
                }
                m.Unsaved=m.LinksUnsaved=false;
                w.Close();
            }
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
