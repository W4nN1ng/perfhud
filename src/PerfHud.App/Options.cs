using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using PerfHud.Core;

namespace PerfHud.App;
sealed class Options : Window
{
    readonly Hud hud;
    readonly Settings original;
    Settings draft;
    readonly TabControl tabs = new();
    readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 4, 10, 4) };
    readonly DispatcherTimer memoryTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    TextBlock? memoryReading;
    Button? memoryRefresh;
    bool accepted,closed;
    DispatcherOperation? refreshTabs;
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static readonly string[] Names = ["网络", "处理器", "显卡", "内存", "磁盘", "延迟", "时钟"];
    static readonly string[] Ids = ["net", "cpu", "gpu", "ram", "disk", "ping", "clock"];

    public Options(Hud hud)
    {
        this.hud = hud;
        original = Settings.Decode(hud.C.Encode());
        draft = Settings.Decode(original.Encode());
        Title = "PerfHud 设置";
        Width = 600;
        Height = 640;
        MinWidth = 470;
        MinHeight = 410;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new("Microsoft YaHei UI");
        FontSize = 13;
        Background = Brush("#F6F8F7");
        Foreground = Brush("#182E30");
        memoryTimer.Tick += (_,_) => ShowMemory();
        tabs.SelectionChanged += (_,e) =>
        {
            if(e.Source==tabs) UpdateMemoryPreview();
        };
        BuildWindow();
        BuildTabs();
        Closed += (_,_) =>
        {
            closed=true;
            refreshTabs?.Abort();
            memoryTimer.Stop();
            hud.PreviewMemory(false);
            if (!accepted) hud.Edit(original);
        };
    }

    static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
    void Live()
    {
        hud.Edit(Settings.Decode(draft.Encode()));
        ShowStatus();
    }
    void ShowStatus()=>status.Text="当前材质  "+hud.Material+(hud.Conflicts.Length==0?"":"   快捷键冲突  "+hud.Conflicts);
    static Button Button(string label, Action action)
    {
        var b = new Button { Content = label, Padding = new(10, 4, 10, 4), Margin = new(0, 3, 6, 3) };
        b.Click += (_,_) => action();
        return b;
    }
    StackPanel Tab(string label)
    {
        var panel = new StackPanel { Margin = new(14, 10, 14, 12) };
        tabs.Items.Add(new TabItem { Header = label, Padding = new(10,5,10,5),
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
        return panel;
    }
    static void Hint(Panel p, string text) => p.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap,
        Foreground = Brush("#506666"), Margin = new(0, 3, 0, 8) });
    static DockPanel Row(Panel panel, string label, UIElement element)
    {
        var row = new DockPanel { Margin = new(0, 3, 0, 3) };
        var t = new TextBlock { Text = label, Width = 130, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(t, Dock.Left);
        row.Children.Add(t);
        row.Children.Add(element);
        panel.Children.Add(row);
        return row;
    }
    void Check(Panel p, string label, bool check, Action<bool> apply, bool live = false)
    {
        var box = new CheckBox { Content = label, IsChecked = check, Margin = new(0, 4, 0, 5) };
        box.Click += (_,_) => { apply(box.IsChecked == true); if (live) Live(); };
        p.Children.Add(box);
    }
    void Choice(Panel p, string title, IEnumerable<string> items, int current, Action<int> apply)
    {
        var box = new ComboBox { ItemsSource = items.ToArray(), SelectedIndex = current, Padding = new(5,3,5,3) };
        System.Windows.Automation.AutomationProperties.SetName(box,title);
        box.SelectionChanged += (_,_) => { if (box.SelectedIndex >= 0) apply(box.SelectedIndex); };
        Row(p, title, box);
    }
    DockPanel Slider(Panel p, string title, double value, double min, double max, double step, Action<double> apply)
    {
        var s = new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = step, IsSnapToTickEnabled = true, IsMoveToPointEnabled = true };
        System.Windows.Automation.AutomationProperties.SetName(s,title);
        var t = new TextBlock { Width = 54, TextAlignment = TextAlignment.Right, Text = value.ToString("0.##") };
        var dock = new DockPanel(); DockPanel.SetDock(t, Dock.Right); dock.Children.Add(t); dock.Children.Add(s);
        s.ValueChanged += (_,_) => { t.Text = s.Value.ToString("0.##"); apply(s.Value); Live(); };
        return Row(p, title, dock);
    }
    TextBox Entry(Panel p, string title, string value, Action<string> apply)
    {
        var t = new TextBox { Text = value, Padding = new(5, 2, 5, 2) };
        t.TextChanged += (_,_) => apply(t.Text.Trim());
        Row(p,title,t);
        return t;
    }

    void BuildWindow()
    {
        var layout = new DockPanel { Margin = new(18, 12, 18, 16) };
        var title = new TextBlock { Text = "自定义性能悬浮窗", FontSize = 23, Margin = new(0,0,0,12), FontWeight = FontWeights.SemiBold };
        DockPanel.SetDock(title,Dock.Top); layout.Children.Add(title);
        var footer = new DockPanel { Margin = new(0, 10, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(Button("取消",Close)); buttons.Children.Add(Button("保存",Save));
        DockPanel.SetDock(buttons,Dock.Right); footer.Children.Add(buttons); footer.Children.Add(status);
        DockPanel.SetDock(footer,Dock.Bottom); layout.Children.Add(footer); layout.Children.Add(tabs);
        Content=layout;
    }
    void RebuildTabs()
    {
        if(closed||refreshTabs?.Status==DispatcherOperationStatus.Pending)return;
        refreshTabs=Dispatcher.InvokeAsync(BuildTabs,DispatcherPriority.Background);
    }
    void BuildTabs()
    {
        int active=Math.Max(0,tabs.SelectedIndex);
        tabs.Items.Clear();
        Appearance(Tab("外观"));
        Layout(Tab("布局与模块"));
        Sensors(Tab("传感器"));
        Memory(Tab("内存"));
        Networks(Tab("网卡"));
        Hotkeys(Tab("快捷键"));
        About(Tab("关于"));
        tabs.SelectedIndex = active;
        ShowStatus();
        UpdateMemoryPreview();
    }
    void Memory(StackPanel p)
    {
        memoryReading = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight=23, Margin=new(0,5,0,10) };
        p.Children.Add(memoryReading);
        memoryRefresh=Button("刷新页面文件配置",()=>{hud.RefreshPageFiles();ShowMemory();});
        p.Children.Add(memoryRefresh);
        Hint(p,"配置估算上限按物理内存与页面文件最大值计算。页面文件实际增长取决于卷的剩余空间。");
    }
    void UpdateMemoryPreview()
    {
        bool active=tabs.SelectedItem is TabItem { Header: "内存" };
        hud.PreviewMemory(active);
        if(active){ShowMemory();memoryTimer.Start();}
        else memoryTimer.Stop();
    }
    void ShowMemory()
    {
        if(memoryReading==null)return;
        var reading=hud.Commit;
        var text=string.Join("\n",new[] {"胶囊预览  提交 "+reading.Capsule, reading.Main+"    "+reading.Basis,
            reading.Estimate, reading.Current, "", reading.Details}.Where((s,i)=>i!=2||s.Length>0));
        if(memoryReading.Text!=text)memoryReading.Text=text;
    }

    void Appearance(StackPanel p)
    {
        Choice(p,"主题预设",Settings.Names,Array.IndexOf(Settings.Names,draft.profile),index =>
        {
            draft.profile = Settings.Names[index]; draft.colors = Settings.Theme(index);
            Live(); RebuildTabs();
        });
        string[] materials = ["Acrylic","Mica","MicaAlt","Solid","None"];
        Choice(p,"底板材质",materials,Array.IndexOf(materials,draft.window.material),i => { draft.window.material = materials[i]; Live(); });
        Slider(p,"底色不透明度",draft.window.opacity,0,1,.01,v=>draft.window.opacity=v);
        Slider(p,"图表不透明度",draft.layout.chartOpacity,0,1,.01,v=>draft.layout.chartOpacity=v);
        Hint(p,"底色可以单独调节。原生材质保留系统背景效果。");
        Slider(p,"文字不透明度",draft.typography.textOpacity,.4,1,.01,v=>draft.typography.textOpacity=v);
        Slider(p,"界面缩放",draft.window.scale,.6,2,.05,v=>draft.window.scale=v);
        DockPanel? capsuleSizeRow=null;
        Check(p,"胶囊尺寸自定义",draft.layout.customCapsuleSize,value=>
        {
            draft.layout.customCapsuleSize=value;
            if(capsuleSizeRow!=null)capsuleSizeRow.IsEnabled=value;
        },live:true);
        capsuleSizeRow=Slider(p,"胶囊缩放倍率",draft.layout.capsuleScale,.6,2,.05,v=>draft.layout.capsuleScale=v);
        capsuleSizeRow.IsEnabled=draft.layout.customCapsuleSize;
        Slider(p,"圆角偏好",draft.window.cornerRadius,0,32,1,v=>draft.window.cornerRadius=(int)v);
        Slider(p,"胶囊字号",draft.typography.size,8,24,1,v=>draft.typography.size=v);
        Slider(p,"面板数字字号",draft.typography.numberSize,12,36,1,v=>draft.typography.numberSize=v);
        var font = Entry(p,"数字字体",draft.typography.family,s=>draft.typography.family=s);
        font.LostKeyboardFocus += (_,_) => { if(draft.typography.family.Length > 0) Live(); };
        var actions = new WrapPanel(); p.Children.Add(actions);
        actions.Children.Add(Button("导入主题预览",Import));
        actions.Children.Add(Button("导出 .hudtheme",Export));
        actions.Children.Add(Button("预览完整面板",()=>{draft.window.mode=draft.window.mode=="Full"?"Capsule":"Full";Live();}));
        actions.Children.Add(Button("恢复默认外观",()=>{ApplyTheme(new()); Live(); RebuildTabs();}));
        var contrast = new TextBlock { Margin = new(0,8,0,8), TextWrapping=TextWrapping.Wrap };
        void UpdateContrast()
        {
            var bg = Brush(draft.colors.background).Color;
            double a = Luminance(bg), b = Luminance(Brush(draft.colors.text).Color), s = Luminance(Brush(draft.colors.subText).Color);
            contrast.Text = $"实色对比度   正文 {Ratio(a,b):0.00}:1   次级文字 {Ratio(a,s):0.00}:1";
            contrast.Background = Brush(draft.colors.background); contrast.Foreground = Brush(draft.colors.text);
        }
        UpdateContrast(); p.Children.Add(contrast);
        foreach (var pair in new[]{("底板","background"),("正文","text"),("次级文字","subText"),("下载","netDown"),("上传","netUp"),
            ("处理器","cpu"),("显卡","gpu"),("告警","danger"),("分隔线","divider"),("强调色","accent")})
        {
            var property = typeof(Palette).GetProperty(pair.Item2)!;
            var input = new TextBox {Text=(string)property.GetValue(draft.colors)!,Padding=new(5,2,5,2)};
            var controls=new DockPanel();var pick=Button("屏幕取色",()=>PickColor(input));
            DockPanel.SetDock(pick,Dock.Right);controls.Children.Add(pick);controls.Children.Add(input);Row(p,pair.Item1+"颜色",controls);
            if (pair.Item2=="background") Hint(p,"输入 #RRGGBB、R,G,B 或 HSV(H,S,V)，S 和 V 用 0–100。");
            input.LostKeyboardFocus += (_,_) =>
            {
                string val = input.Text.Trim();
                if (TryColor(val,out string hex)) { property.SetValue(draft.colors,hex); input.Text=hex; Live(); UpdateContrast(); }
                else input.Text=(string)property.GetValue(draft.colors)!;
            };
            input.KeyDown+=(_,e)=>{if(e.Key==Key.Enter)pick.Focus();};
        }
    }
    static bool TryColor(string value,out string hex)
    {
        hex = value;
        if (System.Text.RegularExpressions.Regex.IsMatch(value,@"^#(?:[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$")) return true;
        if(value.StartsWith("HSV(",StringComparison.OrdinalIgnoreCase)&&value.EndsWith(')'))
        {
            var hsv=value[4..^1].Split(',');
            if(hsv.Length!=3||!double.TryParse(hsv[0],CultureInfo.InvariantCulture,out double h)||
               !double.TryParse(hsv[1],CultureInfo.InvariantCulture,out double s)||!double.TryParse(hsv[2],CultureInfo.InvariantCulture,out double v)||
               !double.IsFinite(h)||!double.IsFinite(s)||!double.IsFinite(v)||s is <0 or >100||v is <0 or >100)return false;
            h=((h%360)+360)%360/60;
            double c=v*s/10000,x=c*(1-Math.Abs(h%2-1)),m=v/100-c;
            var (r,g,b)=(int)h switch {0=>(c,x,0d),1=>(x,c,0d),2=>(0d,c,x),3=>(0d,x,c),4=>(x,0d,c),_=>(c,0d,x)};
            hex=$"#{(int)Math.Round((r+m)*255):X2}{(int)Math.Round((g+m)*255):X2}{(int)Math.Round((b+m)*255):X2}";
            return true;
        }
        var parts = value.Split(',').Select(x => x.Trim()).ToArray();
        if (parts.Length!=3 || !parts.All(x=>byte.TryParse(x,out _))) return false;
        hex = "#" + string.Concat(parts.Select(x=>byte.Parse(x).ToString("X2"))); return true;
    }
    async void PickColor(TextBox input)
    {
        status.Text="两秒后采集鼠标指针处的屏幕颜色";
        await System.Threading.Tasks.Task.Delay(2000);
        if(!IsVisible)return;
        try
        {
            var point=System.Windows.Forms.Cursor.Position;
            using var bitmap=new System.Drawing.Bitmap(1,1);
            using var graphics=System.Drawing.Graphics.FromImage(bitmap);
            graphics.CopyFromScreen(point.X,point.Y,0,0,bitmap.Size);
            var color=bitmap.GetPixel(0,0);
            input.Focus();input.Text=$"#{color.R:X2}{color.G:X2}{color.B:X2}";tabs.Focus();
        }
        catch(Exception ex){status.Text=ex.Message;}
    }
    static double Ratio(double a,double b)=>(Math.Max(a,b)+.05)/(Math.Min(a,b)+.05);
    static double Luminance(Color c)
    {
        static double Linear(byte channel) { double x = channel / 255d; return x <= .04045 ? x / 12.92 : Math.Pow((x+.055)/1.055,2.4); }
        return .2126*Linear(c.R)+.7152*Linear(c.G)+.0722*Linear(c.B);
    }
    void Layout(StackPanel p)
    {
        Slider(p,"完整面板内容宽度",draft.layout.panelWidth,250,640,2,v=>draft.layout.panelWidth=(int)v);
        Slider(p,"卡片内边距",draft.layout.cardPadding,4,24,1,v=>draft.layout.cardPadding=(int)v);
        Slider(p,"卡片间距",draft.layout.cardGap,0,24,1,v=>draft.layout.cardGap=(int)v);
        Check(p,"处理器与显卡卡片分行",draft.layout.stackCards,v=>draft.layout.stackCards=v,true);
        Check(p,"保持置顶",draft.window.topmost,v=>draft.window.topmost=v,true);
        Check(p,"锁定后点击穿透",draft.window.clickThrough,v=>draft.window.clickThrough=v,true);
        Check(p,"拖动后吸附工作区边缘",draft.window.snapToEdges,v=>draft.window.snapToEdges=v);
        Check(p,"当前屏幕有全屏应用时隐藏",draft.window.hideOnFullscreen,v=>draft.window.hideOnFullscreen=v);
        var modules = new StackPanel();
        string filterText = "";
        Entry(p,"搜索模块","",value => { filterText = value; Populate(value); });
        p.Children.Add(modules); Populate("");
        void Populate(string filter)
        {
            modules.Children.Clear();
            foreach (var m in draft.modules.OrderBy(x=>x.order))
            {
                string name = Names.ElementAtOrDefault(Array.IndexOf(Ids,m.id)) ?? m.id;
                if (!name.Contains(filter,StringComparison.CurrentCultureIgnoreCase)) continue;
                var row = new DockPanel();
                var move = new StackPanel { Orientation=Orientation.Horizontal };
                move.Children.Add(Button("上移",()=>Move(m.id,-1)));
                move.Children.Add(Button("下移",()=>Move(m.id,1)));
                DockPanel.SetDock(move,Dock.Right); row.Children.Add(move);
                var check = new CheckBox { Content=name, IsChecked=m.visible, VerticalAlignment=VerticalAlignment.Center };
                check.Click+=(_,_)=>{draft.modules=draft.modules.Select(x=>x.id==m.id?x with {visible=check.IsChecked==true}:x).ToArray();Live();};
                row.Children.Add(check); modules.Children.Add(row);
            }
        }
        void Move(string id,int delta)
        {
            var ordered=draft.modules.OrderBy(m=>m.order).ToArray();
            int i=Array.FindIndex(ordered,m=>m.id==id), j=i+delta;
            if (i<0||j<0||j>=ordered.Length) return;
            (ordered[i],ordered[j])=(ordered[j],ordered[i]); draft.modules=ordered.Select((m,k)=>m with {order=k}).ToArray();
            Live();Populate(filterText);
        }
    }
    void Sensors(StackPanel p)
    {
        var cards=hud.Gpus;
        if(cards.Length==0) Hint(p,"正在枚举显卡。驱动可用后重新打开本页可刷新列表。");
        else Choice(p,"显卡适配器",cards,Math.Clamp(draft.gpuIndex,0,cards.Length-1),i=>{draft.gpuIndex=i;Live();});
        Slider(p,"CPU 告警温度 °C",draft.thresholds.cpuTemp,50,110,1,v=>draft.thresholds.cpuTemp=v);
        Slider(p,"GPU 告警温度 °C",draft.thresholds.gpuTemp,50,110,1,v=>draft.thresholds.gpuTemp=v);
        Slider(p,"恢复温差 °C",draft.thresholds.recovery,1,30,1,v=>draft.thresholds.recovery=v);
        Slider(p,"提醒冷却秒数",draft.thresholds.cooldown,0,600,5,v=>draft.thresholds.cooldown=(int)v);
        Check(p,"启用托盘温度通知",draft.thresholds.notify,v=>draft.thresholds.notify=v);
        Hint(p,"处理器逻辑占用使用 Windows 性能计数器。显卡传感器来源显示在完整面板。");
    }
    void Networks(StackPanel p)
    {
        Check(p,"保存今日累计和峰值",draft.network.trackTraffic,v=>draft.network.trackTraffic=v);
        Hint(p,"自动模式跟随 IPv4 路由。选中多块网卡时显示字节合计。");
        try
        {
            foreach(var n in NetworkMeter.Available())
                Check(p,n.Name+"  ·  "+n.Description,draft.network.interfaces.Contains(n.Id),v=>draft.network.interfaces=
                    (v?draft.network.interfaces.Append(n.Id):draft.network.interfaces.Where(id=>id!=n.Id)).Distinct().ToArray());
        }
        catch(Exception ex){Hint(p,ex.Message);}
        Entry(p,"ICMP 目标",draft.network.pingTarget,s=>draft.network.pingTarget=s);
        Hint(p,"输入 gateway 使用网关，也可输入主机名或 IP。");
    }
    void Hotkeys(StackPanel p)
    {
        Entry(p,"显隐",draft.hotkeys.toggleVisible,s=>draft.hotkeys.toggleVisible=s);
        Entry(p,"置顶",draft.hotkeys.toggleTopmost,s=>draft.hotkeys.toggleTopmost=s);
        Entry(p,"锁定 / 解锁",draft.hotkeys.toggleClickThrough,s=>draft.hotkeys.toggleClickThrough=s);
        Entry(p,"打开设置",draft.hotkeys.openSettings,s=>draft.hotkeys.openSettings=s);
        Hint(p,"快捷键格式示例 Ctrl+Alt+H。保存后在底部查看冲突。");
        Check(p,"登录 Windows 后启动",draft.startup.autoStart,v=>draft.startup.autoStart=v);
    }
    void About(StackPanel p)
    {
        Hint(p,"PerfHud · Windows 桌面性能悬浮窗");
        Hint(p,Settings.Config);
        p.Children.Add(Button("复制系统信息",()=>{
            Clipboard.SetText($"PerfHud\r\nWindows {Environment.OSVersion.Version}\r\n{MachineMeter.CpuName}\r\n{string.Join("\r\n",hud.Gpus)}");
            status.Text="系统信息已复制";
        }));
    }
    void Save()
    {
        try
        {
            foreach(var key in new[]{draft.hotkeys.toggleVisible,draft.hotkeys.toggleTopmost,draft.hotkeys.toggleClickThrough,draft.hotkeys.openSettings})
                if(new KeyGestureConverter().ConvertFromInvariantString(key) is not KeyGesture gesture || gesture.Modifiers==ModifierKeys.None)
                    throw new FormatException("请输入包含修饰键的快捷键。");
            Live();
            if(draft.startup.autoStart!=original.startup.autoStart)
            {
                using var run=Registry.CurrentUser.CreateSubKey(RunKey);
                if(draft.startup.autoStart)run.SetValue("PerfHud","\""+Environment.ProcessPath+"\"");
                else run.DeleteValue("PerfHud",false);
            }
            hud.Save(); hud.ReportHotkeyConflicts(); accepted=true; Close();
        }
        catch(Exception ex){status.Text=ex.Message;}
    }
    void ApplyTheme(Settings from)
    {
        draft.profile=from.profile; draft.colors=from.colors; draft.typography=from.typography;
        draft.window.material=from.window.material; draft.window.opacity=from.window.opacity;
        draft.window.cornerRadius=from.window.cornerRadius; draft.window.scale=from.window.scale;
        draft.window.tintColor=from.window.tintColor; draft.modules=from.modules;draft.layout=from.layout;
    }
    void Import()
    {
        var d=new OpenFileDialog{Filter="PerfHud 主题|*.hudtheme"};
        if(d.ShowDialog(this)!=true)return;
        try{ApplyTheme(Settings.Decode(File.ReadAllText(d.FileName)));Live();RebuildTabs();}
        catch(Exception ex){status.Text=ex.Message;}
    }
    void Export()
    {
        var d=new SaveFileDialog{Filter="PerfHud 主题|*.hudtheme",DefaultExt=".hudtheme",FileName=draft.profile};
        if(d.ShowDialog(this)!=true)return;
        try
        {
            var theme=new{version=1,draft.profile,draft.colors,draft.typography,draft.modules,draft.layout,
                window=new{draft.window.material,draft.window.opacity,draft.window.cornerRadius,draft.window.scale,draft.window.tintColor}};
            Settings.Atomic(d.FileName,JsonSerializer.Serialize(theme,Settings.Json));status.Text="主题已导出";
        }
        catch(Exception ex){status.Text=ex.Message;}
    }
}

