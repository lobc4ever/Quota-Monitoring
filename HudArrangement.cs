using System;
using System.Collections.Generic;
using System.Linq;

namespace DeskMeter {
internal enum LayoutMode {Compact,Single,Custom,Template}
internal enum HudAlign {Left,Center,Right}
internal sealed class LayoutSlot {
    public LayoutSlot(){}
    internal LayoutSlot(HudField field,bool first){Metric=field.ToString();NewRow=first;}
    public string Metric {get;set;}
    public bool NewRow {get;set;}
    internal HudField Field {get{return (HudField)Enum.Parse(typeof(HudField),Metric);}}
}
internal sealed class HudArrangement {
    public LayoutMode Mode {get;set;}
    public LayoutMode PreviousMode {get;set;}
    internal void SelectMode(LayoutMode next){
        if(next==LayoutMode.Template&&Mode!=next)PreviousMode=Mode;
        Mode=next;
    }
    public HudAlign Align {get;set;}
    public int RowGap {get;set;}
    public int ItemSpaces {get;set;}
    public List<LayoutSlot> Slots {get;set;}
    public HudArrangement(){
        Align=HudAlign.Right;RowGap=2;ItemSpaces=5;
        Slots=new List<LayoutSlot>();
        foreach(var group in new[]{
            new[]{HudField.Working},new[]{HudField.Fps},new[]{HudField.Cpu,HudField.CpuTemp,HudField.Gpu,HudField.GpuTemp},
            new[]{HudField.Memory,HudField.MemoryAmount,HudField.Disk,HudField.DiskUsed},new[]{HudField.Download,HudField.Upload,HudField.Link},
            new[]{HudField.ChatUsage},new[]{HudField.GoogleUsage},new[]{HudField.DeepBalance}
        })for(int i=0;i<group.Length;i++)Slots.Add(new LayoutSlot(group[i],i==0));
    }
    internal void Normalize(){
        if(!Enum.IsDefined(typeof(LayoutMode),Mode))Mode=LayoutMode.Compact;
        if(!Enum.IsDefined(typeof(LayoutMode),PreviousMode)||PreviousMode==LayoutMode.Template)PreviousMode=LayoutMode.Compact;
        if(!Enum.IsDefined(typeof(HudAlign),Align))Align=HudAlign.Right;
        RowGap=Math.Max(0,Math.Min(32,RowGap));ItemSpaces=Math.Max(1,Math.Min(16,ItemSpaces));
        var defaults=new HudArrangement().Slots;
        var valid=new HashSet<string>(defaults.Select(s=>s.Metric));
        var ordered=new List<LayoutSlot>();
        if(Slots!=null)foreach(var slot in Slots)if(slot!=null&&valid.Remove(slot.Metric))ordered.Add(slot);
        foreach(var slot in defaults)if(valid.Remove(slot.Metric))ordered.Add(slot);
        Slots=ordered;Slots[0].NewRow=true;
    }
    internal void Move(int from,int to){
        if(from<0||to<0||from>=Slots.Count||to>=Slots.Count)return;
        string name=Slots[from].Metric;Slots[from].Metric=Slots[to].Metric;Slots[to].Metric=name;
    }
}
}
