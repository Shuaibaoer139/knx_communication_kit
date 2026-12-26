using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace KnxGroupMonitor
{
    // Recognise the single-application System B subset. XML never supplies bus
    // addresses, raw property writes, arbitrary delays or executable code.
    internal sealed partial class LoadRecipe
    {
        internal static readonly string[] Modes={"ap1","par","grp","par,grp"};
        internal static string Label(string mode){
            switch(mode){
                case "ap1":return "全部";
                case "par":return "仅参数";
                case "grp":return "仅组地址与绑定";
                case "par,grp":return "参数与绑定";
                case "none":return "无变化";
                default:throw new InvalidDataException("未知加载类型。");
            }
        }
        internal static string Select(ApplicationImage target,bool partial){
            if(!partial)return "ap1";
            if(target.Original==null)throw new InvalidDataException("部分下载缺少已确认的基线。");
            bool par=!target.Parameters.SequenceEqual(target.Original.Parameters);
            bool groups=!target.Tables.SequenceEqual(target.Original.Tables);
            return par?(groups?"par,grp":"par"):(groups?"grp":"none");
        }

        static void Require(bool ok,string what){
            if(!ok)throw new InvalidDataException("不支持的加载流程："+what);
        }
        internal string DeviceCheck(){
            List<LoadStep> checks;
            if(!parts.TryGetValue("1",out checks))return "-";
            Require(checks.Count==1,"多条设备比较条件");
            var step=checks[0];
            var hex=step.Field("InlineData")??"";
            Require(System.Text.RegularExpressions.Regex.IsMatch(hex,@"\A[0-9A-Fa-f]{6}\z") &&
                step.Is("CompareProp","AppliesTo","all","ObjIdx","4","PropId","66","InlineData",hex),"设备比较条件");
            return hex.ToUpperInvariant();
        }
        internal string Compile(ApplicationSummary app,string mode){
            var layout=app.Model.Layout;
            string issue=layout.Problem(app);
            Require(issue==null,issue);
            Require(app.Recipe==this && Modes.Contains(mode),"应用或类型不符");
            List<LoadStep> template;
            Require(system.TryGetValue(mode,out template),"缺少系统模板 "+mode);
            // Do not drop vendor extensions hidden behind a merge or a misspelled selector.
            foreach(var entry in parts){
                Require(new[]{"1","2","4","7"}.Contains(entry.Key),"合并点 "+entry.Key);
                foreach(var item in entry.Value){
                    bool known=false;
                    switch(entry.Key){
                        case "1":
                            known=DeviceCheck()!="-";
                            break;
                        case "2":
                            known=item.Is("RelSegment","AppliesTo","full","LsmIdx","4","Size",layout.Parameters.ToString(),"Mode","1","Fill",item.Fill)
                               || item.Is("RelSegment","AppliesTo","par","LsmIdx","4","Size",layout.Parameters.ToString(),"Mode","0","Fill",item.Fill);
                            break;
                        case "4":
                            known=item.Is("WriteRelMem","AppliesTo","full,par","ObjIdx","4","Offset","0","Size",layout.Parameters.ToString(),"Verify","true");
                            break;
                        case "7":
                            known=item.Is("LoadImageProp","ObjIdx",item.Index,"PropId","27") ||
                                item.Is("WriteProp","AppliesTo","all","ObjIdx","4","PropId","67","Verify","true","InlineData","01");
                            break;
                    }
                    Require(known,entry.Key+" / "+item.Kind);
                }
            }
            foreach(var step in template.Where(x=>x.Kind=="LdCtrlMerge"))
                Require(step.Is("Merge","MergeId",step.Merge) && new[]{"1","2","3","4","5","6","7"}.Contains(step.Merge),"合并点无效");
            var steps=Expand(mode);
            Require(steps.Count>1 && steps.First().Is("Connect") && steps.Last().Is("Restart"),"连接或重启缺失");
            bool full=mode=="ap1",par=mode!="grp",grp=mode!="par";
            string expected=(par?"4":"")+(grp?"123":"");
            var op=new List<string>();
            // 0 = untouched, 1 = unloaded, 2 = opened, 3 = allocated, 4 = written, 5 = completed.
            int[] state=new int[5];
            var checks=new HashSet<string>();
            int pointer=0,identity=0,pei=0,map=0;
            for(int n=1;n<steps.Count-1;n++){
                var s=steps[n];string i=s.Index;
                if(s.Is("MapError","OriginalError","3221498632","MappedError",map==0?"0":"3221498632")){
                    Require(full && map<2 && op.Count==0 && pei==map,"错误映射");
                    map++;continue;
                }
                // Object 5 is a master-template placeholder. A real PEI segment or
                // application merge was rejected above. Never issue commands to it.
                if(i=="5"){
                    string[] optional=full?new[]{"Unload"}:new[]{"LoadImageProp","Unload","Load","CompareProp","WriteProp","LoadCompleted"};
                    Require(par && pei<optional.Length && s.Kind=="LdCtrl"+optional[pei] &&
                        (s.Is("Unload","LsmIdx","5") || s.Is("Load","LsmIdx","5") || s.Is("LoadCompleted","LsmIdx","5") ||
                        s.Is("LoadImageProp","ObjIdx","5","PropId","7") ||
                        s.Is("CompareProp","ObjIdx","5","PropId","7","InlineData","00000000") ||
                        s.Is("WriteProp","ObjIdx","5","PropId","13","Verify","true","InlineData","0000000000")),"存在额外应用段");
                    pei++;continue;
                }
                Require(i.Length==1 && "1234".Contains(i),s.Kind+" 对象号");
                int k=i[0]-'0';
                if(s.Is("LoadImageProp","ObjIdx",i,"PropId","27")){
                    Require(expected.All(x=>state[x-'0']==5) && checks.Add(i),"控制记录位置");
                    continue;
                }
                Require(expected.Contains(i),"越界对象 "+i);
                if(s.Is("LoadImageProp","ObjIdx","4","PropId","7")){
                    Require(!full && pointer==0 && op.Count==0,"参数指针读取");pointer=1;
                }else if(s.Is("CompareProp","ObjIdx","4","PropId","7","InlineData","00000000")){
                    Require(pointer==1 && state[4]==3,"参数指针复核");pointer=2;
                }else if(s.Is("WriteProp","ObjIdx","4","PropId","13","Verify","true","InlineData","0000000000")){
                    // Already-installed application only. Compare actual PID 13 instead of writing a placeholder.
                    Require(identity++==0 && expected.All(x=>state[x-'0']==4),"应用身份占位");
                }else if(s.Is("Unload","LsmIdx",i)){
                    Require(state[k]==0 && state.Max()<=1,"卸载顺序");state[k]=1;op.Add("U"+i);
                }else if(s.Is("Load","LsmIdx",i)){
                    Require(state[k]==1 && expected.All(x=>state[x-'0']>=1) && state.Max()<=3,"加载顺序");state[k]=2;op.Add("L"+i);
                }else if(s.Kind=="LdCtrlRelSegment"){
                    Require(state[k]==2 && op.Last()=="L"+i,"分配顺序");
                    if(k==4){
                        Require(s.Applies==(full?"full":"par") && (s.Fill=="255" || s.Fill=="0"),"参数初始化");
                        op.Add("A4:"+s.Fill);
                    }else{
                        Require(s.Is("RelSegment","LsmIdx",i,"Size","2","Mode","0","Fill","0"),"表分配占位");
                        op.Add("A"+i);
                    }
                    state[k]=3;
                }else if(s.Kind=="LdCtrlWriteRelMem"){
                    Require(state[k]==3 && expected.All(x=>state[x-'0']>=3) && state.Max()<=4,"写入顺序");
                    Require(k==4?s.Applies=="full,par":s.Is("WriteRelMem","ObjIdx",i,"Offset","0","Size","1048576","Verify","true"),"写入范围");
                    state[k]=4;op.Add("W"+i);
                }else if(s.Is("LoadCompleted","LsmIdx",i)){
                    Require(state[k]==4 && expected.All(x=>state[x-'0']>=4),"结束顺序");
                    state[k]=5;op.Add("C"+i);
                }else throw new InvalidDataException("未识别的加载步骤："+s.Kind);
            }
            Require(expected.All(x=>state[x-'0']==5) && checks.Count==4 && identity==(par?1:0) &&
                pointer==(par&&!full?2:0) && map==(full?2:0) && pei==(full?1:par?6:0),"流程不完整");
            return String.Join(" ",op);
        }

        internal string Describe(ApplicationSummary app){
            var labels=new List<string>();
            foreach(string mode in Modes){
                try{Compile(app,mode);labels.Add(Label(mode));}
                catch(InvalidDataException ex){return Label(mode)+" · "+ex.Message;}
            }
            return "已识别流程　"+String.Join(" / ",labels)+(DeviceCheck()=="-"?"":"　·　PID 66 = "+DeviceCheck());
        }
        internal string Commands(ApplicationSummary app,ApplicationImage target,bool partial){
            string mode=Select(target,partial);
            return "SB1 "+app.Model.Layout.Application+" "+DeviceCheck()+" "+mode+(mode=="none"?"":" "+Compile(app,mode));
        }
    }
}
