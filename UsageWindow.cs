using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace DeskMeter {
internal sealed class UsageWindow : Form {
    internal const string Url="https://platform.deepseek.com/usage";
    readonly WebView2 browser=new WebView2{Dock=DockStyle.Fill};
    readonly Label status=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
    readonly Timer scan=new Timer{Interval=800};
    readonly Action<Account> publish;
    readonly string script=WebLibraries.Script();
    Task startup;
    ulong navigation;
    int generation;
    bool loading,reading,failed;
    DateTime deadline;
    internal UsageWindow(Action<Account> report){
        publish=report;Text="DeepSeek 用量页 · 桌面脉搏";
        StartPosition=FormStartPosition.CenterScreen;Size=new Size(1040,780);MinimumSize=new Size(560,420);
        Font=new Font("Microsoft YaHei UI",9);
        var bar=new Panel{Dock=DockStyle.Top,Height=42,Padding=new Padding(8,4,8,4)};
        var home=new Button{Text="返回用量页",Dock=DockStyle.Right,Width=104};
        home.Click+=delegate{if(browser.CoreWebView2!=null)browser.CoreWebView2.Navigate(Url);else RefreshBalance();};
        bar.Controls.Add(status);bar.Controls.Add(home);Controls.Add(browser);Controls.Add(bar);
        scan.Tick+=async delegate{await Scan();};
        FormClosing+=delegate(object sender,FormClosingEventArgs args){
            if(args.CloseReason==CloseReason.UserClosing){args.Cancel=true;Hide();RefreshBalance();}
        };
    }
    internal void Open(){
        Show();if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;Activate();
        if(browser.CoreWebView2==null || failed)RefreshBalance();
    }
    CoreWebView2 Core {get{return browser.CoreWebView2;}}
    static bool IsUsage(string raw){
        Uri u;return Uri.TryCreate(raw,UriKind.Absolute,out u)&&u.Scheme=="https"&&u.IsDefaultPort&&
            u.Host=="platform.deepseek.com"&&u.AbsolutePath.TrimEnd('/')=="/usage";
    }
    internal async void RefreshBalance(){
        if(IsDisposed)return;
        try{
            if(Core==null){
                if(startup==null)startup=Initialize();
                try{await startup;}finally{startup=null;}
                return;
            }
            if(loading)return;
            if(IsUsage(Core.Source) || failed){Core.Navigate(Url);return;}
            // Keep login, verification, and account-switching flows intact.
            if(IsLogin(Core.Source)){ShowLogin();return;}
            if(!Visible)Core.Navigate(Url);
            else Report("等待返回用量页","点击网页窗口的“返回用量页”继续同步。",false);
        }catch{if(!IsDisposed)Report("网页未就绪","请确认 Microsoft Edge WebView2 Runtime 已安装，再打开用量页重试。",false);}
    }
    async Task Initialize(){
        CoreWebView2Environment.SetLoaderDllFolderPath(WebLibraries.Loader());
        var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Preferences.Dir,"DeepSeekWeb"));
        if(IsDisposed)return;
        IntPtr host=Handle;IntPtr child=browser.Handle;
        await browser.EnsureCoreWebView2Async(env);
        if(IsDisposed)return;
        Core.Settings.AreHostObjectsAllowed=false;Core.Settings.IsWebMessageEnabled=false;
        Core.NavigationStarting+=delegate(object s,CoreWebView2NavigationStartingEventArgs e){
            navigation=e.NavigationId;generation++;loading=true;failed=false;scan.Stop();
            status.Text="正在打开网页…";
        };
        Core.SourceChanged+=delegate{generation++;if(!loading)Route();};
        Core.NavigationCompleted+=delegate(object s,CoreWebView2NavigationCompletedEventArgs e){
            if(e.NavigationId!=navigation)return;
            loading=false;failed=!e.IsSuccess;
            if(failed){scan.Stop();Report("网页加载失败","请检查网络，再点“返回用量页”重试。",false);return;}
            Route();
        };
        Core.Navigate(Url);
    }
    static bool IsLogin(string raw){
        Uri u;if(!Uri.TryCreate(raw,UriKind.Absolute,out u))return false;
        if(u.Host!="platform.deepseek.com")return true;
        string path=u.AbsolutePath;
        return path.StartsWith("/sign_")||path.Contains("verification")||path.Contains("authorize")||path.Contains("password");
    }
    void Route(){
        if(IsDisposed||Core==null)return;
        scan.Stop();
        if(IsUsage(Core.Source)){
            deadline=DateTime.UtcNow.AddSeconds(22);scan.Start();
            status.Text="platform.deepseek.com/usage   ·   正在读取余额…";
        }else if(IsLogin(Core.Source))ShowLogin();
        else Report("等待返回用量页","在网页窗口点击“返回用量页”。",false);
    }
    void ShowLogin(){Report("待网页登录","请在软件的 DeepSeek 官方网页窗口完成登录，返回用量页后会自动同步。",false);}
    void Report(string summary,string detail,bool good){
        if(IsDisposed)return;
        Uri u;string origin=Core!=null && Uri.TryCreate(Core.Source,UriKind.Absolute,out u)?u.Host:"DeepSeek";
        status.Text=origin+"   ·   "+summary;publish(new Account(summary,detail,good));
    }
    async Task Scan(){
        if(reading || loading || IsDisposed || Core==null || !IsUsage(Core.Source))return;
        int version=generation;reading=true;
        try{
            string json=await Core.ExecuteScriptAsync(script);
            if(IsDisposed || version!=generation || loading || !IsUsage(Core.Source))return;
            Account balance=Decode(json);
            if(balance!=null){scan.Stop();status.Text="platform.deepseek.com/usage   ·   余额已同步 "+balance.At.ToString("HH:mm:ss");publish(balance);return;}
            if(DateTime.UtcNow>=deadline){scan.Stop();Report("未读到网页余额","用量页尚未显示可识别的充值余额。可打开网页核对，并点“返回用量页”重试。",false);}
        }catch{if(!IsDisposed && version==generation && DateTime.UtcNow>=deadline){scan.Stop();Report("网页读取失败","请重新打开 DeepSeek 用量页后刷新。",false);}}
        finally{reading=false;}
    }
    internal static Account Decode(string json){
        var data=Json.Parse(json);if(data==null)return null;
        Func<string,string> amounts=key=>string.Join(" / ",data.List(key).Select(row=>row.Str("amount")+" "+row.Str("unit")));
        string paid=amounts("paid"),gift=amounts("gift");
        if(paid.Length==0)return null;
        return new Account("充值 "+paid+(gift.Length>0?" · 赠送 "+gift:""),
            "充值余额  "+paid+(gift.Length>0?"\r\n赠送余额  "+gift:"")+"\r\n来源  "+Url,paid:paid,gift:gift);
    }
    protected override void Dispose(bool disposing){if(disposing)scan.Dispose();base.Dispose(disposing);}
}
}
