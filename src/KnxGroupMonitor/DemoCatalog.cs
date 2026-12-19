using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace KnxGroupMonitor
{
    internal sealed class DemoProduct
    {
        public string Number, Label, Order, AppId, ProjectHash, HexHash;
        public List<DemoPlan> Plans=new List<DemoPlan>();
        public override string ToString(){ return Label+"  ·  "+Number; }

        public static string Digest(byte[] data)
        {
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(data)).Replace("-","");
        }
        public static DemoProduct MatchProject(string path)
        {
            if(!String.Equals(Path.GetExtension(path),".knxproj",StringComparison.OrdinalIgnoreCase))return null;
            string digest;
            using(var input=File.OpenRead(path))
            using(var sha=SHA256.Create()) digest=BitConverter.ToString(sha.ComputeHash(input)).Replace("-","");
            return Products.FirstOrDefault(p=>String.Equals(p.ProjectHash,digest,StringComparison.OrdinalIgnoreCase));
        }
        private static readonly Lazy<List<DemoProduct>> catalog=new Lazy<List<DemoProduct>>(Load);
        public static List<DemoProduct> Products { get {return catalog.Value;} }
        private static List<DemoProduct> Load()
        {
            var products=new List<DemoProduct>();
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("KNX.Demos"))
            {
                if(stream==null)throw new InvalidDataException("当前程序缺少 Demo 目录，请重新构建。");
                using(var zip=new ZipArchive(stream,ZipArchiveMode.Read))
                {
                    var entry=zip.GetEntry("catalog.xml");
                    if(entry==null || entry.Length>4194304)throw new InvalidDataException("Demo 目录无效。");
                    var xml=new XmlDocument {XmlResolver=null};
                    using(var input=entry.Open())
                    using(var data=new MemoryStream())
                    {
                        input.CopyTo(data);
                        if(Digest(data.ToArray())!="16CAA0E18BE325F82B93EE406C84840F70FD2993B4AED5BDF247C65881DCFD1D")
                            throw new InvalidDataException("内置 Demo 数据与发布记录不一致。");
                        data.Position=0;
                        using(var reader=XmlReader.Create(data,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null}))
                            xml.Load(reader);
                    }
                    foreach(XmlElement el in xml.SelectNodes("/DemoCatalog/Product"))
                    {
                        var product=new DemoProduct{Number=el.GetAttribute("number"),Label=el.GetAttribute("label"),
                            AppId=el.GetAttribute("application"),Order=el.GetAttribute("order"),ProjectHash=el.GetAttribute("project"),
                            HexHash=el.GetAttribute("firmware")};
                        foreach(XmlElement plan in el.SelectNodes("Plan"))
                            product.Plans.Add(new DemoPlan(product,plan));
                        products.Add(product);
                    }
                }
            }
            return products;
        }
        public void Stage(string directory)
        {
            foreach(var plan in Plans)
            {
                string path=Path.Combine(directory,Number,plan.Id);
                Directory.CreateDirectory(path);
                for(int i=1;i<=4;i++)File.WriteAllBytes(Path.Combine(path,i+".bin"),plan.Data[i]);
            }
        }
    }

    internal sealed class DemoPlan
    {
        public readonly DemoProduct Product;
        public string Id,Title,Digest;
        public readonly byte[][] Data=new byte[5][];
        public readonly string[] Crc=new string[5];
        public readonly int[] Pointer=new int[5];
        public readonly List<string[]> Fields=new List<string[]>(),Objects=new List<string[]>();
        public override string ToString(){return Title;}
        private static int Int(XmlElement e,string key) {return Int32.Parse(e.GetAttribute(key),CultureInfo.InvariantCulture);}
        public int Slots {get{return Data[3][0]*256+Data[3][1];}}
        public string Binding {get{return Id=="default"?"无组地址绑定":Product.Number=="166"?"0/0/44 → CO 44":"0/0/1 → CO 1";}}
        bool DualDali {get{return Product.Number=="158" || Product.Number=="155";}}
        public string Summary {
            get {
                if (Product.Number=="166")return "日期时间上报周期  "+Data[4][130]+" 分钟";
                if (Product.Number=="94" || Product.Number=="93")return "上电发送延时  "+Data[4][0]+" 秒";
                if(Product.Order.EndsWith("0060") || Product.Order.EndsWith("0061"))
                    return "能耗检测    "+(Product.Order.EndsWith("0060")?"A–C · 3 路":"A–F · 6 路")+"    20 A";
                return "上电延时 "+Data[4][1]+" 秒    运行状态周期 "+Data[4][2]+" 秒    "+
                    (DualDali?"B 路":"")+"运动传感器 "+Data[4][DualDali?5244:76]+" 个";
            }
        }
        internal DemoPlan(DemoProduct product,XmlElement root)
        {
            Product=product;Id=root.GetAttribute("id");Digest=root.GetAttribute("digest");
            Title=Id=="default"?"默认配置":"非默认配置";
            if(DualDali || product.Number=="159" || product.Number=="157")
                Title+="  ·  "+(DualDali?"B 路 ":"")+(Id=="default"?"0":Id=="custom"?"1":"8")+" 个传感器";
            foreach(XmlElement part in root.SelectNodes("Segment")){
                int index=Int(part,"index");
                Data[index]=Convert.FromBase64String(part.InnerText);
                Pointer[index]=Int(part,"pointer");
                Crc[index]=ApplicationImage.Crc(Data[index]).ToString("X4");
                if(Crc[index]!=part.GetAttribute("crc"))throw new InvalidDataException("存储段校验失败。");
            }
            if(DemoProduct.Digest(Data.Skip(1).SelectMany(b=>b).ToArray())!=Digest)
                throw new InvalidDataException("配置摘要不一致。");
            foreach(XmlElement f in root.SelectNodes("Field")){
                int pos=Int(f,"offset"),width=Int(f,"width"),bit=Int(f,"bit");
                if(pos<0 || pos+(width+7)/8>Data[4].Length)throw new InvalidDataException("参数位置超界。");
                string value=f.GetAttribute("value");
                long expected;
                if(Int64.TryParse(value,NumberStyles.Integer,CultureInfo.InvariantCulture,out expected) && width<=32){
                    var location=new ParameterLocation{Offset=pos,Width=width,Bit=bit,Signed=expected<0};
                    if(location.Decode(Data[4])!=expected.ToString(CultureInfo.InvariantCulture))throw new InvalidDataException("参数编码不一致。");
                } else if(Encoding.UTF8.GetString(Data[4],pos,(width+7)/8).TrimEnd('\0')!=value)
                    throw new InvalidDataException("文本编码不一致。");
                Fields.Add(new[]{f.GetAttribute("scope"),f.GetAttribute("id"),f.GetAttribute("name"),value,pos+"."+bit,width.ToString()});
            }
            foreach(XmlElement o in root.SelectNodes("Object")){
                int n=Int(o,"number");
                if(n<1 || n>Slots)throw new InvalidDataException("通信对象编号超界。");
                int flags=Data[3][2*n],type=Data[3][2*n+1];
                if((flags&~4)!=(Int(o,"flags")&~4) || type!=Int(o,"type"))throw new InvalidDataException("对象描述符不一致。");
                string ga=Id!="default" && n==(product.Number=="166"?44:1)?BindingTables.Ga(n):"—";
                Objects.Add(new[]{n.ToString(),o.GetAttribute("ref"),GroupObject.DptName(o.GetAttribute("dpt")),ga,
                    flags.ToString("X2"),type.ToString("X2")});
            }
        }
    }
}
