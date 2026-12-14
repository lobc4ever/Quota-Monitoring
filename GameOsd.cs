using System;
using System.IO;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Text;
using System.Threading;

namespace DeskMeter {
// An RTSS SDK OSD client. Slot zero belongs to the primary monitoring client.
internal sealed class GameOsd : IDisposable {
    const string MapName="RTSSSharedMemoryV2";
    readonly byte[] owner;
    bool mayOwn=true;
    internal GameOsd(string ownerName="DeskPulseMonitor.OSD"){owner=Encoding.ASCII.GetBytes(ownerName+"\0");}
    internal static string Format(string[] lines,int anchor,int rgb){
        if(lines.Length==0)return null;
        string plain=string.Join("\n",lines.Select(s=>s.Replace('<','＜').Replace('>','＞').Replace('\0',' ').Replace('\r',' ').Replace('\n',' ')));
        return "<P"+anchor+"><L0><C="+(rgb&0xffffff).ToString("X6")+">"+plain+"<C>";
    }
    internal void Update(uint pid,string text){
        if(string.IsNullOrEmpty(text)||pid==0){Clear();return;}
        Change(pid,text);
    }
    internal void Clear(){if(mayOwn)Change(0,null);}
    internal static int WindowZoom(uint pid){
        try{
            using(var map=MemoryMappedFile.OpenExisting(MapName,MemoryMappedFileRights.Read))
            using(var v=map.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read)){
                if(v.Capacity<40||v.ReadUInt32(0)!=0x52545353||v.ReadUInt32(4)>>16!=2)return 0;
                long entry=RecentApp(v,pid);
                return entry<0?0:v.ReadUInt32(8)<328?1:(int)Math.Max(1,Math.Min(16,v.ReadUInt32(entry+324)));
            }
        }catch(FileNotFoundException){}catch(UnauthorizedAccessException){}catch(IOException){}
        return 0;
    }
    void Change(uint pid,string text){
        try{
            using(var map=MemoryMappedFile.OpenExisting(MapName,MemoryMappedFileRights.ReadWrite))
            using(var view=map.CreateViewAccessor(0,0,MemoryMappedFileAccess.ReadWrite))Write(view,pid,text);
        }catch(FileNotFoundException){mayOwn=false;}catch(UnauthorizedAccessException){}catch(IOException){}
    }
    static long RecentApp(MemoryMappedViewAccessor v,uint pid){
        long step=v.ReadUInt32(8),offset=v.ReadUInt32(12),n=v.ReadUInt32(16);
        if(step<284||n>4096||offset<40||offset+n*step>v.Capacity)return -1;
        for(int i=0;i<n;i++){
            long a=offset+i*step;
            if(v.ReadUInt32(a)!=pid)continue;
            uint end=v.ReadUInt32(a+272);
            if(end!=0 && unchecked((uint)Environment.TickCount-end)<=3000 && v.ReadUInt32(a+276)>0)return a;
        }
        return -1;
    }
    static bool Equal(MemoryMappedViewAccessor v,long at,byte[] bytes){
        for(int i=0;i<bytes.Length;i++)if(v.ReadByte(at+i)!=bytes[i])return false;
        return true;
    }
    internal unsafe void Write(MemoryMappedViewAccessor v,uint pid,string text){
        if(v.Capacity<40||v.ReadUInt32(0)!=0x52545353)return;
        uint ver=v.ReadUInt32(4);
        if(ver<0x2000e||ver>>16!=2)return;
        long step=v.ReadUInt32(20),offset=v.ReadUInt32(24),count=v.ReadUInt32(28);
        if(step<4608||count<2||count>256||offset<40||offset+count*step>v.Capacity)return;
        bool extended=ver>=0x20014 && step>=266752+32768;
        int textOffset=extended?266752:512;
        bool publish=text!=null && pid!=0 && RecentApp(v,pid)>=0;
        byte[] payload=null;
        if(publish){
            char[] chars=text.ToCharArray();payload=new byte[extended?32768:4096];int used,outCount;bool complete;
            Encoding.Default.GetEncoder().Convert(chars,0,chars.Length,payload,0,payload.Length-1,true,out used,out outCount,out complete);
            Array.Resize(ref payload,outCount+1);
        }
        byte* pointer=null;v.SafeMemoryMappedViewHandle.AcquirePointer(ref pointer);
        try{
            byte* p=pointer+v.PointerOffset;
            if(Interlocked.CompareExchange(ref *(int*)(p+36),1,0)!=0)return;
            try{
                long owned=-1,empty=-1;
                for(int i=1;i<count;i++){
                    long pos=offset+i*step;
                    byte first=v.ReadByte(pos+256);
                    if(first==0 && empty<0)empty=pos;
                    if(first==owner[0] && Equal(v,pos+256,owner)){owned=pos;break;}
                }
                if(!publish){
                    if(owned>=0){
                        v.Write(owned+textOffset,(byte)0);v.Write(owned+512,(byte)0);v.Write(owned,(byte)0);v.Write(owned+256,(byte)0);
                        Interlocked.Increment(ref *(int*)(p+32));
                    }
                    mayOwn=false;return;
                }
                long slot=owned>=0?owned:empty;
                if(slot<0){mayOwn=false;return;}
                if(owned<0){
                    // Reset optional payload fields of our newly claimed slot only.
                    v.Write(slot,(byte)0);
                    v.Write(slot+512,(byte)0);
                    v.WriteArray(slot+256,owner,0,owner.Length);
                }
                mayOwn=true;
                if(owned>=0 && Equal(v,slot+textOffset,payload))return;
                v.WriteArray(slot+textOffset,payload,0,payload.Length);
                Interlocked.Increment(ref *(int*)(p+32));
            }finally{Interlocked.Exchange(ref *(int*)(p+36),0);}
        }finally{v.SafeMemoryMappedViewHandle.ReleasePointer();}
    }
    public void Dispose(){
        for(int i=0;i<8&&mayOwn;i++){Clear();if(mayOwn)Thread.Sleep(2);}
    }
}

