<#
.SYNOPSIS
    永箔工作台 Windows 一键热更新发布流水线（完整对齐 CHH Verge 实战修复方案 + 强制热更新策略）：
    可选递增版本(-BumpPatch) → 自包含 WinUI 3 发布 (win-x64 / win-arm64)
    → Velopack 独立渠道打包（--channel win-x64 → releases.win-x64.json，保留旧 *-full.nupkg 自动产出增量 delta.nupkg）
    → 生成含强制更新策略字段的 releases.win.json 并用 Ed25519 签名与自验
    → 清单隔离防回归自检 → 经 dl.yongbo.cloud 预签名直传阿里云 OSS + 服务端验签原子发布（未传 -SkipUpload 时）。
.EXAMPLE
    .\scripts\release.ps1 -Rid win-x64 -BumpPatch -Notes "高清抗锯齿角标|托盘体验优化|热更新上线"
.EXAMPLE
    .\scripts\release.ps1 -Rid win-x64 -BumpPatch -ForceUpdate -ForceReason "结算与登录安全协议升级，须立即更新" -Notes "关键安全修复"
.EXAMPLE
    .\scripts\release.ps1 -Rid win-x64 -BumpPatch -MinSupportedBuild 5 -ForceReason "旧版 build < 5 停止兼容" -Notes "架构升级"
.EXAMPLE
    .\scripts\release.ps1 -Rid win-x64 -Notes "本地打包验证" -SkipUpload
