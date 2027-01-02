param([ValidateRange(0,20)][int]$Cycles=0,[switch]$Queue,[switch]$SyncClient,[ValidateSet('v2.5','v3.0','v3.1','v3.2','v3.3','v3.4','v3.5','v3.6')][string]$Baseline='v2.5')
$ErrorActionPreference='Stop'
Set-Location (Split-Path $PSScriptRoot)
$root=Join-Path $env:TEMP ('WECompare-'+[guid]::NewGuid())
[void][IO.Directory]::CreateDirectory($root)
try{
    $expected=@{'v3.6'='fa339c42573a2542d962c69589cca99cd0e77397';'v3.5'='935c7ca0122467621e49367f9e436f255ac37e8e';'v3.4'='b324d12f74ea82f35382029f69b1bed7cedc9337';'v3.3'='eb55b365743b3437f293e0202ba040b087543dc7';'v3.2'='69491c738166de27e8b2def58f6e95e4b00f4782';'v3.1'='5389df222948de992be0eb38f074e5a8b4ab0232';'v2.5'='b5d532baa48ebfa12b9d28bd71cf22f47f5fa2fb';'v3.0'='443309b3dfc79d5875e4a3e477ccbb2b50b12b9b'}
    $rev=git rev-parse "$Baseline^{commit}"
    if($rev -ne $expected[$Baseline]){throw 'Unexpected baseline'}
    git archive --format=zip "--output=$root\source.zip" $rev -- ':(top,glob)*.cs'
    if($LASTEXITCODE){throw "Cannot extract $Baseline"}
    Expand-Archive -LiteralPath "$root\source.zip" -DestinationPath "$root\base"
    $refs=Join-Path $PWD 'vendor\build'
    [void][Reflection.Assembly]::LoadFrom("$refs\LibreHardwareMonitorLib.dll")
    $types=@{}
    foreach($v in 'base','work'){
        if($Cycles -and $v -eq 'base'){continue}
        $folder=if($v -eq 'base'){"$root\base"}else{$PWD.Path}
        $sources=(Get-ChildItem -LiteralPath $folder -Filter '*.cs').FullName
        $dll="$root\$v.dll"
        $flag=if($v -eq 'base' -and $Baseline -eq 'v2.5'){'/define:BASELINE'}else{'/define:CANDIDATE'}
        & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo $flag /optimize+ /platform:x64 /target:library /resource:WhereError.ico,mark.ico /r:Microsoft.CSharp.dll /r:System.ServiceProcess.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.dll "/r:$refs\LibreHardwareMonitorLib.dll" /r:System.Management.dll /r:System.Web.Extensions.dll /r:System.Xml.Linq.dll "/out:$dll" $sources tests\VersionWorkload.cs
        if($LASTEXITCODE){throw "Compile failed $v"}
        $types[$v]=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($dll)).GetType('VersionWorkload')
    }
    if($Cycles){
        $types['work']::Idle($root,$Cycles,[bool]$Queue,[bool]$SyncClient)
        return
    }
    foreach($v in 'base','work'){
        $other=if($v -eq 'base'){'work'}else{'base'}
        $types[$v]::Package($root,$true)
        $types[$other]::Package($root,$false)
        "PASS $v to $other text, CSV and PNG"
        "$v "+$types[$v]::Storage($root,$v)
        [void]$types[$v]::Frames()
    }
    foreach($v in 'base','work','work','base','base','work'){"$v "+$types[$v]::Frames()}
    foreach($v in 'base','work'){"$v "+$types[$v]::Handles()}
    $types['work']::Usage($root)
}finally{
    if([IO.Path]::GetDirectoryName($root) -eq $env:TEMP.TrimEnd('\') -and (Split-Path $root -Leaf) -match '^WECompare-[a-f0-9-]{36}$'){
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
