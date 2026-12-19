using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace KnxGroupMonitor
{
    internal sealed class MemoryWindow : Form
    {
        readonly ApplicationSummary app;
        readonly byte[] restore;
        readonly DataGridView grid=new DataGridView();
        readonly ComboBox segment=new ComboBox();
        readonly TextBox query=new TextBox(),detail=new TextBox();
        readonly CheckBox changed=new CheckBox();
        readonly Label meta=new Label(),status=new Label(),count=new Label();
        readonly Button compare=new Button(),draft=new Button(),export=new Button();
        readonly Color teal=Color.FromArgb(0,99,96);
        List<MemoryMap.Cell> rows=new List<MemoryMap.Cell>();
        MemoryMap view;
        bool updating;

        static TableLayoutPanel Bar(params int[] widths){
            var p=new TableLayoutPanel{ColumnCount=widths.Length,RowCount=1,Dock=DockStyle.Fill,Margin=Padding.Empty};
            foreach(int w in widths)p.ColumnStyles.Add(w==0?new ColumnStyle(SizeType.Percent,100):new ColumnStyle(SizeType.Absolute,w));
            return p;
        }
        Label Line(Label label,string text){
            label.Text=text;label.AutoEllipsis=true;label.TextAlign=ContentAlignment.MiddleLeft;label.Dock=DockStyle.Fill;
            return label;
        }
        Button ActionButton(Button b,string text,Action action){
            b.Text=text;b.Dock=DockStyle.Fill;b.BackColor=Color.White;b.FlatStyle=FlatStyle.Flat;
            b.FlatAppearance.BorderColor=Color.FromArgb(165,190,200);
            b.Click+=delegate{
                try{action();}
                catch(Exception ex){status.ForeColor=Color.Firebrick;status.Text=ex.Message;}
            };
            return b;
        }
        internal MemoryWindow(ApplicationSummary application,byte[] originalEditorSample,MemoryMap initial=null){
            app=application;restore=originalEditorSample;
            Text="PIR 参数内存 · KNX Communication Kit";StartPosition=FormStartPosition.CenterParent;
            ClientSize=new Size(1140,725);MinimumSize=new Size(940,590);
            Font=new Font("Microsoft YaHei UI",9.5F);ForeColor=Color.FromArgb(24,52,72);BackColor=Color.FromArgb(241,245,247);
            var shell=new TableLayoutPanel{ColumnCount=1,RowCount=6,Dock=DockStyle.Fill,Padding=new Padding(15)};
            foreach(int h in new[]{46,52,44,0,149,38})
                shell.RowStyles.Add(h==0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,h));
            Controls.Add(shell);
            var top=Bar(0,130,130,130,127,115);
            var title=Line(new Label(),"PIR  ·  参数内存对照");
            title.Font=new Font(Font.FontFamily,13,FontStyle.Bold);top.Controls.Add(title);
            top.Controls.Add(ActionButton(new Button(),"打开基线…",()=>SelectFile(false)));
            top.Controls.Add(ActionButton(compare,"对比快照…",()=>SelectFile(true)));
            top.Controls.Add(ActionButton(new Button(),"加载计划目录…",OpenPlan));
            top.Controls.Add(ActionButton(draft,"对比当前草稿",CompareDraft));
            top.Controls.Add(ActionButton(export,"导出全部…",Export));
            shell.Controls.Add(top);
            meta.BackColor=Color.White;meta.Padding=new Padding(10,0,5,0);
            shell.Controls.Add(Line(meta,"打开 4,096 字节 PIR 参数快照，或选择包含原始和目标数据的下载计划目录。"));
            var search=Bar(120,200,0,129,155);
            segment.Dock=DockStyle.Fill;segment.DropDownStyle=ComboBoxStyle.DropDownList;
            segment.Margin=new Padding(3,8,6,2);search.Controls.Add(segment);
            search.Controls.Add(Line(new Label(),"地址 / 偏移 / 参数 / 对象"));
            query.Dock=DockStyle.Fill;query.Margin=new Padding(3,8,6,2);search.Controls.Add(query);
            changed.Text="只看变化";changed.Dock=DockStyle.Fill;search.Controls.Add(changed);
            count.ForeColor=teal;search.Controls.Add(Line(count,""));shell.Controls.Add(search);
            grid.Dock=DockStyle.Fill;grid.ReadOnly=grid.VirtualMode=true;
            grid.RowHeadersVisible=grid.AllowUserToAddRows=grid.AllowUserToDeleteRows=grid.AllowUserToResizeRows=grid.MultiSelect=false;
            grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect;grid.RowTemplate.Height=30;
            grid.BackgroundColor=Color.White;grid.BorderStyle=BorderStyle.None;grid.EnableHeadersVisualStyles=false;
            grid.ColumnHeadersHeight=34;grid.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(225,236,240);
            grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;grid.GridColor=Color.FromArgb(222,232,236);
            grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(200,234,230);grid.DefaultCellStyle.SelectionForeColor=ForeColor;
            var names=new[]{"段","地址","偏移","原值","目标","变化位 · XOR","字段或表项"};
            int[] widths={64,95,68,62,62,130,0};
            for(int i=0;i<names.Length;i++){
                var col=new DataGridViewTextBoxColumn{HeaderText=names[i],SortMode=DataGridViewColumnSortMode.NotSortable};
                if(widths[i]==0)col.AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;else col.Width=widths[i];
                if(i>=1 && i<=5)col.DefaultCellStyle.Font=new Font("Consolas",10);
                grid.Columns.Add(col);
            }
            grid.CellValueNeeded+=delegate(object sender,DataGridViewCellValueEventArgs e){
                if(e.RowIndex<0 || e.RowIndex>=rows.Count)return;
                var c=rows[e.RowIndex];
                switch(e.ColumnIndex){
                    case 0:e.Value=c.Segment;break;
                    case 1:e.Value=c.Hex;break;
                    case 2:e.Value=c.Offset;break;
                    case 3:e.Value=c.Old;break;
                    case 4:e.Value=c.New;break;
                    case 5:e.Value=c.Bits;break;
                    case 6:e.Value=c.Summary;break;
                }
            };
            grid.CellFormatting+=delegate(object sender,DataGridViewCellFormattingEventArgs e){
                if(e.RowIndex<0 || e.RowIndex>=rows.Count)return;
                var c=rows[e.RowIndex];
                if(c.Changed)e.CellStyle.BackColor=c.Unmapped==0?Color.FromArgb(255,246,219):Color.FromArgb(255,227,219);
            };
            grid.CurrentCellChanged+=delegate{ShowRow();};shell.Controls.Add(grid);
            detail.ReadOnly=detail.Multiline=true;detail.BackColor=Color.White;detail.BorderStyle=BorderStyle.FixedSingle;
            detail.ScrollBars=ScrollBars.Vertical;detail.Dock=DockStyle.Fill;shell.Controls.Add(detail);
            shell.Controls.Add(Line(status,"只读。外部文件不会成为在线下载基线。"));
            segment.SelectedIndexChanged+=delegate{Filter();};changed.CheckedChanged+=delegate{Filter();};
            query.TextChanged+=delegate{Filter();};
            compare.Enabled=draft.Enabled=export.Enabled=false;
            if(initial!=null)Display(initial);
        }
        void Display(MemoryMap map){
            updating=true;view=map;
            segment.Items.Clear();segment.Items.Add("全部段");
            foreach(string key in map.From.Keys)segment.Items.Add(key);
            segment.SelectedIndex=0;
            changed.Checked=map.ChangedCount>0;query.Clear();
            meta.Text=map.Source+"  →  "+map.Target+"\r\n"+map.AppId+"    ·    参数 CRC "+
                ApplicationImage.Crc(map.Original).ToString("X4")+" → "+ApplicationImage.Crc(map.Result).ToString("X4")+
                "    ·    变化 "+map.ChangedCount+" 处    ·    无启用字段覆盖 "+map.UnmappedCount+" 处";
            status.ForeColor=teal;
            status.Text="只读。位偏移从最高位 0 开始，1 表示该位有变化。橙红色表示变化位没有启用字段覆盖。";
            compare.Enabled=draft.Enabled=export.Enabled=true;updating=false;Filter();
        }
        void ShowRow(){
            int i=grid.CurrentCell==null?-1:grid.CurrentCell.RowIndex;
            detail.Text=i<0 || i>=rows.Count?"":rows[i].Detail();
        }
        void Filter(){
            if(view==null || updating)return;
            var key=segment.SelectedIndex==0?null:segment.Text;
            string q=query.Text.Trim();
            grid.RowCount=0;
            rows=view.Cells.Where(c=>(key==null || c.Segment==key) && (!changed.Checked || c.Changed) && c.Matches(q)).ToList();
            grid.RowCount=rows.Count;
            if(rows.Count>0)grid.CurrentCell=grid.Rows[0].Cells[1];
            count.Text=rows.Count+" / "+view.Cells.Count+" 个位置";ShowRow();
        }
        void SelectFile(bool second){
            using(var file=new OpenFileDialog{Filter="PIR 参数快照|*.bin"}){
                if(file.ShowDialog(this)!=DialogResult.OK)return;
                var bytes=MemoryMap.ReadParameterFile(file.FileName);
                string label=Path.GetFileName(file.FileName);
                Display(new MemoryMap(app,restore,second?view.Original:bytes,bytes,second?view.Source:label,label));
            }
        }
        void OpenPlan(){
            using(var f=new FolderBrowserDialog{Description="选择含 original 或 expected 及 target 子目录的计划或会话"}){
                if(f.ShowDialog(this)==DialogResult.OK)Display(MemoryMap.FromDirectory(app,restore,f.SelectedPath));
            }
        }
        void CompareDraft(){Display(new MemoryMap(app,restore,view.Original,null,view.Source,"参数草稿（未校验绑定）"));}
        void Export(){
            using(var f=new FolderBrowserDialog{Description="导出全部段、字节明细、字段明细及校验摘要"}){
                if(f.ShowDialog(this)!=DialogResult.OK)return;
                string dir=view.Export(f.SelectedPath);status.Text="已导出 "+dir;status.ForeColor=teal;
                System.Diagnostics.Process.Start("explorer.exe","\""+dir+"\"");
            }
        }
    }
}
