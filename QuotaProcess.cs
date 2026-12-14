using System;
using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace DeskMeter {
// Only unattended account reads use this desktop. Interactive login and plan
// setup stay on the user's desktop. The monitor never switches the input desktop.
internal sealed class QuotaProcess : IDisposable {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Startup {
        internal int Size;
        internal IntPtr Reserved;
        internal string Desktop;
        internal IntPtr Title;
        internal int X,Y,Width,Height,Columns,Rows,Fill,Flags;
        internal short Show,ReservedSize;
        internal IntPtr ReservedData,Input,Output,Error,Attributes;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInfo {internal IntPtr Process,Thread;internal int Pid,Tid;}
    [StructLayout(LayoutKind.Sequential)]
    struct Security {internal int Size;internal IntPtr Descriptor;internal int Inherit;}
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr CreateDesktop(string name,IntPtr device,IntPtr mode,int flags,int access,IntPtr security);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFile(string name,uint access,int share,ref Security security,int disposition,int flags,IntPtr template);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool InitializeProcThreadAttributeList(IntPtr list,int count,int flags,ref IntPtr size);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool UpdateProcThreadAttribute(IntPtr list,int flags,IntPtr attribute,IntPtr value,IntPtr size,IntPtr previous,IntPtr returned);
    [DllImport("kernel32.dll")]static extern void DeleteProcThreadAttributeList(IntPtr list);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateProcess(string application,StringBuilder command,IntPtr processSecurity,IntPtr threadSecurity,bool inherit,
        uint flags,IntPtr environment,string directory,ref Startup startup,out ProcessInfo info);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")]static extern uint WaitForSingleObject(SafeFileHandle process,uint ms);
    [DllImport("kernel32.dll")]static extern bool TerminateProcess(SafeFileHandle process,uint code);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern SafeFileHandle CreateJobObject(IntPtr security,string name);
    [DllImport("kernel32.dll")]static extern bool AssignProcessToJobObject(SafeFileHandle job,SafeFileHandle process);
    [DllImport("kernel32.dll")]static extern bool TerminateJobObject(SafeFileHandle job,uint code);
    [DllImport("kernel32.dll",SetLastError=true)]static extern uint ResumeThread(IntPtr thread);

    static readonly object desktopLock=new object();
    static readonly string desktopName="DeskPulseQuota-"+Guid.NewGuid().ToString("N");
    // A single, non-inheritable desktop handle for the lifetime of the monitor.
    static IntPtr desktop;
    static void EnsureDesktop(){
        lock(desktopLock){
            if(desktop!=IntPtr.Zero)return;
            desktop=CreateDesktop(desktopName,IntPtr.Zero,IntPtr.Zero,0,2,IntPtr.Zero);
            if(desktop==IntPtr.Zero)throw new Win32Exception();
        }
    }
    readonly object processLock=new object();
    SafeFileHandle process,job;
    Timer timeout;
    internal StreamWriter StandardInput {get;private set;}
    internal StreamReader StandardOutput {get;private set;}

    internal QuotaProcess(string path,string args){
        EnsureDesktop();
        AnonymousPipeServerStream input=null,output=null;
        try{
            input=new AnonymousPipeServerStream(PipeDirection.Out,HandleInheritability.Inheritable);
            output=new AnonymousPipeServerStream(PipeDirection.In,HandleInheritability.Inheritable);
            var security=new Security{Size=Marshal.SizeOf(typeof(Security)),Inherit=1};
            using(var errors=CreateFile("NUL",0x40000000,3,ref security,3,0,IntPtr.Zero)){
                if(errors.IsInvalid)throw new Win32Exception();
                Launch(path,args,input.ClientSafePipeHandle.DangerousGetHandle(),output.ClientSafePipeHandle.DangerousGetHandle(),errors.DangerousGetHandle());
            }
            input.DisposeLocalCopyOfClientHandle();output.DisposeLocalCopyOfClientHandle();
            StandardInput=new StreamWriter(input,new UTF8Encoding(false)){AutoFlush=true};input=null;
            StandardOutput=new StreamReader(output,Encoding.UTF8);output=null;
            timeout=new Timer(delegate{lock(processLock){Stop();}},null,30000,Timeout.Infinite);
        }catch{
            if(input!=null)input.Dispose();if(output!=null)output.Dispose();
            Dispose();throw;
        }
    }
    void Launch(string path,string args,IntPtr input,IntPtr output,IntPtr error){
        // Limit handle inheritance to our three streams; Codex and agy poll concurrently.
        IntPtr bytes=IntPtr.Zero;
        InitializeProcThreadAttributeList(IntPtr.Zero,1,0,ref bytes);
        if(bytes==IntPtr.Zero)throw new Win32Exception();
        IntPtr list=Marshal.AllocHGlobal(bytes),handles=IntPtr.Zero;
        bool initialized=false;
        try{
            initialized=InitializeProcThreadAttributeList(list,1,0,ref bytes);
            if(!initialized)throw new Win32Exception();
            handles=Marshal.AllocHGlobal(IntPtr.Size*3);
            Marshal.Copy(new[]{input,output,error},0,handles,3);
            if(!UpdateProcThreadAttribute(list,0,(IntPtr)0x20002,handles,(IntPtr)(3*IntPtr.Size),IntPtr.Zero,IntPtr.Zero))throw new Win32Exception();
            var start=new Startup{Size=Marshal.SizeOf(typeof(Startup)),Desktop=desktopName,Flags=0x101,
                Input=input,Output=output,Error=error,Attributes=list};
            ProcessInfo info;
            const uint extendedStartup=0x80000,noWindow=0x8000000,suspended=4;
            if(!CreateProcess(path,new StringBuilder("\""+path+"\" "+args),IntPtr.Zero,IntPtr.Zero,true,
                extendedStartup|noWindow|suspended,IntPtr.Zero,Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),ref start,out info))
                throw new Win32Exception();
            process=new SafeFileHandle(info.Process,true);
            try{
                job=CreateJobObject(IntPtr.Zero,null);
                if(job.IsInvalid||!AssignProcessToJobObject(job,process)){job.Dispose();job=null;}
                if(ResumeThread(info.Thread)==uint.MaxValue)throw new Win32Exception();
            }finally{CloseHandle(info.Thread);}
        }finally{
            if(initialized)DeleteProcThreadAttributeList(list);
            Marshal.FreeHGlobal(handles);Marshal.FreeHGlobal(list);
        }
    }
    void Stop(){
        if(process==null)return;
        if(job!=null)TerminateJobObject(job,1);
        else if(WaitForSingleObject(process,0)!=0)TerminateProcess(process,1);
    }
    public void Dispose(){
        if(timeout!=null)timeout.Dispose();
        if(StandardInput!=null)try{StandardInput.Dispose();}catch(IOException){}
        lock(processLock){
            if(process!=null){
                if(WaitForSingleObject(process,1200)!=0)Stop();
                process.Dispose();process=null;
                if(job!=null){job.Dispose();job=null;}
            }
        }
        if(StandardOutput!=null)StandardOutput.Dispose();
    }
}
}
