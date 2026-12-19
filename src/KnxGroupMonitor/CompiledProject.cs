using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
namespace KnxGroupMonitor
{
    internal sealed partial class ApplicationImage
    {
        internal ApplicationImage Original;
        internal string Difference;
        internal int Period;
        internal int SendAddress;
        internal static ushort Crc(byte[] data)
        {
            int v=0x1d0f;
            foreach(byte b in data) {
                v^=b<<8;
                for(int i=0;i<8;i++)v=((v<<1)^((v&0x8000)==0?0:0x1021))&65535;
            }
            return (ushort)v;
        }

        private static void Describe(StringBuilder s,string name,byte[] prior,byte[] next)
        {
            int count=Math.Abs(prior.Length-next.Length);
            for(int i=0;i<Math.Min(prior.Length,next.Length);i++)if(prior[i]!=next[i])count++;
            s.AppendFormat("{0}    {1} → {2} B    变更 {3} B    CRC {4:X4} → {5:X4}\r\n",name,prior.Length,next.Length,count,Crc(prior),Crc(next));
        }

        // These are the logical differences. For growth, bytes beyond the old table header's
        // length are not in the snapshot. The loader reads them before choosing the actual writes.
        internal string PartialPreview()
        {
            var a=BindingTables.Parse(Original.Tables);
            var b=BindingTables.Parse(Tables);
            byte[][] from={Original.Parameters,a.Cot,a.Ast,a.Adt}, to={Parameters,b.Cot,b.Ast,b.Adt};
            int[] bases={0x2298,0x206E,0x157C,0x1002};
            string[] names={"PAR","COT","AST","ADT"};
            var rows=new StringBuilder();
            int changed=0,added=0,dropped=0,blocks=0;
            for(int s=0;s<4;s++){
                var previous=from[s];var next=to[s];
                int common=Math.Min(previous.Length,next.Length);
                for(int start=0;start<Math.Max(previous.Length,next.Length);){
                    if(start<common && previous[start]==next[start]){start++;continue;}
                    bool insert=start>=previous.Length, remove=start>=next.Length;
                    int limit=insert?next.Length:remove?previous.Length:common;
                    int end=start+1;
                    while(end<limit && end-start<12 && (insert||remove||previous[end]!=next[end]))end++;
                    int length=end-start;
                    if(insert)added+=length;
                    else if(remove)dropped+=length;
                    else {changed+=length;blocks++;}
                    rows.AppendFormat("{0}\t0x{1:X4}\t{2}\t{3}\t{4}\t{5}\t{6}\r\n",
                        names[s],bases[s]+start,start,length,
                        insert?"待回读":BitConverter.ToString(previous,start,length).Replace("-",""),
                        remove?"—":BitConverter.ToString(next,start,length).Replace("-",""),
                        insert?"扩表后按实值写差异":remove?"缩表后失效，不写尾部":"差异写入");
                    start=end;
                }
            }
            return String.Format("已知差异 {0} B（{1} 个写块）    扩表 {2} B    缩表 {3} B\r\n",changed,blocks,added,dropped)+
                "以下为数据写入预览，每块最多 12 B。扩表区先读取再决定写入，缩表不清空原尾部。控制和校验报文另计。\r\n"+
                (rows.Length==0?"无配置字节需要写入。\r\n":"段\t地址\t偏移\t长度\t原值\t目标值\t处理\r\n"+rows);
        }

