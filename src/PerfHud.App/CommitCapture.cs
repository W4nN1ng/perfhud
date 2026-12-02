using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PerfHud.Core;

namespace PerfHud.App;

// Captures only PerfHud's own rendered client area from the running Release application.
static class CommitCapture
{
    public static async void Run(Hud hud,string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            await Task.Delay(300);
            var preview=Settings.Decode(hud.C.Encode());
            preview.window.hideOnFullscreen=false;
            preview.window.clickThrough=false;
            preview.window.material="Solid";
            preview.window.mode="Capsule";
            hud.Edit(preview);
            for(int i=0;i<20 && (hud.Commit.Capsule=="—" || hud.Commit.Details.Contains("正在读取"));i++)
                await Task.Delay(250);
            await Task.Delay(9000);

            Capture((FrameworkElement)hud.ActiveSurface.Content,Path.Combine(folder,"提交内存-胶囊.png"));
            var texts=Descendants<TextBlock>(hud.ActiveSurface).Select(t=>t.Text);
            var graphCounts=Descendants<Chart>(hud.ActiveSurface).Select(c=>c.LoadPoints?.Length??c.CommitPoints?.Length??c.Points.Length);
            File.WriteAllLines(Path.Combine(folder,"胶囊-实机读数.txt"),
                texts.Prepend(DateTime.Now.ToString("O")).Append("趋势样本数 "+string.Join(" / ",graphCounts)));
            double originalWidth=hud.ActiveSurface.ActualWidth,originalHeight=hud.ActiveSurface.ActualHeight;
            hud.OpenSettings();
            var appearance=Application.Current.Windows.OfType<Options>().Single();
            await VerifyAppearance(hud,appearance,folder);
            var toggle=Descendants<CheckBox>(appearance).Single(c=>Equals(c.Content,"胶囊尺寸自定义"));
            var size=Descendants<Slider>(appearance).Single(s=>System.Windows.Automation.AutomationProperties.GetName(s)=="胶囊缩放倍率");
            if(size.IsEnabled) throw new InvalidOperationException("默认关闭自定义尺寸时，滑块应禁用");
            toggle.IsChecked=true;
            toggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if(!size.IsEnabled) throw new InvalidOperationException("打开自定义尺寸后滑块应可用");
            size.Value=.75;
            await Task.Delay(350);
            double ratio=hud.ActiveSurface.ActualWidth/originalWidth;
            if(Math.Abs(ratio-.75)>.025) throw new InvalidOperationException($"胶囊未应用缩放，实测倍率 {ratio:0.000}");
            Capture(hud.ActiveSurface,Path.Combine(folder,"胶囊-75.png"));
            Capture(appearance,Path.Combine(folder,"胶囊-尺寸设置.png"),appearance.Background);
            File.AppendAllText(Path.Combine(folder,"胶囊-实机读数.txt"),
                $"窗口默认 {originalWidth:0} × {originalHeight:0} DIP，75% 预览 {hud.ActiveSurface.ActualWidth:0} × {hud.ActiveSurface.ActualHeight:0} DIP\n");
            appearance.Close();
            await Task.Delay(200);
            if(hud.C.layout.customCapsuleSize || Math.Abs(hud.ActiveSurface.ActualWidth-originalWidth)>2)
                throw new InvalidOperationException("取消设置后胶囊未恢复原尺寸");
            preview.window.mode="Full";
            hud.Edit(preview);
            Descendants<Expander>(hud.ActiveSurface).Single(e=>Equals(e.Header,"内存详情")).IsExpanded=true;
            await Task.Delay(6500);
            Capture((FrameworkElement)hud.ActiveSurface.Content,Path.Combine(folder,"提交内存-面板.png"));

            hud.OpenSettings();
            var options=Application.Current.Windows.OfType<Options>().Single();
            var tabs=Descendants<TabControl>(options).Single();
            tabs.SelectedItem=tabs.Items.OfType<TabItem>().Single(item=>Equals(item.Header,"内存"));
            await Task.Delay(650);
            var button=Descendants<Button>(options).Single(b=>Equals(b.Content,"刷新页面文件配置"));
            var peer=new System.Windows.Automation.Peers.ButtonAutomationPeer(button);
            var invocation=(System.Windows.Automation.Provider.IInvokeProvider)peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke);
            invocation.Invoke();
            await Task.Delay(700);
            for(int i=0;i<12 && hud.Commit.Details.Contains("正在读取");i++)await Task.Delay(250);
            var reading=hud.Commit;
            var content=Descendants<TextBlock>(options).Single(t=>t.Text.StartsWith("胶囊预览",StringComparison.Ordinal));
            bool consistent=content.Text.Contains(reading.Capsule,StringComparison.Ordinal) &&
                Descendants<TextBlock>(hud.ActiveSurface).Any(t=>t.Text==reading.Current);
            if(!consistent)
            {
                await Task.Delay(240);
                reading=hud.Commit;
                consistent=content.Text.Contains(reading.Capsule,StringComparison.Ordinal) &&
                    Descendants<TextBlock>(hud.ActiveSurface).Any(t=>t.Text==reading.Current);
            }
            Capture(options,Path.Combine(folder,"提交内存-设置预览.png"),options.Background);
            File.WriteAllText(Path.Combine(folder,"提交内存-实机读数.txt"),
                $"{DateTime.Now:O}\n设置与面板来自同一快照并显示一致 {consistent}\n{reading.Capsule}\n{reading.Main}\n{reading.Basis}\n{reading.Estimate}\n{reading.Current}\n{reading.Details}");
            Application.Current.Shutdown(consistent?0:1);
        }
        catch(Exception ex)
        {
            File.WriteAllText(Path.Combine(folder,"提交内存-截图错误.txt"),ex.ToString());
            Application.Current.Shutdown(1);
        }
    }

    static async Task VerifyAppearance(Hud hud,Options options,string folder)
    {
        ComboBox Choice(string title)=>Descendants<ComboBox>(options).Single(box=>
            System.Windows.Automation.AutomationProperties.GetName(box)==title);
        var steps=new List<string>();
        for(int round=0;round<2;round++)
            foreach(int i in new[]{1,2,3,0})
            {
                Choice("主题预设").SelectedIndex=i;
                await options.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ContextIdle);
                if(hud.C.profile!=Settings.Names[i] || Choice("主题预设").SelectedIndex!=i ||
                    hud.ActiveSurface.Content is not Border { Background: SolidColorBrush fill } ||
                    fill.Color!=(Color)ColorConverter.ConvertFromString(Settings.Theme(i).background))
                    throw new InvalidOperationException("主题切换后界面与配置不一致");
                steps.Add("通过  "+Settings.Names[i]);
            }
        var opacity=Descendants<Slider>(options).Single(s=>
            System.Windows.Automation.AutomationProperties.GetName(s)=="底色不透明度");
        byte RenderAlpha(double value)
        {
            opacity.Value=value;
            var layer=hud.ActiveSurface;
            if(!layer.AllowsTransparency)throw new InvalidOperationException("纯色底板未使用透明合成");
            var rendered=Render(layer,null);
            byte[] pixel=new byte[4];
            rendered.CopyPixels(new Int32Rect(rendered.PixelWidth/2,1,1,1),pixel,4,0);
            if(layer.Opacity!=1)
                throw new InvalidOperationException("底色调整改变了整个窗口的不透明度");
            return pixel[3];
        }
        byte low=RenderAlpha(.25);
        byte high=RenderAlpha(.85);
        if(Math.Abs(low-64)>3 || Math.Abs(high-217)>3)
            throw new InvalidOperationException($"底色没有应用预期透明度，实测 Alpha {low} / {high}");
        steps.Add($"通过  纯色底板 25% / 85% 实测 Alpha {low} / {high}");
        Capture(hud.ActiveSurface,Path.Combine(folder,"底色-85.png"));
        opacity.Value=.25;
        Capture(hud.ActiveSurface,Path.Combine(folder,"底色-25.png"));
        foreach(int i in new[]{0,1,2})
        {
            var material=Choice("底板材质");
            material.SelectedIndex=i;
            if(!hud.ActiveSurface.IsVisible || hud.ActiveSurface.Content is not Border { Background.Opacity: .25 })
                throw new InvalidOperationException("切换材质后未保留底色透明度");
            steps.Add($"通过  切换 {material.SelectedItem}，当前底板 {hud.Material}，底色仍为 25%");
        }
        Choice("底板材质").SelectedIndex=3;
        // The overlay may be locked while a separate settings window remains editable.
        var locked=Settings.Decode(hud.C.Encode());
        locked.window.clickThrough=true;
        hud.Edit(locked);
        if(!hud.ActiveSurface.AllowsTransparency || hud.ActiveSurface.Content is not Border { Background.Opacity: .25 })
            throw new InvalidOperationException("穿透模式未保留底色透明度");
        steps.Add("通过  点击穿透保留底色不透明度");
        locked.window.clickThrough=false;
        hud.Edit(locked);
        File.WriteAllLines(Path.Combine(folder,"外观修复-验收.txt"),steps);
    }

    static IEnumerable<T> Descendants<T>(DependencyObject element) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(element);i++)
        {
            var child=VisualTreeHelper.GetChild(element,i);
            if(child is T item)yield return item;
            foreach(var nested in Descendants<T>(child))yield return nested;
        }
    }

    static void Capture(FrameworkElement visual,string path,Brush? background=null)
    {
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(Render(visual,background)));
        using var stream=File.Create(path);
        png.Save(stream);
    }

    static RenderTargetBitmap Render(FrameworkElement visual,Brush? background)
    {
        visual.UpdateLayout();
        var dpi=VisualTreeHelper.GetDpi(visual);
        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth*dpi.DpiScaleX),
            (int)Math.Ceiling(visual.ActualHeight*dpi.DpiScaleY),dpi.PixelsPerInchX,dpi.PixelsPerInchY,PixelFormats.Pbgra32);
        var drawing=new DrawingVisual();
        using(var context=drawing.RenderOpen())
        {
            var bounds=new Rect(0,0,visual.ActualWidth,visual.ActualHeight);
            if(background!=null)context.DrawRectangle(background,null,bounds);
            var brush=new VisualBrush(visual) { Stretch=Stretch.Fill, ViewboxUnits=BrushMappingMode.Absolute,Viewbox=bounds };
            context.DrawRectangle(brush,null,bounds);
        }
        bitmap.Render(drawing);
        return bitmap;
    }
}

