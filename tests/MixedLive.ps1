# Reproducible local-only workload. 32 seconds per round, no downloaded content or user files.
$ErrorActionPreference='Stop'
$root=Join-Path $env:ProgramFiles 'WhereError\Data'
$report=Join-Path $root '当前运行报告.txt'
if((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory -lt 2MB){throw 'Insufficient available memory for this test'}
$payload=[byte[]]::new(256KB)
$receive=[byte[]]::new(32KB)
[Random]::new(42).NextBytes($payload)
$chunks=[Collections.Generic.List[byte[]]]::new()
$server=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
$client=[Net.Sockets.TcpClient]::new([Net.Sockets.AddressFamily]::InterNetwork)
$peer=$null
try{
    $server.Start(1)
    $client.Connect([Net.IPAddress]::Loopback,$server.LocalEndpoint.Port)
    $peer=$server.AcceptTcpClient()
    $server.Stop()
    if(!$peer.Client.RemoteEndPoint.Equals($client.Client.LocalEndPoint)){throw 'Unexpected local connection'}
    $peer.SendTimeout=2000
    $client.ReceiveTimeout=2000
    $send=$peer.GetStream()
    $inputStream=$client.GetStream()
    $previous=[IO.File]::GetLastWriteTimeUtc($report)
    foreach($round in 1..3){
        $watch=[Diagnostics.Stopwatch]::StartNew()
        for($n=0;$n -lt 1024;$n++){
            if($round -eq 1 -and $n%128 -eq 0){
                $block=[byte[]]::new(16MB)
                for($offset=0;$offset -lt $block.Length;$offset+=4096){$block[$offset]=1}
                $chunks.Add($block)
            }
            $zip=[IO.Compression.DeflateStream]::new([IO.Stream]::Null,[IO.Compression.CompressionLevel]::Fastest,$true)
            try{$zip.Write($payload,0,$payload.Length)}finally{$zip.Dispose()}
            for($k=0;$k -lt 8;$k++){
                $send.Write($payload,$k*32KB,32KB)
                $pos=0
                while($pos -lt 32KB){
                    $got=$inputStream.Read($receive,$pos,(32KB-$pos))
                    if(!$got){throw 'Unexpected EOF'}
                    $pos+=$got
                }
            }
            $ms=[int](($n+1)*31.25-$watch.Elapsed.TotalMilliseconds)
            if($ms -gt 0){[Threading.Thread]::Sleep($ms)}
        }
        $updated=[IO.File]::GetLastWriteTimeUtc($report)
        $lines=[IO.File]::ReadAllLines($report)
        $at=[Array]::IndexOf($lines,'性能观测窗口')
        if($updated -le $previous -or $at -lt 0){throw 'Report did not update'}
        $previous=$updated
        $procs=Get-Process WhereError
        [pscustomobject]@{Round=$round;Seconds=[math]::Round($watch.Elapsed.TotalSeconds,2);TransferMiB=256;CompressedInputMiB=256
            MiB=[math]::Round(($procs|Measure-Object PrivateMemorySize64 -Sum).Sum/1MB,2)
            Observed=$lines[$at+1];Check=$lines[5];Pressure=$lines[$at+1].Contains('窗口跨度')}
    }
}finally{
    if($peer){$peer.Dispose()}
    $client.Dispose();$server.Stop();$chunks.Clear()
}
