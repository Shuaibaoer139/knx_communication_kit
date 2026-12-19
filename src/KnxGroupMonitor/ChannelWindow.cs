using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace KnxGroupMonitor
{
    internal sealed class ChannelWindow : Form
    {
        readonly DynamicModel model;
        readonly ComboBox source=new ComboBox();
        readonly CheckedListBox targets=new CheckedListBox();
        readonly Label title=new Label(),summary=new Label();
        readonly TextBox preview=new TextBox();
        readonly Button apply=new Button(),save=new Button();
        readonly Color teal=Color.FromArgb(0,99,96);
        readonly int[] channels;
        readonly List<int> available=new List<int>();
        ChannelTemplate imported;
        ChannelTemplate.Plan plan;
        bool loading;

        static TableLayoutPanel Bar(params int[] widths){
            var p=new TableLayoutPanel{ColumnCount=widths.Length,RowCount=1,Dock=DockStyle.Fill,Margin=Padding.Empty};
            foreach(int w in widths)p.ColumnStyles.Add(w==0?new ColumnStyle(SizeType.Percent,100):new ColumnStyle(SizeType.Absolute,w));
            return p;
        }
        Label Line(string text){
            return new Label{Text=text,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
        }
        Button Style(Button b,string text,EventHandler click){
            b.Click+=click;b.Dock=DockStyle.Fill;b.FlatStyle=FlatStyle.Flat;b.Text=text;
            b.BackColor=Color.White;b.FlatAppearance.BorderColor=Color.FromArgb(181,198,210);
            return b;
        }
        string Caption(int ch){
            string symbol="CH"+ch+"_WorkMode";
            var f=model.Fields.First(x=>x.Visible && x.Definition.Symbol==symbol);
            return ChannelTemplate.Letter(ch)+" 通道     "+(f.Value=="1"?"供暖":f.Value=="0"?"开关":f.Value);
        }
        internal ChannelWindow(DynamicModel m){
            model=m;channels=ChannelTemplate.Channels(m);
            if(channels.Length==0)throw new InvalidDataException("没有可编辑通道。");
            Text="通道模板 · KNX Communication Kit";Font=new Font("Microsoft YaHei UI",9.5F);
            ForeColor=Color.FromArgb(21,54,70);BackColor=Color.FromArgb(241,245,247);
            ClientSize=new Size(1120,688);MinimumSize=new Size(850,560);StartPosition=FormStartPosition.CenterParent;
            var shell=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=6,Padding=new Padding(15)};
            foreach(int h in new[]{46,46,46,0,42,48})
                shell.RowStyles.Add(h==0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,h));
            Controls.Add(shell);
            var heading=Line("通道模板   ·   "+m.AppId);
            heading.Font=new Font(Font.FontFamily,13,FontStyle.Bold);shell.Controls.Add(heading);
            var controls=Bar(90,0,137,137);
            controls.Controls.Add(Line("模板来源"));
            source.DropDownStyle=ComboBoxStyle.DropDownList;source.Dock=DockStyle.Fill;source.Margin=new Padding(3,9,12,3);
            foreach(int ch in channels)source.Items.Add(Caption(ch));
            controls.Controls.Add(source);
            controls.Controls.Add(Style(new Button(),"载入模板…",LoadFile));
            controls.Controls.Add(Style(save,"保存模板…",SaveFile));
            shell.Controls.Add(controls);
            shell.Controls.Add(Line("复制当前可见、可编辑的参数。保留各通道说明和原有组地址。仅修改草稿，可从工程工具撤销整批操作。"));
            var body=Bar(200,0);
            var left=new TableLayoutPanel{ColumnCount=1,RowCount=3,Dock=DockStyle.Fill};
            left.RowStyles.Add(new RowStyle(SizeType.Absolute,36));left.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            left.RowStyles.Add(new RowStyle(SizeType.Absolute,42));left.Controls.Add(Line("目标通道"));
            targets.Dock=DockStyle.Fill;targets.CheckOnClick=true;targets.IntegralHeight=false;targets.BorderStyle=BorderStyle.None;
            targets.Font=new Font(Font.FontFamily,11);left.Controls.Add(targets);
            var all=Bar(0,90);
            all.Controls.Add(Style(new Button(),"全选",delegate{SelectAll(true);}));
            all.Controls.Add(Style(new Button(),"清除",delegate{SelectAll(false);}));
            left.Controls.Add(all);body.Controls.Add(left);
            var right=new TableLayoutPanel{ColumnCount=1,RowCount=2,Dock=DockStyle.Fill};
            right.RowStyles.Add(new RowStyle(SizeType.Absolute,36));right.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            title.Dock=DockStyle.Fill;title.TextAlign=ContentAlignment.MiddleLeft;title.ForeColor=teal;right.Controls.Add(title);
            preview.Dock=DockStyle.Fill;preview.BackColor=Color.White;preview.BorderStyle=BorderStyle.FixedSingle;
            preview.ReadOnly=preview.Multiline=true;preview.ScrollBars=ScrollBars.Both;preview.WordWrap=false;
            right.Controls.Add(preview);body.Controls.Add(right);shell.Controls.Add(body);
            summary.Dock=DockStyle.Fill;summary.TextAlign=ContentAlignment.MiddleLeft;summary.AutoEllipsis=true;
            shell.Controls.Add(summary);
            var bottom=Bar(0,157,112);
            bottom.Controls.Add(Line("隐藏对象的绑定仍保留在工程中，请在「对象与组地址」里复核。"));
            bottom.Controls.Add(Style(apply,"应用到草稿",Apply));
            var cancel=Style(new Button(),"取消",delegate{DialogResult=DialogResult.Cancel;});
            bottom.Controls.Add(cancel);CancelButton=cancel;shell.Controls.Add(bottom);
            source.SelectedIndexChanged+=delegate{if(!loading)RefreshTargets();};
            targets.ItemCheck+=delegate(object sender,ItemCheckEventArgs e){
                if(!loading)RefreshPlan(e.Index,e.NewValue==CheckState.Checked);
            };
            source.SelectedIndex=0;
        }
        ChannelTemplate Current(){
            return source.SelectedIndex==channels.Length?imported:ChannelTemplate.Capture(model,channels[source.SelectedIndex]);
        }
        void RefreshTargets(){
            loading=true;
            try {
                targets.Items.Clear();available.Clear();
                foreach(int ch in channels){
                    if(source.SelectedIndex<channels.Length && ch==channels[source.SelectedIndex])continue;
                    targets.Items.Add(Caption(ch));available.Add(ch);
                }
            }finally{loading=false;}
            RefreshPlan(-1,false);
        }
        void SelectAll(bool select){
            loading=true;
            try{for(int i=0;i<available.Count;i++)targets.SetItemChecked(i,select);}
            finally{loading=false;}
            RefreshPlan(-1,false);
        }
        void RefreshPlan(int changingIndex,bool check){
            plan=null;apply.Enabled=false;save.Enabled=false;apply.BackColor=Color.FromArgb(222,230,235);
            summary.ForeColor=teal;preview.Clear();title.Text="参数与通信对象变化";
            try{
                var template=Current();
                var selected=available.Where((ch,index)=>index==changingIndex?check:targets.GetItemChecked(index)).ToArray();
                title.Text="模板包含 "+template.Values.Count+" 项设置    ·    已选 "+selected.Length+" 个目标通道";
                save.Enabled=true;
                if(selected.Length==0){
                    preview.Text=String.Join("\r\n",template.Values.Select(p=>p.Key+"    "+p.Value.Value));
                    summary.Text="左侧勾选目标通道后预览差异。当前显示模板中保存的原始值。";return;
                }
                plan=template.Preview(model,selected);
                preview.Text=plan.Preview.Length==0?"所选通道与模板一致。":plan.Preview;
                summary.Text=String.Format("草稿更改 {0} 项    ·    隐藏 {1} 个对象    ·    启用 {2} 个对象",
                    plan.Changes,plan.Hidden.Length,plan.Enabled.Length);
                apply.Enabled=plan.Changes!=0;
                if(apply.Enabled){apply.BackColor=teal;apply.ForeColor=Color.White;}
            }catch(Exception ex){summary.Text=ex.Message;summary.ForeColor=Color.Firebrick;}
        }
        void Apply(object sender,EventArgs e){
            if(plan==null || !apply.Enabled)return;
            try{plan.Apply(model);DialogResult=DialogResult.OK;}
            catch(Exception ex){summary.ForeColor=Color.Firebrick;summary.Text=ex.Message;apply.Enabled=false;}
        }
        void SaveFile(object sender,EventArgs e){
            using(var file=new SaveFileDialog{Filter="通道模板|*.knxchannel",FileName="Channel-"+ChannelTemplate.Letter(Current().Source)+".knxchannel"}){
                if(file.ShowDialog(this)!=DialogResult.OK)return;
                try{Current().Save(file.FileName);summary.Text="已保存 "+file.FileName;}
                catch(Exception ex){summary.ForeColor=Color.Firebrick;summary.Text=ex.Message;}
            }
        }
        void LoadFile(object sender,EventArgs e){
            using(var file=new OpenFileDialog{Filter="通道模板|*.knxchannel"}){
                if(file.ShowDialog(this)!=DialogResult.OK)return;
                try{
                    var t=ChannelTemplate.Load(file.FileName,model);
                    loading=true;
                    if(imported!=null)source.Items.RemoveAt(channels.Length);
                    imported=t;
                    source.Items.Add("文件  ·  "+Path.GetFileName(file.FileName)+"  ·  原通道 "+ChannelTemplate.Letter(t.Source));
                    source.SelectedIndex=channels.Length;loading=false;RefreshTargets();
                }catch(Exception ex){loading=false;summary.ForeColor=Color.Firebrick;summary.Text=ex.Message;}
            }
        }
    }
}
