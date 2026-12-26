using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using KnxGroupMonitor;
internal static class DeviceHomeTest {
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Get<T>(object w,string name){return (T)w.GetType().GetField(name,Flags).GetValue(w);}
    static void Check(bool pass,string reason){if(!pass)throw new Exception(reason);}
    static void Reject(Action act){
        try{act();}catch(InvalidDataException){return;}
        throw new Exception("matched wrong product");
    }
    [STAThread]public static int Main(string[] args){
        try{Run(args);return 0;}catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}
    }
    static void Run(string[] args){
        var file=PackageSummary.Read(args[0]);
        var device=FoundDevice.Parse("1.1.2","RESULT|DEVICE|1.1.2|07B0|008500B310|3143534D534932344641|00435300B301");
        Check(device!=null && device.Order=="1CSMSI24FA" && device.Match(file).Id=="M-0085_A-00B3-10-A999","identity");
        Check(FoundDevice.Parse("1.1.3","RESULT|DEVICE|1.1.2|07B0|008500B310||")==null,"wrong reply");
        Check(FoundDevice.Parse("1.1.2","RESULT|DEVICE|1.1.2|07B0|00||")==null,"short response");
        var wrong=FoundDevice.Parse("1.1.2","RESULT|DEVICE|1.1.2|07B0|008500B311||");
        Reject(()=>wrong.Match(file));
        var h=new ProductHistory(null);
        string folder=Path.Combine(Path.GetTempPath(),"comm-history-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string index=Path.Combine(folder,"recent.txt"), copy=Path.Combine(folder,"duplicate.knxprod");
        try{
            File.Copy(args[0],copy);
            var cache=new ProductHistory(index);
            cache.Remember(file);
            cache.Remember(copy,new[]{device.ApplicationKey});
            for(int j=0;j<30;j++)cache.Remember(Path.Combine(folder,j+".knxproj"),new[]{device.ApplicationKey});
            var again=new ProductHistory(index);again.RefreshCatalog(device);
            Check(again.Candidates(device).Length==2 && again.Details(device).Count()==2,"multiple same-application products");
            File.Delete(copy);again.RefreshCatalog(device);
            Check(again.Candidates(device).Length==1 && again.Details(device).Count()==1,"disappeared product");
            File.Copy(args[0],copy);
            var duplicate=again.Entries.First(e=>e.File==copy);
            duplicate.Products=new[]{new ProductInfo{Program=device.Program,Order=device.Order,Name="Exact"}};
            Check(again.Candidates(device).SequenceEqual(new[]{copy}),"exact order preferred");
            File.WriteAllText(copy,"invalid package");duplicate.Modified=0;
            again.RefreshCatalog(device);
            Check(!again.Candidates(device).Contains(copy),"corrupt replacement must not match");
        }finally{
            File.Delete(copy);File.Delete(index);Directory.Delete(folder);
        }
        var info=file.Products().Single(x=>x.Program==device.Program);
        Check(info.Vendor=="GVS" && info.Name=="Multifunctional Sensor","vendor and catalog linkage");
        var detail=h.Catalog.Resolve(device,new[]{info});
        Check(detail.Product=="多功能传感器" && detail.Model=="1CSMSI24FA" && detail.Status=="在线","GVS field product");
        var mismatch=FoundDevice.Parse("1.1.2","RESULT|DEVICE|1.1.2|07B0|008500B310|3143534D534932344641|00435300B302|0085");
        Check(mismatch.Conflict,"hardware mismatch");
        Reject(()=>mismatch.Match(file));
        var vendorMismatch=FoundDevice.Parse("1.1.2","RESULT|DEVICE|1.1.2|07B0|008500B310|||0337");
        Reject(()=>vendorMismatch.Match(file));
        var unknown=FoundDevice.Parse("1.1.3","RESULT|DEVICE|1.1.3|07B0|1234000102|FFFFFFFFFFFFFFFFFFFF|FFFFFFFFFFFF|1234");
        Check(unknown.Order=="" && unknown.Hardware=="" && h.Catalog.Resolve(unknown,new ProductInfo[0]).Product=="未识别","unprogrammed values");
        var partial=FoundDevice.Parse("1.1.4","RESULT|DEVICE|1.1.4|07B0||4441303456314E313030||0337");
        Check(h.Catalog.Resolve(partial,new ProductInfo[0]).Status=="仅订货号","order only");
        var dimmer=FoundDevice.Parse("1.1.4","RESULT|DEVICE|1.1.4|07B0|0337F12303|4441303856314E313030||0337");
        Check(h.Catalog.Resolve(dimmer,new ProductInfo[0]).Product.Contains("8 路") && !dimmer.Conflict,"8 channel");
        var badDimmer=FoundDevice.Parse("1.1.4","RESULT|DEVICE|1.1.4|07B0|0337F12303|4441303456314E313030||0337");
        Check(badDimmer.Conflict,"4 and 8 conflict");
        var products=new[]{new ProductInfo{Program=unknown.Program,Vendor="Example",Order="0000000003",Name="Unit A"},
            new ProductInfo{Program=unknown.Program,Vendor="Example",Order="0000000004",Name="Unit B"}};
        Check(h.Catalog.Resolve(unknown,products).Status=="多款待核","multiple names");
        var other=FoundDevice.Parse("1.1.3","RESULT|DEVICE|1.1.3|07B0|1234000102|30303030303030303034||1234");
        Check(h.Catalog.Resolve(other,products).Product=="Unit B","foreign exact order");
        string testFile=Path.GetTempFileName();
        try{
            File.WriteAllLines(testFile,new[]{"R02\tPB06KBN100\t按键面板 · 6 键",
                "R01\t0000000011\t000101\t2 键","R01\t0000000011\t000101\t6 键","retired\tPB04MDN100\t-"});
            var catalog=new ProductCatalog(testFile);
            var panel=FoundDevice.Parse("1.1.7","RESULT|DEVICE|1.1.7|07B0|0337000101|504230364B424E313030||0337");
            var legacy=FoundDevice.Parse("1.1.7","RESULT|DEVICE|1.1.7|07B0|0337000101|30303030303030303131||0337");
            Check(catalog.Resolve(panel,products).Product.Contains("6 键"),"panel model");
            Check(catalog.Resolve(legacy,products).Status=="多款待核" && legacy.Order=="0000000011","old ambiguity");
            Check(catalog.Resolve(other,products).Vendor=="Example","vendor isolation");
        }finally{File.Delete(testFile);}
        h.Remember(file);h.Remember(file);
        Check(h.Candidates(device).Length==1 && h.Candidates(wrong).Length==0,"deduplication");
        h.Remember("C:\\no-such-file.knxprod",new[]{device.ApplicationKey});
        Check(h.Candidates(device).Length==1,"missing file");
        h.Entries.RemoveAll(e=>e.File.Contains("no-such-file"));h.LastAddress="1.1.2";
        using(var w=new ParameterEditor("unused","offline","1.1.1","1.0.65","auto",null,h)){
            w.ShowInTaskbar=false;w.StartPosition=FormStartPosition.Manual;w.Location=new System.Drawing.Point(-4700,-4700);
            w.Show();Application.DoEvents();
            Check(Get<bool>(w,"showingHome") && !Get<Control>(w,"projectTools").Visible,"home");
            Check(Get<TextBox>(w,"searchTarget").Text=="1.1.2","known address");
            Check(Get<ComboBox>(w,"apps").Items.Count==0,"implicit project");
            var devices=Get<System.Collections.Generic.Dictionary<string,FoundDevice>>(w,"online");
            devices.Add(device.Address,device);
            w.GetType().GetMethod("RenderDevices",Flags).Invoke(w,null);
            var rows=Get<DataGridView>(w,"deviceList").Rows;
            Check(rows.Count==1 && (string)rows[0].Cells[5].Value=="打开配置" && (string)rows[0].Cells[1].Value=="GVS" && (string)rows[0].Cells[2].Value=="多功能传感器","row action");
            if(args.Length==2){
                using(var bmp=new System.Drawing.Bitmap(w.Width,w.Height)){
                    w.DrawToBitmap(bmp,new System.Drawing.Rectangle(0,0,w.Width,w.Height));bmp.Save(args[1],System.Drawing.Imaging.ImageFormat.Png);
                }
            }
        }
        Console.WriteLine("PASS Device home, catalog mapping, vendor isolation, legacy ambiguity, conflicts, identity, history and entry");
    }
}