# 版本记录

## [v0.15.1](https://github.com/Carvyo/l4d2-desk/releases/tag/v0.15.1) · 2026-12-30

**[中文便携包](https://github.com/Carvyo/l4d2-desk/releases/download/v0.15.1/L4D2Desk-0.15.1-win-x64.zip) · [English portable ZIP](https://github.com/Carvyo/l4d2-desk/releases/download/v0.15.1/L4D2Desk-0.15.1-win-x64-en.zip)** · [源码 / Source](https://github.com/Carvyo/l4d2-desk/releases/download/v0.15.1/L4D2Desk-0.15.1-source.zip) · [SHA-256](https://github.com/Carvyo/l4d2-desk/releases/download/v0.15.1/SHA256SUMS.txt)

Windows x64 · Steam 版 Left 4 Dead 2 · .NET Framework 4.8 或兼容版本。程序未签名，可用上方 SHA-256 校验下载的 ZIP。两个包共用同一份双语程序和两本手册，区别在于首次启动语言。English notes follow below.

### 升级前请保留备份

1. 退出游戏，等待外置渲染还原原版组件，然后关闭管理器、专用服务器和 JSGME。
2. 保留旧程序和整个 `L4D2Desk-Data` 文件夹，把新包解压到游戏目录之外的可写短路径。同机迁移时，在第一次启动前把旧数据文件夹完整复制到新 EXE 旁边。保留原件，避免合并两份历史。
3. 打开新版，核对游戏路径，按 **F5**。有中断记录时，先到「备份与撤销」处理最近一笔。v0.15.0 用户可点左下角版本号检查更新，选好保存位置后下载，安装仍需手动完成。

### 64 位外置渲染与大尸潮

- **组合入口**　「玩法预设」顶部新增「64 位渲染 + 大尸潮增强」。点「选择组合」进入「启动与渲染」，保留已选的 Vulkan，其余情况使用内置 D3D9。选好后点「启动游戏」。大尸潮增强提高承载能力，需要主动增加感染者时，另开「尸潮控制」。
- **记住选择**　按游戏目录保存渲染后端、大尸潮增强和高清纹理按需加载。下次打开时沿用，地图、刷怪计划和临时测试不会自动重放。
- **设备和统计**　某台设备超时后单独关闭对应的渲染进程，其他设备可继续工作。重置后重新读取实际交换链尺寸，保留累计帧数和退出记录。通过设备、渲染目标或交换链取得同一后缓冲时，返回一致的父对象。
- **任务和诊断**　工作进程结束后限时收取剩余输出，避免界面一直显示占用。切换游戏目录时丢弃旧目录的自检和还原回执。尸潮脚本会显示等待状态，并区分安装失败和锁定失败，可恢复的错误会有限次重试，失败原因可在「稳定性记录」查看。

> 游戏本体仍为 32 位。Vulkan 需另备兼容的 DXVK。外置渲染仅限未启用 VAC 的服务器。进入受 VAC 保护的服务器前，请退出游戏，等待原版组件还原，再通过 Steam 正常启动。

### 战役、资源包与 VPK 分卷

- 「地图战役」显示已找到的战役分包和缺件提示。配套文件齐全时，可用「一起启用…」预览整组变更。单项和批量操作都会检查共享资源，避免单独停用仍在使用的材质包。
- 包内嵌套 VPK 随原包保留。导入 `_dir.vpk` 时按索引查找同目录下实际引用的分卷，核对范围与完整性。没有被索引引用的独立编号地图仍单独显示。遇到缺失、截断或归属冲突会停止相关操作并说明原因。

### JSGME 与插件安装

- 直接选择 `JSGME.exe`、`JSGME.ini`、`MODS`、`JS-MODS` 或自定义库目录。Desk 从配置读取库位置，保留原管理器、插件源和启用记录。避免用两套管理器交替修改同一批文件。支持常见中文编码及带多层目录的整合包。
- 「插件安装」点「跳过」及数量查看各包原因。符合条件的独立 SMX 可以先检查前置。配有源码的单插件包只部署已核对的 SMX。安装记录保留原压缩包与包内路径，定位时打开原始来源。
- ZIP 缺少原目录名时同时比对文件路径和完整 SHA-256。点数商店 1.9.2f 和 1.9.2g 即使目录结构相同也可区分。混合版本或不能唯一匹配的完整包会被拒绝。
- 长目录下缩短内部暂存名，保留原始插件名称。重扫、切换压缩包和关闭窗口时在后台核对并依次回收暂存文件，保留后来加入或内容已改变的文件。

### 管理员与配置

- 「更多管理 → 管理员」分开显示已保存权限、当前草稿和权限组。「设为房主」只填入草稿，需预览并确认才写入。提高免疫等级不会增加权限。
- 缺少或停用了管理菜单、基础命令时，可在有合适安装源的情况下预览恢复。第三方插件也可能有自己的授权规则。
- 配置编辑与预设应用同时遵守插件声明和内置范围。例如内置允许 0–100，本机配置只允许 10–30 时，接受 10–30。范围互相矛盾时拒绝写入相关项。

### 备份与撤销

- 修改游戏前先登记备份准备状态。若此时中断，可在「备份与撤销」清理未完成的备份。
- 恢复副本先写入临时文件，校验通过后再改名。旧版撤销中断留下的残片会先与原备份核对，再决定是否继续。撤回新增文件时，同样核对操作记录和文件内容后再清理残留。
- 写入前检查整批操作和后续撤销需要的路径长度。必要时使用短暂存名，仍超出限制则在改动游戏前提示。遇到其他程序修改过的文件，会停下并保留现场。

### 验证范围

14 个历史版本生成的样本均可读取和撤销。16 笔模拟的长路径中断记录全部原位恢复。一个真实整合包通过三种入口识别出相同的 99 项，另有 10 项列出跳过原因。独立图形测试覆盖 D3D9 和 Vulkan。分卷与内嵌 VPK 使用构造样本验证，本轮未做实际游戏进图或联机测试。

### English

#### Upgrade

Both portable ZIPs contain the same bilingual app and guides. Pick your preferred startup language. The app is unsigned. Use the SHA-256 file above to verify your ZIP. You need Windows x64, Steam Left 4 Dead 2 and .NET Framework 4.8 or a compatible version.

1. Exit the game, wait for the original renderer files to be restored and close Desk, any dedicated server and JSGME.
2. Keep the old executable and its entire `L4D2Desk-Data` folder. Extract the new ZIP to a short, writable path outside the game. On the same PC, copy that data folder beside the new EXE before first launch. Keep the original copy and avoid merging histories.
3. Check the game folder, press **F5** and resolve any unfinished operation in **Backups & undo**. In v0.15.0 you can click the version at the lower left to check for an update and download the ZIP for your language. Install it manually.

#### 64-bit external rendering and hordes

- In **Presets**, choose **64-bit renderer + large hordes → Select preset**. **Launch & render** keeps Vulkan if selected, otherwise it selects built-in D3D9. Click **Start game** when ready. Horde boost increases capacity. Use **Horde controls** to spawn infected.
- **Remember** saves the renderer, horde boost and on-demand HD textures per game folder. Maps, spawn plans and temporary tests stay session-specific.
- A timeout closes only the affected device’s renderer. Reset reads the actual swap chain dimensions so counters and shutdown records survive. Getting the same back buffer through different interfaces now returns the same parent.
- Desk stops waiting indefinitely for output streams after a worker exits. Switching folders discards stale restore and self-test results. Horde script setup distinguishes waiting, installation and file locking, with bounded retries and separate error reports.

> The game stays 32-bit. Vulkan requires a separate compatible DXVK package. Use external rendering only on servers with VAC disabled. Before joining a VAC-protected server, exit the game, wait for restoration and launch normally through Steam.

#### Campaigns and plugins

- **Campaigns** identifies related packs, reports missing parts and offers **Enable set…** when a set can be enabled together. Individual and bulk actions protect resources still used by other maps.
- Embedded VPKs stay inside their original package. A split `_dir.vpk` uses its index to find the required volumes in the same directory. Unrelated numbered maps remain separate. Missing, truncated or ambiguous volumes stop the affected operation.
- Select `JSGME.exe`, `JSGME.ini`, `MODS`, `JS-MODS` or a custom library. Desk reads the configured location and leaves JSGME and its records intact. Avoid managing the same files from both tools. Click **Skipped** to inspect exclusions.
- Eligible standalone SMX files get dependency checks. Receipts retain the original archive and member path. ZIPs without a package name are checked against all paths and hashes to distinguish versions such as 1.9.2f and 1.9.2g. Mixed packages are rejected.
- Short internal names preserve package identity in deep folders. Rescanning, switching archives and closing the window move verified cleanup off the UI thread. Desk preserves changed or unrelated files.

#### Admins, settings and recovery

- **More tools → Admins** separates saved access from drafts and groups. **Set owner** prepares a draft for confirmation. Review missing or disabled admin menus and base commands separately. Plugins may enforce additional permissions.
- The editor and presets use the intersection of local and built-in bounds. Conflicting limits block the affected setting.
- **Backups & undo** can remove backups interrupted before a game change. Restore copies are verified before being renamed. Retrying an interrupted undo checks old fragments and leftover files against the operation and backup. Desk checks recovery path lengths before writing and stops if external changes make recovery unsafe.

#### Verification

Upgrade fixtures from 14 earlier versions passed. All 16 interrupted long-path transactions recovered. Three source types identified the same 99 packages and 10 exclusions in one real collection. Both renderers passed standalone probes. Split and nested VPKs used synthetic samples. This round did not include in-game or multiplayer testing.

[完整对比 / Full comparison](https://github.com/Carvyo/l4d2-desk/compare/v0.15.0...v0.15.1)

## [v0.15.0](https://github.com/Carvyo/l4d2-desk/releases/tag/v0.15.0) · 2026-12-30

### 中英文界面和便携包

- [中文默认包](https://github.com/Carvyo/l4d2-desk/releases/download/v0.15.0/L4D2Desk-0.15.0-win-x64.zip)和[英文默认包](https://github.com/Carvyo/l4d2-desk/releases/download/v0.15.0/L4D2Desk-0.15.0-win-x64-en.zip)共用同一份双语程序，均附 `使用说明.txt` 和 `User Guide.txt`。英文包额外附带写有 `en` 的 `Language.txt`。两个包均不含游戏、第三方模组或插件、个人配置和管理员名单。
- 结束当前操作或渲染会话后，点击左下角的语言按钮并确认，管理器会用新语言重新打开。已保存的选择优先于便携包的默认语言。

### 插件安装与导入

- 自动识别外部 `JS-MODS`、包含它的文件夹、单个插件包和包内的 `left4dead2` 目录。支持选择独立 SMX、VPK 和普通 ZIP，也可在系统支持时直接读取未加密的 7z。Windows 缺少相应组件时，请先解压再选择。
- 自动识别只负责查找来源和判断内容类型。安装前仍会核对清单和文件指纹，预览并确认后才会改动游戏文件。插件及其前置仍需自行取得。

### 检查更新

- 点击左下角的版本号或窄窗口中的刷新图标，可检查 GitHub 上的最新正式版或关闭自动检查。默认在启动时后台检查，每 24 小时最多一次，只访问 GitHub。设置保存在 `L4D2Desk-Data/updates.txt`。
- 手动下载时，管理器按当前界面语言选择便携包，核对文件大小和 SHA-256，**不会自动安装**。升级前请退出游戏、等待原版组件还原并保留旧版本及数据目录。

本版沿用[外置渲染的使用范围与历史实测](Docs%20文档/RENDERING.md)。外置渲染仅限未启用 VAC 的服务器。进入受 VAC 保护的服务器前，请退出游戏，等原版组件还原后通过 Steam 正常启动。

## [v0.14.3](https://github.com/Carvyo/l4d2-desk/releases/tag/v0.14.3) · 2026-12-30

首次公开发布。桌面程序提供模组启停与卸载、插件安装与前置检查、战役关卡索引、预设、备份撤销和本地独立渲染实验。

### 统计写入

- 后台线程启动失败时继续在内存中累计帧数与时间，跳过无法异步保存的实时样本，退出时尝试保存汇总。管理器会标出统计不完整的场次。
- 只有逐帧表可写时也使用后台队列。磁盘繁忙时，实时读数可能延迟。
- 保留原有渲染同步设置。图形事件等待、资源加载和脚本执行仍可能引发长帧。[查看测试条件和已知限制](Docs%20文档/RENDERING.md)

### 发布与构建

- 便携 ZIP 包含主程序、使用说明、GPL 第 3 版全文和来源说明。完整对应源码随同一版本发布。
- 增加 `-VerifyPortable`，可用合成数据检查界面、地图解析、内嵌资源、纹理读取和后台写入。历史回归目录改为显式指定。
- 保留外部 JS-MODS 库、现有备份和用户设置的本地存储方式。升级前退出游戏并等管理器完成还原，保留旧程序与 `L4D2Desk-Data`。

## 早期本地版本

以下为首次公开之前的开发记录，供升级时参考。

| 版本 | 主要变化 |
| --- | --- |
| 0.14.2 | 核对游戏端与渲染端的最终统计，区分统计中断与渲染错误。 |
| 0.14.1 | 独立渲染的性能统计改为后台写入。 |
| 0.14.0 | 高清纹理按需加载增加异步预取。 |
| 0.13.0 | 支持按需恢复已核对的高清纹理。 |
| 0.12.1 | 改善多关战役与配套包的识别和查找。 |
