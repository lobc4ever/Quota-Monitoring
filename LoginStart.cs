using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DeskMeter {
internal static class LoginStart {
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string EntryName="桌面脉搏";
    internal const string Argument="--startup";
    static string Command {get{return "\""+Application.ExecutablePath+"\" "+Argument;}}

    internal static bool IsRegistered(){
        using(var key=Registry.CurrentUser.OpenSubKey(RunKey)){
            return key!=null && string.Equals(key.GetValue(EntryName) as string,Command,StringComparison.OrdinalIgnoreCase);
        }
    }
    internal static void SetRegistered(bool enabled){
        if(enabled){
            string command=Command;
            if(command.Length>260)throw new InvalidOperationException("程序路径过长，请将桌面脉搏移到较短的路径后重试。");
            using(var key=Registry.CurrentUser.CreateSubKey(RunKey))key.SetValue(EntryName,command,RegistryValueKind.String);
        }else{
            using(var key=Registry.CurrentUser.OpenSubKey(RunKey,true)){
                if(key!=null && string.Equals(key.GetValue(EntryName) as string,Command,StringComparison.OrdinalIgnoreCase))
                    key.DeleteValue(EntryName,false);
            }
        }
    }
}
}
