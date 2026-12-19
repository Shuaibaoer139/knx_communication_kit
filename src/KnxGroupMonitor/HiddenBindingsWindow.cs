using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace KnxGroupMonitor
{
    internal sealed class HiddenBindingsWindow:Form
    {
        readonly FolderBindings links;
        readonly DataGridView grid=new DataGridView();
        readonly CheckBox includeOld=new CheckBox();
        readonly Label total=new Label();
        readonly Button remove=new Button();
        readonly HashSet<int> marked=new HashSet<int>();
        readonly int[] original,affected;
        bool loading;
        internal int[] SelectedNumbers {get;private set;}
        static TableLayoutPanel Bar(params int[] widths){
            var p=new TableLayoutPanel{ColumnCount=widths.Length,RowCount=1,Dock=DockStyle.Fill,Margin=Padding.Empty};
            foreach(int w in widths)p.ColumnStyles.Add(w==0?new ColumnStyle(SizeType.Percent,100):new ColumnStyle(SizeType.Absolute,w));
            return p;
        }
        Label Line(string text){
            return new Label{Text=text,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
        }
        Button ActionButton(string text,Action action){
            var b=new Button{Text=text,Dock=DockStyle.Fill,FlatStyle=FlatStyle.Flat,BackColor=Color.White};
            b.FlatAppearance.BorderColor=Color.FromArgb(187,202,211);b.Click+=delegate{action();};return b;
        }
        internal HiddenBindingsWindow(FolderBindings bindings){
            links=bindings;
            affected=links.Hidden(true);
            original=links.Hidden(false).Except(affected).ToArray();
            marked.UnionWith(affected);
            Text="核对隐藏绑定 · KNX Communication Kit";
            StartPosition=FormStartPosition.CenterParent;Font=new Font("Microsoft YaHei UI",9.5F);
            ClientSize=new Size(1070,affected.Length>5 || affected.Length==0?590:410);
            MinimumSize=new Size(860,400);
            ForeColor=Color.FromArgb(24,52,70);BackColor=Color.FromArgb(241,245,247);
            var shell=new TableLayoutPanel{ColumnCount=1,RowCount=5,Dock=DockStyle.Fill,Padding=new Padding(15)};
            foreach(int h in new[]{47,49,42,0,49})shell.RowStyles.Add(h==0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,h));
            Controls.Add(shell);
            var head=Line("已隐藏的对象   ·   待处理 "+affected.Length+" 个     工程原有 "+original.Length+" 个");
            head.Font=new Font(Font.FontFamily,13,FontStyle.Bold);shell.Controls.Add(head);
            var why=Line("参数变化后，这些对象当前未启用。可以保留关联并重新启用相应功能，或解除选中对象的本地绑定。下载前须处理无效绑定。");
            why.BackColor=Color.FromArgb(255,241,220);why.ForeColor=Color.FromArgb(123,67,14);
            why.Padding=new Padding(8,0,4,0);shell.Controls.Add(why);
            var controls=Bar(0,162,112,115);
            includeOld.Text="显示工程原有隐藏项（"+original.Length+"）";
            includeOld.Enabled=original.Length>0 && affected.Length>0;
            includeOld.Checked=affected.Length==0;
            includeOld.Dock=DockStyle.Fill;
            includeOld.CheckedChanged+=delegate{Render();};
            controls.Controls.Add(includeOld);
            controls.Controls.Add(ActionButton("只选待处理项",delegate{marked.Clear();marked.UnionWith(affected);Render();}));
            controls.Controls.Add(ActionButton("选中可见项",delegate{marked.UnionWith(VisibleNumbers());Render();}));
            controls.Controls.Add(ActionButton("取消选择",delegate{marked.Clear();Render();}));
            shell.Controls.Add(controls);
            grid.Dock=DockStyle.Fill;grid.RowHeadersVisible=grid.MultiSelect=grid.AllowUserToAddRows=grid.AllowUserToDeleteRows=grid.AllowUserToResizeRows=false;
            grid.RowTemplate.Height=33;grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect;
            grid.BackgroundColor=Color.White;grid.BorderStyle=BorderStyle.None;grid.ColumnHeadersHeight=35;
            grid.EnableHeadersVisualStyles=false;grid.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(225,235,241);
            grid.GridColor=Color.FromArgb(220,231,236);grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
            grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(206,235,232);grid.DefaultCellStyle.SelectionForeColor=ForeColor;
            grid.Columns.Add(new DataGridViewCheckBoxColumn{HeaderText="选择",Width=53});
            string[] names={"来源","CO","对象名称","原 DPT","当前工程地址","设备回读"};
            int[] widths={100,54,0,94,165,146};
            for(int i=0;i<names.Length;i++){
                var column=new DataGridViewTextBoxColumn{HeaderText=names[i],ReadOnly=true,SortMode=DataGridViewColumnSortMode.NotSortable};
                if(widths[i]==0)column.AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;else column.Width=widths[i];
                grid.Columns.Add(column);
            }
            grid.CurrentCellDirtyStateChanged+=delegate{if(grid.IsCurrentCellDirty)grid.CommitEdit(DataGridViewDataErrorContexts.Commit);};
            grid.CellValueChanged+=delegate(object sender,DataGridViewCellEventArgs e){
                if(loading || e.RowIndex<0 || e.ColumnIndex!=0)return;
                var row=grid.Rows[e.RowIndex];
                if(row.Tag==null)return;
                if(Convert.ToBoolean(row.Cells[0].Value))marked.Add((int)row.Tag);else marked.Remove((int)row.Tag);
                Count();
            };
            shell.Controls.Add(grid);
            var foot=Bar(0,169,147);
            total.Dock=DockStyle.Fill;total.TextAlign=ContentAlignment.MiddleLeft;foot.Controls.Add(total);
            remove.Text="解除选中绑定";remove.Dock=DockStyle.Fill;remove.FlatStyle=FlatStyle.Flat;
            remove.Click+=delegate{
                var selected=VisibleNumbers().Where(marked.Contains).ToArray();
                if(selected.Length==0)return;
                SelectedNumbers=selected;DialogResult=DialogResult.OK;
            };
            foot.Controls.Add(remove);
            var close=ActionButton("保留并返回",delegate{DialogResult=DialogResult.Cancel;});
            foot.Controls.Add(close);CancelButton=close;shell.Controls.Add(foot);
            Render();
        }
        IEnumerable<int> VisibleNumbers(){return includeOld.Checked?affected.Concat(original):affected;}
        void Count(){
            var count=VisibleNumbers().Count(marked.Contains);
            total.Text="已选 "+count+" 个对象   ·   只解除当前可见且勾选的项，保留原始工程和设备配置。";
            remove.Enabled=count>0;
            remove.BackColor=count>0?Color.FromArgb(0,99,96):Color.FromArgb(227,235,239);
            remove.ForeColor=count>0?Color.White:ForeColor;
        }
        void Render(){
            loading=true;
            try{
                if(!includeOld.Checked)marked.ExceptWith(original);
                grid.Rows.Clear();
                foreach(var n in VisibleNumbers()){
                    GroupObject co;
                    bool recent=links.Known.TryGetValue(n,out co);
                    if(!recent)co=links.Model.InactiveDescription(n);
                    string device=links.FromDevice?BindingTables.Display(links.Base,n):"未读取";
                    int i=grid.Rows.Add(marked.Contains(n),recent?"待处理":"原有隐藏",n,co==null?"未启用的通信对象":co.Label,
                        co==null?"—":co.Dpt,BindingTables.Display(links.Current,n),device==""?"无绑定":device);
                    grid.Rows[i].Tag=n;
                    if(recent)grid.Rows[i].Cells[1].Style.ForeColor=Color.FromArgb(171,78,13);
                }
            }finally{loading=false;Count();}
        }
    }
}
