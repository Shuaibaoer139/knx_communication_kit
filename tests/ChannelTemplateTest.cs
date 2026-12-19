using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using KnxGroupMonitor;
using System.Reflection;
using System.Windows.Forms;
using System.Drawing;

internal class ChannelTemplateTest
{
    static void Require(bool ok,string detail){if(!ok)throw new Exception(detail);}
    static T Get<T>(ChannelWindow w,string name){
        return (T)typeof(ChannelWindow).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(w);
    }
    static string Map(Dictionary<string,string> map){return String.Join("|",map.OrderBy(p=>p.Key).Select(p=>p.Key+"="+p.Value));}
    static string Snapshot(DynamicModel m,int channel){
        var template=ChannelTemplate.Capture(m,channel);
        return Map(template.Values.ToDictionary(p=>p.Key,p=>p.Value.Value));
    }
    static string Links(DynamicModel m){
        var issues=new List<string>();
        var bindings=m.StagedLinks??m.ProjectBindings(issues);
        Require(issues.Count==0,"binding errors");
        return String.Join("|",bindings.OrderBy(p=>p.Key).Select(p=>p.Key+"="+String.Join(",",p.Value)));
    }
    static void Reject(Action action,string reason){
        try{action();}catch(InvalidDataException){return;}
        throw new Exception("accepted "+reason);
    }
    [STAThread]
    public static int Main(string[] args){
        try{
            Application.EnableVisualStyles();
            var app=PackageSummary.Read(args[0]).Applications.Single();
            var m=app.Model;m.Recalculate(null);
            string dir=args[1];Directory.CreateDirectory(dir);
            var channels=ChannelTemplate.Channels(m);
            Require(channels.SequenceEqual(Enumerable.Range(1,12)),"channels "+String.Join(",",channels));
            var a=ChannelTemplate.Capture(m,1);
            var b=ChannelTemplate.Capture(m,2);
            Console.WriteLine("A "+Snapshot(m,1)+"\nB "+Snapshot(m,2));
            var originals=channels.ToDictionary(n=>n,n=>Snapshot(m,n));
            var links=Links(m);
            var file=Path.Combine(dir,"heating.knxchannel");a.Save(file);
            b.Save(Path.Combine(dir,"switch.knxchannel"));
            var imported=ChannelTemplate.Load(file,m);
            using(var w=new ChannelWindow(m)){
                w.ShowInTaskbar=false;w.StartPosition=FormStartPosition.Manual;w.Location=new Point(-5000,-5000);
                w.Show();Application.DoEvents();
                var targets=Get<CheckedListBox>(w,"targets");var apply=Get<Button>(w,"apply");
                Require(targets.Items.Count==11 && !apply.Enabled,"initial window");
                foreach(int index in new[]{0,1,9})targets.SetItemChecked(index,true);
                Require(apply.Enabled && Get<Label>(w,"summary").Text.Contains("17") &&
                    Get<TextBox>(w,"preview").Text.Contains("CO 29"),"preview controls");
                if(args.Length>2)using(var bmap=new Bitmap(w.Width,w.Height)){
                    w.DrawToBitmap(bmap,new Rectangle(Point.Empty,bmap.Size));
                    bmap.Save(args[2],System.Drawing.Imaging.ImageFormat.Png);
                }
                Get<ComboBox>(w,"source").SelectedIndex=1;
                Require(!apply.Enabled && targets.CheckedItems.Count==0,"invalidated");
                var select=typeof(ChannelWindow).GetMethod("SelectAll",BindingFlags.Instance|BindingFlags.NonPublic);
                select.Invoke(w,new object[]{true});Require(targets.CheckedItems.Count==11 && apply.Enabled,"select all");
                select.Invoke(w,new object[]{false});Require(!apply.Enabled && targets.CheckedItems.Count==0,"clear");
                w.Close();
            }
            Require(m.Draft.Count==0 && !m.Unsaved,"cancel changed state");
            Console.WriteLine("PASS preview, select, clear, switch source, cancel");
            var preview=imported.Preview(m,new[]{2,3,11});
            Console.WriteLine("PREVIEW changes="+preview.Changes+" hide="+preview.Hidden.Length+" show="+preview.Enabled.Length);
            File.WriteAllText(Path.Combine(dir,"preview.txt"),preview.Preview,Encoding.UTF8);
            Require(!m.Unsaved && m.Draft.Count==0 && channels.All(n=>originals[n]==Snapshot(m,n)),"preview changed state");
            Require(preview.Changes>0 && preview.Hidden.Length>0 && preview.Enabled.Length>0,"missing affected objects");
            preview.Apply(m);
            Require(m.Unsaved && m.UndoSnapshot!=null && m.Draft.Count==preview.Changes,"apply");
            Require(!m.Fields.Any(f=>f.Changed && (f.Definition.Symbol??"").EndsWith("_Description")),"description");
            Require(links==Links(m),"addresses");
            foreach(var n in channels)Require(Snapshot(m,n)==originals[new[]{2,3,11}.Contains(n)?1:n],"destination "+n);
            var workspace=Path.Combine(dir,"channels.knxwork");
            PackageSummary.SaveWorkspace(workspace,app,"0.1.1",null);
            var reopened=PackageSummary.Read(workspace).Applications.Single().Model;
            Require(links==Links(reopened) && channels.All(n=>Snapshot(m,n)==Snapshot(reopened,n)),"reopened workspace");
            Require(ProjectShortcuts.Create(reopened).Items.Any(x=>x.Number==50 && x.Address=="0/7/11"),"CH2 active heating");
            Reject(()=>preview.Apply(m),"stale changes");
            m.RestoreDraft(m.UndoSnapshot);m.UndoSnapshot=null;m.Recalculate(null);
            Require(links==Links(m) && m.Draft.Count==0 && channels.All(n=>Snapshot(m,n)==originals[n]),"undo");
            var reverse=b.Preview(m,new[]{1,12});reverse.Apply(m);
            Require(Snapshot(m,1)==originals[2] && Snapshot(m,12)==originals[2],"switch reverse");
            Console.WriteLine("PASS independent channels, bindings, reopen, undo, reverse, stale");
            string saved=Map(m.Draft);
            Reject(()=>a.Preview(m,new[]{0,1}),"invalid channel");
            var bad=ChannelTemplate.Capture(m,2);
            bad.Values["WorkMode"].Value="100";
            Reject(()=>bad.Preview(m,new[]{3,4}),"bad value");
            var foreign=Path.Combine(dir,"foreign.knxchannel");
            File.WriteAllText(foreign,File.ReadAllText(file).Replace(a.Hash,"bad"));
            Reject(()=>ChannelTemplate.Load(foreign,m),"foreign source");
            Require(saved==Map(m.Draft),"failed preview changed draft");
            Console.WriteLine("PASS wrong source, wrong destination, invalid value, rollback");
            var edited=PackageSummary.Read(args[0]).Applications.Single().Model;
            edited.Recalculate(null);
            var on=edited.Fields.First(f=>f.Visible && f.Definition.Symbol=="CH2_OutputStateForTelegram1");
            edited.Set(on,on.Value=="0"?"1":"0");edited.Recalculate(null);
            string prior=Map(edited.Draft);
            Reject(()=>a.Preview(edited,new[]{2,3}),"hide pending switch parameter");
            Require(Map(edited.Draft)==prior && edited.Unsaved,"rollback pre-existing edit");
            Console.WriteLine("PASS preserve pending edits");
            foreach(var template in new[]{a,b}){
                var all=PackageSummary.Read(args[0]).Applications.Single().Model;all.Recalculate(null);
                var p=template.Preview(all,channels.Where(ch=>ch!=template.Source));
                p.Apply(all);
                Require(channels.All(ch=>Snapshot(all,ch)==originals[template.Source]),"all channels");
                Require(template.Preview(all,channels).Changes==0,"reapplying same template");
                Require(Links(all)==links,"global copy changed bindings");
            }
            Console.WriteLine("PASS 12 matching channels in each mode and repeated copy");
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
