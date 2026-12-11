$ErrorActionPreference = "Stop"

# 打包 电驴蛋便携版 的源码（不含编译产物），输出到 dist\电驴蛋便携版-3.0-source.zip。
$root = $PSScriptRoot
$distRoot = Join-Path $root "dist"
$sourceZip = Join-Path $distRoot "电驴蛋便携版-3.0-source.zip"
$stage = Join-Path $root "obj\source"
$srcRoot = Join-Path $stage "电驴蛋便携版-3.0-source"

Write-Host "== 打包 电驴蛋便携版 源码 =="
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $srcRoot | Out-Null

Copy-Item (Join-Path $root "src") (Join-Path $srcRoot "src") -Recurse -Force
Copy-Item (Join-Path $root "engine") (Join-Path $srcRoot "engine") -Recurse -Force
Copy-Item (Join-Path $root "licenses") (Join-Path $srcRoot "licenses") -Recurse -Force
Copy-Item (Join-Path $root "tools") (Join-Path $srcRoot "tools") -Recurse -Force
if (Test-Path (Join-Path $root "testdata")) {
    Copy-Item (Join-Path $root "testdata") (Join-Path $srcRoot "testdata") -Recurse -Force
}
Copy-Item (Join-Path $root "build.ps1") $srcRoot
Copy-Item (Join-Path $root "build-single.ps1") $srcRoot
Copy-Item (Join-Path $root "README.md") $srcRoot
Copy-Item (Join-Path $root "pack-source.ps1") $srcRoot
Get-ChildItem $root -Filter "screenshot-*.png" | Copy-Item -Destination $srcRoot

# 编译产物、临时引擎包、打包中间目录都不要。
Get-ChildItem $srcRoot -Recurse -Directory -Include bin, obj, dist | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
Get-ChildItem $srcRoot -Recurse -File -Include *.pdb,*.xbf,engine.zip | Remove-Item -Force -ErrorAction SilentlyContinue
Get-ChildItem $srcRoot -Recurse -Directory -Filter engine.zip | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue

New-Item -ItemType Directory -Force $distRoot | Out-Null
if (Test-Path $sourceZip) { Remove-Item $sourceZip -Force }
Compress-Archive -Path (Join-Path $srcRoot "*") -DestinationPath $sourceZip -CompressionLevel Optimal
Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue

Write-Host ""
Write-Host ("源码包：" + $sourceZip)
Write-Host ("大小：" + [math]::Round((Get-Item $sourceZip).Length / 1MB, 2) + " MB")
