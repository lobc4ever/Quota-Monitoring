using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace DeskMeter {
internal static class FullScreen {
    [StructLayout(LayoutKind.Sequential)] struct Rect {internal int Left,Top,Right,Bottom;}
    [DllImport("user32")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern IntPtr GetShellWindow();
    [DllImport("user32")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32")] static extern bool GetClientRect(IntPtr hwnd,out Rect rect);
    [DllImport("user32")] static extern bool ClientToScreen(IntPtr hwnd,ref Point pt);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,StringBuilder name,int length);
    internal static bool IsApplication(IntPtr hwnd){
        if(hwnd==IntPtr.Zero || hwnd==GetShellWindow() || IsIconic(hwnd) || !IsWindowVisible(hwnd))return false;
        Rect client;
        if(!GetClientRect(hwnd,out client))return false;
        Point a=new Point(client.Left,client.Top),b=new Point(client.Right,client.Bottom);
        if(!ClientToScreen(hwnd,ref a)||!ClientToScreen(hwnd,ref b))return false;
        Rectangle monitor=Screen.FromHandle(hwnd).Bounds;
        if(Math.Abs(a.X-monitor.Left)>1 || Math.Abs(a.Y-monitor.Top)>1 ||
           Math.Abs(b.X-monitor.Right)>1 || Math.Abs(b.Y-monitor.Bottom)>1)return false;
        var name=new StringBuilder(128);GetClassName(hwnd,name,name.Capacity);
        switch(name.ToString()){
            case "Progman":case "WorkerW":case "Shell_TrayWnd":case "Shell_SecondaryTrayWnd":
                return false;
            default:return true;
        }
    }
}
}
