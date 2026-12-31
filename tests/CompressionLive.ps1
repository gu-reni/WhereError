# One managed thread, synthetic bytes only, no disk output. Never create system-wide CPU pressure.
$ErrorActionPreference='Stop'
if([Environment]::ProcessorCount -lt 8){throw 'This desktop workload check is for hosts with eight or more logical processors.'}
$root=Join-Path $env:ProgramFiles 'WhereError\Data'
$report=Join-Path $root '当前运行报告.txt'
$source=[byte[]]::new(1048576)
$random=[Random]::new(42)
$random.NextBytes($source)
$process=Get-Process -Id $PID
foreach($i in 1..3){
    $before=[IO.File]::GetLastWriteTimeUtc($report)
    $clock=[Diagnostics.Stopwatch]::StartNew()
    $cpu=$process.TotalProcessorTime
    $blocks=0
    while($clock.Elapsed.TotalSeconds -lt 32){
        $deflate=[IO.Compression.DeflateStream]::new([IO.Stream]::Null,[IO.Compression.CompressionLevel]::Optimal,$true)
        try{$deflate.Write($source,0,$source.Length)}finally{$deflate.Dispose()}
        $blocks++
    }
    $process.Refresh()
    $percent=100*($process.TotalProcessorTime-$cpu).TotalSeconds/$clock.Elapsed.TotalSeconds/[Environment]::ProcessorCount
    $lines=[IO.File]::ReadAllLines($report)
    $at=[Array]::IndexOf($lines,'性能观测窗口')
    if($at -lt 0 -or [IO.File]::GetLastWriteTimeUtc($report) -le $before){throw 'Performance report did not advance'}
    $memory=(Get-Process WhereError | Measure-Object -Property PrivateMemorySize64 -Sum).Sum/1MB
    [pscustomobject]@{Round=$i;InputMiB=$blocks;WorkerCPU=[math]::Round($percent,2);WhereErrorMiB=[math]::Round($memory,2)
        Observed=$lines[$at+1];SelfCheck=$lines[5];Baseline=$lines[$at+2];Pressure=$lines[$at+1].Contains('窗口跨度')}
}
