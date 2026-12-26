using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace KnxGroupMonitor
{
    // Edits a private copy. No group telegram or device download is triggered here.
    internal sealed class PresetWindow : Form
    {
        readonly FolderBindings links;
        readonly GroupObject selected;
        readonly ComboBox area=new ComboBox();
        readonly TextBox search=new TextBox();
        readonly CheckBox onlySelected=new CheckBox(),onlyChanged=new CheckBox();
        readonly DataGridView grid=new DataGridView();
        readonly Label info=new Label(),note=new Label(),total=new Label();
        readonly Button accept=new Button(),save=new Button(),restore=new Button();
        readonly Dictionary<string,int> edits=new Dictionary<string,int>();
        readonly Color ink=Color.FromArgb(26,50,68),teal=Color.FromArgb(0,99,96);
        DefaultBindings table;
        bool rendering;
        internal DefaultBindings Result {get;private set;}

        static TableLayoutPanel Row(params int[] widths){
            var line=new TableLayoutPanel{Dock=DockStyle.Fill,Margin=Padding.Empty,RowCount=1,ColumnCount=widths.Length};
            foreach(int w in widths)line.ColumnStyles.Add(w==0?new ColumnStyle(SizeType.Percent,100):new ColumnStyle(SizeType.Absolute,w));
            return line;
        }
        Label Caption(string text){
            return new Label{Text=text,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,Dock=DockStyle.Fill};
        }
        Button ActionButton(Button b,string text,Action action){
            b.Text=text;b.FlatStyle=FlatStyle.Flat;b.Dock=DockStyle.Fill;b.BackColor=b==accept?teal:Color.White;
            b.ForeColor=b==accept?Color.White:ink;b.FlatAppearance.BorderColor=b==accept?teal:Color.FromArgb(187,202,211);
            b.Click+=delegate{
                if(!grid.EndEdit())return;
                try{action();}catch(Exception ex){Error(ex.Message);}
            };
            return b;
        }
        internal PresetWindow(FolderBindings source,GroupObject co){
            links=source;selected=co;
            Text="预置组地址 · KNX Communication Kit";Font=new Font("Microsoft YaHei UI",9.5F);
            ForeColor=ink;BackColor=Color.FromArgb(241,245,247);StartPosition=FormStartPosition.CenterParent;
            ClientSize=new Size(1110,co==null?625:440);MinimumSize=new Size(970,410);
            var shell=new TableLayoutPanel{ColumnCount=1,RowCount=6,Padding=new Padding(15),Dock=DockStyle.Fill};
            foreach(int h in new[]{47,48,47,0,42,48})shell.RowStyles.Add(h==0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,h));
            Controls.Add(shell);
            var top=Row(0,124,114,114,114);
            var title=Caption("预置组地址   ·   "+DefaultBindings.Family(links.Model.AppId));
            title.Font=new Font(Font.FontFamily,13,FontStyle.Bold);top.Controls.Add(title);
            var generate=ActionButton(new Button(),"一键生成",Generate);
            generate.BackColor=teal;generate.ForeColor=Color.White;
            top.Controls.Add(generate);
            top.Controls.Add(ActionButton(new Button(),"导入 XML…",OpenFile));
            var builtin=ActionButton(new Button(),"内置表",BuiltIn);
            builtin.Enabled=DefaultBindings.BuiltIn(links.Model.AppId)!=null;
            top.Controls.Add(builtin);
            top.Controls.Add(ActionButton(save,"导出 XML…",SaveFile));shell.Controls.Add(top);
            info.Dock=DockStyle.Fill;info.BackColor=Color.White;info.Padding=new Padding(9,0,6,0);
            info.TextAlign=ContentAlignment.MiddleLeft;info.AutoEllipsis=true;shell.Controls.Add(info);
            var filters=Row(192,48,0,145,119,117);
            area.DropDownStyle=ComboBoxStyle.DropDownList;area.Dock=search.Dock=DockStyle.Fill;
            area.Margin=search.Margin=new Padding(3,9,10,3);
            filters.Controls.Add(area);filters.Controls.Add(Caption("搜索"));filters.Controls.Add(search);
            onlySelected.Text=co==null?"当前对象":"仅 CO "+co.Number+" 的类型";
            onlySelected.Enabled=onlySelected.Checked=co!=null;onlyChanged.Text="仅看更改";
            onlySelected.Dock=onlyChanged.Dock=DockStyle.Fill;
            filters.Controls.Add(onlySelected);filters.Controls.Add(onlyChanged);
            total.TextAlign=ContentAlignment.MiddleRight;total.Dock=DockStyle.Fill;total.ForeColor=teal;
            filters.Controls.Add(total);shell.Controls.Add(filters);
            grid.Dock=DockStyle.Fill;grid.RowHeadersVisible=grid.AllowUserToAddRows=grid.AllowUserToDeleteRows=false;
            grid.AllowUserToResizeRows=grid.MultiSelect=false;grid.RowTemplate.Height=32;
            grid.BackgroundColor=Color.White;grid.BorderStyle=BorderStyle.None;grid.EnableHeadersVisualStyles=false;
            grid.ColumnHeadersHeight=36;grid.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(223,234,240);
            grid.GridColor=Color.FromArgb(220,230,235);grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
            grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(202,235,232);grid.DefaultCellStyle.SelectionForeColor=ink;
            grid.EditMode=DataGridViewEditMode.EditOnKeystrokeOrF2;
            string[] names={"CO","功能","名称","DPT","位数","引用","预置地址 · 可编辑","已绑定地址","状态"};
            int[] widths={59,135,0,82,56,62,150,139,122};
            for(int i=0;i<names.Length;i++){
                var col=new DataGridViewTextBoxColumn{HeaderText=names[i],ReadOnly=i!=6,SortMode=DataGridViewColumnSortMode.NotSortable};
                if(widths[i]==0){col.AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;col.MinimumWidth=116;}else col.Width=widths[i];
                if(i==6){col.DefaultCellStyle.BackColor=Color.FromArgb(232,244,253);col.DefaultCellStyle.ForeColor=Color.FromArgb(0,88,150);}
                grid.Columns.Add(col);
            }
            grid.CellValidating+=ValidateAddress;
            grid.CellEndEdit+=delegate(object sender,DataGridViewCellEventArgs args){
                if(rendering || args.RowIndex<0 || args.ColumnIndex!=6)return;
                var row=grid.Rows[args.RowIndex];var p=(DefaultBindings.Preset)row.Tag;
                int value=BindingTables.ParseGa(Convert.ToString(row.Cells[6].Value));
                if(value==p.Address)edits.Remove(p.Key);else edits[p.Key]=value;
                row.Cells[6].Value=BindingTables.Ga(value);
                MarkRows();
            };
            shell.Controls.Add(grid);
            note.Dock=DockStyle.Fill;note.AutoEllipsis=true;note.TextAlign=ContentAlignment.MiddleLeft;shell.Controls.Add(note);
            var bottom=Row(129,0,160,100);
            bottom.Controls.Add(ActionButton(restore,"撤回本行修改",UndoRow));
            bottom.Controls.Add(Caption("双击蓝色地址可编辑。应用预置表不会改写当前绑定。"));
            bottom.Controls.Add(ActionButton(accept,"应用到本地工程",Apply));
            var close=new Button{Text="关闭",BackColor=Color.White,FlatStyle=FlatStyle.Flat,Dock=DockStyle.Fill,CausesValidation=false};
            close.Click+=delegate{DialogResult=DialogResult.Cancel;Close();};CancelButton=close;
            bottom.Controls.Add(close);shell.Controls.Add(bottom);
            area.SelectedIndexChanged+=delegate{RefreshRows();};search.TextChanged+=delegate{RefreshRows();};
            onlySelected.CheckedChanged+=delegate{
                if(!onlySelected.Checked && ClientSize.Height<625){
                    ClientSize=new Size(ClientSize.Width,Math.Min(625,Screen.FromControl(this).WorkingArea.Height-75));
                    if(Bottom>Screen.FromControl(this).WorkingArea.Bottom)Top=Screen.FromControl(this).WorkingArea.Bottom-Height;
                }
                RefreshRows();
            };
            onlyChanged.CheckedChanged+=delegate{RefreshRows();};
            FormClosing+=delegate(object sender,FormClosingEventArgs args){
                if(DialogResult!=DialogResult.OK && !ConfirmDiscard()){DialogResult=DialogResult.None;args.Cancel=true;}
            };
            SetTable(source.Defaults);
        }
        bool ConfirmDiscard(){
            return edits.Count==0 || MessageBox.Show(this,"放弃还没有应用的预置地址修改？","预置地址",MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        }
        void SetTable(DefaultBindings source){
            rendering=true;
            table=source;edits.Clear();search.Text="";onlyChanged.Checked=false;
            area.Items.Clear();area.Items.Add("全部功能");
            if(table!=null)foreach(string label in table.Rows.Select(r=>r.Folder).Distinct())area.Items.Add(label);
            area.SelectedIndex=0;rendering=false;
            RefreshRows();
        }
        void Error(string msg){note.ForeColor=Color.Firebrick;note.Text=msg;}
        int Address(DefaultBindings.Preset row){int n;return edits.TryGetValue(row.Key,out n)?n:row.Address;}
        void ValidateAddress(object sender,DataGridViewCellValidatingEventArgs e){
            if(rendering || e.ColumnIndex!=6 || e.RowIndex<0 || !grid.IsCurrentCellInEditMode)return;
            try{BindingTables.ParseGa(Convert.ToString(e.FormattedValue));}
            catch(Exception ex){Error(ex.Message);e.Cancel=true;}
        }
        void RefreshRows(){
            if(rendering || !grid.EndEdit())return;
            rendering=true;
            try{
                grid.Rows.Clear();
                if(table==null){info.Text="点「一键生成」为所有通道和类型分配地址，或直接导入 XML。";return;}
                string text=search.Text.Trim();
                string location=selected==null?"":("    /    CO "+selected.Number+"  "+selected.Label+"    "+selected.Dpt+"  "+DefaultBindings.Bits(selected)+" 位");
                info.Text=table.Name+location;
                var rows=new List<DataGridViewRow>();
                var active=links.Model.Objects.ToDictionary(o=>o.Number);
                foreach(var p in table.Rows.OrderBy(p=>p.Number)){
                    if(onlySelected.Checked && selected!=null && selected.Number!=p.Number)continue;
                    if(onlyChanged.Checked && !edits.ContainsKey(p.Key))continue;
                    if(area.SelectedIndex>0 && p.Folder!=area.Text)continue;
                    string ga=BindingTables.Ga(Address(p));
                    if(text!="" && (p.Label+" "+p.Folder+" "+p.Title+" "+ga).IndexOf(text,StringComparison.OrdinalIgnoreCase)<0)continue;
                    GroupObject obj;int bound;
                    bool current=active.TryGetValue(p.Number,out obj) && table.Find(obj,out bound) && bound==p.Address;
                    var row=new DataGridViewRow{Tag=p,Height=32};
                    row.CreateCells(grid,p.Number,p.Folder,p.Title,p.Dpt=="RAW"?"未声明":p.Dpt,p.Bits,p.Reference==""?"—":"R-"+p.Reference,ga,
                        current?links.Address(p.Number):"—",current?"当前类型":"备选");
                    if(current)row.Cells[8].Style.ForeColor=teal;
                    rows.Add(row);
                }
                if(rows.Count>0)grid.Rows.AddRange(rows.ToArray());
            }finally{rendering=false;MarkRows();}
        }
        void MarkRows(){
            accept.Enabled=table!=null;
            save.Enabled=true;
            save.Text=table==null?"生成并导出…":"导出 XML…";
            restore.Enabled=edits.Count!=0;
            total.Text=grid.Rows.Count+" 项";
            if(table==null){note.Text="可直接生成并导出所有 CO 地址，不改动工程绑定。";return;}
            var duplicates=new HashSet<int>(table.Rows.GroupBy(Address).Where(g=>g.Count()>1).Select(g=>g.Key));
            foreach(DataGridViewRow row in grid.Rows){
                var p=(DefaultBindings.Preset)row.Tag;
                row.Cells[6].Style.BackColor=duplicates.Contains(Address(p))?Color.MistyRose:
                    edits.ContainsKey(p.Key)?Color.FromArgb(255,241,202):Color.FromArgb(232,244,253);
            }
            if(duplicates.Count>0){
                var entries=table.Rows.Where(p=>Address(p)==duplicates.First()).Take(2);
                Error("地址冲突    "+BindingTables.Ga(duplicates.First())+"    "+String.Join(" 和 ",entries.Select(p=>p.Label)));
                save.Enabled=accept.Enabled=false;
            }else{
                note.ForeColor=teal;int raw=table.Rows.Count(p=>p.Dpt=="RAW");
                note.Text="全表 "+table.Rows.Count+" 项    ·    已改 "+edits.Count+" 项    ·    "+
                    (raw==0?"校验通过":raw+" 项无 DPT，仅预留地址，不能自动写值");
            }
        }
        void UndoRow(){
            if(grid.CurrentRow==null)return;
            var p=(DefaultBindings.Preset)grid.CurrentRow.Tag;
            edits.Remove(p.Key);RefreshRows();
        }
        void Generate(){
            if(!grid.EndEdit())return;
            var next=DefaultBindings.Generate(links,table==null?null:table.Edit(edits));
            onlySelected.Checked=false;SetTable(next);
        }
        void OpenFile(){
            using(var dlg=new OpenFileDialog{Filter="预置表或 ETS 组地址 XML|*.xml"}){
                if(dlg.ShowDialog(this)!=DialogResult.OK)return;
                var next=DefaultBindings.Import(dlg.FileName,links.Model);
                if(ConfirmDiscard()){onlySelected.Checked=false;SetTable(next);}
            }
        }
        void BuiltIn(){
            string path=DefaultBindings.BuiltIn(links.Model.AppId);
            if(path==null)throw new InvalidDataException("当前产品没有内置表。");
            var next=DefaultBindings.Read(path,links.Model.AppId);
            if(ConfirmDiscard())SetTable(next);
        }
        void SaveFile(){
            if(table==null)Generate();
            if(table==null || !save.Enabled)return;
            var result=table.Edit(edits);
            using(var dlg=new SaveFileDialog{Filter="预置组地址|*.xml",FileName=DefaultBindings.Family(links.Model.AppId)+"-bindings.xml",DefaultExt="xml"}){
                if(dlg.ShowDialog(this)!=DialogResult.OK)return;
                result.SaveCopy(dlg.FileName);
                note.Text="已另存 "+dlg.FileName+"。要在本地工程中使用，请点「应用到本地工程」。";
            }
        }
        void Apply(){Result=table.Edit(edits);DialogResult=DialogResult.OK;}
    }
}
