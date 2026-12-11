# 电驴蛋便携版（eDonkeyEgg Portable）

把 **BT 种子、磁力链接和 eD2k 链接** 收进一个小窗口的 Windows 下载工具。用 .NET Framework 4.7.2 + WPF 写成，不依赖 WinUI 3，发布包也不需要另外安装 .NET 运行时，**Win7 SP1 到 Win11 都能跑**。原来的 **MiniGet 微载** 从 2.9 版起改名为「电驴蛋便携版」：同一个程序，换名字、换图标，并补上了「关于」窗口。

![主界面](MiniGet/screenshot-empty.png)

> 当前源码版本：**3.0.0**

## 功能概览

- 一条输入框通吃 `magnet:?xt=...`、`ed2k://|file|...` 和 40 位 BT info hash，也可以拖入 `.torrent`
- BT、磁力、eD2k 任务统一列表，统一暂停 / 取消，断点续传与 fast resume
- 完成后自动计算 SHA1 / MD5，eD2k 任务额外计算 MD4 并与链接中的哈希比对
- 不吸血：上传槽常开，下载完成后继续做种 / 共享
- 单文件版：一个 3.6 MB 的 exe，引擎和 DLL 全部内嵌，拷到任何目录双击即用

完整说明（功能、使用、数据目录、下载速度细节）见 **[MiniGet/README.md](MiniGet/README.md)**。

## 目录结构

```
MiniGet/             目录名保留为 MiniGet，构建脚本与旧链接不受影响
  src/               WPF 应用（Core/ 为与界面无关的下载引擎层，Core/Ed2k/ 为 eMule 引擎驱动）
  engine/            随包的 eMule 0.50a 引擎
  licenses/          MonoTorrent / ReusableTasks / eMule 许可
  tools/             端到端自测（Harness）、速度测试（Bench）与 UI 自动化脚本
  testdata/          示例种子
  build.ps1          常规版发布脚本
  build-single.ps1   单文件版发布脚本
  pack-source.ps1    重新生成 dist 里的源码包
  README.md          功能、使用与构建说明
```

## 构建

需要 .NET 8 SDK（用于 net472 目标）与 Windows。未全局安装时，可把便携版 SDK 放到仓库根的 `.tools\dotnet\`，构建脚本会自动使用。

```powershell
cd MiniGet
powershell -ExecutionPolicy Bypass -File .\build.ps1          # 常规版 → dist\电驴蛋便携版-3.0-Win7-Win8.1.zip
powershell -ExecutionPolicy Bypass -File .\build-single.ps1   # 单文件版 → dist\电驴蛋便携版-3.0-单文件\eDonkeyEggPortable.exe
```

`build.ps1` 构建 `src\MiniGet.csproj`（生成的程序叫 `eDonkeyEggPortable.exe`），收集 exe、`MonoTorrent.dll`、`ReusableTasks.dll` 和 `engine\` 后打包 zip；`build-single.ps1` 先把 `engine\` 压成 zip 嵌进 exe，只放出一个 `eDonkeyEggPortable.exe`。

## 运行环境

- Windows 7 SP1 / 8.1 / 10 / 11，x64（Win7 需已安装 .NET Framework 4.7.2 或更高版本）
- 常规版为便携式发布，解压即用；单文件版首次启动会把 eMule 引擎解压到 `%LOCALAPPDATA%\eDonkeyEggPortable\ed2k\engine`
- 旧版 `%LOCALAPPDATA%\MiniGet` 的数据会在第一次启动时自动迁移

## 许可

- 电驴蛋便携版自身代码：[MIT](LICENSE)
- MonoTorrent / ReusableTasks：MIT，见 `MiniGet/licenses/`
- eMule 0.50a 引擎：GPL v2，见 `MiniGet/licenses/eMule-GPLv2.txt` 与 `MiniGet/engine/readme.txt`

本软件与 eMule 官方、MonoTorrent 官方无隶属关系。

## 制作

本软件由 B 站 UP 主 **沙雕幺零三**（UID:1014355041）和 **BSOD-Winme**（UID:1175873768）使用 DeepSeek Harness 制作。
