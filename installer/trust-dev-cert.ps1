[CmdletBinding()]
param(
    [switch]$Remove,
    [switch]$Machine
)

$ErrorActionPreference = "Stop"
if ($Machine) {
    $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    if (-not $isAdmin) { throw "使用 -Machine 需要以管理员身份运行 PowerShell。" }
}
$cerPath = Join-Path $PSScriptRoot "certs\ZipKeeper-Dev.cer"
if (-not (Test-Path $cerPath)) { throw "未找到证书文件: $cerPath" }

$cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($cerPath)
$scopeFlag = if ($Machine) { @() } else { @("-user") }
$scopeName = if ($Machine) { "LocalMachine" } else { "CurrentUser" }
# TrustedPeople is used by the sparse MSIX shell extension package; Root/TrustedPublisher cover EXE and setup signatures.
foreach ($storeName in @("Root", "TrustedPublisher", "TrustedPeople")) {
    if ($Remove) {
        & certutil.exe @scopeFlag -delstore $storeName $cert.Thumbprint | Out-Null
    } else {
        & certutil.exe @scopeFlag -addstore -f $storeName $cerPath | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "导入证书到 ${scopeName}\${storeName} 失败（certutil 退出码 $LASTEXITCODE）" }
    }
}

if ($Remove) {
    Write-Host "已移除 ZipKeeper 开发证书信任 (${scopeName}\Root, TrustedPublisher, TrustedPeople)，指纹: $($cert.Thumbprint)"
} else {
    Write-Host "已信任 ZipKeeper 开发证书 (${scopeName}\Root, TrustedPublisher, TrustedPeople)，指纹: $($cert.Thumbprint)"
    Write-Host "之后运行签名过的 ZipKeeper.exe 与安装程序时，发布者将显示为: $($cert.Subject)"
}
