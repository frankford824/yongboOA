<#
.SYNOPSIS
    永箔工作台 Windows 客户端一键自包含编译与打包脚本（参考 CHH Verge 发布流程）。
.EXAMPLE
    .\scripts\build-release.ps1 -Rid win-x64
#>
param(
    [ValidateSet("win-x64", "win-arm64")]
    [string]$Rid = "win-x64",
    [switch]$Zip
)

$ErrorActionPreference = "Stop"
$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
$Platform = if ($Rid -eq "win-arm64") { "ARM64" } else { "x64" }
$PublishDir = Join-Path $RepoRoot "artifacts\publish\$Rid"

$dotnet = if (Test-Path "$env:USERPROFILE\.dotnet\dotnet.exe") { "$env:USERPROFILE\.dotnet\dotnet.exe" } else { "dotnet" }

Write-Host "==> 1/3 运行核心单元测试..." -ForegroundColor Cyan
& $dotnet test (Join-Path $RepoRoot "tests\YongboOA.Core.Tests\YongboOA.Core.Tests.csproj") -c Release
if ($LASTEXITCODE -ne 0) { throw "单元测试失败" }

Write-Host "==> 2/3 发布 WinUI 3 自包含客户端 ($Rid)..." -ForegroundColor Cyan
if (Test-Path $PublishDir) { Remove-Item -Recurse -Force $PublishDir }
New-Item -ItemType Directory -Force -Path $PublishDir | Out-Null

& $dotnet publish (Join-Path $RepoRoot "src\YongboOA.App\YongboOA.App.csproj") `
    -c Release `
    -r $Rid `
    -p:Platform=$Platform `
    -p:SelfContained=true `
    -o $PublishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish 失败" }

Write-Host "==> 3/3 发布产物就绪：$PublishDir\YongboOA.exe" -ForegroundColor Green

if ($Zip) {
    $ReleaseDir = Join-Path $RepoRoot "artifacts\releases\$Rid"
    New-Item -ItemType Directory -Force -Path $ReleaseDir | Out-Null
    $ZipPath = Join-Path $ReleaseDir "YongboOA-$Rid-Portable.zip"
    if (Test-Path $ZipPath) { Remove-Item -Force $ZipPath }
    Compress-Archive -Path "$PublishDir\*" -DestinationPath $ZipPath -Force
    Write-Host "==> 已生成便携压缩包：$ZipPath" -ForegroundColor Green
}
