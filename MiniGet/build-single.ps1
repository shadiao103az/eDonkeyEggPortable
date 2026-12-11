param(
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"

$root = $PSScriptRoot
$workspace = Split-Path $root -Parent
# 优先用仓库根的便携版 SDK；没有就退回系统 PATH 里的 dotnet。
$dotnet = Join-Path $workspace ".tools\dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) {
    $dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $dotnetCmd) { throw "找不到 dotnet。请安装 .NET 8 SDK，或把便携版 SDK 放到 .tools\dotnet\ 下。" }
    $dotnet = $dotnetCmd.Source
} else {
    $env:DOTNET_ROOT = Join-Path $workspace ".tools\dotnet"
}

Write-Host "== 构建 电驴蛋便携版 单文件版 =="

# 1. 把 eMule 引擎打成 zip，构建时作为资源嵌进 exe。
$engineZip = Join-Path $root "src\engine.zip"
if (Test-Path $engineZip) { Remove-Item $engineZip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    (Join-Path $root "engine"),
    $engineZip,
    [System.IO.Compression.CompressionLevel]::Optimal,
    $false)
Write-Host ("引擎载荷：" + [math]::Round((Get-Item $engineZip).Length / 1MB, 2) + " MB")

try {
    if (-not $SkipBuild) {
        & $dotnet build (Join-Path $root "src\MiniGet.csproj") -c Release -v q --nologo
        if ($LASTEXITCODE -ne 0) { throw "构建失败" }
    }

    $bin = Join-Path $root "src\bin\Release\net472"
    $distRoot = Join-Path $root "dist"
    $dist = Join-Path $distRoot "电驴蛋便携版-2.9-单文件"
    if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
    New-Item -ItemType Directory -Force $dist | Out-Null

    Copy-Item (Join-Path $bin "eDonkeyEggPortable.exe") $dist
    Copy-Item (Join-Path $root "README.md") $dist

    $extra = Get-ChildItem $dist -File | Where-Object { $_.Name -ne "eDonkeyEggPortable.exe" -and $_.Name -ne "README.md" }
    if ($extra) { throw ("单文件目录里混入了额外文件：" + ($extra.Name -join ", ")) }

    Write-Host ""
    Write-Host ("单文件：" + (Join-Path $dist "eDonkeyEggPortable.exe"))
    Write-Host ("大小：" + [math]::Round((Get-Item (Join-Path $dist "eDonkeyEggPortable.exe")).Length / 1MB, 2) + " MB")
    Write-Host "提示：单文件版第一次启动会把 eMule 引擎解压到 %LOCALAPPDATA%\eDonkeyEggPortable\ed2k\engine。"
}
finally {
    if (Test-Path $engineZip) { Remove-Item $engineZip -Force -ErrorAction SilentlyContinue }
}
