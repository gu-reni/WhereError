$ErrorActionPreference = 'Stop'
$base = Split-Path $PSScriptRoot
$out = Join-Path $env:TEMP ('WhereError-replay-' + [guid]::NewGuid() + '.exe')
$sources = (Get-ChildItem -LiteralPath $base -Filter '*.cs').FullName
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /main:Replay "/win32manifest:$base\WhereError.manifest" "/resource:$base\WhereError.ico,mark.ico" /r:System.IO.Compression.dll "/r:$base\vendor\build\LibreHardwareMonitorLib.dll" "/out:$out" /r:Microsoft.CSharp.dll /r:System.ServiceProcess.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll /r:System.Web.Extensions.dll /r:System.Xml.Linq.dll $sources (Join-Path $PSScriptRoot 'Replay.cs')
if ($LASTEXITCODE) { throw "test build failed" }
try {
    & $out @args
    if ($LASTEXITCODE) { throw "tests failed" }
} finally { Remove-Item -LiteralPath $out }
