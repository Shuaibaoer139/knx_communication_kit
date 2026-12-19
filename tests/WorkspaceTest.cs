using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using KnxGroupMonitor;

internal static class WorkspaceTest
{
    const BindingFlags fields=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Get<T>(ParameterEditor w,string key){return (T)w.GetType().GetField(key,fields).GetValue(w);}
    static void Call(ParameterEditor w,string key,params object[] values){w.GetType().GetMethod(key,fields).Invoke(w,values);}
    static void Require(bool ok,string reason){if(!ok)throw new Exception(reason);}
    static void Wait(Func<bool> ready,string reason){
        var end=DateTime.UtcNow.AddSeconds(24);
        do{Application.DoEvents();Thread.Sleep(10);}while(!ready() && DateTime.UtcNow<end);
        Require(ready(),reason);
    }
    static void Save(ParameterEditor w,string path){
        using(var b=new Bitmap(w.Width,w.Height)){
            w.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));b.Save(path,System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    static int Device(string[] args){
        if(args[2]=="GroupOnce" && args[3]=="--monitor"){
            Console.WriteLine("USB|SELECTED|7660:0002|LHT");
            Console.WriteLine("MONITOR|READY");
            string s;
            while((s=Console.ReadLine())!=null && s!="QUIT")Console.WriteLine("RESULT|ERROR|unexpected");
            return 0;
        }
        bool verify=args.Length==7 && args[6]=="--verify";
        if(args.Length!=(verify?7:6) || args[2]!="PirCommission" || args[4]!="1.1.1")return 5;
        string[] parts=args[1].Split('#');
        string dir=args[5],input=parts[0],mode=parts[1];
        if(mode=="full" && Environment.GetEnvironmentVariable("KNX_KIT_USB")!="7660:0002")return 8;
        if(mode=="wait"){
            Console.WriteLine("COMMISSION|WAIT_KEY");
            for(int i=0;i<180 && !File.Exists(dir+".cancel");i++)Thread.Sleep(50);
            return 1;
        }
        if(mode=="blocked"){Console.Error.WriteLine("MULTIPLE_PROGRAMMING");return 1;}
        if(args[3]=="full"){
            Console.WriteLine("COMMISSION|AUTO_ON");Console.WriteLine("COMMISSION|MODE_OFF");
        }else if(args[3]!="partial")return 6;
        Console.WriteLine("COMMISSION|MATCH");
        if(mode=="timeout"){
            Console.WriteLine("COMMISSION|RETRY|PROFILE|KNXTimeoutException");
            Console.WriteLine("COMMISSION|MODE_OFF");
            Console.Error.WriteLine("java.lang.IllegalStateException: READ_TIMEOUT_PROFILE");
            return 1;
        }
        string id="1.1.1|07B0|0337|0|serial=FFFFFFFFFFFF";
        if(args[3]=="full" && Directory.Exists(Path.Combine(dir+".plan","expected")))return 9;
        if(args[3]=="partial" && !File.Exists(Path.Combine(dir+".plan","expected","parameters.bin")))return 10;
        if(mode!="unchanged"){
            Console.WriteLine("COMMISSION|COMMIT");
            if(Console.ReadLine()!="GO")return 2;
            Console.WriteLine("DEVICE_FRAME|1797408000000|TX|A_Memory.write|1.0.65|1.1.1|42 80 22 98");
            Console.WriteLine("FRAME|1797408000001|RX|WRITE|1.1.1|0/0/1|00 81");
            Console.WriteLine("COMMISSION|BLOCK|WRITE|4|120/4096");
            Thread.Sleep(850);
        }
        string plan=Path.Combine(dir+".plan","target");
        var data=File.ReadAllBytes(Path.Combine(plan,"parameters.bin"));
        if(mode=="defaults"){
            var raw=File.ReadAllBytes(Path.Combine(plan,"bindings.bin"));
            if(args[3]=="full" && (data[0]!=5 || data[1]!=0 || raw.Length!=558))return 11;
            if(args[3]=="partial"){
                var last=File.ReadAllBytes(Path.Combine(dir+".plan","expected","parameters.bin"));
                if(last[0]!=5 || last[1]!=0 || data[0]!=10 || data[1]!=30 || raw.Length!=564)return 12;
            }
        }else if(data.Length!=4096 || data[1]!=(mode=="unchanged"?30:15))return 7;
        Directory.CreateDirectory(dir);
        if(verify)File.WriteAllText(Path.Combine(dir,"verified.identity"),id);
        if(mode=="unchanged"){
            File.WriteAllText(Path.Combine(dir,"finished"),"NO_CHANGE "+File.ReadAllText(Path.Combine(plan,"digest.txt")));
            Console.WriteLine("TEST NO_CHANGES_VERIFIED");return 0;
        }
        File.WriteAllText(Path.Combine(dir,"finished"),(verify?"VERIFIED ":"COMMITTED ")+(mode=="corrupt"?"wrong":File.ReadAllText(Path.Combine(plan,"digest.txt"))));
        if(verify)File.WriteAllText(Path.Combine(dir,"verified.identity"),id);
        Console.WriteLine("TEST EVENT test");
        Console.WriteLine(args[3]=="full"?"TEST FULL_RELOAD_PASS":"TEST PARTIAL_DOWNLOAD_PASS");return 0;
    }
    static void Check(string[] args,string mode){
        using(var w=new ParameterEditor(Application.ExecutablePath,Path.GetFullPath(args[2])+"#"+mode,"1.1.1","1.0.65","auto",args[0])){
            w.StoreOnOpen=args[1];
            w.ShowInTaskbar=false;w.StartPosition=FormStartPosition.Manual;w.Location=new Point(-5000,-5000);w.Show();
            Wait(()=>!Get<bool>(w,"busy") && Get<ComboBox>(w,"apps").SelectedIndex==0,"project unavailable");
            var status=Get<Label>(w,"status");var button=Get<Button>(w,"downloadMenu");
            var model=((ApplicationSummary)Get<ComboBox>(w,"apps").SelectedItem).Model;
            var endpoint=Get<Button>(w,"debugToggle");
            Require(button.Enabled && endpoint.Text=="Open" && Get<DebugSession>(w,"debugging")==null,"offline default");
            Require(!Get<Button>(w,"readCo").Enabled && !Get<Button>(w,"writeCo").Enabled,"disconnected IO");
            if(mode=="full" || mode=="timeout"){
                if(mode=="full")Save(w,Path.Combine(args[3],"project.png"));
                endpoint.PerformClick();
                Wait(()=>Get<bool>(w,"connected") && button.Enabled,"open");
            }
            if(mode!="unchanged"){
                Call(w,"CommitField",model.Fields.First(f=>f.Visible && f.Definition.Key=="P-2"),"15");
                Application.DoEvents();
            }
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            if(mode=="missing"){
                model.Project.ParamImage=null;
                Call(w,"BeginCommission",false);
                Require(!Get<bool>(w,"busy") && status.Text.Contains("缺少完整配置") && model.Draft.Count==1,"missing project must not trigger read");
                model.Unsaved=model.LinksUnsaved=model.PresetsUnsaved=false;
                w.Close();Console.WriteLine("WORKSPACE_PASS missing");return;
            }
            w.GetType().GetField("verifyDownload",fields).SetValue(w,true);
            Call(w,"BeginCommission",mode=="partial" || mode=="unchanged");
            if(mode=="full"){
                Wait(()=>status.Text.Contains("120/4096") && !button.Enabled && Get<Label>(w,"projectFile").Text.Contains("参数"),"live progress "+status.Text);
                Save(w,Path.Combine(args[3],"progress.png"));
                Get<Button>(w,"communicationsTab").PerformClick();
                var table=Get<DataGridView>(w,"traffic");
                Require(table.Visible && table.Enabled && table.RowCount==2 && Get<Button>(w,"projectTab").Enabled &&
                    !Get<Button>(w,"writeCo").Enabled && !Get<Button>(w,"debugToggle").Enabled,"live monitoring without writes");
                var split=Get<SplitContainer>(w,"functionBody");
                Require(split.Enabled && !split.IsSplitterFixed && !split.Panel1.Enabled && split.Panel2.Enabled &&
                    table.AllowUserToResizeColumns,"resize while downloading");
                split.SplitterDistance+=20;
                Get<ComboBox>(w,"debugScope").SelectedIndex=4;
                Require(table.RowCount==1 && Get<List<GroupSample>>(w,"shownFrames")[0].Destination=="1.1.1","individual traffic");
                Get<Button>(w,"projectTab").PerformClick();
                Require(!table.Visible && status.Text.Contains("120/4096"),"back to download");
            }
            if(mode=="wait"){
                Wait(()=>status.Text.Contains("编程键"),"did not wait");
                Require(button.Enabled && button.Text=="取消下载","cancel button");
                button.PerformClick();
            }
            Wait(()=>!Get<bool>(w,"busy"),mode+" did not finish");
            byte[] sample=Get<byte[]>(w,"sample");
            if(mode=="full" || mode=="partial"){
                Require(sample!=null && sample[1]==15 && model.Draft.Count==0,"target mismatch "+status.Text);
                var log=File.ReadAllText(Get<string>(w,"lastLog"));
                Require(log.Contains("AUTO_ON")== (mode=="full"),"wrong mode");
                if(mode=="full"){
                    Wait(()=>Get<bool>(w,"connected"),"connection not resumed");
                    Require(Get<DebugSession>(w,"debugging").Selector=="7660:0002","reopen same adapter");
                    endpoint.PerformClick();Wait(()=>Get<DebugSession>(w,"debugging")==null,"close");
                }
            }else if(mode=="timeout"){
                Wait(()=>Get<bool>(w,"connected") && endpoint.Text=="Close","timeout did not restore monitor");
                Require(status.Text.Contains("超时") && status.Text.Contains("监听已恢复") && model.Draft.Count==1 &&
                    sample==null && Get<DebugSession>(w,"debugging").Selector=="7660:0002","failure not preserved: "+status.Text);
                endpoint.PerformClick();Wait(()=>Get<DebugSession>(w,"debugging")==null,"timeout monitor close");
            }else if(mode=="unchanged")Require(status.Text.Contains("未写入") && sample!=null && sample[1]==30,"no changes");
            else{
                Require(sample==null && model.Draft.Count==1,"failure dropped draft "+mode);
                Require(status.Text.Contains(mode=="blocked"?"多台":mode=="wait"?"取消":"不一致"),"failure status "+status.Text);
            }
            model.Unsaved=model.LinksUnsaved=model.PresetsUnsaved=false;
            w.Close();
            Console.WriteLine("WORKSPACE_PASS "+mode);
        }
    }
    static void Defaults(string[] args){
        using(var w=new ParameterEditor(Application.ExecutablePath,Path.GetFullPath(args[2])+"#defaults","1.1.1","1.0.65","auto",args[0])){
            w.ShowInTaskbar=false;w.StartPosition=FormStartPosition.Manual;w.Location=new Point(-5000,-5000);w.Show();
            Wait(()=>!Get<bool>(w,"busy") && Get<ComboBox>(w,"apps").SelectedIndex==0,"product not loaded");
            Get<ComboBox>(w,"instance").SelectedIndex=0;
            var app=(ApplicationSummary)Get<ComboBox>(w,"apps").SelectedItem;
            var m=app.Model;var status=Get<Label>(w,"status");
            Require(m.Project==null && m.Objects.Count==8 && !m.Objects.Any(o=>o.Number==1),"wrong product defaults");
            Call(w,"BeginCommission",true);
            Require(!Get<bool>(w,"busy") && status.Text.Contains("先全部下载"),"first partial must not read or write");
            var initial=ApplicationImage.FromProduct(app);
            var expected=File.ReadAllBytes(Path.Combine(args[2],"parameters.bin"));
            expected[0]=5;expected[1]=0;
            Require(initial.Parameters.SequenceEqual(expected),"default bytes differ at "+String.Join(",",Enumerable.Range(0,4096).Where(i=>initial.Parameters[i]!=expected[i]).Take(25)));
            Require(BindingTables.Parse(initial.Tables).Links.Count==0,"unexpected binding");
            initial.Save(Path.Combine(args[3],"defaults"));
            Action<string,string> change=(key,value)=>Call(w,"CommitField",m.Fields.First(f=>f.Visible && f.Definition.Key==key),value);
            change("P-1","10");change("P-2","30");
            try{ApplicationImage.FromProduct(app);throw new Exception("missing binding accepted");}
            catch(InvalidDataException ex){Require(ex.Message.Contains("CO 1"),ex.Message);}
            m.StagedLinks=new Dictionary<int,List<int>>{{1,new List<int>{1}}};
            var edited=ApplicationImage.FromProduct(app);
            Require(ApplicationImage.Digest(edited.Parameters)==ApplicationImage.ParamHash && ApplicationImage.Digest(edited.Tables)==ApplicationImage.TableHash,"ETS bytes mismatch");
            Require(m.Draft.Count==2,"preview consumed draft");
            edited.Save(Path.Combine(args[3],"edited-defaults"));
            m.Draft.Clear();m.StagedLinks=null;m.Recalculate(null);
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            Call(w,"BeginCommission",false);Wait(()=>!Get<bool>(w,"busy"),"default full");
            Require(Get<byte[]>(w,"sample")==null && m.Downloaded!=null && m.Downloaded.Parameters[1]==0,"full failed "+status.Text);
            change("P-1","10");change("P-2","30");
            m.StagedLinks=new Dictionary<int,List<int>>{{1,new List<int>{1}}};
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            Call(w,"BeginCommission",true);Wait(()=>!Get<bool>(w,"busy"),"first delta");
            Require(Get<byte[]>(w,"sample")==null && m.Downloaded!=null && m.Downloaded.Parameters[1]==30,"delta failed "+status.Text);
            m.Unsaved=m.LinksUnsaved=m.PresetsUnsaved=false;w.Close();
            Console.WriteLine("WORKSPACE_PASS product defaults, ETS equivalence, no baseline, full to partial");
        }
    }
    [STAThread]
    static int Main(string[] args){
        if(args[0]=="-cp")return Device(args);
        try{
            Control.CheckForIllegalCrossThreadCalls=true;Application.EnableVisualStyles();
            Defaults(args);
            foreach(string mode in new[]{"full","partial","unchanged","wait","blocked","corrupt","missing","timeout"})Check(args,mode);
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
