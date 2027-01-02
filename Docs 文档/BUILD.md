# 从源码构建 L4D2 Desk

[项目主页](../README.md) · [启动与还原](RENDERING.md) · [构建入口](../Source%20源码/Build.ps1)

## 环境

使用 Windows x64 和 **PowerShell 7**。构建脚本直接调用本机已安装的编译器，不负责安装工具链。

| 组件 | 用途 |
| --- | --- |
| .NET Framework 4.8 或兼容版本 | x64 WPF 桌面运行库。当前响应文件从 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319` 和它的 `WPF` 子目录加载引用。 |
| 带 Roslyn 的 .NET SDK | 脚本通过 `dotnet --list-sdks` 查找 `Roslyn\bincore\csc.dll`。仅装 .NET 运行时不够。 |
| Visual Studio 或 Build Tools | 需要 C++ 桌面开发组件、MSVC x86/x64 编译器和 Windows SDK，支持 C++17。脚本通过 `vswhere.exe` 查找工具。 |
| Windows 桌面会话 | 轻量测试会在桌面会话中创建隐藏的 WPF 测试窗口。渲染测试还需要可用的 D3D9 设备。 |

v0.15.7 的复编环境为 PowerShell 7.7.0、.NET SDK 11.0.100、MSVC 14.52.37025 和 Windows SDK 10.0.26100.0。这里列出的是实测组合。其他工具链生成的二进制摘要可能不同。

## 快速构建

在仓库根目录运行。如果下载的是源码 ZIP，先解压到本地固定磁盘的较短路径，保留原有层级、空格及中文目录名。不要在游戏目录内构建。运行下面的验收前，请退出游戏、专用服务器和 JSGME。文件变更和撤销测试只在构建输出下的模拟目录进行，保留了对运行中程序的检查。

```powershell
pwsh -NoProfile -File ".\Source 源码\Build.ps1" -VerifyPortable
```

这个命令会构建便携程序并执行以下检查。

- WPF 界面、附加内容清单、多包战役和关卡顺序，以及内嵌资源、VPK 1/2 分卷、同名独立地图、共享资源启停和撤销。
- 通过独立进程检查中英文默认值、语言偏好、帮助主题、快速查找、跨分类返回、同名插件定位、自动发现关卡、按来源筛选、选图后文件变化和战役分包。大索引测试核对显示行数、文本、按顺序复制多条路径、连续输入和切换条目。
- 用合成目录与 ZIP 验证 JSGME 库识别、SMX 的安装与撤销、同路径版本按内容区分、临时目录的后台释放和独立文件预览。还会从快速查找进入 ZIP 内指定插件的安装详情，检查更换安装源后旧结果已清除。
- 通过离线 GitHub 响应样本核对正式版本比较、语言包名、下载地址、重定向和摘要要求。
- 正式程序的 11 个内嵌资源，分别与本次编译输入核对。
- 合成纹理文件的异步读取、边界、取消和关闭。
- 32 位及 64 位的统计写入队列、队列占满和写入线程启动失败。

这组测试不需要安装游戏或下载模组，不启动游戏或向游戏目录部署组件。更新检查使用本地测试数据，验收窗口不会自动连接 GitHub。`-VerifyPortable` 独立使用，不能和其他测试开关组合。

只需要编译时去掉 `-VerifyPortable`。如需英文默认包，添加 `-English`。两个版本的程序和中英文手册相同，`-English` 会额外创建内容为 `en` 的 `Language.txt`。构建结束时查看终端中的 `Product` 行。默认输出在 `Scratch 临时\L4D2\Build 构建 …\App 便携版`，可以把这个文件夹单独复制出去。`-OutputDirectory` 只能指定 `Scratch 临时\L4D2` 下尚不存在的目录。请避免路径中出现命令处理器的特殊字符。

如果需要自己核对 EXE，可在产物目录执行下面的命令。

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath .\L4D2Desk.exe
```

