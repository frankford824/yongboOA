<#
.SYNOPSIS
    一键准备本机 Microsoft Azure Trusted Signing 运行环境：
    1) 检查 Windows SDK signtool.exe；
    2) 从 NuGet 官方源下载并解压 Microsoft.Trusted.Signing.Client（含 Azure.CodeSigning.Dlib.dll）到 ~/.yongbooa-release/trusted-signing/；
    3) 生成 ~/.yongbooa-release/signing.env.example 配置模板（真实凭据绝不进入 git 仓库）。
.EXAMPLE
    .\scripts\setup-trusted-signing.ps1
#>
$ErrorActionPreference = "Stop"

$ReleaseConfDir = Join-Path $env:USERPROFILE ".yongbooa-release"
$TsDir = Join-Path $ReleaseConfDir "trusted-signing"
New-Item -ItemType Directory -Force -Path $ReleaseConfDir, $TsDir | Out-Null

# 1. 检查 signtool.exe
$signtool = Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\bin" -Filter "signtool.exe" -Recurse -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -match '\\x64\\signtool\.exe$' } |
    Sort-Object FullName -Descending |
    Select-Object -First 1
if (-not $signtool) {
    throw "未找到 x64 signtool.exe，请先安装 Windows 10/11 SDK。"
}
Write-Host "==> [1/3] 检测到 signtool.exe：$($signtool.FullName)" -ForegroundColor Green

# 2. 下载并解压官方 Microsoft.Trusted.Signing.Client NuGet 包
Write-Host "==> [2/3] 正在从 NuGet 获取最新版 Microsoft.Trusted.Signing.Client..." -ForegroundColor Cyan
$indexJson = Invoke-RestMethod "https://api.nuget.org/v3-flatcontainer/microsoft.trusted.signing.client/index.json" -TimeoutSec 20
$latestVer = $indexJson.versions | Where-Object { $_ -notmatch '-' } | Select-Object -Last 1
if (-not $latestVer) { $latestVer = $indexJson.versions | Select-Object -Last 1 }
Write-Host "    最新版本：$latestVer"

$nupkgUrl = "https://api.nuget.org/v3-flatcontainer/microsoft.trusted.signing.client/$latestVer/microsoft.trusted.signing.client.$latestVer.nupkg"
$tmpZip = Join-Path $env:TEMP "microsoft.trusted.signing.client.$latestVer.zip"
$tmpExtract = Join-Path $env:TEMP "microsoft.trusted.signing.client.$latestVer"
if (Test-Path $tmpExtract) { Remove-Item -Recurse -Force $tmpExtract }

Invoke-WebRequest -Uri $nupkgUrl -OutFile $tmpZip -TimeoutSec 60
Expand-Archive -Path $tmpZip -DestinationPath $tmpExtract -Force

$x64Src = Join-Path $tmpExtract "bin\x64"
$arm64Src = Join-Path $tmpExtract "bin\arm64"
if (-not (Test-Path (Join-Path $x64Src "Azure.CodeSigning.Dlib.dll"))) {
    throw "NuGet 包结构异常，未找到 bin\x64\Azure.CodeSigning.Dlib.dll"
}

$x64Dst = Join-Path $TsDir "x64"
if (Test-Path $x64Dst) { Remove-Item -Recurse -Force $x64Dst }
Copy-Item -Path $x64Src -Destination $x64Dst -Recurse -Force
if (Test-Path $arm64Src) {
    $arm64Dst = Join-Path $TsDir "arm64"
    if (Test-Path $arm64Dst) { Remove-Item -Recurse -Force $arm64Dst }
    Copy-Item -Path $arm64Src -Destination $arm64Dst -Recurse -Force
}

Remove-Item -Force $tmpZip -ErrorAction SilentlyContinue
Remove-Item -Recurse -Force $tmpExtract -ErrorAction SilentlyContinue

$dlibPath = Join-Path $x64Dst "Azure.CodeSigning.Dlib.dll"
Write-Host "==> Azure.CodeSigning.Dlib.dll 已就绪：$dlibPath" -ForegroundColor Green

# 3. 生成 signing.env.example 模板（绝不覆盖已有真实 signing.env）
$examplePath = Join-Path $ReleaseConfDir "signing.env.example"
$template = @"
# 永箔工作台 Windows 代码签名配置（复制为 signing.env 并填入真实值，切勿提交到仓库）
# 模式可选：trusted-signing（推荐，微软官方云签名即过 Win11 智能应用控制）/ thumbprint / pfx
SIGN_MODE=trusted-signing

# === Microsoft Azure Trusted Signing 配置 ===
# 按你创建 Trusted Signing Account 的区域填写，例如：
#   美东：https://eus.codesigning.azure.net/
#   美中：https://wcus.codesigning.azure.net/
#   西欧：https://weu.codesigning.azure.net/
AZURE_TS_ENDPOINT=https://eus.codesigning.azure.net/
AZURE_TS_ACCOUNT=你的-Trusted-Signing-账户名
AZURE_TS_CERT_PROFILE=你的-Public-Trust-证书配置文件名
AZURE_TS_DLIB=$dlibPath
TIMESTAMP_URL=http://timestamp.acs.microsoft.com

# 认证方式（二选一）：
# 方式 A（推荐自动化）：填写 Azure App Registration（已授予 Trusted Signing Certificate Profile Signer 角色）
AZURE_TENANT_ID=
AZURE_CLIENT_ID=
AZURE_CLIENT_SECRET=
# 方式 B（本机人工发版）：上面三项留空，发版前在终端执行一次 `az login` 即可

SIGN_DESCRIPTION=永箔工作台 (YongboOA)
SIGN_URL=https://oa.yongbo.cloud
"@
[System.IO.File]::WriteAllText($examplePath, $template, [System.Text.UTF8Encoding]::new($false))
Write-Host "==> [3/3] 配置模板已生成：$examplePath" -ForegroundColor Green
Write-Host "下一步：完成 Azure Trusted Signing 开通后，将上述模板复制为 $ReleaseConfDir\signing.env 并填入值，运行 release.ps1 即自动全链路代码签名！" -ForegroundColor Cyan
