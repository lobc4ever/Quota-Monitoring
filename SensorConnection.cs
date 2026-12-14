using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DeskMeter {
// Read the adapter temperature exposed by WDDM, in tenths of a degree Celsius.
internal static class DisplayTemperature {
    [StructLayout(LayoutKind.Sequential)]struct Adapters {internal uint Count;internal IntPtr Items;}
    [StructLayout(LayoutKind.Sequential)]struct Adapter {internal uint Handle,LuidLow;internal int LuidHigh;internal uint Sources,Precise;}
    [StructLayout(LayoutKind.Sequential)]struct Query {internal uint Handle,Type;internal IntPtr Data;internal uint Size;}
    [StructLayout(LayoutKind.Explicit,Size=64)]struct Performance {
        [FieldOffset(0)]internal uint PhysicalAdapterIndex;
        [FieldOffset(56)]internal uint Temperature;
    }
    [DllImport("gdi32.dll")]static extern int D3DKMTEnumAdapters2(ref Adapters list);
    [DllImport("gdi32.dll")]static extern int D3DKMTQueryAdapterInfo(ref Query query);
    [DllImport("gdi32.dll")]static extern int D3DKMTCloseAdapter(ref uint adapter);
    internal static string Read(){
        try{return QueryDrivers();}catch(EntryPointNotFoundException){return null;}catch(DllNotFoundException){return null;}
    }
    static string QueryDrivers(){
        var list=new Adapters();
        if(D3DKMTEnumAdapters2(ref list)!=0 || list.Count==0 || list.Count>256)return null;
        int stride=Marshal.SizeOf(typeof(Adapter)),size=Marshal.SizeOf(typeof(Performance));
        uint capacity=list.Count;list.Items=Marshal.AllocHGlobal(checked((int)capacity*stride));
        IntPtr data=IntPtr.Zero;uint opened=0;
        try{
            data=Marshal.AllocHGlobal(size);
            if(D3DKMTEnumAdapters2(ref list)!=0)return null;
            opened=Math.Min(capacity,list.Count);uint hottest=0;
            for(int i=0;i<opened;i++){
                uint handle=(uint)Marshal.ReadInt32(list.Items,i*stride);
                Marshal.StructureToPtr(new Performance(),data,false);
                var query=new Query{Handle=handle,Type=62,Data=data,Size=(uint)size};
                if(D3DKMTQueryAdapterInfo(ref query)!=0)continue;
                var result=(Performance)Marshal.PtrToStructure(data,typeof(Performance));
                if(result.Temperature>0 && result.Temperature<1500)hottest=Math.Max(hottest,result.Temperature);
            }
            return hottest==0?null:(hottest/10.0).ToString("0")+"°C";
        }finally{
            for(int i=0;i<opened;i++){
                uint h=(uint)Marshal.ReadInt32(list.Items,i*stride);D3DKMTCloseAdapter(ref h);
            }
            if(data!=IntPtr.Zero)Marshal.FreeHGlobal(data);Marshal.FreeHGlobal(list.Items);
        }
    }
}

internal static class SensorConnection {
    static string InstalledPath(){
        foreach(var folder in new[]{Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.ProgramFiles}){
            string file=Path.Combine(Environment.GetFolderPath(folder),"MSI Afterburner","MSIAfterburner.exe");
            if(File.Exists(file))return file;
        }
        foreach(var view in new[]{RegistryView.Registry32,RegistryView.Registry64}){
            using(var root=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,view))
            using(var entry=root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Afterburner")){
                if(entry==null)continue;
                string dir=Convert.ToString(entry.GetValue("InstallLocation")).Trim('"');
                if(string.IsNullOrEmpty(dir)){
                    string uninstall=Convert.ToString(entry.GetValue("UninstallString")).Trim('"');
                    if(!Path.IsPathRooted(uninstall)||!File.Exists(uninstall))continue;
                    dir=Path.GetDirectoryName(uninstall);
                }
                string exe=Path.Combine(dir,"MSIAfterburner.exe");
                if(Path.IsPathRooted(exe)&&File.Exists(exe))return exe;
            }
        }
        return null;
    }
    // Use only the vendor's existing startup task, with its installed executable and startup switches.
    static bool RunInstalledTask(string exe){
        dynamic service=null,folder=null,task=null,definition=null,actions=null,action=null,running=null;
        try{
            service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));service.Connect();
            folder=service.GetFolder(@"\");task=folder.GetTask("MSIAfterburner");
            if(!(bool)task.Enabled)return false;
            definition=task.Definition;actions=definition.Actions;
            if((int)actions.Count!=1)return false;
            action=actions.Item(1);if((int)action.Type!=0)return false;
            string path=Environment.ExpandEnvironmentVariables((string)action.Path).Trim('"');
            string args=((string)action.Arguments??"").Trim().ToLowerInvariant();
            if(!string.Equals(Path.GetFullPath(path),Path.GetFullPath(exe),StringComparison.OrdinalIgnoreCase) ||
                !(args==""||args=="/s"||args=="-s"||args=="-m"||args=="/m"))return false;
            running=task.Run(null);return true;
        }catch{return false;}
        finally{
            foreach(object o in new object[]{running,action,actions,definition,task,folder,service})if(o!=null&&Marshal.IsComObject(o))Marshal.ReleaseComObject(o);
        }
    }
    internal static string Connect(bool manual){
        try{
            string exe=InstalledPath();
            if(exe==null)return "未找到 MSI Afterburner。CPU 温度需连接已安装的传感器。";
            using(var own=Process.GetCurrentProcess()){
                var instances=Process.GetProcessesByName("MSIAfterburner");
                try{if(instances.Any(p=>p.SessionId==own.SessionId))return "Afterburner 已运行。若温度缺失，请在其硬件监控页勾选对应温度。";}
                finally{foreach(var p in instances)p.Dispose();}
            }
            if(RunInstalledTask(exe))return "已启动 MSI Afterburner，等待读数…";
            if(!manual)return "请点“连接温度源”，启动本机 MSI Afterburner。";
            using(Process.Start(new ProcessStartInfo(exe,"-m"){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(exe)})){}
            return "已启动 MSI Afterburner，等待读数…";
        }catch(System.ComponentModel.Win32Exception e){return e.NativeErrorCode==1223?"已取消启动温度源。":"启动失败，请打开 MSI Afterburner 后重试。";}
        catch{return "未能连接温度源，请打开 MSI Afterburner 后重试。";}
    }
}
}
