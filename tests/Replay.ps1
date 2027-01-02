param([switch]$ProblemsOnly,[switch]$UI,[switch]$Live,[string]$Preview)
$ErrorActionPreference='Stop'
Set-Location (Split-Path $PSScriptRoot)
$refs=Join-Path $PWD 'vendor\build'
$dll=Join-Path $env:TEMP ("WEReplay-"+[guid]::NewGuid()+".dll")
$sources=(Get-ChildItem -Filter '*.cs').FullName
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize+ /platform:x64 /target:library /resource:WhereError.ico,mark.ico /r:Microsoft.CSharp.dll /r:System.ServiceProcess.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.dll "/r:$refs\LibreHardwareMonitorLib.dll" /r:System.Management.dll /r:System.Web.Extensions.dll /r:System.Xml.Linq.dll "/out:$dll" $sources tests\Replay.cs tests\ProblemsReplay.cs tests\PressureReplay.cs tests\SceneReplay.cs tests\FollowupReplay.cs tests\IssueReplay.cs tests\FrameCost.cs tests\ResourceGrowthReplay.cs tests\RecentReviewReplay.cs tests\RecurringPatternsReplay.cs tests\StartupReplay.cs tests\SoftwareConflictsReplay.cs tests\ResolutionGuideReplay.cs tests\ErrorGuideReplay.cs tests\Release30.cs tests\ReproductionReplay.cs tests\HangEvidenceReplay.cs tests\SelfMonitorReplay.cs tests\Review32Replay.cs tests\InsightsReplay.cs tests\Review34Replay.cs tests\Review35Replay.cs tests\Review36Replay.cs tests\Review37Replay.cs
if($LASTEXITCODE){throw 'Replay compilation failed'}
try{
    [void][Reflection.Assembly]::LoadFrom("$refs\LibreHardwareMonitorLib.dll")
    $assembly=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($dll))
    if($Preview){$assembly.GetType("Dashboard").GetMethod("Preview30",[Reflection.BindingFlags]"Static,NonPublic").Invoke($null,@([IO.Path]::GetFullPath($Preview)));return}
    foreach($suite in 'ResourceGrowthReplay','RecentReviewReplay','RecurringPatternsReplay','StartupReplay','SoftwareConflictsReplay','ResolutionGuideReplay','ErrorGuideReplay','ReproductionReplay','HangEvidenceReplay','SelfMonitorReplay','Review32Replay','InsightsReplay','Review34Replay','Review35Replay','Review36Replay','Review37Replay'){
        $assembly.GetType($suite).GetMethod('Run',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,@([bool]$UI))
    }
    $assembly.GetType('ProblemsReplay').GetMethod('Run',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,@([bool]$UI))
    $assembly.GetType('PressureReplay').GetMethod('Run',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,$null)
    $assembly.GetType('SceneReplay').GetMethod('Run',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,@([bool]$UI))
    if($Live){
        foreach($suite in 'ResourceGrowthReplay','StartupReplay','SoftwareConflictsReplay','ReproductionReplay','HangEvidenceReplay','SelfMonitorReplay','Review32Replay','InsightsReplay','Review34Replay','Review35Replay','Review36Replay','Review37Replay'){
            $assembly.GetType($suite).GetMethod('Live',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,$null)
        }
        $assembly.GetType('FrameCost').GetMethod('Run',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,$null)
        $assembly.GetType('SceneReplay').GetMethod('Live',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,$null)
        $assembly.GetType('PressureReplay').GetMethod('Live',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,$null)
        $assembly.GetType('ProblemsReplay').GetMethod('Live',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,$null)
        foreach($mode in 'process-counters','paging-live','local-health'){
            $assembly.GetType('Replay').GetMethod('Run',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,(,[string[]]@($mode)))
        }
    }
    if(!$ProblemsOnly){
        [string[]]$options=@()
        if($UI){$options=@([IO.Path]::ChangeExtension($dll,'.png'))}
        $assembly.GetType('Replay').GetMethod('Run',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,(,$options))
    }
} catch { Write-Host $_.Exception.GetBaseException().ToString(); throw }
finally {Remove-Item -LiteralPath $dll}
