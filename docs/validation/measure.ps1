param(
    [ValidateSet('ThreeStates','Capsule','Full','Hidden','Endurance')] [string]$Run='ThreeStates',
    [int]$WarmupSeconds=120,
    [int]$ObservationSeconds=300,
    [int]$EnduranceSeconds=3600,
    [int]$StepSeconds=5,
    [string]$Executable
)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/window-tools.ps1"
if(!$Executable){$Executable=Join-Path $PSScriptRoot '../../publish/win-x64/PerfHud.exe'}
$Executable=(Resolve-Path $Executable).Path
$stamp=Get-Date -Format 'yyyyMMdd-HHmmss'
$log=Join-Path $PSScriptRoot "perf-$Run-$stamp.csv"
$info=Join-Path $PSScriptRoot "perf-$Run-$stamp.txt"
$testData=Join-Path $env:TEMP "PerfHud-bench-$stamp-$Run"
$env:PERFHUD_DATA_DIR=$testData
New-Item -ItemType Directory -Path $testData -Force | Out-Null
$hash=(Get-FileHash $Executable).Hash
$dllHash=(Get-FileHash (Join-Path (Split-Path $Executable) 'PerfHud.dll')).Hash
"开始 $(Get-Date -Format o)；$Run；预热 $WarmupSeconds 秒；间隔 $StepSeconds 秒；EXE SHA-256 $hash；DLL SHA-256 $dllHash" | Set-Content $info
Get-CimInstance Win32_Processor | Select-Object Name,NumberOfLogicalProcessors | Out-String | Add-Content $info
Get-CimInstance Win32_VideoController | Select-Object Name,DriverVersion | Out-String | Add-Content $info
$previous=$null
$p=$null
function Sample($state,$phase,$seconds) {
    $boundary=$watch.Elapsed.TotalSeconds+$seconds
    do {
        $p.Refresh()
        $cpu=$p.TotalProcessorTime.TotalSeconds
        $elapsed=$watch.Elapsed.TotalSeconds
        $usage=if($script:previous -and $elapsed -gt $script:previous.wall){100*($cpu-$script:previous.cpu)/($elapsed-$script:previous.wall)}else{$null}
        [pscustomobject]@{
            wall=[math]::Round($elapsed,4); local=(Get-Date -Format o); state=$state; phase=$phase;
            cpu=$cpu; equivalent_core_percent=$usage; working_mib=[math]::Round($p.WorkingSet64/1MB,3);
            private_mib=[math]::Round($p.PrivateMemorySize64/1MB,3); threads=$p.Threads.Count; handles=$p.HandleCount
        } | Export-Csv $log -NoTypeInformation -Append
        $script:previous=@{wall=$elapsed;cpu=$cpu}
        if($elapsed -ge $boundary){break}
        Start-Sleep -Milliseconds ([int]([Math]::Min($StepSeconds,$boundary-$elapsed)*1000))
    } while($true)
}
try{
    $mode=if($Run -in @('Endurance','Full')){'Full'}else{'Capsule'}
    $offset=switch($Run){'Full'{490};'Endurance'{940};default{740}}
    $config=@{version=1;window=@{mode=$mode;hideOnFullscreen=$false;position=@{x=2050;y=$offset}}}
    $config | ConvertTo-Json -Depth 5 | Set-Content "$testData/config.json"
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $p=Start-Process $Executable -PassThru
    $h=[IntPtr]::Zero
    for($i=0;$i -lt 240;$i++){
        $h=[HudWin]::FindOwned($p.Id,'PerfHud')
        if([HudWin]::IsWindowVisible($h)){break}
        Start-Sleep -Milliseconds 50
    }
    if(![HudWin]::IsWindowVisible($h)){throw '找不到发布版窗口'}
    "窗口初次可见秒数 $($watch.Elapsed.TotalSeconds)" | Add-Content $info
    if($Run -eq 'Endurance'){
        Sample Full warmup $WarmupSeconds
        Sample Full observe $EnduranceSeconds
    }elseif($Run -eq 'ThreeStates'){
        Sample Capsule warmup $WarmupSeconds
        Sample Capsule observe $ObservationSeconds
        $config.window.mode='Full'
        $config | ConvertTo-Json -Depth 5 | Set-Content "$testData/config.json"
        Sample Full warmup $WarmupSeconds
        Sample Full observe $ObservationSeconds
        [void][HudWin]::PostMessage($h,0x312,1,0)
        Start-Sleep -Milliseconds 250
        if([HudWin]::IsWindowVisible($h)){throw '隐藏状态切换失败'}
        Sample Hidden warmup $WarmupSeconds
        Sample Hidden observe $ObservationSeconds
    }else{
        if($Run -eq 'Hidden'){
            [void][HudWin]::PostMessage($h,0x312,1,0)
            Start-Sleep -Milliseconds 250
            if([HudWin]::IsWindowVisible($h)){throw '隐藏状态切换失败'}
        }
        Sample $Run warmup $WarmupSeconds
        Sample $Run observe $ObservationSeconds
    }
    "完成 $(Get-Date -Format o)" | Add-Content $info
}finally{
    if($p -and !$p.HasExited -and $h -ne [IntPtr]::Zero){[void][HudWin]::PostMessage($h,0x10,0,0);$null=$p.WaitForExit(5000)}
}

