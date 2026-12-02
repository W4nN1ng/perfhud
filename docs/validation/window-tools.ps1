Add-Type -AssemblyName System.Drawing, System.Windows.Forms
if (-not ('HudWin' -as [type])) {
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class HudWin {
  [StructLayout(LayoutKind.Sequential)] public struct Rect { public int X,Y,R,B; }
  [DllImport("user32", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
  public static IntPtr FindTitle(string title) { return FindWindow(null,title); }
  delegate bool Visit(IntPtr h, IntPtr v);
  [DllImport("user32")] static extern bool EnumWindows(Visit callback, IntPtr v);
  [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
  public static IntPtr FindOwned(int pid,string title) {
    IntPtr found=IntPtr.Zero;
    EnumWindows((h,v)=>{
      int other; GetWindowThreadProcessId(h,out other);
      if (other!=pid) return true;
      var text=new System.Text.StringBuilder(128);
      GetWindowText(h,text,128);
      if (text.ToString()!=title) return true;
      found=h; return false;
    },IntPtr.Zero);
    return found;
  }
  [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32")] public static extern bool GetWindowRect(IntPtr h, out Rect r);
  [DllImport("user32")] public static extern int GetWindowLongW(IntPtr h,int index);
  [StructLayout(LayoutKind.Sequential)] public struct Point { public int X,Y; }
  [DllImport("user32")] public static extern IntPtr WindowFromPoint(Point p);
  public static int HitPid(int x,int y) {
    int pid;
    GetWindowThreadProcessId(WindowFromPoint(new Point{X=x,Y=y}),out pid);
    return pid;
  }
  [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
  [DllImport("user32")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32")] public static extern void mouse_event(int flags, int dx, int dy, int data, IntPtr extra);
  [DllImport("user32")] public static extern void keybd_event(byte key, byte scan, int flags, IntPtr extra);
  [DllImport("user32")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
}
'@
}
function Get-HudWindow([string] $Title='PerfHud') { [HudWin]::FindTitle($Title) }
function Send-HudKey($Key) {
    $vk=if($Key -is [string]){[byte][char]$Key}else{[byte]$Key}
    $keys=@([byte]0x11,[byte]0x12,$vk)
    foreach($k in $keys){[HudWin]::keybd_event($k,0,0,[IntPtr]::Zero)}
    for($i=$keys.Count-1;$i-ge 0;$i--){[HudWin]::keybd_event($keys[$i],0,2,[IntPtr]::Zero)}
}
function Save-HudShot([string]$Title,[string]$File) {
    $old=[HudWin]::SetThreadDpiAwarenessContext([IntPtr](-4))
    try{
        $h=Get-HudWindow $Title
        $rect=New-Object HudWin+Rect
        if(!$h -or ![HudWin]::IsWindowVisible($h) -or ![HudWin]::GetWindowRect($h,[ref]$rect)){throw "窗口不可见 $Title"}
        $bmp=[Drawing.Bitmap]::new(($rect.R-$rect.X),($rect.B-$rect.Y))
        $g=[Drawing.Graphics]::FromImage($bmp)
        try{$g.CopyFromScreen($rect.X,$rect.Y,0,0,$bmp.Size);$bmp.Save($File,[Drawing.Imaging.ImageFormat]::Png)}
        finally{$g.Dispose();$bmp.Dispose()}
    }finally{[void][HudWin]::SetThreadDpiAwarenessContext($old)}
}