        internal static ApplicationImage FromProduct(ApplicationSummary app)
        {
            var m=app.Model;
            if(!app.Catalog.CanEdit(app) || app.Style!="MergedProcedure" || !m.VerifiedSource)
                throw new InvalidDataException("该应用尚未核对下载布局。");
            var parameters=m.ProductParameters();
            var issues=new List<string>();
            var links=m.StagedLinks??m.ProjectBindings(issues);
            if(issues.Count>0)throw new InvalidDataException(issues[0]);
            var compiled=BindingTables.Compile(m,links);
            int address=links.ContainsKey(1)?links[1].FirstOrDefault():0;
            if(parameters[1]!=0 && address==0)
                throw new InvalidDataException("运行状态周期已启用，请绑定 CO 1 或将周期设为 0。");
            return new ApplicationImage{Parameters=parameters,Tables=compiled.Adt.Concat(compiled.Ast).Concat(compiled.Cot).ToArray(),
                Source="产品数据库与本地配置",Period=parameters[1],SendAddress=address};
        }
        internal static ApplicationImage Compose(ApplicationSummary app,byte[] live,byte[] rawTables,bool useProject)
        {
            var m=app.Model;
            if(!m.VerifiedSource || app.Mask!="MV-07B0" || app.Style!="MergedProcedure" || m.Unsupported!=0)
                throw new InvalidDataException("当前未核对该应用的加载布局。");
            if(live==null || live.Length!=4096 || rawTables==null)throw new InvalidDataException("请先完整读取设备。");
            var before=BindingTables.Parse(rawTables);
            if(before.Cot.Length!=554)throw new InvalidDataException("设备对象表长度与已知应用不同。");
            var source=m.Project;
            var issues=new List<string>();
            byte[] parameters=(byte[])live.Clone();
            var links=before.Links;
            string origin="在线参数 + 本地草稿";
            if(useProject)
            {
                if(source==null || source.Address!="1.1.1")throw new InvalidDataException("请选择已分配给 1.1.1 的工程实例。");
                if(source.ParamImage==null || source.CotImage==null || source.ParamImage.Length>4096)
                    throw new InvalidDataException("当前工程没有可验证的下载记录。可先从工程核对中提取显式覆盖到草稿。");
                parameters=Enumerable.Repeat((byte)255,4096).ToArray();
                Buffer.BlockCopy(source.ParamImage,0,parameters,0,source.ParamImage.Length);
                origin=source.Store+" · 下载记录 + 本地草稿";
            }
            try {
                m.Recalculate(parameters);
                if(useProject)links=m.ProjectBindings(issues);
                if(m.StagedLinks!=null)links=m.StagedLinks;
                if(issues.Count!=0 && m.StagedLinks==null)throw new InvalidDataException(issues[0]);
                var plan=m.Compile(true);
                if(plan.Reasons.Count>0)throw new InvalidDataException(String.Join("\r\n",plan.Reasons));
                if(plan.After==null)throw new InvalidDataException("没有有效参数镜像。");
                var result=BindingTables.Compile(m,links);
                if(useProject && m.Draft.Count==0 && m.StagedLinks==null && !source.CotImage.SequenceEqual(result.Cot))
                    throw new InvalidDataException("当前生成的通信对象表与 ETS 记录不一致。");
                int period=plan.After[1], address=0;
                if(result.Links.ContainsKey(1))address=result.Links[1].FirstOrDefault();
                if(period>0 && address==0)throw new InvalidDataException("运行状态已启用但 CO 1 没有绑定。请在对象页加入本地工程。");
                var text=new StringBuilder();
                Describe(text,"参数 PAR",live,plan.After);
                Describe(text,"对象 COT",before.Cot,result.Cot);
                Describe(text,"关联 AST",before.Ast,result.Ast);
                Describe(text,"地址 ADT",before.Adt,result.Adt);
                text.AppendLine();
                foreach(var line in plan.Lines)if(plan.ByteCount!=0)text.AppendLine(line);
                foreach(var n in before.Links.Keys.Union(result.Links.Keys).OrderBy(i=>i)) {
                    string old=BindingTables.Display(before.Links,n), updated=BindingTables.Display(result.Links,n);
                    if(old!=updated)text.AppendLine("CO "+n+"    ["+old+"] → ["+updated+"]");
                }
                if(useProject && !live.SequenceEqual(parameters))
                    text.AppendLine("参数基线使用工程记录，设备与工程不同的字节会按目标内容重写。");
                text.AppendLine("运行状态    "+(period==0?"停用":BindingTables.Ga(address)+"  ·  "+period+" 秒"));
                text.AppendLine((period==15||period==30)?"将额外验证连续两次上报间隔。":"本次只验证存储和运行状态，不进行报文计时。");
                return new ApplicationImage {Original=new ApplicationImage {Parameters=(byte[])live.Clone(),Tables=(byte[])rawTables.Clone(),Source="设备原始配置"},
                    Parameters=plan.After,Tables=result.Adt.Concat(result.Ast).Concat(result.Cot).ToArray(),Source=origin,
                    Difference=text.ToString(),Period=period,SendAddress=address};
            }
            finally{m.Recalculate(live);}
        }

        internal void SaveTransaction(string path)
        {
            if(Original==null)throw new InvalidDataException("缺少原始镜像。");
            Original.Save(Path.Combine(path,"expected"));Save(Path.Combine(path,"target"));
            File.WriteAllText(Path.Combine(path,"changes.txt"),Difference,new UTF8Encoding(false));
        }
    }
}
