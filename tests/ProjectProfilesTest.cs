using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using KnxGroupMonitor;

internal static class ProjectProfilesTest {
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Get<T>(object w,string k){return (T)w.GetType().GetField(k,Flags).GetValue(w);}
    static void Check(bool ok,string what){if(!ok)throw new Exception(what);}
    static void Reject(Action action){
        try{action();}catch(InvalidDataException){return;}
        throw new Exception("Expected rejection");
    }
    static void Set(DynamicModel m,int n,string v){
        var f=m.Fields.Single(x=>x.Definition.Key=="P-"+n && x.Visible);
        m.Set(f,v);m.Recalculate(null);
    }
    static void Expect(DynamicModel m,params int[] n){
        Check(m.Objects.Select(o=>o.Number).OrderBy(x=>x).SequenceEqual(n),"unexpected active objects");
    }
    static DefaultBindings RoundTrip(DynamicModel m,string dir){
        var links=new FolderBindings(m,null,null);
        var t=DefaultBindings.Generate(links,null);
        string path=Path.Combine(dir,m.AppId+".xml");
        t.SaveCopy(path);
        var copy=DefaultBindings.Import(path,m);
        var all=m.PresetObjects();var used=new HashSet<int>();
        foreach(var co in all){
            int ga;Check(copy.Find(co,out ga) && used.Add(ga),"missing or shared "+co.RefId);
        }
        Check(used.Count==copy.Rows.Count && used.Count==t.Rows.Count,"row count");
        Check(m.StagedLinks==null && !m.PresetsUnsaved,"generation changed workspace");
        Console.WriteLine("PASS XML "+m.AppId+" "+used.Count+" assignments");
        return copy;
    }
    static void Ui(string file,int count=45){
        using(var w=new ParameterEditor("unused","offline","1.1.1","1.0.65","auto",file)){
            w.ShowInTaskbar=false;w.StartPosition=FormStartPosition.Manual;w.Location=new System.Drawing.Point(-4600,-4600);w.Show();
            var until=DateTime.UtcNow.AddSeconds(25);
            while((Get<bool>(w,"busy") || Get<ComboBox>(w,"apps").SelectedIndex<0) && DateTime.UtcNow<until){
                Application.DoEvents();Thread.Sleep(10);
            }
            Check(Get<Button>(w,"downloadMenu").Enabled,"download disabled "+Get<Label>(w,"status").Text);
            if(count==89)Check(!Get<Label>(w,"status").Text.Contains("未开放"),"misleading download status");
            var links=Get<FolderBindings>(w,"coBindings");
            using(var p=new PresetWindow(links,null)){
                p.ShowInTaskbar=false;p.StartPosition=FormStartPosition.Manual;p.Location=w.Location;p.Show();
                Application.DoEvents();
                Check(Get<Button>(p,"save").Enabled,"direct export disabled");
                p.GetType().GetMethod("Generate",Flags).Invoke(p,null);
                Check(Get<DataGridView>(p,"grid").Rows.Count==count,"preset preview missing");
                Check(Get<Button>(p,"save").Enabled,"export disabled");
            }
        }
    }
    static void Combined(string path,string dir){
        var app=PackageSummary.Read(path).Applications.Single();
        var m=app.Model;m.Recalculate(null);
        Check(m.CombinedDimmer && m.MaxObject==89,"F023-02 identification");Expect(m);
        var xml=RoundTrip(m,dir);
        Check(xml.Rows.Count==89 && xml.Addresses["1/1.001/1"]==BindingTables.ParseGa("0/0/1") &&
            xml.Addresses["89/1.022/1"]==BindingTables.ParseGa("1/0/11"),"expected all eight channels");
        var blank=m.DimmerImage(app,false);
        Check(blank.Parameters.Length==547 && blank.Tables.Length==184 && blank.Parameters[0]==0x22,"4 channel defaults");
        blank.Save(Path.Combine(dir,"combined-default"));
        Set(m,6,"1");Expect(m,2,4,5);
        Set(m,409,"3");Set(m,710,"1");Set(m,712,"1");Set(m,713,"1");
        Expect(m,2,4,5,79,80,81,82,83);
        var links=new FolderBindings(m,null,xml);links.ReplaceDefaults(xml);
        Check(links.Fill(m.Objects)==8,"A/H links");
        var first=m.DimmerImage(app,false);
        Check(first.Parameters[0]==0x23,"8 channel bit");
        first.Save(Path.Combine(dir,"combined-eight"));
        string file=Path.Combine(dir,"combined.knxwork");
        PackageSummary.SaveWorkspace(file,app,"1.1.1",null);
        var copy=PackageSummary.Read(file).Applications.Single();
        Check(copy.Model.DimmerImage(copy,false).Tables.SequenceEqual(first.Tables),"A/H reopen");
        m.Downloaded=first;m.Draft.Clear();m.Recalculate(null);Set(m,714,"3");
        var next=m.DimmerImage(app,true);
        Check(next.Tables.SequenceEqual(first.Tables) && !next.Parameters.SequenceEqual(first.Parameters),"H partial");
        next.Save(Path.Combine(dir,"combined-partial"));
        Ui(path,89);Ui(file,89);
        Console.WriteLine("PASS F023-02 UI, full XML, A/H hidden blocks and partial");
    }
    [STAThread] static int Main(string[] args){
        try{
            Application.EnableVisualStyles();
            string dir=AppDomain.CurrentDomain.BaseDirectory;
            var app=PackageSummary.Read(args[0]).Applications.Single();
            var m=app.Model;m.Recalculate(null);
            Expect(m);
            var xml=RoundTrip(m,dir);
            Check(xml.Rows.Count==45 && xml.Addresses["1/1.001/1"]==BindingTables.ParseGa("2/0/1")
                && xml.Addresses["45/1.022/1"]==BindingTables.ParseGa("2/4/11"),"F023 factory defaults");
            var en=DefaultBindings.Import(args[2],m);var zh=DefaultBindings.Import(args[3],m);
            Check(en.Rows.Count==45 && en.Addresses.All(x=>zh.Addresses[x.Key]==x.Value),"Chinese/English import");
            var wrong=Path.Combine(dir,"wrong.xml");
            File.WriteAllText(wrong,File.ReadAllText(args[2]).Replace("DPST-1-1","DPST-5-1"));
            Reject(()=>DefaultBindings.Import(wrong,m));
            Reject(()=>m.DimmerImage(app,true));
            var orig=m.DimmerImage(app,false);orig.Save(Path.Combine(dir,"default"));
            Check(orig.Parameters.Length==275 && orig.Tables.Length==96,"default sizes");
            string hash=m.SourceHash;m.SourceHash="wrong";Reject(()=>m.DimmerImage(app,false));m.SourceHash=hash;
            Set(m,3,"2");Set(m,4,"2");Expect(m,1);
            var heartbeat=new FolderBindings(m,null,en);Check(heartbeat.Fill(m.Objects)==1,"heartbeat binding");
            var first=m.DimmerImage(app,false);first.Save(Path.Combine(dir,"heartbeat"));
            Check(first.Parameters[0]==0xA2 && first.Parameters[1]==0 && first.Parameters[2]==2,"heartbeat encoding");
            m.Downloaded=first;m.Draft.Clear();m.Recalculate(null);
            Set(m,4,"5");
            var second=m.DimmerImage(app,true);
            Check(second.Original==first && second.Parameters[2]==5 && second.Tables.SequenceEqual(first.Tables),"partial");
            second.Save(Path.Combine(dir,"period"));
            Set(m,6,"1");Expect(m,1,2,4,5);
            Set(m,8,"1");Set(m,9,"1");Set(m,23,"51");Set(m,25,"1");
            Expect(m,1,2,3,4,5,6);
            var full=new FolderBindings(m,null,en);full.ReplaceDefaults(en);
            Check(full.Fill(m.Objects)==5 && full.Fill(m.Objects)==0,"newly active only");
            var all=m.DimmerImage(app,true);all.Save(Path.Combine(dir,"normal"));
            Check(all.Parameters[3]==0xD0 && all.Parameters[11]==51,"channel 1 bits");
            string file=Path.Combine(dir,"round.knxwork");
            PackageSummary.SaveWorkspace(file,app,"1.1.1",null);
            var again=PackageSummary.Read(file).Applications.Single();
            var loaded=again.Model.DimmerImage(again,false);
            Check(loaded.Tables.SequenceEqual(all.Tables) && loaded.Parameters.SequenceEqual(all.Parameters) &&
                again.Model.CustomDefaults.Rows.Count==45,"workspace persistence");
            Set(m,7,"1");Expect(m,1,2,3,6,7);
            Reject(()=>m.DimmerImage(app,false));
            app=PackageSummary.Read(args[0]).Applications.Single();m=app.Model;m.Recalculate(null);
            Set(m,6,"1");Set(m,7,"1");Set(m,8,"1");Set(m,9,"1");Set(m,100,"5");Set(m,105,"1");
            Expect(m,2,3,6,7);
            var stair=new FolderBindings(m,null,en);stair.Fill(m.Objects);
            m.DimmerImage(app,false).Save(Path.Combine(dir,"stairs"));
            Ui(args[0]);Ui(file);
            Console.WriteLine("PASS F023 UI, selectors, defaults, English/Chinese GA, full, partial, workspace");
            var pir=PackageSummary.Read(args[1]).Applications.Single().Model;pir.Recalculate(null);
            var t=RoundTrip(pir,dir);
            var co=pir.Objects.Single(o=>o.Number==3);
            var slots=new FolderBindings(pir,null,t);
            slots.Fill(new[]{co});var previous=slots.Address(3);
            Set(pir,25,"0");
            var after=new FolderBindings(pir,null,t);after.UpdateTypes(slots);
            Check(after.Address(3)!="未绑定" && after.Address(3)!=previous,"different DPT needs its own address");
            Check(t.Rows.Any(o=>o.Number==3 && o.Dpt=="9.004") && t.Rows.Any(o=>o.Number==3 && o.Dpt=="7.013"),"type variants");
            Reject(()=>DefaultBindings.Import(Path.Combine(dir,m.AppId+".xml"),pir));
            foreach(string demoFile in args.Skip(4)){
                if(demoFile.StartsWith("combined=")){Combined(demoFile.Substring(9),dir);continue;}
                var demo=DemoProduct.MatchProject(demoFile);Check(demo!=null,"unrecognized demo");
                var a=PackageSummary.Read(demoFile).Applications.Single(x=>x.Id==demo.AppId);
                a.Model.Recalculate(null);RoundTrip(a.Model,dir);
            }
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}