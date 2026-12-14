using System;
using System.Drawing;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DeskMeter {
[Flags]
internal enum HudField {
    Cpu=1,CpuTemp=2,Gpu=4,GpuTemp=8,Memory=16,Disk=32,Download=64,Upload=128,Fps=256,
    MemoryAmount=512,DiskUsed=1024,Link=2048,ChatUsage=4096,GoogleUsage=8192,DeepBalance=16384,Working=32768
}

internal sealed class HudMetric {
    internal readonly HudField Field;
    internal readonly string Title,Label;
    HudMetric(HudField field,string title,string label){Field=field;Title=title;Label=label;}
    internal static readonly HudMetric[] All={
        new HudMetric(HudField.Cpu,"CPU 占用","CPU"),new HudMetric(HudField.CpuTemp,"CPU 温度","CPU 温度"),new HudMetric(HudField.Memory,"内存占用率","内存"),
        new HudMetric(HudField.Gpu,"GPU 占用","GPU"),new HudMetric(HudField.GpuTemp,"GPU 温度","GPU 温度"),new HudMetric(HudField.MemoryAmount,"已用 / 总内存","内存用量"),
        new HudMetric(HudField.Disk,"磁盘活动率","磁盘"),new HudMetric(HudField.DiskUsed,"系统盘容量占比","系统盘已用"),new HudMetric(HudField.Link,"网络占用率","网络"),
        new HudMetric(HudField.Download,"下载速度","↓"),new HudMetric(HudField.Upload,"上传速度","↑"),new HudMetric(HudField.Fps,"FPS（全屏时）","FPS"),
        new HudMetric(HudField.ChatUsage,"ChatGPT 用量","ChatGPT"),new HudMetric(HudField.GoogleUsage,"Antigravity 用量","Antigravity"),
        new HudMetric(HudField.DeepBalance,"DeepSeek 余额","DeepSeek"),new HudMetric(HudField.Working,"工作中的 Harness","Harness")
    };
    internal static readonly Dictionary<HudField,HudMetric> ByField=All.ToDictionary(m=>m.Field);
    internal static readonly HudField[] Accounts={HudField.ChatUsage,HudField.GoogleUsage,HudField.DeepBalance};
    internal static readonly HudField[][] Devices={
        new[]{HudField.Cpu,HudField.CpuTemp},new[]{HudField.Memory,HudField.MemoryAmount},new[]{HudField.Gpu,HudField.GpuTemp},
        new[]{HudField.Download,HudField.Upload,HudField.Link},new[]{HudField.Disk,HudField.DiskUsed},new[]{HudField.Fps}
    };
}

// Separate the original sample's display prefixes from its values before applying a name.
internal sealed class Readings {
    readonly Dictionary<HudField,string> values;
    internal readonly string CapacityLabel;
    static string[] Parts(string s){return s.Split(new[]{"    "},StringSplitOptions.RemoveEmptyEntries);}
    static string After(string[] parts,string prefix){var s=parts.FirstOrDefault(x=>x.StartsWith(prefix));return s==null?null:s.Substring(prefix.Length);}
    internal Readings(string[] m){
        string[] ram=Parts(m[1]),net=Parts(m[3]),disk=Parts(m[4]);
        string capacity=(disk.FirstOrDefault(s=>s.Contains("已用 "))??"").Split('·')[0].Trim();
        int cut=capacity.IndexOf("已用 ",StringComparison.Ordinal);
        CapacityLabel=cut<0?"系统盘已用":capacity.Substring(0,cut+2);
        values=new Dictionary<HudField,string>{
            {HudField.Cpu,m[0]},{HudField.CpuTemp,m[5]},{HudField.Gpu,m[2]},{HudField.GpuTemp,m[6]},
            {HudField.Memory,ram.ElementAtOrDefault(0)},{HudField.MemoryAmount,ram.ElementAtOrDefault(1)},
            {HudField.Disk,After(disk,"活动 ")},{HudField.DiskUsed,cut<0?null:capacity.Substring(cut+3)},
            {HudField.Download,After(net,"↓ ")},{HudField.Upload,After(net,"↑ ")},{HudField.Link,net.FirstOrDefault(s=>s.EndsWith("%"))},{HudField.Fps,m[7]}
        };
    }
    internal string this[HudField f]{get{return values[f]??"—";}}
}

internal sealed class HudOptions {
    internal static readonly string[] GoogleGroupKeys={"AntigravityGroup1","AntigravityGroup2"};
    public string Family {get;set;}
    public decimal Points {get;set;}
    public int Rgb {get;set;}
    public int Style {get;set;}
    public int Fields {get;set;}
    public Dictionary<string,string> Names {get;set;}
    public bool Outline {get;set;}
    public int OutlineRgb {get;set;}
    public int OutlineWidth {get;set;}
    public bool ShowResetCountdown {get;set;}
    public HudArrangement Arrangement {get;set;}
    public HudTextStyle TextStyle {get;set;}
    public HudOptions(){
        Family="Microsoft YaHei UI";Points=9.5m;Rgb=0x63ff74;Style=(int)FontStyle.Bold;Fields=511;
        Names=new Dictionary<string,string>();OutlineWidth=1;OutlineRgb=0;ShowResetCountdown=true;Arrangement=new HudArrangement();TextStyle=new HudTextStyle();
    }
    static Color ColorOf(int rgb){return Color.FromArgb(255,(rgb>>16)&255,(rgb>>8)&255,rgb&255);}
    internal Color TextColor {get{return ColorOf(Rgb);}}
    internal Color OutlineColor {get{return ColorOf(OutlineRgb);}}
    internal void Normalize(){
        if(string.IsNullOrWhiteSpace(Family))Family="Microsoft YaHei UI";
        Points=Math.Max(6,Math.Min(48,Points));Style&=3;Rgb&=0xffffff;Fields&=65535;
        OutlineWidth=Math.Max(1,Math.Min(4,OutlineWidth));OutlineRgb&=0xffffff;
        if(Arrangement==null)Arrangement=new HudArrangement();else Arrangement.Normalize();
        if(TextStyle==null)TextStyle=new HudTextStyle();TextStyle.Normalize();
        var stored=Names;Names=new Dictionary<string,string>();
        if(stored!=null)foreach(string key in HudMetric.All.Select(m=>m.Field.ToString()).Concat(GoogleGroupKeys)){
            string value;if(stored.TryGetValue(key,out value))Rename(key,value);
        }
    }
    internal static string CleanName(string input){
        if(string.IsNullOrWhiteSpace(input))return "";
        string name=new string(input.Where(c=>!char.IsControl(c) && c!='\u2028' && c!='\u2029').ToArray()).Trim();
        var boundaries=StringInfo.ParseCombiningCharacters(name);
        return boundaries.Length<=32?name:name.Substring(0,boundaries[32]);
    }
    internal void Rename(HudField field,string input){Rename(field.ToString(),input);}
    internal void Rename(string key,string input){
        string name=CleanName(input);
        if(name.Length==0)Names.Remove(key);else Names[key]=name;
    }
    internal string Custom(string key){string name;return Names.TryGetValue(key,out name)?name:null;}
    internal string Custom(HudField field){return Custom(field.ToString());}
    internal string GroupAlias(HudField field,int group){
        return field==HudField.GoogleUsage&&group<GoogleGroupKeys.Length?Custom(GoogleGroupKeys[group]):null;
    }
    internal string GroupLabel(HudField field,Account account,int group){
        string alias=GroupAlias(field,group);
        if(alias!=null)return alias;
        if(Custom(field)==null)return account.GroupNames.ElementAtOrDefault(group)??"";
        return account.ResetGroups.Length>1?"组 "+(group+1):"";
    }
    internal string Label(HudField field,string fallback=null){return Custom(field)??fallback??HudMetric.ByField[field].Label;}
    internal Font CreateFont(bool pixels){
        var unit=pixels?GraphicsUnit.Pixel:GraphicsUnit.Point;
        float size=(float)Points*(pixels?96f/72:1);
        try{return new Font(Family,size,(FontStyle)Style,unit);}
        catch(ArgumentException){return new Font(FontFamily.GenericSansSerif,size,FontStyle.Regular,unit);}
    }
    internal bool Has(HudField field){return (Fields&(int)field)!=0;}
    internal HudOptions WithText(HudTextStyle style){var copy=(HudOptions)MemberwiseClone();copy.TextStyle=style;return copy;}
    internal void Set(HudField field,bool on){if(on)Fields|=(int)field;else Fields&=~(int)field;}
    string Item(Readings r,HudField field,string fallback=null){return Has(field)?Label(field,fallback)+" "+r[field]:null;}
    IEnumerable<string> Pair(Readings r,string group,HudField first,HudField second){
        if(Custom(first)==null&&Custom(second)==null){
            var values=new[]{first,second}.Where(Has).Select(f=>r[f]).ToArray();
            if(values.Length>0)yield return group+" "+string.Join("  ",values);
        }else{yield return Item(r,first);yield return Item(r,second);}
    }
    internal static string[] WorkingItems(string[] harnesses){
        if(harnesses==null)return new[]{"检测中…"};
        if(harnesses.Length==0)return new[]{"未检测到工作任务"};
        return harnesses;
    }
    internal string[] AccountLines(int index,Account account,bool summary=false){
        if(account==null)return new[]{"更新中…"};
        HudField field=HudMetric.Accounts[index];
        if(!account.ResetGroups.Any(g=>g.Length>0))return Custom(field)!=null?account.ValueLines:summary?new[]{account.Short}:account.HudLines;
        var now=DateTimeOffset.UtcNow;
        return Enumerable.Range(0,account.ResetGroups.Length).Select(i=>TextStyle.GroupLine(account,i,now,this,field)).Where(s=>s.Length>0).ToArray();
    }
    internal IEnumerable<string[]> Groups(string[] metrics,Account[] accounts,string[] harnesses){
        if(Arrangement.Mode==LayoutMode.Template){
            foreach(string line in TextStyle.Render(TextStyle.Canvas??HudTextStyle.Starter(Arrangement),this,metrics,accounts,harnesses))
                yield return line.Length==0?new string[0]:new[]{line};
            yield break;
        }
        var r=new Readings(metrics);
        if(Arrangement.Mode!=LayoutMode.Compact){
            var row=new List<string>();
            foreach(var slot in Arrangement.Slots){
                if(slot.NewRow && row.Count>0){yield return row.ToArray();row.Clear();}
                var field=slot.Field;
                if(!Has(field) || field==HudField.Fps && metrics[7]==null)continue;
                if(field==HudField.Working)row.Add(Label(field)+" "+string.Join("、",WorkingItems(harnesses)));
                else{
                    int account=Array.IndexOf(HudMetric.Accounts,field);
                    if(account>=0)row.Add(Label(field)+" "+string.Join(" / ",AccountLines(account,accounts[account])));
                    else row.Add(Item(r,field,field==HudField.DiskUsed?r.CapacityLabel:null));
                }
                if(Arrangement.Mode==LayoutMode.Single){yield return row.ToArray();row.Clear();}
            }
            if(row.Count>0)yield return row.ToArray();
            yield break;
        }
        if(Has(HudField.Working))yield return new[]{Label(HudField.Working)}.Concat(WorkingItems(harnesses)).ToArray();
        if(Has(HudField.Fps)&&metrics[7]!=null)yield return new[]{Item(r,HudField.Fps)};
        yield return Pair(r,"CPU",HudField.Cpu,HudField.CpuTemp).Concat(Pair(r,"GPU",HudField.Gpu,HudField.GpuTemp)).ToArray();
        yield return Pair(r,"内存",HudField.Memory,HudField.MemoryAmount).Concat(new[]{Item(r,HudField.Disk),Item(r,HudField.DiskUsed,r.CapacityLabel)}).ToArray();
        yield return new[]{Item(r,HudField.Download),Item(r,HudField.Upload),Item(r,HudField.Link)};
        for(int i=0;i<HudMetric.Accounts.Length;i++){
            var field=HudMetric.Accounts[i];
            if(!Has(field))continue;
            foreach(string usage in AccountLines(i,accounts[i]))
                yield return new[]{Label(field),usage};
        }
    }
}
}
