using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KnxGroupMonitor
{
    internal sealed partial class ParameterEditor
    {
        private void InspectLayout(){
            if(busy || App==null)return;
            using(var dlg=new LayoutInspector(App,CurrentMergedAddress,java,cp,configuredTool,configuredUsb,HasSession))
                dlg.ShowDialog(this);
        }
    }

    internal sealed class LayoutInspector : Form
    {
        readonly TextBox target=new TextBox{Dock=DockStyle.Fill};
        readonly Button inspect=new Button{Text="读取并核对",Dock=DockStyle.Fill,FlatStyle=FlatStyle.Flat,
            BackColor=Color.FromArgb(0,107,113),ForeColor=Color.White};
        readonly Label message=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
        readonly DataGridView grid=new DataGridView{Dock=DockStyle.Fill,ReadOnly=true,RowHeadersVisible=false,
            AllowUserToAddRows=false,AllowUserToDeleteRows=false,AllowUserToResizeRows=false,
            BackgroundColor=Color.White,BorderStyle=BorderStyle.None,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,
            SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false};
        readonly string java,cp,usb,tool;
        readonly SystemBDefinition definition;
        bool reading;

        internal LayoutInspector(ApplicationSummary app,string address,string java,string cp,string tool,string usb,bool connected){
            this.java=java;this.cp=cp;this.tool=tool;this.usb=usb;definition=app.Model.Layout;
            Text="存储布局 · 只读核对";StartPosition=FormStartPosition.CenterParent;
            Font=new Font("Microsoft YaHei UI",9F);BackColor=Color.White;ForeColor=Color.FromArgb(30,52,74);
            ClientSize=new Size(780,438);MinimumSize=new Size(710,465);
            var pane=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(16),ColumnCount=4,RowCount=6};
            foreach(int w in new[]{94,152,0,134})pane.ColumnStyles.Add(w==0?new ColumnStyle(SizeType.Percent,100):new ColumnStyle(SizeType.Absolute,w));
            foreach(int h in new[]{36,46,0,52,33,32})pane.RowStyles.Add(h==0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,h));
            Controls.Add(pane);
            var title=new Label{Text=app.Id+"    ·    "+app.Mask+"    ·    "+app.Style,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
            pane.Controls.Add(title,0,0);pane.SetColumnSpan(title,4);
            pane.Controls.Add(new Label{Text="目标物理地址",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft},0,1);
            target.Text=address;target.Margin=new Padding(3,10,8,3);pane.Controls.Add(target,1,1);
            pane.Controls.Add(inspect,3,1);AcceptButton=inspect;
            pane.Controls.Add(grid,0,2);pane.SetColumnSpan(grid,4);
            grid.ColumnHeadersHeight=32;grid.RowTemplate.Height=34;
            foreach(string name in new[]{"存储段","库中上限","最大字节","设备起点","当前字节","设备 CRC"}){
                int n=grid.Columns.Add("c"+grid.ColumnCount,name);
                grid.Columns[n].SortMode=DataGridViewColumnSortMode.NotSortable;
            }
            grid.Columns[0].FillWeight=130;
            grid.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(242,247,249);
            string issue=definition.Problem(app);
            if(issue==null){
                grid.Rows.Add("1   组地址表",definition.Addresses+" 项",definition.Addresses*2+2);
                grid.Rows.Add("2   关联表",definition.Associations+" 项",definition.Associations*4+2);
                grid.Rows.Add("3   通信对象表",definition.Slots+" 槽",definition.Slots*2+2);
                grid.Rows.Add("4   参数区","固定长度",definition.Parameters);
            }
            pane.Controls.Add(message,0,3);pane.SetColumnSpan(message,4);
            var note=new Label{Text="只读取设备属性，不改址或写入。CRC 为设备报告值，布局相符不代表已支持下载。",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,ForeColor=Color.SlateGray};
            var flow=new Label{Text=issue==null?app.Recipe.Describe(app):"未识别加载流程",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
            pane.Controls.Add(flow,0,4);pane.SetColumnSpan(flow,4);
            pane.Controls.Add(note,0,5);pane.SetColumnSpan(note,4);
            string prompt=issue??(connected?"通信正在使用接口。请先 Close，再读取设备布局。":
                tool!="1.0.65"?"当前工具地址不支持在线核对。":"已从数据库解析容量。读取设备后显示实际起点和长度。");
            inspect.Enabled=issue==null && !connected && tool=="1.0.65";
            message.Text=prompt;
            target.TextChanged+=delegate{ClearReadout();message.Text=prompt;};
            inspect.Click+=async delegate{await ReadAsync();};
            FormClosing+=delegate(object s,FormClosingEventArgs e){if(reading)e.Cancel=true;};
            Shown+=delegate{grid.ClearSelection();};
        }

        void ClearReadout(){
            foreach(DataGridViewRow row in grid.Rows)for(int c=3;c<=5;c++)row.Cells[c].Value=null;
            message.ForeColor=ForeColor;
        }
        static string Explain(string log){
            var error=Regex.Match(log,@"LAYOUT_([A-Z]+)(?:_(\d+))?(?:_(\d+))?");
            string part=error.Groups[2].Success?"第 "+error.Groups[2].Value+" 段": "设备";
            switch(error.Groups[1].Value){
                case "MASK":return "设备掩码不属于 MV-07B0。";
                case "MAKER":case "APP":return "目标厂商、应用号或版本与所选数据库不一致。";
                case "STATE":case "RUN":return "设备尚未加载或应用未运行，无法确认完整布局。";
                case "OVERLAP":return part+"与第 "+error.Groups[3].Value+" 段的容量范围重叠。";
                case "RANGE":case "POINTER":return part+"起点或地址范围无效。";
                case "TYPE":return part+"接口对象类型不符。";
                case "LENGTH":case "MCB":return part+"长度或控制记录不匹配。";
            }
            return log.Contains("Timeout")?"目标没有及时回应，请核对地址、供电和接口。":"读取失败，请核对设备和 USB 接口。";
        }
        string[] ReadDevice(string address){
            var start=new ProcessStartInfo(java,"-cp \""+cp+"\" SystemBLayout "+address+" "+definition.Arguments()){
                CreateNoWindow=true,UseShellExecute=false,RedirectStandardError=true,RedirectStandardOutput=true};
            start.EnvironmentVariables[KitUsbChoice.Variable]=usb;
            using(var process=Process.Start(start)){
                var stdout=process.StandardOutput.ReadToEndAsync();
                var stderr=process.StandardError.ReadToEndAsync();
                if(!process.WaitForExit(60000)){
                    process.Kill();process.WaitForExit();
                    throw new TimeoutException("设备读取超时，已停止核对。");
                }
                var lines=stdout.Result.Split(new[]{'\n','\r'},StringSplitOptions.RemoveEmptyEntries);
                if(process.ExitCode!=0 || !lines.Contains("LAYOUT_OK|"+address+"|"+definition.Application))
                    throw new InvalidDataException(Explain(stderr.Result));
                return lines.Where(s=>s.StartsWith("SEGMENT|")).ToArray();
            }
        }
        async Task ReadAsync(){
            if(reading || !inspect.Enabled)return;
            ClearReadout();
            string address=target.Text.Trim();
            if(!SystemBDefinition.ValidTarget(address,tool)){
                message.Text="请输入有效的目标地址，且不能与接口地址相同。";return;
            }
            reading=true;target.Enabled=inspect.Enabled=false;
            message.Text="正在读取 "+address+" 的应用、对象类型和四段控制记录…";
            try{
                string[] lines=await Task.Run(()=>ReadDevice(address));
                if(lines.Length!=4)throw new InvalidDataException("未收到完整的四段记录。");
                long[] starts=new long[4];
                for(int i=0;i<4;i++){
                    string[] p=lines[i].Split('|');
                    if(p.Length!=7 || p[1]!=(i+1).ToString() || p[4]!=grid.Rows[i].Cells[2].Value.ToString())
                        throw new InvalidDataException("返回的布局与数据库不一致。");
                    starts[i]=Int32.Parse(p[2],NumberStyles.HexNumber,CultureInfo.InvariantCulture);
                    grid.Rows[i].Cells[3].Value="0x"+p[2];grid.Rows[i].Cells[4].Value=p[3];grid.Rows[i].Cells[5].Value=p[6];
                }
                long gap=starts[3]-starts[2]-definition.Slots*2-2;
                message.Text=address+"  厂商、应用和四段布局相符。"+(gap>0?"通信对象表与参数区之间间隔 "+gap+" 字节。":"");
                message.ForeColor=Color.Teal;
            }catch(Exception ex){ClearReadout();message.ForeColor=Color.Firebrick;message.Text=ex.GetBaseException().Message;}
            finally{reading=false;target.Enabled=inspect.Enabled=true;}
        }
    }
}
