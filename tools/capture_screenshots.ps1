param(
    [string]$ExePath = 'MS2133-AutoCrop-Studio.exe',
    [string]$OutDir  = 'screenshots'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$exeFull = if ([System.IO.Path]::IsPathRooted($ExePath)) { $ExePath } else { Join-Path $root $ExePath }
$outFull = if ([System.IO.Path]::IsPathRooted($OutDir))  { $OutDir  } else { Join-Path $root $OutDir }

if (-not (Test-Path $exeFull)) {
    throw "Executable not found: $exeFull (run .\build.ps1 first)"
}

$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$fwDir = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$exeDir = Split-Path -Parent $exeFull
$tmpExe = Join-Path $exeDir ('_ms2133_shot_' + [Guid]::NewGuid().ToString('N') + '.exe')

try {
    & $csc /nologo /utf8output /codepage:65001 /target:exe /platform:x64 /optimize+ `
        "/out:$tmpExe" `
        "/reference:$fwDir\System.dll" `
        "/reference:$fwDir\System.Core.dll" `
        "/reference:$fwDir\System.Drawing.dll" `
        "/reference:$fwDir\System.Windows.Forms.dll" `
        "/reference:$exeFull" `
        (Join-Path $PSScriptRoot 'capture_screenshots.cs') (Join-Path $root 'tests\SampleContainer.cs')
    if ($LASTEXITCODE -ne 0) { throw "Failed to compile capture_screenshots.cs" }

    & $tmpExe $outFull
    if ($LASTEXITCODE -ne 0) { throw "Screenshot runner exited with code $LASTEXITCODE" }
    Get-ChildItem $outFull -Filter '*.png' | ForEach-Object { Write-Host "OK: $($_.FullName) ($($_.Length) bytes)" }
}
finally {
    if (Test-Path $tmpExe) { Remove-Item -Force $tmpExe }
}
