using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using System.Drawing;
using KnxGroupMonitor;

internal class ShortcutTest
{
    const BindingFlags Hidden=BindingFlags.NonPublic|BindingFlags.Instance;
    static void Check(bool ok,string s){
        if(!ok)throw new Exception(s);Console.WriteLine("PASS "+s);
    }
    static void Action(QuickSendForm w,DataGridView g,int n,string col){
        typeof(QuickSendForm).GetMethod("GridCellContentClick",Hidden).Invoke(w,new object[]{g,new DataGridViewCellEventArgs(g.Columns[col].Index,n)});
    }
    [STAThread]
    static int Main(string[] args){
        try {
            Application.EnableVisualStyles();
            var pir=PackageSummary.Read(args[0]).Applications.Single();
            byte[] image=File.ReadAllBytes(args[1]),tables=File.ReadAllBytes(args[2]);
            var m=pir.Model;m.Recalculate(image);
            var old=BindingTables.Parse(tables);
            int writeObject=m.Objects.First(o=>o.Dpt=="1.017" && (o.Flags&20)==20).Number;
            m.StagedLinks=new Dictionary<int,List<int>>{{1,new List<int>{1,55}},{writeObject,new List<int>{2}}};
            var folder=AppDomain.CurrentDomain.BaseDirectory;
            var project=Path.Combine(folder,"pir-test-"+Guid.NewGuid().ToString("N")+".knxwork");
            PackageSummary.SaveWorkspace(project,pir,"1.1.1",tables);
            var p=ProjectShortcuts.Load(project,null);
            foreach(var r in p.Items)Console.WriteLine(r.Number+" "+r.Dpt+" "+r.Flags+" "+r.Permission+" "+r.Address+" "+r.Value);
            Check(p.Items.Where(i=>i.Number==1).All(i=>i.CanRead&&!i.CanWrite) &&
                p.Items.Where(i=>i.Number==1).Select(i=>i.Address).SequenceEqual(new[]{"0/0/1","0/0/55"}),"read only + alias order");
            Check(p.Items.Any(i=>i.Number==writeObject && i.CanWrite && i.Value=="1"),"writable enabled");
            string xml=Path.Combine(folder,"generated.xml");
            QuickSendStore.Save(xml,p.Items);var list=QuickSendStore.Load(xml);
            Check(list.Zip(p.Items,(a,b)=>a.Number==b.Number && a.Flags==b.Flags && a.Reference==b.Reference &&
                a.Application==b.Application && a.CanRead==b.CanRead && a.CanWrite==b.CanWrite).All(x=>x),"flags after save");
            list.Add(new QuickSendItem{Number=500,Flags=7,Name="Monitor",Dpt="1.001",Address="0/0/2",Value="1"});
            var calls=new List<string>();
            using(var w=new QuickSendForm(list,new Dictionary<string,GaInfo>(),null,item=>calls.Add("W"+item.Value),item=>calls.Add("R"),p)){
                w.ShowInTaskbar=false;w.StartPosition=FormStartPosition.Manual;w.Location=new Point(-4500,-4500);w.Show();Application.DoEvents();
                var grid=(DataGridView)typeof(QuickSendForm).GetField("grid",Hidden).GetValue(w);
                int n=list.FindIndex(i=>i.CanWrite && i.Value=="1");
                Check(grid.Rows[0].Cells["send"] is DataGridViewTextBoxCell && grid.Rows[0].Cells["value"].ReadOnly,"disabled write");
                Action(w,grid,0,"send");Action(w,grid,list.Count-1,"read");Action(w,grid,list.Count-1,"send");
                Check(calls.Count==0,"monitor and read-only callbacks blocked");
                Action(w,grid,0,"read");Action(w,grid,n,"send");
                Check(calls.SequenceEqual(new[]{"R","W1"}),"read and write callbacks");
                m.StagedLinks[1].Add(56);
                PackageSummary.SaveWorkspace(project,pir,"1.1.1",tables);
                Action(w,grid,n,"send");Check(calls.Count==2 && !grid.Enabled,"stale source blocked");
                w.Close();
            }
            File.Delete(project);
            string manual=Path.Combine(folder,"manual.xml");
            File.WriteAllText(manual,"<quick-sends><item name='test' address='0/0/1' dpt='1.001' value='1'/></quick-sends>");
            var manualItem=QuickSendStore.Load(manual).Single();
            Check(!manualItem.Generated && manualItem.CanRead && manualItem.CanWrite,"legacy manual profile");
            File.WriteAllText(manual,"<quick-sends><item name='CO 4 Status · 可读' address='0/1/1' dpt='1.001' value='1'/></quick-sends>");
            var legacy=QuickSendStore.Load(manual).Single();
            Check(legacy.Generated && legacy.CanRead && !legacy.CanWrite,"legacy read-only generated item");
            m.StagedLinks=old.Links;m.Set(m.Fields.Single(f=>f.Visible && f.Definition.Key=="P-7"),"1");m.Recalculate(image);
            m.StagedLinks.Add(240,new List<int>{1559});
            Check(ProjectShortcuts.Create(m).Items.Any(i=>i.Number==240),"enabled RTC");
            m.Draft.Clear();m.Recalculate(image);
            var inactive=ProjectShortcuts.Create(m);
            Check(!inactive.Items.Any(i=>i.Number==240) && inactive.Inactive.Contains("CO 240") && m.StagedLinks.ContainsKey(240),"hidden RTC excluded without deleting draft");
            var sw=ProjectShortcuts.Load(args[3],null);
            Console.WriteLine("SW: "+sw.ObjectCount+" bound, "+sw.Inactive.Count+" excluded, "+sw.Items.Count+" items");
            Check(sw.Items.Count==45 && sw.ObjectCount==29 && sw.Inactive.Count==274,"switch projection");
            Check(!sw.Items.Any(i=>i.Address=="0/1/1") && sw.Items.Any(i=>i.Number==25 && i.Address=="0/7/4"),"CH1 heating status");
            var switchApp=PackageSummary.Read(args[3]).Applications.Single();
            var switchModel=switchApp.Model;
            switchModel.Recalculate(null);
            var mode=switchModel.Fields.First(f=>f.Visible && f.Definition.Key=="P-34");
            Check(mode.Value=="1","CH1 project mode before");
            switchModel.Set(mode,"0");switchModel.Recalculate(null);
            var changed=ProjectShortcuts.Create(switchModel);
            Check(changed.Items.Any(i=>i.Number==4 && i.Address=="0/1/1" && i.CanRead && !i.CanWrite) &&
                changed.Items.Any(i=>i.Number==5 && i.Address=="0/1/2" && i.CanWrite && i.Value=="1") &&
                !changed.Items.Any(i=>i.Number==25),"switch mode restores CO 4/5 and hides CO 25");
            var switched=Path.Combine(folder,"switch-mode.knxwork");
            PackageSummary.SaveWorkspace(switched,switchApp,"0.1.1",null);
            var reopened=ProjectShortcuts.Load(switched,null);
            Check(reopened.Items.Select(i=>i.Reference+" "+i.Address+" "+i.Value).SequenceEqual(
                changed.Items.Select(i=>i.Reference+" "+i.Address+" "+i.Value)),"switch-mode saved project");
            var used=sw.Items.Select(i=>i.Number).Distinct().Count();
            Check(used==sw.ObjectCount && sw.Items.All(i=>!sw.Inactive.Any(s=>s.EndsWith("    "+i.Reference.Substring(sw.Application.Length+1)))),"object references");
            QuickSendStore.Save(Path.Combine(folder,"switch.xml"),sw.Items);
            if(args.Length>4){
                using(var w=new QuickSendForm(sw.Items,new Dictionary<string,GaInfo>(),null,item=>{},item=>{},sw)){
                    w.ShowInTaskbar=false;w.StartPosition=FormStartPosition.Manual;w.Location=new Point(-4500,-4500);w.Show();Application.DoEvents();
                    using(var b=new Bitmap(w.Width,w.Height)){
                        w.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));b.Save(args[4],System.Drawing.Imaging.ImageFormat.Png);
                    }
                    w.Close();
                }
            }
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
