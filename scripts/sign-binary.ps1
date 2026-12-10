<#
.SYNOPSIS
    永箔工作台 Windows 二进制与安装器统一 Authenticode 代码签名工具。
    支持三种模式（按 ~/.yongbooa-release/signing.env 中的 SIGN_MODE 自动路由）：
      1) trusted-signing（推荐）：Microsoft Azure Trusted Signing（微软官方云签名，签发即通过 Windows 11 智能应用控制 SAC + SmartScreen）
      2) thumbprint：本机 Windows 证书存储中的 EV / OV / 硬件 U 盾代码签名证书
      3) pfx：PFX/P12 商业代码签名证书文件
.EXAMPLE
    .\scripts\sign-binary.ps1 -FilePath "artifacts\releases\win-x64\YongboOA-1.0.0-win-x64-Setup.exe"
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$FilePath,
    [string]$ConfigPath = (Join-Path $env:USERPROFILE ".yongbooa-release\signing.env")
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $FilePath)) {
    throw "待签名文件不存在：$FilePath"
}
if (-not (Test-Path $ConfigPath)) {
    throw "未找到代码签名配置文件：$ConfigPath（请先运行 .\scripts\setup-trusted-signing.ps1 生成并填写配置）"
}

function Find-SignTool {
    $fromPath = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($fromPath) { return $fromPath.Source }
    $kitsRoot = "C:\Program Files (x86)\Windows Kits\10\bin"
    if (Test-Path $kitsRoot) {
        $found = Get-ChildItem -Path $kitsRoot -Filter "signtool.exe" -Recurse -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\signtool\.exe$' } |
            Sort-Object FullName -Descending |
            Select-Object -First 1
        if ($found) { return $found.FullName }
    }
    throw "未找到 Windows SDK signtool.exe，请先安装 Windows 10/11 SDK。"
}

$cfg = @{}
foreach ($line in Get-Content $ConfigPath -Encoding UTF8) {
    if ($line -match '^\s*([^#=]+?)\s*=\s*(.+?)\s*$') {
        $cfg[$Matches[1].Trim()] = $Matches[2].Trim().Trim('"').Trim("'")
    }
}

$mode = ($cfg["SIGN_MODE"] ?? "trusted-signing").ToLowerInvariant()
$signtool = Find-SignTool
$desc = $cfg["SIGN_DESCRIPTION"] ?? "永箔工作台 (YongboOA)"
$descUrl = $cfg["SIGN_URL"] ?? "https://oa.yongbo.cloud"

