using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using KnxGroupMonitor;

internal static class BindingTest
{
    private static void Check(bool ok,string what)
    {
        if(!ok)throw new InvalidDataException(what);
        Console.WriteLine("PASS "+what);
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            Application.EnableVisualStyles();
            var app=PackageSummary.Read(args[0]).Applications[0];
            var model=app.Model;
            var image=File.ReadAllBytes(args[1]);
            var bytes=File.ReadAllBytes(args[2]);
            var actual=BindingTables.Parse(bytes);
            model.Recalculate(image);
            Check(model.Objects.Count==9,"9 enabled PIR objects");
            var rebuilt=ApplicationImage.Assemble(app,image,bytes);
            Check(rebuilt.Parameters.SequenceEqual(image) && rebuilt.Tables.SequenceEqual(bytes),"verified baseline image");
            var wrong=(byte[])image.Clone();wrong[1]=11;
            try {ApplicationImage.Assemble(app,wrong,bytes); return 5;}catch(InvalidDataException){Console.WriteLine("PASS reject modified baseline");}
            using(var window=new ReloadWindow(app,image,bytes,"unused","unused")){
                const BindingFlags privateField=BindingFlags.Instance|BindingFlags.NonPublic;
                var trigger=(Button)typeof(ReloadWindow).GetField("run",privateField).GetValue(window);
                var confirm=(CheckBox)typeof(ReloadWindow).GetField("isolated",privateField).GetValue(window);
                Check(!trigger.Enabled,"default no destructive action");
                confirm.Checked=true;
                Check(trigger.Enabled,"isolated test acknowledgement");
                var mode=(ComboBox)typeof(ReloadWindow).GetField("operation",privateField).GetValue(window);
                var source=(ComboBox)typeof(ReloadWindow).GetField("source",privateField).GetValue(window);
                mode.SelectedIndex=1;
                Check(!confirm.Checked && !trigger.Enabled && trigger.Text=="确认部分下载","scope switch invalidates prior confirmation");
                confirm.Checked=true;
                Check(trigger.Enabled && source.Enabled,"partial download staged");
                mode.SelectedIndex=2;
                Check(!confirm.Checked && !source.Enabled && trigger.Text=="确认卸载应用","unload cannot use edited target");
                confirm.Checked=true;
                var desired=(ApplicationImage)typeof(ReloadWindow).GetField("image",privateField).GetValue(window);
                Check(trigger.Enabled && desired.Original==desired,"unload backup equals device");
                mode.SelectedIndex=0;
                Check(!trigger.Enabled && source.Enabled && trigger.Text=="确认完整下载","return to download needs acknowledgement");
            }
            Check(app.Recipe.Expand("all").Any(x=>x.Kind=="LdCtrlRelSegment" && x.Details.Contains("Size=4096") && x.Details.Contains("Mode=1")),"merged application full segment");
            Check(app.Recipe.Expand("par").Any(x=>x.Kind=="LdCtrlRelSegment" && x.Details.Contains("Size=4096") && x.Details.Contains("Mode=0")),"merged parameter segment");
            Check(!app.Recipe.Expand("grp").Any(x=>x.Details.Contains("Size=4096")),"group plan excludes PAR segment");
            Check(app.Recipe.Expand("all").Count(x=>x.Kind=="LdCtrlRestart")==1,"one restart in template");
            var proposed=new Dictionary<string,string>();
            var analysis=ProjectReview.Analyze(app,image,bytes,proposed);
            Check(analysis.Contains("CO 1    设备 [0/0/1]") && proposed.Count==0,"empty project is not a reset");
            model.Project.Values[app.Id+"_P-2_R-6"]="15";
            ProjectReview.Analyze(app,image,bytes,proposed);
            Check(proposed.Count==1 && proposed.Values.First()=="15","project override vs live");
            model.Project.Values.Clear();
            Check(ProjectReview.Compare(app,app).Contains("共 0 项"),"version comparison");
            foreach(string mode in new[]{"all","ap1","par","grp","par,grp"})
                Console.WriteLine(mode+": "+app.Recipe.Expand(mode).Count+" steps");
            Check(model.Fields.Count(f=>f.Visible && f.Live!=null)==51,"51 visible parameter values");
            var result=BindingTables.Compile(model,actual.Links);
            Check(result.Adt.SequenceEqual(actual.Adt),"ADT matches");
            Check(result.Ast.SequenceEqual(actual.Ast),"AST matches");
            Check(result.Cot.SequenceEqual(actual.Cot),"COT matches all 276 slots");
            const BindingFlags flags=BindingFlags.Instance | BindingFlags.NonPublic;
            using(var window=new BindingEditor(model,bytes))
            {
                window.ShowInTaskbar=false; window.StartPosition=FormStartPosition.Manual;
                window.Location=new Point(-5000,-5000); window.Show(); Application.DoEvents();
                var grid=(DataGridView)typeof(BindingEditor).GetField("grid",flags).GetValue(window);
                window.Configure("unused","unused","simulated");
                Check(grid.Rows.Count==9 && grid.Rows[0].Cells[5].Value.ToString()=="0/0/1","online link grid");
                var button=(Button)typeof(BindingEditor).GetField("send",flags).GetValue(window);
                Check(!button.Enabled,"unchanged plan disabled");
                if(args.Length>4)
                {
                    using(var preview=new Bitmap(window.Width,window.Height))
                    {
                        window.DrawToBitmap(preview,new Rectangle(0,0,window.Width,window.Height));
                        preview.Save(args[4],System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
                typeof(BindingEditor).GetMethod("Allocate",flags).Invoke(window,null);
                var draft=(Dictionary<int,List<int>>)typeof(BindingEditor).GetField("draft",flags).GetValue(window);
                Check(draft.Count==9 && draft[1][0]==1 && draft[3][0]==2,"automatic fill keeps old link");
                Check(button.Enabled,"validated binding update enabled");
                draft[1].Add(55);
                var pair=BindingTables.Compile(model,draft);
                Check(pair.Links[1].SequenceEqual(new int[]{1,55}),"ordered associations");
                string quick=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"auto-quick-send.xml");
                BindingEditor.ExportShortcuts(quick,pair,model.Objects.ToDictionary(o=>o.Number));
                var sends=QuickSendStore.Load(quick);
                Check(sends.Any(item=>item.Address=="0/0/1" && item.Dpt=="1.001" && item.Value=="")
                    && sends.Any(item=>item.Dpt=="1.017" && item.Value=="1"),"shortcut export roundtrip");
                draft[3].Add(55);
                try{BindingTables.Compile(model,draft);return 1;}catch(InvalidDataException){Console.WriteLine("PASS DPT conflict");}
                typeof(BindingEditor).GetField("dirty",flags).SetValue(window,false);
                window.Close();
            }
            foreach(var ga in new[]{"0/0/1","0/6/9","31/7/255"}) Check(BindingTables.Ga(BindingTables.ParseGa(ga))==ga,"GA "+ga);
            foreach(var ga in new[]{"0/0/0","32/1/1","1/8/1","1/1/256"})
                try{BindingTables.ParseGa(ga);return 2;}catch(InvalidDataException){}
            var sw=PackageSummary.Read(args[3]).Applications[0].Model;
            sw.Recalculate(null);
            Check(sw.Project.Address=="0.1.1" && sw.Project.Values.Count==1077,"project instance");
            var problems=new List<string>();
            var mapped=sw.ProjectBindings(problems);
            Check(mapped.Count==303 && !problems.Any(),"303 project links");
            try{BindingTables.Compile(sw,mapped);return 3;}catch(InvalidDataException){Console.WriteLine("PASS hidden link protection");}
            return 0;
        }
        catch(Exception ex){Console.WriteLine(ex.Message);Console.WriteLine(ex.StackTrace);return 4;}
    }
}
