using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PerfHud.Core;
using Forms=System.Windows.Forms;

namespace PerfHud.App;

sealed partial class Hud
{
    Chart? capsuleNet,capsuleCpu,capsuleGpu,capsuleRam;
    ProgressBar? capsuleVram;

    void BuildCapsule(System.Collections.Generic.IEnumerable<Module> modules)
    {
        var colors=C.colors;
        double numberSize=Math.Max(9,C.typography.size-2);
        double fontScale=Math.Max(1,numberSize/11);
        var screen=Array.Find(Forms.Screen.AllScreens,s=>s.DeviceName==C.window.position.monitor)??Forms.Screen.PrimaryScreen;
        double dpi=hwnd==IntPtr.Zero?1:Math.Max(1,Native.GetDpiForWindow(hwnd)/96d);
        var row=new WrapPanel { MaxWidth=Math.Max(160,(screen?.WorkingArea.Width??1000)/dpi/C.WindowScale(false)-16) };
        body.Children.Add(row);

        StackPanel Group(double width)
        {
            var group=new StackPanel { Width=width*fontScale };
            bool first=row.Children.Count==0;
            row.Children.Add(new Border
            {
                Child=group,
                BorderBrush=B(colors.divider),
                BorderThickness=new Thickness(first?0:1,0,0,0),
                Padding=new Thickness(first?0:5,0,5,0)
            });
            return group;
        }

        void Heading(Panel group,string title,string key,string color)
        {
            var line=new DockPanel { MinHeight=13 };
            line.Children.Add(Text(title,10,color));
            var value=Field(key,numberSize,colors.text);
            value.TextAlignment=TextAlignment.Right;
            line.Children.Add(value);
            group.Children.Add(line);
        }

        Chart Plot(string color,int capacity)
        {
            var pen=new Pen(B(color),1.55);pen.Freeze();
            var grid=new Pen(B(colors.divider),1);grid.Freeze();
            return new Chart { Height=10, Margin=new Thickness(0,1,0,0), Capacity=capacity,
                Compact=true, Opacity=C.layout.chartOpacity, Down=pen, Grid=grid };
        }

        foreach(var module in modules)
        {
            switch(module.id)
            {
                case "net":
                {
                    var group=Group(88);
                    Heading(group,"↓","down",colors.netDown);
                    Heading(group,"↑","up",colors.netUp);
                    capsuleNet=Plot(colors.netDown,Math.Min(Feed.CapsulePoints,C.sampling.historyPoints));
                    var up=new Pen(B(colors.netUp),1.55){DashStyle=DashStyles.Dash};up.Freeze();
                    capsuleNet.Up=up;
                    group.Children.Add(capsuleNet);
                    break;
                }
                case "cpu":
                {
                    var group=Group(67);
                    Heading(group,"CPU","cpu",colors.cpu);
                    group.Children.Add(Field("cpuClock",numberSize,colors.subText));
                    capsuleCpu=Plot(colors.cpu,Feed.CapsulePoints);
                    capsuleCpu.LoadPoints=[];
                    group.Children.Add(capsuleCpu);
                    break;
                }
                case "gpu":
                {
                    var group=Group(64);
                    Heading(group,"GPU","gpu",colors.gpu);
                    group.Children.Add(Field("gpuClock",numberSize,colors.subText));
                    capsuleGpu=Plot(colors.gpu,Feed.CapsulePoints);
                    capsuleGpu.LoadPoints=[];
                    group.Children.Add(capsuleGpu);

                    var vramGroup=Group(84);
                    Heading(vramGroup,"显存","vramPercent",colors.gpu);
                    vramGroup.Children.Add(Field("vramAmount",numberSize,colors.text));
                    capsuleVram=new ProgressBar { Maximum=1, Height=3, Foreground=B(colors.gpu),
                        Background=B(colors.divider), BorderThickness=new Thickness(0), Margin=new Thickness(0,5,0,0),
                        Visibility=Visibility.Hidden, Focusable=false };
                    vramGroup.Children.Add(capsuleVram);
                    break;
                }
                case "ram":
                {
                    var group=Group(104);
                    group.Children.Add(Field("ramCapsuleTitle",10,colors.accent,false));
                    group.Children.Add(Field("ramCapsule",numberSize,colors.text));
                    capsuleRam=Plot(colors.accent,Math.Min(Feed.CapsulePoints,C.sampling.historyPoints));
                    capsuleRam.CommitPoints=[];
                    group.Children.Add(capsuleRam);
                    break;
                }
            }
        }
        if(row.Children.Count==0) row.Children.Add(Text("PerfHud",13,colors.text));
    }

    void UpdateCapsule(Gpu? gpu, VideoMemory memory, string frequency, string cpuSource)
    {
        Set("cpuClock",frequency,cpuSource);
        Set("gpuClock",Format.Number(gpu?.Core??double.NaN," MHz"),gpu==null?"等待 GPU 采样":$"{gpu.Name} · 核心频率 · {gpu.Source}");
        string vramInfo=gpu==null?"等待 GPU 采样":$"{gpu.Name} · 专用显存已用 / 总容量 · {gpu.Source}";
        Set("vramAmount",memory.Amount.Replace(" / ","/"),vramInfo);
        Set("vramPercent",memory.Percentage,vramInfo);
        UpdateVramBar(capsuleVram,memory.Fraction);
        if(capsuleNet is {} network && network.Points!=feed.NetworkTrend)
        {
            network.Points=feed.NetworkTrend;
            network.InvalidateVisual();
        }
        if(capsuleRam is {} ram && ram.CommitPoints!=feed.MemoryTrend)
        {
            ram.CommitPoints=feed.MemoryTrend;
            ram.InvalidateVisual();
        }
        UpdateLoad(capsuleCpu,feed.CpuTrend);
        UpdateLoad(capsuleGpu,feed.GpuTrend);
    }

    static void UpdateLoad(Chart? chart,double[] trend)
    {
        if(chart==null || chart.LoadPoints==trend) return;
        chart.LoadPoints=trend;
        chart.InvalidateVisual();
    }

    static void UpdateVramBar(ProgressBar? bar,double fraction)
    {
        if(bar==null) return;
        bool available=double.IsFinite(fraction);
        bar.Visibility=available?Visibility.Visible:Visibility.Hidden;
        bar.Value=available?Math.Clamp(fraction,0,1):0;
    }
}

