using System;
using System.Drawing;
using System.Windows.Forms;

namespace DeskMeter {
internal sealed class LayoutEditor {
    readonly Preferences prefs;
    readonly Action apply;
    readonly ComboBox mode=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="排版方式"};
    readonly ComboBox align=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="文字对齐"};
    readonly NumericUpDown gap=new NumericUpDown{Minimum=0,Maximum=32,AccessibleName="行间距"};
    readonly NumericUpDown spaces=new NumericUpDown{Minimum=1,Maximum=16,AccessibleName="项间隔"};
    readonly ListView order=new ListView{View=View.Details,FullRowSelect=true,HideSelection=false,MultiSelect=false,ShowItemToolTips=true,HeaderStyle=ColumnHeaderStyle.Nonclickable,AccessibleName="指标排列顺序"};
    readonly Button up=new Button{Text="上移"},down=new Button{Text="下移"};
    readonly CheckBox fresh=new CheckBox{Text="另起一行",AutoSize=true};
    bool updating;
    HudArrangement Layout {get{return prefs.Hud.Arrangement;}}
    int Selected {get{return order.SelectedIndices.Count==0?-1:order.SelectedIndices[0];}}
    internal LayoutEditor(TabPage page,Preferences p,Action changed,Action editText=null){
        prefs=p;apply=changed;page.AutoScroll=true;
        Caption(page,"排版方式",16,16,149);Caption(page,"文字对齐",174,16,104);
        Caption(page,"行间距（像素）",292,16,104);Caption(page,"项间隔（空格）",408,16,107);
        mode.Items.AddRange(new object[]{"紧凑分组","每项一行","自定义分行","自由文字模板"});align.Items.AddRange(new object[]{"左对齐","居中","右对齐"});
        Put(page,mode,16,45,146,29);Put(page,align,174,45,105,29);Put(page,gap,292,45,101,29);Put(page,spaces,408,45,99,29);
        Caption(page,"指标顺序",16,92,255);
        order.Columns.Add("分组",54);order.Columns.Add("指标",166);order.Columns.Add("桌面",62);
        order.Resize+=delegate{FitColumns();};
        Put(page,order,16,122,341,292);
        Put(page,up,373,124,134,31);Put(page,down,373,165,134,31);Put(page,fresh,375,213,130,30);
        var edit=new Button{Text="编辑文字模板…"};Put(page,edit,373,270,134,31);edit.Click+=delegate{if(editText!=null)editText();};
        var reset=new Button{Text="恢复默认排版"};Put(page,reset,373,380,134,32);
        Caption(page,"选择“自定义分行”，即可移动指标，并指定从哪一项开始换行。",16,427,498);
        mode.SelectedIndexChanged+=delegate{if(updating)return;
            var next=(LayoutMode)mode.SelectedIndex;
            if(next==LayoutMode.Template&&prefs.Hud.TextStyle.Canvas==null)prefs.Hud.TextStyle.Canvas=HudTextStyle.Starter(Layout);
            Layout.SelectMode(next);Edited();};
        align.SelectedIndexChanged+=delegate{if(updating)return;Layout.Align=(HudAlign)align.SelectedIndex;Commit();};
        gap.ValueChanged+=delegate{if(updating)return;Layout.RowGap=(int)gap.Value;Commit();};
        spaces.ValueChanged+=delegate{if(updating)return;Layout.ItemSpaces=(int)spaces.Value;Commit();};
        order.SelectedIndexChanged+=delegate{if(!updating)Buttons();};
        up.Click+=delegate{Move(-1);};down.Click+=delegate{Move(1);};
        fresh.CheckedChanged+=delegate{
            int i=Selected;if(updating||i<=0||Layout.Mode!=LayoutMode.Custom)return;
            Layout.Slots[i].NewRow=fresh.Checked;Edited();
        };
        reset.Click+=delegate{prefs.Hud.Arrangement=new HudArrangement();Edited();};
        page.Enter+=delegate{Refresh();};
        Refresh();
    }
    static void Put(Control p,Control c,int x,int y,int w,int h){c.SetBounds(x,y,w,h);p.Controls.Add(c);}
    static void Caption(Control p,string text,int x,int y,int w){Put(p,new Label{Text=text,TextAlign=ContentAlignment.MiddleLeft},x,y,w,26);}
    void Commit(){if(apply!=null)apply();}
    void FitColumns(){
        int width=Math.Max(90,order.ClientSize.Width-SystemInformation.VerticalScrollBarWidth-3);
        int side=width/6;
        order.Columns[0].Width=side;order.Columns[1].Width=width-2*side;order.Columns[2].Width=side;
    }
    void Edited(){Refresh();Commit();}
    void Move(int direction){
        int from=Selected,to=from+direction;
        if(from<0||to<0||to>=Layout.Slots.Count||Layout.Mode==LayoutMode.Compact)return;
        Layout.Move(from,to);Refresh(to);Commit();
    }
    void Buttons(){
        bool was=updating;updating=true;
        int i=Selected;bool can=Layout.Mode!=LayoutMode.Compact&&Layout.Mode!=LayoutMode.Template&&i>=0;
        up.Enabled=can&&i>0;down.Enabled=can&&i+1<order.Items.Count;
        fresh.Enabled=can&&i>0&&Layout.Mode==LayoutMode.Custom;
        fresh.Checked=i>=0&&(Layout.Mode==LayoutMode.Single||(bool)order.Items[i].Tag);
        updating=was;
    }
    internal void Refresh(int target=-1){
        if(target<0)target=Math.Max(0,Selected);
        updating=true;order.BeginUpdate();
        try{
            mode.SelectedIndex=(int)Layout.Mode;align.SelectedIndex=(int)Layout.Align;
            order.Enabled=spaces.Enabled=Layout.Mode!=LayoutMode.Template;
            gap.Value=Layout.RowGap;spaces.Value=Layout.ItemSpaces;
            order.Items.Clear();
            var slots=Layout.Mode==LayoutMode.Compact?new HudArrangement().Slots:Layout.Slots;
            int group=0;
            foreach(var slot in slots){
                if(slot.NewRow||Layout.Mode==LayoutMode.Single)group++;
                var field=slot.Field;
                var item=new ListViewItem(new[]{group.ToString(),prefs.Hud.Custom(field)??HudMetric.ByField[field].Title,prefs.Hud.Has(field)?"显示":"隐藏"});
                item.Tag=slot.NewRow;item.ToolTipText=prefs.Hud.Label(field,HudMetric.ByField[field].Title);
                if(!prefs.Hud.Has(field))item.ForeColor=SystemColors.GrayText;
                order.Items.Add(item);
            }
            order.Items[target].Selected=true;order.Items[target].Focused=true;
        }finally{order.EndUpdate();updating=false;}
        FitColumns();order.EnsureVisible(target);Buttons();
    }
}
}
