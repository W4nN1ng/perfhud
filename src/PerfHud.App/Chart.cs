using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PerfHud.Core;

namespace PerfHud.App;

sealed class Chart : FrameworkElement
{
    public NetPoint[] Points=[];
    public CommitPoint[]? CommitPoints;
    public double[]? LoadPoints;
    public int Capacity=120;
    public Pen Down=null!,Up=null!,Grid=null!;
    public bool Compact;

    public Chart()
    {
        Height=68;
        ToolTip="等待采样";
        MouseMove+=Hover;
    }

    int Count => LoadPoints?.Length ?? CommitPoints?.Length ?? Points.Length;
    double Read(int i,bool primary) => LoadPoints is {} load ? load[i]
        : CommitPoints is {} memory ? (double?)memory[i].Bytes ?? double.NaN
        : primary ? Points[i].Down : Points[i].Up;

    void Hover(object sender,MouseEventArgs e)
    {
        if(Count==0 || ActualWidth<=0) return;
        int i=(int)Math.Round(e.GetPosition(this).X/ActualWidth*(Capacity-1))-(Capacity-Count);
        if(i<0 || i>=Count) return;
        if(LoadPoints is {} load) ToolTip="占用历史 "+Format.Number(load[i],"%");
        else if(CommitPoints is {} commit)
            ToolTip=$"{commit[i].Time:HH:mm:ss}   已提交 {CommitDisplay.Size(commit[i].Bytes)}";
        else
        {
            var p=Points[i];
            ToolTip=$"{p.Time:HH:mm:ss}   ↓ {Format.Bytes(p.RawDown,true)}   ↑ {Format.Bytes(p.RawUp,true)}";
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
        double span=Math.Max(1,ActualHeight-4);
        if(Compact) dc.DrawLine(Grid,new(0,2+span),new(ActualWidth,2+span));
        else for(int i=0;i<=2;i++)
        {
            double y=2+i*span/2;
            dc.DrawLine(Grid,new(0,y),new(ActualWidth,y));
        }

        bool twoLines=CommitPoints==null && LoadPoints==null;
        double max=LoadPoints!=null ? 100d : CommitPoints!=null ? 1073741824d : 1024d;
        if(LoadPoints==null)
            for(int i=0;i<Count;i++)
            {
                double v=Read(i,true);
                if(double.IsFinite(v)) max=Math.Max(max,v);
                if(twoLines)
                {
                    v=Read(i,false);
                    if(double.IsFinite(v)) max=Math.Max(max,v);
                }
            }
        DrawLine(Down,true);
        if(twoLines) DrawLine(Up,false);

        void DrawLine(Pen pen,bool primary)
        {
            var geometry=new StreamGeometry();
            using(var path=geometry.Open())
            {
                bool gap=true;
                for(int i=0;i<Count;i++)
                {
                    double value=Read(i,primary);
                    if(!double.IsFinite(value)){gap=true;continue;}
                    var point=new Point((Capacity-Count+i)*ActualWidth/(Capacity-1),2+span*(1-Math.Clamp(value/max,0,1)));
                    if(gap) path.BeginFigure(point,false,false);
                    else path.LineTo(point,true,false);
                    gap=false;
                }
            }
            geometry.Freeze();
            dc.DrawGeometry(null,pen,geometry);
        }
    }
}

