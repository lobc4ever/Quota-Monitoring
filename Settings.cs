using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace DeskMeter {
internal sealed class AccountWindow : Form {
    readonly TextBox details=new TextBox(), plan=new TextBox();
    readonly DateTimePicker chatDate=new DateTimePicker(),googleDate=new DateTimePicker();
    readonly TabControl tabs=new TabControl{Dock=DockStyle.Fill};
    internal void OpenPage(bool accounts){tabs.SelectedIndex=accounts?1:0;}
    readonly Preferences prefs;
    readonly Action refresh;
    readonly Func<Account[]> current;
    readonly Button refreshButton=new Button();
    readonly Label cpuSensor=new Label(),gpuSensor=new Label(),sensorHint=new Label();
    readonly Button reconnect=new Button{Text="连接温度源"};

    internal AccountWindow(Preferences p,Func<Account[]> source,Action refreshAccounts,Action<bool> changeDisplay=null,Action appearanceChanged=null,Action openUsage=null,Action connectSensors=null) {
        prefs=p;current=source;refresh=refreshAccounts;
        Text="桌面脉搏 · 账户与设置";Font=new Font("Microsoft YaHei UI",9);StartPosition=FormStartPosition.CenterScreen;
        AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;ClientSize=new Size(540,500);
        Controls.Add(tabs);
        var summary=new TabPage("账户详情"){Padding=new Padding(14)};var config=new TabPage("连接与订阅"){Padding=new Padding(14)};var display=new TabPage("桌面显示"){Padding=new Padding(14)};
        tabs.TabPages.Add(display);tabs.TabPages.Add(summary);tabs.TabPages.Add(config);
        var namesPage=new TabPage("指标名称"){Padding=new Padding(14)};
        tabs.TabPages.Add(namesPage);BuildNames(namesPage,appearanceChanged);
        var layoutPage=new TabPage("排版");
        var sensorPage=new TabPage("温度");
        tabs.TabPages.Add(layoutPage);tabs.TabPages.Add(sensorPage);
        var textPage=new TabPage("文字模板");tabs.TabPages.Add(textPage);
        new TextEditorPage(textPage,p,appearanceChanged,source);
        new LayoutEditor(layoutPage,p,appearanceChanged,delegate{tabs.SelectedTab=textPage;});BuildSensors(sensorPage,appearanceChanged,connectSensors);
        BuildDisplay(display,changeDisplay,appearanceChanged);
        details.Dock=DockStyle.Fill;details.Multiline=true;details.ReadOnly=true;details.ScrollBars=ScrollBars.Vertical;details.BackColor=Color.White;details.BorderStyle=BorderStyle.None;details.TabStop=false;
        var bottom=new Panel{Dock=DockStyle.Bottom,Height=44};
        refreshButton.Text="立即刷新";refreshButton.SetBounds(0,10,90,30);refreshButton.Click+=delegate{refresh();};bottom.Controls.Add(refreshButton);
        summary.Controls.Add(details);summary.Controls.Add(bottom);
        summary.Enter+=delegate{UpdateStatus(!refreshButton.Enabled);};
        LabelAt(config,"DeepSeek 网页余额",14,13,490,24,true);
        LabelAt(config,"在官方用量页登录一次，即可按账户刷新间隔同步充值及赠送余额。",14,41,506,28,false);
        var open=new Button{Text="打开 DeepSeek 用量页"};open.SetBounds(16,81,192,32);config.Controls.Add(open);
        var view=new Button{Text="打开 DeepSeek 用量页"};view.SetBounds(108,10,176,30);bottom.Controls.Add(view);
        open.Click+=delegate{if(openUsage!=null)openUsage();};view.Click+=delegate{if(openUsage!=null)openUsage();};
        LabelAt(config,"订阅备注",14,145,480,25,true);
        LabelAt(config,"可按账单填写套餐和续费日期，备注会显示在账户详情中。",14,174,502,24,false);
        LabelAt(config,"Antigravity 套餐",14,213,170,26,false);plan.SetBounds(186,212,324,29);plan.Text=p.GooglePlan;plan.MaxLength=60;config.Controls.Add(plan);
        AddDate(config,"ChatGPT 续费日期",chatDate,p.ChatDate,253);
        AddDate(config,"Antigravity 续费日期",googleDate,p.GoogleDate,293);
        LabelAt(config,"账户刷新间隔",14,328,170,26,false);
        var interval=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};var seconds=new[]{30,60,180,300};
        interval.Items.AddRange(new object[]{"30 秒","1 分钟","3 分钟","5 分钟"});interval.SelectedIndex=Array.IndexOf(seconds,p.Interval);interval.SetBounds(186,328,170,28);config.Controls.Add(interval);
        Button save=new Button{Text="保存并刷新"};save.SetBounds(396,375,114,34);config.Controls.Add(save);
        var connect=new Button{Text="从 Antigravity CLI 同步套餐…"};connect.SetBounds(16,375,240,34);config.Controls.Add(connect);
        connect.Click+=delegate {try{PlanLink.Launch();tabs.SelectedTab=summary;}catch{MessageBox.Show(this,"请先安装 Antigravity CLI 并登录。","桌面脉搏");}};
        save.Click+=delegate {
            int oldInterval=p.AccountSeconds;
            var old=new[]{p.Secret,p.GooglePlan,p.ChatDate,p.GoogleDate};
            try {

                p.AccountSeconds=seconds[interval.SelectedIndex];p.GooglePlan=plan.Text.Trim();p.ChatDate=DateValue(chatDate);p.GoogleDate=DateValue(googleDate);p.Save();
            } catch {
                p.AccountSeconds=oldInterval;p.Secret=old[0];p.GooglePlan=old[1];p.ChatDate=old[2];p.GoogleDate=old[3];
                MessageBox.Show(this,"无法保存，请检查本机设置目录的写入权限。","桌面脉搏");return;
            }
            tabs.SelectedTab=summary;refresh();
        };
        using(var graphics=CreateGraphics()) {float dpi=graphics.DpiX/96f;Scale(new SizeF(dpi,dpi));}
        var poll=new System.Windows.Forms.Timer{Interval=5000};string previous=PlanLink.Recent();
        poll.Tick+=delegate{string next=PlanLink.Recent();if(next!=previous||tabs.SelectedTab==summary){previous=next;UpdateStatus(!refreshButton.Enabled);}};poll.Start();FormClosed+=delegate{poll.Dispose();};
        UpdateStatus(false);
    }
    void BuildDisplay(TabPage page,Action<bool> changeDisplay,Action apply){
        var full=new CheckBox{Text="开启完整面板",Checked=prefs.FullPanel,AutoSize=true,Location=new Point(18,14)};
        page.Controls.Add(full);
        full.CheckedChanged+=delegate{if(changeDisplay!=null)changeDisplay(full.Checked);};
        var front=new CheckBox{Text="悬浮窗始终置顶",Checked=prefs.AlwaysOnTop,AutoSize=true,Location=new Point(186,14)};
        page.Controls.Add(front);front.CheckedChanged+=delegate{prefs.AlwaysOnTop=front.Checked;if(apply!=null)apply();};
        var login=new CheckBox{Text="开机自启",AccessibleDescription="登录 Windows 后自动运行桌面脉搏",AutoSize=true,AutoCheck=false,Location=new Point(354,14)};
        page.Controls.Add(login);
        Action readLogin=delegate{
            try{login.Checked=LoginStart.IsRegistered();login.Enabled=true;login.Text="开机自启";}
            catch(System.Security.SecurityException){login.Enabled=false;login.Text="开机自启（无权限）";}
            catch(UnauthorizedAccessException){login.Enabled=false;login.Text="开机自启（无权限）";}
            catch(System.IO.IOException){login.Enabled=false;login.Text="开机自启（读取失败）";}
        };
        login.Click+=delegate{
            try{LoginStart.SetRegistered(!login.Checked);}
            catch(Exception err){MessageBox.Show(this,"无法更改当前用户的开机自启设置。\r\n"+err.Message,"桌面脉搏",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
            readLogin();
        };
        Activated+=delegate{readLogin();};readLogin();

        LabelAt(page,"悬浮文字",16,56,280,24,true);
        LabelAt(page,"字体",16,85,216,23,false);
        LabelAt(page,"字号（磅）",251,85,106,23,false);
        LabelAt(page,"文字颜色",376,85,130,23,false);
        var fontButton=new Button{AccessibleName="选择悬浮字体"};fontButton.SetBounds(16,113,222,30);page.Controls.Add(fontButton);
        var size=new NumericUpDown{Minimum=6,Maximum=48,DecimalPlaces=1,Increment=0.5m,AccessibleName="悬浮字号"};
        size.SetBounds(251,114,110,30);page.Controls.Add(size);
        var colorButton=new Button{UseVisualStyleBackColor=false,AccessibleName="选择悬浮文字颜色"};
        colorButton.SetBounds(376,113,131,30);page.Controls.Add(colorButton);
        var outline=new CheckBox{Text="文字描边",AutoSize=true,Location=new Point(18,156),AccessibleName="文字描边"};page.Controls.Add(outline);
        LabelAt(page,"粗细",171,152,44,28,false);
        var thickness=new NumericUpDown{Minimum=1,Maximum=4,AccessibleName="描边粗细"};thickness.SetBounds(216,153,68,28);page.Controls.Add(thickness);
        LabelAt(page,"像素",292,152,67,28,false);
        var edgeColor=new Button{UseVisualStyleBackColor=false,AccessibleName="选择描边颜色"};edgeColor.SetBounds(376,152,131,30);page.Controls.Add(edgeColor);

        page.AutoScroll=true;
        var header=new TableLayoutPanel{RowCount=1,ColumnCount=3,GrowStyle=TableLayoutPanelGrowStyle.FixedSize,Margin=Padding.Empty,Padding=Padding.Empty};
        header.SetBounds(16,194,491,30);
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,41));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,30));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,29));
        header.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var title=new Label{Text="右上角显示项目",TextAlign=ContentAlignment.MiddleLeft,Font=new Font(page.Font,FontStyle.Bold),Dock=DockStyle.Fill,Margin=Padding.Empty};
        var editNames=new Button{Text="编辑指标名称…",Dock=DockStyle.Fill,Margin=new Padding(6,0,0,0)};
        var editLayout=new Button{Text="行距与排版…",Dock=DockStyle.Fill,Margin=new Padding(8,0,0,0)};
        header.Controls.Add(title,0,0);header.Controls.Add(editNames,1,0);header.Controls.Add(editLayout,2,0);page.Controls.Add(header);
        editNames.Click+=delegate{tabs.SelectedIndex=3;};
        editLayout.Click+=delegate{tabs.SelectedIndex=4;};
        LabelAt(page,"用量与任务",16,350,220,24,true);
        var countdown=new CheckBox{Text="额度重置倒计时",AutoSize=true,Location=new Point(330,351)};page.Controls.Add(countdown);
        var boxes=new CheckBox[HudMetric.All.Length];
        bool syncing=false;
        countdown.CheckedChanged+=delegate{if(!syncing){prefs.Hud.ShowResetCountdown=countdown.Checked;if(apply!=null)apply();}};
        for(int i=0;i<boxes.Length;i++){
            var metric=HudMetric.All[i];var field=metric.Field;
            var box=new CheckBox{Text=metric.Title,Tag=field};
            box.SetBounds(18+(i%3)*168,(i<12?227+(i/3)*30:380+((i-12)/3)*30),163,27);page.Controls.Add(box);boxes[i]=box;
            box.CheckedChanged+=delegate{
                if(syncing)return;
                prefs.Hud.Set(field,box.Checked);if(apply!=null)apply();
            };
        }
        LabelAt(page,"任务状态约每 5 秒更新。账户信息沿用账户刷新间隔。",16,445,500,24,false);
        var reset=new Button{Text="恢复悬浮文字默认值"};reset.SetBounds(330,410,177,30);page.Controls.Add(reset);

        Action sync=delegate{
            syncing=true;
            try{
                var opt=prefs.Hud;
                countdown.Checked=opt.ShowResetCountdown;
                fontButton.Text=opt.Family+"…";size.Value=opt.Points;
                ColorSwatch(colorButton,opt.TextColor,"#"+opt.Rgb.ToString("X6")+"…");
                outline.Checked=opt.Outline;thickness.Value=opt.OutlineWidth;
                ColorSwatch(edgeColor,opt.OutlineColor,"描边颜色…");
                thickness.Enabled=edgeColor.Enabled=opt.Outline;
                foreach(var box in boxes)box.Checked=opt.Has((HudField)box.Tag);
            }finally{syncing=false;}
        };
        size.ValueChanged+=delegate{if(syncing)return;prefs.Hud.Points=size.Value;if(apply!=null)apply();};
        fontButton.Click+=delegate{
            using(var currentFont=prefs.Hud.CreateFont(false))
            using(var picker=new FontDialog{Font=currentFont,MinSize=6,MaxSize=48,FontMustExist=true,ShowEffects=false}){
                if(picker.ShowDialog(this)!=DialogResult.OK)return;
                prefs.Hud.Family=picker.Font.FontFamily.Name;
                prefs.Hud.Style=(int)picker.Font.Style&3;
                prefs.Hud.Points=Math.Round((decimal)picker.Font.SizeInPoints,1);
                prefs.Hud.Normalize();sync();if(apply!=null)apply();
            }
        };
        colorButton.Click+=delegate{
            using(var picker=new ColorDialog{Color=prefs.Hud.TextColor,FullOpen=true,AnyColor=true}){
                if(picker.ShowDialog(this)!=DialogResult.OK)return;
                prefs.Hud.Rgb=picker.Color.ToArgb()&0xffffff;sync();if(apply!=null)apply();
            }
        };
        outline.CheckedChanged+=delegate{if(syncing)return;prefs.Hud.Outline=outline.Checked;sync();if(apply!=null)apply();};
        thickness.ValueChanged+=delegate{if(syncing)return;prefs.Hud.OutlineWidth=(int)thickness.Value;if(apply!=null)apply();};
        edgeColor.Click+=delegate{
            using(var picker=new ColorDialog{Color=prefs.Hud.OutlineColor,FullOpen=true,AnyColor=true}){
                if(picker.ShowDialog(this)!=DialogResult.OK)return;
                prefs.Hud.OutlineRgb=picker.Color.ToArgb()&0xffffff;sync();if(apply!=null)apply();
            }
        };
        reset.Click+=delegate{prefs.Hud=new HudOptions{Names=prefs.Hud.Names,Arrangement=prefs.Hud.Arrangement,TextStyle=prefs.Hud.TextStyle};sync();if(apply!=null)apply();};
        sync();
    }
    static void ColorSwatch(Button b,Color color,string caption){
        b.Text=caption;b.BackColor=color;b.ForeColor=(color.R*299+color.G*587+color.B*114)>140000?Color.Black:Color.White;
    }
    void BuildSensors(TabPage page,Action save,Action connect){
        LabelAt(page,"温度读数",16,16,475,28,true);
        LabelAt(page,"CPU",16,60,70,29,false);LabelAt(page,"GPU",16,98,70,29,false);
        cpuSensor.SetBounds(95,60,415,29);gpuSensor.SetBounds(95,98,415,29);
        cpuSensor.TextAlign=gpuSensor.TextAlign=ContentAlignment.MiddleLeft;page.Controls.Add(cpuSensor);page.Controls.Add(gpuSensor);
        var auto=new CheckBox{Text="缺少温度时自动连接已安装的 MSI Afterburner",AutoSize=true,Checked=prefs.AutoConnectSensors,Location=new Point(18,159)};
        auto.CheckedChanged+=delegate{prefs.AutoConnectSensors=auto.Checked;if(save!=null)save();};page.Controls.Add(auto);
        reconnect.SetBounds(16,206,152,34);page.Controls.Add(reconnect);reconnect.Click+=delegate{if(connect!=null)connect();};
        sensorHint.SetBounds(16,255,490,68);page.Controls.Add(sensorHint);
        ShowSensors(null,"",false);
    }
    internal void ShowSensors(Telemetry data,string note,bool busy){
        cpuSensor.Text=data==null?"等待读数…":data.CpuSource==null?"未连接":data.CpuTemp+"    "+data.CpuSource;
        gpuSensor.Text=data==null?"等待读数…":data.GpuSource==null?"未连接":data.GpuTemp+"    "+data.GpuSource;
        reconnect.Enabled=!busy;sensorHint.Text=note;
    }
    void BuildNames(TabPage page,Action apply){
        var header=new Panel{Dock=DockStyle.Top,Height=74};
        LabelAt(header,"名称会自动保存。留空即可恢复该项的默认显示。",2,0,490,29,false);
        LabelAt(header,"监控指标",2,41,174,28,true);LabelAt(header,"自定义名称",183,41,260,28,true);
        var footer=new Panel{Dock=DockStyle.Bottom,Height=48};
        var reset=new Button{Text="恢复全部默认名称"};reset.SetBounds(2,12,157,30);footer.Controls.Add(reset);
        var list=new Panel{Dock=DockStyle.Fill,AutoScroll=true,TabStop=false};
        var editors=new System.Collections.Generic.List<TextBox>();bool resetting=false;
        Action<string,object> addEditor=delegate(string title,object tag){
            string key=tag.ToString();
            int y=editors.Count*36;
            LabelAt(list,title,2,y,176,30,false);
            var editor=new TextBox{Text=prefs.Hud.Custom(key)??"",AccessibleName=title+"的自定义名称",Tag=tag,MaxLength=64,TabIndex=editors.Count};
            editor.SetBounds(183,y+2,278,27);list.Controls.Add(editor);editors.Add(editor);
            editor.TextChanged+=delegate{
                if(resetting)return;
                string name=HudOptions.CleanName(editor.Text);
                if(name==(prefs.Hud.Custom(key)??""))return;
                prefs.Hud.Rename(key,name);if(apply!=null)apply();
            };
            editor.Leave+=delegate{editor.Text=prefs.Hud.Custom(key)??"";};
        };
        var groups=new Button{Text="定位到 Antigravity 组名"};
        groups.SetBounds(295,12,185,30);footer.Controls.Add(groups);
        foreach(var metric in HudMetric.All){
            addEditor(metric.Title,metric.Field);
            if(metric.Field!=HudField.GoogleUsage)continue;
            int start=editors.Count;
            for(int i=0;i<HudOptions.GoogleGroupKeys.Length;i++)
                addEditor("Antigravity 组 "+(i+1),HudOptions.GoogleGroupKeys[i]);
            var first=editors[start];
            var last=editors.Last();
            groups.Click+=delegate{
                list.ScrollControlIntoView(last);
                first.Focus();first.SelectAll();
            };
        }
        reset.Click+=delegate{
            if(prefs.Hud.Names.Count==0)return;
            resetting=true;try{foreach(var editor in editors)editor.Clear();prefs.Hud.Names.Clear();}finally{resetting=false;}
            if(apply!=null)apply();
        };
        page.Controls.Add(list);page.Controls.Add(footer);page.Controls.Add(header);
    }
    static void LabelAt(Control parent,string text,int x,int y,int width,int height,bool bold) {
        var l=new Label{Text=text,TextAlign=ContentAlignment.MiddleLeft};
        if(bold)l.Font=new Font(parent.Font,FontStyle.Bold);
        l.SetBounds(x,y,width,height);parent.Controls.Add(l);
    }
    static void AddDate(Control parent,string label,DateTimePicker picker,string value,int y) {
        LabelAt(parent,label,14,y,170,26,false);
        picker.SetBounds(186,y,170,28);picker.ShowCheckBox=true;picker.Format=DateTimePickerFormat.Custom;picker.CustomFormat="yyyy-MM-dd";
        DateTime date;bool valid=DateTime.TryParse(value,out date)&&date>=picker.MinDate&&date<=picker.MaxDate;if(valid)picker.Value=date;picker.Checked=valid;
        parent.Controls.Add(picker);
    }
    static string DateValue(DateTimePicker picker){return picker.Checked?picker.Value.ToString("yyyy-MM-dd"):null;}
    internal void UpdateStatus(bool busy) {
        refreshButton.Enabled=!busy;refreshButton.Text=busy?"刷新中…":"立即刷新";
        var data=current();
        string[] sources={"Codex 账户接口","Antigravity CLI · /usage","DeepSeek 开放平台 · 用量网页"};
        var sections=new string[3];
        for(int i=0;i<3;i++) {
            var a=data[i];
            string memo=i==1?PlanLink.Recent():"";
            if(i==1&&!string.IsNullOrEmpty(prefs.GooglePlan)) memo+="\r\n套餐备注（手填） "+prefs.GooglePlan;
            string date=i==0?prefs.ChatDate:i==1?prefs.GoogleDate:null;
            if(!string.IsNullOrEmpty(date)) memo+="\r\n续费日期（手填） "+date;
            sections[i]=prefs.Hud.Label(HudMetric.Accounts[i])+"   /   "+sources[i]+"\r\n"+(a==null?"等待查询":a.DetailsAt(prefs.Hud,DateTimeOffset.UtcNow,i==1))+memo+
                (a==null?"":"\r\n"+(a.Good?"更新于 ":"最近查询 ")+a.At.ToString("yyyy-MM-dd HH:mm:ss"));
        }
        string text=string.Join("\r\n\r\n",sections);if(text!=details.Text)details.Text=text;
    }
}
}
