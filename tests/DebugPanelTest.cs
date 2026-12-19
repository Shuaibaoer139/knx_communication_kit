using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using KnxGroupMonitor;

internal class DebugPanelTest
{
    static T Get<T>(object w,string key){
        return (T)w.GetType().GetField(key,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(w);
    }
    static void Wait(Func<bool> condition,string name){
        DateTime end=DateTime.UtcNow.AddSeconds(10);
        do{ Application.DoEvents();Thread.Sleep(10);}while(!condition() && DateTime.UtcNow<end);
        if(!condition())throw new Exception("timeout "+name);
    }
    static void Check(bool ok,string what){if(!ok)throw new Exception(what);Console.WriteLine("PASS "+what);}
    static int Stub(string[] args){
        if(args.Length!=4 || args[2]!="GroupOnce" || args[3]!="--monitor")return 1;
        if(args[1]=="missing"){
            Console.WriteLine("RESULT|USB|NONE");return 0;
        }
        if(args[1]=="both" && Environment.GetEnvironmentVariable("KNX_KIT_USB")=="auto"){
            Console.WriteLine("RESULT|USB|BOTH");return 0;
        }
        Console.WriteLine(args[1]=="both"?"USB|SELECTED|28c2:0010|GVS":"USB|SELECTED|7660:0002|LHT");
        Console.WriteLine("MONITOR|READY");
        Console.WriteLine("FRAME|1797408000000|RX|WRITE|1.1.1|0/1/38|00 81");
        Console.WriteLine("FRAME|1797408000120|RX|WRITE|1.1.1|0/1/2|00 80");
        Console.WriteLine("FRAME|1797408000312|RX|WRITE|1.1.1|0/1/38|00 80");
        Console.WriteLine("FRAME|1797408000437|RX|WRITE|1.1.1|0/0/1|00 81");
        Console.WriteLine("FRAME|1797408000949|RX|WRITE|1.1.1|0/1/38|00 81");
        Console.WriteLine("FRAME|1797408001400|RX|WRITE|1.1.1|0/0/5|00 80 07 D0");
        Console.WriteLine("FRAME|1797408001600|RX|WRITE|1.1.1|0/0/99|00 80 01");
        if(args[1]=="lost"){Thread.Sleep(500);Console.WriteLine("MONITOR|CLOSED");}
        string command;
        while((command=Console.ReadLine())!=null && command!="QUIT"){
            if(command=="READ|0/0/1|1.001|0/0/1|1.1.1"){
                Console.WriteLine("FRAME|1797408002000|TX|READ|1.0.65|0/0/1|00 00");
                Console.WriteLine("FRAME|1797408002050|RX|RESPONSE|1.1.1|0/0/1|00 41");
                Console.WriteLine("RESULT|READ|1.1.1 to 0/0/1 on");
            }else if(command=="WRITE|0/1/46|1.017|1"){
                Console.WriteLine("FRAME|1797408003000|TX|WRITE|1.0.65|0/1/46|00 81");
                Console.WriteLine("RESULT|WRITE|01");
            }else Console.WriteLine("RESULT|ERROR|unknown command");
        }
        return 0;
    }
    static void Capture(Form w,string dest){
        using(var b=new Bitmap(w.Width,w.Height)){
            w.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));b.Save(dest,System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    [STAThread]
    public static int Main(string[] args){
        if(args[0]=="-cp")return Stub(args);
        try{
            Application.EnableVisualStyles();Control.CheckForIllegalCrossThreadCalls=true;
            var a=PackageSummary.Read(args[0]).Applications.Single();
            var m=a.Model;m.Project=EtsInstance.Read(args[1],a,"1.1.1");m.Devices.Add(m.Project);
            m.Recalculate(null);
            var map=new FolderBindings(m,null,DefaultBindings.Read(DefaultBindings.BuiltIn(a.Id),a.Id));
            map.Fill(m.Objects);
            foreach(var mode in new[]{"mock","missing","lost","both"}){
                using(var w=new ParameterEditor(Application.ExecutablePath,mode,"1.1.1","1.0.65","auto",null)){
                    w.ShowInTaskbar=false;w.StartPosition=FormStartPosition.Manual;w.Location=new Point(-5000,-5000);
                    w.Show();Application.DoEvents();
                    var apps=Get<ComboBox>(w,"apps");apps.Items.Add(a);apps.SelectedItem=a;
                    var tree=Get<TreeView>(w,"coTree");
                    var toggle=Get<Button>(w,"debugToggle");
                    var read=Get<Button>(w,"readCo");var write=Get<Button>(w,"writeCo");
                    var data=Get<List<GroupSample>>(w,"captured");var displayed=Get<List<GroupSample>>(w,"shownFrames");
                    var grid=Get<DataGridView>(w,"traffic");
                    var scope=Get<ComboBox>(w,"debugScope");
                    Action<int> pick=n=>{tree.SelectedNode=tree.Nodes.Find("co:"+n,true).Single();Application.DoEvents();};
                    pick(154);Check(!read.Enabled && !write.Enabled && toggle.Enabled && toggle.Text=="Open","C T monitor only");
                    Get<Button>(w,"communicationsTab").PerformClick();
                    Check(Get<Control>(w,"communicationView").Visible && !Get<Control>(w,"configurationView").Visible,"full communication page");
                    toggle.PerformClick();
                    var header=Get<Label>(w,"connectionState");
                    if(mode=="both"){
                        Wait(()=>Get<DebugSession>(w,"debugging")==null,"both");
                        Check(header.Text.Contains("多个接口"),"two adapters require selection");
                        var choices=Get<ContextMenuStrip>(w,"usbMenu");
                        Check(choices.Items.Count==2 && choices.Items[1].Text.Contains("LHT"),"model menu");
                        choices.Items[0].PerformClick();choices.Close();
                        Wait(()=>header.Text.Contains("GVS"),"GVS manual choice");
                        Check(Get<DebugSession>(w,"debugging").Selector=="28c2:0010","selected GVS");
                        toggle.PerformClick();Wait(()=>Get<DebugSession>(w,"debugging")==null,"GVS close");
                    }else if(mode!="mock"){
                        Wait(()=>Get<DebugSession>(w,"debugging")==null,"disconnected");
                        Check(header.Text.Contains(mode=="lost"?"连接已断开":"未检测到 USB"),mode+" specific status");
                        Check(Get<string>(w,"lastDebugError")!=null && apps.Enabled && toggle.Enabled && Get<Button>(w,"readFull").Enabled,mode+" restores controls");
                    }else{
                        Wait(()=>data.Count==7,"frames");
                        Check(header.Text.Contains("LHT") && Get<DebugSession>(w,"debugging").PinnedSelector=="7660:0002","LHT auto");
                        Check(displayed.Count==3 && displayed.All(r=>r.Destination=="0/1/38") && displayed.Last().Value=="ON / 1","follow CO 154");
                        Check(!apps.Enabled && !Get<Button>(w,"readFull").Enabled && !Get<Button>(w,"toggleView").Enabled,"exclusive interface");
                        var split=Get<SplitContainer>(w,"functionBody");
                        var value=grid.Columns[6];var raw=grid.Columns[7];
                        Check(grid.AllowUserToResizeColumns && grid.Columns.Cast<DataGridViewColumn>().All(c=>c.Resizable==DataGridViewTriState.True),"resizable headers");
                        Check(raw.Width>value.Width && raw.Width>195,"room for telegrams "+value.Width+"/"+raw.Width);
                        if(args.Length>2)Capture(w,args[2]);
                        int initial=split.SplitterDistance;
                        w.ClientSize=new Size(1720,810);Application.DoEvents();
                        split.SplitterDistance=initial+75;Application.DoEvents();
                        Check(tree.Width>initial && split.Panel2.Width>=620,"resize object pane");
                        int priorRaw=raw.Width;
                        value.Width+=60;Application.DoEvents();
                        Check(raw.Width<=priorRaw-50,"adjust shared divider "+priorRaw+" -> "+raw.Width);
                        int chosen=raw.Width;
                        var pipe=Get<DebugSession>(w,"debugging");
                        Get<Button>(w,"projectTab").PerformClick();
                        Check(Get<Control>(w,"configurationView").Visible && !Get<Control>(w,"communicationView").Visible && read.Visible,"left column remains visible");
                        Get<Button>(w,"communicationsTab").PerformClick();
                        Check(pipe==Get<DebugSession>(w,"debugging") && data.Count==7 && toggle.Text=="Close","tab switching shares connection and frames");
                        Check(Math.Abs(raw.Width-chosen)<=2 && split.SplitterDistance==initial+75,"widths survive tab switch");
                        scope.SelectedIndex=1;Check(displayed.Count==4,"folder");
                        scope.SelectedIndex=2;Check(displayed.Count==7 && displayed[5].Value=="20" && displayed[6].Value=="未解码","all and typed values");
                        scope.SelectedIndex=0;pick(1);
                        Check(read.Enabled && displayed.Count==1,"follow CO1");
                        var paused=Get<Button>(w,"freezeLog");paused.PerformClick();
                        read.PerformClick();Wait(()=>data.Count==9 && !Get<bool>(w,"busy"),"shared group read");
                        Check(displayed.Count==1 && data[7].Value=="—" && data[8].Value=="ON / 1","paused capture + response");
                        paused.PerformClick();Check(displayed.Count==3 && grid.RowCount==3,"resume");
                        Check(Math.Abs(raw.Width-chosen)<=2,"widths survive frames");
                        w.Size=w.MinimumSize;Application.DoEvents();
                        Check(raw.Width>=raw.MinimumWidth && split.Panel2.Width>=620 && grid.ScrollBars==ScrollBars.Both,"narrow window");
                        split.SplitterDistance=initial;w.ClientSize=new Size(1340,810);Application.DoEvents();
                        pick(156);Get<ComboBox>(w,"busValue").Text="1";write.PerformClick();
                        Wait(()=>data.Count==10 && !Get<bool>(w,"busy"),"shared group write");
                        Check(displayed.Count==1 && displayed[0].Flow=="TX","same session write");
                        string csv=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"monitor-simulated.csv");
                        typeof(ParameterEditor).GetMethod("SaveFrames",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(w,new object[]{csv});
                        Check(File.ReadAllLines(csv).Length==11,"CSV");
                        toggle.PerformClick();Wait(()=>Get<DebugSession>(w,"debugging")==null,"stop");
                        Check(apps.Enabled && grid.RowCount==1 && Get<Button>(w,"readFull").Enabled,"stop keeps history");
                        Get<Button>(w,"clearLog").PerformClick();Check(data.Count==0 && grid.RowCount==0,"clear");
                    }
                    m.Unsaved=m.LinksUnsaved=false;w.Close();
                }
            }
            Console.WriteLine("DEBUG_PANEL_PASS offline, no hardware");return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
