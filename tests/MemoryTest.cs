using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Reflection;
using KnxGroupMonitor;

internal static class MemoryTest
{
    static T Get<T>(object obj,string name){
        return (T)obj.GetType().GetField(name,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(obj);
    }
    static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
    static void Reject(Action action){
        try{action();}catch(InvalidDataException){return;}
        throw new Exception("invalid data accepted");
    }
    static void Window(ApplicationSummary app,MemoryMap view,string path){
        using(var w=new MemoryWindow(app,null,view)){
            w.StartPosition=FormStartPosition.Manual;w.Location=new Point(-4400,-4400);
            w.ShowInTaskbar=false;w.Show();Application.DoEvents();
            var grid=Get<DataGridView>(w,"grid");var query=Get<TextBox>(w,"query");
            var changed=Get<CheckBox>(w,"changed");var segment=Get<ComboBox>(w,"segment");
            var detail=Get<TextBox>(w,"detail");
            Check(grid.ReadOnly && grid.RowCount==view.ChangedCount,"filtered count");
            if(path!=null){
                using(var b=new Bitmap(w.Width,w.Height)){
                    w.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));
                    b.Save(path,System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            changed.Checked=false;
            Check(grid.RowCount==view.Cells.Count,"full view");
            query.Text="0x229A";Check(grid.RowCount==1 && detail.Text.Contains("P-3") && detail.Text.Contains("P-4"),"address");
            query.Text="P-3";Check(grid.RowCount==1 && grid[1,0].Value.ToString()=="0x229A","exact parameter id");
            query.Text="P-22";Check(grid.RowCount==2,"multi-byte");
            segment.SelectedItem="PAR";query.Text="2";Check(grid.RowCount==1 && grid[1,0].Value.ToString()=="0x229A","offset");
            query.Text="0xF000";Check(grid.RowCount==0 && detail.Text=="","clear stale selection");
            w.Close();
        }
    }
    [STAThread]
    public static int Main(string[] args){
        try{
            Application.EnableVisualStyles();
            var app=PackageSummary.Read(args[0]).Applications.Single();var m=app.Model;
            var dir=args[1];var first=MemoryMap.FromDirectory(app,null,Path.Combine(dir,"cycle.plan"));
            Check(first.Cells.Count==4660 && first.ChangedCount==1 && first.UnmappedCount==0,"one change");
            var par=first.Original;
            Check(first.Cells[1].Hex=="0x2299" && first.Cells[1].Old=="1E" && first.Cells[1].New=="0F"
                && first.Cells[1].Bits=="00010001" && first.Cells[1].Summary.Contains("P-2 "),"P-2 bits");
            var source=(byte[])par.Clone();source[2]^=16;
            var high=new MemoryMap(app,null,par,source,"A","B");
            Check(high.Cells[2].Summary.Contains("P-4 ") && !high.Cells[2].Summary.Contains("P-3 "),"P-4 mask");
            source[2]=(byte)(par[2]^1);
            var low=new MemoryMap(app,null,par,source,"A","B");
            Check(low.Cells[2].Fields.Any(f=>f.Key=="P-3" && f.StaticOnly && f.Place.Mask==15),"static definition");
            Check(low.Cells[2].Summary.Contains("P-3 ") && !low.Cells[2].Summary.Contains("P-4 "),"P-3 mask");
            source[4095]^=128;
            var unknown=new MemoryMap(app,null,par,source,"A","B");
            Check(unknown.Cells[4095].Unmapped==128,"unmapped");
            m.Recalculate(par);
            m.Set(m.Fields.First(f=>f.Visible && f.Definition.Key=="P-2"),"15");
            var draft=new MemoryMap(app,par,par,null,"A","B");
            Check(draft.Result.SequenceEqual(first.Result) && m.Draft.Count==1 && m.Compile(true).After.SequenceEqual(first.Result),"draft retained");
            m.Draft.Clear();m.Recalculate(null);
            Reject(()=>new MemoryMap(app,null,par,new byte[12],"A","B"));
            Reject(()=>MemoryMap.ReadParameterFile(Path.Combine(dir,"cycle.plan","expected","bindings.bin")));
            string damaged=Directory.CreateDirectory(Path.Combine(dir,"bad-digest","expected")).FullName;
            File.WriteAllBytes(Path.Combine(damaged,"parameters.bin"),par);
            File.WriteAllBytes(Path.Combine(damaged,"bindings.bin"),File.ReadAllBytes(Path.Combine(dir,"cycle.plan","expected","bindings.bin")));
            File.WriteAllText(Path.Combine(damaged,"digest.txt"),"mismatch");
            Reject(()=>MemoryMap.FromDirectory(app,null,Path.Combine(dir,"bad-digest")));
            var growth=MemoryMap.FromDirectory(app,null,Path.Combine(dir,"enable-rtc.plan"));
            Check(growth.Cells.Any(c=>c.Segment=="AST" && c.Old=="—" && c.Meaning.Contains("CO 240") && c.Meaning.Contains("0/6/23")),"association growth");
            Check(growth.Cells.Any(c=>c.Segment=="COT" && c.Meaning.Contains("CO 240") && c.Changed),"CO activation");
            var shrink=MemoryMap.FromDirectory(app,null,Path.Combine(dir,"remove-alias.plan"));
            Check(shrink.Cells.Count(c=>c.New=="—")==6,"shrink");
            var output=growth.Export(dir);
            foreach(var pair in growth.To)
                Check(File.ReadAllBytes(Path.Combine(output,pair.Key+"-after.bin")).SequenceEqual(pair.Value),"export");
            Window(app,growth,args.Length>2?args[2]:null);
            Console.WriteLine("PASS memory search, high/low bits, draft isolation, unknown bits, growth, shrink, export");
            Console.WriteLine("MEMORY_EXPORT="+output);
            if(args.Length>3){
                foreach(var name in new[]{"variant-1","variant-2","variant-3","variant-3-restore"}){
                    var trial=Path.Combine(args[3],name);
                    var map=MemoryMap.FromDirectory(app,null,trial);
                    var folder=map.Export(dir);
                    var proof=Directory.GetDirectories(trial,"readback-*").Single();
                    int i=0;
                    foreach(string seg in new[]{"ADT","AST","COT","PAR"}){
                        byte[] real=File.ReadAllBytes(Path.Combine(proof,"object-"+(++i)+".bin"));
                        Check(real.SequenceEqual(File.ReadAllBytes(Path.Combine(folder,seg+"-after.bin"))),"hardware "+name+" "+seg);
                    }
                    Console.WriteLine("MEMORY_MATCH "+name+" "+map.ChangedCount+" changes, "+map.UnmappedCount+" unmapped, "+folder);
                }
            }
            return 0;
        }catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
