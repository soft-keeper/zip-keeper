[CmdletBinding()]
param(
    [string]$Version = "1.1.2",
    [string]$PfxPath = "",
    [string]$PfxPassword = "ZipKeeper-Dev-2026",
    [string]$OutputDir = "",
    [switch]$SkipSign
)

$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$repoRoot = Split-Path -Parent (Split-Path -Parent $here)
if (-not $PfxPath) { $PfxPath = Join-Path $repoRoot "installer\certs\ZipKeeper-Dev.pfx" }
if (-not $OutputDir) { $OutputDir = Join-Path $repoRoot "artifacts\shell-extension" }
$objDir = Join-Path $here "obj"
$dllPath = Join-Path $objDir "ZipKeeper.ShellExtension.dll"
$layoutDir = Join-Path $objDir "layout"

function Find-VcVars64 {
    $candidates = @()
    $vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere) {
        $paths = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
        foreach ($p in $paths) {
            if ($p) { $candidates += (Join-Path $p "VC\Auxiliary\Build\vcvars64.bat") }
        }
    }
    $candidates += @(
        (Join-Path $env:ProgramFiles "Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat"),
        (Join-Path $env:ProgramFiles "Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat"),
        (Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat")
    )
    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path $candidate)) { return $candidate }
    }
    throw "未找到 Visual Studio C++ 工具链 (vcvars64.bat)。请安装 Visual Studio Build Tools 的 [使用 C++ 的桌面开发] 工作负载。"
}

function Find-MakeAppx {
    $binRoot = Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"
    if (Test-Path $binRoot) {
        $candidates = Get-ChildItem -Path $binRoot -Directory |
            Where-Object { $_.Name -match '^10\.' } |
            Sort-Object Name -Descending |
            ForEach-Object { Join-Path $_.FullName "x64\makeappx.exe" }
        foreach ($candidate in $candidates) {
            if (Test-Path $candidate) { return $candidate }
        }
        $plain = Join-Path $binRoot "x64\makeappx.exe"
        if (Test-Path $plain) { return $plain }
    }
    $cmd = Get-Command makeappx.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    throw "未找到 makeappx.exe。请安装 Windows 10/11 SDK。"
}

