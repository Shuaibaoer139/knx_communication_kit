using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using KnxGroupMonitor;

internal static class MergedProductTest
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static void Expect(bool ok,string reason){if(!ok)throw new Exception(reason);}
    static void Refuse(Action a){try{a();}catch(InvalidDataException){return;} throw new Exception("invalid input accepted");}
    static T Get<T>(object w,string k){return (T)w.GetType().GetField(k,Flags).GetValue(w);}
    static void Set(DynamicModel m,string key,string value){
        var f=m.Fields.Single(x=>x.Definition.Key==key && x.Visible);
        m.Set(f,value);m.Recalculate(null);
    }
    static void Check(ApplicationImage i,string param,string tables){
        Expect(ApplicationImage.Digest(i.Parameters)==param && ApplicationImage.Digest(i.Tables)==tables,"wrong data or table contents");
    }

    static void Layouts(string[] files){
        // Expected capacities from the independent device/transfer fixtures.
        var known=new System.Collections.Generic.Dictionary<string,string>{
            {"0085008112","500 500 276 4096"},{"0085008012","500 500 276 4096"},{"008500B310","700 700 444 6144"},
            {"0337008100","700 700 276 4096"},{"033700A600","253 253 227 4096"},
            {"033700E000","400 400 117 2048"},{"033700E100","400 400 219 2048"},
            {"0337005E00","4000 4000 2049 27648"},{"0337009F00","2500 2500 1902 6144"},
            {"0337009E00","4500 4500 3803 11264"},{"0337F02301","45 45 45 275"},
            {"0337F02302","89 89 89 547"},{"0337F02303","89 89 89 547"},{"0337F12303","89 89 89 547"}
        };
        foreach(string file in files){
            var apps=PackageSummary.Read(file).Applications;
            Expect(apps.Count>0,"empty product");
            foreach(var app in apps){
                app.Model.Recalculate(null);
                var shape=app.Model.Layout;
                Expect(shape.Problem(app)==null,app.Id+" "+shape.Problem(app));
                if(shape.Application=="0085008112" || shape.Application=="0085008012")
                    Expect(app.Recipe.DeviceCheck()==shape.Application.Substring(4,4)+"11","PID 66 was inferred from PID 13");
                string expected;
                if(known.TryGetValue(shape.Application,out expected))
                    Expect(shape.Arguments()==shape.Application+" "+expected,app.Id+" "+shape.Arguments()+" unexpected");
                foreach(var mode in LoadRecipe.Modes){
                    var recipe=app.Recipe.Compile(app,mode);
                    Expect(recipe.Contains("W4")== (mode!="grp") && recipe.Contains("W1")== (mode!="par"),"wrong flow "+mode);
                }
                Console.WriteLine("LAYOUT "+shape.Arguments()+" "+(expected==null?"observed":"checked"));
            }
        }
    }

    [STAThread] public static void Main(string[] args){
        string file=args[0],root=args[1];
        Layouts(new[]{file}.Concat(args.Skip(2)).ToArray());
        var app=PackageSummary.Read(file).Applications.Single();
        var m=app.Model;m.Recalculate(null);
        Expect(m.MergedLayout(app) && m.Unsupported==0 && m.Objects.Count==13,"bad product");
        Refuse(()=>m.MergedImage(app,true));
        m.Layout.Parameters++;
        Expect(m.Layout.Problem(app)!=null && !m.MergedLayout(app),"inconsistent section length");
        m.Layout.Parameters--;
        var original=m.MergedImage(app,false);
        Check(original,"F27DE3811B80CDE3D1BB7C29EB99DB0FE376F490F86677F666C942BB75797B49","3FE3D81F44ADE0B2ADA4F81CD879270B4191FA2ABD1CAF7BC210206D96F2AF3C");
        original.Save(Path.Combine(root,"original"));
        var blocks=BindingTables.Parse(original.Tables);
        string response="RESULT|IMAGE|1.1.2|008500B310|008500010203|"+
            String.Join("|",new[]{blocks.Adt,blocks.Ast,blocks.Cot,original.Parameters}.Select(v=>Convert.ToBase64String(v)));
        Refuse(()=>m.AcceptSnapshot(app,"1.1.3",response));
        m.AcceptSnapshot(app,"1.1.2",response);
        Expect(LoadRecipe.Select(m.MergedImage(app,true),true)=="none","readback false differences");
        var prior=m.Downloaded;
        var changed=(byte[])original.Parameters.Clone();
        changed[changed.Length-1]^=1;
        Refuse(()=>m.AcceptSnapshot(app,"1.1.2",response.Substring(0,response.LastIndexOf('|')+1)+Convert.ToBase64String(changed)));
        Expect(m.Downloaded==prior,"lost original snapshot");
        m.Downloaded=null;m.MergedIdentity=null;m.Recalculate(null);
        Set(m,"P-2","5");
        new FolderBindings(m,null,null).Bind(1,"6/0/1");
        var full=m.MergedImage(app,false);
        Expect(full.Parameters[1]==5 && full.Parameters.Skip(2).SequenceEqual(original.Parameters.Skip(2)) && full.Parameters[0]==original.Parameters[0],"heartbeat encoding");
        full.Save(Path.Combine(root,"full"));
        m.Downloaded=full;m.Draft.Clear();m.Recalculate(null);
        Set(m,"P-2","7");var part=m.MergedImage(app,true);
        Expect(part.Parameters[1]==7 && part.Tables.SequenceEqual(full.Tables) && part.Original==full,"partial");
        part.Save(Path.Combine(root,"part"));
        Action<string,ApplicationImage,bool> store=(name,image,partial)=>{
            File.WriteAllText(Path.Combine(root,name+".flow"),app.Recipe.Commands(app,image,partial));
        };
        store("full",full,false);store("part",part,true);
        store("original",original,false);
        store("same",new ApplicationImage{Parameters=part.Parameters,Tables=part.Tables,Original=part},true);
        var workspace=Path.Combine(root,"sensor.knxwork");
        PackageSummary.SaveWorkspace(workspace,app,"1.1.2",null);
        var reopened=PackageSummary.Read(workspace).Applications.Single();
        var restored=reopened.Model.MergedImage(reopened,false);
        foreach(string mode in LoadRecipe.Modes)
            Expect(reopened.Recipe.Compile(reopened,mode)==app.Recipe.Compile(app,mode),"workspace lost "+mode);
        Expect(reopened.Model.Project.Address=="1.1.2" && restored.Parameters.SequenceEqual(part.Parameters)
            && restored.Tables.SequenceEqual(part.Tables),"workspace changed target or values");
        m.Draft.Clear();m.Downloaded=part;m.Recalculate(null);
        new FolderBindings(m,null,null).Bind(1,"6/0/2");
        var groups=m.MergedImage(app,true);groups.Save(Path.Combine(root,"groups"));store("groups",groups,true);
        m.Downloaded=groups;
        Set(m,"P-2","6");new FolderBindings(m,null,null).Bind(1,"6/0/3");
        var both=m.MergedImage(app,true);both.Save(Path.Combine(root,"both"));store("both",both,true);
        var swapped=app.Recipe.Expand("grp").First(step=>step.Kind=="LdCtrlWriteRelMem");
        swapped.Kind="LdCtrlWriteAbsMem";Refuse(()=>app.Recipe.Compile(app,"grp"));swapped.Kind="LdCtrlWriteRelMem";
        Set(m,"P-2","0");
        Refuse(()=>m.MergedImage(app,true));
        var prev=m.SourceHash;m.SourceHash="untrusted";Expect(!m.MergedLayout(app),"hash");
        m.SourceHash=prev;
        // Independent fixture from the three-table and parameter capture, including dynamic CO443.
        app=PackageSummary.Read(file).Applications.Single();m=app.Model;m.Recalculate(null);
        Set(m,"P-2","5");Set(m,"P-4","1");Set(m,"P-88","10");Set(m,"P-139","1");
        var folder=new FolderBindings(m,null,null);
        foreach(var o in m.Objects)folder.Bind(o.Number,BindingTables.Ga(0x3000+o.Number));
        var sample=m.MergedImage(app,false);
        Check(sample,"0C00B89EF869A8D9EAD005816FB3A569F41A1879635A74791916B460B32FE8DA","5F24F6A32C877EE6EE2B85565FCC20470D91F52CCA3031A9B221C97187492393");
        app=PackageSummary.Read(file).Applications.Single();m=app.Model;m.Recalculate(null);
        Set(m,"P-361","1");Set(m,"P-373","400");Set(m,"P-374","400");
        Refuse(()=>m.MergedImage(app,false));
        Set(m,"P-374","410");m.MergedImage(app,false);
        Set(m,"P-4","1");Set(m,"P-26","0");Set(m,"P-394","1");
        Expect(!m.Objects.Any(x=>x.Number==325),"unexpected actuator status");
        Set(m,"P-417","1");
        Expect(m.Objects.Any(x=>x.Number==325 && x.Dpt=="5.001"),"missing actuator status");
        m.MergedImage(app,false);
        using(var w=new ParameterEditor("unused","offline","1.1.1","1.0.65","auto",file)){
            w.ShowInTaskbar=false;w.StartPosition=FormStartPosition.Manual;w.Location=new System.Drawing.Point(-4600,-4600);w.Show();
            var end=DateTime.UtcNow.AddSeconds(15);
            while((Get<bool>(w,"busy") || Get<ComboBox>(w,"apps").SelectedIndex<0) && DateTime.UtcNow<end){
                Application.DoEvents();Thread.Sleep(10);}
            Expect(Get<Button>(w,"downloadMenu").Enabled,"download menu disabled");
            Expect(Get<ComboBox>(w,"instance").Text.Contains("1.1.1"),"initial target hidden");
            var choose=w.GetType().GetMethod("ChooseMergedTarget",Flags);
            foreach(string target in new[]{"1.0.65","1.2.0","1.1.256","16.2.1","1.2.1 --verify"})
                Expect(!(bool)choose.Invoke(w,new object[]{target,false}),"unsafe target");
            Expect((bool)choose.Invoke(w,new object[]{"1.1.2",false}),"target selection");
            Expect(!(bool)choose.Invoke(w,new object[]{"1.1.2",true}),"missing serial baseline");
        }
        Console.WriteLine("PASS Merged product, original + linked snapshots, partial, UI, address checks");
    }
}