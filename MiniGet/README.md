# 电驴蛋便携版（eDonkeyEgg Portable）

> 原来的 **MiniGet 微载** 从这一版起改名为 **电驴蛋便携版**：同一个程序，换名字、换图标，并补上了「关于」窗口。

一个把 **BitTorrent 种子 / 磁力链 / eD2k 链接** 三种下载方式合在一起的小工具。窗口只有一个小对话框那么大，没有广告、没有会员、没有捆绑，也不做吸血客户端。用 .NET Framework 4.7.2 + WPF 写成，**不需要 WinUI 3 / .NET 运行时包**，Win7 SP1 到 Win11 都能跑。

![电驴蛋便携版 主界面](screenshot-empty.png)

## 单文件版

`dist\电驴蛋便携版-3.0-单文件\eDonkeyEggPortable.exe` 是**单文件版**：只有一个 3.6 MB 的 exe，MonoTorrent、ReusableTasks 和随包的 eMule 引擎都嵌在里面，拷到任何目录双击就能用，不需要 DLL，也不需要 `engine\` 文件夹。

- 第一次启动会把内置的 eMule 引擎解压到 `%LOCALAPPDATA%\eDonkeyEggPortable\ed2k\engine`（约 5 MB，之后不再重复解压）。
- 如果 exe 旁边存在 `engine\` 目录（绿色版），优先用旁边的引擎，方便替换/调试。
- 从旧版 MiniGet 升级：第一次启动会自动把 `%LOCALAPPDATA%\MiniGet` 整个搬到 `%LOCALAPPDATA%\eDonkeyEggPortable`，任务、设置和断点都保留。

构建单文件版：

```powershell
cd MiniGet
powershell -ExecutionPolicy Bypass -File .\build-single.ps1
```

![单文件版下载中](screenshot-single.png)

## 功能

- **一条输入框收全部**：直接粘贴 `magnet:?xt=...` 磁力链接、`ed2k://|file|...` 链接，或 40 位 BT info hash；也可以点「种子」选择 `.torrent` 文件、把种子文件拖进窗口。
- **统一下载列表**：BT、磁力、eD2k 任务在同一个列表里显示进度、速度、来源数和状态。
- **新建 / 暂停 / 取消**：每个任务都有暂停（继续）和取消按钮；取消只移除任务，已经下载的数据会保留。
- **不吸血**：上传槽位常开、上下行限速为 0、下载完成后继续做种（eD2k 完成后继续共享），界面里没有“关闭上传”的开关。
- **完成后计算哈希**：任务下载完成后自动计算整份数据的 **SHA1** 与 **MD5**，点任务行上的「SHA1 / MD5」即可查看并一键复制；结果会缓存，重启后不用重算。eD2k 任务还会额外显示 **MD4（eD2k 哈希）** 并与原始链接比对是否一致。
- **断点续传 / 状态恢复**：BT 任务关掉程序再打开会自动恢复（含分片位图和哈希结果，不用重新校验整盘）；eD2k 任务由随包的 eMule 引擎自行续传。
- **「关于」窗口**：点标题栏右上角的 ⓘ 打开，里面有软件名、版本号（3.0.0）、GitHub 链接、软件说明和制作署名。
- **兼容 Win7 SP1 / Win8.1 / Win10 / Win11**：基于 .NET Framework 4.7.2 + WPF，不需要 .NET Core 或 WinUI 3；Win7 只需已安装 .NET Framework 4.7.2 或更高版本。

## 关于

![关于](screenshot-about.png)

「关于」窗口里能看到：

- 软件名 **电驴蛋便携版**（eDonkeyEgg Portable）和版本号 **3.0.0**；
- GitHub 项目主页链接（点一下用浏览器打开 https://github.com/shadiao103az/eDonkeyEggPortable ）；
- 一句话说明与系统要求；
- 制作署名：本软件由 B 站 UP 主 **沙雕幺零三**（UID:1014355041）和 **BSOD-Winme**（UID:1175873768）使用 DeepSeek Harness 制作；
- 运行环境与第三方组件许可提示。

## 怎么用

1. 把磁力链或 eD2k 链接粘到顶部输入框，回车或点「添加」。
2. 想下种子就点「种子」选 `.torrent`，或者直接把 `.torrent` 文件拖进窗口。
3. 任务行右侧：暂停/继续、取消。已完成的任务会出现「SHA1 / MD5」按钮。
4. 顶部「保存到 … 更改」可以换下载目录（eD2k 引擎在下次启动时使用新目录）。
5. 点标题栏右上角的 ⓘ 查看「关于」。

![带任务的界面](screenshot-tasks.png)

## 校验结果

![哈希校验](screenshot-hash.png)

- BT / 磁力：逐文件 + 整体 SHA1、MD5；多文件种子可以在下拉框里切换查看。
- eD2k：SHA1、MD5、MD4，并提示 MD4 是否与 eD2k 链接中的哈希一致。

## 下载速度

这一版又找到并修掉了两个让人误以为“下载慢”的问题：

1. **进度条算错了 100 倍**：MonoTorrent 的 `Progress` 本身已经是 0–100 的百分比，代码又乘了一次 100，结果开始下载几秒进度就冲到 100%，看起来像卡住不动。现在进度与实际字节数一致。
2. **每次启动都重新校验整盘**：以前重启后 MonoTorrent 会重新哈希全部数据，完成的任务还要再算一遍 SHA1/MD5，大文件要等几分钟。现在退出时保存分片位图（fast resume），并把 SHA1/MD5 结果和文件指纹缓存起来；文件没变就直接恢复，启动即做种。

