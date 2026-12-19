using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using KnxGroupMonitor;

internal static class PresetTest
{
    static T Get<T>(object w,string name){
        return (T)w.GetType().GetField(name,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(w);
    }
    static void Check(bool ok,string name){
        if(!ok)throw new Exception(name);
        Console.WriteLine("PASS "+name);
    }
    static void Edit(DataGridView table,int index,string value){
        table.CurrentCell=table[6,index];
        if(!table.BeginEdit(true))throw new Exception("could not edit");
        ((TextBox)table.EditingControl).Text=value;
        if(!table.EndEdit())throw new Exception("could not commit");
        Application.DoEvents();
    }
    [STAThread]
    static int Main(string[] args){
        try{
            Application.EnableVisualStyles();
            string dir=AppDomain.CurrentDomain.BaseDirectory;
            var app=PackageSummary.Read(args[0]).Applications.Single();
            var m=app.Model;m.Project=EtsInstance.Read(args[1],app,"1.1.1");m.Recalculate(null);
            var source=DefaultBindings.Read(DefaultBindings.BuiltIn(m.AppId),m.AppId);
            var co=m.Objects.Single(o=>o.Number==3);
            var session=new FolderBindings(m,null,source);
            session.Fill(m.Objects);
            var addresses=BindingTables.Display(session.Current,3);
            var old=source.Addresses["3/7.013/16"];
            DefaultBindings result;
            using(var w=new PresetWindow(session,co)){
                w.ShowInTaskbar=false;w.StartPosition=FormStartPosition.Manual;w.Location=new Point(-4400,-4400);
                w.Show();Application.DoEvents();
                var grid=Get<DataGridView>(w,"grid");var accept=Get<Button>(w,"accept");
                var filter=Get<CheckBox>(w,"onlySelected");var search=Get<TextBox>(w,"search");
                Check(grid.Rows.Count==2 && grid[7,1].Value.ToString()=="0/0/3" && grid[7,0].Value.ToString()=="—","two types and live binding");
                if(args.Length>2)using(var initial=new Bitmap(w.Width,w.Height)){
                    w.DrawToBitmap(initial,new Rectangle(Point.Empty,initial.Size));initial.Save(args[2]+".original.png",System.Drawing.Imaging.ImageFormat.Png);
                }
                Edit(grid,0,"0/0/3");
                Check(!accept.Enabled && !Get<Button>(w,"save").Enabled && Get<Label>(w,"note").Text.Contains("地址冲突"),"duplicate type address blocked");
                Get<Button>(w,"restore").PerformClick();
                Check(accept.Enabled && grid[6,0].Value.ToString()=="0/0/2","revert entry");
                Edit(grid,0,"3/5/60");filter.Checked=false;
                Check(grid.Rows.Count==1355,"all variants");
                search.Text="3/5/60";Check(grid.Rows.Count==1,"address filter");
                search.Clear();filter.Checked=true;Application.DoEvents();
                if(args.Length>2)using(var b=new Bitmap(w.Width,w.Height)){
                    w.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));b.Save(args[2],System.Drawing.Imaging.ImageFormat.Png);
                }
                accept.PerformClick();result=w.Result;
                Check(result!=null && result.Addresses["3/7.013/16"]==BindingTables.ParseGa("3/5/60"),"accepted typed address");
                w.Close();
            }
            session.ReplaceDefaults(result);
            Check(m.PresetsUnsaved,"pending preset flag");
            Check(source.Addresses["3/7.013/16"]==old && session.Address(3)==addresses,"previous table and current binding unchanged");
            string xml=Path.Combine(dir,"custom.xml");
            result.SaveCopy(xml);
            Check(DefaultBindings.Read(xml,m.AppId).Addresses.OrderBy(x=>x.Key).SequenceEqual(result.Addresses.OrderBy(x=>x.Key)),"XML roundtrip");
            var path=Path.Combine(dir,"preset.knxwork");
            PackageSummary.SaveWorkspace(path,app,"1.1.1",null);
            Check(!m.PresetsUnsaved,"saved preset flag");
            var reopened=PackageSummary.Read(path).Applications.Single().Model;
            var a=new FolderBindings(reopened,null,reopened.CustomDefaults);
            Check(a.Address(3)==addresses && a.Defaults.Addresses["3/7.013/16"]==BindingTables.ParseGa("3/5/60"),"project persisted without rebinding");
            reopened.Set(reopened.Fields.First(f=>f.Visible && f.Definition.Key=="P-25"),"0");
            reopened.Recalculate(null);
            var b2=new FolderBindings(reopened,null,reopened.CustomDefaults);b2.UpdateTypes(a);
            Check(b2.Address(3)=="3/5/60","changed DPT uses saved preset");
            var instance=source.Rows.First(r=>r.Instance==5 && r.Folder.Contains("逻辑"));
            var changed=source.Edit(new Dictionary<string,int>{{instance.Key,BindingTables.ParseGa("7/7/99")}});
            Check(changed.Addresses.Count==1355 && changed.Addresses.Count(p=>p.Value!=source.Addresses[p.Key])==1 &&
                changed.Addresses[instance.Key]==BindingTables.ParseGa("7/7/99"),"single module instance changed");
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
