using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;

namespace KnxGroupMonitor
{
    // File-side declarations only. A relative segment offset is never a bus address.
    internal sealed class SystemBDefinition
    {
        internal string Application;
        internal int Parameters, Slots, Addresses, Associations;
        private int allocations, writes, segments, addressTables, associationTables;
        private int allocSize, writeSize;
        private bool invalid;
        private readonly Dictionary<string,int> relativeMax=new Dictionary<string,int>();
        private readonly HashSet<string> resolved=new HashSet<string>();
        private int directMax;

        static int Number(XmlReader x,string key,int fallback=-1){
            string text=x.GetAttribute(key);
            if(text==null)return fallback;
            int n;
            return Int32.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out n)?n:-1;
        }
        internal void Observe(XmlReader x){
            string name=x.LocalName;
            if(name=="ApplicationProgram"){
                var m=Regex.Match(x.GetAttribute("Id")??"", @"^M-([0-9A-Fa-f]{4})_A-([0-9A-Fa-f]{4})-([0-9A-Fa-f]{2})(?:-[0-9A-Fa-f]+)?$");
                if(m.Success && Number(x,"ApplicationNumber")==Convert.ToInt32(m.Groups[2].Value,16)
                    && Number(x,"ApplicationVersion")==Convert.ToInt32(m.Groups[3].Value,16))
                    Application=(m.Groups[1].Value+m.Groups[2].Value+m.Groups[3].Value).ToUpperInvariant();
            }else if(name=="AddressTable"){addressTables++;Addresses=Number(x,"MaxEntries");}
            else if(name=="AssociationTable"){associationTables++;Associations=Number(x,"MaxEntries");}
            else if(name=="ComObject"){
                string arg=x.GetAttribute("BaseNumber");
                int n=Number(x,"Number");
                if(n<0 || n>32766)invalid=true;
                else if(String.IsNullOrEmpty(arg)){
                    if(n==0)invalid=true;
                    directMax=Math.Max(directMax,n);
                }else{
                    int high;
                    relativeMax.TryGetValue(arg,out high);
                    relativeMax[arg]=Math.Max(n,high);
                }
            }else if(name=="RelativeSegment"){
                segments++;
                if(Number(x,"LoadStateMachine")!=4 || Number(x,"Offset")!=0)invalid=true;
                Parameters=Number(x,"Size");
            }else if(name=="AbsoluteSegment")invalid=true;
            else if(name=="LdCtrlRelSegment" || name=="LdCtrlWriteRelMem"){
                string applies=x.GetAttribute("AppliesTo")??"";
                if(applies!="" && !applies.Split(',').Any(v=>v.Trim()=="full"))return;
                if(name=="LdCtrlRelSegment"){
                    allocations++;allocSize=Number(x,"Size");
                    if(Number(x,"LsmIdx")!=4)invalid=true;
                }else{
                    writes++;writeSize=Number(x,"Size");
                    if(Number(x,"ObjIdx")!=4 || Number(x,"Offset")!=0)invalid=true;
                }
            }
        }
        internal void ResetSlots(){Slots=directMax;resolved.Clear();}
        internal void Allocate(string argument,int first,bool selected){
            int highest;
            if(!relativeMax.TryGetValue(argument,out highest))return;
            resolved.Add(argument);
            if(!selected)return;
            if(first<0 || first>32766-highest){invalid=true;return;}
            Slots=Math.Max(Slots,first+highest);
        }
        internal string Problem(ApplicationSummary app){
            if(app.Mask!="MV-07B0" || app.Style!="MergedProcedure")
                return "只识别 MV-07B0 合并加载流程。";
            if(Application==null)return "应用编号或版本与定义 ID 不一致。";
            if(invalid || addressTables!=1 || associationTables!=1 || segments!=1 || allocations!=1 || writes!=1)
                return "缺少唯一的三表、参数段或完整加载定义，或存在不支持的寻址方式。";
            if(Parameters!=allocSize || Parameters!=writeSize)return "参数段长度与分配或写入长度不一致。";
            if(Addresses<1 || Associations<1 || Slots<1 || Parameters<1 ||
                6L+2L*Addresses+4L*Associations+2L*Slots+Parameters>65536)return "容量越界或超过 16 位地址空间。";
            if(resolved.Count!=relativeMax.Count || app.Model.CatalogError!=null)
                return "存在无法展开的模块或通信对象。";
            return null;
        }
        internal static bool ValidTarget(string value,string tool){
            var fields=value.Split('.');
            if(fields.Length!=3 || value==tool)return false;
            for(int i=0;i<3;i++){
                int n;
                if(!Int32.TryParse(fields[i],NumberStyles.None,CultureInfo.InvariantCulture,out n) ||
                    n.ToString(CultureInfo.InvariantCulture)!=fields[i] || n<(i==2?1:0) || n>(i==2?255:15))return false;
            }
            return true;
        }
        internal string Arguments(){
            return String.Join(" ",Application,Addresses.ToString(CultureInfo.InvariantCulture),
                Associations.ToString(CultureInfo.InvariantCulture),Slots.ToString(CultureInfo.InvariantCulture),
                Parameters.ToString(CultureInfo.InvariantCulture));
        }
    }

    internal sealed partial class DynamicModel
    {
        internal readonly SystemBDefinition Layout=new SystemBDefinition();

        // Count all configurable channels, including disabled ones. Exclude hardware
        // variants gated by immutable product selectors (e.g. ARED three vs six).
        private bool LayoutModuleSelected(XmlElement moduleNode){
            for(XmlNode n=moduleNode.ParentNode;n is XmlElement;n=n.ParentNode){
                var branch=(XmlElement)n;
                var choose=branch.ParentNode as XmlElement;
                if(branch.LocalName!="when" || choose==null || choose.LocalName!="choose")continue;
                string key=choose.GetAttribute("ParamRefId");
                Ref r;ParameterDefinition def;
                if(!refs.TryGetValue(key,out r) || !definitions.TryGetValue(r.DefinitionId,out def))continue;
                if((r.Access??access[def.Id])!="Read" || computed.Contains(key))continue;
                string value=r.Value??def.Default;
                if(value==null)continue;
                if(branch.GetAttribute("default")=="true"){
                    if(choose.ChildNodes.OfType<XmlElement>().Any(b=>b.LocalName=="when" && b.HasAttribute("test") &&
                        Test(value,b.GetAttribute("test"))))return false;
                }else if(!Test(value,branch.GetAttribute("test")))return false;
            }
            return true;
        }
    }
}
