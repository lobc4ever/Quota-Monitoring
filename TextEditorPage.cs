using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace DeskMeter {
internal sealed class TextEditorPage {
    readonly Preferences prefs;readonly Action apply;readonly Func<Account[]> accounts;
    readonly ComboBox section=List("编辑内容"),category=List("变量分类"),variable=List("可插入变量");
    readonly CheckBox enabled=new CheckBox{Text="启用整窗自由排版",AutoSize=true};
    readonly TextBox edit=new TextBox{Multiline=true,AcceptsReturn=true,ScrollBars=ScrollBars.Vertical,MaxLength=8192,AccessibleName="模板内容"};
    readonly TextBox preview=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,AccessibleName="模板预览"};
    readonly Button insert=new Button{Text="插入变量"},save=new Button{Text="保存并应用"};
    readonly Label help=new Label(),status=new Label();
    HudTextStyle draft;bool loading,dirty;int selected;
    static readonly string[] titles={"整窗排版","额度窗口（带倒计时）","额度窗口（关闭倒计时）","额度分组","额度窗口分隔符","文字替换"};
    static readonly string[] tips={
        "直接输入文字、空格和换行，插入变量显示实时读数。用 [[文字 {变量}]] 可让文字跟随变量一起隐藏。",
        "每个额度窗口独立套用。可移动百分比和时间，或改写括号、标签和单位。",
        "关闭额度重置倒计时后使用此格式，可仅保留百分比或数值。",
        "设置组名与窗口顺序。{窗口列表} 自动列出全部窗口，也可以分别插入 {周}、{5h} 和 {其他窗口}。",
        "同一组有多个额度窗口时，用这段文字隔开。可以使用空格、符号，也可以留空。",
        "每行一条，例如「组 1 => 主力」或「Codex CLI => 终端」。右侧留空可删去原文。"
    };
    static ComboBox List(string name){return new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName=name,DropDownWidth=310};}
    static void Put(Control parent,Control c,int x,int y,int w,int h){c.SetBounds(x,y,w,h);parent.Controls.Add(c);}
    internal TextEditorPage(TabPage page,Preferences p,Action changed,Func<Account[]> source){
        prefs=p;apply=changed;accounts=source;page.AutoScroll=true;
        Put(page,new Label{Text="编辑内容"},16,13,170,23);Put(page,section,16,36,240,28);Put(page,enabled,286,37,219,26);
        Put(page,help,16,72,490,40);Put(page,edit,16,111,491,100);
        Put(page,category,16,222,128,28);Put(page,variable,152,222,230,28);Put(page,insert,390,220,117,30);
        Put(page,new Label{Text="预览（示例读数）"},16,265,280,24);Put(page,preview,16,290,491,86);
        Put(page,status,16,383,491,35);
        var reset=new Button{Text="还原这一项"};Put(page,reset,16,424,138,33);Put(page,save,368,424,139,33);
        section.Items.AddRange(titles);section.SelectedIndexChanged+=delegate{if(!loading){selected=section.SelectedIndex;LoadSection();}};
        category.SelectedIndexChanged+=delegate{FillVariables();};
        insert.Click+=delegate{if(variable.SelectedItem!=null){edit.SelectedText="{"+variable.SelectedItem+"}";edit.Focus();}};
        edit.TextChanged+=delegate{if(loading)return;SetValue(draft,selected,edit.Text);if(selected==0)enabled.Checked=true;Changed();};
        enabled.CheckedChanged+=delegate{if(!loading)Changed();};
        reset.Click+=delegate{SetValue(draft,selected,GetValue(new HudTextStyle(),selected));dirty=true;LoadSection();};
        save.Click+=delegate{Save();};
        page.Enter+=delegate{if(!dirty)LoadSaved();};LoadSaved();
    }
    string GetValue(HudTextStyle style,int index){
        switch(index){case 0:return style.Canvas??HudTextStyle.Starter(prefs.Hud.Arrangement);case 1:return style.WithTime;
            case 2:return style.WithoutTime;case 3:return style.Group;case 4:return style.Separator;default:return style.Replacements;}
    }
    static void SetValue(HudTextStyle style,int index,string s){
        switch(index){case 0:style.Canvas=s;break;case 1:style.WithTime=s;break;case 2:style.WithoutTime=s;break;
            case 3:style.Group=s;break;case 4:style.Separator=s;break;default:style.Replacements=s;break;}
    }
    void LoadSaved(){
        loading=true;draft=prefs.Hud.TextStyle.Copy();enabled.Checked=prefs.Hud.Arrangement.Mode==LayoutMode.Template;
        section.SelectedIndex=selected;loading=false;LoadSection();
    }
    void LoadSection(){
        loading=true;help.Text=tips[selected];edit.AcceptsReturn=selected==0||selected==5;
        edit.Text=GetValue(draft,selected);category.Items.Clear();
        if(selected==0)category.Items.AddRange(HudMetric.All.Select(m=>(object)HudTextStyle.Keys[m.Field]).ToArray());
        else if(selected<4)category.Items.Add(selected==3?"组信息":"窗口信息");
        category.Enabled=selected==0;variable.Enabled=insert.Enabled=selected<4;
        if(category.Items.Count>0)category.SelectedIndex=0;else variable.Items.Clear();loading=false;UpdatePreview();
    }
    void FillVariables(){
        variable.Items.Clear();if(category.SelectedItem==null)return;
        string prefix=category.SelectedItem.ToString();
        var items=selected==0?HudTextStyle.Variables(accounts()).Where(k=>k==prefix||k.StartsWith(prefix+".",StringComparison.Ordinal)):
            selected==1?HudTextStyle.WindowKeys:selected==2?HudTextStyle.WindowKeys.Take(3):HudTextStyle.GroupKeys;
        variable.Items.AddRange(items.Cast<object>().ToArray());if(variable.Items.Count>0)variable.SelectedIndex=0;
    }
    string Problem(int i){
        string s=GetValue(draft,i);if(i>0&&i<5&&(s.Contains("\n")||s.Contains("\r")))return "这个格式只用一行；整窗的换行请在「整窗排版」中设置。";
        return HudTextStyle.Validate(s,i,accounts());
    }
    void Changed(){dirty=true;UpdatePreview();}
    void UpdatePreview(){
        string error=Problem(selected);status.ForeColor=error==null?SystemColors.ControlText:Color.Firebrick;
        status.Text=error??(dirty?"有未保存的更改":"");save.Enabled=dirty&&error==null;
        if(error!=null)return;
        var now=DateTimeOffset.UtcNow;
        var wins=new[]{new QuotaReset("周",now.AddHours(26).AddSeconds(30),"72%"),new QuotaReset("5h",now.AddMinutes(154).AddSeconds(30),"48%")};
        var chat=new Account("","",resetGroups:new[]{wins},groupNames:new[]{"Plus"});
        var google=new Account("","",resetGroups:new[]{wins,wins},groupNames:new[]{"模型 A","模型 B"});
        var options=prefs.Hud.WithText(draft);
        string result;
        if(selected==0||selected==5){
            var data=new[]{chat,google,new Account("充值 20 CNY","",paid:"20 CNY",gift:"3 CNY")};
            string[] samples={"24%","45%    14 / 32 GiB","39%","↓ 24 KiB/s    ↑ 12 KiB/s    1%","活动 3%    C: 已用 60%","48 °C","51 °C","120"};
            result=string.Join("\r\n",draft.Render(GetValue(draft,0),options,samples,data,new[]{"Codex CLI"},now).Select(draft.Replace));
        }else if(selected==1||selected==2)result=draft.Replace(draft.Window(wins[0],now,selected==1,true))+"\r\n"+draft.Replace(draft.Window(wins[1],now,selected==1,true));
        else result=string.Join("\r\n",options.AccountLines(1,google).Select(draft.Replace));
        if(preview.Text!=result)preview.Text=result;
    }
    void Save(){
        for(int i=0;i<titles.Length;i++){string problem=Problem(i);if(problem!=null){section.SelectedIndex=i;status.Text=problem;return;}}
        var layout=prefs.Hud.Arrangement;
        if(enabled.Checked){if(draft.Canvas==null)draft.Canvas=HudTextStyle.Starter(layout);layout.SelectMode(LayoutMode.Template);}
        else if(layout.Mode==LayoutMode.Template)layout.SelectMode(layout.PreviousMode);
        prefs.Hud.TextStyle=draft.Copy();dirty=false;if(apply!=null)apply();
        UpdatePreview();status.Text="已保存";
    }
}
}
