using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DeskMeter {
// Antigravity's optional plan_tier is exposed in its interactive status line.
internal static class PlanLink {
    static string PathName {get{return Path.Combine(Preferences.Dir,"agy-tier.json");}}
    static string Quote(string arg) {
        var b=new StringBuilder("\"");int slashes=0;
        foreach(char ch in arg) {
            if(ch=='\\') {slashes++;continue;}
            if(ch=='"'){b.Append('\\',2*slashes+1);b.Append(ch);}else{b.Append('\\',slashes);b.Append(ch);}
            slashes=0;
        }
        b.Append('\\',slashes*2);return b.Append('"').ToString();
    }
    internal static void Launch() {
        Directory.CreateDirectory(Preferences.Dir);
        string json=Json.Dump(new {statusLine=new {type="command",command="\"%DESKPULSE_REPORTER%\" --agy-plan",stack_with_default=true}});
        var info=new ProcessStartInfo(Cli.Find("agy"),"--settings "+Quote(json)){UseShellExecute=false,WorkingDirectory=Preferences.Dir};
        info.EnvironmentVariables["DESKPULSE_REPORTER"]=Application.ExecutablePath;
        using(Process proc=Process.Start(info)){}
    }
    internal static string Recent() {
        try {
            var d=Json.Parse(File.ReadAllText(PathName));
            string plan=d.Str("tier");DateTimeOffset at;
            if(plan.Length==0 || !DateTimeOffset.TryParse(d.Str("at"),out at))return "";
            return "\r\nCLI 最近报告的套餐 "+plan+"（"+at.LocalDateTime.ToString("MM-dd HH:mm")+"）";
        } catch{return "";}
    }
    internal static void Receive(TextReader reader) {
        try {

            var input=Json.Parse(reader.ReadToEnd());
            string plan=input.Str("plan_tier").Trim();
            if(input.Str("product")!="antigravity"||plan.Length==0||plan.Length>100||plan.Any(char.IsControl))return;
            Directory.CreateDirectory(Preferences.Dir);
            using(var gate=new Mutex(false,@"Local\DeskPulsePlanSave_8B302B")) {
                if(!gate.WaitOne(250))return;
                try {
                    if(File.Exists(PathName) && DateTime.UtcNow-File.GetLastWriteTimeUtc(PathName)<TimeSpan.FromMinutes(1) && Json.Parse(File.ReadAllText(PathName)).Str("tier")==plan)return;
                    string temp=PathName+".tmp";File.WriteAllText(temp,Json.Dump(new {tier=plan,at=DateTimeOffset.UtcNow.ToString("o")}),new UTF8Encoding(false));
                    if(File.Exists(PathName))File.Replace(temp,PathName,null);else File.Move(temp,PathName);
                } finally {gate.ReleaseMutex();}
            }
        }catch{}
    }
}
}