switch ($mode) {
    "trusted-signing" {
        $endpoint = $cfg["AZURE_TS_ENDPOINT"]
        $account = $cfg["AZURE_TS_ACCOUNT"]
        $profile = $cfg["AZURE_TS_CERT_PROFILE"]
        if ([string]::IsNullOrWhiteSpace($endpoint) -or [string]::IsNullOrWhiteSpace($account) -or [string]::IsNullOrWhiteSpace($profile)) {
            throw "signing.env 缺少 Azure Trusted Signing 必填项：AZURE_TS_ENDPOINT / AZURE_TS_ACCOUNT / AZURE_TS_CERT_PROFILE"
        }

        $dlib = $cfg["AZURE_TS_DLIB"]
        if ([string]::IsNullOrWhiteSpace($dlib)) {
            $dlib = Join-Path $env:USERPROFILE ".yongbooa-release\trusted-signing\x64\Azure.CodeSigning.Dlib.dll"
        }
        if (-not (Test-Path $dlib)) {
            throw "未找到 Azure.CodeSigning.Dlib.dll：$dlib（请先运行 .\scripts\setup-trusted-signing.ps1 自动安装）"
        }

        # 如配置了 Service Principal，则注入进程环境变量供 Dlib 自动认证；未配置时自动复用本机 `az login` / Visual Studio 凭据
        if (-not [string]::IsNullOrWhiteSpace($cfg["AZURE_TENANT_ID"])) { $env:AZURE_TENANT_ID = $cfg["AZURE_TENANT_ID"] }
        if (-not [string]::IsNullOrWhiteSpace($cfg["AZURE_CLIENT_ID"])) { $env:AZURE_CLIENT_ID = $cfg["AZURE_CLIENT_ID"] }
        if (-not [string]::IsNullOrWhiteSpace($cfg["AZURE_CLIENT_SECRET"])) { $env:AZURE_CLIENT_SECRET = $cfg["AZURE_CLIENT_SECRET"] }

        $timestampUrl = $cfg["TIMESTAMP_URL"]
        if ([string]::IsNullOrWhiteSpace($timestampUrl)) { $timestampUrl = "http://timestamp.acs.microsoft.com" }

        $metaPath = Join-Path $env:TEMP ("yongbooa-ts-meta-" + [Guid]::NewGuid().ToString("N") + ".json")
        $metaObj = [ordered]@{
            Endpoint               = $endpoint
            CodeSigningAccountName = $account
            CertificateProfileName = $profile
        }
        if (-not [string]::IsNullOrWhiteSpace($cfg["AZURE_TS_CORRELATION_ID"])) {
            $metaObj["CorrelationId"] = $cfg["AZURE_TS_CORRELATION_ID"]
        }
        [System.IO.File]::WriteAllText($metaPath, ($metaObj | ConvertTo-Json -Depth 3), [System.Text.UTF8Encoding]::new($false))

        try {
            Write-Host "==> [Azure Trusted Signing] 正在签名：$(Split-Path $FilePath -Leaf)" -ForegroundColor Cyan
            & $signtool sign /v /fd SHA256 /tr $timestampUrl /td SHA256 /d $desc /du $descUrl /dlib $dlib /dmdf $metaPath $FilePath
            if ($LASTEXITCODE -ne 0) { throw "Azure Trusted Signing 签名失败 (ExitCode=$LASTEXITCODE)" }
        } finally {
            Remove-Item -Force $metaPath -ErrorAction SilentlyContinue
        }
    }

    "thumbprint" {
        $thumb = $cfg["CERT_THUMBPRINT"]
        if ([string]::IsNullOrWhiteSpace($thumb)) { throw "signing.env 缺少 CERT_THUMBPRINT" }
        $timestampUrl = $cfg["TIMESTAMP_URL"]
        if ([string]::IsNullOrWhiteSpace($timestampUrl)) { $timestampUrl = "http://timestamp.digicert.com" }

        Write-Host "==> [Cert Store] 正在签名：$(Split-Path $FilePath -Leaf)" -ForegroundColor Cyan
        & $signtool sign /v /sha1 $thumb /fd SHA256 /tr $timestampUrl /td SHA256 /d $desc /du $descUrl $FilePath
        if ($LASTEXITCODE -ne 0) { throw "证书库签名失败 (ExitCode=$LASTEXITCODE)" }
    }

    "pfx" {
        $pfxPath = $cfg["PFX_PATH"]
        $pfxPass = $cfg["PFX_PASSWORD"]
        if ([string]::IsNullOrWhiteSpace($pfxPath) -or -not (Test-Path $pfxPath)) { throw "PFX 证书文件不存在：$pfxPath" }
        $timestampUrl = $cfg["TIMESTAMP_URL"]
        if ([string]::IsNullOrWhiteSpace($timestampUrl)) { $timestampUrl = "http://timestamp.digicert.com" }

        Write-Host "==> [PFX] 正在签名：$(Split-Path $FilePath -Leaf)" -ForegroundColor Cyan
        $argsList = @("sign", "/v", "/f", $pfxPath, "/fd", "SHA256", "/tr", $timestampUrl, "/td", "SHA256", "/d", $desc, "/du", $descUrl)
        if (-not [string]::IsNullOrWhiteSpace($pfxPass)) { $argsList += @("/p", $pfxPass) }
        $argsList += $FilePath
        & $signtool @argsList
        if ($LASTEXITCODE -ne 0) { throw "PFX 签名失败 (ExitCode=$LASTEXITCODE)" }
    }

    default {
        throw "不支持的 SIGN_MODE：$mode（可选：trusted-signing / thumbprint / pfx）"
    }
}

# 签名后立即强校验链与时间戳
& $signtool verify /pa /v $FilePath | Out-Null
if ($LASTEXITCODE -ne 0) {
    throw "签名后校验未通过 (signtool verify /pa ExitCode=$LASTEXITCODE)：$FilePath"
}
$sig = Get-AuthenticodeSignature $FilePath
Write-Host "==> 签名校验通过：$(Split-Path $FilePath -Leaf) | Subject=$($sig.SignerCertificate.Subject)" -ForegroundColor Green