#>
param(
    [ValidateSet("win-x64", "win-arm64")]
    [string]$Rid = "win-x64",
    [string]$Notes = "永箔工作台 Windows 正式发布|高清抗锯齿任务栏未读角标|默认关闭收起到系统托盘常驻|Velopack 增量热更新与 Ed25519 签名校验",
    [string]$PrivateKeyBase64 = $env:YONGBOOA_OTA_PRIVATE_KEY,
    [string]$AdminUrlOverride = $env:YONGBOOA_OTA_ADMIN_URL,
    [switch]$ForceUpdate,
    [int]$MinSupportedBuild = 0,
    [string]$ForceReason = "",
    [switch]$AllowDowngrade,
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

# 2. 编译与发布自包含程序（仅清空 PublishDir，刻意保留 ReleaseDir 中旧的 *-full.nupkg 以便 Velopack 生成增量 delta.nupkg）
$Platform = if ($Rid -eq "win-arm64") { "ARM64" } else { "x64" }
$PublishDir = Join-Path $RepoRoot "artifacts\publish\$Rid"
$ReleaseDir = Join-Path $RepoRoot "artifacts\releases\$Rid"
if (Test-Path $PublishDir) { Remove-Item -Recurse -Force $PublishDir }
New-Item -ItemType Directory -Force -Path $PublishDir, $ReleaseDir | Out-Null

$dotnet = if (Test-Path "$env:USERPROFILE\.dotnet\dotnet.exe") { "$env:USERPROFILE\.dotnet\dotnet.exe" } else { "dotnet" }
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

# 3. 使用 Velopack (vpk) 打包 Setup.exe 与增量更新包（强制独立渠道 $Rid → releases.$Rid.json，绝不覆盖 releases.win.json）
$vpk = Get-Command vpk -ErrorAction SilentlyContinue
$AppIcon = Join-Path $RepoRoot "src\YongboOA.App\Assets\app.ico"
if ($vpk) {
    Write-Host "==> 使用 Velopack 打包安装器与增量包（独立渠道 $Rid → releases.$Rid.json）..." -ForegroundColor Cyan
    $vpkArgs = @(
        "pack",
        "--packId", "YongboOA",
        "--packVersion", $Version,
        "--packTitle", "永箔工作台",
        "--packAuthors", "永箔科技",
        "--packDir", $PublishDir,
        "--mainExe", "YongboOA.exe",
        "--icon", $AppIcon,
        "--shortcuts", "Desktop,StartMenuRoot",
        "--outputDir", $ReleaseDir,
        "--channel", $Rid,
        "--runtime", $Rid
    )
    & vpk @vpkArgs
    if ($LASTEXITCODE -ne 0) { throw "vpk pack 失败" }
} else {
    Write-Warning "未检测到 vpk CLI（可通过 dotnet tool install -g vpk 安装），生成便携压缩包作为回退产物。"
    $ZipPath = Join-Path $ReleaseDir "YongboOA-$Version-$Rid.zip"
    Compress-Archive -Path "$PublishDir\*" -DestinationPath $ZipPath -Force
}

# 4. 生成签名清单 releases.win.json（含强制更新策略字段）
$PrimaryArtifact = Get-ChildItem $ReleaseDir -File | Where-Object { $_.Name -match 'Setup\.exe$' } | Select-Object -First 1
if (-not $PrimaryArtifact) {
    $PrimaryArtifact = Get-ChildItem $ReleaseDir -File | Where-Object { $_.Name -match '\.nupkg$|\.zip$' } | Select-Object -First 1
}
if (-not $PrimaryArtifact) { throw "未在 $ReleaseDir 找到发布产物" }

$Sha256 = (Get-FileHash $PrimaryArtifact.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
$NotesArray = @($Notes -split '\|' | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' })
$Manifest = [ordered]@{
    version       = $Version
    build         = $Build
    minimumSystem = "10.0.19041"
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
if (-not [string]::IsNullOrWhiteSpace($ForceReason)) {
    $Manifest["forceReason"] = $ForceReason.Trim()
}

$ManifestPath = Join-Path $ReleaseDir "releases.win.json"
$ManifestJson = $Manifest | ConvertTo-Json -Depth 4
[System.IO.File]::WriteAllText($ManifestPath, $ManifestJson, [System.Text.UTF8Encoding]::new($false))
Write-Host "==> 已生成 $ManifestPath (SHA256: $Sha256, forceUpdate=$($Manifest.forceUpdate))" -ForegroundColor Green

# 5. 使用 YongboOA.Core 内置 BouncyCastle Ed25519 签名 releases.win.json.sig 并使用内嵌公钥自验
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
    Console.WriteLine($"Ed25519 signature generated & self-verified OK! (version={parsed.Version}, build={parsed.Build}, force={parsed.ForceUpdate}, minSupported={parsed.MinSupportedBuild}, notes={parsed.Notes.Count})");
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

# 6. 防回归清单隔离自检（复刻 CHH Verge 4e4211b 修复）：确保 releases.$Rid.json 与 releases.win.json 独立共存互未覆盖
$VpkFeedName = "releases.$Rid.json"
$VpkFeedPath = Join-Path $ReleaseDir $VpkFeedName
if ($vpk) {
    if (-not (Test-Path $VpkFeedPath)) { throw "缺少 Velopack 渠道清单：$VpkFeedPath" }
    $vpkJson = Get-Content $VpkFeedPath -Raw -Encoding UTF8 | ConvertFrom-Json
    if (-not $vpkJson.Assets -or $vpkJson.Assets.Count -eq 0) { throw "Velopack 清单 $VpkFeedPath 缺少 Assets 字段，疑似被覆盖！" }
    $ourJson = Get-Content $ManifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
    if (-not $ourJson.version -or -not $ourJson.sha256) { throw "签名清单 $ManifestPath 格式异常！" }
    Write-Host "==> 清单隔离自检通过：$VpkFeedName (Velopack Assets=$($vpkJson.Assets.Count)) 与 releases.win.json (签名清单 v$($ourJson.version)) 独立共存" -ForegroundColor Green
}

# 7. 可选单独递增 build
if ($BumpBuild -and -not $BumpPatch) {
    $NextBuild = $Build + 1
    [System.IO.File]::WriteAllText($VersionEnvPath, "VERSION=$Version`nBUILD=$NextBuild`n", [System.Text.UTF8Encoding]::new($false))
    Write-Host "==> version.env BUILD 已递增至 $NextBuild" -ForegroundColor Cyan
}

# 8. 经 dl.yongbo.cloud 预签名直传阿里云 OSS 并原子提交发布（先传二进制包，最后服务端验签发布清单）
function Publish-ToYongboOta {
    param(
        [string]$AdminUrl,
        [string]$AdminPassword,
        [string]$ArtifactDir,
        [string]$FeedFileName,
        [string]$AppVersion,
        [bool]$AllowDowngradeFlag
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

    try {
        Write-Host "==> 登录 OTA 分发管理台 ($baseUrl)..." -ForegroundColor Cyan
        $loginJson = (@{ password = $AdminPassword } | ConvertTo-Json -Compress)
        $loginContent = New-Object System.Net.Http.StringContent($loginJson, [System.Text.Encoding]::UTF8, "application/json")
        $loginResp = $http.PostAsync("$baseUrl/api/login", $loginContent).GetAwaiter().GetResult()
        $loginBody = $loginResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        $loginContent.Dispose()
        if (-not $loginResp.IsSuccessStatusCode) {
            throw "OTA 管理台登录失败 (HTTP $([int]$loginResp.StatusCode)): $loginBody"
        }
        $loginResp.Dispose()

        # 仅预签名直传二进制与辅助文件（清单与签名文件放到最后一步由 /api/ota/yongbooa/commit 服务端验签原子发布）
        $manifestExclude = @("releases.win.json", "releases.win.json.sig", $FeedFileName)
        $uploadFiles = @(Get-ChildItem -Path $ArtifactDir -File | Where-Object {
            $_.Name -notin $manifestExclude -and ($_.Name -match '\.(exe|nupkg|zip)$' -or $_.Name -eq 'RELEASES')
        } | Sort-Object Name)

        if ($uploadFiles.Count -eq 0) { throw "未找到任何可上传的二进制产物" }

        $uploadedNames = New-Object System.Collections.Generic.List[string]
        $idx = 0
        foreach ($file in $uploadFiles) {
            $idx++
            $sizeMb = [Math]::Round($file.Length / 1MB, 2)
            $contentType = if ($file.Name -match '\.exe$') { "application/vnd.microsoft.portable-executable" }
                elseif ($file.Name -match '\.nupkg$|\.zip$') { "application/zip" }
                else { "application/octet-stream" }

            Write-Host ("==> [{0}/{1}] 申请预签名并直传 OSS：{2} ({3:F2} MB)..." -f $idx, $uploadFiles.Count, $file.Name, $sizeMb) -ForegroundColor Cyan
            $preJson = (@{ filename = $file.Name; content_type = $contentType } | ConvertTo-Json -Compress)
            $preContent = New-Object System.Net.Http.StringContent($preJson, [System.Text.Encoding]::UTF8, "application/json")
            $preResp = $http.PostAsync("$baseUrl/api/ota/yongbooa/presign", $preContent).GetAwaiter().GetResult()
            $preBody = $preResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
            $preContent.Dispose()
            if (-not $preResp.IsSuccessStatusCode) {
                throw "申请预签名 URL 失败 ($($file.Name), HTTP $([int]$preResp.StatusCode)): $preBody"
            }
            $preResp.Dispose()
            $preObj = $preBody | ConvertFrom-Json

            $fs = [System.IO.File]::OpenRead($file.FullName)
            try {
                $sc = New-Object System.Net.Http.StreamContent($fs, 65536)
                $sc.Headers.ContentType = New-Object System.Net.Http.Headers.MediaTypeHeaderValue($preObj.content_type)
                $sc.Headers.ContentLength = $file.Length
                $putResp = $ossHttp.PutAsync([string]$preObj.upload_url, $sc).GetAwaiter().GetResult()
                $putBody = $putResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
                $sc.Dispose()
                if (-not $putResp.IsSuccessStatusCode) {
                    throw "直传 OSS 失败 ($($file.Name), HTTP $([int]$putResp.StatusCode)): $putBody"
                }
                $putResp.Dispose()
            } finally {
                $fs.Dispose()
            }
            $uploadedNames.Add($file.Name)
        }

        Write-Host "==> 原子提交发布（服务端校验 Ed25519 签名、OSS 文件大小、Velopack 清单隔离并设置 no-store 缓存）..." -ForegroundColor Cyan
        $manifestBytes = [System.IO.File]::ReadAllBytes((Join-Path $ArtifactDir "releases.win.json"))
        $sigText = [System.IO.File]::ReadAllText((Join-Path $ArtifactDir "releases.win.json.sig")).Trim()
        $feedBytes = if (Test-Path (Join-Path $ArtifactDir $FeedFileName)) { [System.IO.File]::ReadAllBytes((Join-Path $ArtifactDir $FeedFileName)) } else { $null }

        $commitPayload = [ordered]@{
            manifest_b64       = [Convert]::ToBase64String($manifestBytes)
            signature_b64      = $sigText
            velopack_feed_name = if ($feedBytes) { $FeedFileName } else { "" }
            velopack_feed_b64  = if ($feedBytes) { [Convert]::ToBase64String($feedBytes) } else { "" }
            artifact_files     = $uploadedNames.ToArray()
            allow_downgrade    = $AllowDowngradeFlag
        }
        $commitJson = $commitPayload | ConvertTo-Json -Depth 4 -Compress
        $commitContent = New-Object System.Net.Http.StringContent($commitJson, [System.Text.Encoding]::UTF8, "application/json")
        $commitResp = $http.PostAsync("$baseUrl/api/ota/yongbooa/commit", $commitContent).GetAwaiter().GetResult()
        $commitBody = $commitResp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        $commitContent.Dispose()
        if (-not $commitResp.IsSuccessStatusCode) {
            throw "原子发布提交失败 (HTTP $([int]$commitResp.StatusCode)): $commitBody"
        }
        $commitResp.Dispose()
        Write-Host "==> 永箔工作台热更新原子发布成功！服务端响应：$commitBody" -ForegroundColor Green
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

    Publish-ToYongboOta `
        -AdminUrl $AdminUrl `
        -AdminPassword $AdminPassword `
        -ArtifactDir $ReleaseDir `
        -FeedFileName $VpkFeedName `
        -AppVersion $Version `
        -AllowDowngradeFlag ([bool]$AllowDowngrade)
}

Write-Host "==> 永箔工作台发布流程完成！产物目录：$ReleaseDir" -ForegroundColor Green
