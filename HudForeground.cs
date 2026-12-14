using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DeskMeter {
internal sealed class HudForeground : IDisposable {
    [StructLayout(LayoutKind.Sequential)]struct Rect {internal int Left,Top,Right,Bottom;}
    delegate void WindowEvent(IntPtr hook,uint kind,IntPtr window,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")]static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,WindowEvent callback,uint pid,uint thread,uint flags);
    [DllImport("user32.dll")]static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr window,uint command);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")]static extern int GetWindowLong(IntPtr window,int index);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr window,int command);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr window,out Rect rect);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int w,int h,uint flags);
    [DllImport("dwmapi.dll")]static extern int DwmGetWindowAttribute(IntPtr window,uint attr,out int value,int bytes);
    [DllImport("shell32.dll")]static extern int SHQueryUserNotificationState(out int state);
    readonly MeterPanel panel;
    readonly Preferences prefs;
    readonly ContextMenuStrip menu;
    readonly WindowEvent handler;
    readonly GameOsd game=new GameOsd();
    readonly GameTexture texture=new GameTexture();
    readonly Timer timer=new Timer{Interval=350};
    readonly uint ownPid;
    IntPtr hook;
    bool queued,closed;
    internal HudForeground(MeterPanel panel,Preferences prefs,ContextMenuStrip menu){
        this.panel=panel;this.prefs=prefs;this.menu=menu;
        GetWindowThreadProcessId(panel.Handle,out ownPid);
        handler=OnForeground;
        // Out-of-context notifications are delivered to this UI thread by Windows.
        hook=SetWinEventHook(3,3,IntPtr.Zero,handler,0,0,0);
        panel.VisibleChanged+=Changed;menu.Closed+=MenuClosed;
        timer.Tick+=delegate{Refresh();};timer.Start();
        Refresh();
    }
    void Changed(object sender,EventArgs e){Refresh();}
    void MenuClosed(object sender,ToolStripDropDownClosedEventArgs e){Queue();}
    void OnForeground(IntPtr h,uint type,IntPtr window,int obj,int child,uint thread,uint time){Queue();}
    void Queue(){
        if(closed||queued||!panel.IsHandleCreated)return;
        queued=true;panel.BeginInvoke((MethodInvoker)delegate{queued=false;if(!closed)Refresh();});
    }
    bool Covered(){
        if((GetWindowLong(panel.Handle,-20)&8)==0)return true;
        Rectangle bounds=panel.Bounds;
        // Walk only windows above this HUD. A newly raised topmost window can cover a form whose TopMost property is still true.
        int visited=0;
        for(IntPtr w=GetWindow(panel.Handle,3);w!=IntPtr.Zero&&visited++<512;w=GetWindow(w,3)){
            Rect r;int cloaked;
            if(!IsWindowVisible(w)||IsIconic(w)||!GetWindowRect(w,out r)||
                !bounds.IntersectsWith(Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom)))continue;
            if(DwmGetWindowAttribute(w,14,out cloaked,4)==0 && cloaked!=0)continue;
            uint pid;GetWindowThreadProcessId(w,out pid);
            if(pid==ownPid)continue;
            return true;
        }
        return false;
    }
    internal void Refresh(){
        if(closed||panel.IsDisposed||!panel.IsHandleCreated)return;
        if(panel.TopMost!=prefs.AlwaysOnTop)panel.TopMost=prefs.AlwaysOnTop;
        int cloaked;
        if(!prefs.AlwaysOnTop||!panel.Visible||prefs.Hidden||menu.Visible||
            DwmGetWindowAttribute(panel.Handle,14,out cloaked,4)==0&&cloaked!=0){
            EndGame();return;
        }
        if(IsIconic(panel.Handle))ShowWindow(panel.Handle,4);
        if(Covered())SetWindowPos(panel.Handle,new IntPtr(-1),0,0,0,0,0x0001|0x0002|0x0010|0x0200);
        IntPtr fg=FullScreen.GetForegroundWindow();uint pid;
        GetWindowThreadProcessId(fg,out pid);
        if(pid==0||pid==ownPid||!FullScreen.IsApplication(fg)){EndGame();return;}
        Rectangle screen=Screen.FromHandle(fg).Bounds;
        int state;
        if(!screen.IntersectsWith(panel.Bounds)||SHQueryUserNotificationState(out state)!=0||state!=3){EndGame();return;}
        int zoom=GameOsd.WindowZoom(pid);
        if(zoom==0){EndGame();return;}
        Point center=new Point(panel.Left+panel.Width/2,panel.Top+panel.Height/2);
        int col=Math.Max(0,Math.Min(2,(center.X-screen.Left)*3/screen.Width));
        int row=Math.Max(0,Math.Min(2,(center.Y-screen.Top)*3/screen.Height));
        string[] lines=panel.OverlayLines();
        game.Update(pid,texture.Format(panel,lines,screen,zoom)??GameOsd.Format(lines,row*3+col,prefs.Hud.Rgb));
    }
    void EndGame(){game.Clear();texture.Clear();}
    public void Dispose(){
        closed=true;timer.Stop();timer.Dispose();panel.VisibleChanged-=Changed;menu.Closed-=MenuClosed;
        if(hook!=IntPtr.Zero){UnhookWinEvent(hook);hook=IntPtr.Zero;}
        game.Dispose();texture.Clear();GC.KeepAlive(handler);
    }
}
}
