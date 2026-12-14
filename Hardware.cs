using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DeskMeter {
internal sealed class Hardware : IDisposable {
    [DllImport("kernel32")] static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
    [StructLayout(LayoutKind.Sequential)] struct Memory {
        internal uint Length, Load;
        internal ulong Total, Available, PageTotal, PageAvail, VirtualTotal, VirtualAvail, Extended;
    }
    [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx(ref Memory memory);
    [DllImport("kernel32", CharSet=CharSet.Unicode)] static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr sec,uint mode,uint flags,IntPtr template);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct Disk {
        internal long Read, Written, ReadTime, WriteTime, Idle;
        internal uint Reads,Writes,Queue,Splits;
        internal long Query;
        internal uint Device;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=8)] internal string Manager;
    }
    [DllImport("kernel32")] static extern bool DeviceIoControl(SafeFileHandle device,uint code,IntPtr input,int inputSize,out Disk info,int size,out int read,IntPtr overlap);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)] static extern uint PdhOpenQuery(string source,IntPtr user,out IntPtr query);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)] static extern uint PdhAddEnglishCounter(IntPtr query,string path,IntPtr user,out IntPtr counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)] static extern uint PdhGetFormattedCounterArray(IntPtr counter,uint format,ref uint size,out uint count,IntPtr items);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr handle);
    [StructLayout(LayoutKind.Sequential)] struct Value { internal uint Status; internal double Number; }
    [StructLayout(LayoutKind.Sequential)] struct Item { internal IntPtr Name; internal Value Value; }

    IntPtr gpuQuery, gpuCounter;
    long lastTotal,lastIdle,lastTick;
    Disk lastDisk;
    bool hasDisk;
    readonly string root=Path.GetPathRoot(Environment.SystemDirectory);
    Dictionary<string,long[]> previousNet=new Dictionary<string,long[]>();
    long retryGpu;
    internal static string Percent(double n) { return Math.Max(0,Math.Min(100,n)).ToString("0")+"%"; }
    static string Speed(double bytes) {
        if(bytes>=1048576) return (bytes/1048576).ToString("0.0")+" MiB/s";
        return (bytes/1024).ToString("0")+" KiB/s";
    }
    string GPU() {
        if(gpuQuery==IntPtr.Zero) {
            if(Stopwatch.GetTimestamp()<retryGpu) return "驱动未提供";
            retryGpu=Stopwatch.GetTimestamp()+Stopwatch.Frequency*60;
            if(PdhOpenQuery(null,IntPtr.Zero,out gpuQuery)!=0) return "驱动未提供";
            if(PdhAddEnglishCounter(gpuQuery,@"\GPU Engine(*)\Utilization Percentage",IntPtr.Zero,out gpuCounter)!=0) {
                Dispose(); return "驱动未提供";
            }
            PdhCollectQueryData(gpuQuery); return "采样中";
        }
        uint size=0,count=0;
        if(PdhCollectQueryData(gpuQuery)!=0) return "暂不可用";
        uint result=PdhGetFormattedCounterArray(gpuCounter,0x200,ref size,out count,IntPtr.Zero);
        if(result!=0x800007D2 || size==0 || size>16777216) return "暂无引擎数据";
        IntPtr buf=Marshal.AllocHGlobal((int)size);
        try {
            if(PdhGetFormattedCounterArray(gpuCounter,0x200,ref size,out count,buf)!=0) return "采样中";
            var engines=new Dictionary<string,double>();
            int stride=Marshal.SizeOf(typeof(Item));
            for(int i=0;i<count;i++) {
                var item=(Item)Marshal.PtrToStructure(IntPtr.Add(buf,i*stride),typeof(Item));
                if(item.Value.Status>1) continue;
                string id=Marshal.PtrToStringUni(item.Name);
                int start=id.IndexOf("luid_",StringComparison.OrdinalIgnoreCase);
                if(start<0) continue;
                string engine=id.Substring(start).Split('#')[0];
                double value; engines.TryGetValue(engine,out value); engines[engine]=value+item.Value.Number;
            }
            if(engines.Count==0) return "暂无引擎数据";
            double peak=0; foreach(double n in engines.Values) peak=Math.Max(peak,n);
            return Percent(peak);
        } finally { Marshal.FreeHGlobal(buf); }
    }
    string Network(double elapsed) {
        var next=new Dictionary<string,long[]>(); long rx=0,tx=0; bool matched=false; double peakLink=-1;
        foreach(var adapter in NetworkInterface.GetAllNetworkInterfaces()) {
            if(adapter.OperationalStatus!=OperationalStatus.Up || adapter.NetworkInterfaceType==NetworkInterfaceType.Loopback || adapter.NetworkInterfaceType==NetworkInterfaceType.Tunnel) continue;
            try {
                var stats=adapter.GetIPStatistics();
                long[] now={stats.BytesReceived,stats.BytesSent},prev;
                if(previousNet.TryGetValue(adapter.Id,out prev)) {
                    long down=Math.Max(0,now[0]-prev[0]),up=Math.Max(0,now[1]-prev[1]);
                    rx+=down; tx+=up; matched=true;
                    if(adapter.Speed>0 && elapsed>0)peakLink=Math.Max(peakLink,800.0*Math.Max(down,up)/elapsed/adapter.Speed);
                }
                next[adapter.Id]=now;
            } catch(NetworkInformationException) {}
        }
        previousNet=next;
        if(next.Count==0) return "未连接";
        if(!matched || elapsed<=0) return "采样中";
        return "↓ "+Speed(rx/elapsed)+"    ↑ "+Speed(tx/elapsed)+(peakLink<0?"":"    "+Percent(peakLink));
    }
    string DiskText() {
        var drive=new DriveInfo(root);
        string storage=root.TrimEnd('\\')+" 已用 "+Percent(100.0*(drive.TotalSize-drive.TotalFreeSpace)/drive.TotalSize);
        using(var handle=CreateFile(@"\\.\"+root.TrimEnd('\\'),0,3,IntPtr.Zero,3,0,IntPtr.Zero)) {
            Disk disk; int bytes;
            if(handle.IsInvalid || !DeviceIoControl(handle,0x70020,IntPtr.Zero,0,out disk,Marshal.SizeOf(typeof(Disk)),out bytes,IntPtr.Zero)) {
                hasDisk=false; return storage+" · 活动率不可用";
            }
            string busy="采样中";
            if(hasDisk && disk.Query>lastDisk.Query && disk.Idle>=lastDisk.Idle)
                busy=Percent(100*(1.0-(disk.Idle-lastDisk.Idle)/(double)(disk.Query-lastDisk.Query)));
            lastDisk=disk; hasDisk=true;
            return "活动 "+busy+"    "+storage;
        }
    }
    internal string[] Read() {
        long tick=Stopwatch.GetTimestamp(),idle,kernel,user;
        string cpu="采样中";
        if(GetSystemTimes(out idle,out kernel,out user)) {
            long total=kernel+user;
            if(lastTotal!=0 && total>lastTotal) cpu=Percent(100*(1.0-(idle-lastIdle)/(double)(total-lastTotal)));
            lastTotal=total; lastIdle=idle;
        } else cpu="暂不可用";
        var mem=new Memory(); mem.Length=(uint)Marshal.SizeOf(typeof(Memory));
        string memory=GlobalMemoryStatusEx(ref mem)?mem.Load+"%    "+((mem.Total-mem.Available)/1073741824.0).ToString("0.0")+" / "+(mem.Total/1073741824.0).ToString("0.#")+" GiB":"暂不可用";
        string gpu,net,disk;
        try {gpu=GPU();} catch {gpu="计数器不可用";}
        try {net=Network((tick-lastTick)/(double)Stopwatch.Frequency);} catch {net="采样失败";}
        try {disk=DiskText();} catch {disk="采样失败";}
        lastTick=tick;
        var sensors=Telemetry.Read();LastSensors=sensors;
        return new string[]{cpu,memory,gpu,net,disk,sensors.CpuTemp,sensors.GpuTemp,sensors.Fps};
    }
    internal Telemetry LastSensors {get;private set;}
    public void Dispose() { if(gpuQuery!=IntPtr.Zero) PdhCloseQuery(gpuQuery); gpuQuery=IntPtr.Zero; }
}
}
