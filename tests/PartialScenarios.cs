using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using KnxGroupMonitor;

// Build plans through the same editor state, object rules and dialog used for a real PIR.
internal static class PartialScenarios
{
    static T Control<T>(ReloadWindow w,string name){
        return (T)typeof(ReloadWindow).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(w);
    }
    static void Require(bool ok,string what){if(!ok)throw new InvalidDataException(what);}
    static void Set(ApplicationSummary app,ApplicationImage source,string name,string value){
        var m=app.Model;
        m.Draft.Clear();m.StagedLinks=null;m.Recalculate(source.Parameters);
        m.Set(m.Fields.Single(f=>f.Visible && f.Definition.Key==name),value);
        m.Recalculate(source.Parameters);
    }
    static ApplicationImage Plan(string root,string name,ApplicationSummary app,ApplicationImage source){
        var image=ApplicationImage.Compose(app,source.Parameters,source.Tables,false);
        var text=image.PartialPreview();
        var dir=Path.Combine(root,name+".plan");
        image.SaveTransaction(dir);
        File.WriteAllText(Path.Combine(dir,"partial-preview.txt"),text,new UTF8Encoding(false));
        using(var w=new ReloadWindow(app,source.Parameters,source.Tables,"unused","unused")){
            Control<ComboBox>(w,"operation").SelectedIndex=1;
            Require(Control<TextBox>(w,"logBox").Text.Contains(text),"window "+name);
            Require(!Control<Button>(w,"run").Enabled,"unconfirmed "+name);
        }
        Console.WriteLine("PLAN "+name+" "+text.Split('\r')[0]);
        return image;
    }
    [STAThread]
    public static int Main(string[] args){
        try{
            string root=args[2];
            var app=PackageSummary.Read(args[0]).Applications.Single();
            var live=new ApplicationImage{Parameters=File.ReadAllBytes(Path.Combine(args[1],"parameters.bin")),
                Tables=File.ReadAllBytes(Path.Combine(args[1],"bindings.bin"))};
            Require(ApplicationImage.Digest(live.Parameters)==ApplicationImage.ParamHash &&
                ApplicationImage.Digest(live.Tables)==ApplicationImage.TableHash,"PIR baseline");
            var m=app.Model;
            Set(app,live,"P-2","15");
            var cycle=Plan(root,"cycle",app,live);
            Require(cycle.PartialPreview().Contains("PAR\t0x2299\t1\t1\t1E\t0F"),"period");
            m.Draft.Clear();m.Recalculate(live.Parameters);
            m.StagedLinks=new Dictionary<int,List<int>>{{1,new List<int>{2}}};
            Plan(root,"replace",app,live);
            m.StagedLinks=new Dictionary<int,List<int>>{{1,new List<int>{2,1}}};
            var alias=Plan(root,"add-alias",app,live);
            Require(alias.SendAddress==2 && alias.Tables.Length==live.Tables.Length+6,"alias order");
            m.StagedLinks=new Dictionary<int,List<int>>{{1,new List<int>{1,2}}};
            var reorder=Plan(root,"reorder",app,alias);
            Require(reorder.SendAddress==1,"reorder");
            m.StagedLinks=BindingTables.Parse(live.Tables).Links;
            var single=Plan(root,"remove-alias",app,reorder);
            Require(single.Tables.SequenceEqual(live.Tables),"remove alias");
            var oldObjects=new HashSet<int>(m.Objects.Select(x=>x.Number));
            Set(app,live,"P-7","1");
            var co=m.Objects.First(o=>!oldObjects.Contains(o.Number) && (o.Flags&4)!=0 && !String.IsNullOrEmpty(o.Dpt));
            m.StagedLinks=BindingTables.Parse(live.Tables).Links;
            m.StagedLinks.Add(co.Number,new List<int>{BindingTables.ParseGa("0/6/23")});
            var enabled=Plan(root,"enable-rtc",app,live);
            Set(app,enabled,"P-7","0");
            Require(!m.Objects.Any(x=>x.Number==co.Number),"object must disappear");
            try{
                ApplicationImage.Compose(app,enabled.Parameters,enabled.Tables,false);
                throw new Exception("hidden link accepted");
            }catch(InvalidDataException ex){
                Require(ex.Message.Contains("CO "+co.Number+" 已隐藏"),ex.Message);
            }
            m.StagedLinks=BindingTables.Parse(live.Tables).Links;
            var disabled=Plan(root,"disable-rtc",app,enabled);
            Require(disabled.Tables.SequenceEqual(live.Tables),"disabled objects and tables");
            Require(disabled.Parameters[16]==live.Parameters[16],"P-7 off");
            Console.WriteLine("PASS P-7 CO "+co.Number+" "+co.Label+" hidden binding rejected, explicit removal accepted");
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
