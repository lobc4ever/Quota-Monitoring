using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace DeskMeter {
internal static class Json {
    internal static object Get(this object node,string key) {
        var map=node as IDictionary<string,object>;
        object value; return map!=null && map.TryGetValue(key,out value)?value:null;
    }
    internal static string Str(this object node,string key) {return Convert.ToString(Get(node,key),CultureInfo.InvariantCulture);}
    internal static IEnumerable<object> List(this object node,string key) {return Get(node,key) as object[] ?? new object[0];}
    internal static object Parse(string s) {return new JavaScriptSerializer().DeserializeObject(s);}
    internal static string Dump(object o) {return new JavaScriptSerializer().Serialize(o);}
    internal static bool Number(object value,out double result) {
        return double.TryParse(Convert.ToString(value,CultureInfo.InvariantCulture),NumberStyles.Float,CultureInfo.InvariantCulture,out result) && !double.IsNaN(result) && !double.IsInfinity(result);
    }
}
internal class Preferences {
    public Preferences(){Hud=new HudOptions();AutoConnectSensors=true;AlwaysOnTop=true;}
    public bool AutoConnectSensors {get;set;}
    public bool AlwaysOnTop {get;set;}
    public HudOptions Hud {get;set;}
    public int? RightEdge {get;set;}
    public bool DeepWebEnabled {get;set;}
    public bool FullPanel {get;set;}
    public int AccountSeconds {get;set;}
    internal int Interval {get {return new[]{30,60,180,300}.Contains(AccountSeconds)?AccountSeconds:60;}}
    public int X {get;set;} public int Y {get;set;}
    public bool Positioned {get;set;} public bool Hidden {get;set;} public bool Locked {get;set;}
    public string Secret {get;set;} public string GooglePlan {get;set;}
    public string ChatDate {get;set;} public string GoogleDate {get;set;}
    internal static readonly string Dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DeskPulseMonitor");
    static string FilePath {get {return Path.Combine(Dir,"settings.json");}}
    internal static Preferences Load() {
        try {
            var p=new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(FilePath)) ?? new Preferences();
            if(p.Hud==null)p.Hud=new HudOptions();
            p.Hud.Normalize();return p;
        }
        catch { return new Preferences(); }
    }
    internal void Save() {
        Directory.CreateDirectory(Dir); string temp=FilePath+".tmp";
        File.WriteAllText(temp,Json.Dump(this),new UTF8Encoding(false));
        if(File.Exists(FilePath)) File.Replace(temp,FilePath,null); else File.Move(temp,FilePath);
    }

}
internal sealed class QuotaReset {
    internal readonly string Window,Percent,SourceWindow;
    internal readonly DateTimeOffset? At;
    internal QuotaReset(string window,DateTimeOffset? at,string percent=null,string sourceWindow=null){Window=window;At=at;Percent=percent;SourceWindow=sourceWindow??window;}
    internal static DateTimeOffset? Parse(string raw){
        long stamp;DateTimeOffset date;
        if(long.TryParse(raw,NumberStyles.Integer,CultureInfo.InvariantCulture,out stamp)){
            if(stamp>=1000000000000L)stamp/=1000;
            return stamp>31536000 && stamp<32503680000L?(DateTimeOffset?)DateTimeOffset.FromUnixTimeSeconds(stamp):null;
        }
        return DateTimeOffset.TryParse(raw,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out date)&&date.Year>1971?(DateTimeOffset?)date:null;
    }
    internal string Duration(DateTimeOffset now){
        string value;
        if(!At.HasValue)value="—";
        else{
            var left=At.Value-now;
            if(left<=TimeSpan.Zero)value="待刷新";
            else if(left.TotalDays>=1)value=left.Days+"d"+left.Hours+"h";
            else if(left.TotalHours>=1)value=left.Hours+"h"+left.Minutes+"m";
            else value=left.TotalMinutes>=1?left.Minutes+"m":"<1m";
        }
        return value;
    }
}
internal class Account {
    internal readonly string Short,Detail;
    internal readonly bool Good;
    internal readonly DateTime At;
    internal readonly string[] HudLines,ValueLines;
    internal readonly QuotaReset[][] ResetGroups;
    internal readonly string[] GroupNames;
    internal readonly string QuotaHeading,Paid,Gift;
    internal Account(string summary,string detail,bool good=true,string[] hudLines=null,string[] valueLines=null,QuotaReset[][] resetGroups=null,string[] groupNames=null,string quotaHeading=null,string paid=null,string gift=null) {
        HudLines=hudLines??new[]{summary};ValueLines=valueLines??HudLines;Short=summary;Detail=detail;Good=good;At=DateTime.Now;
        ResetGroups=resetGroups??new QuotaReset[0][];
        GroupNames=groupNames??new string[0];QuotaHeading=quotaHeading;Paid=paid;Gift=gift;
    }
    internal string DetailsAt(HudOptions hud,DateTimeOffset now,bool showGroupNames=false){
        if(QuotaHeading==null||!ResetGroups.Any(g=>g.Length>0))return Detail;
        var rows=new List<string>{QuotaHeading};
        for(int i=0;i<ResetGroups.Length;i++){
            if(showGroupNames||ResetGroups.Length>1){
                string alias=showGroupNames?hud.GroupAlias(HudField.GoogleUsage,i):null;
                rows.Add("组 "+(i+1)+" · "+(alias==null?"":alias+" · ")+GroupNames.ElementAtOrDefault(i));
            }
            foreach(var w in ResetGroups[i]){
                string text=hud.TextStyle.Window(w,now,hud.ShowResetCountdown,false);
                rows.Add(hud.TextStyle.Replace(text)+(w.At.HasValue?"，"+w.At.Value.LocalDateTime.ToString("MM-dd HH:mm")+" 重置":""));
            }
        }
        return string.Join("\r\n",rows);
    }
}
internal sealed class Cli : IDisposable {
    readonly QuotaProcess proc;
    internal static string Find(string exe) {
        // Resolve only named executables from absolute PATH entries or vendor installations.
        var dirs=new List<string>((Environment.GetEnvironmentVariable("PATH")??"").Split(';'));
        dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","dsh-tools"));
        dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".local","bin"));
        string full=dirs.Select(d=>d.Trim().Trim('"')).Where(d=>d.Length>2 && Path.IsPathRooted(d)).Select(d=>Path.Combine(d,exe+".exe")).FirstOrDefault(File.Exists);
        if(full==null) throw new InvalidOperationException("找不到 "+exe+" 命令");
        return full;
    }
    internal Cli(string exe,string args) {
        proc=new QuotaProcess(Find(exe),args);
    }
    internal string Output() {proc.StandardInput.Close(); return proc.StandardOutput.ReadToEnd();}
    internal void Send(object msg) {proc.StandardInput.WriteLine(Json.Dump(msg));proc.StandardInput.Flush();}
    internal object Rpc(int id,string method,object parameters) {
        Send(new {id=id,method=method,@params=parameters});
        string line;
        while((line=proc.StandardOutput.ReadLine())!=null) {
            object r=Json.Parse(line);
            if(r.Str("id")==id.ToString() && r.Get("method")==null) {
                if(r.Get("error")!=null) throw new InvalidOperationException("查询失败，请检查登录或网络");
                return r.Get("result");
            }
        }
        throw new InvalidOperationException("命令超时或提前结束");
    }
    public void Dispose() {
        proc.Dispose();
    }
}
internal static class Accounts {
    static string TimeLabel(DateTimeOffset? time) {
        return time.HasValue?"，"+time.Value.LocalDateTime.ToString("MM-dd HH:mm")+" 重置":"";
    }
    static string ChatWindow(object w,string fallback,List<QuotaReset> resets,out string detail) {
        double used; detail="";
        if(w==null || !Json.Number(w.Get("usedPercent"),out used)) return "";
        int minutes; int.TryParse(w.Str("windowDurationMins"),out minutes);
        string name=minutes==10080?"周":minutes==0?fallback:minutes%60==0?(minutes/60)+"h":minutes+"m";
        string result=name+" "+Hardware.Percent(100-used);
        var reset=QuotaReset.Parse(w.Str("resetsAt"));
        resets.Add(new QuotaReset(name,reset,Hardware.Percent(100-used)));detail=result+TimeLabel(reset);
        return result;
    }
    internal static Account Chat() {
        using(var cli=new Cli("codex","app-server")) {
            cli.Rpc(1,"initialize",new {clientInfo=new {name="desk_pulse",title="Desktop Pulse",version="1.0"}});
            cli.Send(new {method="initialized"});
            var account=cli.Rpc(2,"account/read",new {refreshToken=false}).Get("account");
            if(account==null || account.Str("type").IndexOf("chatgpt",StringComparison.OrdinalIgnoreCase)<0)
                return new Account("请登录 Codex","在 Codex 中使用 ChatGPT 账户登录后刷新。",false,null,new[]{"待登录"});
            string plan=account.Str("planType");
            switch(plan.ToLowerInvariant()) {case "prolite":plan="Pro Lite";break; case "":plan="已登录";break;default:plan=char.ToUpperInvariant(plan[0])+plan.Substring(1);break;}
            object limits;
            try {limits=cli.Rpc(3,"account/rateLimits/read",null);}
            catch {return new Account(plan+" · 额度未取得","套餐 "+plan+"。本次 Codex 额度查询失败，请稍后刷新。",false,null,new[]{"额度未取得"});}
            return ChatData(plan,limits);
        }
    }
    internal static Account ChatData(string plan,object limits){
        var bucket=limits.Get("rateLimitsByLimitId").Get("codex")??limits.Get("rateLimits");
        var resets=new List<QuotaReset>();string d1,d2;
        var rows=new[]{ChatWindow(bucket.Get("primary"),"主窗口",resets,out d1),ChatWindow(bucket.Get("secondary"),"次窗口",resets,out d2)};
        string usage=string.Join(" · ",rows.Where(s=>s.Length>0));
        string reading=usage.Length>0?usage:"未返回额度";
        string heading="ChatGPT 套餐 "+plan+"\r\nCodex 剩余额度";
        return new Account(plan+" · "+reading,heading+"\r\n"+string.Join("\r\n",new[]{d1,d2}.Where(s=>s.Length>0)),true,null,new[]{reading},new[]{resets.ToArray()},new[]{plan},heading);
    }
    internal static Account Google() {
        using(var cli=new Cli("agy","-p /usage --output-format json")) {
            object obj;
            try { obj=Json.Parse(cli.Output()); } catch {throw new InvalidOperationException("请检查 agy 登录或网络");}
            return GoogleData(obj);
        }
    }
    internal static Account GoogleData(object obj) {
        var data=obj.Get("command").Get("data");
        var all=new List<string>();var compact=new List<string>();var readings=new List<string>();
        var resets=new List<QuotaReset[]>();
        var groups=new List<string>();
        foreach(var group in data.List("groups")) {
            string name=group.Str("name"); var values=new List<string>(); var lines=new List<string>();var amounts=new List<string>();
            var windows=new List<QuotaReset>();
            foreach(var bucket in group.List("buckets")) {
                double fraction; if(!Json.Number(bucket.Get("remaining_fraction"),out fraction))continue;
                string label=bucket.Str("window");
                if(label=="weekly") label="周"; else if(label=="")label=bucket.Str("name");
                string row=label+" "+Hardware.Percent(100*fraction);
                // Only time-window labels are suitable for a renamed display. Other API labels can contain model names.
                string window=bucket.Str("window").Trim().ToLowerInvariant();
                string period=window=="weekly"?"周":window=="daily"?"日":window=="monthly"?"月":
                    System.Text.RegularExpressions.Regex.IsMatch(window,@"^\d{1,4}\s*(?:h|m|d|w)$")?window:"";
                amounts.Add((period.Length>0?period+" ":"")+Hardware.Percent(100*fraction));
                var at=QuotaReset.Parse(bucket.Str("reset_time"));
                windows.Add(new QuotaReset(period.Length>0?period:"窗口 "+(windows.Count+1),at,Hardware.Percent(100*fraction),label));
                values.Add(row); lines.Add("  "+row+TimeLabel(at));
            }
            if(values.Count==0)continue;
            all.Add("组 "+(all.Count+1)+" · "+name+"\r\n"+string.Join("\r\n",lines));
            readings.Add(string.Join(" · ",amounts));
            groups.Add(name);
            resets.Add(windows.ToArray());
            compact.Add((name.StartsWith("Gemini",StringComparison.OrdinalIgnoreCase)?"Gemini":name)+" · "+string.Join(" · ",values));
        }
        if(all.Count==0) return new Account("未取得额度","请确认 Antigravity CLI 已登录，且 agy -p /usage --output-format json 能返回模型组额度。",false);
        var anonymous=readings.Select((s,i)=>readings.Count==1?s:"组 "+(i+1)+" · "+s).ToArray();
        return new Account(compact[0],"Antigravity 模型组剩余额度\r\n"+string.Join("\r\n",all),true,compact.ToArray(),anonymous,resets.ToArray(),groups.ToArray(),"Antigravity 模型组剩余额度");
    }
    internal static Account Checked(Func<Account> call) {
        try{return call();}
        catch(InvalidOperationException err){return new Account("读取失败",err.Message,false);}
        catch{return new Account("读取失败","请检查网络及对应服务的登录状态，或稍后刷新。",false);}
    }
}
}
