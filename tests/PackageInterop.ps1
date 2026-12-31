param([string]$Work,[string]$Culture='zh-CN',[string]$ReadName,[string]$WriteName)
$ErrorActionPreference='Stop'
# Each process loads the same official executable. Only synthetic issue data is exchanged.
if(!$Work){
    $Work=Join-Path ([IO.Path]::GetTempPath()) ('WE-interop-'+[guid]::NewGuid())
    [void][IO.Directory]::CreateDirectory($Work)
    try{
        $framework="$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe"
        $core=(Get-Command pwsh.exe).Source
        $steps=@(
            @($framework,'zh-CN','none','first'),
            @($core,'de-DE','first','second'),
            @($framework,'ar-SA','second','third'),
            @($core,'en-US','third','last'))
        foreach($step in $steps){
            & $step[0] -NoProfile -ExecutionPolicy Bypass -File $PSCommandPath -Work $Work -Culture $step[1] -ReadName $step[2] -WriteName $step[3]
            if($LASTEXITCODE){throw "Interchange failed at $($step[1])"}
        }
        function Get-InteropSnapshot {
            (Get-ChildItem -LiteralPath $Work -File | Sort-Object Name | ForEach-Object {
                $_.Name+'='+(Get-FileHash -LiteralPath $_.FullName).Hash
            }) -join ','
        }
        $before=Get-InteropSnapshot
        & $framework -NoProfile -ExecutionPolicy Bypass -File $PSCommandPath -Work $Work -Culture ja-JP -ReadName last -WriteName none
        if($LASTEXITCODE -or $before -cne (Get-InteropSnapshot)){throw 'Read-only validation failed'}
    }finally{
        foreach($name in 'first','second','third','last'){
            foreach($ending in '.zip','-旧版 示范.zip'){
                $file=Join-Path $Work ($name+$ending)
                if(Test-Path -LiteralPath $file){Remove-Item -LiteralPath $file}
            }
        }
        [IO.Directory]::Delete($Work)
    }
    return
}
if(!$ReadName -or !$WriteName -or $ReadName -notmatch '^[a-z0-9_-]+$' -or $WriteName -notmatch '^[a-z0-9_-]+$'){throw 'Use simple file stems or none'}
if($ReadName -eq 'none' -and $WriteName -eq 'none'){throw 'No action'}
[Threading.Thread]::CurrentThread.CurrentCulture=[Globalization.CultureInfo]::GetCultureInfo($Culture)
$asm=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path (Split-Path $PSScriptRoot) 'WhereError.exe')))
$type=$asm.GetType('FaultPackage')
$issue=$asm.GetType('IssuePackage')
$static=[Reflection.BindingFlags]'Static,NonPublic'
$instance=[Reflection.BindingFlags]'Instance,NonPublic'
$sample=[Activator]::CreateInstance($issue,$true)
foreach($field in @{category=1;kind=1;state=2;pivot=2;strong=$true;gaps=$true}.GetEnumerator()){
    $issue.GetField($field.Key,$instance).SetValue($sample,$field.Value)
}
$timeline=$issue.GetField('timeline',$instance).GetValue($sample)
$timeline.Add([Tuple]::Create([long]-4294967296,0))
$timeline.Add([Tuple]::Create([long]-120,0))
$timeline.Add([Tuple]::Create([long]0,2))
$timeline.Add([Tuple]::Create([long]4,0))
$files=$issue.GetMethod('Files',$instance).Invoke($sample,$null)
$legacy=[System.Collections.Generic.Dictionary[string,byte[]]]::new()
$legacy.Add('诊断报告.txt',[Text.Encoding]::UTF8.GetBytes("离线测试　仅示范，不含本机信息。"))
$legacy.Add('曲线采样.csv',[Text.Encoding]::UTF8.GetBytes("相对秒,测试值`r`n0,1.75`r`n"))
if($ReadName -ne 'none'){
    [string]$path=Join-Path $Work ($ReadName+'.zip')
    $inputFiles=$type.GetMethod('Import',$static).Invoke($null,(,$path))
    if([Convert]::ToBase64String($inputFiles['issue.we3']) -cne [Convert]::ToBase64String($files['issue.we3'])){throw 'Issue bytes changed'}
    $copy=$issue.GetMethod('Read',$static).Invoke($null,(,$inputFiles['issue.we3']))
    $view=$issue.GetMethod('Render',$instance).Invoke($copy,$null)
    if(!$view.Contains('自动重开') -or !$view.Contains('3 次') -or !$view.Contains('同一身份')){throw 'Missing evidence'}
    $files=$issue.GetMethod('Files',$instance).Invoke($copy,$null)
    [string]$oldPath=Join-Path $Work ($ReadName+'-旧版 示范.zip')
    $oldCopy=$type.GetMethod('Import',$static).Invoke($null,(,$oldPath))
    if($oldCopy.Count -ne $legacy.Count){throw 'Unexpected legacy file count'}
    foreach($key in $legacy.Keys){
        if([Convert]::ToBase64String($oldCopy[$key]) -cne [Convert]::ToBase64String($legacy[$key])){throw 'Legacy bytes changed'}
    }
    $legacy=$oldCopy
}
if($WriteName -eq 'none'){
    "PASS read-only new and legacy $Culture CLR $([Environment]::Version) $ReadName"
    return
}
[string]$dest=Join-Path $Work ($WriteName+'.zip')
[string]$oldDest=Join-Path $Work ($WriteName+'-旧版 示范.zip')
if((Test-Path -LiteralPath $dest) -or (Test-Path -LiteralPath $oldDest)){throw 'Refusing to overwrite packages'}
$type.GetMethod('Save',$static).Invoke($null,@($dest,$files))
$type.GetMethod('Save',$static).Invoke($null,@($oldDest,$legacy))
"PASS new and legacy $Culture CLR $([Environment]::Version) $ReadName -> $WriteName"
