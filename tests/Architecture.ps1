param([switch]$Channel,[switch]$Profile,[switch]$Gpu)
$ErrorActionPreference='Stop'
Set-Location (Split-Path $PSScriptRoot)
$refs=Join-Path $PWD 'vendor\build'
$dll=Join-Path $env:TEMP ("WEReplay-"+[guid]::NewGuid()+".dll")
$sources=(Get-ChildItem -Filter '*.cs').FullName
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /define:ARCHITECTURE /nologo /optimize+ /platform:x64 /target:library /resource:WhereError.ico,mark.ico /r:Microsoft.CSharp.dll /r:System.ServiceProcess.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.dll "/r:$refs\LibreHardwareMonitorLib.dll" /r:System.Management.dll /r:System.Web.Extensions.dll /r:System.Xml.Linq.dll "/out:$dll" $sources tests\Architecture.cs
if($LASTEXITCODE){throw 'Replay compilation failed'}
try{
    if($Channel){
        $id='WEPrototype.'+[guid]::NewGuid().ToString("N")
        $job=Start-Job -ArgumentList $dll,$id -ScriptBlock {
            param($dll,$id)
            powershell.exe -NoProfile -Command "[Reflection.Assembly]::Load([IO.File]::ReadAllBytes('$dll')).GetType('Architecture').GetMethod('Run',[Reflection.BindingFlags]'Static,NonPublic').Invoke(`$null,@('server-$id'))"
            if($LASTEXITCODE){throw 'Server failed'}
        }
        try{
            Start-Sleep -Seconds 3
            powershell.exe -NoProfile -Command "[Reflection.Assembly]::Load([IO.File]::ReadAllBytes('$dll')).GetType('Architecture').GetMethod('Run',[Reflection.BindingFlags]'Static,NonPublic').Invoke(`$null,@('client-$id'))"
            if($LASTEXITCODE){throw 'Client failed'}
            Receive-Job $job -Wait
        }finally{Remove-Job $job -Force}
        return
    }
    $modes=if($Gpu){'gpu'}elseif($Profile){'forms-host','win32-host','win32-host','forms-host','sensors'}else{'managed','native','wire','native','managed','driver','combined'}
    foreach($mode in $modes){
        powershell.exe -NoProfile -Command "[void][Reflection.Assembly]::LoadFrom('$refs\LibreHardwareMonitorLib.dll');[Reflection.Assembly]::Load([IO.File]::ReadAllBytes('$dll')).GetType('Architecture').GetMethod('Run',[Reflection.BindingFlags]'Static,NonPublic').Invoke(`$null,@('$mode'))"
        if($LASTEXITCODE){throw 'Prototype failed'}
    }
}finally{Remove-Item -LiteralPath $dll}
