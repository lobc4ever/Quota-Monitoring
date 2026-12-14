using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly:AssemblyTitle("桌面脉搏")]
[assembly:AssemblyProduct("桌面脉搏")]
[assembly:AssemblyVersion("1.11.1.0")]
namespace DeskMeter {
internal sealed class MonitorApp : ApplicationContext {
    readonly Preferences prefs=Preferences.Load();
    readonly Hardware hardware=new Hardware();
    readonly MeterPanel panel=new MeterPanel();
    readonly HudForeground foreground;
    readonly ContextMenuStrip menu=new ContextMenuStrip();
    readonly ToolStripMenuItem[] hardwareItems=new ToolStripMenuItem[HudMetric.Devices.Sum(group=>group.Length)], accountItems=new ToolStripMenuItem[3];
    readonly ToolStripMenuItem workingItem=new ToolStripMenuItem();
    readonly ToolStripMenuItem show=new ToolStripMenuItem(),locked=new ToolStripMenuItem(),refresh=new ToolStripMenuItem();
    readonly NotifyIcon icon=new NotifyIcon();
    readonly System.Windows.Forms.Timer ticks=new System.Windows.Forms.Timer();
    readonly Stopwatch clock=Stopwatch.StartNew();
    AccountWindow settings;
    UsageWindow usage;
    bool sampling,quitting,refreshAgain,checkingHarness;
    bool connectingSensors;
    long nextSensorCheck;
    string sensorNote="";
    long nextHarness;
    readonly HarnessActivity harness=new HarnessActivity(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    int pending;
    long nextPoll;
    internal MonitorApp(bool showHud=false,bool openSettings=false,bool connectDeep=false) {
        if(showHud){prefs.FullPanel=false;prefs.Hidden=false;prefs.Positioned=false;}
        panel.SetAppearance(prefs.Hud);panel.SetMode(prefs.FullPanel);
        panel.Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);icon.Icon=panel.Icon;
        // Ensure continuations are marshalled to the UI even when starting tray-only.
        IntPtr window=panel.Handle;
        if(SynchronizationContext.Current==null) SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        menu.ShowImageMargin=false;menu.Font=new Font("Microsoft YaHei UI",9);
        for(int i=0;i<hardwareItems.Length;i++) {hardwareItems[i]=new ToolStripMenuItem();menu.Items.Add(hardwareItems[i]);}
        menu.Items.Add(new ToolStripSeparator());
        for(int i=0;i<3;i++) {accountItems[i]=new ToolStripMenuItem();accountItems[i].Click+=delegate{OpenSettings(true);};menu.Items.Add(accountItems[i]);}
        menu.Items.Add(workingItem);
        menu.Items.Add(new ToolStripSeparator());
        show.Click+=delegate{Toggle();};menu.Items.Add(show);
        locked.Click+=delegate {prefs.Locked=!prefs.Locked;panel.Locked=prefs.Locked;Save();UpdateMenu();};menu.Items.Add(locked);
        menu.Items.Add("移回主屏右上角",null,delegate{prefs.Positioned=false;prefs.Hidden=false;panel.Restore(prefs);panel.Show();RememberPosition();UpdateMenu();});
        menu.Items.Add(new ToolStripSeparator());
        refresh.Click+=delegate{RequestAccounts();};menu.Items.Add(refresh);
        menu.Items.Add("账户详情与设置…",null,delegate{OpenSettings();});
        menu.Items.Add("退出",null,delegate{ExitThread();});
        menu.Opening+=delegate{UpdateMenu();};
        icon.ContextMenuStrip=menu;panel.ContextMenuStrip=menu;panel.More+=delegate {menu.Show(Cursor.Position);};
        panel.PositionSaved+=RememberPosition;icon.DoubleClick+=delegate{Toggle();};
        icon.Text="桌面脉搏";icon.Visible=true;panel.Locked=prefs.Locked;panel.Restore(prefs);
        panel.TopMost=prefs.AlwaysOnTop;
        foreground=new HudForeground(panel,prefs,menu);
        if(!prefs.Hidden)panel.Show();
        if(showHud)Save();
        ticks.Interval=1000;ticks.Tick+=delegate{Sample();CheckHarness();if(clock.ElapsedMilliseconds>=nextPoll && pending==0)RequestAccounts();};
        ticks.Start();Sample();CheckHarness();RequestAccounts();UpdateMenu();
        if(openSettings)OpenSettings();
        if(connectDeep)OpenUsage();
    }
    void Toggle() {prefs.Hidden=panel.Visible;if(panel.Visible)panel.Hide();else{panel.KeepOnScreen();panel.Show();}Save();UpdateMenu();}
    void RememberPosition(){prefs.Positioned=true;prefs.X=panel.Left;prefs.RightEdge=panel.Right;prefs.Y=panel.Top;Save();}
    void Save(){try{prefs.Save();}catch{icon.ShowBalloonTip(3000,"桌面脉搏","设置写入失败，本次更改仅在运行期间有效。",ToolTipIcon.Warning);}}
    void OpenSettings(bool showAccounts=false) {
        if(settings==null||settings.IsDisposed){settings=new AccountWindow(prefs,()=>panel.Info,RequestAccounts,SetDisplay,delegate{panel.SetAppearance(prefs.Hud);foreground.Refresh();RememberPosition();CheckHarness();UpdateMenu();},OpenUsage,delegate{ConnectSensors(true);});settings.Icon=panel.Icon;settings.Show();}
        if(settings.WindowState==FormWindowState.Minimized)settings.WindowState=FormWindowState.Normal;
        settings.OpenPage(showAccounts);
        settings.Activate();settings.UpdateStatus(pending>0);RefreshSensorStatus();
    }
    void OpenUsage(){
        prefs.DeepWebEnabled=true;Save();
        EnsureUsage();usage.Open();
    }
    void EnsureUsage(){
        if(usage==null || usage.IsDisposed)usage=new UsageWindow(a=>UpdateAccount(2,a));
    }
    void SetDisplay(bool full) {
        prefs.FullPanel=full;
        panel.SetMode(full);
        prefs.Hidden=false;
        if(!panel.Visible)panel.Show();
        RememberPosition();UpdateMenu();
    }
    void UpdateMenu() {
        var rows=panel.DeviceRows();
        for(int i=0;i<hardwareItems.Length;i++){
            hardwareItems[i].Available=i<rows.Length;
            if(i<rows.Length)hardwareItems[i].Text=prefs.Hud.TextStyle.Replace(rows[i].Key+"     "+rows[i].Value).Replace("&","&&");
        }
        for(int i=0;i<3;i++) accountItems[i].Text=prefs.Hud.TextStyle.Replace(panel.AccountLabel(i)+"     "+panel.AccountSummary(i)).Replace("&","&&");
        workingItem.Available=prefs.Hud.Has(HudField.Working);
        if(workingItem.Available)workingItem.Text=prefs.Hud.TextStyle.Replace(prefs.Hud.Label(HudField.Working)+"     "+string.Join("、",HudOptions.WorkingItems(panel.Harnesses))).Replace("&","&&");
        show.Text=panel.Visible?"隐藏桌面面板":"显示桌面面板";
        locked.Text=prefs.Locked?"解锁面板位置":"锁定面板位置";
        locked.ToolTipText=prefs.Locked?"解锁后可以拖动面板并右键打开菜单。":"锁定后鼠标可穿透面板。右键托盘图标即可解锁。";
        refresh.Text=pending>0?"账户更新中…":"立即刷新账户";refresh.Enabled=pending==0;
    }
    async void Sample() {
        if(sampling||quitting)return;sampling=true;
        try {
            var result=await Task.Run(()=>hardware.Read());
            if(quitting)return;
            panel.SetMetrics(result);
            var sensor=hardware.LastSensors;
            if(sensor!=null && sensor.CpuSource!=null && sensor.GpuSource!=null)sensorNote="";
            else if(prefs.AutoConnectSensors && clock.ElapsedMilliseconds>=nextSensorCheck)ConnectSensors(false);
            RefreshSensorStatus();
            string tip="桌面脉搏 · "+prefs.Hud.Label(HudField.Cpu)+" "+result[0]+" · "+prefs.Hud.Label(HudField.Memory)+" "+result[1].Split(' ')[0];
            if(tip.Length>63){int end=char.IsHighSurrogate(tip[61])?61:62;tip=tip.Substring(0,end)+"…";}
            icon.Text=tip;
            if(menu.Visible)UpdateMenu();
        } catch {} finally {sampling=false;}
    }
    void RefreshSensorStatus(){
        if(settings!=null&&!settings.IsDisposed)settings.ShowSensors(hardware.LastSensors,sensorNote,connectingSensors);
    }
    async void ConnectSensors(bool manual){
        if(connectingSensors||quitting)return;
        connectingSensors=true;nextSensorCheck=clock.ElapsedMilliseconds+60000;sensorNote="正在连接…";RefreshSensorStatus();
        try{sensorNote=await Task.Run(()=>SensorConnection.Connect(manual));}
        finally{connectingSensors=false;if(!quitting)RefreshSensorStatus();}
    }
    async void CheckHarness(){
        if(!prefs.Hud.Has(HudField.Working)){panel.Harnesses=null;nextHarness=0;return;}
        if(checkingHarness||quitting||clock.ElapsedMilliseconds<nextHarness)return;
        checkingHarness=true;nextHarness=clock.ElapsedMilliseconds+5000;
        string[] names;
        try{names=await Task.Run(()=>harness.Read());}
        catch{names=new[]{"状态未取得"};}
        finally{checkingHarness=false;}
        if(quitting||!prefs.Hud.Has(HudField.Working))return;
        panel.Harnesses=names;panel.RedrawContent();if(menu.Visible)UpdateMenu();
    }
    void RequestAccounts() {
        if(quitting)return;
        if(pending>0){refreshAgain=true;return;}
        nextPoll=clock.ElapsedMilliseconds+prefs.Interval*1000L;pending=2;
        Poll(0,Accounts.Chat);Poll(1,Accounts.Google);if(prefs.DeepWebEnabled){EnsureUsage();usage.RefreshBalance();}
        else UpdateAccount(2,new Account("待连接用量页","在账户设置中点击“打开 DeepSeek 用量页”，登录后会自动同步。",false));
        UpdateMenu();if(settings!=null&&!settings.IsDisposed)settings.UpdateStatus(true);
    }
    async void Poll(int slot,Func<Account> source) {
        var result=await Task.Run(()=>Accounts.Checked(source));
        if(quitting)return;
        pending--;UpdateAccount(slot,result);
        if(pending==0&&refreshAgain){refreshAgain=false;RequestAccounts();}
    }
    void UpdateAccount(int slot,Account result){
        if(quitting)return;panel.Info[slot]=result;panel.RedrawContent();UpdateMenu();
        if(settings!=null&&!settings.IsDisposed)settings.UpdateStatus(pending>0);
    }
    protected override void ExitThreadCore() {
        quitting=true;ticks.Stop();ticks.Dispose();foreground.Dispose();icon.Visible=false;icon.Dispose();
        if(usage!=null)usage.Dispose();if(settings!=null)settings.Dispose();panel.Dispose();menu.Dispose();if(!sampling)hardware.Dispose();
        base.ExitThreadCore();
    }
}
internal static class Program {
    [STAThread] static void Main(string[] args) {
        if(args.Length==1 && args[0]=="--agy-plan"){using(var input=new System.IO.StreamReader(Console.OpenStandardInput(),System.Text.Encoding.UTF8))PlanLink.Receive(input);return;}
        WebLibraries.Register();
        bool first;
        using(var mutex=new Mutex(true,@"Local\DeskPulseMonitor_8B302B_v1",out first)) {
            if(!first){
                if(!args.Contains(LoginStart.Argument))MessageBox.Show("桌面脉搏已在运行。右键点击时钟旁的脉搏图标即可查看。","桌面脉搏");
                return;
            }
            ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MonitorApp(args.Contains("--show-hud"),args.Contains("--settings"),args.Contains("--deepseek")));
        }
    }
}
}
