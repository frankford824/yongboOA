<#
.SYNOPSIS
    永箔工作台 Windows 一键精装打包与热更新发布流水线（Inno Setup 6 + Ed25519 签名 OTA + OSS 直链上架）：
    可选递增版本(-BumpPatch) → 核心单元测试 → 自包含 WinUI 3 发布 (win-x64 / win-arm64)
    → Inno Setup 6 精装向导编译（自定义目录 / 快捷方式 / 完整注册表 / 5步安装等待页 / LZMA2 高压缩）
    → 生成含 installerType=inno 及强制更新策略的 releases.win.json 并用 Ed25519 签名与公钥自验
    → 经 dl.yongbo.cloud 预签名直传阿里云 OSS + 服务端验签原子发布 OTA（未传 -SkipUpload 时）
    → 可选同步直传上架 dl.yongbo.cloud「yongboOA」OSS 直链渠道（传 -PublishDirectLink 时）。
.EXAMPLE
    .\scripts\release.ps1 -Rid win-x64 -AllowDowngrade -PublishDirectLink -Notes "永箔工作台 1.0.0 灰度正式版|全新精装安装向导|完整注册表与原地热更新"
.EXAMPLE
    .\scripts\release.ps1 -Rid win-x64 -BumpPatch -Notes "店铺对账升级|素材中心重构"
.EXAMPLE
    .\scripts\release.ps1 -Rid win-x64 -BumpPatch -ForceUpdate -ForceReason "安全协议升级，须立即更新" -Notes "关键安全修复"
.EXAMPLE
    .\scripts\release.ps1 -Rid win-x64 -Notes "本地打包验证" -SkipUpload
#>
param(
    [ValidateSet("win-x64", "win-arm64")]
    [string]$Rid = "win-x64",
    [string]$Notes = "永箔工作台 Windows 1.0.0 正式发布|全新精装安装向导（自定义目录、快捷方式与完整注册表）|Ed25519 签名校验与原地平滑热更新",
    [string]$PrivateKeyBase64 = $env:YONGBOOA_OTA_PRIVATE_KEY,
    [string]$AdminUrlOverride = $env:YONGBOOA_OTA_ADMIN_URL,
    [switch]$ForceUpdate,
    [int]$MinSupportedBuild = 0,
    [string]$MinSupportedVersion = "",
    [string]$ForceReason = "",
    [string]$SilentArgs = "",
    [switch]$AllowDowngrade,
    [switch]$PublishDirectLink,
    [switch]$RequireSigning,
    [switch]$SkipTests,
    [switch]$SkipUpload,
    [switch]$BumpPatch,
    [switch]$BumpBuild
)

$ErrorActionPreference = "Stop"
$env:DOTNET_ROOT = "$env:USERPROFILE\.dotnet"
$env:PATH = "$env:USERPROFILE\.dotnet;$env:USERPROFILE\.dotnet\tools;$env:PATH"
$env:DOTNET_ROLL_FORWARD = "Major"

$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
$VersionEnvPath = Join-Path $PSScriptRoot "version.env"

# 自动读取本机永箔工作台 Windows OTA Ed25519 私钥（绝不进入仓库）
$DefaultPrivPath = Join-Path $env:USERPROFILE ".yongbooa-release\ota_ed25519_win.key"
if (-not $PrivateKeyBase64 -and (Test-Path $DefaultPrivPath)) {
    $PrivateKeyBase64 = (Get-Content $DefaultPrivPath -Raw).Trim()
}

