using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Xml;

namespace KnxGroupMonitor
{
    internal sealed class RegressionWindow : Form
    {
        readonly string root, builtin;
        readonly Button choose=new Button(), baseline=new Button(), clear=new Button(), reset=new Button(),
            run=new Button(), retry=new Button(), report=new Button(), folder=new Button();
        readonly Label queueLabel=new Label(), refLabel=new Label(), status=new Label();
        readonly DataGridView grid=new DataGridView();
        readonly TextBox details=new TextBox();
        readonly Color ink=Color.FromArgb(23,52,71), teal=Color.FromArgb(0,99,96);
        string queue, prior, latest;
        bool busy, failed;

        internal static string LocateRoot()
        {
            DirectoryInfo d=new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            for(int i=0;i<=3 && d!=null;i++,d=d.Parent)
                if(File.Exists(Path.Combine(d.FullName,"scripts","regression-queue.py")))return d.FullName;
            throw new FileNotFoundException("找不到离线回放脚本，请保留程序包的目录结构。");
        }
        static TableLayoutPanel Bar(params int[] widths)
        {
            var p=new TableLayoutPanel{ColumnCount=widths.Length,RowCount=1,Margin=Padding.Empty,Dock=DockStyle.Fill};
            foreach(int n in widths)p.ColumnStyles.Add(n==0?new ColumnStyle(SizeType.Percent,100):new ColumnStyle(SizeType.Absolute,n));
            return p;
        }
        Label TextLine(Label l,string text)
        {
            l.Text=text;l.AutoEllipsis=true;l.TextAlign=ContentAlignment.MiddleLeft;l.Dock=DockStyle.Fill;return l;
        }
        Button ActionButton(Button b,string text,EventHandler handler)
        {
            b.Text=text;b.Dock=DockStyle.Fill;b.Click+=handler;b.FlatStyle=FlatStyle.Flat;
            b.BackColor=b==run?teal:Color.White;b.ForeColor=b==run?Color.White:ink;
            b.FlatAppearance.BorderColor=b==run?teal:Color.FromArgb(178,196,205);
            return b;
        }
        internal RegressionWindow(string directory)
        {
            root=directory;builtin=Path.Combine(root,"tests","recorded");
            Text="离线回归 · KNX Communication Kit";StartPosition=FormStartPosition.CenterScreen;
            Font=new Font("Microsoft YaHei UI",9.5F);ForeColor=ink;BackColor=Color.FromArgb(241,245,247);
            ClientSize=new Size(1060,680);MinimumSize=new Size(850,610);
            var shell=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=8,Padding=new Padding(16)};
            foreach(int n in new[]{48,41,41,45,0,165,38,46})
                shell.RowStyles.Add(n==0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,n));
            Controls.Add(shell);
            var title=Bar(245,0,142);
            var heading=TextLine(new Label(),"KNX  ·  报文回归对比");heading.Font=new Font(Font.FontFamily,14,FontStyle.Bold);
            title.Controls.Add(heading);title.Controls.Add(TextLine(new Label(),"仅回放本地记录，不连接设备。选择一行查看原始值和间隔。"));
            title.Controls.Add(ActionButton(reset,"载入内置示例",delegate{Defaults();}));shell.Controls.Add(title);
            var first=Bar(90,0,142);
            first.Controls.Add(TextLine(new Label(),"回放队列"));first.Controls.Add(TextLine(queueLabel,""));
            first.Controls.Add(ActionButton(choose,"选择队列…",delegate{Choose(false);}));shell.Controls.Add(first);
            var second=Bar(90,0,82,142);
            second.Controls.Add(TextLine(new Label(),"对照结果"));second.Controls.Add(TextLine(refLabel,""));
            second.Controls.Add(ActionButton(clear,"清除",delegate{prior=null;ResetResults();}));
            second.Controls.Add(ActionButton(baseline,"选择结果…",delegate{Choose(true);}));shell.Controls.Add(second);
            var hint=TextLine(new Label(),"通过表示本次报文满足选定规则。记录条件不同或版本未知时，请结合原始数据判断。");
            hint.ForeColor=Color.FromArgb(69,98,112);shell.Controls.Add(hint);
            grid.Dock=DockStyle.Fill;grid.BackgroundColor=Color.White;grid.BorderStyle=BorderStyle.None;
            grid.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;grid.ReadOnly=true;grid.RowHeadersVisible=false;
            grid.AllowUserToAddRows=grid.AllowUserToDeleteRows=grid.AllowUserToResizeRows=grid.MultiSelect=false;
            grid.RowTemplate.Height=33;grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect;
            grid.EnableHeadersVisualStyles=false;grid.ColumnHeadersHeight=34;
            grid.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(224,235,240);
            grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(202,235,232);grid.DefaultCellStyle.SelectionForeColor=ink;
            string[] titles={"设备","用例","组地址","帧数","对照","本次","步骤","变化"};
            int[] widths={118,200,79,56,80,82,100,148};
            for(int i=0;i<titles.Length;i++)grid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=titles[i],FillWeight=widths[i]});
            grid.CurrentCellChanged+=delegate{details.Text=grid.CurrentRow==null?"":Convert.ToString(grid.CurrentRow.Tag);};
            shell.Controls.Add(grid);
            details.Dock=DockStyle.Fill;details.ReadOnly=details.Multiline=true;details.ScrollBars=ScrollBars.Vertical;
            details.BackColor=Color.White;details.BorderStyle=BorderStyle.FixedSingle;shell.Controls.Add(details);
            shell.Controls.Add(TextLine(status,""));status.ForeColor=teal;
            var actions=Bar(146,154,0,151,146);
            actions.Controls.Add(ActionButton(run,"运行全部",delegate{Execute(false);}));
            actions.Controls.Add(ActionButton(retry,"仅复测未通过项",delegate{Execute(true);}));
            actions.Controls.Add(new Label());
            actions.Controls.Add(ActionButton(report,"查看对比报告",delegate{Process.Start(Path.Combine(latest,"report.html"));}));
            actions.Controls.Add(ActionButton(folder,"打开结果目录",delegate{Process.Start("explorer.exe",Quote(latest));}));
            shell.Controls.Add(actions);
            FormClosing+=delegate(object sender,FormClosingEventArgs e){if(busy && e.CloseReason==CloseReason.UserClosing)e.Cancel=true;};
            Defaults();
            Shown+=delegate{Execute(false);};
        }
        void Defaults(){
            queue=Path.Combine(builtin,"startup.json");
            prior=Path.Combine(builtin,"reference.json");ResetResults();
        }
        void Choose(bool reference){
            using(var d=new OpenFileDialog{CheckFileExists=true,InitialDirectory=reference?Path.Combine(root,"build","replay"):builtin,
                Filter=reference?"对照结果|results.json|所有 JSON|*.json":"回放队列|*.json"}){
                if(d.ShowDialog(this)!=DialogResult.OK)return;
                if(reference)prior=d.FileName;
                else {queue=d.FileName;prior=null;}
                ResetResults();
            }
        }
        void ResetResults(){
            latest=null;failed=false;grid.Rows.Clear();details.Clear();
            queueLabel.Text=queue;
            refLabel.Text=prior==null?"无对照":prior==Path.Combine(builtin,"reference.json")?"内置 · 原配置恢复后，30 秒运行状态正常":prior;
            status.Text="选择「运行全部」生成新记录。";Actions();
        }
        void Actions(){
            run.Enabled=reset.Enabled=choose.Enabled=baseline.Enabled=!busy;
            clear.Enabled=!busy && prior!=null;
            folder.Enabled=report.Enabled=!busy && latest!=null;
            retry.Enabled=!busy && latest!=null && failed;
        }
        static string Quote(string value){return "\""+value+"\"";}
        void Replay(string file,string dest,string options){
            var info=new ProcessStartInfo("python.exe","-B -X utf8 "+Quote(Path.Combine(root,"scripts","regression-queue.py"))+
                " "+Quote(file)+" "+Quote(dest)+options){
                WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,
                RedirectStandardError=true,StandardErrorEncoding=Encoding.UTF8,StandardOutputEncoding=Encoding.UTF8};
            using(var p=Process.Start(info)){
                var error=p.StandardError.ReadToEndAsync();p.StandardOutput.ReadToEnd();p.WaitForExit();
                if((p.ExitCode!=0 && p.ExitCode!=1) || !File.Exists(Path.Combine(dest,"index.xml")))
                    throw new InvalidDataException(error.Result);
            }
        }
        void Execute(bool onlyFailed){
            if(busy || (onlyFailed && (!failed || latest==null)))return;
            busy=true;Actions();status.Text="正在核对本地报文…";
            string dir=Path.Combine(root,"build","replay",DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,6));
            string previous=latest;
            var worker=new BackgroundWorker();
            worker.DoWork+=delegate{
                string reference=prior;
                if(reference==Path.Combine(builtin,"reference.json")){
                    string d=Path.Combine(dir,"reference");
                    Replay(reference,d,"");reference=Path.Combine(d,"results.json");
                }
                var opts=reference==null?"":" --compare "+Quote(reference);
                if(onlyFailed)opts+=" --failed "+Quote(Path.Combine(previous,"results.json"));
                Replay(queue,dir,opts);
            };
            worker.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs args){
                busy=false;worker.Dispose();
                try{
                    if(args.Error!=null)throw args.Error;
                    var xml=new XmlDocument{XmlResolver=null};
                    using(var reader=XmlReader.Create(Path.Combine(dir,"index.xml"),new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null}))xml.Load(reader);
                    grid.Rows.Clear();
                    int pass=0,fail=0,errors=0;
                    foreach(XmlElement row in xml.SelectNodes("/Replay/Case")){
                        int i=grid.Rows.Add(new[]{"device","case","group","count","previous","result","step","change"}.Select(k=>(object)row.GetAttribute(k)).ToArray());
                        var r=grid.Rows[i];r.Tag=row.InnerText.Replace("\n","\r\n");
                        bool ok=row.GetAttribute("status")=="PASS";
                        if(ok)pass++;else if(row.GetAttribute("status")=="FAIL")fail++;else errors++;
                        r.Cells[5].Style.ForeColor=r.Cells[5].Style.SelectionForeColor=ok?teal:Color.Firebrick;
                        if(!ok)r.DefaultCellStyle.BackColor=Color.FromArgb(255,241,235);
                    }
                    latest=dir;failed=fail+errors>0;
                    if(grid.Rows.Count>0){grid.CurrentCell=grid.Rows[0].Cells[0];details.Text=(string)grid.Rows[0].Tag;}
                    status.Text=String.Format("{0}    通过 {1}    失败 {2}    证据不足 {3}    未执行 {4}    已移除 {5}",
                        onlyFailed?"复测结果":"全部用例",pass,fail,errors,xml.DocumentElement.GetAttribute("skipped"),xml.DocumentElement.GetAttribute("removed"));
                }catch(Exception ex){
                    latest=null;failed=false;grid.Rows.Clear();details.Text=ex.Message;
                    status.Text="回放未完成，请检查队列、对照文件和 Python 3.11+ 环境。";
                }
                Actions();
            };
            worker.RunWorkerAsync();
        }
    }
}
