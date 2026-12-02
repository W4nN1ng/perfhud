param([string]$Folder=$PSScriptRoot)
$ErrorActionPreference='Stop'
function Median($values){
    $ordered=@($values | ForEach-Object {[double]$_} | Sort-Object)
    $n=$ordered.Count
    if(!$n){return $null}
    $i=[int][math]::Floor($n/2)
    if($n%2){return $ordered[$i]}
    return ($ordered[$i-1]+$ordered[$i])/2
}
foreach($name in 'Capsule','Full','Hidden','Endurance'){
    $raw=Get-ChildItem $Folder -Filter "perf-$name-*.csv" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if(!$raw){continue}
    $rows=@(Import-Csv $raw | Where-Object phase -eq observe)
    if($rows.Count -lt 2){continue}
    $a,$b=$rows[0],$rows[-1]
    $duration=[double]$b.wall-[double]$a.wall
    $avg=100*([double]$b.cpu-[double]$a.cpu)/$duration
    $peak=($rows | Measure-Object working_mib -Maximum).Maximum
    $done=(Get-Content ($raw.FullName -replace 'csv$','txt')) -match '^完成 '
    [pscustomobject]@{
        Mode=$name;Complete=($done.Count -gt 0);Seconds=[math]::Round($duration,1)
        CpuPct=[math]::Round($avg,3);MedianWS=[math]::Round((Median $rows.working_mib),2)
        MaxWS=[math]::Round($peak,2);MedianPrivate=[math]::Round((Median $rows.private_mib),2)
        ThreadsStart=$a.threads;ThreadsEnd=$b.threads;HandlesStart=$a.handles;HandlesEnd=$b.handles
        RawFile=$raw.Name
    }
    if($name -eq 'Endurance' -and $duration -ge 3600){
        $first=@($rows | Where-Object { [double]$_.wall -lt [double]$a.wall+300 })
        $last=@($rows | Where-Object { [double]$_.wall -ge [double]$b.wall-300 })
        [pscustomobject]@{
            First5MinPrivate=[math]::Round((Median $first.private_mib),2)
            Last5MinPrivate=[math]::Round((Median $last.private_mib),2)
            DeltaPrivate=[math]::Round((Median $last.private_mib)-(Median $first.private_mib),2)
            First5MinHandles=Median $first.handles
            Last5MinHandles=Median $last.handles
        }
    }
}

