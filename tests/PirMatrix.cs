using System;
using System.Linq;
using System.IO;
using System.Text;
using System.Collections.Generic;
using KnxGroupMonitor;

internal static class PirMatrix
{
    // A previous phase is never used as a source of defaults for the next.
    static readonly string[] cases={
        "P-1:11 P-2:15 UP-6:1 P-22:-5 P-23:25 P-24:11 P-25:0 P-26:1 P-10:21 P-11:3 P-12:11 P-13:1 P-16:7 P-17:6 P-18:11 P-19:1 P-211:2 P-30:1 P-34:1 UP-48:0 P-63:1 P-79:1 P-94:1 P-95:121 P-96:0 P-97:0 P-98:1 P-100:1 P-115:1 UP-132:1 P-146:1 P-147:1 P-148:6 P-149:1 P-150:0 P-152:0 P-153:0 P-154:1 P-156:11 P-157:1",
        "P-2:15 P-4:1 P-47:2 P-131:2 P-151:1 P-99:1 P-196:1 P-7:1 P-8:1 P-9:1",
        "P-2:15 P-29:1"
    };

    public static int Main(string[] args)
    {
        Console.OutputEncoding=new UTF8Encoding(false);
        try { Run(args);return 0; }
        catch(Exception ex){Console.WriteLine(ex.Message+"\n"+ex.StackTrace);return 1;}
    }

    static void Run(string[] args)
    {
        var b=PackageSummary.Read(args[0]).Applications.Single();
        var a=PackageSummary.Read(args[1]).Applications.Single();
        a.Model.Project=EtsInstance.Read(args[2],a,"1.1.1");
        string root=args[4];Directory.CreateDirectory(root);
        var par=File.ReadAllBytes(Path.Combine(args[3],"parameters.bin"));
        var tables=File.ReadAllBytes(Path.Combine(args[3],"bindings.bin"));
        var m=b.Model;m.Recalculate(par);
        var initial=m.Fields.Where(f=>f.Visible).ToList();
        var eligible=initial.Where(f=>!f.Locked && f.Location!=null && f.Live!=null).ToList();
        Console.WriteLine("Baseline visible="+initial.Count+" editable mapped="+eligible.Count);
        var seen=new HashSet<string>();
        int variant=0;
        foreach(string test in cases){
            variant++;
            m.Draft.Clear();m.StagedLinks=null;m.Recalculate(par);
            foreach(string edit in test.Split(' ')){
                string[] pair=edit.Split(':');
                var f=m.Fields.FirstOrDefault(x=>x.Visible && x.Definition.Key==pair[0]);
                if(f==null)throw new Exception("Unknown "+pair[0]);
                m.Set(f,pair[1]);
            }
            m.Recalculate(par);
            foreach(string key in m.Draft.Keys.ToList()){
                if(!m.Fields.Any(f=>f.Id==key && f.Visible)){
                    Console.WriteLine("hidden "+key);
                    m.Draft.Remove(key);
                }
            }
            m.Recalculate(par);
            var partial=m.Compile(true);
            Console.WriteLine("CASE "+variant+" fields="+partial.FieldCount+" bytes="+partial.ByteCount+" objects="+m.Objects.Count+" visible="+m.Fields.Count(f=>f.Visible));
            if(partial.Reasons.Count>0){Console.WriteLine(String.Join("\n",partial.Reasons));continue;}
            m.StagedLinks=new Dictionary<int,List<int>>{{1,new List<int>{2}}};
            var target=ApplicationImage.Compose(b,par,tables,false);
            var records=new List<string>{"key,label,offset,bit,width,origin,planned"};
            foreach(var f in eligible){
                string current=f.Location.Decode(target.Parameters);
                if(f.Live==current || !m.Draft.ContainsKey(f.Id))continue;
                if(m.Draft[f.Id]!=current)throw new Exception("does not match "+f.Id);
                seen.Add(f.Definition.Key);
                records.Add(String.Format("{0},\"{1}\",{2},{3},{4},{5},{6}",f.Definition.Key,f.Label.Replace("\"","\"\""),f.Location.Offset,f.Location.Bit,f.Location.Width,f.Live,current));
            }
            string label=Path.Combine(root,"variant-"+variant);
            target.SaveTransaction(label+".plan");
            File.WriteAllLines(label+".csv",records,new UTF8Encoding(true));
            m.Save(label+".knxdraft",b.Id);
            PackageSummary.SaveWorkspace(label+".knxwork",b,"1.1.1",tables);
            var reopened=PackageSummary.Read(label+".knxwork").Applications.Single();
            reopened.Model.Recalculate(par);
            var same=ApplicationImage.Compose(reopened,par,tables,false);
            if(!same.Parameters.SequenceEqual(target.Parameters) || !same.Tables.SequenceEqual(target.Tables))
            {
                Console.WriteLine("Parameter offsets "+String.Join(",",Enumerable.Range(0,4096).Where(i=>target.Parameters[i]!=same.Parameters[i]).Select(i=>i+" "+target.Parameters[i]+"->"+same.Parameters[i])));
                Console.WriteLine("Tables same "+same.Tables.SequenceEqual(target.Tables));
                throw new Exception("Workspace did not restore target and bindings");
            }
            Console.WriteLine("WORKSPACE_MATCH "+variant);
            a.Model.Recalculate(target.Parameters);
            var back=ApplicationImage.Compose(a,target.Parameters,target.Tables,true);
            if(!par.SequenceEqual(back.Parameters) || !tables.SequenceEqual(back.Tables))throw new Exception("Restoration not identical");
            back.SaveTransaction(label+"-restore.plan");
            Console.WriteLine("RESTORE_MATCH "+variant);
        }
        var missing=eligible.Select(f=>f.Definition.Key).Where(k=>!seen.Contains(k)).ToArray();
        Console.WriteLine("COVERED "+seen.Count+" MISSING "+String.Join(" ",missing));
        if(missing.Length>0 || variant!=Directory.GetDirectories(root,"*-restore.plan").Length)throw new Exception("matrix incomplete");
    }
}
