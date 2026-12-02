using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Threading;
using PerfHud.Core;
namespace PerfHud.App;
static class Program{
    [STAThread]public static void Main(string[] args){
        string? capture=args is ["--capture-commit",var folder]?Path.GetFullPath(folder):null;
        if(capture!=null && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PERFHUD_DATA_DIR")))
            Environment.SetEnvironmentVariable("PERFHUD_DATA_DIR",Path.Combine(Path.GetTempPath(),"PerfHud-capture-"+Guid.NewGuid().ToString("N")));
        string instance=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Settings.Dir.ToUpperInvariant())))[..16];
        using var mutex=new Mutex(true,@"Local\PerfHud.Desktop."+instance,out bool first);
        using var signal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\PerfHud.Show."+instance);
        if(!first){signal.Set();return;}
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};var hud=new Hud();
        hud.Closed+=(_,_)=>app.Shutdown();
        if(capture!=null) hud.Loaded+=CaptureWhenReady;
        void CaptureWhenReady(object sender,RoutedEventArgs args)
        {
            hud.Loaded-=CaptureWhenReady;
            app.Dispatcher.BeginInvoke(()=>CommitCapture.Run(hud,capture!),DispatcherPriority.ApplicationIdle);
        }
        var waiter=ThreadPool.RegisterWaitForSingleObject(signal,(_,_)=>app.Dispatcher.BeginInvoke(hud.Recover),null,-1,false);
        try{app.Run(hud);}finally{waiter.Unregister(null);hud.Stop();}
    }
}
static class Native{
    [DllImport("user32")]public static extern int GetWindowLongW(IntPtr h,int id);
    [DllImport("user32")]public static extern int SetWindowLongW(IntPtr h,int id,int value);
    [DllImport("user32")]public static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
    [DllImport("user32")]public static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32")]public static extern IntPtr GetForegroundWindow();
    [DllImport("user32",CharSet=CharSet.Unicode)]public static extern int GetClassName(IntPtr h,System.Text.StringBuilder s,int n);
    [DllImport("user32")]public static extern bool GetWindowRect(IntPtr h,out RectI r);
    [DllImport("user32")]public static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
    [DllImport("user32")]public static extern uint GetDpiForWindow(IntPtr h);
    public struct RectI{public int left,top,right,bottom;}
    [DllImport("dwmapi")]public static extern int DwmSetWindowAttribute(IntPtr h,int key,ref int v,int size);
    public struct Margins{public int l,r,t,b;}
    [DllImport("dwmapi")]public static extern int DwmExtendFrameIntoClientArea(IntPtr h,ref Margins m);
}

