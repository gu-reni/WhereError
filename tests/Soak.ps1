param([ValidateRange(5,3600)][int]$Seconds=60,[ValidateRange(1,1440)][int]$Rounds=60,[string]$OutFile)
$ErrorActionPreference='Stop'
if($OutFile){
    if([IO.Path]::GetExtension($OutFile) -ne '.csv' -or (Test-Path -LiteralPath $OutFile)){throw 'Use a new CSV file'}
    $outPath=[IO.Path]::GetFullPath($OutFile)
}
$report=Join-Path $env:ProgramFiles 'WhereError\Data\当前运行报告.txt'
$roles=@{}
foreach($service in Get-CimInstance Win32_Service -Filter "Name='WhereError' OR Name='WhereErrorSensors'"){
    $roles[[string]$service.ProcessId]=$service.Name
}
$previous=@{}
$watch=[Diagnostics.Stopwatch]::StartNew()
foreach($round in 0..$Rounds){
    if($round){Start-Sleep -Seconds $Seconds}
    $rows=@(Get-CimInstance Win32_Process -Filter "Name='WhereError.exe'")
    if($rows.Count -ne 3){throw 'Expected two services and the tray'}
    $now=Get-Date
    $stamp=$watch.Elapsed.TotalSeconds
    $age=($now-(Get-Item -LiteralPath $report).LastWriteTime).TotalSeconds
    $health=Get-Content -LiteralPath $report -Encoding UTF8 -First 8 | Where-Object { $_ -like '记录自检*' } | Select-Object -First 1
    $sample=foreach($p in $rows){
        $id=[string]$p.ProcessId
        $name=$roles[$id]
        if(!$name){$name='Tray'}
        $cpu=([double]$p.KernelModeTime+[double]$p.UserModeTime)/1e7
        $prev=$previous[$id]
        if($round -and (!$prev -or $p.CreationDate -ne $prev.created)){throw 'Process restarted during soak'}
        if($prev){
            [pscustomobject]@{
                At=$now.ToString('s');Round=$round;Role=$name;UptimeMin=[math]::Round(($now-$p.CreationDate).TotalMinutes,2)
                CPU=[math]::Round(100*($cpu-$prev.cpu)/($stamp-$prev.stamp)/[Environment]::ProcessorCount,4)
                MiB=[math]::Round($p.PrivatePageCount/1MB,2);Handles=$p.HandleCount
                WriteKiB=[math]::Round(($p.WriteTransferCount-$prev.bytes)/1KB,1)
                AgeSec=[math]::Round($age,1);Healthy=($age -ge 0 -and $age -lt 70 -and $health -and $health -notmatch '[1-9]\d*\s*(次|个)')
            }
        }
        $previous[$id]=@{cpu=$cpu;stamp=$stamp;bytes=$p.WriteTransferCount;created=$p.CreationDate}
    }
    if($round){
        if(!$OutFile){$sample}
        elseif($round -eq 1){$sample | Export-Csv -LiteralPath $outPath -NoClobber -NoTypeInformation -Encoding UTF8}
        else{$sample | Export-Csv -LiteralPath $outPath -Append -NoTypeInformation -Encoding UTF8}
    }
}
