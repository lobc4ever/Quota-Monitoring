using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DeskMeter {
internal sealed class HudTextStyle {
    public string Canvas {get;set;}
    public string WithTime {get;set;}
    public string WithoutTime {get;set;}
    public string Group {get;set;}
    public string Separator {get;set;}
    public string Replacements {get;set;}
    public HudTextStyle(){
        WithTime="{窗口} {百分比}（{倒计时}）";WithoutTime="{窗口} {百分比}";
        Group="{组名} {窗口列表}";Separator=" · ";Replacements="";
    }
    internal HudTextStyle Copy(){return (HudTextStyle)MemberwiseClone();}
    internal void Normalize(){
        var defaults=new HudTextStyle();
        if(WithTime==null)WithTime=defaults.WithTime;if(WithoutTime==null)WithoutTime=defaults.WithoutTime;
        if(Group==null)Group=defaults.Group;if(Separator==null)Separator=defaults.Separator;if(Replacements==null)Replacements="";
    }
    internal static string Validate(string text,int section,Account[] accounts){
        if(section==5){
            foreach(string line in Lines(text).Where(l=>!string.IsNullOrWhiteSpace(l))){
                int n=line.IndexOf("=>",StringComparison.Ordinal);if(n<1||string.IsNullOrWhiteSpace(line.Substring(0,n)))return "每条替换规则需要写成「原文 => 新文字」。";
            }
            return null;
        }
        var known=new HashSet<string>(section==0?Variables(accounts):section==1?WindowKeys:section==2?WindowKeys.Take(3):section==3?GroupKeys:new string[0]);
        if(section==4)return null;
        foreach(Match m in tokens.Matches(text)){
            string key=m.Groups[1].Value;if(!m.Groups[1].Success||known.Contains(key))continue;
            if(section==0&&Regex.IsMatch(key,@"^(?:Antigravity\.[1-9]\d*(?:\.[^{}.]+\.(?:百分比|数值|倒计时|天|小时|分钟))?|ChatGPT\.[^{}.]+\.(?:百分比|数值|倒计时|天|小时|分钟))$"))continue;
            return "未知变量："+m.Value;
        }
        string plain=tokens.Replace(text,"");if(plain.Contains("{")||plain.Contains("}"))return "变量请用一对 { } 包住；显示花括号可写 {{ 或 }}。";
        return null;
    }
    internal static readonly Dictionary<HudField,string> Keys=new Dictionary<HudField,string>{
        {HudField.Cpu,"CPU"},{HudField.CpuTemp,"CPU温度"},{HudField.Gpu,"GPU"},{HudField.GpuTemp,"GPU温度"},
        {HudField.Memory,"内存"},{HudField.MemoryAmount,"内存用量"},{HudField.Disk,"磁盘"},{HudField.DiskUsed,"系统盘"},
        {HudField.Download,"下载"},{HudField.Upload,"上传"},{HudField.Link,"网络"},{HudField.Fps,"FPS"},
        {HudField.ChatUsage,"ChatGPT"},{HudField.GoogleUsage,"Antigravity"},{HudField.DeepBalance,"DeepSeek"},{HudField.Working,"Harness"}
    };
    static readonly Regex tokens=new Regex(@"\{\{|\}\}|\{([^{}\r\n]+)\}",RegexOptions.Compiled);
    static readonly Regex optional=new Regex(@"\[\[([^\r\n]*?)\]\]",RegexOptions.Compiled);
    static string Expand(string text,Func<string,string> get,out bool has,out bool any){
        bool seen=false,available=false;
        string value=tokens.Replace(text,m=>{
            if(m.Value=="{{")return "{";if(m.Value=="}}")return "}";
            seen=true;string s=get(m.Groups[1].Value);if(!string.IsNullOrEmpty(s))available=true;return s??"";
        });has=seen;any=available;return value;
    }
    static string Expand(string text,Func<string,string> get){bool has,any;return Expand(text,get,out has,out any);}
    internal static string[] Lines(string s){return (s??"").Replace("\r\n","\n").Replace('\r','\n').Split('\n');}
    internal static string Starter(HudArrangement layout){
        var lines=new List<string>();var row=new List<string>();
        foreach(var slot in (layout.Mode==LayoutMode.Compact?new HudArrangement().Slots:layout.Slots)){
            if(row.Count>0&&(slot.NewRow||layout.Mode==LayoutMode.Single)){lines.Add(string.Join(new string(' ',layout.ItemSpaces),row));row.Clear();}
            row.Add("{"+Keys[slot.Field]+"}");
        }
        if(row.Count>0)lines.Add(string.Join(new string(' ',layout.ItemSpaces),row));
        return string.Join("\r\n",lines);
    }
    string rulesSource;Regex rulesPattern;Dictionary<string,string> substitutions;
    internal string Replace(string value){
        if(string.IsNullOrEmpty(value)||string.IsNullOrEmpty(Replacements))return value;
        if(rulesSource!=Replacements){
            var map=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(string rule in Lines(Replacements)){
                int cut=rule.IndexOf("=>",StringComparison.Ordinal);if(cut<1)continue;
                string key=rule.Substring(0,cut).Trim();if(key.Length>0)map[key]=rule.Substring(cut+2).Trim();
            }
            rulesPattern=map.Count==0?null:new Regex(string.Join("|",map.Keys.OrderByDescending(s=>s.Length).Select(Regex.Escape)));
            substitutions=map;rulesSource=Replacements;
        }
        return rulesPattern==null?value:rulesPattern.Replace(value,m=>substitutions[m.Value]);
    }
    static string WindowValue(QuotaReset w,string key,DateTimeOffset now,bool showTime,bool anonymous){
        switch(key){
            case "窗口":return anonymous?w.Window:w.SourceWindow;
            case "百分比":return w.Percent;
            case "数值":return (w.Percent??"").TrimEnd('%');
        }
        if(!showTime)return null;
        if(key=="倒计时")return w.Duration(now);
        if(!w.At.HasValue)return "—";
        TimeSpan left=w.At.Value>now?w.At.Value-now:TimeSpan.Zero;
        switch(key){case "天":return left.Days.ToString();case "小时":return left.Hours.ToString();case "分钟":return left.Minutes.ToString();}
        return null;
    }
    internal string Window(QuotaReset w,DateTimeOffset now,bool showTime,bool anonymous){
        return Expand(showTime?WithTime:WithoutTime,k=>WindowValue(w,k,now,showTime,anonymous));
    }
    internal string GroupLine(Account a,int i,DateTimeOffset now,HudOptions hud,HudField field){
        string name=hud.GroupLabel(field,a,i);
        bool anonymous=hud.Custom(field)!=null||hud.GroupAlias(field,i)!=null;
        return Expand(Group,k=>{
            if(k=="组名")return name;if(k=="序号")return (i+1).ToString();
            var windows=a.ResetGroups[i].Where(w=>k=="窗口列表"||k==w.Window||k=="其他窗口"&&w.Window!="周"&&w.Window!="5h");
            return string.Join(Separator,windows.Select(w=>Window(w,now,hud.ShowResetCountdown,anonymous)).Where(s=>s.Length>0));
        }).Trim();
    }
    internal static readonly string[] WindowKeys={"窗口","百分比","数值","倒计时","天","小时","分钟"};
    internal static readonly string[] GroupKeys={"组名","序号","窗口列表","周","5h","其他窗口"};
    internal static IEnumerable<string> Variables(Account[] accounts){
        foreach(var m in HudMetric.All){
            string key=Keys[m.Field];yield return key;yield return key+".名称";yield return key+".值";
            if(Array.IndexOf(HudMetric.Accounts,m.Field)<0&&m.Field!=HudField.Working)yield return key+".数值";
        }
        yield return "内存用量.已用";yield return "内存用量.总量";
        foreach(string name in new[]{"内存用量","下载","上传"})yield return name+".单位";
        foreach(string name in HarnessActivity.Names)yield return "Harness."+name;
        yield return "DeepSeek.充值";yield return "DeepSeek.赠送";
        for(int i=0;i<2;i++){
            Account a=accounts==null?null:accounts[i];
            for(int j=0;j<Math.Max(i==0?1:2,a==null?0:a.ResetGroups.Length);j++){
                string prefix=i==0?"ChatGPT":"Antigravity."+(j+1);
                if(i==1){
                    yield return prefix;
                    yield return prefix+".名称";
                }
                var windows=new[]{"周","5h"}.Concat(a!=null&&j<a.ResetGroups.Length?a.ResetGroups[j].Select(w=>w.Window):new string[0]);
                foreach(string w in windows.Distinct())foreach(string token in WindowKeys.Skip(1))yield return prefix+"."+w+"."+token;
            }
        }
    }
    internal IEnumerable<string> Render(string template,HudOptions hud,string[] metrics,Account[] accounts,string[] harnesses,DateTimeOffset? instant=null){
        var r=new Readings(metrics);var now=instant??DateTimeOffset.UtcNow;
        var cache=new Dictionary<string,string>(StringComparer.Ordinal);
        Func<string,string> lookup=token=>{
            string value;
            if(!cache.TryGetValue(token,out value)){value=Lookup(token,hud,r,metrics,accounts,harnesses,now);cache[token]=value;}
            return value;
        };
        foreach(string line in Lines(template)){
            if(line.Length==0){yield return "";continue;}
            // Expand optional segments independently so their literal labels vanish with hidden readings.
            int pos=0;bool seen=false,available=false;var output=new StringBuilder();
            foreach(Match m in optional.Matches(line)){
                bool has,any;output.Append(Expand(line.Substring(pos,m.Index-pos),lookup,out has,out any));seen|=has;available|=any;
                string segment=Expand(m.Groups[1].Value,lookup,out has,out any);seen|=has;available|=any;
                if(!has||any)output.Append(segment);pos=m.Index+m.Length;
            }
            bool lastHas,lastAny;output.Append(Expand(line.Substring(pos),lookup,out lastHas,out lastAny));
            if(!(seen||lastHas)||available||lastAny)foreach(string result in Lines(output.ToString()))yield return result;
        }
    }
    string Lookup(string token,HudOptions hud,Readings r,string[] metrics,Account[] accounts,string[] harnesses,DateTimeOffset now){
        string[] parts=token.Split('.');var match=Keys.FirstOrDefault(k=>k.Value==parts[0]);HudField f=match.Key;
        if(match.Value==null||!hud.Has(f)||f==HudField.Fps&&metrics[7]==null)return null;
        string label=hud.Label(f,f==HudField.DiskUsed?r.CapacityLabel:null);
        if(parts.Length==2&&parts[1]=="名称")return label;
        int index=Array.IndexOf(HudMetric.Accounts,f);string value;
        if(index<0){
            value=f==HudField.Working?string.Join("、",HudOptions.WorkingItems(harnesses)):r[f];
            if(f==HudField.Working&&parts.Length==2&&parts[1]!="值")
                return harnesses!=null&&harnesses.Contains(parts[1])?parts[1]:null;
            if(parts.Length==2&&parts[1]=="单位"){
                var matchUnit=Regex.Match(value,@"(?:[KMG]iB(?:/s)?)$");return matchUnit.Success?matchUnit.Value:null;
            }
            if(f==HudField.MemoryAmount&&parts.Length==2&&(parts[1]=="已用"||parts[1]=="总量")){
                var sizes=Regex.Match(value,@"^([\d.,]+)\s*/\s*([\d.,]+)");return sizes.Success?sizes.Groups[parts[1]=="已用"?1:2].Value:null;
            }
            if(parts.Length==2&&parts[1]=="数值")return Regex.Replace(value,@"\s*(%|°\s*C|[KMG]iB(?:/s)?)$","",RegexOptions.IgnoreCase).TrimEnd();
        }else{
            Account a=accounts[index];
            if(parts.Length>1&&parts[1]!="值"){
                if(a==null)return null;
                if(index==2)return parts.Length==2?(parts[1]=="充值"?a.Paid:parts[1]=="赠送"?a.Gift:null):null;
                int group=0,start=1;
                if(index==1){int n;if(!int.TryParse(parts[1],out n)||n<=0)return null;group=n-1;start=2;}
                if(group>=a.ResetGroups.Length)return null;
                if(parts.Length==start)return GroupLine(a,group,now,hud,f);
                if(index==1&&parts.Length==3&&parts[2]=="名称")return hud.GroupLabel(f,a,group);
                if(parts.Length!=start+2)return null;
                var w=a.ResetGroups[group].FirstOrDefault(q=>q.Window==parts[start]);
                return w==null?null:WindowValue(w,parts[start+1],now,hud.ShowResetCountdown,true);
            }
            var rows=hud.AccountLines(index,a);
            value=string.Join("\n",rows);
            if(parts.Length==1)return string.Join("\n",rows.Where(s=>s.Length>0).Select(s=>label+" "+s));
        }
        return parts.Length==1?label+" "+value:parts.Length==2&&parts[1]=="值"?value:null;
    }
}
}
