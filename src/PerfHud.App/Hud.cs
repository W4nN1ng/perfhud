using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using PerfHud.Core;
using Forms=System.Windows.Forms;

namespace PerfHud.App;
sealed partial class Hud:Window{
    public Settings C;readonly Feed feed;readonly Forms.NotifyIcon tray;readonly DispatcherTimer timer,debounce;
    readonly FileSystemWatcher watcher;readonly Dictionary<string,TextBlock> labels=new();
    public string Material="实色",Conflicts="";public string[] Gpus=>feed.Cards;
    StackPanel body=new();Border shell=new();Chart? chart;ProgressBar? vram;IntPtr hwnd;Point? press;bool dragged,hidden,fullscreen,preview,placing,closing;
    Options? settings;string saved="";NetPoint[]? drawn;NetView? previous;
    Window? layeredHud;
    IntPtr layeredHandle;
    bool useLayered;
    internal Window ActiveSurface=>useLayered?layeredHud??this:this;
    IntPtr ActiveHandle=>useLayered&&layeredHandle!=IntPtr.Zero?layeredHandle:hwnd;
    Chart? commitChart;
    bool memoryExpanded;
    MemorySample? paintedMemory;
    PageFileConfig? paintedPageFiles;
    CommitDisplay? commitDisplay;
    public CommitDisplay Commit
    {
        get
        {
            var sample=feed.Memory;
            var files=feed.PageFiles;
            if (commitDisplay is null || sample!=paintedMemory || files!=paintedPageFiles)
            {
                paintedMemory=sample;
                paintedPageFiles=files;
                commitDisplay=CommitDisplay.From(sample,files);
            }
            return commitDisplay;
        }
    }
    public void RefreshPageFiles()=>feed.RefreshPageFiles();
    public void PreviewMemory(bool active)=>feed.MemoryPreview=active;
    bool VisibleHud=>ActiveSurface.IsVisible;
    public Hud(){Title="PerfHud";WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;ShowActivated=false;ShowInTaskbar=false;SizeToContent=SizeToContent.WidthAndHeight;WindowStartupLocation=WindowStartupLocation.Manual;
        Directory.CreateDirectory(Settings.Dir);C=new();if(File.Exists(Settings.Config)){try{saved=File.ReadAllText(Settings.Config);C=Settings.Decode(saved);}catch{}}else Save();
        feed=new(C);tray=new(){Icon=System.Drawing.SystemIcons.Application,Text="PerfHud · 桌面性能",Visible=true};
        var menu=new Forms.ContextMenuStrip();void Add(string title,Action action)=>menu.Items.Add(title,null,(_,_)=>action());
        Add("显示 / 隐藏",Toggle);Add("展开 / 折叠",Swap);Add("设置…",OpenSettings);Add("置顶开关",Pin);Add("穿透开关",Lock);Add("找回窗口并解锁",Recover);Add("清零会话峰值",()=>feed.ResetSession=true);Add("清零今日峰值",()=>feed.ResetToday=true);menu.Items.Add(new Forms.ToolStripSeparator());Add("退出",()=>Application.Current.Shutdown());tray.ContextMenuStrip=menu;tray.DoubleClick+=(_,_)=>Recover();
        feed.Alert+=name=>Dispatcher.BeginInvoke(()=>tray.ShowBalloonTip(4000,"PerfHud 温度提醒",name+" 温度已达到设定阈值",Forms.ToolTipIcon.Warning));
        SourceInitialized+=(_,_)=>{hwnd=new WindowInteropHelper(this).Handle;HwndSource.FromHwnd(hwnd).AddHook(Hook);Apply();};
        Loaded+=(_,_)=>{SyncSurface();Place();};
        Closing+=(_,_)=>{closing=true;timer?.Stop();debounce?.Stop();settings?.Close();layeredHud?.Close();};
        AttachInput(this);
        timer=new(){Interval=TimeSpan.FromMilliseconds(250)};timer.Tick+=(_,_)=>Tick();timer.Start();
        debounce=new(){Interval=TimeSpan.FromMilliseconds(500)};debounce.Tick+=(_,_)=>{debounce.Stop();Reload();};
        watcher=new(Settings.Dir,"config.json"){NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite|NotifyFilters.Size};watcher.Changed+=Changed;watcher.Created+=Changed;watcher.Renamed+=Changed;watcher.EnableRaisingEvents=true;
        SystemEvents.DisplaySettingsChanged+=Displays;
        SystemEvents.PowerModeChanged+=Power;
        SystemEvents.UserPreferenceChanged+=SystemChanged;
    }
    void AttachInput(Window surface)
    {
        surface.MouseLeftButtonDown+=(_,e)=>{if(e.ClickCount==2&&Full){press=null;Swap();return;}press=e.GetPosition(surface);dragged=false;surface.CaptureMouse();};
        surface.MouseMove+=(_,e)=>{if(press is {} p && e.LeftButton==MouseButtonState.Pressed && (e.GetPosition(surface)-p).Length>5){press=null;dragged=true;surface.ReleaseMouseCapture();try{surface.DragMove();}catch(InvalidOperationException){}StorePosition();}};
        surface.MouseLeftButtonUp+=(_,_)=>{bool expand=press!=null&&!dragged&&!Full;press=null;surface.ReleaseMouseCapture();if(expand)Swap();};
        surface.MouseRightButtonUp+=(_,_)=>tray.ContextMenuStrip?.Show(Forms.Cursor.Position);
    }
    void SystemChanged(object? sender,UserPreferenceChangedEventArgs e)
    {
        if(e.Category is UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle or
            UserPreferenceCategory.Accessibility or UserPreferenceCategory.General)
            Dispatcher.BeginInvoke(()=>{Apply();Place();});
    }
    void Power(object s,PowerModeChangedEventArgs e){if(e.Mode==PowerModes.Resume){feed.Wake();Dispatcher.BeginInvoke(Place);}}
    void Displays(object? s,EventArgs e)=>Dispatcher.BeginInvoke(Place);
    void Changed(object s,FileSystemEventArgs e)=>Dispatcher.BeginInvoke(()=>{debounce.Stop();debounce.Start();});
    void Reload(){if(closing||preview||!File.Exists(Settings.Config))return;try{string t=File.ReadAllText(Settings.Config);if(t==saved)return;C=Settings.Decode(t);saved=t;Apply();Place();}catch(Exception ex){tray.ShowBalloonTip(3000,"配置未载入",ex.Message,Forms.ToolTipIcon.Warning);}}
    public void Save(){string text=C.Encode();if(text==saved)return;Settings.Atomic(Settings.Config,text);saved=text;}
    bool Full=>C.window.mode=="Full";
    public void Edit(Settings c){if(closing)return;C=c;Apply();Place();}
    void Swap(){C.window.mode=Full?"Capsule":"Full";Apply();Place();Save();}
    void Pin(){C.window.topmost=!C.window.topmost;Topmost=C.window.topmost;if(layeredHud!=null)layeredHud.Topmost=Topmost;Save();}
    void Lock(){C.window.clickThrough=!C.window.clickThrough;Apply();Place();Save();}
    void Toggle(){hidden=!hidden;fullscreen=false;SyncSurface();Place();}
    public void Recover(){hidden=fullscreen=false;C.window.clickThrough=false;C.window.position=new();Apply();Place();Save();}
    public void OpenSettings(){if(settings!=null){settings.Activate();return;}preview=true;settings=new(this);settings.Closed+=(_,_)=>{settings=null;preview=false;Reload();};settings.Show();settings.Activate();}
    public void ReportHotkeyConflicts(){if(Conflicts.Length>0)tray.ShowBalloonTip(3500,"PerfHud 快捷键冲突",Conflicts+" 可从托盘打开设置重新绑定",Forms.ToolTipIcon.Warning);}
    void Place(){if(hwnd==IntPtr.Zero||placing||closing)return;placing=true;try{var surface=ActiveSurface;IntPtr handle=ActiveHandle;
        surface.UpdateLayout();var s=Forms.Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==C.window.position.monitor)??Forms.Screen.PrimaryScreen!;var a=s.WorkingArea;double dpi=Native.GetDpiForWindow(handle)/96d;
        int x=Math.Clamp(a.Left+(int)(C.window.position.x*dpi),a.Left,Math.Max(a.Left,a.Right-(int)Math.Ceiling(surface.ActualWidth*dpi)));
        int y=Math.Clamp(a.Top+(int)(C.window.position.y*dpi),a.Top,Math.Max(a.Top,a.Bottom-(int)Math.Ceiling(surface.ActualHeight*dpi)));Native.SetWindowPos(handle,IntPtr.Zero,x,y,0,0,0x15);}finally{placing=false;}}
    void StorePosition(){var handle=ActiveHandle;var s=Forms.Screen.FromHandle(handle);var a=s.WorkingArea;Native.GetWindowRect(handle,out var r);double dpi=Native.GetDpiForWindow(handle)/96d;int x=r.left,y=r.top;if(C.window.snapToEdges){if(Math.Abs(x-a.Left)<16*dpi)x=a.Left;if(Math.Abs(r.right-a.Right)<16*dpi)x=a.Right-(r.right-r.left);if(Math.Abs(y-a.Top)<16*dpi)y=a.Top;if(Math.Abs(r.bottom-a.Bottom)<16*dpi)y=a.Bottom-(r.bottom-r.top);}
        C.window.position=new(){monitor=s.DeviceName,x=(x-a.Left)/dpi,y=(y-a.Top)/dpi};Place();Save();}
    IntPtr Hook(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled){if(msg==0x21){handled=true;return new(3);}if(h==hwnd&&msg==0x312){handled=true;switch(w.ToInt32()){case 1:Toggle();break;case 2:Pin();break;case 3:Lock();break;case 4:OpenSettings();break;}}return IntPtr.Zero;}
    void UpdateLayeredStyle()
    {
        if(layeredHandle==IntPtr.Zero)return;
        const int transparent=0x20, noActivateToolWindow=0x08000080;
        int style=Native.GetWindowLongW(layeredHandle,-20)|noActivateToolWindow;
        Native.SetWindowLongW(layeredHandle,-20,C.window.clickThrough?style|transparent:style&~transparent);
    }
    void SyncSurface()
    {
        if(closing||!IsLoaded)return;
        if(useLayered)
        {
            if(layeredHud==null)
            {
                layeredHud=new Window { WindowStyle=WindowStyle.None, ResizeMode=ResizeMode.NoResize,
                    AllowsTransparency=true, Background=Brushes.Transparent, ShowInTaskbar=false, ShowActivated=false,
                    SizeToContent=SizeToContent.WidthAndHeight,WindowStartupLocation=WindowStartupLocation.Manual };
                AttachInput(layeredHud);
                layeredHud.SourceInitialized+=(_,_)=>{
                    layeredHandle=new WindowInteropHelper(layeredHud).Handle;
                    HwndSource.FromHwnd(layeredHandle).AddHook(Hook);
                    UpdateLayeredStyle();
                };
            }
            if(Content!=null)Content=null;
            layeredHud.Title=C.window.clickThrough?"PerfHud 锁定":"PerfHud 浮层";
            layeredHud.Content=shell;
            layeredHud.Topmost=C.window.topmost;
            UpdateLayeredStyle();
            if(IsVisible)Hide();
            if(!hidden&&!fullscreen)layeredHud.Show();else layeredHud.Hide();
        }
        else
        {
            if(layeredHud!=null){layeredHud.Hide();layeredHud.Content=null;}
            if(Content!=shell)Content=shell;
            if(!hidden&&!fullscreen)Show();else Hide();
        }
        feed.Visible=VisibleHud;
    }
    void Apply(){if(closing||hwnd==IntPtr.Zero||HwndSource.FromHwnd(hwnd) is not {CompositionTarget:{}} source)return;feed.C=C;feed.Full=Full;Topmost=C.window.topmost;Native.SetWindowLongW(hwnd,-20,Native.GetWindowLongW(hwnd,-20)|0x08000080);
        int type=C.window.material switch{"Mica"=>2,"Acrylic"=>3,"MicaAlt"=>4,_=>1};if(C.window.clickThrough||SystemParameters.HighContrast||Forms.SystemInformation.TerminalServerSession||!OperatingSystem.IsWindowsVersionAtLeast(10,0,22621)||(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","EnableTransparency",1) as int?)==0)type=1;
        int corner=C.window.cornerRadius>0?2:1;Native.DwmSetWindowAttribute(hwnd,33,ref corner,4);bool native=Native.DwmSetWindowAttribute(hwnd,38,ref type,4)==0&&type>1;
        var margins=new Native.Margins{l=native?-1:0};native=Native.DwmExtendFrameIntoClientArea(hwnd,ref margins)==0&&native;
        useLayered=!native;
        Material=native?C.window.material:"实色底色";Background=native?Brushes.Transparent:B(C.colors.background);source.CompositionTarget.BackgroundColor=native?Colors.Transparent:ColorOf(C.colors.background);
        Conflicts="";string[] keys=[C.hotkeys.toggleVisible,C.hotkeys.toggleTopmost,C.hotkeys.toggleClickThrough,C.hotkeys.openSettings];for(int i=0;i<keys.Length;i++){Native.UnregisterHotKey(hwnd,i+1);try{var g=(KeyGesture)new KeyGestureConverter().ConvertFromInvariantString(keys[i])!;uint mods=(uint)g.Modifiers|0x4000u;if(!Native.RegisterHotKey(hwnd,i+1,mods,(uint)KeyInterop.VirtualKeyFromKey(g.Key)))Conflicts+=keys[i]+" ";}catch{Conflicts+=keys[i]+" ";}}
        Build();SyncSurface();Tick();}
    static Color ColorOf(string hex)=>(Color)ColorConverter.ConvertFromString(hex);
    static SolidColorBrush B(string hex,double opacity=1){var b=new SolidColorBrush(ColorOf(hex)){Opacity=Math.Clamp(opacity,0,1)};b.Freeze();return b;}
    TextBlock Text(string text,double size,string color,bool mono=false){return new(){Text=text,FontFamily=new(mono?C.typography.family:"Microsoft YaHei UI"),FontSize=size,Foreground=B(color,C.typography.textOpacity),TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};}
    TextBlock Field(string id,double size,string color,bool mono=true){var t=Text("—",size,color,mono);labels[id]=t;return t;}
    void Divider(StackPanel p)=>p.Children.Add(new Border{Height=1,Background=B(C.colors.divider),Margin=new Thickness(0,9,0,9)});
    void Build(){
        labels.Clear();chart=null;commitChart=null;vram=null;previous=null;drawn=null;body=new();var c=C.colors;var ordered=C.modules.Where(m=>m.visible).OrderBy(m=>m.order);
        capsuleNet=capsuleCpu=capsuleGpu=capsuleRam=null;
        capsuleVram=null;
        currentText=B(c.text,C.typography.textOpacity);currentDanger=B(c.danger,C.typography.textOpacity);
        double scale=C.WindowScale(Full);
        double opacity=SystemParameters.HighContrast?1:C.window.opacity;
        shell=new(){Background=B(c.background,opacity),CornerRadius=new CornerRadius(useLayered?Math.Clamp(C.window.cornerRadius,0,32):0),Padding=new Thickness(Full?16:6,Full?13:3,Full?16:6,Full?13:3),Child=body,LayoutTransform=new ScaleTransform(scale,scale)};if(!IsLoaded)Content=shell;
        if(!Full){BuildCapsule(ordered);return;}
        body.Width=C.layout.panelWidth;var head=new DockPanel();var button=new Button{Content="设置",FontSize=11,Padding=new Thickness(8,2,8,2),Focusable=false};button.Click+=(_,_)=>OpenSettings();DockPanel.SetDock(button,Dock.Right);head.Children.Add(button);head.Children.Add(Text("PerfHud    /    性能监视",14,c.text));body.Children.Add(head);
        bool hardware=false;
        foreach(var m in ordered){
            if(m.id=="cpu"||m.id=="gpu"){if(hardware)continue;hardware=true;Divider(body);bool stack=C.layout.stackCards||C.layout.panelWidth<310;var grid=new System.Windows.Controls.Primitives.UniformGrid{Rows=stack?0:1,Columns=stack?1:0};
                foreach(var h in ordered.Where(x=>x.id=="cpu"||x.id=="gpu")){var p=new StackPanel();string id=h.id;var color=id=="cpu"?c.cpu:c.gpu;p.Children.Add(Text(id=="cpu"?"处理器  /  CPU":"显卡  /  GPU",12,color));p.Children.Add(Field(id,C.typography.numberSize,c.text));p.Children.Add(Field(id+"name",11,c.subText,false));p.Children.Add(Field(id+"detail",11,c.text,false));if(id=="gpu"){vram=new(){Height=3,Maximum=1,Foreground=B(color),Margin=new Thickness(0,5,0,0)};p.Children.Add(vram);}
                    grid.Children.Add(new Border{Child=p,Padding=new Thickness(C.layout.cardPadding),Margin=stack?new Thickness(0,0,0,C.layout.cardGap):new Thickness(0,0,C.layout.cardGap,0),CornerRadius=new CornerRadius(Math.Clamp(C.window.cornerRadius,0,32)),BorderBrush=B(c.divider),BorderThickness=new Thickness(1)});}body.Children.Add(grid);continue;}
            Divider(body);
            if(m.id=="net"){body.Children.Add(Field("netname",12,c.subText,false));var rates=new System.Windows.Controls.Primitives.UniformGrid{Rows=1};foreach(var a in new[]{("↓ 下载","down",c.netDown),("↑ 上传","up",c.netUp)}){var p=new StackPanel{Margin=new Thickness(0,5,0,3)};p.Children.Add(Text(a.Item1,11,a.Item3));p.Children.Add(Field(a.Item2,18,c.text));rates.Children.Add(p);}body.Children.Add(rates);
                chart=new(){Opacity=C.layout.chartOpacity,Capacity=C.sampling.historyPoints,Down=new(B(c.netDown),1.8),Up=new(B(c.netUp),1.6){DashStyle=DashStyles.Dash},Grid=new(B(c.divider),.7)};body.Children.Add(chart);body.Children.Add(Field("traffic",11,c.subText,false));}
            else if(m.id=="ram") BuildMemory();
            else if(m.id is "disk" or "ping" or "clock"){body.Children.Add(Text(m.id switch{"disk"=>"物理磁盘","ping"=>"ICMP 延迟",_=>"系统时间"},11,c.subText));body.Children.Add(Field(m.id,12,c.text,false));}
        }}
    void BuildMemory()
    {
        var colors=C.colors;
        body.Children.Add(Text("内存",11,colors.subText));
        var main=Field("commitMain",C.typography.numberSize,colors.text,false);
        main.FontWeight=FontWeights.SemiBold;
        body.Children.Add(main);
        void AddLine(Panel panel,string id,string color)
        {
            var line=Field(id,12,color,false);
            line.TextWrapping=TextWrapping.Wrap;
            panel.Children.Add(line);
        }
        AddLine(body,"commitBasis",colors.accent);
        AddLine(body,"commitEstimate",colors.subText);
        AddLine(body,"commitCurrent",colors.subText);
        var details=new StackPanel();
        AddLine(details,"commitDetails",colors.subText);
        var refresh=new Button { Content="刷新页面文件配置", HorizontalAlignment=HorizontalAlignment.Left,
            Padding=new Thickness(7,3,7,3),Margin=new Thickness(0,4,0,6),Focusable=false };
        refresh.Click+=(_,_)=>RefreshPageFiles();
        details.Children.Add(refresh);
        details.Children.Add(Text("已提交量历史",11,colors.subText));
        commitChart=new Chart { CommitPoints=[], Capacity=C.sampling.historyPoints, Opacity=C.layout.chartOpacity,
            Down=new(B(colors.accent),1.8), Grid=new(B(colors.divider),.7), Height=52 };
        details.Children.Add(commitChart);
        var expander=new Expander { Header="内存详情", Content=details, Foreground=B(colors.text),
            Margin=new Thickness(0,4,0,0), IsExpanded=memoryExpanded };
        expander.Expanded+=(_,_)=>memoryExpanded=true;
        expander.Collapsed+=(_,_)=>memoryExpanded=false;
        body.Children.Add(expander);
    }
    void UpdateMemory()
    {
        if(!labels.ContainsKey(Full?"commitMain":"ramCapsule"))return;
        var reading=Commit;
        string warning=reading.Pressure?"⚠ ":"";
        bool current=reading.Capsule.EndsWith("（当前）",StringComparison.Ordinal);
        Set("ramCapsuleTitle",warning+(current?"提交 · 当前":"提交"),reading.Tooltip);
        Set("ramCapsule",reading.Capsule.Replace(" / ","/").Replace("（当前）",""),reading.Tooltip);
        Mark("ramCapsule",reading.Pressure);
        if(!Full)return;
        Set("commitMain",warning+reading.Main,reading.Tooltip);
        Mark("commitMain",reading.Pressure);
        Set("commitBasis",reading.Basis);
        Set("commitEstimate",reading.Estimate);
        if(labels.TryGetValue("commitEstimate",out var estimate))
            estimate.Visibility=reading.Estimate.Length==0?Visibility.Collapsed:Visibility.Visible;
        Set("commitCurrent",reading.Current);
        Set("commitDetails",reading.Details);
        var points=feed.CommitHistory;
        if(commitChart is {} graph && memoryExpanded && graph.CommitPoints!=points)
        {
            graph.CommitPoints=points;
            graph.InvalidateVisual();
        }
    }
    void Set(string key,string value,string? tip=null){if(labels.TryGetValue(key,out var t)){if(t.Text!=value)t.Text=value;if(tip!=null&&!Equals(t.ToolTip,tip))t.ToolTip=tip;}}
    long check;
    void Tick(){
        if(hwnd==IntPtr.Zero||closing)return;if(Environment.TickCount64-check>=800){check=Environment.TickCount64;var h=Native.GetForegroundWindow();bool fs=false;if(!hidden&&C.window.hideOnFullscreen&&settings==null&&h!=ActiveHandle&&Native.GetWindowRect(h,out var r)){var s=Forms.Screen.FromHandle(ActiveHandle).Bounds;var cls=new StringBuilder(256);Native.GetClassName(h,cls,256);fs=cls.ToString() is not ("Progman" or "WorkerW" or "Shell_TrayWnd")&&r.left<=s.Left&&r.right>=s.Right&&r.top<=s.Top&&r.bottom>=s.Bottom;}
        if(!hidden&&fs!=fullscreen){fullscreen=fs;SyncSurface();Place();}}
        feed.Visible=VisibleHud;if(!VisibleHud)return;var n=feed.Net;var pc=feed.Pc;var gpu=feed.Gpu;
        if(n!=null&&previous!=n){Set("down",Format.Bytes(n.Current.Down,true),n.Name);Set("up",Format.Bytes(n.Current.Up,true),n.Name);previous=n;if(Full){Set("netname","网络   /   "+n.Name);Set("traffic",$"今日  ↓ {Format.Bytes(n.Today.Down)}   ↑ {Format.Bytes(n.Today.Up)}",$"本次会话  ↓ {Format.Bytes(n.SessionDown)}   ↑ {Format.Bytes(n.SessionUp)}\n会话峰值  ↓ {Format.Bytes(n.PeakDown,true)}   ↑ {Format.Bytes(n.PeakUp,true)}\n今日峰值  ↓ {Format.Bytes(n.Today.PeakDown,true)}   ↑ {Format.Bytes(n.Today.PeakUp,true)}");}}
        Set("cpu",(feed.CpuWarn?"⚠ ":"")+Format.Number(pc?.Cpu??double.NaN," %"),"Windows Processor / % Processor Time");Set("gpu",(feed.Warn?"⚠ ":"")+Format.Number(gpu?.Load??double.NaN," %"),gpu?.Source??"等待驱动计数器");
        Mark("cpu",feed.CpuWarn);Mark("gpu",feed.Warn);UpdateMemory();
        var thermal=feed.Thermal;
        var clock=pc?.Clock??new CpuClock(double.NaN,CpuClockSource.Unavailable);
        string cpuSource=clock.Source switch
        {
            CpuClockSource.WindowsFeedback=>"Windows 性能反馈估算 · 额定频率 × % Processor Performance",
            CpuClockSource.WindowsFrequency=>"Windows Processor Frequency 计数器 · 估算",
            _=>"等待 CPU 频率采样"
        };
        string frequency=Format.Number(clock.MHz/1000," GHz","0.00");
        if(frequency!="—")frequency="≈"+frequency;
        else if(thermal?.MHz>0){frequency=Format.Number(thermal.MHz/1000," GHz","0.00");cpuSource="LibreHardwareMonitor 核心时钟平均";}
        var displayMemory=new VideoMemory(gpu?.Used??double.NaN,gpu?.Capacity??double.NaN);
        if(!Full){UpdateCapsule(gpu,displayMemory,frequency,cpuSource);return;}
        if(chart!=null&&drawn!=feed.History){drawn=feed.History;chart.Points=drawn;chart.InvalidateVisual();}
        Set("cpuname",MachineMeter.CpuName,MachineMeter.CpuName);Set("gpuname",gpu?.Name??"等待适配器",gpu?.Name);
        if(pc!=null){
            Set("cpudetail",frequency+"\n温度  "+Format.Number(thermal?.Temperature??double.NaN," °C"),
                cpuSource+"\n"+(thermal?.TemperatureName??"等待 CPU 温度采样")+
                "\n功耗 "+Format.Number(thermal?.Watts??double.NaN," W")+"  风扇 "+Format.Number(thermal?.Fan??double.NaN," RPM")+"\n逻辑处理器 "+string.Join(" · ",pc.Cores.Select(x=>x.ToString("0")+"%")));
            Set("disk",$"读 {Format.Bytes(pc.Read,true)}    写 {Format.Bytes(pc.Write,true)}    {Format.Number(pc.Busy,"%")}",pc.Volumes);}
        Set("gpudetail",$"{Format.Number(gpu?.Temp??double.NaN," °C")}    {Format.Number(gpu?.Core??double.NaN," MHz")}\n显存  {displayMemory.Amount}",
            gpu==null?"等待 GPU 采样":$"{gpu.Source}   专用显存 {displayMemory.Percentage}\n显存频率 {Format.Number(gpu.MemoryClock," MHz")}   功耗 {Format.Number(gpu.Watt," W")}   风扇 {Format.Number(gpu.Fan,"%")}");
        UpdateVramBar(vram,displayMemory.Fraction);
        Set("ping",feed.Latency);Set("clock",$"{DateTime.Now:HH:mm:ss}    运行 {TimeSpan.FromMilliseconds(Environment.TickCount64):d\\.hh\\:mm}");}
    SolidColorBrush? currentText,currentDanger;
    void Mark(string id,bool alarm){if(labels.TryGetValue(id,out var t)){var b=alarm?currentDanger:currentText;if(b!=null&&t.Foreground!=b)t.Foreground=b;}}
    public void Stop(){timer.Stop();debounce.Stop();watcher.Dispose();SystemEvents.DisplaySettingsChanged-=Displays;SystemEvents.PowerModeChanged-=Power;SystemEvents.UserPreferenceChanged-=SystemChanged;for(int i=1;i<=4;i++)Native.UnregisterHotKey(hwnd,i);feed.Dispose();tray.Visible=false;tray.Dispose();}
}

