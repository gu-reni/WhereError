param([switch]$NewVersion)

function Get-WhereErrorDesktop {
    $sessionId = (Get-Process -Id $PID).SessionId
    Get-Process -Name 'WhereError*' -ErrorAction SilentlyContinue | Where-Object {
        $_.SessionId -eq $sessionId -and $_.SessionId -ne 0 -and
        $_.ProcessName -match '^WhereError(?:-v\d+(?:\.\d+)*)?$' -and
        $_.Path -and [System.Diagnostics.FileVersionInfo]::GetVersionInfo($_.Path).ProductName -eq 'WhereError'
    }
}

function Stop-WhereErrorForBuild {
    $serviceNames = @('WhereError', 'WhereErrorSensors')
    $active = Get-Service -Name $serviceNames -ErrorAction SilentlyContinue |
        Where-Object { $_.Status -ne 'Stopped' }
    if ($active) {
        # Elevate only the service stop, never the compiler or project sources.
        $stopServices = {
            $ErrorActionPreference = 'Stop'
            foreach ($name in 'WhereError', 'WhereErrorSensors') {
                $service = Get-Service -Name $name -ErrorAction SilentlyContinue
                if ($service -and $service.Status -ne 'Stopped') {
                    Stop-Service -InputObject $service
                    $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
                }
            }
        }
        $principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
        if ($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
            & $stopServices
        } else {
            $shell = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
            $command = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($stopServices.ToString()))
            $helper = Start-Process -FilePath $shell -Verb RunAs -WindowStyle Hidden -Wait -PassThru -ArgumentList '-NoProfile', '-EncodedCommand', $command
            if ($helper.ExitCode -ne 0) { throw 'Could not stop WhereError services.' }
        }
    }
    foreach ($app in Get-WhereErrorDesktop) {
        # Closing the main window only minimizes it to the tray.
        if (!$app.HasExited) { Stop-Process -InputObject $app }
        if (!$app.WaitForExit(10000)) { throw 'WhereError is still running.' }
    }
    $active = Get-Service -Name $serviceNames -ErrorAction SilentlyContinue |
        Where-Object { $_.Status -ne 'Stopped' }
    if ($active -or (Get-WhereErrorDesktop)) { throw 'Exit WhereError before building a new version.' }
}

$ErrorActionPreference = 'Stop'
$vendor = Join-Path $PSScriptRoot 'vendor'
$archive = Join-Path $vendor 'LibreHardwareMonitor.zip'
$driver = Join-Path $vendor 'PawnIO_setup.exe'
if ((Get-FileHash $archive).Hash -ne '086d9f1b5a99e643edc2cfaaac16051685b551e4c5ac0b32a57c58c0e529c001' -or
    (Get-FileHash $driver).Hash -ne '1f519a22e47187f70a1379a48ca604981c4fcf694f4e65b734aaa74a9fba3032') { throw 'Unexpected hardware package digest' }
$refs = Join-Path $vendor 'build'
Expand-Archive $archive -DestinationPath $refs -Force
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$out = Join-Path $PSScriptRoot 'WhereError.exe'
$sources = (Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs').FullName
if ($NewVersion) { Stop-WhereErrorForBuild }
& $compiler /nologo /optimize+ /platform:x64 /target:winexe /main:App "/win32manifest:$PSScriptRoot\WhereError.manifest" "/resource:$PSScriptRoot\WhereError.ico,mark.ico" "/win32icon:$(Join-Path $PSScriptRoot 'WhereError.ico')" /r:Microsoft.CSharp.dll /r:System.ServiceProcess.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.dll "/r:$refs\LibreHardwareMonitorLib.dll" "/resource:$archive,hardware.zip" "/resource:$driver,pawnio" "/resource:$vendor\LibreHardwareMonitor-LICENSE.txt,hardware-license" "/resource:$vendor\ThirdParty.txt,hardware-notices" "/resource:$vendor\Upstream-notices.txt,upstream-notices" "/out:$out" /r:System.Management.dll /r:System.Web.Extensions.dll /r:System.Xml.Linq.dll $sources
if ($LASTEXITCODE) { throw "Build failed ($LASTEXITCODE)" }
