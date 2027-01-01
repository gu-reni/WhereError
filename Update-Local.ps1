# Developer upgrade for an existing, running installation. The compiler and optional
# benchmark always run in the invoking user's process, outside the elevated helper.
param([switch]$Measure120Hz,[switch]$TestHandshake,[switch]$TestCancel)
$ErrorActionPreference='Stop'
if($TestCancel -and !$TestHandshake){throw 'TestCancel requires TestHandshake'}
$exe=Join-Path $PSScriptRoot 'WhereError.exe'
$installed=Join-Path $env:ProgramFiles 'WhereError\Runtime-4.1\WhereError.exe'
if(!$TestHandshake){
    if(([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){
        throw 'Run Update-Local from a non-elevated terminal.'
    }
    foreach($name in 'WhereError','WhereErrorSensors'){
        if((Get-Service $name).Status -ne 'Running'){throw "Expected running service $name"}
    }
    if(!(Test-Path -LiteralPath $installed -PathType Leaf)){throw 'Existing installation required'}
}
$worker={
    param($key,$exe,$installed,$test)
    $ErrorActionPreference='Stop'
    function Get-ImageDigest([IO.Stream]$stream){
        $sha=[Security.Cryptography.SHA256]::Create()
        try{return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','')}
        finally{$sha.Dispose()}
    }
    $restart=$false
    try{
        $ready=[Threading.EventWaitHandle]::OpenExisting($key+'.ready')
        $done=[Threading.EventWaitHandle]::OpenExisting($key+'.done')
        $map=[IO.MemoryMappedFiles.MemoryMappedFile]::OpenExisting($key,[IO.MemoryMappedFiles.MemoryMappedFileRights]::Read)
        $view=$map.CreateViewAccessor(0,32,[IO.MemoryMappedFiles.MemoryMappedFileAccess]::Read)
        if(!$test){
            $restart=$true
            foreach($name in 'WhereError','WhereErrorSensors'){
                $svc=Get-Service $name
                Stop-Service -InputObject $svc
                $svc.WaitForStatus('Stopped',[TimeSpan]::FromSeconds(30))
            }
        }
        [void]$ready.Set()
        if(!$done.WaitOne(240000)){throw 'Build timed out'}
        $bytes=New-Object byte[] 32
        [void]$view.ReadArray(0,$bytes,0,32)
        $hash=[BitConverter]::ToString($bytes).Replace('-','')
        if($hash -eq ('0'*64)){exit 2}
        # Hold the checked image read-only through setup. Never accept a path,
        # command, script or command-line argument over the notification channel.
        $lock=[IO.File]::Open($exe,'Open','Read','Read')
        try{
            if((Get-ImageDigest $lock) -ne $hash -or
               [Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductName -ne 'WhereError'){throw 'Unexpected build output'}
            if(!$test){
                $p=Start-Process -FilePath $exe -ArgumentList 'settings','install' -WindowStyle Hidden -Wait -PassThru
                $copy=[IO.File]::OpenRead($installed)
                try{if($p.ExitCode -or (Get-ImageDigest $copy) -ne $hash){throw 'Installation failed'}}
                finally{$copy.Dispose()}
            }
        }finally{$lock.Dispose()}
    }finally{
        if($restart){Start-Service -Name WhereError}
    }
}
$key='Local\WhereError.Upgrade.'+[guid]::NewGuid().ToString('N')
$ready=[Threading.EventWaitHandle]::new($false,'ManualReset',$key+'.ready')
$done=[Threading.EventWaitHandle]::new($false,'ManualReset',$key+'.done')
$map=[IO.MemoryMappedFiles.MemoryMappedFile]::CreateNew($key,32)
$view=$map.CreateViewAccessor()
$helper=$null
$wasTray=Get-Process WhereError -ErrorAction SilentlyContinue | Where-Object {$_.Path -eq $installed}
try{
    $cmd='& {'+$worker.ToString()+"} '"+$key+"' '"+$exe.Replace("'","''")+"' '"+$installed.Replace("'","''")+"' $([int]$TestHandshake.IsPresent)"
    $params=@{FilePath="$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe";WindowStyle='Hidden';PassThru=$true
        ArgumentList=@('-NoProfile','-EncodedCommand',[Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($cmd)))}
    if(!$TestHandshake){$params.Verb='RunAs'}
    $helper=Start-Process @params
    $timer=[Diagnostics.Stopwatch]::StartNew()
    while(!$ready.WaitOne(500)){
        if($helper.HasExited -or $timer.Elapsed.TotalSeconds -gt 90){throw 'Upgrade helper unavailable'}
    }
    if(!$TestHandshake){
        & (Join-Path $PSScriptRoot 'build.ps1') -NewVersion
        if($Measure120Hz){
            $vars=@{WE_LIGHT_ONLY='1';WE_FRAMES='1200';WE_CLOCKS='1';WE_HZ='120';WE_ROUNDS='4'}
            $old=@{}
            try{
                foreach($k in $vars.Keys){$old[$k]=[Environment]::GetEnvironmentVariable($k);[Environment]::SetEnvironmentVariable($k,$vars[$k])}
                python (Join-Path $PSScriptRoot 'tests\RenderLive.py')
                if($LASTEXITCODE){throw '120 Hz benchmark failed'}
            }finally{foreach($k in $old.Keys){[Environment]::SetEnvironmentVariable($k,$old[$k])}}
        }
    }
    if(!$TestCancel){
        $hash=(Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
        [byte[]]$bytes=foreach($i in 0..31){[Convert]::ToByte($hash.Substring(2*$i,2),16)}
        $view.WriteArray(0,$bytes,0,32)
    }
}finally{
    [void]$done.Set()
    $view.Dispose();$map.Dispose();$ready.Dispose();$done.Dispose()
    if($helper){
        $helper.WaitForExit()
        if(!$TestHandshake -and $wasTray -and !(Get-Process WhereError -ErrorAction SilentlyContinue|Where-Object {$_.Path -eq $installed})){
            Start-Process -FilePath $installed -ArgumentList '--tray' -WindowStyle Hidden
        }
    }
}
if($helper.ExitCode -ne $(if($TestCancel){2}else{0})){throw "Upgrade helper failed ($($helper.ExitCode))"}
if($TestHandshake){'PASS local handshake (no elevation, no build, no service changes)'}
else{Get-Service WhereError,WhereErrorSensors;Get-FileHash -LiteralPath $installed}
