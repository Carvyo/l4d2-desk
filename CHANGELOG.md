# 版本记录

## 0.15.5 本地预览 · 尚未发布

### 中文

- **换图时少等一轮贴图分配。** 开启 64 位 D3D9 的「场景预热」后，若游戏集中释放贴图且显存充足，渲染器可在空闲时准备相同规格的空位。新贴图完整写入后才可用于绘制。遇到显存压力或持续慢调用就停止准备。
- **减少首次写入前的复制。** 对支持格式的新静态贴图层，首次完整写入可以跳过回读。局部更新、只读访问及已使用的层仍保留原有数据。预热状态的悬浮提示会显示整局累计少复制了多少数据。
- **减少小对象分配。** 两种外置后端都复用单次锁定的记录和少量已经清空的索引节点。额外属性只在用到时分配。
- **减少界面更新的来回等待。** 场景预热可合并同一张界面贴图上的连续小块更新。遇到绘制或其他命令立即停止合并。游戏照常显示 HUD，首次出现时仍可能卡顿。[查看实测与限制](<Docs 文档/RENDERING.md#scene-warmup-0155>)

### English · local preview, unreleased

- **Map changes.** With 64-bit D3D9 Scene warmup enabled, the renderer can reserve matching texture slots during idle gaps after a large batch of releases. It fills every level before drawing. Memory pressure or repeated slow driver calls stop preparation.
- **First writes.** The renderer skips redundant readback on the first complete write to eligible new texture levels. It preserves existing data on partial edits, read-only access and subsequent locks. The warmup tooltip shows the cumulative bytes skipped.
- **Allocation overhead.** Both external backends reuse a lock record and a small number of cleared lookup entries. Private data storage is allocated on demand.
- **HUD.** Scene warmup groups consecutive small edits to a single HUD texture. Drawing and other commands end the group. The HUD still appears on the game's schedule and the first draw may still hitch. [Test results and limitations](<Docs 文档/RENDERING.md#scene-warmup-0155>)

## 0.15.4 本地预览 · 尚未发布

### 中文

- **减少换图后的重复上传。** 在 64 位 D3D9 的启动确认里勾选「场景预热」。若游戏清理资源后反复绘制同一批未变的静态贴图，渲染器可以临时使用副本。游戏要求的清理、绘制和查询照常执行。关闭高清纹理按需加载后才会显示这个选项，默认关闭，仅本局有效。
- **提前准备首个场景。** 加载画面连续出现空隙时，分批准备贴图和模型。收到新命令就优先处理。预热调用拖慢下一帧时会退让或停止。
- **查看收益与占用。** 启动页显示换图复用次数。悬停可查看本局着色器复用、贴图副本峰值和回退状态。显存预算不可用时跳过副本。贴图被修改、设备重置或剩余空间不足时放弃相关副本。
- **区分开局慢帧。** 开发诊断增加首次提交时刻、矩形更新数量和等待时间。首次显示血条和队友信息仍可能卡顿。管理器保留原有确认流程、画质、帧率和 HUD。[实测与限制](<Docs 文档/RENDERING.md#scene-warmup-0154>)

### English · local preview, unreleased

- **Map changes** can reuse copies of unchanged textures across repeated draws in 64-bit D3D9. Turn off HD textures on demand and enable **Scene warmup** for one launch. It remains off by default. Evictions, draws and queries still run.
- **Loading screens** can use measured idle gaps to prepare textures and meshes. Pending commands have priority. Slow preparation can back off or stop.
- **The launch page** reports texture reuse. Hover for shader reuse, estimated peak copy size and fallback status. The renderer skips copies without a reliable memory budget and discards affected copies on writes, reset or pressure.
- **Opt-in diagnostics** distinguish the first batch from rectangle updates. Health bars and teammate panels can still cause a hitch when first shown. The manager leaves confirmation dialogs, quality settings, frame limits and HUD visibility under your control. [Measurements and limits](<Docs 文档/RENDERING.md#scene-warmup-0154>)

## 0.15.3 本地预览 · 尚未发布

### 中文

- **进图时**，两个外置后端都会复用一小块空闲的纹理映射。连续读取同一张贴图的多级表面时可以合并部分往返，密集的小请求可以更快交接。保留原始像素回读、并发锁定隔离和设备重置流程。
- **首次转向时**，可在 64 位 D3D9 的启动确认里选「场景预热」。本局开启，默认关闭。它利用画面提交后的空隙，提前准备部分静态贴图和模型数据，并在换图时复用完全相同的着色器。关闭高清纹理按需加载后才显示此选项。
- 启动页分开显示资源预热请求数和着色器实际复用次数。显存紧张或准备工作拖慢后续绘制时，贴图和模型预热会让步，必要时本局自动停止。性能对比会标明两局的预热设置是否相同。
- 修正 Vulkan 路径读回着色器代码的长度。顶点声明和两类着色器都按实际大小传回，避免把整块缓冲区的容量当作内容大小。
- 新增按需启用的资源等待和预热统计。详见[测试方法和限制](<Docs 文档/RENDERING.md>)。密集加载、强制清理后立即重画和显示画面的等待仍需分开判断。
- 用 43 个 MOD、60 FPS 上限复测。交付版 D3D9 的三个首次转向样本中，峰值等待的中位数在关闭和开启预热时分别为 50.05 和 9.85 毫秒。两种后端的集中装入帧合计均缩短，仍有换图等待和开局慢帧。每种完整设置一局，不能保证其他场景相同。

### English · local preview, unreleased

- Both external backends can reuse an idle texture mapping, fetch several mip surfaces together and hand off short bursts of loading commands faster. Initial pixel reads, overlapping locks and device resets keep their existing behavior.
- **Scene warmup** uses idle gaps after presentation to prepare selected static textures and geometry before they come into view. When a map changes, it can reuse identical shaders on the same device. Choose 64-bit D3D9 and turn off HD textures on demand to see the checkbox in the launch confirmation. It is off by default and applies to one session.
- The launch page counts resource requests and actual shader reuse separately. Texture and geometry warmup yields under memory pressure or scheduling conflicts and can stop for the session without stopping the game. Run comparisons flag different warmup selections.
- Corrected shader readback lengths on Vulkan. Vertex declarations and both shader types now report their actual size even if the backend leaves an oversized destination capacity unchanged.
- Optional frame diagnostics separate resource exchanges, evictions and warmup work. See [test notes and limits](<Docs 文档/RENDERING.md>). An immediate redraw after eviction and time spent presenting a frame can still cause stalls.
- At 60 FPS with 43 mods, median peak wait on three first turns fell from 50.05 to 9.85 ms when D3D9 scene warmup was enabled. Selected loading frames were shorter on both backends. Each full setup ran once. Some stalls remain during level changes and shortly after the first map starts.

## 0.15.2 本地预览 · 尚未发布

### 中文

- 保留外置 64 位 D3D9 与 Vulkan。游戏开始提交同一帧的后半段时，渲染进程已能处理前面的绘制。保留同步回读、资源次序和完整的大块上传空间。
- 常规启动确认增加「本局帧率上限」。默认跟随游戏，可选 60、90、120、144 或 165 FPS，不改 Steam 启动项。尸潮用原有的固定上限。找不到可选 Vulkan 组件时，可直接打开该版本的官方发布页。
- 定时采样默认 30 秒，可选 60 秒。切出游戏时暂停，切回后先等至少 5 秒和新帧。保存后显示慢帧数和占比，点「查看片段」直接对比本次结果。手动采样保留原有行为。
- 性能对比可只看前台片段，优先选取设置匹配的另一后端。两列分别列出启动上限、慢帧和总数。旧记录仍可查看。选项记录在独立的本机文件里。
- 前台帧率和处理器性能读数一起持续下降时，管理器显示建议，不打断游戏或调整系统。此提示不能诊断具体硬件故障。
- [四局九关的条件和结果](<Docs 文档/RENDERING.md>)。在这台测试机的 60 FPS 对照中，两后端的平均同步等待都下降了，最长帧和 P99.9 均上升。不能保证消除偶发卡顿。

### English · local preview, unreleased

- Both external renderers can start replaying a portion of a frame while the game records later draws. Synchronous reads, command order and large uploads are preserved.
- A per-launch frame cap defaults to the game setting. Optional caps are 60, 90, 120, 144 and 165 FPS. Scripted horde tests retain their fixed cap. The Vulkan setup offers a link to the official package when missing.
- Timed captures pause outside the game and wait for fresh foreground data before resuming. Use **View clip** after saving, or filter **Compare runs** to focused clips. Desk prefers a matching run on the other backend and reports slow-frame counts and percentages. Older histories still open.
- Sustained drops in both foreground FPS and the system processor performance reading can trigger a non-blocking hint. No system settings change. In the four capped runs, average synchronization wait fell on both backends while P99.9 and the longest interval increased. See [the test conditions and data](<Docs 文档/RENDERING.md>).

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