// RTSS's built-in font can omit localized names. Send the desktop drawing as an
// SDK image layer so that custom names, transparency and typography survive.
internal sealed class GameTexture {
    readonly string dir=Path.Combine(Preferences.Dir,"OSD");
    readonly string prefix="hud"+Process.GetCurrentProcess().Id.ToString("x")+"-";
    readonly string[] files=new string[3];
    Uri rtssDirectory;
    string lastKey,relative;
    int next;
    static Uri FindServer(){
        foreach(var p in Process.GetProcessesByName("RTSS"))using(p){
            try{return new Uri(Path.GetDirectoryName(p.MainModule.FileName)+Path.DirectorySeparatorChar);}
            catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
        }
        return new Uri(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"RivaTuner Statistics Server")+Path.DirectorySeparatorChar);
    }
    static int TextureSize(int size){
        int n=1;while(n<size)n*=2;return n;
    }
    internal string Format(MeterPanel panel,string[] lines,Rectangle screen,int zoom){
        if(lines.Length==0)return null;
        int width=panel.ClientSize.Width,height=panel.ClientSize.Height;
        if(width<1||height<1||width>4096||height>4096)return null;
        string key=string.Join("\n",lines)+"\0"+width+","+height+","+panel.AppearanceVersion+","+(panel.FullPanel?DateTime.Now.ToString("HHmmss"):"");
        try{
            if(key!=lastKey){
                if(rtssDirectory==null)rtssDirectory=FindServer();
                Directory.CreateDirectory(dir);
                string path=Path.Combine(dir,prefix+next+".png");
                Uri uri=rtssDirectory.MakeRelativeUri(new Uri(path));
                if(uri.IsAbsoluteUri)return null;
                string name=Uri.UnescapeDataString(uri.ToString()).Replace('/','\\');
                if(name.IndexOfAny(new[]{'\"','<','>'})>=0 || Encoding.Default.GetString(Encoding.Default.GetBytes(name))!=name)return null;
                files[next]=path;
                using(var bmp=new Bitmap(TextureSize(width),TextureSize(height),PixelFormat.Format32bppArgb)){
                    using(var g=Graphics.FromImage(bmp)){
                        g.Clear(Color.Transparent);
                        g.SetClip(new Rectangle(0,0,width,height));
                        using(var b=new SolidBrush(panel.BackColor))g.FillRectangle(b,0,0,width,height);
                        panel.DrawPanel(g);
                    }
                    if(!panel.FullPanel)bmp.MakeTransparent(panel.BackColor);
                    if(!File.Exists(path)){
                        using(File.Create(path)){}
                        File.SetAttributes(path,FileAttributes.Temporary);
                    }
                    using(var file=new FileStream(path,FileMode.Create,FileAccess.Write,FileShare.Read))bmp.Save(file,ImageFormat.Png);
                }
                next=(next+1)%files.Length;relative=name;lastKey=key;
            }
            int x=Math.Max(0,panel.Left-screen.Left)/zoom,y=Math.Max(0,panel.Top-screen.Top)/zoom;
            return "<LI=\""+relative+"\"><P="+x+","+y+"><L0><C=FFFFFF><I="+Math.Max(1,(width+zoom/2)/zoom)+","+Math.Max(1,(height+zoom/2)/zoom)+",0,0,"+width+","+height+">";
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}
        catch(System.Runtime.InteropServices.ExternalException){}
        return null;
    }
    internal void Clear(){
        for(int i=0;i<files.Length;i++)if(files[i]!=null){
            try{File.Delete(files[i]);files[i]=null;}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        lastKey=null;
    }
}
}