# 定位 Inno Setup 6 编译器 (ISCC.exe)
function Find-Iscc {
    $candidates = @(
        (Get-Command iscc -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
        "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
        "C:\Program Files\Inno Setup 6\ISCC.exe"
    ) | Where-Object { $_ -and (Test-Path $_) }
    return $candidates | Select-Object -First 1
}

$IsccPath = Find-Iscc
if (-not $IsccPath) {
    throw "未找到 Inno Setup 6 (ISCC.exe)，请先运行：winget install --id JRSoftware.InnoSetup --exact"
}

# 1. 读取版本号与 build 号
$verMap = @{}
foreach ($line in Get-Content $VersionEnvPath) {
    if ($line -match '^\s*([^#=]+?)\s*=\s*(.+?)\s*$') {
        $verMap[$Matches[1].Trim()] = $Matches[2].Trim()
    }
}
$Version = $verMap["VERSION"]
$Build = [int]$verMap["BUILD"]
if (-not $Version) { throw "version.env 缺少 VERSION" }

if ($BumpPatch) {
    if ($Version -notmatch '^(\d+)\.(\d+)\.(\d+)$') {
        throw "version.env 中的 VERSION ($Version) 不是合法的 X.Y.Z 格式，无法执行 -BumpPatch"
    }
    $NextPatch = [int]$Matches[3] + 1
    $Version = "$($Matches[1]).$($Matches[2]).$NextPatch"
    $Build = $Build + 1
    [System.IO.File]::WriteAllText($VersionEnvPath, "VERSION=$Version`nBUILD=$Build`n", [System.Text.UTF8Encoding]::new($false))
    Write-Host "==> 已自动递增版本并写回 version.env：VERSION=$Version, BUILD=$Build" -ForegroundColor Cyan
}

$forceFlagText = if ($ForceUpdate) { " [强制热更新]" } elseif ($MinSupportedBuild -gt 0) { " [强升基线 build < $MinSupportedBuild]" } else { "" }
Write-Host "==> 发布永箔工作台 v$Version (build $Build) [$Rid]$forceFlagText" -ForegroundColor Cyan

$dotnet = if (Test-Path "$env:USERPROFILE\.dotnet\dotnet.exe") { "$env:USERPROFILE\.dotnet\dotnet.exe" } else { "dotnet" }

# 2. 核心单元测试守门
if (-not $SkipTests) {
    Write-Host "==> 运行核心单元测试..." -ForegroundColor Cyan
    & $dotnet test (Join-Path $RepoRoot "tests\YongboOA.Core.Tests\YongboOA.Core.Tests.csproj") -c Release
    if ($LASTEXITCODE -ne 0) { throw "核心单元测试失败，已中止发布" }
}

# 3. 编译与发布自包含 WinUI 3 客户端
$Platform = if ($Rid -eq "win-arm64") { "ARM64" } else { "x64" }
$PublishDir = Join-Path $RepoRoot "artifacts\publish\$Rid"
$ReleaseDir = Join-Path $RepoRoot "artifacts\releases\$Rid"
if (Test-Path $PublishDir) { Remove-Item -Recurse -Force $PublishDir }
New-Item -ItemType Directory -Force -Path $PublishDir, $ReleaseDir | Out-Null

Write-Host "==> 编译发布自包含 WinUI 3 程序 ($Rid)..." -ForegroundColor Cyan
& $dotnet publish (Join-Path $RepoRoot "src\YongboOA.App\YongboOA.App.csproj") `
    -c Release `
    -r $Rid `
    -p:Platform=$Platform `
    -p:SelfContained=true `
    -p:Version=$Version `
    -p:AssemblyVersion="$Version.$Build" `
    -p:FileVersion="$Version.$Build" `
    -o $PublishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish 失败" }

# 清理发布目录中不需打入安装包的 .pdb 调试符号以进一步压缩体积
Get-ChildItem -Path $PublishDir -Filter "*.pdb" -Recurse -File | Remove-Item -Force -ErrorAction SilentlyContinue

# 4. 代码签名探测（Microsoft Azure Trusted Signing / Cert Store / PFX）与 Inno Setup 6 编译
$SigningEnvPath = Join-Path $env:USERPROFILE ".yongbooa-release\signing.env"
$SignScriptPath = Join-Path $PSScriptRoot "sign-binary.ps1"
$SigningActive = Test-Path $SigningEnvPath
if ($RequireSigning -and -not $SigningActive) {
    throw "已开启 -RequireSigning，但未找到代码签名配置：$SigningEnvPath（请先运行 .\scripts\setup-trusted-signing.ps1 并配置 Azure Trusted Signing）"
}

if ($SigningActive) {
    Write-Host "==> 检测到代码签名配置 ($SigningEnvPath)，正在签名应用主程序与核心程序集..." -ForegroundColor Cyan
    foreach ($binName in @("YongboOA.exe", "YongboOA.Core.dll")) {
        $binPath = Join-Path $PublishDir $binName
        if (Test-Path $binPath) {
            & $SignScriptPath -FilePath $binPath -ConfigPath $SigningEnvPath
            if ($LASTEXITCODE -ne 0) { throw "代码签名失败：$binName" }
        }
    }
} else {
    Write-Warning "未配置 $SigningEnvPath，本次产物将不含 Windows Authenticode 数字签名（在开启智能应用控制 SAC 的 Win11 上会被拦截；开通 Azure Trusted Signing 后复制模板为 signing.env 即可自动全链路签名）。"
}

$IssPath = Join-Path $RepoRoot "installer\YongboOA.iss"
if (-not (Test-Path $IssPath)) { throw "缺少 Inno Setup 安装脚本：$IssPath" }

$ExpectedSetupName = "YongboOA-$Version-$Rid-Setup.exe"
$ExpectedSetupPath = Join-Path $ReleaseDir $ExpectedSetupName
if (Test-Path $ExpectedSetupPath) { Remove-Item -Force $ExpectedSetupPath }

Write-Host "==> 使用 Inno Setup 6 编译精装安装向导 ($ExpectedSetupName)..." -ForegroundColor Cyan
$isccArgs = @(
    "/DAppVersion=$Version",
    "/DAppBuild=$Build",
    "/DAppRid=$Rid",
    "/DPublishDir=$PublishDir",
    "/DOutputDirPath=$ReleaseDir"
)
if ($SigningActive) {
    $isccArgs += "/DSignEnabled=1"
    $isccArgs += "/Syongbosign=powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$SignScriptPath`" -ConfigPath `"$SigningEnvPath`" -FilePath `$f"
}
$isccArgs += $IssPath

& $IsccPath @isccArgs
if ($LASTEXITCODE -ne 0) { throw "ISCC 编译精装安装器失败" }
if (-not (Test-Path $ExpectedSetupPath)) { throw "未找到编译产出的安装器：$ExpectedSetupPath" }

if ($SigningActive) {
    $setupSig = Get-AuthenticodeSignature $ExpectedSetupPath
    if ($setupSig.Status -ne "Valid") {
        throw "安装器数字签名校验未通过：Status=$($setupSig.Status) ($($setupSig.StatusMessage))"
    }
    Write-Host "==> 安装器 Authenticode 签名复验通过：$($setupSig.SignerCertificate.Subject)" -ForegroundColor Green
}

$PrimaryArtifact = Get-Item $ExpectedSetupPath
$SizeMb = [Math]::Round($PrimaryArtifact.Length / 1MB, 2)
Write-Host "==> 精装安装器编译完成：$($PrimaryArtifact.Name) ($SizeMb MB)" -ForegroundColor Green

# 5. 生成 Ed25519 签名清单 releases.win.json（含 installerType=inno 与强制更新策略）
$Sha256 = (Get-FileHash $PrimaryArtifact.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
$NotesArray = @($Notes -split '\|' | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' })
$Manifest = [ordered]@{
    version       = $Version
    build         = $Build
    minimumSystem = "10.0.19041"
    installerType = "inno"
    file          = $PrimaryArtifact.Name
    size          = $PrimaryArtifact.Length
    sha256        = $Sha256
    notes         = $NotesArray
    publishedAt   = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
    forceUpdate   = [bool]$ForceUpdate
}
if ($MinSupportedBuild -gt 0) {
    $Manifest["minSupportedBuild"] = $MinSupportedBuild
}
if (-not [string]::IsNullOrWhiteSpace($MinSupportedVersion)) {
    $Manifest["minSupportedVersion"] = $MinSupportedVersion.Trim()
}
if (-not [string]::IsNullOrWhiteSpace($ForceReason)) {
    $Manifest["forceReason"] = $ForceReason.Trim()
}
if (-not [string]::IsNullOrWhiteSpace($SilentArgs)) {
    $Manifest["silentArgs"] = $SilentArgs.Trim()
}

$ManifestPath = Join-Path $ReleaseDir "releases.win.json"
$ManifestJson = $Manifest | ConvertTo-Json -Depth 4
[System.IO.File]::WriteAllText($ManifestPath, $ManifestJson, [System.Text.UTF8Encoding]::new($false))
Write-Host "==> 已生成 $ManifestPath (SHA256: $Sha256, installerType=inno, forceUpdate=$($Manifest.forceUpdate))" -ForegroundColor Green

# 6. 使用 YongboOA.Core 内置 BouncyCastle Ed25519 签名 releases.win.json.sig 并使用内嵌公钥自验
$SigPath = "$ManifestPath.sig"
if ($PrivateKeyBase64) {
    $signTmp = Join-Path $env:TEMP "yongbooa-sign-tool"
    if (Test-Path $signTmp) { Remove-Item -Recurse -Force $signTmp }
    New-Item -ItemType Directory -Force -Path $signTmp | Out-Null
    $csprojXml = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="$RepoRoot\src\YongboOA.Core\YongboOA.Core.csproj" />
  </ItemGroup>
</Project>
"@
    $csCode = @'
using System.Text;
using YongboOA.Core.Update;
var data = File.ReadAllBytes(args[0]);
var priv = Convert.FromBase64String(args[2].Trim());
var sig = UpdateVerifier.Sign(priv, data);
var sigB64 = Convert.ToBase64String(sig);
File.WriteAllText(args[1], sigB64, new UTF8Encoding(false));
if (OtaConfig.PublicKey is { } pub)
{
    var parsed = UpdateVerifier.VerifyAndParseManifest(data, sigB64, pub);
    Console.WriteLine($"Ed25519 signature generated & self-verified OK! (version={parsed.Version}, build={parsed.Build}, type={parsed.InstallerType}, force={parsed.ForceUpdate}, minSupported={parsed.MinSupportedBuild}, notes={parsed.Notes.Count})");
}
else
{
    throw new InvalidOperationException("OtaConfig.PublicKey 未配置，无法自验签名");
}
'@
    [System.IO.File]::WriteAllText((Join-Path $signTmp "SignTool.csproj"), $csprojXml)
    [System.IO.File]::WriteAllText((Join-Path $signTmp "Program.cs"), $csCode)
    & $dotnet run --project $signTmp -- $ManifestPath $SigPath $PrivateKeyBase64
    $signExit = $LASTEXITCODE
    Remove-Item -Recurse -Force $signTmp
    if ($signExit -ne 0) { throw "Ed25519 签名或自验失败" }
} else {
    throw "缺少永箔工作台 Ed25519 私钥（请将私钥存放于 $DefaultPrivPath 或设置 YONGBOOA_OTA_PRIVATE_KEY）"
}

# 7. 可选单独递增 build
if ($BumpBuild -and -not $BumpPatch) {
    $NextBuild = $Build + 1
    [System.IO.File]::WriteAllText($VersionEnvPath, "VERSION=$Version`nBUILD=$NextBuild`n", [System.Text.UTF8Encoding]::new($false))
    Write-Host "==> version.env BUILD 已递增至 $NextBuild" -ForegroundColor Cyan
}

# 8. 经 dl.yongbo.cloud 预签名直传阿里云 OSS（OTA 通道 + 可选直链渠道上架）
function Publish-ToYongboCloud {
    param(
        [string]$AdminUrl,
        [string]$AdminPassword,
        [System.IO.FileInfo]$SetupFile,
        [string]$ArtifactDir,
        [string]$AppVersion,
        [bool]$AllowDowngradeFlag,
        [bool]$AlsoPublishDirectLink
    )

    Add-Type -AssemblyName System.Net.Http
    try {
        [System.Net.ServicePointManager]::SecurityProtocol = [System.Net.ServicePointManager]::SecurityProtocol -bor [System.Net.SecurityProtocolType]::Tls12
    } catch { }

    $baseUrl = $AdminUrl.TrimEnd('/')
    $handler = New-Object System.Net.Http.HttpClientHandler
    $handler.CookieContainer = New-Object System.Net.CookieContainer
    $handler.UseCookies = $true

    $http = New-Object System.Net.Http.HttpClient($handler)
    $http.Timeout = [TimeSpan]::FromMinutes(20)
    $http.DefaultRequestHeaders.Add("User-Agent", "YongboOA-Release/$AppVersion")

    $ossHttp = New-Object System.Net.Http.HttpClient
    $ossHttp.Timeout = [TimeSpan]::FromMinutes(20)

    function Put-FileToPresignedUrl([string]$UploadUrl, [string]$ContentType, [System.IO.FileInfo]$File) {
        $fs = [System.IO.File]::OpenRead($File.FullName)
        try {
            $sc = New-Object System.Net.Http.StreamContent($fs, 65536)
            $sc.Headers.ContentType = New-Object System.Net.Http.Headers.MediaTypeHeaderValue($ContentType)
            $sc.Headers.ContentLength = $File.Length
            $putResp = $ossHttp.PutAsync($UploadUrl, $sc).GetAwaiter().GetResult()
            $putBody = $putResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
            $sc.Dispose()
            if (-not $putResp.IsSuccessStatusCode) {
                throw "直传 OSS 失败 ($($File.Name), HTTP $([int]$putResp.StatusCode)): $putBody"
            }
            $putResp.Dispose()
        } finally {
            $fs.Dispose()
        }
    }

    try {
        Write-Host "==> 登录分发管理台 ($baseUrl)..." -ForegroundColor Cyan
        $loginJson = (@{ password = $AdminPassword } | ConvertTo-Json -Compress)
        $loginContent = New-Object System.Net.Http.StringContent($loginJson, [System.Text.Encoding]::UTF8, "application/json")
        $loginResp = $http.PostAsync("$baseUrl/api/login", $loginContent).GetAwaiter().GetResult()
        $loginBody = $loginResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        $loginContent.Dispose()
        if (-not $loginResp.IsSuccessStatusCode) {
            throw "分发管理台登录失败 (HTTP $([int]$loginResp.StatusCode)): $loginBody"
        }
        $loginResp.Dispose()

        $contentType = "application/vnd.microsoft.portable-executable"
        $sizeMb = [Math]::Round($SetupFile.Length / 1MB, 2)

        # (A) 上传到 OTA 前缀 /yongbooa/win/ 并原子提交签名清单
        Write-Host "==> [OTA] 申请预签名并直传 OSS：$($SetupFile.Name) ($sizeMb MB)..." -ForegroundColor Cyan
        $preJson = (@{ filename = $SetupFile.Name; content_type = $contentType } | ConvertTo-Json -Compress)
        $preContent = New-Object System.Net.Http.StringContent($preJson, [System.Text.Encoding]::UTF8, "application/json")
        $preResp = $http.PostAsync("$baseUrl/api/ota/yongbooa/presign", $preContent).GetAwaiter().GetResult()
        $preBody = $preResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        $preContent.Dispose()
        if (-not $preResp.IsSuccessStatusCode) {
            throw "申请 OTA 预签名 URL 失败 (HTTP $([int]$preResp.StatusCode)): $preBody"
        }
        $preResp.Dispose()
        $preObj = $preBody | ConvertFrom-Json
        Put-FileToPresignedUrl -UploadUrl ([string]$preObj.upload_url) -ContentType ([string]$preObj.content_type) -File $SetupFile

        Write-Host "==> [OTA] 原子提交发布（服务端校验 Ed25519 签名、OSS 文件体积并配置 no-store 缓存）..." -ForegroundColor Cyan
        $manifestBytes = [System.IO.File]::ReadAllBytes((Join-Path $ArtifactDir "releases.win.json"))
        $sigText = [System.IO.File]::ReadAllText((Join-Path $ArtifactDir "releases.win.json.sig")).Trim()
        $commitPayload = [ordered]@{
            manifest_b64    = [Convert]::ToBase64String($manifestBytes)
            signature_b64   = $sigText
            artifact_files  = @($SetupFile.Name)
            allow_downgrade = $AllowDowngradeFlag
        }
        $commitJson = $commitPayload | ConvertTo-Json -Depth 4 -Compress
        $commitContent = New-Object System.Net.Http.StringContent($commitJson, [System.Text.Encoding]::UTF8, "application/json")
        $commitResp = $http.PostAsync("$baseUrl/api/ota/yongbooa/commit", $commitContent).GetAwaiter().GetResult()
        $commitBody = $commitResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        $commitContent.Dispose()
        if (-not $commitResp.IsSuccessStatusCode) {
            throw "OTA 原子提交失败 (HTTP $([int]$commitResp.StatusCode)): $commitBody"
        }
        $commitResp.Dispose()
        Write-Host "==> [OTA] 热更新原子发布成功：$commitBody" -ForegroundColor Green

        # (B) 可选同步直传并上架 dl.yongbo.cloud「yongboOA」(win) OSS 直链渠道
        if ($AlsoPublishDirectLink) {
            Write-Host "==> [直链渠道] 申请预签名并直传至 yongboOA (win) 桶根目录：$($SetupFile.Name) ($sizeMb MB)..." -ForegroundColor Cyan
            $dlPreJson = (@{ platform = "win"; filename = $SetupFile.Name; content_type = $contentType; keep_existing_name = $false } | ConvertTo-Json -Compress)
            $dlPreContent = New-Object System.Net.Http.StringContent($dlPreJson, [System.Text.Encoding]::UTF8, "application/json")
            $dlPreResp = $http.PostAsync("$baseUrl/api/admin/presign", $dlPreContent).GetAwaiter().GetResult()
            $dlPreBody = $dlPreResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
            $dlPreContent.Dispose()
            if (-not $dlPreResp.IsSuccessStatusCode) {
                throw "申请直链渠道预签名失败 (HTTP $([int]$dlPreResp.StatusCode)): $dlPreBody"
            }
            $dlPreResp.Dispose()
            $dlPreObj = $dlPreBody | ConvertFrom-Json
            Put-FileToPresignedUrl -UploadUrl ([string]$dlPreObj.upload_url) -ContentType ([string]$dlPreObj.content_type) -File $SetupFile

            Write-Host "==> [直链渠道] 上架 OSS 公开直链..." -ForegroundColor Cyan
            $pubJson = (@{ platform = "win"; object_key = [string]$dlPreObj.object_key; delete_old = $false } | ConvertTo-Json -Compress)
            $pubContent = New-Object System.Net.Http.StringContent($pubJson, [System.Text.Encoding]::UTF8, "application/json")
            $pubResp = $http.PostAsync("$baseUrl/api/admin/publish", $pubContent).GetAwaiter().GetResult()
            $pubBody = $pubResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
            $pubContent.Dispose()
            if (-not $pubResp.IsSuccessStatusCode) {
                throw "直链渠道上架失败 (HTTP $([int]$pubResp.StatusCode)): $pubBody"
            }
            $pubResp.Dispose()
            Write-Host "==> [直链渠道] yongboOA OSS 直链已正式上架：$($dlPreObj.oss_url)" -ForegroundColor Green
        }
    } finally {
        $ossHttp.Dispose()
        $http.Dispose()
        $handler.Dispose()
    }
}

if (-not $SkipUpload) {
    $AdminEnvPath = Join-Path $env:USERPROFILE ".yongbooa-release\admin.env"
    if (-not (Test-Path $AdminEnvPath)) {
        throw "未找到本机管理台配置文件：$AdminEnvPath（如需仅本地打包请传 -SkipUpload）"
    }

    $adminMap = @{}
    foreach ($line in Get-Content $AdminEnvPath -Encoding UTF8) {
        if ($line -match '^\s*([^#=]+?)\s*=\s*(.+?)\s*$') {
            $adminMap[$Matches[1].Trim()] = $Matches[2].Trim().Trim('"').Trim("'")
        }
    }

    $AdminUrl = if ($AdminUrlOverride) { $AdminUrlOverride.Trim() } else { $adminMap["ADMIN_URL"] }
    $AdminPassword = $adminMap["ADMIN_PASSWORD"]
    if ([string]::IsNullOrWhiteSpace($AdminUrl) -or [string]::IsNullOrWhiteSpace($AdminPassword)) {
        throw "$AdminEnvPath 缺少 ADMIN_URL 或 ADMIN_PASSWORD"
    }

    Publish-ToYongboCloud `
        -AdminUrl $AdminUrl `
        -AdminPassword $AdminPassword `
        -SetupFile $PrimaryArtifact `
        -ArtifactDir $ReleaseDir `
        -AppVersion $Version `
        -AllowDowngradeFlag ([bool]$AllowDowngrade) `
        -AlsoPublishDirectLink ([bool]$PublishDirectLink)
}

Write-Host "==> 永箔工作台发布流程完成！产物目录：$ReleaseDir" -ForegroundColor Green
