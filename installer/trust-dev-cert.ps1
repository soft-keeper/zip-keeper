[CmdletBinding()]
param(
    [switch]$Remove
)

$ErrorActionPreference = "Stop"
$cerPath = Join-Path $PSScriptRoot "certs\ZipKeeper-Dev.cer"
if (-not (Test-Path $cerPath)) { throw "未找到证书文件: $cerPath" }

$cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($cerPath)
foreach ($storeName in @("Root", "TrustedPublisher")) {
    if ($Remove) {
        & certutil.exe -user -delstore $storeName $cert.Thumbprint | Out-Null
    } else {
        & certutil.exe -user -addstore -f $storeName $cerPath | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "导入证书到 CurrentUser\$storeName 失败（certutil 退出码 $LASTEXITCODE）" }
    }
}

if ($Remove) {
    Write-Host "已移除 ZipKeeper 开发证书信任 (CurrentUser\Root, CurrentUser\TrustedPublisher)，指纹: $($cert.Thumbprint)"
} else {
    Write-Host "已信任 ZipKeeper 开发证书 (CurrentUser\Root, CurrentUser\TrustedPublisher)，指纹: $($cert.Thumbprint)"
    Write-Host "之后运行签名过的 ZipKeeper.exe 与安装程序时，发布者将显示为: $($cert.Subject)"
}
