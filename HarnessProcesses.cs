using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;

namespace DeskMeter {
internal sealed class HarnessProcess {
    internal int Id,Parent;
    internal string Name,PathName,Role;
    internal string[] Args;
    internal DateTime Started;
    internal bool OneShot;
    internal int MulticaDaemon;
    [DllImport("shell32",CharSet=CharSet.Unicode)]static extern IntPtr CommandLineToArgvW(string cmd,out int count);
    [DllImport("kernel32")]static extern IntPtr LocalFree(IntPtr ptr);
    static string[] Arguments(string cmd){
        if(string.IsNullOrEmpty(cmd))return new string[0];
        int n;IntPtr p=CommandLineToArgvW(cmd,out n);
        if(p==IntPtr.Zero)return new string[0];
        try{return Enumerable.Range(1,Math.Max(0,n-1)).Select(i=>(Marshal.PtrToStringUni(Marshal.ReadIntPtr(p,i*IntPtr.Size))??"").ToLowerInvariant()).ToArray();}
        finally{LocalFree(p);}
    }
    internal static Dictionary<int,HarnessProcess> Capture(){
        int own,session;using(var p=Process.GetCurrentProcess()){own=p.Id;session=p.SessionId;}
        var map=new Dictionary<int,HarnessProcess>();
        // Read command lines only for candidate runners and launchers. No command text is logged.
        string[] names={"ChatGPT.exe","Codex.exe","Antigravity.exe","Antigravity IDE.exe","agy.exe","language_server_windows_x64.exe",
            "DeepSeek Harness.exe","dsh.exe","dsh-cli.exe","node.exe","bun.exe","workbuddy.exe","CodeBuddy.exe","CodeBuddy CN.exe","cmd.exe","pwsh.exe","powershell.exe","multica.exe"};
        string query="SELECT ProcessId,ParentProcessId,Name,ExecutablePath,CreationDate,CommandLine FROM Win32_Process WHERE SessionId="+session+
            " AND ("+string.Join(" OR ",names.Select(n=>"Name='"+n+"'"))+" OR Name LIKE 'codex-%-pc-windows-msvc.exe')";
        using(var search=new ManagementObjectSearcher(query))
        using(var items=search.Get()){
            foreach(ManagementObject item in items)using(item){
                var p=new HarnessProcess{Id=Convert.ToInt32(item["ProcessId"]),Parent=Convert.ToInt32(item["ParentProcessId"]),
                    Name=Convert.ToString(item["Name"]).ToLowerInvariant(),PathName=Convert.ToString(item["ExecutablePath"]).ToLowerInvariant(),
                    Args=Arguments(Convert.ToString(item["CommandLine"])),Started=ManagementDateTimeConverter.ToDateTime(Convert.ToString(item["CreationDate"])).ToUniversalTime()};
                map[p.Id]=p;
            }
        }
        foreach(var p in map.Values)p.Classify(map,own);
        return map;
    }
    IEnumerable<HarnessProcess> Lineage(Dictionary<int,HarnessProcess> map){
        var p=this;
        for(int i=0;i<24 && p!=null;i++){
            yield return p;HarnessProcess parent;
            if(!map.TryGetValue(p.Parent,out parent)||parent.Started>p.Started)yield break;
            p=parent;
        }
    }
    static bool DshLauncher(HarnessProcess p){
        return p.Args.Take(4).Select(a=>a.Replace('/','\\')).Any(a=>a.EndsWith(@"\dsh-desktop-host\lib\cli.js") ||
            (a.Contains(@"\@deepseek-ai\dsh\") || a.Contains(@"\@deepseek-ai\dsh-cli\")) && Script(a)) || p.Name=="dsh.exe" || p.Name=="dsh-cli.exe";
    }
    static bool Script(string path){return path.EndsWith(".js")||path.EndsWith(".cjs")||path.EndsWith(".mjs");}
    bool PromptArgument(){
        int i=Array.FindIndex(Args,a=>a=="--print"||a=="-p"||a=="--prompt");
        return i>=0&&i+1<Args.Length&&Args[i+1].Length>0&&!Args[i+1].StartsWith("/")&&!Args[i+1].StartsWith("-");
    }
    bool Has(string arg){return Array.IndexOf(Args,arg)>=0;}
    static string CodexCommand(IEnumerable<string> args){
        bool value=false;
        foreach(string arg in args){
            if(value){value=false;continue;}
            if(arg=="--")return "";
            if(!arg.StartsWith("-"))return arg;
            value=new[]{"-c","--config","--cd","-m","--model","-p","--profile","-s","--sandbox","-a","--ask-for-approval","--add-dir","--enable","--disable","--image","-i","--local-provider"}.Contains(arg);
        }
        return "";
    }
    internal void Classify(Dictionary<int,HarnessProcess> map,int own){
        var parents=Lineage(map).ToArray();
        if(parents.Any(x=>x.Parent==own || x.Id==own))return;
        if(Args.Any(a=>a.StartsWith("--type="))||Has("--bg-updater")||Has("--help")||Has("--version"))return;
        bool codexDesktop=parents.Any(x=>x.Name=="chatgpt.exe" && x.PathName.Contains("codex") || x.Name=="codex.exe"&&x.PathName.Contains(@"\windowsapps\openai.codex_")&&!x.PathName.Contains(@"\resources\"));
        int shim=Name=="node.exe" ? Array.FindIndex(Args,a=>a.Replace('/','\\').EndsWith(@"\@openai\codex\bin\codex.js")) : -1;
        if(Name=="codex.exe" || Name.StartsWith("codex-")&&Name.EndsWith("-pc-windows-msvc.exe") || shim>=0 || codexDesktop && Name=="chatgpt.exe"){
            string command=CodexCommand(Args.Skip(shim+1));
            OneShot=command=="exec"||command=="e"||command=="review";
            bool desktopHost=Name=="chatgpt.exe"||Name=="codex.exe"&&PathName.Contains(@"\windowsapps\openai.codex_")&&!PathName.Contains(@"\resources\");
            Role=codexDesktop&&(desktopHost||command=="app-server"||command=="exec-server")&&!OneShot?"Codex":"Codex CLI";
            if(Role=="Codex CLI"&&command=="app-server"){
                var daemon=parents.Skip(1).FirstOrDefault(p=>p.Name=="multica.exe"&&p.Args.Contains("daemon"));
                if(daemon!=null)MulticaDaemon=daemon.Id;
            }
        }else if(Name=="antigravity.exe" || Name=="antigravity ide.exe" || Name=="agy.exe" || Name=="language_server_windows_x64.exe" && PathName.Contains("antigravity")){
            Role=parents.Any(x=>x.Name=="antigravity.exe"||x.Name=="antigravity ide.exe") || Name=="language_server_windows_x64.exe"&&PathName.Contains("antigravity")&&!PathName.Contains("cli")?"Antigravity":"Antigravity CLI";
            OneShot=PromptArgument();
        }else if(Name=="deepseek harness.exe" || DshLauncher(this)){
            bool desktopParent=parents.Skip(1).Any(x=>x.Name=="deepseek harness.exe"&&!DshLauncher(x)&&!x.Args.Any(a=>a.StartsWith("--type=")));
            bool cli=!desktopParent&&parents.Any(DshLauncher);
            Role=cli?"DeepSeek Harness CLI":"DeepSeek Harness";
            OneShot=cli && Args.Take(6).Contains("headless") && Array.IndexOf(Args,"headless")+1<Args.Length;
        }else if(Name=="workbuddy.exe" || Name=="codebuddy.exe" || Name=="codebuddy cn.exe" ||
                 (Name=="node.exe"||Name=="bun.exe")&&Args.Take(3).Any(a=>Script(a)&&(a.Contains("codebuddy")||a.Contains("workbuddy")))){
            Role=parents.Any(x=>x.Name=="workbuddy.exe"||x.PathName.Contains(@"\workbuddy\")||x.Args.Take(2).Any(a=>Script(a)&&a.Contains("workbuddy")))?"WorkBuddy":"CodeBuddy";
            OneShot=PromptArgument();
        }
    }
}
}
