param([ValidateSet('Native','Gpu','Light','Memory','Stages')][string]$Mode='Light',[int]$Rounds=4)
$ErrorActionPreference='Stop'
Set-Location (Split-Path $PSScriptRoot)
Get-Date -Format o
(Get-Item WhereError.exe).VersionInfo.FileVersion
switch($Mode){
    Native {
        $dll=Join-Path $env:TEMP ("WE.Native."+[guid]::NewGuid()+".dll")
        try{
            gcc -shared -O2 -s -static-libgcc tests/NativeTray.c -o $dll -luser32 -lshell32 -lpsapi -ladvapi32
            if($LASTEXITCODE){throw 'gcc failed'}
            1..$Rounds|ForEach-Object {
                python -c 'import ctypes,sys;sys.exit(ctypes.WinDLL(sys.argv[1]).measure())' $dll
                if($LASTEXITCODE){throw 'Native tray failed'}
            }
        }finally{if(Test-Path $dll){Remove-Item -LiteralPath $dll}}
    }
    Gpu {.\tests\Architecture.ps1 -Gpu}
    Memory {.\tests\MeasureMemory.ps1 -Seconds 10}
    Light {
        $env:WE_LIGHT_ONLY='1';$env:WE_FRAMES='1200';$env:WE_CLOCKS='1';$env:WE_HZ='120';$env:WE_ROUNDS=$Rounds;python tests/RenderLive.py
        if($LASTEXITCODE){throw 'Render failed'}
    }
    Stages {.\Update-Local.ps1 -ProbeStages}
}
