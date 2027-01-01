# Explicit local launch of the installed All Passengers Buckle Up Demo. No input automation.
param([Parameter(Mandatory=$true)][string]$GameFolder,
    [ValidateRange(640,2560)][int]$Width=960,[ValidateRange(360,1440)][int]$Height=540,
    [ValidateRange(3,12)][int]$Checks=9)
if(!('DemoSize' -as [type])){
    Add-Type -TypeDefinition 'using System;using System.Runtime.InteropServices;
    public static class DemoSize {
        [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hwnd, [Out] int[] rect);
    }'
}
$ErrorActionPreference='Stop'
$dir=(Resolve-Path -LiteralPath $GameFolder).Path
if(Get-Process -Name 'TrashJet','TrashJet-Win64-Shipping' -ErrorAction SilentlyContinue){throw 'Game already running'}
$start=[DateTime]::UtcNow
$loader=Start-Process -FilePath (Join-Path $dir 'TrashJet.exe') -WorkingDirectory $dir -ArgumentList '-windowed',"-ResX=$Width","-ResY=$Height",'-nosound','-nosplash','-unattended' -PassThru
$game=$null
function Get-DemoIntervals([long]$born){
    $file=Join-Path $env:ProgramFiles 'WhereError\Data\games.tsv'
    if(!(Test-Path -LiteralPath $file)){return}
    Get-Content -LiteralPath $file -Encoding UTF8 -Tail 48 | ForEach-Object {
        $c=$_.Split([char]9)
        if(($c.Length -eq 11 -or $c.Length -eq 14 -or $c.Length -eq 16) -and $c[2] -eq 'TrashJet-Win64-Shipping' -and [long]$c[1] -eq $born){
            [pscustomobject]@{Mode=$c[8];Count=$c[11];P50=if($c[12]){[int]$c[12]/1000};P99=if($c[13]){[int]$c[13]/1000};Peak=$c[6];Stall=$c[3];Short=$c[10]}
        }
    }
}
try{
foreach($n in 1..10){
 Start-Sleep -Seconds 2
 $game=Get-Process -Name 'TrashJet-Win64-Shipping' -ErrorAction SilentlyContinue|Where-Object {$_.Path -eq (Join-Path $dir 'TrashJet\Binaries\Win64\TrashJet-Win64-Shipping.exe') -and $_.StartTime.ToUniversalTime() -ge $start}|Select-Object -First 1
 if($game -and $game.MainWindowHandle -ne 0){break}
 if(!$game -and $loader.HasExited){break}
}
if(!$game){"No game window, launcher exited "+$loader.HasExited;return}
$born=$game.StartTime.ToUniversalTime().Ticks
$rect=New-Object int[] 4
if([DemoSize]::GetClientRect($game.MainWindowHandle,$rect)){"Client size $($rect[2]) x $($rect[3])"}
$game|Select-Object Id,ProcessName,MainWindowHandle|Format-List
foreach($n in 1..$Checks){
 Start-Sleep -Seconds 10
 $game.Refresh()
 if($game.HasExited){"Game exited "+$game.ExitCode;break}
 $data=@(Get-DemoIntervals $born)
 "After $($n*10)s CPU=$([math]::Round($game.CPU,2)) RAM=$([math]::Round($game.PrivateMemorySize64/1MB)) windows=$($data.Count)"
 if(@($data|Where-Object {[int]$_.Count -ge 100 -and $_.Mode -eq '游戏增强'}).Count -ge 3){break}
}
}finally{
 if($game -and !$game.HasExited){$sent=$game.CloseMainWindow();$ended=$game.WaitForExit(10000);"Requested normal close=$sent ended=$ended"}
}
# A completed window may reach the recorder after the game has already closed.
Start-Sleep -Seconds 7
Get-DemoIntervals $born | Format-Table
