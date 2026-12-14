using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

namespace DeskMeter {
// Read-only views of the MSI Afterburner and RTSS public SDK mappings.
internal sealed class Telemetry {
    internal string CpuTemp="—", GpuTemp="—", Fps="—";
    internal string CpuSource,GpuSource;

    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    static void ReadMapping(string name,Action<MemoryMappedViewAccessor> read) {
        try {
            using(var file=MemoryMappedFile.OpenExisting(name,MemoryMappedFileRights.Read))
            using(var view=file.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read))read(view);
        } catch(FileNotFoundException) {} catch(UnauthorizedAccessException) {} catch(IOException) {}
    }
    static bool Layout(MemoryMappedViewAccessor view,uint signature,long offset,long stride,int count,int minStride) {
        return view.ReadUInt32(0)==signature && view.ReadUInt32(4)>>16==2 &&
            offset>=20 && stride>=minStride && count>=0 && count<=4096 &&
            offset+count*stride<=view.Capacity;
    }
    internal static Telemetry Read() {
        uint pid;
        IntPtr window=FullScreen.GetForegroundWindow();
        bool full=FullScreen.IsApplication(window);
        if(full)GetWindowThreadProcessId(window,out pid);else pid=0;
        var metrics=Read(pid);
        if(!full || window!=FullScreen.GetForegroundWindow())metrics.Fps=null;
        return metrics;
    }
    internal static Telemetry Read(uint pid) {
        var metrics=new Telemetry();
        ReadMapping("MAHMSharedMemory",metrics.Temperatures);
        if(metrics.GpuSource==null){
            string driver=DisplayTemperature.Read();
            if(driver!=null){metrics.GpuTemp=driver;metrics.GpuSource="Windows 显卡驱动";}
        }
        if(pid!=0)ReadMapping("RTSSSharedMemoryV2",view=>metrics.Frames(view,pid));
        return metrics;
    }
    void Temperatures(MemoryMappedViewAccessor v) {
        if(v.Capacity<32)return;
        int offset=v.ReadInt32(8),count=v.ReadInt32(12),stride=v.ReadInt32(16);
        if(!Layout(v,0x4d41484d,offset,stride,count,1324))return;
        // time_t is a 32-bit Unix timestamp even in the 64-bit client.
        long age=DateTimeOffset.UtcNow.ToUnixTimeSeconds()-v.ReadUInt32(20);
        if(age< -5 || age>15)return;
        float cpu=float.MinValue,gpu=float.MinValue;
        for(int i=0;i<count;i++){
            long entry=offset+(long)i*stride;
            uint kind=v.ReadUInt32(entry+1320);
            if(kind!=0 && kind!=0x80)continue;
            float value=v.ReadSingle(entry+1300);
            if(!(value> -40 && value<160))continue;
            if(kind==0)gpu=Math.Max(gpu,value);else cpu=Math.Max(cpu,value);
        }
        if(cpu!=float.MinValue){CpuTemp=cpu.ToString("0")+"°C";CpuSource="MSI Afterburner";}
        if(gpu!=float.MinValue){GpuTemp=gpu.ToString("0")+"°C";GpuSource="MSI Afterburner";}
    }
    void Frames(MemoryMappedViewAccessor v,uint pid) {
        if(v.Capacity<20)return;
        int stride=v.ReadInt32(8),offset=v.ReadInt32(12),count=v.ReadInt32(16);
        if(!Layout(v,0x52545353,offset,stride,count,284))return;
        for(int i=0;i<count;i++) {
            long entry=offset+(long)i*stride;
            if(v.ReadUInt32(entry)!=pid)continue;
            uint start=v.ReadUInt32(entry+268),end=v.ReadUInt32(entry+272),n=v.ReadUInt32(entry+276);
            uint elapsed=unchecked(end-start),age=unchecked((uint)Environment.TickCount-end);
            if(start==0 || elapsed==0 || elapsed>10000 || age>3000 || v.ReadUInt32(entry)!=pid)return;
            double fps=n*1000.0/elapsed;
            if(fps>=0 && fps<10000)Fps=fps.ToString("0");
            return;
        }
    }
}
}
