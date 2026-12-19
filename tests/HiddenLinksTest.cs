using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using KnxGroupMonitor;

internal static class HiddenLinksTest
{
    static void Require(bool test,string name){if(!test)throw new Exception(name);}
    static T Get<T>(object target,string key){
        return (T)target.GetType().GetField(key,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(target);
    }
    static void Reject(Action action,string text){
        try{action();throw new Exception("unexpected pass "+text);}
        catch(InvalidDataException ex){Require(ex.Message.Contains(text),ex.Message);}
    }
    static void Capture(Form form,string path){
        using(var image=new Bitmap(form.Width,form.Height)){
            form.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));
            image.Save(path,System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    static void Show(Form w){
        w.ShowInTaskbar=false;w.StartPosition=FormStartPosition.Manual;w.Location=new Point(-5500,-5500);w.Show();Application.DoEvents();
    }
    [STAThread]
    public static int Main(string[] args){
        try {
            Application.EnableVisualStyles();
            var app=PackageSummary.Read(args[0]).Applications.Single();
            var p=File.ReadAllBytes(args[1]);var t=File.ReadAllBytes(args[2]);
            var m=app.Model;
            var defs=DefaultBindings.Read(DefaultBindings.BuiltIn(app.Id),app.Id);
            m.Recalculate(p);
            m.Set(m.Fields.First(f=>f.Visible && f.Definition.Key=="P-7"),"1");m.Recalculate(p);
            var setup=new FolderBindings(m,t,defs);
            setup.Bind(240,"0/6/1, 0/6/2");
            var configured=ApplicationImage.Compose(app,p,t,false);
            m.StagedLinks=null;m.Draft.Clear();m.Recalculate(configured.Parameters);
            var live=new FolderBindings(m,configured.Tables,defs);
            Require(live.Hidden(false).Length==0,"initial bindings");
            m.Set(m.Fields.First(f=>f.Visible && f.Definition.Key=="P-7"),"0");m.Recalculate(configured.Parameters);
            var edited=new FolderBindings(m,configured.Tables,defs);edited.UpdateTypes(live);
            Require(edited.Hidden(true).SequenceEqual(new[]{240}),"PIR hidden");
            Reject(()=>ApplicationImage.Compose(app,configured.Parameters,configured.Tables,false),"CO 240");
            using(var w=new HiddenBindingsWindow(edited)){
                Show(w);
                var grid=Get<DataGridView>(w,"grid");
                Require(grid.Rows.Count==1 && (string)grid[5,0].Value=="0/6/1, 0/6/2" &&
                    (string)grid[6,0].Value=="0/6/1, 0/6/2","two addresses and online trace");
                Capture(w,Path.Combine(args[4],"pir-hidden.png"));
                w.Close();
            }
            Require(edited.Current.ContainsKey(240) && m.StagedLinks==null,"cancel modified draft");
            var copy=Path.Combine(args[4],"hidden.knxwork");
            PackageSummary.SaveWorkspace(copy,app,"1.1.1",configured.Tables);
            var reopened=PackageSummary.Read(copy).Applications.Single().Model;
            var review=new FolderBindings(reopened,null,defs);
            Require(review.Hidden(true).SequenceEqual(new[]{240}) && review.Known[240].Dpt==live.Known[240].Dpt,"saved metadata");
            Reject(()=>edited.RemoveInactive(new[]{1,240}),"对象已变化");
            edited.RemoveInactive(new[]{240});
            var accepted=ApplicationImage.Compose(app,configured.Parameters,configured.Tables,false);
            Require(!BindingTables.Parse(accepted.Tables).Links.ContainsKey(240) && edited.Current.ContainsKey(1),"unrelated binding lost");
            edited.Undo();
            Require(edited.Current[240].SequenceEqual(live.Current[240]) && m.StagedLinks==null,"undo and send order");
            m.Draft.Clear();m.Recalculate(configured.Parameters);
            var back=new FolderBindings(m,configured.Tables,defs);back.UpdateTypes(edited);
            Require(back.Hidden(false).Length==0 && back.Current[240].SequenceEqual(live.Current[240]),"reenable");
            Console.WriteLine("HIDDEN_PIR_PASS deferred, blocked compile, local removal, undo, re-enable, reopen");
            var sw=PackageSummary.Read(args[3]).Applications.Single().Model;
            sw.Recalculate(null);
            var initial=new FolderBindings(sw,null,null);
            Require(initial.Hidden(false).Length==274 && initial.Hidden(true).Length==0,"inactive source rows");
            using(var w=new HiddenBindingsWindow(initial)){
                Show(w);
                Require(!Get<Button>(w,"remove").Enabled,"unwanted selection");
                w.Close();
            }
            sw.Set(sw.Fields.First(f=>f.Visible && f.Definition.Key=="P-34"),"0");sw.Recalculate(null);
            var changed=new FolderBindings(sw,null,null);changed.UpdateTypes(initial);
            Require(changed.Hidden(true).OrderBy(n=>n).SequenceEqual(new[]{21,24,25}),"scope");
            using(var w=new HiddenBindingsWindow(changed)){
                Show(w);
                var grid=Get<DataGridView>(w,"grid");var all=Get<CheckBox>(w,"includeOld");
                Require(grid.Rows.Count==3,"recent only");
                Capture(w,Path.Combine(args[4],"switch-hidden.png"));
                all.Checked=true;
                Require(grid.Rows.Count==changed.Hidden(false).Length && !Convert.ToBoolean(grid[0,3].Value),"older rows marked");
                grid[0,3].Value=true;
                all.Checked=false;grid[0,1].Value=false;
                Get<Button>(w,"remove").PerformClick();
                Require(w.SelectedNumbers.SequenceEqual(new[]{21,25}),"selected only");
                changed.RemoveInactive(w.SelectedNumbers);
                Require(changed.Current.Count==301 && changed.Current.ContainsKey(24) && changed.Current.ContainsKey(4),"unrelated entry changed");
            }
            Console.WriteLine("HIDDEN_SWITCH_PASS 274 existing, 3 newly hidden, filtered removal only");
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
