using System;
using System.Runtime.InteropServices;
using System.Text;
namespace DeskMeter {
// Restart Manager can identify a session's writer without opening the process or changing the lock.
internal static class FileUsers {
    [StructLayout(LayoutKind.Sequential)]struct Owner{internal int Pid;internal System.Runtime.InteropServices.ComTypes.FILETIME Started;}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct Item {
        internal Owner Owner;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)]internal string App;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)]internal string Service;
        internal uint Type,Status,Session,Restartable;
    }
    [DllImport("rstrtmgr.dll",CharSet=CharSet.Unicode)]static extern int RmStartSession(out uint h,uint flags,StringBuilder key);
    [DllImport("rstrtmgr.dll",CharSet=CharSet.Unicode)]static extern int RmRegisterResources(uint h,uint files,string[] paths,uint apps,IntPtr p,uint services,IntPtr s);
    [DllImport("rstrtmgr.dll")]static extern int RmGetList(uint h,out uint needed,ref uint count,[In,Out]Item[] items,ref uint reboot);
    [DllImport("rstrtmgr.dll")]static extern int RmEndSession(uint h);
    internal static int[] Of(string path){
        uint session;var key=new StringBuilder(33);
        if(RmStartSession(out session,0,key)!=0)return new int[0];
        try{
            if(RmRegisterResources(session,1,new[]{path},0,IntPtr.Zero,0,IntPtr.Zero)!=0)return new int[0];
            uint needed,count=16,reboot=0;var items=new Item[count];
            int rc=RmGetList(session,out needed,ref count,items,ref reboot);
            if(rc==234 && needed<=256){count=needed;items=new Item[count];rc=RmGetList(session,out needed,ref count,items,ref reboot);}
            if(rc!=0)return new int[0];
            var ids=new int[count];for(int i=0;i<count;i++)ids[i]=items[i].Owner.Pid;return ids;
        }finally{RmEndSession(session);}
    }
}
}
