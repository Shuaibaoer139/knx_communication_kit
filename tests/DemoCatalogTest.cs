using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using KnxGroupMonitor;

public class DemoCatalogTest
{
    static T Field<T>(object o,string name) {
        return (T)o.GetType().GetField(name,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(o);
    }
    static void Check(bool ok,string detail) {if(!ok)throw new InvalidDataException(detail);}
    static void CheckEvidence(string file) {
        int rounds=0,bytes=0;
        using(var input=File.OpenRead(file))
        using(var zip=new ZipArchive(input,ZipArchiveMode.Read)){
            foreach(var product in DemoProduct.Products.Take(4)) // Legacy 11-round archive
            foreach(var plan in product.Plans)
            foreach(var label in product.Number=="166" && plan.Id=="default"?new[]{"default","return"}:new[]{plan.Id}){
                for(int i=1;i<=4;i++){
                    string key=product.Number+"/"+label+"/readback-"+i+".bin";
                    var entry=zip.GetEntry(key);
                    Check(entry!=null && entry.Length==plan.Data[i].Length,key);
                    using(var stream=entry.Open())
                    using(var data=new MemoryStream()){
                        stream.CopyTo(data);
                        Check(plan.Data[i].SequenceEqual(data.ToArray()),"mismatch "+key);
                        bytes+=plan.Data[i].Length;
                    }
                }
                rounds++;
            }
        }
        Check(rounds==11,"evidence rounds");
        Console.WriteLine("PASS hardware archive "+rounds+" rounds, 44 segments, "+bytes+" bytes");
    }
    static void InspectOnly(string exe,string cp,bool live) {
        using(var window=new DemoWindow(exe,cp,"1.1.1","1.0.65","auto",live?DemoProduct.Products[0]:null)){
            window.ShowInTaskbar=false;window.StartPosition=FormStartPosition.Manual;
            window.Location=new Point(-5500,-5500);window.Show();Application.DoEvents();
            var inspect=Field<Button>(window,"inspect");var send=Field<Button>(window,"send");
            var plans=Field<ComboBox>(window,"plans");
            Check(inspect.Enabled && !send.Enabled,"initial actions");
            // This harness pumps DoEvents without Application.Run, which normally provides this context.
            System.Threading.SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            inspect.PerformClick();
            var timeout=DateTime.UtcNow.AddSeconds(60);
            while(Field<bool>(window,"busy") && DateTime.UtcNow<timeout){Application.DoEvents();System.Threading.Thread.Sleep(10);}
            Check(!Field<bool>(window,"busy"),"read timed out");
            string status=Field<Label>(window,"status").Text;
            var log=File.ReadAllText(Path.Combine(Field<string>(window,"lastDirectory"),"session.log"));
            Check(!log.Contains(" EVENT ") && !log.Contains(" WROTE ") && !log.Contains("BACKUP|"),"unexpected operation");
            if(cp=="auto222"){
                Check(send.Enabled && ((DemoProduct)Field<ComboBox>(window,"products").SelectedItem).Number=="222","auto matched ARED Secure");
            }else if(live){
                Check(!send.Enabled && log.Contains("DEVICE|07B0|0337|0337008100|0000000040|1") && status.Contains("不匹配"),status+" "+log);
                Console.WriteLine("PASS live PIR vs Timer mismatch, download disabled");
            }else{
                Check(send.Enabled==(cp=="factory"||cp=="custom"),"action after "+cp+" "+status);
                plans.SelectedIndex=1;
                Check(!send.Enabled,"recheck required");
            }
            window.Close();
        }
    }
    [STAThread]
    public static int Main(string[] args)
    {
        try {
            Application.EnableVisualStyles();
            if(args[0]=="-cp"){
                Check(args.Length==7 && args[2]=="DemoDatabaseLoad" && args[3]=="inspect","unexpected command");
                if(args[5]=="auto")Console.WriteLine("AUTO_PRODUCT|"+(args[1]=="auto222"?"222":"166"));
                if(args[1]=="auto222"){
                    Console.WriteLine("DEVICE|07B0|0337|033700DE00|0000000060|1");
                    Console.WriteLine("PRECHECK|factory");return 0;
                }
                Console.WriteLine("DEVICE|07B0|0337|033700A600|0000000050|1");
                Console.WriteLine("PRECHECK|"+args[1]);
                return args[1]=="error"?1:0;
            }
            var products=DemoProduct.Products;
            Check(products.Count==11 && products.Sum(d=>d.Plans.Count)==17,"catalog count");
            string[] sub={"Timer-BATM82","Gateway-BTPG-NonSecure","Gateway-DALI2-NonSecure/1F-0080","Gateway-DALI2-NonSecure",
                "SwitchActuator-ARED-NonSecure/3F-0060","SwitchActuator-ARED-NonSecure","SwitchActuator-ARED-Secure/3F-0060","SwitchActuator-ARED-Secure",
                "Gateway-BTPG-Secure","Gateway-DALI2-Secure/1F-0080","Gateway-DALI2-Secure"};
            using(var window=new DemoWindow("unused","unused","1.1.1","1.0.65","auto"))
            {
                window.ShowInTaskbar=false;window.StartPosition=FormStartPosition.Manual;
                window.Location=new Point(-5500,-5500);window.Show();Application.DoEvents();
                var picker=Field<ComboBox>(window,"products");var plans=Field<ComboBox>(window,"plans");
                var tabs=Field<TabControl>(window,"tabs");var grid=Field<DataGridView>(window,"grid");
                var query=Field<TextBox>(window,"search");
                for(int i=0;i<products.Count;i++) {
                    var product=products[i];
                    if(args[0]!="-"){
                        var project=Directory.GetFiles(Path.Combine(args[0],sub[i]),"*.knxproj").Single();
                        Check(DemoProduct.MatchProject(project)==product,"file mismatch "+product.Number);
                    }
                    picker.SelectedIndex=i;
                    product.Stage(args[1]);
                    foreach(var p in product.Plans){
                        plans.SelectedItem=p;tabs.SelectedIndex=0;
                        Check(grid.Rows.Count==p.Fields.Count && grid.ReadOnly,"fields");
                        query.Text=p.Fields.First()[1];
                        Check(grid.Rows.Count>=1 && grid.Rows.Count<p.Fields.Count,"filter");
                        query.Clear();tabs.SelectedIndex=1;
                        Check(grid.Rows.Count==p.Objects.Count,"objects");
                        tabs.SelectedIndex=2;Check(grid.Rows.Count==4,"segments");
                        Check(!Field<Button>(window,"send").Enabled,"unchecked target");
                        tabs.SelectedIndex=3;Check(grid.Rows.Count==3,"hashes");
                        if(args.Length>2 && args[2]!="-"){
                            string plan=Path.Combine(args[2],product.Number,p.Id);
                            for(int j=1;j<=4;j++)Check(File.ReadAllBytes(Path.Combine(plan,j+".bin")).SequenceEqual(p.Data[j]),"field data");
                        }
                        Console.WriteLine("PASS "+product.Number+" "+p.Id+" "+p.Fields.Count+" fields, "+p.Slots+" slots");
                    }
                }
                tabs.SelectedIndex=0;
                if(args.Length>3 && args[3]!="-"){
                    Application.DoEvents();
                    using(var b=new Bitmap(window.Width,window.Height)){
                        window.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));
                        b.Save(args[3],System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
                window.Close();
            }
            using(var bad=new DemoWindow("unused","unused","1.1.2","1.0.65","auto"))
                Check(!Field<Button>(bad,"inspect").Enabled && !Field<Button>(bad,"send").Enabled,"physical address guard");
            if(args.Length>4 && args[4]!="-")CheckEvidence(args[4]);
            foreach(var value in new[]{"default","custom","factory","unknown","error","auto222"})
                InspectOnly(Application.ExecutablePath,value,false);
            Console.WriteLine("PASS simulated action states");
            if(args.Length==7)InspectOnly(args[5],args[6],true);
            Console.WriteLine("DEMO_CATALOG_PASS");return 0;
        } catch(Exception e) {Console.WriteLine(e.Message+"\n"+e.StackTrace);return 1;}
    }
}
