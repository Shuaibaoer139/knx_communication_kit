using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace KnxGroupMonitor
{
    internal sealed partial class ParameterEditor
    {
        private PageItem renderedPage;
        private bool foldingPage;
        private bool IsContentPage(TreeNode node){
            return node!=null && (node.Nodes.Count==0 || ((PageItem)node.Tag).Content.OfType<FieldItem>().Any());
        }
        private sealed class FieldSurface : Panel
        {
            internal FieldSurface(){DoubleBuffered=true;ResizeRedraw=true;}
        }
        private sealed class FieldLayout : TableLayoutPanel
        {
            internal FieldLayout(){DoubleBuffered=true;}
        }
        private void ClearForm(){
            renderedPage=null;
            while(formPage.Controls.Count>0)formPage.Controls[0].Dispose();
        }
        private bool ReuseFields(PageItem page){
            var old=renderedPage;
            if(old==null || old.Id!=page.Id || old.Content.Count!=page.Content.Count || formPage.Controls.Count!=1)return false;
            var table=(TableLayoutPanel)formPage.Controls[0];
            for(int i=0;i<page.Content.Count;i++){
                var section=page.Content[i] as SectionItem;
                if(section!=null){
                    var prior=old.Content[i] as SectionItem;
                    if(prior==null || section.Text!=prior.Text || section.Hint!=prior.Hint)return false;
                    continue;
                }
                var f=(FieldItem)page.Content[i];var oldField=old.Content[i] as FieldItem;
                if(oldField==null || oldField.Id!=f.Id || oldField.Type!=f.Type || oldField.Locked!=f.Locked ||
                    oldField.Label!=f.Label || oldField.Unit!=f.Unit || oldField.Original!=f.Original || oldField.Live!=f.Live)return false;
            }
            refreshing=true;
            try{
                for(int i=0;i<page.Content.Count;i++){
                    var f=page.Content[i] as FieldItem;if(f==null)continue;
                    var label=(Label)table.GetControlFromPosition(0,i);
                    Control edit=table.GetControlFromPosition(1,i);edit.Tag=f;
                    bool changed=Model.Draft.ContainsKey(f.Id);
                    string title=(changed?"●  ":"")+f.Label;
                    if(label.Text!=title){
                        label.Text=title;label.ForeColor=changed?Color.FromArgb(156,86,12):ink;
                        label.BackColor=changed?Color.FromArgb(255,247,219):Color.White;
                    }
                    if(((FieldItem)old.Content[i]).Value==f.Value)continue;
                    var num=edit as NumericUpDown;
                    if(num!=null){
                        decimal value;
                        if(!decimal.TryParse(f.Value,NumberStyles.Integer,CultureInfo.InvariantCulture,out value) ||
                           value<num.Minimum || value>num.Maximum)return false;
                        if(num.Value!=value)num.Value=value;
                    }else if(edit is CheckBox)((CheckBox)edit).Checked=f.Value=="1";
                    else if(edit is ComboBox)((ComboBox)edit).SelectedIndex=f.Type.Options.FindIndex(o=>o.Value==f.Value);
                    else if(edit is TextBox){if(edit.Text!=f.Value)edit.Text=f.Value;}
                    else edit.Text=f.Type.Format(f.Value,"");
                }
                renderedPage=page;return true;
            }finally{refreshing=false;}
        }
        private void RenderPage(TreeNode node){
            if(refreshing)return;
            var page=node==null?null:(PageItem)node.Tag;
            if(page!=null && !IsContentPage(node))return;
            if(page!=null && renderedPage==page)return;
            if(page!=null){
                string path="参数   /   "+page.Path.Replace(" / ","   ›   ");
                if(pageTitle.Text!=path)pageTitle.Text=path;
                if(ReuseFields(page))return;
            }
            bool keepScroll=page!=null && renderedPage!=null && page.Id==renderedPage.Id;
            int oldScroll=keepScroll?-formPage.AutoScrollPosition.Y:0;
            formPage.SuspendLayout();
            try{
                if(page==null){ClearForm();pageTitle.Text="参数";return;}
                var stack=new FieldLayout {Dock=DockStyle.Top,ColumnCount=3,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                    Padding=new Padding(16,9,14,12),Margin=Padding.Empty,BackColor=Color.White};
                stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,53));
                stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,47));
                stack.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,43));
                int row=0;
                foreach(var item in page.Content){
                    var section=item as SectionItem;
                    if(section!=null){
                        bool info=section.Hint=="Information",line=String.IsNullOrEmpty(section.Text);
                        var caption=Caption(line?"":(info?"ⓘ   ":"")+section.Text);
                        caption.Dock=DockStyle.Fill;
                        caption.Font=info||line?Font:boldUi;
                        if(info){
                            caption.BackColor=Color.FromArgb(230,243,252);caption.ForeColor=Color.FromArgb(15,84,129);
                            caption.Padding=new Padding(8,0,5,0);
                        }
                        if(line)caption.BackColor=Color.FromArgb(214,225,233);
                        caption.Margin=line?new Padding(1,9,1,9):new Padding(0,4,0,4);
                        caption.AutoEllipsis=true;hints.SetToolTip(caption,section.Text);
                        int width=Math.Max(260,formPage.ClientSize.Width-65);
                        int h=line?19:Math.Max(40,TextRenderer.MeasureText(caption.Text,caption.Font,new Size(width,0),TextFormatFlags.WordBreak).Height+18);
                        stack.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
                        stack.Controls.Add(caption,0,row++);stack.SetColumnSpan(caption,3);
                        continue;
                    }
                    var f=(FieldItem)item;
                    string raw=f.Value;
                    var name=Caption(f.Label);name.Dock=DockStyle.Fill;
                    name.Margin=new Padding(0,1,7,1);name.AutoEllipsis=true;
                    if(Model.Draft.ContainsKey(f.Id)){
                        name.Text="●  "+f.Label;name.ForeColor=Color.FromArgb(156,86,12);
                        name.BackColor=Color.FromArgb(255,247,219);
                    }
                    int labelWidth=Math.Max(148,(formPage.ClientSize.Width-96)/2);
                    int height=Math.Max(39,Math.Min(86,TextRenderer.MeasureText(name.Text,Font,new Size(labelWidth,0),TextFormatFlags.WordBreak).Height+12));
                    stack.RowStyles.Add(new RowStyle(SizeType.Absolute,height));
                    stack.Controls.Add(name,0,row);
                    Control edit;
                    if(f.Locked){
                        edit=Caption(f.Type.Format(raw,""));
                    }else if(f.Type.Options.Count==2 && f.Type.Options[0].Id==null && f.Type.Options[1].Id==null){
                        var box=new CheckBox{Checked=raw=="1",AutoSize=false,CheckAlign=ContentAlignment.MiddleLeft};
                        box.CheckedChanged+=delegate{CommitField((FieldItem)box.Tag,box.Checked?"1":"0");};
                        edit=box;
                    }else if(f.Type.Options.Count>0){
                        var options=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,DropDownWidth=375,DisplayMember="Text"};
                        foreach(var option in f.Type.Options)options.Items.Add(option.Text);
                        options.SelectedIndex=f.Type.Options.FindIndex(o=>o.Value==raw);
                        options.SelectionChangeCommitted+=delegate{
                            if(options.SelectedIndex>=0)CommitField((FieldItem)options.Tag,f.Type.Options[options.SelectedIndex].Value);
                        };
                        edit=options;
                    }else{
                        decimal min,max,num;
                        if(f.Type.Kind!="TypeText" && f.Type.Kind!="TypeFloat" &&
                            Decimal.TryParse(f.Type.Min,NumberStyles.Integer,CultureInfo.InvariantCulture,out min) &&
                            Decimal.TryParse(f.Type.Max,NumberStyles.Integer,CultureInfo.InvariantCulture,out max) &&
                            Decimal.TryParse(raw,NumberStyles.Integer,CultureInfo.InvariantCulture,out num) && num>=min && num<=max){
                            var number=new NumericUpDown{Minimum=min,Maximum=max,Value=num,ThousandsSeparator=false};
                            number.ValueChanged+=delegate{CommitField((FieldItem)number.Tag,number.Value.ToString(CultureInfo.InvariantCulture));};
                            edit=number;
                        }else{
                            var text=new TextBox{Text=raw};
                            text.Validating+=delegate(object sender,System.ComponentModel.CancelEventArgs e){
                                if(!refreshing && !text.IsDisposed && text.Text!=((FieldItem)text.Tag).Value){
                                    try{f.Type.Validate(text.Text);CommitField((FieldItem)text.Tag,text.Text);}
                                    catch(Exception ex){status.Text=ex.Message;e.Cancel=true;}
                                }
                            };
                            text.KeyDown+=delegate(object sender,KeyEventArgs e){
                                if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;CommitField((FieldItem)text.Tag,text.Text);}
                            };
                            edit=text;
                        }
                    }
                    string tip=f.Definition.Key+"  "+f.Label+"\r\n原值  "+f.Type.Format(f.Original,f.Unit)+
                        (f.Live!=null?"    设备  "+f.Type.Format(f.Live,f.Unit):"")+(f.Locked?"    只读":"");
                    hints.SetToolTip(name,tip);hints.SetToolTip(edit,tip);
                    edit.Name=f.Definition.Key;edit.Tag=f;edit.Anchor=AnchorStyles.Left|AnchorStyles.Right;
                    edit.Margin=new Padding(3,2,4,2);
                    stack.Controls.Add(edit,1,row);
                    var unit=Caption(f.Unit??"");unit.Dock=DockStyle.Fill;unit.ForeColor=Color.SlateGray;
                    stack.Controls.Add(unit,2,row++);
                }
                if(row==0)stack.Controls.Add(Caption("当前页面没有启用的参数。"),0,0);
                refreshing=true;
                var previous=formPage.Controls.Count>0?formPage.Controls[0]:null;
                formPage.Controls.Add(stack);stack.BringToFront();renderedPage=page;
                if(previous!=null)previous.Dispose();
            }finally{formPage.ResumeLayout(true);formPage.AutoScrollPosition=new Point(0,oldScroll);refreshing=false;}
        }
        private bool rerenderPending;
        private void CommitField(FieldItem f,string value){
            if(refreshing || busy || Model==null || !Model.Fields.Contains(f) || f.Locked)return;
            try{
                string normalized=f.Type.Validate(value);
                string current;
                if(!Model.Draft.TryGetValue(f.Id,out current))current=f.Original;
                if(normalized==current)return;
                if(!rerenderPending)Model.UndoSnapshot=new Dictionary<string,string>(Model.Draft);
                Model.Set(f,normalized);
                if(rerenderPending)return;
                rerenderPending=true;
                var owner=Model;
                BeginInvoke(new Action(delegate{
                    rerenderPending=false;
                    if(IsDisposed || Model!=owner)return;
                    if(advanced)RebuildTree(false);
                    else {
                        Model.Recalculate(Eligible?sample:null);
                        RefreshFunctions(false);UpdateSummary();
                    }
                    status.Text=f.Definition.Key+" 已更新草稿    ·    "+
                        (coBindings!=null && !String.IsNullOrEmpty(coBindings.Message)?coBindings.Message:Model.Objects.Count+" 个有效通信对象")+
                        (coBindings!=null && coBindings.Hidden(true).Length>0?"    ·    有已绑定对象被隐藏，请核对待处理绑定":"")+
                        "    ·    设备未更改";
                }));
            }catch(Exception ex){status.Text=ex.Message;}
        }
    }
}
