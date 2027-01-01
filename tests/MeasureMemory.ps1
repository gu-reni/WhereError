param([int]$Seconds=32)
$ErrorActionPreference='Stop'
function Get-WhereErrorSample {
    $items=@(Get-CimInstance Win32_PerfRawData_PerfProc_Process -Filter "Name like 'WhereError%'")
    if($items.Count -ne 3){throw 'Expected two services and one tray process'}
    $items | Sort-Object IDProcess
}
$services=Get-CimInstance Win32_Service -Filter "Name LIKE 'WhereError%'"
$prev=Get-WhereErrorSample
foreach($round in 1..3){
    Start-Sleep -Seconds $Seconds
    $next=Get-WhereErrorSample
    for($i=0;$i -lt 3;$i++){
        $a=$prev[$i];$b=$next[$i]
        if($a.IDProcess -ne $b.IDProcess){throw 'PID changed'}
        $time=$b.Timestamp_Sys100NS-$a.Timestamp_Sys100NS
        $name=($services | Where-Object ProcessId -eq $b.IDProcess).Name
        if(!$name){$name='Tray'}
        [pscustomobject]@{Round=$round;Name=$name;Seconds=[math]::Round($time/1e7,2)
            CPU=[math]::Round(100*($b.PercentProcessorTime-$a.PercentProcessorTime)/$time/[Environment]::ProcessorCount,4)
            MiB=[math]::Round($b.PrivateBytes/1MB,2)
            PrivateResidentMiB=[math]::Round($b.WorkingSetPrivate/1MB,2)
            WriteKiB=[math]::Round(($b.IOWriteBytesPersec-$a.IOWriteBytesPersec)/1KB,1)}
    }
    $prev=$next
}