另外还有这些提速项：

- **磁力链自动补公共 tracker**：只带一个甚至不带 tracker 的磁力链，以前只能靠 DHT 慢慢找 peer，常卡在“获取元数据…”。现在添加/恢复磁力任务会自动合并公共 tracker（私有种子不补）。
- BT 引擎总连接 120 → 220，半开连接 16 → 60，单任务连接 80 → 120，上传槽 12 → 20。
- 握手超时 20 秒 → 12 秒，不响应的 peer 更快被替换。
- DHT 路由表退出时存到 `%LOCALAPPDATA%\eDonkeyEggPortable\dht_nodes.bin`，下次启动直接加载；DHT 就绪后会给在下载的任务补发一次 announce。
- 打开 Have 抑制，大种子多连接时消息开销更小。
- eD2k：`MaxSourcesPerFile=500`、`MaxConnectionsPerFiveSeconds=40`、`MaxHalfConnections=100`。

实测（Debian 13.8 netinst，758 MB，约 90 个 peer）：

- 无 tracker 的 Sintel 磁力链（123 MB）：修复前 90 秒仍是 0 B/s，修复后立刻 1 MB/s 以上，约两分钟下完；
- 上述 Debian 种子：稳定 6–9 MB/s，758 MB 约 90 秒下完，随后完成 SHA1/MD5 校验并做种。

## 关于“不吸血”

- BT/磁力：上传槽位始终开启，没有“只下载不上传”的选项；任务完成后继续做种，直到用户取消。
- eD2k：eMule 引擎的上传上限为 0（不限速），下载完成的文件自动进入共享。
- 程序不会修改其他客户端的共享设置，也不会伪装客户端。

## 数据目录

| 用途 | 位置 |
| --- | --- |
| 默认下载目录 | `%USERPROFILE%\Downloads\电驴蛋便携版` |
| 配置 / 日志 / 种子缓存 / 任务状态 | `%LOCALAPPDATA%\eDonkeyEggPortable` |
| 断点位图（fast resume） | `%LOCALAPPDATA%\eDonkeyEggPortable\fastresume` |
| SHA1/MD5 结果缓存 | `%LOCALAPPDATA%\eDonkeyEggPortable\hashes` |
| eD2k 引擎与临时文件 | `%LOCALAPPDATA%\eDonkeyEggPortable\ed2k` |

旧版 MiniGet 的 `%LOCALAPPDATA%\MiniGet` 会在第一次启动时自动迁移到新目录。

## 从源码构建

需要 .NET SDK（本项目使用 8.0.4xx 构建 net472 目标）与 Windows。

```powershell
# 在 MiniGet 目录下
.\build.ps1          # 常规版：exe + DLL + engine 目录，打包到 dist\电驴蛋便携版-3.0-Win7-Win8.1.zip
.\build-single.ps1   # 单文件版：dist\电驴蛋便携版-3.0-单文件\eDonkeyEggPortable.exe
```

`build.ps1` 会构建 `src\MiniGet.csproj`（生成的程序叫 `eDonkeyEggPortable.exe`）、收集 `eDonkeyEggPortable.exe` / `MonoTorrent.dll` / `ReusableTasks.dll` / `engine\` 并打包 zip；`build-single.ps1` 先把 `engine\` 压成 zip 一起嵌进 exe，再只放出一个 `eDonkeyEggPortable.exe`。

## 技术说明

- BT / 磁力：内置 [MonoTorrent](https://github.com/alanmcgovern/monotorrent) 1.0.17，使用 DHT + PEX + 磁力元数据交换（BEP-9），无需先拿到 .torrent 文件。
- 单文件版：`MonoTorrent.dll`、`ReusableTasks.dll` 以资源形式嵌在 exe 里，通过 `AppDomain.AssemblyResolve` 加载；`engine.zip` 在第一次启动时解压到本地数据目录。
- eD2k：随包附带 eMule 0.50a 引擎（GPL v2），程序启动时把引擎释放到本地数据目录、以最小化方式启动并通过 `127.0.0.1` 上的 Web 接口控制；引擎进程仍以 `emule.exe` 运行，任务栏里不会出现它的窗口。
- 界面：WPF 无边框圆角窗口，自定义主题，全部使用系统自带字体 Segoe UI / Consolas，Win7 自带。不用 WinUI 3，因此没有 Windows App SDK 运行时依赖。

## 目录结构

```
MiniGet/                     （目录名保留，好让构建脚本和旧链接还能用）
  src/               应用源码（net472 WPF）
    Core/            BT / 磁力 / eD2k 服务与统一任务模型
    Core/Ed2k/       eMule 引擎驱动、传输页解析、eD2k 哈希
    AboutWindow.xaml 关于窗口
  engine/            随包的 eMule 0.50a 引擎
  tools/Harness/     端到端自测程序
  tools/Bench/       MonoTorrent 速度/断点测试工具
  licenses/          第三方许可证
  build.ps1          常规版发布脚本
  build-single.ps1   单文件版发布脚本
```

## 许可

- 电驴蛋便携版自身代码：MIT。
- MonoTorrent / ReusableTasks：MIT，见 `licenses/`。
- eMule 0.50a 引擎：GPL v2，见 `licenses/eMule-GPLv2.txt` 与 `engine/readme.txt`。

本项目与 eMule 官方、MonoTorrent 官方无隶属关系。
