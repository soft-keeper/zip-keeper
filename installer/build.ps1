[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [string]$Version = "1.1.3",
    [string]$PfxPath = "",
    [string]$PfxPassword = "ZipKeeper-Dev-2026",
    [string]$InnoSetupPath = "",
    [string]$SignToolPath = "",
    [switch]$SkipPublish,
    [switch]$SkipSign,
    [switch]$SkipPortableZip,
    [switch]$SkipInstaller
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$distDir = Join-Path $repoRoot "dist"
$publishDir = Join-Path $distDir "ZipKeeper"
$issPath = Join-Path $PSScriptRoot "ZipKeeper.iss"
if (-not $PfxPath) { $PfxPath = Join-Path $PSScriptRoot "certs\ZipKeeper-Dev.pfx" }

function Find-Iscc {
    param([string]$Explicit)
    if ($Explicit) {
        if (Test-Path $Explicit) { return (Resolve-Path $Explicit).Path }
        throw "指定的 ISCC.exe 不存在: $Explicit"
    }
    $cmd = Get-Command iscc.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
        (Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe"),
        (Join-Path $env:ProgramFiles "Inno Setup 6\ISCC.exe")
    )
    foreach ($p in $candidates) {
        if ($p -and (Test-Path $p)) { return $p }
    }
    throw "未找到 Inno Setup 编译器 ISCC.exe。请安装 Inno Setup 6（例如: winget install JRSoftware.InnoSetup），或用 -InnoSetupPath 指定路径。"
}

function Find-SignTool {
    param([string]$Explicit)
    if ($Explicit) {
        if (Test-Path $Explicit) { return (Resolve-Path $Explicit).Path }
        throw "指定的 signtool.exe 不存在: $Explicit"
    }
    $cmd = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $roots = @(
        (Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"),
        (Join-Path $env:ProgramFiles "Windows Kits\10\bin")
    )
    foreach ($root in $roots) {
        if (-not (Test-Path $root)) { continue }
        $dirs = Get-ChildItem -Path $root -Directory | Sort-Object Name -Descending
        foreach ($d in $dirs) {
            $candidate = Join-Path $d.FullName "x64\signtool.exe"
            if (Test-Path $candidate) { return $candidate }
        }
    }
    throw "未找到 signtool.exe。请安装 Windows SDK，或指定 -SignToolPath，或加 -SkipSign 跳过签名。"
}

if (-not $SkipPublish) {
    if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
    New-Item -ItemType Directory -Path $distDir -Force | Out-Null
    Write-Host "==> 发布自包含程序到 $publishDir"
    & dotnet publish (Join-Path $repoRoot "src\ZipKeeper\ZipKeeper.csproj") -c $Configuration -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false "-p:Version=$Version" -o $publishDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish 失败" }
} else {
    if (-not (Test-Path (Join-Path $publishDir "ZipKeeper.exe"))) {
        throw "未找到已发布的程序目录: $publishDir（请去掉 -SkipPublish 重新运行）"
    }
}

$shellExtensionBuild = Join-Path $repoRoot "src\ZipKeeper.ShellExtension\build.ps1"
if (Test-Path $shellExtensionBuild) {
    Write-Host "==> 构建 Windows 11 现代右键菜单扩展"
    $shellArgs = @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", $shellExtensionBuild, "-Version", $Version, "-PfxPath", $PfxPath, "-PfxPassword", $PfxPassword, "-OutputDir", $publishDir)
    if ($SkipSign) { $shellArgs += "-SkipSign" }
    & powershell.exe @shellArgs
    if ($LASTEXITCODE -ne 0) { throw "Windows 11 现代右键菜单扩展构建失败" }
}

$signtool = $null
if (-not $SkipSign) {
    $signtool = Find-SignTool $SignToolPath
    if (-not (Test-Path $PfxPath)) { throw "未找到签名证书: $PfxPath" }
    Write-Host "==> 签名主程序 ZipKeeper.exe"
    & $signtool sign /fd SHA256 /f $PfxPath /p $PfxPassword /d "ZipKeeper" (Join-Path $publishDir "ZipKeeper.exe")
    if ($LASTEXITCODE -ne 0) { throw "签名 ZipKeeper.exe 失败" }
}

if (-not $SkipPortableZip) {
    $zipPath = Join-Path $distDir "ZipKeeper-win-x64.zip"
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    Write-Host "==> 生成便携版压缩包 $zipPath"
    Compress-Archive -Path (Join-Path $publishDir "*") -DestinationPath $zipPath -CompressionLevel Optimal
    Write-Host "便携版: $zipPath"
}

if (-not $SkipInstaller) {
    $iscc = Find-Iscc $InnoSetupPath
    $setupExe = Join-Path $distDir "ZipKeeper-Setup-$Version-x64.exe"
    if (Test-Path $setupExe) { Remove-Item $setupExe -Force }
    Write-Host "==> 编译 Inno Setup 安装程序"
    & $iscc "/DMyAppVersion=$Version" $issPath
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup 编译失败" }
    if (-not (Test-Path $setupExe)) { throw "未生成预期的安装程序: $setupExe" }
    if (-not $SkipSign) {
        Write-Host "==> 签名安装程序 $(Split-Path -Leaf $setupExe)"
        & $signtool sign /fd SHA256 /f $PfxPath /p $PfxPassword /d "ZipKeeper Setup" $setupExe
        if ($LASTEXITCODE -ne 0) { throw "签名安装程序失败" }
    }
    Write-Host "安装程序: $setupExe"
}

Write-Host "完成。"
