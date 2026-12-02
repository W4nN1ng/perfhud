$ErrorActionPreference='Stop'
. "$PSScriptRoot/window-tools.ps1"
$root=(Resolve-Path "$PSScriptRoot/../..").Path
$exe="$root/publish/win-x64/PerfHud.exe"
$env:PERFHUD_DATA_DIR=Join-Path $env:TEMP ('PerfHud-traffic-'+(Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory $env:PERFHUD_DATA_DIR | Out-Null
$adapter=Find-NetRoute -RemoteIPAddress '1.1.1.1' |
    Where-Object { $_.PSObject.Properties.Name -contains 'InterfaceAlias' } |
    Select-Object -First 1 -ExpandProperty InterfaceAlias
$nic=[Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() | Where-Object Name -eq $adapter | Select-Object -First 1
if(!$nic){throw '找不到自动路由的网卡'}
$cfg=@{ version=1;window=@{hideOnFullscreen=$false;position=@{x=650;y=120}};
    modules=@(@{id='net';visible=$true;order=0});
    network=@{interfaces=@($nic.Id)}}
$cfg | ConvertTo-Json -Depth 5 | Set-Content "$env:PERFHUD_DATA_DIR/config.json"
$url='https://dotnetcli.blob.core.windows.net/dotnet/Sdk/10.0.404/dotnet-sdk-10.0.404-win-x64.zip'
$log="$PSScriptRoot/network-transfer.txt"
$start=$nic.GetIPStatistics()
$clock=[Diagnostics.Stopwatch]::StartNew()
$p=Start-Process $exe -PassThru
try {
    Start-Sleep -Milliseconds 1200
    curl.exe --noproxy '*' --silent --show-error --fail --max-time 65 --max-filesize 3145728 --range 0-3145727 --limit-rate 500k --output NUL --write-out 'HTTP %{http_code} bytes %{size_download} seconds %{time_total}' $url |
        Tee-Object -FilePath $log
    $result=$LASTEXITCODE
    Start-Sleep -Milliseconds 600
} finally {
    $h=[HudWin]::FindOwned($p.Id,'PerfHud')
    [void][HudWin]::PostMessage($h,0x10,0,0)
    if(!$p.WaitForExit(5000)){throw 'PerfHud 正常退出超时'}
}
$end=$nic.GetIPStatistics()
$t=Get-Content "$env:PERFHUD_DATA_DIR/traffic.json" -Raw | ConvertFrom-Json
$d=$end.BytesReceived-$start.BytesReceived
$u=$end.BytesSent-$start.BytesSent
$dr=if($d){100*[math]::Abs($t.Down-$d)/$d}else{0}
$ur=if($u){100*[math]::Abs($t.Up-$u)/$u}else{0}
[pscustomobject]@{
    NIC=$nic.Name; transfer_exit=$result; observed_seconds=[math]::Round($clock.Elapsed.TotalSeconds,2); 
    counter_download=$d; hud_download=$t.Down; download_error_percent=[math]::Round($dr,2);
    counter_upload=$u; hud_upload=$t.Up; upload_error_percent=[math]::Round($ur,2); 
    hud_peak_down_bytes_per_sec=[math]::Round($t.PeakDown,0); hud_peak_up_bytes_per_sec=[math]::Round($t.PeakUp,0)
} | Format-List | Out-String | Tee-Object -FilePath $log -Append

