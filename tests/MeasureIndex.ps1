# Use a fresh Windows PowerShell process. No real reports are used.
$ErrorActionPreference='Stop'
[string]$root=Join-Path $env:TEMP ('WE-Memory-'+[guid]::NewGuid())
$dir=[IO.Directory]::CreateDirectory((Join-Path $root 'reports\软件故障\20260101T000000')).FullName
try{
    $asm=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path "$PSScriptRoot\..\WhereError.exe")))
    $flags=[Reflection.BindingFlags]'NonPublic,Instance'
    $type=$asm.GetType('RecentProblems')
    $index=[Activator]::CreateInstance($type,$flags,$null,@($root),$null)
    $line="00:00:00  软件崩溃  Office.exe{0}Windows 应用程序日志  Application Error / 1000 / 记录号 {1}{0}程序名称  Office.exe{0}程序版本  1.2{0}异常代码  c0000005{0}故障模块  edit.dll{0}程序标识  "+('A'*64)
    $rows=1..100 | ForEach-Object {$line -f [Environment]::NewLine,$_}
    for($i=0;$i -lt 100;$i++){
        $day=([datetime]'2026-01-01').AddDays($i).ToString('yyyy-MM-dd')
        $sep=[Environment]::NewLine+'—— 早前记录 ——'+[Environment]::NewLine+$day+' '
        [IO.File]::WriteAllText((Join-Path $dir ($day+'_00-00-00_软件崩溃_Office.exe_当日汇总.txt')),($day+' '+($rows -join $sep)))
    }
    $base=[GC]::GetTotalMemory($true)
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $type.GetMethod('Load',$flags).Invoke($index,@($root,128,$true))
    $result=$type.GetMethod('Groups',$flags).Invoke($index,@($false))
    $watch.Stop()
    if($result.Length -ne 1 -or $result[0].Length -ne 10000){throw 'Lost events'}
    [pscustomobject]@{ms=$watch.ElapsedMilliseconds;RetainedMiB=[Math]::Round(([GC]::GetTotalMemory($true)-$base)/1MB,2);PeakPagedMiB=[math]::Round((Get-Process -Id $PID).PeakPagedMemorySize64/1MB,2)}
}finally{
    $full=[IO.Path]::GetFullPath($root)
    if([IO.Path]::GetDirectoryName($full) -eq [IO.Path]::GetFullPath($env:TEMP).TrimEnd('\') -and [IO.Path]::GetFileName($full) -match '^WE-Memory-[0-9a-f-]{36}$'){
        Remove-Item -LiteralPath $full -Recurse -Force
    }
}
