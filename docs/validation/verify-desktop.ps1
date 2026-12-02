$ErrorActionPreference='Stop'
. "$PSScriptRoot/window-tools.ps1"
$root=(Resolve-Path "$PSScriptRoot/../..").Path
$exe="$root/publish/win-x64/PerfHud.exe"
$shot="$root/docs/screenshots"
$log="$PSScriptRoot/desktop-checks.txt"
$test=Join-Path $env:TEMP ('PerfHud-desktop-'+(Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Force $test | Out-Null
$env:PERFHUD_DATA_DIR=$test
@{version=1;window=@{hideOnFullscreen=$false}} | ConvertTo-Json | Set-Content "$test/config.json"
$pointer=[Windows.Forms.Cursor]::Position
$pwsh=(Get-Process -Id $PID).Path
$hud=$probe=$null
"日期 $(Get-Date -Format o)；配置 $test" | Set-Content $log
function Test-Step([string]$name,[bool]$ok,[string]$details=''){
    Write-Output ('{0,-5} {1} {2}' -f $(if($ok){'通过'}else{'失败'}),$name,$details) | Tee-Object -FilePath $log -Append
}
function Wait-For([scriptblock]$check,[int]$ms=4000){
    $deadline=[DateTime]::UtcNow.AddMilliseconds($ms)
    do{if(&$check){return $true};Start-Sleep -Milliseconds 40}while([DateTime]::UtcNow -lt $deadline)
    return $false
}
function Click-Hud([IntPtr]$clickedWindow=$h) {
    $r=New-Object HudWin+Rect
    $old=[HudWin]::SetThreadDpiAwarenessContext([IntPtr](-4))
    try {
        [void][HudWin]::GetWindowRect($clickedWindow,[ref]$r)
        [void][HudWin]::SetCursorPos($r.X+44,$r.Y+20)
        $script:hitId=[HudWin]::HitPid($r.X+44,$r.Y+20)
        [HudWin]::mouse_event(2,0,0,0,0); [HudWin]::mouse_event(4,0,0,0,0)
    } finally {[void][HudWin]::SetThreadDpiAwarenessContext($old)}
}
function Start-Target([bool]$full) {
    $arg="-NoProfile -ExecutionPolicy Bypass -File ""$PSScriptRoot/click-target.ps1"" -Signal ""$test/click.txt"""
    if($full){$arg+=" -Fullscreen"}
    $script:probe=Start-Process -FilePath $pwsh -ArgumentList $arg -WindowStyle Hidden -PassThru
    $null=Wait-For { [HudWin]::IsWindowVisible([HudWin]::FindOwned($probe.Id,'PerfHud 验收靶窗')) }
    $target=[HudWin]::FindOwned($probe.Id,'PerfHud 验收靶窗')
    if($target -eq [IntPtr]::Zero){throw '测试目标窗口启动失败'}
    [void][HudWin]::SetForegroundWindow($target)
    $target
}
function Close-Target([IntPtr]$target){
    [void][HudWin]::PostMessage($target,0x10,0,0)
    $null=$probe.WaitForExit(3000)
}
try {
    $clock=[Diagnostics.Stopwatch]::StartNew()
    $hud=Start-Process $exe -PassThru
    $ready=Wait-For {[HudWin]::IsWindowVisible([HudWin]::FindOwned($hud.Id,'PerfHud'))}
    $h=[HudWin]::FindOwned($hud.Id,'PerfHud')
    Test-Step '自包含发布目录首次出现窗口' ($ready -and $clock.Elapsed.TotalSeconds -lt 3) ('{0:0.000} 秒' -f $clock.Elapsed.TotalSeconds)
    if($h -eq [IntPtr]::Zero){throw '发布程序没有可操作窗口'}
    Start-Sleep -Milliseconds 1600
    Save-HudShot PerfHud "$shot/01-胶囊.png"
    Click-Hud
    $expanded=Wait-For { (Get-Content "$test/config.json" -Raw | ConvertFrom-Json).window.mode -eq 'Full' }
    Test-Step '单击胶囊展开完整面板' $expanded
    Start-Sleep -Milliseconds 3800
    Save-HudShot PerfHud "$shot/02-完整面板.png"
    Send-HudKey S
    $settingsReady=Wait-For { [HudWin]::IsWindowVisible([HudWin]::FindOwned($hud.Id,'PerfHud 设置')) }
    Test-Step 'Ctrl+Alt+S 打开独立设置窗' $settingsReady
    if($settingsReady){
        Start-Sleep -Milliseconds 350
        Save-HudShot 'PerfHud 设置' "$shot/03-独立设置.png"
        [void][HudWin]::PostMessage([HudWin]::FindOwned($hud.Id,'PerfHud 设置'),0x10,0,0)
        Start-Sleep -Milliseconds 400
    }
    $config=Get-Content "$test/config.json" -Raw | ConvertFrom-Json
    $config.window.mode='Capsule'
    $config.hotkeys.toggleClickThrough='Ctrl+Alt+F9'
    $config | ConvertTo-Json -Depth 16 | Set-Content "$test/config.json"
    Start-Sleep -Milliseconds 800
    $target=Start-Target $false
    Start-Sleep -Milliseconds 450
    Send-HudKey 0x78
    $locked=Wait-For { (Get-Content "$test/config.json" -Raw | ConvertFrom-Json).window.clickThrough }
    $lockVisible=Wait-For { [HudWin]::IsWindowVisible([HudWin]::FindOwned($hud.Id,'PerfHud 锁定')) }
    $passHandle=[HudWin]::FindOwned($hud.Id,'PerfHud 锁定')
    Click-Hud $passHandle
    $clicked=Wait-For { Test-Path "$test/click.txt" }
    Test-Step '重绑 Ctrl+Alt+F9 后锁定及点击穿透到独立进程' ($locked -and $lockVisible -and $clicked) ("锁定 $locked；可见 $lockVisible；收到点击 $clicked；命中 $hitId；目标 $($probe.Id)；HUD $($hud.Id)；样式 0x{0:X}" -f [HudWin]::GetWindowLongW($passHandle,-20))
    Send-HudKey 0x78
    $unlocked=Wait-For { !(Get-Content "$test/config.json" -Raw | ConvertFrom-Json).window.clickThrough }
    Click-Hud
    $expanded=Wait-For { (Get-Content "$test/config.json" -Raw | ConvertFrom-Json).window.mode -eq 'Full' }
    Test-Step '重绑 Ctrl+Alt+F9 后解锁及重新展开' ($unlocked -and $expanded)
    Close-Target $target
    Send-HudKey H
    Test-Step 'Ctrl+Alt+H 隐藏' (Wait-For { ![HudWin]::IsWindowVisible($h) })
    $second=Start-Process $exe -PassThru
    Test-Step '再次启动唤起现有实例' ((Wait-For { [HudWin]::IsWindowVisible($h) }) -and $second.WaitForExit(2000))
    $config=Get-Content "$test/config.json" -Raw | ConvertFrom-Json
    $config.window.hideOnFullscreen=$true
    $config | ConvertTo-Json -Depth 16 | Set-Content "$test/config.json"
    $target=Start-Target $true
    Test-Step '目标屏全屏时自动隐藏' (Wait-For { ![HudWin]::IsWindowVisible($h) })
    $targetNormal=Start-Target $false
    Test-Step '全屏退至普通窗口后自动恢复' (Wait-For { [HudWin]::IsWindowVisible($h) })
    [void][HudWin]::PostMessage($target,0x10,0,0)
    Close-Target $targetNormal
    $config=Get-Content "$test/config.json" -Raw | ConvertFrom-Json
    $config.window.hideOnFullscreen=$false
    $original=$config.window.scale
    $r=New-Object HudWin+Rect
    [void][HudWin]::GetWindowRect($h,[ref]$r);$before=$r.R-$r.X
    $config.window.scale=1.2
    $tmp="$test/config-new.json"
    $config | ConvertTo-Json -Depth 16 | Set-Content $tmp
    $change=[Diagnostics.Stopwatch]::StartNew()
    [IO.File]::Move($tmp,"$test/config.json",$true)
    $resized=Wait-For { $n=New-Object HudWin+Rect;[void][HudWin]::GetWindowRect($h,[ref]$n);($n.R-$n.X) -ne $before } 1000
    Test-Step '合法配置原子替换一秒内生效' $resized ('{0:0.000} 秒' -f $change.Elapsed.TotalSeconds)
    [void][HudWin]::GetWindowRect($h,[ref]$r);$before=$r.R-$r.X
    '{x' | Set-Content "$test/config.json"
    Start-Sleep -Milliseconds 800
    [void][HudWin]::GetWindowRect($h,[ref]$r)
    Test-Step '非法 JSON 文件保留并继续使用上次配置' (($r.R-$r.X) -eq $before -and (Get-Content "$test/config.json" -Raw).Trim() -eq '{x')
    $config.window.scale=$original
    $profiles=Get-Content "$PSScriptRoot/themes.json" -Raw | ConvertFrom-Json
    $i=0
    foreach($theme in $profiles){
        $i++
        $config.profile=$theme.profile
        $config.colors=$theme.colors
        foreach($mode in @('Capsule','Full')){
            $config.window.mode=$mode
            $config | ConvertTo-Json -Depth 16 | Set-Content "$test/config.json"
            Start-Sleep -Milliseconds 1100
            Save-HudShot PerfHud "$shot/主题-$i-$mode.png"
        }
    }
} finally{
    [Windows.Forms.Cursor]::Position=$pointer
    if($probe -and !$probe.HasExited){$target=[HudWin]::FindOwned($probe.Id,'PerfHud 验收靶窗');if($target -ne [IntPtr]::Zero){Close-Target $target}}
    if($hud -and !$hud.HasExited -and $h -ne [IntPtr]::Zero){[void][HudWin]::PostMessage($h,0x10,0,0);Test-Step '发布程序正常退出' $hud.WaitForExit(6000)}
    if(Test-Path "$test/errors.log"){Get-Content "$test/errors.log" | Add-Content $log}
}