v0.16.1 中英文便携包的主程序 SHA-256 均为 `7CE51165E867F2B5E3E67CB01FA0D49A8980F601FC30D74E409779D29521A507`。压缩包摘要见 [v0.16.1 SHA256SUMS.txt](https://github.com/Carvyo/l4d2-desk/releases/download/v0.16.1/SHA256SUMS.txt)。对应源码为 [L4D2Desk-0.16.1-source.zip](https://github.com/Carvyo/l4d2-desk/releases/download/v0.16.1/L4D2Desk-0.16.1-source.zip)。

v0.16.0 中英文便携包的主程序 SHA-256 均为 `E087D8C676433964C41ECAF869AB72CB25E76EE8DFFCA3663893434B16415745`。压缩包摘要见 [v0.16.0 SHA256SUMS.txt](https://github.com/Carvyo/l4d2-desk/releases/download/v0.16.0/SHA256SUMS.txt)。对应源码为 [L4D2Desk-0.16.0-source.zip](https://github.com/Carvyo/l4d2-desk/releases/download/v0.16.0/L4D2Desk-0.16.0-source.zip)。

v0.15.7 中英文便携包的主程序 SHA-256 均为 `48D7B546CD51D713B4CAAAC04F8C25BEF59B21C10ED2F0A02F23949D97AD7D3D`。便携包和源码包本身的摘要见 [SHA256SUMS.txt](https://github.com/Carvyo/l4d2-desk/releases/download/v0.15.7/SHA256SUMS.txt)。

v0.15.1 中英文便携包的主程序 SHA-256 均为 `C4DBF180271EBBF53617FEE814973F10441D1960EEF9DFDC515969FBF60D00B7`。便携包和源码包本身的摘要见 [SHA256SUMS.txt](https://github.com/Carvyo/l4d2-desk/releases/download/v0.15.1/SHA256SUMS.txt)。

v0.15.0 两个便携包的正式 EXE 指纹均为 `5E91348B345672A0D64F8BC5B918684B72E6192E93520BA4E0C47A1A9DCBD409`。发布页的 `SHA256SUMS.txt` 分别校验中文便携包、英文便携包和对应源码 ZIP。

## 可选回归

| 参数 | 前提与范围 |
| --- | --- |
| `-VerifyRender` | 先退出游戏、专用服务器和 JSGME。使用模拟游戏目录，检查备份与撤销中断重试、工作进程退出、目录切换、尸潮脚本错误、部署、双设备通道超时、后缓冲父对象、重置后统计、纹理预取、换图重画、首次完整写入、界面小块合并与逐像素回读、同时锁定多个资源和正式程序启动。即使使用模拟目录，写入保护也会检查运行中的游戏。无需启动 L4D2。 |
| `-VerifyRenderLarge` | 包含上一项，额外尝试 4,160 MiB 的系统纹理压力测试。内存不足时会明确标为跳过。 |
| `-VerifyGenerated` | 需另行提供匹配的 JS-MODS 样本目录，可附带 `-PlatformLibrary`。 |
| `-VerifyLocal`、`-VerifyRemovalCopy` | 专用于历史回归样本，依赖特定游戏安装和模组组合。需显式设置进程环境变量 `L4D2_DESK_TEST_ROOT`。仅提供普通游戏目录无法重现这组测试。 |

查看 `Redraw.log` 可核对连续三次装入、五种格式、四级贴图、局部修改、状态块和重置后读回的 2,352 个颜色样本。对不符合显卡条件的机器也使用同一组期望颜色。日志中的 `redraw enabled=1` 表示可尝试使用副本，`replays` 大于零才说明测试中发生过复用。32 位和 64 位的 `HintChecks` 均覆盖显存阈值、占用上限、空隙开始与取消。运行这些检查无需联机或修改游戏。

历史安装包没有随仓库分发。完整测试如未找到匹配的旧版程序，会报告相应升级测试已跳过。没有匹配素材时，优先用轻量测试。

## 源码布局

| 目录 | 内容 |
| --- | --- |
| [Source 源码](../Source%20源码/) | 主程序、WPF 窗口、资源清单、编译入口和内嵌帮助 |
| [Bridge](../Source%20源码/Bridge/) | x86 图形桥、x64 渲染进程、测试程序和编译脚本 |
| [Changes](../Source%20源码/Changes/) · [Checklist](../Source%20源码/Checklist/) | 变更预览、备份、撤销、卸载和附加内容清单 |
| [Plugins](../Source%20源码/Plugins/) · [Features](../Source%20源码/Features/) | 插件前置、文件检查、地图、预设和性能记录 |
| [UI](../Source%20源码/UI/) · [Tests](../Source%20源码/Tests/) | 页面逻辑和回归样本 |
| [LocalDrops](../Source%20源码/LocalDrops%20堆枪分散/) | 独立的本地单人掉落物实验。它有自己的 `BuildLocal.ps1`，不属于管理器便携包。 |

部分文本文件会按字节嵌入程序。请保留 `.gitattributes`、文件编码和换行。新增源码目录或资源后，核对 `.gitignore` 与 `Build.rsp`，确保从一次干净检出也能构建。提交时请排除游戏目录、个人设置、运行记录和第三方二进制。
