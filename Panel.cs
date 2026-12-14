using System;
using System.Drawing;
using System.Collections.Generic;
using System.Globalization;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace DeskMeter {
internal sealed class MeterPanel : Form {
    internal static readonly string[] Devices={"CPU","内存","GPU","网络","磁盘","FPS"};
    internal static readonly Color Ink=Color.FromArgb(230,237,240), Muted=Color.FromArgb(161,177,183), Accent=Color.FromArgb(116,231,198);
    internal string[] Metrics=Enumerable.Repeat("—",8).ToArray();
    internal Account[] Info=new Account[3];
    internal string[] Harnesses;
    internal void RedrawContent(){using(var g=CreateGraphics())LayoutContent(g);Invalidate();}
    bool locked;
    internal bool Locked {
        get{return locked;}
        set{
            if(locked==value)return;
            locked=value;
            if(locked){
                dragging=false;
                if(Capture)Capture=false;
            }
            UpdateSurface();
            UpdateStyles();
        }
    }
    internal event Action PositionSaved;
    internal event Action More;
    bool dragging;Point offset;
    readonly float[] cpuHistory=new float[22];int cpuCount;
    float scale=1,screenScale=1;
    const int WidthUnit=373, HeightUnit=333;
    internal bool FullPanel {get;private set;}
    bool Dashboard {get{return FullPanel&&hud.Arrangement.Mode!=LayoutMode.Template;}}
    internal bool HasFullscreen {get{return Metrics[7]!=null;}}
    HudOptions hud=new HudOptions();
    string[] lines=new string[0];
    string[] fullWorkingLines=new string[0];
    KeyValuePair<string,string>[] fullDevices=new KeyValuePair<string,string>[0];
    KeyValuePair<int,string>[] fullAccounts=new KeyValuePair<int,string>[0];
    int fullWidth=WidthUnit,deviceLabelWidth=52,accountLabelWidth=92;
    int lineHeight,contentWidth,glyphBox;
    int inkPadding;
    Point[] outlineOffsets=new Point[0];
    Font hudFont;
    readonly Color baseKey=Color.FromArgb(1,2,3);
    Color shadow;
    internal int AppearanceVersion {get;private set;}

    internal void SetAppearance(HudOptions options){
        AppearanceVersion++;
        hud=options;
        var old=hudFont;hudFont=hud.CreateFont(true);if(old!=null)old.Dispose();
        shadow=hud.TextColor.GetBrightness()<0.28f?Color.FromArgb(175,175,175):Color.FromArgb(25,44,31);
        var offsets=new List<Point>();
        if(hud.Outline){
            int r=hud.OutlineWidth;
            for(int y=-r;y<=r;y++)for(int x=-r;x<=r;x++)
                if(x*x+y*y<=r*r && (x!=0||y!=0))offsets.Add(new Point(x,y));
        }
        outlineOffsets=offsets.ToArray();
        UpdateSurface();
    }
    internal void SetMode(bool full) {FullPanel=full;UpdateSurface();}
    void UpdateSurface(){
        var key=new[]{baseKey,Color.FromArgb(3,2,1),Color.FromArgb(2,3,1)}.First(c=>c.ToArgb()!=hud.TextColor.ToArgb()&&c.ToArgb()!=hud.OutlineColor.ToArgb());
        // WS_EX_TRANSPARENT passes input across processes on a layered window.
        // Keep the full panel layered while locked, with its normal opaque background.
        TransparencyKey=FullPanel&&!Locked?Color.Empty:key;
        BackColor=FullPanel?Color.FromArgb(22,31,36):key;
        ApplyScale();Invalidate();
    }
    internal string DeviceValue(int index) {
        if(index==0 || index==2) return Metrics[index]+"    "+Metrics[index==0?5:6];
        return index==5?Metrics[7]:Metrics[index];
    }
    internal string[] CompactLines(){return (string[])lines.Clone();}
    internal KeyValuePair<string,string>[] DeviceRows(){
        var rows=new List<KeyValuePair<string,string>>();
        var readings=new Readings(Metrics);
        for(int i=0;i<Devices.Length-(HasFullscreen?0:1);i++){
            var fields=HudMetric.Devices[i];
            if(fields.Any(f=>hud.Custom(f)!=null)){
                foreach(var field in fields)rows.Add(new KeyValuePair<string,string>(hud.Label(field,field==HudField.DiskUsed?readings.CapacityLabel:HudMetric.ByField[field].Title),readings[field]));
            }else rows.Add(new KeyValuePair<string,string>(Devices[i],DeviceValue(i)));
        }
        return rows.ToArray();
    }
    internal string AccountLabel(int index){return hud.Label(HudMetric.Accounts[index]);}
    internal string AccountSummary(int index){return string.Join(" / ",hud.AccountLines(index,Info[index],true));}
    internal string[] OverlayLines(){
        if(!Dashboard)return CompactLines();
        var rows=fullDevices.Select(p=>p.Key+"  "+p.Value).ToList();
        rows.AddRange(fullAccounts.Select(p=>AccountLabel(p.Key)+"  "+p.Value));
        if(fullWorkingLines.Length>0)rows.Add(hud.Label(HudField.Working)+"  "+string.Join("、",fullWorkingLines));
        return rows.Select(hud.TextStyle.Replace).ToArray();
    }
    internal MeterPanel() {
        Text="桌面脉搏";FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;
        StartPosition=FormStartPosition.Manual;DoubleBuffered=true;BackColor=Color.FromArgb(22,31,36);
        SetStyle(ControlStyles.ResizeRedraw,true);AutoScaleMode=AutoScaleMode.None;
        Metrics[7]=null;SetAppearance(hud);
    }
    protected override void Dispose(bool disposing){if(disposing && hudFont!=null)hudFont.Dispose();base.Dispose(disposing);}
    protected override bool ShowWithoutActivation {get{return true;}}
    protected override CreateParams CreateParams {
        get{
            const int WS_EX_TOOLWINDOW=0x80, WS_EX_NOACTIVATE=0x08000000, WS_EX_TRANSPARENT=0x20;
            var p=base.CreateParams;
            p.ExStyle|=WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE;
            if(Locked)p.ExStyle|=WS_EX_TRANSPARENT;
            return p;
        }
    }
    protected override void WndProc(ref Message m) {
        if(m.Msg==0x0021){m.Result=new IntPtr(3);return;} // WM_MOUSEACTIVATE / MA_NOACTIVATE: allow dragging without taking focus.
        base.WndProc(ref m);
        if(m.Msg==0x02E0 && IsHandleCreated) BeginInvoke((MethodInvoker)ApplyScale);
    }
    void ApplyScale(){
        using(var g=CreateGraphics())LayoutContent(g);
    }
    void LayoutContent(Graphics g){
        screenScale=g.DpiX/96f;scale=screenScale;
        int right=Right;
        Rectangle work=Screen.FromPoint(new Point(right-1,Top)).WorkingArea;
        int width=WidthUnit,height=HeightUnit-(HasFullscreen?0:26);
        if(Dashboard){
            fullDevices=DeviceRows();
            fullAccounts=Enumerable.Range(0,3).Where(i=>hud.Has(HudMetric.Accounts[i]))
                .SelectMany(i=>hud.AccountLines(i,Info[i],true).Select(s=>new KeyValuePair<int,string>(i,s))).ToArray();
            int accountHeight=fullAccounts.Length==0?0:39+28*fullAccounts.Length;
            height=54+26*fullDevices.Length+accountHeight;
            using(var font=new Font("Microsoft YaHei UI",12.5f,GraphicsUnit.Pixel)){
                Func<string,int> extent=s=>(int)Math.Ceiling(g.MeasureString(hud.TextStyle.Replace(s),font).Width)+4;
                deviceLabelWidth=Math.Max(52,fullDevices.Max(p=>extent(p.Key)));
                accountLabelWidth=Math.Max(92,fullAccounts.Select(p=>extent(AccountLabel(p.Key))).DefaultIfEmpty(0).Max());
                int available=Math.Max(1,(int)(work.Width/scale)-6);
                int desired=WidthUnit+Math.Max(deviceLabelWidth-52,accountLabelWidth-92);
                foreach(var account in fullAccounts)desired=Math.Max(desired,36+accountLabelWidth+extent(account.Value));
                if(hud.Has(HudField.Working))desired=Math.Max(desired,32+extent(hud.Label(HudField.Working,"工作中的 Harness")));
                fullWidth=Math.Min(available,desired);
                int columnLimit=Math.Max(1,fullWidth-115);
                deviceLabelWidth=Math.Min(deviceLabelWidth,columnLimit);accountLabelWidth=Math.Min(accountLabelWidth,columnLimit);
                width=fullWidth;
            }
            fullWorkingLines=new string[0];
            if(hud.Has(HudField.Working)){
                var rows=new System.Collections.Generic.List<string>();
                string row="";
                using(var font=new Font("Microsoft YaHei UI",12.5f,GraphicsUnit.Pixel)){
                    foreach(string name in HudOptions.WorkingItems(Harnesses)){
                        string next=row.Length==0?name:row+"、"+name;
                        if(row.Length>0 && g.MeasureString(next,font).Width>fullWidth-32){rows.Add(row);row=name;}
                        else row=next;
                    }
                }
                rows.Add(row);fullWorkingLines=rows.ToArray();height+=28+20*rows.Count;
            }
        }else{
            inkPadding=hud.Outline?(int)Math.Ceiling(hud.OutlineWidth/scale)+1:0;
            int margins=6+2*inkPadding;
            int maxWidth=Math.Max(1,(int)(work.Width/scale)-margins);
            var rows=new System.Collections.Generic.List<string>();
            string gap=new string(' ',hud.Arrangement.ItemSpaces);
            foreach(var group in hud.Groups(Metrics,Info,Harnesses)){
                if(group.Length==0&&hud.Arrangement.Mode==LayoutMode.Template){rows.Add("");continue;}
                string row="";
                foreach(var metric in group.Select(hud.TextStyle.Replace).Where(x=>!string.IsNullOrEmpty(x))){
                    string next=row.Length==0?metric:row+gap+metric;
                    if(row.Length>0 && g.MeasureString(next,hudFont).Width>maxWidth){
                        rows.Add(row);row=metric;
                    }else row=next;
                    if(g.MeasureString(row,hudFont).Width>maxWidth){
                        row=WrapWide(g,row,maxWidth,rows);
                    }
                }
                if(row.Length!=0)rows.Add(row);
            }
            lines=rows.ToArray();
            contentWidth=lines.Length==0?1:Math.Min(maxWidth+margins,margins+(int)Math.Ceiling(lines.Max(x=>g.MeasureString(x,hudFont).Width)));
            glyphBox=2*inkPadding+(int)Math.Ceiling(hudFont.GetHeight(96));
            lineHeight=glyphBox+hud.Arrangement.RowGap;
            width=contentWidth;height=lines.Length==0?1:2+glyphBox+(lines.Length-1)*lineHeight;
        }
        scale=Math.Min(scale,work.Height/(float)height);
        var size=new Size(Math.Max(1,(int)Math.Ceiling(width*scale)),Math.Max(1,(int)Math.Ceiling(height*scale)));
        if(ClientSize!=size){
            ClientSize=size;Left=right-Width;
            if(!dragging)KeepOnScreen();
        }
    }
    string WrapWide(Graphics g,string value,int maxWidth,List<string> rows){
        // Prefer a boundary between quota windows. Split a single reading only
        // when that reading itself exceeds the entire monitor width.
        string separator=hud.TextStyle.Replace(hud.TextStyle.Separator);
        var fields=string.IsNullOrWhiteSpace(separator)?new[]{value}:value.Split(new[]{separator},StringSplitOptions.None);
        string row="";
        foreach(string field in fields){
            string next=row.Length==0?field:row+separator+field;
            if(row.Length>0&&g.MeasureString(next,hudFont).Width>maxWidth){rows.Add(row);row=field;}
            else row=next;
            if(g.MeasureString(row,hudFont).Width<=maxWidth)continue;
            string chunk="";var elements=StringInfo.GetTextElementEnumerator(row);
            while(elements.MoveNext()){
                string part=elements.GetTextElement();
                if(chunk.Length>0&&g.MeasureString(chunk+part,hudFont).Width>maxWidth){rows.Add(chunk);chunk="";}
                chunk+=part;
            }
            row=chunk;
        }
        return row;
    }
    internal void SetMetrics(string[] m) {
        Metrics=m;float n;
        if(float.TryParse(m[0].TrimEnd('%'),out n)){Array.Copy(cpuHistory,1,cpuHistory,0,cpuHistory.Length-1);cpuHistory[cpuHistory.Length-1]=n;cpuCount=Math.Min(cpuHistory.Length,cpuCount+1);}
        RedrawContent();
    }
    internal void Restore(Preferences prefs) {
        var area=Screen.PrimaryScreen.WorkingArea;
        Location=prefs.Positioned?new Point((prefs.RightEdge??(prefs.X+(int)Math.Round((FullPanel?WidthUnit:232)*scale)))-Width,prefs.Y):new Point(area.Right-Width-24,area.Top+24);
        KeepOnScreen();
    }
    internal void KeepOnScreen() {
        Rectangle a=Screen.FromRectangle(Bounds).WorkingArea;
        Location=new Point(Math.Max(a.Left,Math.Min(Left,a.Right-Width)),Math.Max(a.Top,Math.Min(Top,a.Bottom-Height)));
    }
    protected override void OnMouseDown(MouseEventArgs e) {
        base.OnMouseDown(e);
        if(Locked||e.Button!=MouseButtons.Left)return;
        if(Dashboard && e.Y<44*scale && e.X>Width-38*scale){if(More!=null)More();return;}
        dragging=true;Capture=true;offset=e.Location;
    }
    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        if(dragging) Location=new Point(Cursor.Position.X-offset.X,Cursor.Position.Y-offset.Y);
    }
    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);
        if(dragging){dragging=false;Capture=false;KeepOnScreen();if(PositionSaved!=null)PositionSaved();}
    }
    void Write(Graphics g,string text,Font font,Color color,int x,int y,int w,int h,bool right=false) {
        text=hud.TextStyle.Replace(text);
        using(var b=new SolidBrush(color)) using(var f=new StringFormat(StringFormatFlags.NoWrap)) {
            f.Trimming=StringTrimming.EllipsisCharacter;f.Alignment=right?StringAlignment.Far:StringAlignment.Near;f.LineAlignment=StringAlignment.Center;
            g.DrawString(text,font,b,new RectangleF(x,y,w,h),f);
        }
    }
    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);DrawPanel(e.Graphics);
    }
    internal void DrawPanel(Graphics g){
        g.ScaleTransform(scale,scale);
        if(!Dashboard) {
            // Solid glyph pixels and a keyed background keep the spaces transparent.
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit;
            using(var edge=new SolidBrush(hud.Outline?hud.OutlineColor:shadow))
            using(var fill=new SolidBrush(hud.TextColor))
            using(var format=new StringFormat(StringFormatFlags.NoWrap){Alignment=(StringAlignment)hud.Arrangement.Align,LineAlignment=StringAlignment.Center}){
              for(int i=0;i<lines.Length;i++){
                int y=1+i*lineHeight;
                var rect=new RectangleF(inkPadding,y,contentWidth-2-2*inkPadding,glyphBox);
                if(hud.Outline){
                    foreach(Point d in outlineOffsets){
                        var offset=rect;offset.Offset(d.X/screenScale,d.Y/screenScale);g.DrawString(lines[i],hudFont,edge,offset,format);
                    }
                }else{
                    var offset=rect;offset.Offset(1,1);g.DrawString(lines[i],hudFont,edge,offset,format);
                }
                g.DrawString(lines[i],hudFont,fill,rect,format);
              }
            }
            return;
        }
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        using(var line=new Pen(Color.FromArgb(55,69,76))) using(var pulse=new Pen(Accent,2))
        using(var regular=new Font("Microsoft YaHei UI",12.5f,GraphicsUnit.Pixel))
        using(var title=new Font("Microsoft YaHei UI",16,FontStyle.Bold,GraphicsUnit.Pixel))
        using(var small=new Font("Microsoft YaHei UI",11,GraphicsUnit.Pixel))
        using(var digits=new Font("Segoe UI",12.5f,GraphicsUnit.Pixel))
        using(var section=new SolidBrush(Color.FromArgb(29,41,46))) {
            g.FillRectangle(section,0,0,fullWidth,44);
            g.DrawRectangle(line,0,0,fullWidth-1,ClientSize.Height/scale-1);
            pulse.LineJoin=LineJoin.Round;
            g.DrawLines(pulse,new Point[]{new Point(16,23),new Point(21,23),new Point(24,16),new Point(28,29),new Point(31,21),new Point(35,21)});
            Write(g,"桌面脉搏",title,Ink,44,0,120,44);
            Write(g,DateTime.Now.ToString("HH:mm:ss"),digits,Muted,fullWidth-155,0,106,44,true);
            using(var dots=new SolidBrush(Accent)){for(int i=0;i<3;i++)g.FillEllipse(dots,fullWidth-34+5*i,20,2.6f,2.6f);}
            for(int i=0;i<fullDevices.Length;i++) {
                int y=48+26*i;
                Write(g,fullDevices[i].Key,regular,Muted,16,y,deviceLabelWidth,26);
                Write(g,fullDevices[i].Value,regular,Ink,20+deviceLabelWidth,y,fullWidth-36-deviceLabelWidth,26,true);
            }
            if(cpuCount>=2) {
                var points=new PointF[cpuCount];
                for(int i=0;i<cpuCount;i++)points[i]=new PointF(21+deviceLabelWidth+2.4f*i,67-cpuHistory[cpuHistory.Length-cpuCount+i]*0.15f);
                g.DrawLines(pulse,points);
            }
            int sectionY=54+26*fullDevices.Length;
            if(fullAccounts.Length>0){
                g.DrawLine(line,16,sectionY,fullWidth-16,sectionY);
                Write(g,"账户余额与剩余额度",small,Accent,16,sectionY+5,180,23);
            }
            for(int i=0;i<fullAccounts.Length;i++) {
                var row=fullAccounts[i];int y=sectionY+31+28*i;var a=Info[row.Key];
                Write(g,AccountLabel(row.Key),regular,Muted,16,y,accountLabelWidth,26);
                Write(g,row.Value,regular,a!=null&&a.Good?Ink:Color.FromArgb(223,190,135),16+accountLabelWidth,y,fullWidth-32-accountLabelWidth,26,true);
            }
            if(fullWorkingLines.Length>0){
                int top=sectionY+(fullAccounts.Length==0?0:35+28*fullAccounts.Length);
                g.DrawLine(line,16,top,fullWidth-16,top);
                Write(g,hud.Label(HudField.Working,"工作中的 Harness"),small,Accent,16,top+2,fullWidth-32,23);
                for(int i=0;i<fullWorkingLines.Length;i++)Write(g,fullWorkingLines[i],regular,Ink,16,top+25+20*i,fullWidth-32,20);
            }
        }
    }
}
}
