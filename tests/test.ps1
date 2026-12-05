$ErrorActionPreference = 'Stop'
$base = Split-Path $PSScriptRoot
$out = Join-Path $env:TEMP ('WhereError-replay-' + [guid]::NewGuid() + '.exe')
$sources = (Get-ChildItem -LiteralPath $base -Filter '*.cs').FullName
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /main:Replay "/win32manifest:$base\WhereError.manifest" "/resource:$base\WhereError.ico,mark.ico" /r:System.IO.Compression.dll "/r:$base\vendor\build\LibreHardwareMonitorLib.dll" "/out:$out" /r:Microsoft.CSharp.dll /r:System.ServiceProcess.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll /r:System.Web.Extensions.dll /r:System.Xml.Linq.dll $sources (Join-Path $PSScriptRoot 'Replay.cs')
if ($LASTEXITCODE) { throw "test build failed" }
try {
    if ($args.Count -eq 1 -and $args[0] -eq 'network-live' -and
        -not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        $probe = Start-Process -FilePath $out -ArgumentList 'network-live' -Verb RunAs -WindowStyle Hidden -Wait -PassThru
        if ($probe.ExitCode) { throw "Elevated ETW test failed ($($probe.ExitCode))" }
        Write-Output 'PASS live UDP upload and download attributed to test PID'
    } else {
        & $out @args
        if ($LASTEXITCODE) { throw "tests failed" }
    }
} finally { Remove-Item -LiteralPath $out }
