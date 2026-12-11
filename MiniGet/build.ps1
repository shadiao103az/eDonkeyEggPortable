$ErrorActionPreference = "Stop"

$root = $PSScriptRoot
$workspace = Split-Path $root -Parent
# 优先用仓库根的便携版 SDK；没有就退回系统 PATH 里的 dotnet。
$dotnet = Join-Path $workspace ".tools\dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) {
    $dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $dotnetCmd) { throw "找不到 dotnet。请安装 .NET 8 SDK，或把便携版 SDK 放到 .tools\dotnet\ 下。" }
    $dotnet = $dotnetCmd.Source
}

Write-Host "== 构建 电驴蛋便携版 =="
& $dotnet build (Join-Path $root "src\MiniGet.csproj") -c Release -v m --nologo
if ($LASTEXITCODE -ne 0) { throw "构建失败" }

$bin = Join-Path $root "src\bin\Release\net472"
$distRoot = Join-Path $root "dist"
$dist = Join-Path $distRoot "电驴蛋便携版-2.9-Win7-Win8.1"
$zip = Join-Path $distRoot "电驴蛋便携版-2.9-Win7-Win8.1.zip"

Write-Host "== 收集发布文件 =="
if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory -Force $dist | Out-Null

Copy-Item (Join-Path $bin "eDonkeyEggPortable.exe") $dist
Copy-Item (Join-Path $bin "eDonkeyEggPortable.exe.config") $dist
Copy-Item (Join-Path $bin "MonoTorrent.dll") $dist
Copy-Item (Join-Path $bin "ReusableTasks.dll") $dist

Copy-Item (Join-Path $root "engine") (Join-Path $dist "engine") -Recurse
Copy-Item (Join-Path $root "licenses") (Join-Path $dist "licenses") -Recurse
Copy-Item (Join-Path $root "README.md") $dist
Get-ChildItem $root -Filter "screenshot-*.png" | Copy-Item -Destination $dist

Write-Host "== 打包 zip =="
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $dist "*") -DestinationPath $zip -Force

Write-Host ""
Write-Host ("发布目录：" + $dist)
Write-Host ("压缩包：" + $zip)
Get-ChildItem $dist -File | ForEach-Object { "  {0,-20} {1:N0} 字节" -f $_.Name, $_.Length }
