using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace KnxGroupMonitor
{
    internal sealed class FoundDevice
    {
        internal string Address,Mask,Program,Order,Hardware,Maker,OrderHex;
        internal bool Conflict {
            get {
                if(Program!="" && Maker!="" && !Program.StartsWith(Maker,StringComparison.Ordinal))return true;
                if(Program=="008500B310" && Order=="1CSMSI24FA" && Hardware!="" && Hardware!="00435300B301")return true;
                if(Maker=="0337"){
                    if(Program=="0337F02303" && Order=="DA08V1N100")return true;
                    if(Program=="0337F12303" && Order=="DA04V1N100")return true;
                }
                return false;
            }
        }
        internal string ApplicationKey {get{return Mask+"/"+Program;}}
        internal string Label {get{
            if(Program=="")return "厂商 "+(Maker==""?"未读到":Maker)+" / 应用未读到";
            if(Maker!=Program.Substring(0,4))return "设备厂商 "+(Maker==""?"未读到":Maker)+" / 应用 "+Program;
            return Program.Substring(0,4)+" / "+Program.Substring(4,4)+"-"+Program.Substring(8);
        }}
        internal static FoundDevice Parse(string address,string result){
            var a=result.Split('|');
            if((a.Length!=7 && a.Length!=8) || a[0]!="RESULT" || a[1]!="DEVICE" || a[2]!=address ||
                !SystemBDefinition.ValidTarget(address,"1.0.65") || !Hex(a[3],4) ||
                (a[4]!="" && (a[3]!="07B0" || !Hex(a[4],10))) ||
                (a[5]!=""&&!Hex(a[5],20)) || (a[6]!=""&&!Hex(a[6],12)) ||
                (a.Length==8 && a[7]!="" && !Hex(a[7],4)))return null;
            string maker=a.Length==8?a[7]:a[4]==""?"":a[4].Substring(0,4);
            if(maker=="0000" || maker=="FFFF")maker="";
            string order=String.Concat(Enumerable.Range(0,a[5].Length/2).Select(i=>(char)Convert.ToByte(a[5].Substring(2*i,2),16))).TrimEnd('\0',' ');
            return new FoundDevice{Address=address,Mask=a[3],Program=a[4],Maker=maker,
                Hardware=a[6]=="FFFFFFFFFFFF" || a[6]=="000000000000"?"":a[6],OrderHex=a[5],
                Order=order.All(c=>c>=32 && c<=126)?order:""};
        }
        static bool Hex(string value,int length){
            return value.Length==length && Regex.IsMatch(value,"^[0-9A-F]+$");
        }
        internal ApplicationSummary Match(PackageSummary file){
            if(Conflict || Maker=="")throw new InvalidDataException("设备身份未确认，不能自动选择产品库。");
            var choices=file.Applications.Where(app=>Program!="" && app.Mask=="MV-"+Mask &&
                app.Model.Layout.Application==Program).ToArray();
            if(choices.Length!=1)throw new InvalidDataException(choices.Length==0?
                "文件的厂商、应用版本或掩码与设备不一致。":"文件中有多份同版本应用，请在本地工程中核对。");
            var selected=choices[0];
            if(selected.Model.Devices.Count>0){
                var targets=selected.Model.Devices.Where(x=>x.Address==Address).ToArray();
                if(targets.Length!=1)throw new InvalidDataException("工程中没有唯一对应 "+Address+" 的设备。请打开对应产品库或核对工程。");
                selected.Model.Project=targets[0];
            }
            return selected;
        }
    }

    // User-opened local products only. Never crawl drives or open a project in the
    // background. The index is a hint, so every selected file is parsed again.
    internal sealed class ProductHistory
    {
        internal sealed class Entry
        {
            internal string File,Programs;
            internal ProductInfo[] Products;
            internal long Modified;
            internal bool Matches(FoundDevice d){
                return d.Maker!="" && !d.Conflict && d.Program!="" && Programs.Split(',').Contains(d.ApplicationKey);
            }
        }
        readonly string location;
        internal readonly ProductCatalog Catalog;
        internal IEnumerable<ProductInfo> Details(FoundDevice device){
            return Entries.Where(e=>e.Matches(device) && e.Products!=null && e.File.EndsWith(".knxprod",StringComparison.OrdinalIgnoreCase))
                .SelectMany(e=>e.Products);
        }
        internal void RefreshCatalog(FoundDevice unit){
            foreach(var e in Entries.Where(e=>e.Matches(unit) && e.File.EndsWith(".knxprod",StringComparison.OrdinalIgnoreCase))){
                try{
                    var timestamp=File.GetLastWriteTimeUtc(e.File).Ticks;
                    if(e.Products!=null && e.Modified==timestamp)continue;
                    e.Products=null;
                    if(!File.Exists(e.File))continue;
                    // A replaced or corrupt file must not keep its previous identity.
                    e.Programs="";
                    var file=PackageSummary.Read(e.File);
                    e.Products=file.Products().ToArray();
                    e.Modified=timestamp;
                    e.Programs=String.Join(",",file.Applications.Where(a=>a.Mask=="MV-07B0" && a.Model.Layout.Application!=null)
                        .Select(a=>"07B0/"+a.Model.Layout.Application).Distinct());
                }catch(IOException){e.Products=null;}
                catch(InvalidDataException){e.Products=null;}
                catch(UnauthorizedAccessException){e.Products=null;}
                catch(System.Xml.XmlException){e.Products=null;}
            }
        }
        internal readonly List<Entry> Entries=new List<Entry>();
        internal string LastAddress;
        internal ProductHistory(string path){
            location=path;
            Catalog=new ProductCatalog(String.IsNullOrEmpty(path)?null:Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)),"identity-r02.tsv"));
            if(String.IsNullOrEmpty(location))return;
            try{
                if(!File.Exists(path) || new FileInfo(path).Length>2097152)return;
                foreach(var line in File.ReadLines(path).Take(537)){
                    var pair=line.Split('\t');
                    if(pair.Length!=2)continue;
                    if(pair[0]=="address"){
                        if(SystemBDefinition.ValidTarget(pair[1],"1.0.65"))LastAddress=pair[1];
                    }else if(Local(pair[1]) && !Entries.Any(e=>e.File.Equals(pair[1],StringComparison.OrdinalIgnoreCase)))
                        Entries.Add(new Entry{File=pair[1],Programs=pair[0]});
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        static bool Local(string file){
            return Regex.IsMatch(file,@"^[A-Za-z]:[\\/][^\x00-\x1f<>|?*:""]+\.(knxprod|knxproj|knxwork|mtxml)\z",RegexOptions.IgnoreCase);
        }
        internal void Remember(PackageSummary file){
            if(!Local(file.FilePath))return;
            Remember(file.FilePath,file.Applications.Where(a=>a.Mask=="MV-07B0" && a.Model.Layout.Application!=null)
                .Select(a=>"07B0/"+a.Model.Layout.Application).Distinct().ToArray());
            if(file.FilePath.EndsWith(".knxprod",StringComparison.OrdinalIgnoreCase)){
                Entries[0].Products=file.Products().ToArray();
                Entries[0].Modified=File.GetLastWriteTimeUtc(file.FilePath).Ticks;
            }
        }
        internal void Remember(string path,string[] programs){
            if(!Local(path))return;
            Entries.RemoveAll(e=>e.File.Equals(path,StringComparison.OrdinalIgnoreCase));
            Entries.Insert(0,new Entry{File=path,Programs=String.Join(",",programs)});
            // Recent projects must not evict previously imported product libraries.
            int products=0,other=0;
            Entries.RemoveAll(e=>e.File.EndsWith(".knxprod",StringComparison.OrdinalIgnoreCase)?++products>512:++other>24);
            Save();
        }
        internal void Save(){
            if(String.IsNullOrEmpty(location))return;
            try{
                Directory.CreateDirectory(Path.GetDirectoryName(location));
                File.WriteAllLines(location,new[]{"address\t"+LastAddress}.Concat(Entries.Select(e=>e.Programs+"\t"+e.File)),Encoding.UTF8);
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        internal string[] Candidates(FoundDevice device){
            var apps=Entries.Where(e=>e.Matches(device) && Path.GetExtension(e.File).Equals(".knxprod",StringComparison.OrdinalIgnoreCase)
                && File.Exists(e.File)).ToArray();
            // Exact catalog orders take precedence over an application-only match.
            var exact=apps.Where(e=>device.Order!="" && e.Products!=null &&
                e.Products.Any(p=>p.Program==device.Program && p.Order==device.Order)).ToArray();
            return (exact.Length==0?apps:exact).Select(e=>e.File).ToArray();
        }
    }
}