function Find-SignTool {
    $cmd = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    foreach ($root in @((Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"), (Join-Path $env:ProgramFiles "Windows Kits\10\bin"))) {
        if (-not (Test-Path $root)) { continue }
        $dirs = Get-ChildItem -Path $root -Directory | Sort-Object Name -Descending
        foreach ($d in $dirs) {
            $candidate = Join-Path $d.FullName "x64\signtool.exe"
            if (Test-Path $candidate) { return $candidate }
        }
        $plain = Join-Path $root "x64\signtool.exe"
        if (Test-Path $plain) { return $plain }
    }
    throw "未找到 signtool.exe。请安装 Windows SDK，或使用 -SkipSign。"
}

function New-ScaledPng {
    param([string]$Source, [string]$Destination, [int]$Size)
    $image = [System.Drawing.Image]::FromFile($Source)
    try {
        $bitmap = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        try {
            $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
            $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $graphics.Clear([System.Drawing.Color]::Transparent)
            $graphics.DrawImage($image, 0, 0, $Size, $Size)
        } finally {
            $graphics.Dispose()
        }
        $bitmap.Save($Destination, [System.Drawing.Imaging.ImageFormat]::Png)
        $bitmap.Dispose()
    } finally {
        $image.Dispose()
    }
}

New-Item -ItemType Directory -Path $objDir -Force | Out-Null

# 1. Compile the native IExplorerCommand COM DLL with static CRT (/MT).
Write-Host "==> 编译原生右键菜单扩展 ZipKeeper.ShellExtension.dll"
$vcvars = Find-VcVars64
$source = Join-Path $here "ZipKeeper.ShellExtension.cpp"
$defPath = Join-Path $here "ZipKeeper.ShellExtension.def"
$batPath = Join-Path $objDir "build-native.bat"
$batContent = @"
@echo off
call "$vcvars" >nul
if errorlevel 1 exit /b 1
pushd "$objDir"
cl /nologo /std:c++17 /utf-8 /O2 /MT /LD /EHsc /DUNICODE /D_UNICODE /Fe"$dllPath" "$source" /link /DEF:"$defPath" ole32.lib shell32.lib shlwapi.lib advapi32.lib uuid.lib
set ERR=%errorlevel%
popd
exit /b %ERR%
"@
Set-Content -Path $batPath -Value $batContent -Encoding ASCII
& cmd.exe /c "`"$batPath`""
if ($LASTEXITCODE -ne 0) { throw "ZipKeeper.ShellExtension.dll 编译失败（退出码 $LASTEXITCODE）" }
if (-not (Test-Path $dllPath)) { throw "未生成 ZipKeeper.ShellExtension.dll" }

# 2. Build the sparse package layout (manifest + logos only; DLL/exe stay in the external location).
if (-not (Test-Path $PfxPath)) { throw "未找到签名证书: $PfxPath" }
$certificate = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($PfxPath, $PfxPassword)
$publisher = [System.Security.SecurityElement]::Escape($certificate.Subject)
$versionParts = @($Version.TrimStart('v').Split('.'))
while ($versionParts.Count -lt 4) { $versionParts += "0" }
$packageVersion = ($versionParts[0..3] -join '.')

if (Test-Path $layoutDir) { Remove-Item $layoutDir -Recurse -Force }
New-Item -ItemType Directory -Path $layoutDir -Force | Out-Null
$manifestTemplate = Get-Content (Join-Path $here "AppxManifest.template.xml") -Raw -Encoding UTF8
$manifest = $manifestTemplate.Replace("__PUBLISHER__", $publisher).Replace("__VERSION__", $packageVersion)
[System.IO.File]::WriteAllText((Join-Path $layoutDir "AppxManifest.xml"), $manifest, (New-Object System.Text.UTF8Encoding($false)))

Add-Type -AssemblyName System.Drawing
$appIcon = Join-Path $repoRoot "src\ZipKeeper\Assets\app_256.png"
New-ScaledPng $appIcon (Join-Path $layoutDir "Square150x150Logo.png") 150
New-ScaledPng $appIcon (Join-Path $layoutDir "Square44x44Logo.png") 44
New-ScaledPng $appIcon (Join-Path $layoutDir "StoreLogo.png") 50

# 3. Pack and sign the sparse MSIX.
Write-Host "==> 打包稀疏 MSIX 包 ZipKeeper.ShellExtension.msix"
$makeappx = Find-MakeAppx
$msixPath = Join-Path $objDir "ZipKeeper.ShellExtension.msix"
if (Test-Path $msixPath) { Remove-Item $msixPath -Force }
& $makeappx pack /d $layoutDir /p $msixPath /o /nv
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $msixPath)) { throw "makeappx 打包失败（退出码 $LASTEXITCODE）" }

if (-not $SkipSign) {
    Write-Host "==> 签名 ZipKeeper.ShellExtension.msix"
    $signtool = Find-SignTool
    & $signtool sign /fd SHA256 /f $PfxPath /p $PfxPassword /d "ZipKeeper Shell Extension" $msixPath
    if ($LASTEXITCODE -ne 0) { throw "签名 ZipKeeper.ShellExtension.msix 失败（退出码 $LASTEXITCODE）" }
}

New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
Copy-Item $dllPath (Join-Path $OutputDir "ZipKeeper.ShellExtension.dll") -Force
Copy-Item $msixPath (Join-Path $OutputDir "ZipKeeper.ShellExtension.msix") -Force
# Loose registration fallback files (used when the signing certificate is not trusted machine-wide).
Copy-Item (Join-Path $layoutDir "AppxManifest.xml") (Join-Path $OutputDir "AppxManifest.xml") -Force
Copy-Item (Join-Path $layoutDir "Square150x150Logo.png") (Join-Path $OutputDir "Square150x150Logo.png") -Force
Copy-Item (Join-Path $layoutDir "Square44x44Logo.png") (Join-Path $OutputDir "Square44x44Logo.png") -Force
Copy-Item (Join-Path $layoutDir "StoreLogo.png") (Join-Path $OutputDir "StoreLogo.png") -Force
Write-Host "右键菜单扩展已输出到: $OutputDir"
