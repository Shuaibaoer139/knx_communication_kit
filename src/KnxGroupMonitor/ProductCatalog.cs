using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;

namespace KnxGroupMonitor
{
    // Labels are for display only. They never select a write profile or replace PID 15.
    internal sealed class DeviceLabel
    {
        internal string Vendor,Product,Model,Reason,Rules;
        internal bool Conflict;
        internal string Status {get{return Conflict?"身份冲突":Reason??"在线";}}
    }

    internal sealed class ProductInfo
    {
        internal string Program,Order,Name,Vendor;
    }

    internal sealed partial class PackageSummary
    {
        readonly Dictionary<string,string> vendorNames=new Dictionary<string,string>();
        readonly Dictionary<string,ProductInfo> productNames=new Dictionary<string,ProductInfo>();
        readonly Dictionary<string,HashSet<string>> catalogLinks=new Dictionary<string,HashSet<string>>();

        static string ShortText(string value){
            return String.IsNullOrWhiteSpace(value)?"":Regex.Replace(value.Trim(),@"\s+"," ");
        }
        internal void CatalogElement(XmlReader x){
            if(x.LocalName=="Product"){
                string id=x.GetAttribute("Id");
                if(!String.IsNullOrEmpty(id))productNames[id]=new ProductInfo{
                    Name=ShortText(x.GetAttribute("Text")),Order=ShortText(x.GetAttribute("OrderNumber"))};
            }else if(x.LocalName=="CatalogItem"){
                string link=x.GetAttribute("Hardware2ProgramRefId"),product=x.GetAttribute("ProductRefId");
                if(String.IsNullOrEmpty(link)||String.IsNullOrEmpty(product))return;
                HashSet<string> ids;
                if(!catalogLinks.TryGetValue(link,out ids))catalogLinks.Add(link,ids=new HashSet<string>());
                ids.Add(product);
            }
        }
        internal IEnumerable<ProductInfo> Products(){
            foreach(var app in Applications){
                var program=app.Model.Layout.Application;
                if(program==null || app.Mask!="MV-07B0")continue;
                string vendor;
                vendorNames.TryGetValue("M-"+program.Substring(0,4),out vendor);
                foreach(string link in app.Model.HardwareIds){
                    int cut=link.IndexOf("_HP-",StringComparison.Ordinal);
                    if(cut<0 || !link.StartsWith("M-"+program.Substring(0,4)+"_H-",StringComparison.Ordinal))continue;
                    string prefix=link.Substring(0,cut)+"_P-";
                    HashSet<string> ids;
                    IEnumerable<string> products=catalogLinks.TryGetValue(link,out ids)?(IEnumerable<string>)ids:productNames.Keys;
                    foreach(var id in products){
                        ProductInfo item;
                        if(!id.StartsWith(prefix,StringComparison.Ordinal) || !productNames.TryGetValue(id,out item))continue;
                        yield return new ProductInfo{Program=program,Vendor=vendor,Name=item.Name,Order=item.Order};
                    }
                }
            }
        }
    }

    internal sealed class ProductCatalog
    {
        readonly Dictionary<string,string> models=new Dictionary<string,string>();
        readonly Dictionary<string,List<string>> legacy=new Dictionary<string,List<string>>();
        readonly HashSet<string> retired=new HashSet<string>();
        internal ProductCatalog(string file){
            // Verified field labels remain available even without the optional local dictionary.
            models["DA04V1N100"]="调光控制器 · 4 路 · 1–10 V";
            models["DA08V1N100"]="调光控制器 · 8 路 · 1–10 V";
            try{
                if(!File.Exists(file) || new FileInfo(file).Length>1048576)return;
                foreach(string line in File.ReadLines(file).Take(4096)){
                    var parts=line.Split('\t');
                    if(parts.Length<3 || !Regex.IsMatch(parts[1],@"^[A-Z0-9]{10}$"))continue;
                    if(parts[0]=="R02" && parts.Length==3 && parts[2].Length>0)models[parts[1]]=parts[2];
                    if(parts[0]=="retired")retired.Add(parts[1]);
                    if(parts[0]=="R01" && parts.Length==4 && Regex.IsMatch(parts[2],@"^[A-F0-9]{6}$")){
                        string id=parts[1]+"/"+parts[2];
                        if(!legacy.ContainsKey(id))legacy[id]=new List<string>();
                        legacy[id].Add(parts[3]);
                    }
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        static string Unique(IEnumerable<string> values){
            var distinct=values.Where(s=>!String.IsNullOrWhiteSpace(s)).Distinct().Take(2).ToArray();
            return distinct.Length==1?distinct[0]:null;
        }
        internal DeviceLabel Resolve(FoundDevice d,IEnumerable<ProductInfo> entries){
            var products=entries.Where(p=>p.Program==d.Program && d.Program!="").ToList();
            var vendor=d.Maker=="0337"?"中一电气":d.Maker=="0085"?"GVS":
                Unique(products.Select(p=>p.Vendor))??(d.Maker==""?"未识别":"厂商 "+d.Maker);
            var card=new DeviceLabel{Vendor=vendor,Model=d.Order==""?"未读到":d.Order,Product="未识别"};
            if(d.Conflict){
                card.Conflict=true;card.Product="请核对设备";return card;
            }
            if(d.Maker==""){
                card.Reason="厂商待核";
                return card;
            }
            if(d.Maker=="0337" && d.Order!=""){
                if(retired.Contains(d.Order)){card.Reason="封存号待核";return card;}
                string name;
                if(models.TryGetValue(d.Order,out name)){
                    card.Product=name;
                    card.Rules="型号对照    "+(d.Order[6]=='S'?"Secure 规格":"普通规格")+
                        "    第 "+d.Order[7]+" 代    款式 "+d.Order.Substring(8)+"    不代表认证或当前安全状态";
                    if(d.Program=="")card.Reason="仅订货号";
                    return card;
                }
                List<string> names;
                if(d.Program!="" && legacy.TryGetValue(d.Order+"/"+d.Program.Substring(4),out names)){
                    card.Product=names.Count==1?names[0]:"多款共用旧号";
                    card.Reason=names.Count==1?"旧号对照":"多款待核";return card;
                }
            }
            if(d.Program=="008500B310" && d.Order=="1CSMSI24FA" && d.Hardware=="00435300B301"){
                card.Product="多功能传感器";return card;
            }
            var exact=products.Where(p=>d.Order!="" && d.Order==p.Order).ToArray();
            string exactName=Unique(exact.Select(p=>p.Name));
            if(exactName!=null){card.Product=exactName;return card;}
            string family=Unique(products.Select(p=>p.Name));
            card.Product=family??(products.Count==0?"未识别":"多个候选产品");
            card.Reason=products.Count>1 && family==null?"多款待核":d.Order==""?"订货号待核":
                products.Count==0?"型号待核":"仅应用匹配";
            return card;
        }
    }
}
