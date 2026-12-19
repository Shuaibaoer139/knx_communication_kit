using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Security.Cryptography;

namespace KnxGroupMonitor
{
    internal sealed partial class ApplicationImage
    {
        internal const string ParamHash="8C55B1946806E12ED254575E6091C3F2BDA075CF77ECE21A09FFCBF0ADD6CA53";
        internal const string TableHash="C49269D188FB9046081AC14B881B89645806E58CAD17F70F6B62F2B33E5CC0B9";
        internal byte[] Parameters,Tables;
        internal string Source;
        internal static string Digest(byte[] bytes)
        {
            using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
        }
        internal static ApplicationImage Assemble(ApplicationSummary app,byte[] live,byte[] tables)
        {
            DynamicModel m=app.Model;
            if(!m.VerifiedSource || app.Id!="M-0337_A-0081-00-5D55" || app.Mask!="MV-07B0"
                || app.Recipe.Expand("ap1").Count!=30 || m.Unsupported!=0)
                throw new InvalidDataException("需要已核对的 5D55 版 PIR 及对应的系统主数据。");
            if(m.Draft.Count>0)throw new InvalidDataException("当前草稿有更改，重载前请保存并重新打开原工程。");
            if(live==null || tables==null || Digest(live)!=ParamHash || Digest(tables)!=TableHash)
                throw new InvalidDataException("设备数据与已验证基线不同，请不要执行基线重载。");
            byte[] par=(byte[])live.Clone();
            string source="设备完整基线";
            Dictionary<int,List<int>> links=BindingTables.Parse(tables).Links;
            if(m.Project!=null && m.Project.Store!=null)
            {
                var project=m.Project;
                if(project.Address!="1.1.1" || project.ParamImage==null || project.CotImage==null || project.ParamImage.Length>4096)
                    throw new InvalidDataException("ETS 实例缺少可复核的下载记录。");
                par=Enumerable.Repeat((byte)255,4096).ToArray();
                Buffer.BlockCopy(project.ParamImage,0,par,0,project.ParamImage.Length);
                var issues=new List<string>();
                links=m.ProjectBindings(issues);
                if(issues.Count!=0)throw new InvalidDataException(issues[0]);
                source=project.Store+" · 参数下载记录及工程关联";
            }
            BindingTables compiled=BindingTables.Compile(m,links);
            byte[] actual=compiled.Adt.Concat(compiled.Ast).Concat(compiled.Cot).ToArray();
            if(!par.SequenceEqual(live) || !actual.SequenceEqual(tables) ||
               (m.Project!=null && m.Project.Store!=null && !compiled.Cot.SequenceEqual(m.Project.CotImage)))
                throw new InvalidDataException("重建数据与设备不同，已停止。");
            return new ApplicationImage {Parameters=par,Tables=actual,Source=source};
        }
        internal void Save(string path)
        {
            Directory.CreateDirectory(path);
            File.WriteAllBytes(Path.Combine(path,"parameters.bin"),Parameters);
            File.WriteAllBytes(Path.Combine(path,"bindings.bin"),Tables);
            File.WriteAllText(Path.Combine(path,"digest.txt"),Digest(Parameters)+" "+Digest(Tables),new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(path,"source.txt"),Source+"\r\n"+Digest(Parameters)+"\r\n"+Digest(Tables),Encoding.UTF8);
        }
    }
}
