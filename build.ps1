param(
    [string]$OutName = 'MS2133-AutoCrop-Studio.exe',
    [switch]$Test,
    [switch]$UseFrameworkCompiler
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$cscCandidates = @(
    'C:\Program Files\Microsoft Visual Studio\2022\Enterprise\MSBuild\Current\Bin\Roslyn\csc.exe',
    'C:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\Roslyn\csc.exe',
    'C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe',
    'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe',
    'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
)
if ($UseFrameworkCompiler) { $cscCandidates = @($cscCandidates[-1]) }
$csc = $cscCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $csc) {
    throw "未找到可用的 C# 编译器 (csc.exe)，请确认已安装 .NET Framework 4.x 或 Visual Studio Build Tools。"
}
$fwDir = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'

$iconFile = Join-Path $root 'app.ico'
if (-not (Test-Path $iconFile)) {
    & (Join-Path $root 'gen-icon.ps1')
}

$outExe = Join-Path $root $OutName

$firmware = Join-Path $root 'firmware/MS2133-AutoCap-1A07170E.bin'
if ((Get-FileHash -LiteralPath $firmware -Algorithm SHA256).Hash -ne '1f83e8b5f3b40530c3bd27a9f88f01e8340d6e0bd65140c0a641c041052895b4') {
    throw "内置固件校验失败，请从仓库恢复正确的固件文件。"
}

$argsList = @(
    "/resource:$firmware,MS2133.AutoCap.bin",
    '/nologo',
    '/utf8output',
    '/codepage:65001',
    '/platform:x64',
    '/optimize+',
    '/unsafe+',
    "/win32icon:$iconFile",
    "/win32manifest:$root\app.manifest",
    "/reference:$fwDir\System.dll",
    "/reference:$fwDir\System.Core.dll",
    "/reference:$fwDir\System.Drawing.dll",
    "/reference:$fwDir\System.Windows.Forms.dll",
    "/reference:$fwDir\System.Web.Extensions.dll"
)

# Keep the desktop application self-contained, including the offline smoke tests.
$asmDir = Join-Path $root 'asm'
foreach ($file in (Get-ChildItem -LiteralPath $asmDir -File)) {
    if ($file.Extension -eq '.asm' -or $file.Name -eq '8051.tbl') {
        $argsList += "/resource:$($file.FullName),MS2133.Asm.$($file.Name)"
    }
}

Write-Host "Using compiler: $csc"
# The Framework compiler requires /target and /out before all input files.
& $csc @argsList /target:winexe "/out:$outExe" "$root\src\*.cs"
if ($LASTEXITCODE -ne 0) { throw "Compilation failed with code $LASTEXITCODE" }
$item = Get-Item $outExe
$sha  = (Get-FileHash $outExe -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Host "Build OK: $($item.FullName) ($($item.Length) bytes, SHA256=$sha)" -ForegroundColor Green

if ($Test) {
    $testExe = Join-Path ([IO.Path]::GetTempPath()) ("MS2133-StudioSmoke-" + [guid]::NewGuid() + ".exe")
    try {
        & $csc @argsList /target:exe /main:MS2133Studio.MainForm "/out:$testExe" "$root\src\*.cs" "$root\tests\StudioSmoke.cs" "$root\tests\SampleContainer.cs"
        if ($LASTEXITCODE -ne 0) { throw "Smoke test build failed" }
        & $testExe (Join-Path $root 'tests\asm8051.vectors')
        if ($LASTEXITCODE -ne 0) { throw "Studio smoke tests failed" }
    } finally {
        Remove-Item -LiteralPath $testExe -ErrorAction SilentlyContinue
    }
}
