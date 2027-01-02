# 版本记录

## 0.16.0 · 选图启动 / Map picker · 未发布

- 左下角新增启动位置。从「主菜单」打开「选择地图」，按官方、本地导入、创意工坊筛选，在同一窗口选战役和关卡。支持按名称、地图代码、BSP 文件名、工坊编号和 map 命令查找。选定、复制和取消都不会启动游戏。
- 每次打开选图窗口重新读取本机地图。检查本体、DLC、更新和下载目录的 BSP，以及本地和工坊 VPK 中实际包含的关卡。沿用战役清单次序和分包关联。停用、状态未知、分包不完整和同名冲突单独列出，启动前再次核对。
- 启动按钮右侧的箭头用于切换「Steam 官方启动」和「管理器启动」。每个游戏目录独立自动记住，上次的「记住选择」仍只控制渲染设置。首次默认从 Steam 进入主菜单。地图只保留在当前窗口，同目录重新扫描后仍可用的原图保持选中。
- 「地图战役」可直接设置启动地图。从「启动与渲染」移除原先的固定选图列表。「旅馆快测」移入「诊断工具」，自动退出只用于测试。尸潮计划有自己的起点。整局选图记录保留起始地图代码，避免自动比较不同地图。
- 新增中英文窗口、模拟目录、地图变化和启动参数检查。旧版程序仍能读取原有的性能记录，缺少地图信息时不自动评价两次选图结果。

Choose **Main menu → Choose map** in the sidebar to browse installed official, imported and Workshop chapters. The picker rescans when opened, shows why maps may be unavailable and verifies the selection again before launch. Search by name, map ID, BSP filename, Workshop ID or map command. Selecting a chapter never launches the game by itself.

The arrow beside the play button switches between Steam and Desk. Each installation remembers this choice independently of renderer preferences. Map selections last for the current window. **Hotel test** moves to **Tools** and horde starts remain separate. Full map launches are compared automatically only when the starting map IDs match.

## 未发布 · D3D9 场景预热 / Unreleased

- 修复了换图途中可复用的着色器过早到期的问题。64 位 D3D9 开启「场景预热」时，会给之前确实绑定过、现已解绑的着色器多留一点时间。加入 Shader Model 2.0 支持，保持原有总数和字节码上限。游戏重建时只取同一设备上逐字节相同的对象，同时创建的实例仍各自独立。
- 增加了跨 275 帧复用、270 个独立对象依次绑定后的容量限制、长期到期回收、状态块捕获及设备重置的隔离检查。没有增加启动选项。Vulkan、高清纹理按需加载和默认启动方式不变。
- 换图清理大量贴图时，64 位 D3D9 渲染器可以利用两批绘制命令之间的空闲时间分批释放旧贴图，缩短游戏等待下一张贴图的时间。若绘制持续占满空闲时间，就把剩余工作分给接下来四帧。遇到大量小贴图时，同时考虑释放次数与贴图大小，减少单帧连续释放数百张贴图的情况。沿用「场景预热」，默认关闭。Steam 启动、原版对照、Vulkan 和高清纹理按需加载的行为保持原样。
- 检查设备、显存、系统内存和提交余量，限制暂留贴图的数量、估算大小和等待时间。设备重置、内存不足、显存查询或退出时会优先清空。扩展 32 位和 64 位测试，覆盖大小贴图的两种排列顺序、空闲回收后同一帧反复提交、内存上限、贴图回读和设备重置。
- 本机前台对照中，部分换图阶段的资源等待缩短了。集中重画仍可能出现长帧，开局首次显示 HUD 时也可能停顿。不同功耗限制下的测试结果不宜直接比较。管理器保留游戏原有的武器栏和队友状态栏。

D3D9 **Scene warmup** now retains a bounded set of previously bound shaders across longer map transitions, including Shader Model 2.0. The renderer checks that the shader has been unbound and compares the complete bytecode on the same device. Each match can be claimed only once. The overall object and bytecode limits are unchanged. Regression tests cover reuse after 275 presents, overflow with 270 separate objects, expiry, state blocks and reset. This opt-in change does not affect Vulkan, HD textures on demand or normal Steam launches.

With **Scene warmup** enabled, the 64-bit D3D9 renderer can release a batch of old textures between command submissions. During continuous drawing, it spreads the remaining work over four frames. For large batches it gives more weight to the number of releases so that hundreds of small textures are less likely to fall on the same frame. It checks available memory and drains the batch before a reset, a memory query, a retry under allocation pressure or shutdown. The option remains off by default. This change targets the wait for the next texture during a map change. The game can still pause during material processing, a burst of draw calls or the first HUD update. Compare runs with the same power limits. Weapon and teammate panels remain unchanged.

## v0.15.9 · 本地验证版 / Local preview

### 异常退出与启动准备

- 「启动与渲染 → 稳定性记录」增加本局诊断和「复制诊断」。先看异常类型、位置、游戏退出码和渲染提示，再结合最后一次采样与还原状态复测。没有采样的异常会话也能显示线索，正常游戏不显示异常卡片。
- 区分游戏异常退出、渲染器启动失败、通信等待超时、子进程提前退出、设备和命令错误。缺少转储时，只按退出码提示可能的类型。未知退出码保留原值，零退出码遇到游戏转储会单独提示。
- 转储须在退出附近、进程号一致且只有一个匹配结果。只保存异常码、已识别的模块名、相对偏移及有限的分类信息。手动刷新仍能查看本机游戏转储，直接用 Steam 启动时可单独复制转储摘要。
- 新增 `stability.exits`，跟随同目录最近 18 局的主记录。保留原版主记录格式。无法读取的诊断文件原样保留，诊断失败不阻塞还原。管理器自身遇到未处理的托管异常时，尝试写入独立的 `manager-error.txt`。两者均为本地记录。详见[崩溃诊断](Docs%20文档/RENDERING.md#exit-diagnosis)。
- 缩短启动前材质查找的准备工作。读取 VPK 目录时直接解码当前字段，同一文件内的相邻小读取复用一小段数据。每次启动重新检查本机资源，保持原有冲突检测、大小上限与还原规则。

### Exit diagnosis and launch preparation

- **Launch & render → Stability log** shows a diagnosis for the affected run. **Copy diagnosis** includes the available exit details, last sample, recovery status and next steps. Early exits still have a summary. Clean runs keep the regular charts.
- Game exceptions, renderer startup failures, timeouts, child exits, device errors and command failures have distinct messages. A missing dump falls back to the exit code. Unrecognized codes remain visible and a dump with a zero exit code is labeled separately.
- Only a unique dump close to exit with the matching process ID can be linked. The summary retains the exception code, recognized module, relative offset and limited categories. **Copy dump summary** also works with a local dump from Steam launch.
- `stability.exits` follows the last 18 runs per game folder, preserving the original main log format. Desk keeps unreadable files intact and prioritizes recovery. Unhandled managed exceptions in Desk itself can leave a separate `manager-error.txt`. Both stay local. See [Reading and sharing a diagnosis](Docs%20文档/RENDERING.md#exit-diagnosis-en).
- Material lookup decodes VPK directory fields in place and reuses nearby reads within a single file. Each launch checks the current add-ons again, retaining conflict checks, size limits and recovery rules.

## v0.15.8 · 本地验证版 / Local preview

### 材质查找优化

- 选择 64 位 D3D9 或 Vulkan 后，启动确认框默认勾选「材质查找优化」。本局可单独取消，不影响场景预热、高清纹理按需加载和下一次启动。Steam 启动和原版对照保持原样。
- 每次启动都在本机核对模型、材质、散装文件、地图内嵌资源和模组。只为缺失且去向一致的普通感染者材质路径生成临时引用。遇到替换、歧义或无法可靠检查的资源时跳过相应引用或本局优化。
- 退出后清理本局生成的包和对应的清单记录，保留其他 MOD 的开关、顺序和注释。中断后可从「启动与渲染」还原。遇到文件变动时保留有冲突的文件和恢复记录。
- 本局信息和对比记录显示引用数量或跳过原因。仅比较材质引用相同且已核实的记录。参见[使用和还原](Docs%20文档/RENDERING.md#material-lookup)。

### Material lookup

- The launch dialog enables material lookup by default for external 64-bit D3D9 and Vulkan. Turn it off for a single run to compare results. Steam launch and the stock control are unchanged.
- Desk checks the local game, maps and add-ons before launch. It creates temporary references only for missing paths that lead to the same original common infected material. Conflicts are skipped. If the search order cannot be verified, Desk skips the optimization.
- After exit, Desk removes its own temporary pack and its entry from the current add-on list. Other entries, changes and comments are preserved. Recovery keeps conflicting files for review after an interrupted run.
- Session details and comparisons show the reference count or the reason Desk skipped the optimization. Runs with different or unconfirmed references are excluded from automatic rankings.

## [v0.15.7](https://github.com/Carvyo/l4d2-desk/releases/tag/v0.15.7) · 2027-01-01

**[中文便携包](https://github.com/Carvyo/l4d2-desk/releases/download/v0.15.7/L4D2Desk-0.15.7-win-x64.zip) · [English portable ZIP](https://github.com/Carvyo/l4d2-desk/releases/download/v0.15.7/L4D2Desk-0.15.7-win-x64-en.zip)** · [源码 / Source](https://github.com/Carvyo/l4d2-desk/releases/download/v0.15.7/L4D2Desk-0.15.7-source.zip) · [SHA-256](https://github.com/Carvyo/l4d2-desk/releases/download/v0.15.7/SHA256SUMS.txt) · [English release notes](#v0157-en) · [完整代码差异 / Compare](https://github.com/Carvyo/l4d2-desk/compare/v0.15.1...v0.15.7)

<a id="v0157-zh"></a>

### 从 v0.15.1 升级

**v0.15.7 是 v0.15.1 之后的首个公开正式版。** 0.15.2 至 0.15.6 是开发阶段的版本号，以下改动已合入本版。直接选一个便携包即可，两个包共用同一份程序和两本手册，英文包多一个首次启动语言文件。已有的语言偏好优先。

| 想做什么 | 从这里开始 |
| --- | --- |
| 快速找地图、插件或设置 | 扫描后按 **Ctrl + K**，输入名称、粘贴工坊详情链接或 `map` 命令。 |
| 选好关卡再调渲染方式 | 在「地图战役」选关，点「去启动页 →」。命令留在启动页上方，等附加内容加载完再粘贴。 |
| 尝试减少第一次转身或换图的等待 | 在「启动与渲染」选 **64 位 D3D9**，关闭「高清纹理按需加载」，再在启动确认里勾选「场景预热」。默认关闭，只影响本次启动。 |
| 对比 D3D9 和 Vulkan | 用相同 MOD、路线、分辨率和帧率上限，分别定时采样。「诊断工具 → 性能对比」可只看前台片段。 |

Windows x64 · Steam 版《求生之路 2》 · .NET Framework 4.8 或兼容版本。游戏仍为 32 位，**外置渲染器为独立的 64 位进程**。内置 D3D9，可选 Vulkan 需另备 [DXVK 3.2.1](https://github.com/doitsujin/dxvk/releases/tag/v3.2.1) 原始压缩包。

1. 可点旧版左下角的版本号检查更新并下载对应语言的 ZIP。程序未签名，手动下载时请对照 `SHA256SUMS.txt` 校验压缩包。安装由你确认和完成。
2. 退出游戏，等待管理器还原原版组件，再关闭管理器、专用服务器和 JSGME。保留旧程序和原数据。把新包解压到游戏目录外一个新的可写文件夹。
3. 要沿用预设、备份和撤销记录，请保留相同的 Windows 账户和游戏路径，在首次启动新版前把原来的 `L4D2Desk-Data` **完整复制**到新 EXE 旁的空位置。请勿合并两份历史。开启新版后按 **F5** 复查。如有中断，先到「备份与撤销」处理最近的记录。

> **外置渲染仅限未启用 VAC 的服务器。** 进入受 VAC 保护的服务器前，请退出游戏，等待原版组件还原，再通过 Steam 正常启动，并核对自己的启动项中没有 `-insecure`。

#### 0.15.7 · 快速查找、浏览位置和选关

- **第一次打开。** 可拖入游戏文件夹或 `left4dead2.exe`，也能粘贴 `left4dead2` 子目录路径。按 **Ctrl + L** 编辑目录，按 **Esc** 恢复上次扫描的路径。扫描完成后再拖入模组或插件。
- **直达功能和内容。** 按 **Ctrl + K** 或点左上角「快速查找」。试试「尸潮控制」「管理员」、关卡名、`.smx` 文件名或插件包名。用 ↑ ↓ 选择、Enter 打开、Esc 返回。工坊详情链接和 `map` 命令只用于本地定位，查找不会访问链接、执行命令、安装或启用内容。
- **深入搜索。** 要查备注、作者或包内路径，选「在内容库中深入搜索」。在搜索框按 Enter 或 ↓ 可移到结果。切换安装源后，旧包的查找结果随之清除。常规与停用目录里有同名插件时，优先按原路径定位。
- **回到上次位置。** 本次打开期间，侧栏各分类分别记住搜索词、状态筛选、排序、选中项、关卡和文件筛选。重置只作用于当前分类。无结果时可直接清空或扩大搜索范围。「只看已选」下清空搜索会保留勾选。切换游戏目录或关闭窗口会清除浏览位置。
- **把关卡带到启动页。** 已启用、已知分包齐全且都启用的战役可以暂存选中关卡。启动位置切到主菜单，渲染方式保持不变。点「返回选关」回到原来的章节，点 × 移除提示。重新扫描、切换目录或改选旅馆也会清除提示。仍由你启动游戏并在控制台执行命令。
- **浏览大型资源包。** 「关联文件」只为可见行排版，路径和大小分列。按 Ctrl 或 Shift 多选，**Ctrl + C** 按显示顺序复制包内路径。点「文本视图」可复制局部文字或连同大小一起复制。小窗口切回「概览」即可启停或卸载。
- **减少输入时等待。** 大索引筛选转到后台，切换条目会取消旧查询。按 **Ctrl + F** 可直接搜关联文件。只展示前 2,000 条匹配行，还可继续输入路径缩小范围。

![用 map 命令定位模拟战役的第三关](Docs%20文档/Images%20界面/quick-find.png)

测试使用虚构地图和编号。在 35 万条模拟资源上，用两个版本的程序分别测量 14 次，从打开「关联文件」到隐藏窗口完成排版的中位耗时由 517.8 毫秒降到 8.7 毫秒。前 2,000 行内容一致。这个结果只反映管理器的列表排版。

#### 0.15.6 · 跨战役换图的贴图准备

- **换战役后再准备贴图。** 在 64 位 D3D9 下开启「场景预热」后，返回菜单时到期的贴图空间照常释放。渲染器短暂记下规格，等新图开始集中创建贴图，再利用空闲时间准备匹配的空间。首次使用前仍须完整写入新内容。
- **加载暂停时保留准备机会。** 驱动调用的耗时与两帧之间的等待分别计算。显存吃紧、驱动连续响应慢或场景恢复正常绘制时停止准备。Vulkan、高清纹理按需加载和默认启动行为不变。
- **把加载和实战分开看。** 新增[跨战役换图、文件操作与开局界面的对照](Docs%20文档/RENDERING.md#scene-warmup-0156)。换战役时的集中重画等待减少。游戏随后处理文件、首次显示 HUD 时仍可能停顿。
- **补充旧版升级测试。** 旧版程序归档后，构建脚本可以在新位置验证原程序的指纹，用临时样本核对升级后的撤销功能。0.15.6 增加了从 0.15.5 升级的测试，0.15.7 再补上从 0.15.6 升级的测试。

#### 0.15.5 · 首次写入、换图分配和界面贴图

- **换图时少等一轮贴图分配。** 开启 64 位 D3D9 的「场景预热」后，若游戏集中释放贴图且显存充足，渲染器可在空闲时准备相同规格的空位。新贴图完整写入后才可用于绘制。遇到显存压力或持续慢调用就停止准备。
- **减少首次写入前的复制。** 对支持格式的新静态贴图层，首次完整写入可以跳过回读。局部更新、只读访问及已使用的层仍保留原有数据。预热状态的悬浮提示会显示整局累计少复制了多少数据。
- **减少小对象分配。** 两种外置后端都复用单次锁定的记录和少量已经清空的索引节点。额外属性只在用到时分配。
- **减少界面更新的来回等待。** 场景预热可合并同一张界面贴图上的连续小块更新。遇到绘制或其他命令立即停止合并。游戏照常显示 HUD，首次出现时仍可能卡顿。[查看实测与限制](Docs%20文档/RENDERING.md#scene-warmup-0155)

#### 0.15.4 · 减少清理后重画的重复上传

- **减少换图后的重复上传。** 在 64 位 D3D9 的启动确认里勾选「场景预热」。若游戏清理资源后反复绘制同一批未变的静态贴图，渲染器可以临时使用副本。游戏要求的清理、绘制和查询照常执行。关闭高清纹理按需加载后才会显示这个选项，默认关闭，仅本局有效。
- **提前准备首个场景。** 加载画面连续出现空隙时，分批准备贴图和模型。收到新命令就优先处理。预热调用拖慢下一帧时会退让或停止。
- **查看收益与占用。** 启动页显示换图复用次数。悬停可查看本局着色器复用、贴图副本峰值和回退状态。显存预算不可用时跳过副本。贴图被修改、设备重置或剩余空间不足时放弃相关副本。
- **区分开局慢帧。** 开发诊断增加首次提交时刻、矩形更新数量和等待时间。首次显示血条和队友信息仍可能卡顿。管理器保留原有确认流程、画质、帧率和 HUD。[实测与限制](Docs%20文档/RENDERING.md#scene-warmup-0154)
- 支持的独立显卡上，贴图副本按图像数据计算，最多保留 2 GiB。实际显存占用取决于驱动。

#### 0.15.3 · 首次转向、资源装入与 Vulkan 修复

- **进图时**，两个外置后端都会复用一小块空闲的纹理映射。连续读取同一张贴图的多级表面时可以合并部分往返，密集的小请求可以更快交接。保留原始像素回读、并发锁定隔离和设备重置流程。
- **首次转向时**，可在 64 位 D3D9 的启动确认里选「场景预热」。本局开启，默认关闭。它利用画面提交后的空隙，提前准备部分静态贴图和模型数据，并在换图时复用完全相同的着色器。关闭高清纹理按需加载后才显示此选项。
- 启动页分开显示资源预热请求数和着色器实际复用次数。显存紧张或准备工作拖慢后续绘制时，贴图和模型预热会让步，必要时本局自动停止。性能对比会标明两局的预热设置是否相同。
- 修正 Vulkan 路径读回着色器代码的长度。顶点声明和两类着色器都按实际大小传回，避免把整块缓冲区的容量当作内容大小。
- 新增按需启用的资源等待和预热统计。详见[测试方法和限制](Docs%20文档/RENDERING.md#scene-warmup-0153)。密集加载、强制清理后立即重画和显示画面的等待仍需分开判断。
- 找不到匹配的双后端记录时，性能对比会尝试配对仅预热开关不同的两局 D3D9。设置不同时取消优劣配色，路线和模组仍需自行核对。

#### 0.15.2 · 双后端命令重放与前台采样

- 保留外置 64 位 D3D9 与 Vulkan。游戏开始提交同一帧的后半段时，渲染进程已能处理前面的绘制。保留同步回读、资源次序和完整的大块上传空间。
- 常规启动确认增加「本局帧率上限」。默认跟随游戏，可选 60、90、120、144 或 165 FPS，不改 Steam 启动项。尸潮脚本沿用 120 FPS 固定上限。找不到可选 Vulkan 组件时，可直接打开该版本的官方发布页。
- 定时采样默认 30 秒，可选 60 秒。切出游戏时暂停，切回后先等至少 5 秒和新帧。保存后显示慢帧数和占比，点「查看片段」直接对比本次结果。手动采样保留原有行为。
- 性能对比可只看前台片段，优先选取设置匹配的另一后端。两列分别列出启动上限、慢帧和总数。旧记录仍可查看。选项记录在独立的本机文件里。
- 前台帧率和处理器性能读数一起持续下降时，管理器显示建议，不打断游戏或调整系统。此提示不能诊断具体硬件故障。
- 新增分批提交、等待、查询和呈现的开发诊断。日常启动不生成逐帧文件。[前台采样方法与四局对照](Docs%20文档/RENDERING.md#frame-capture-0152)

#### 怎样看这些测试

v0.15.7 沿用 0.15.6 的渲染组件。下表是开发阶段在同一台机器上做的分项对照，每行的起点不同。实机样本使用 43 个包、2560 × 1440、60 FPS 上限，非 VAC 单机，暂停导演和队友。菜单核对全部 43 个包，各关核对共享包和当前战役。每种完整设置各取一局，结果不能推算其他机器、联机或尸潮表现。

| 对照 | 观察值 | 如何理解 |
| --- | --- | --- |
| 0.15.1 → 0.15.2，四局九关 | 每帧同步等待在 D3D9 下从 1.575 降至 1.060 ms，在 Vulkan 下从 0.817 降至 0.391 ms | 两种后端最长帧和 P99.9 均增加，偶发卡顿仍可能出现。 |
| 0.15.3，D3D9 预热关 → 开 | 三次首次转向的峰值等待中位数 50.05 → 9.85 ms | 只统计选定场景首次转向时的等待。 |
| 0.15.3 → 0.15.4，D3D9 预热开 | 八次换图中的 16 帧清理重画合计 6.527 → 1.510 秒 | 八次完整间隔合计 165.05 → 158.56 秒，含脚本等待。 |
| 0.15.4 → 0.15.5，D3D9 预热开 | 八次换图各取提交批次最多的一帧，帧内等待合计 7.24 → 5.48 秒 | 八次换图六次更快、两次更慢。该阶段 Vulkan 只完成前七关的可比样本。 |
| 0.15.5 → 0.15.6，D3D9 预热开 | 第五关集中重画帧 2.86 → 2.24 秒，其中等待渲染 1.50 → 0.86 秒 | 八次完整间隔合计 156.32 → 155.94 秒，四次缩短、四次增加。 |

**仍可复现的停顿。** 特定跨战役路线中，第五关重画后仍有约 497 ms 的文件处理帧。19,970 次「其他 I/O」是进程计数，无法据此确定文件数量。首关血条与队友界面首次显示附近仍有约 56 ms 的一帧，渲染等待约 2.5 ms。各阶段统计有重叠，不能累加。独立采样工具未随包分发。[完整条件、退让机制和已知限制](Docs%20文档/RENDERING.md)

**发布验收。** 使用隔离目录核对中英文界面、实际嵌入的 11 项资源、更新识别、渲染组件、恢复和会话。20 个历史构建（包括 v0.15.1 和 0.15.6）生成的模拟导入记录均由 0.15.7 识别并撤销。0.15.7 本轮没有重新启动实际游戏或加入联机服务器。[构建和校验方法](Docs%20文档/BUILD.md)

<a id="v0157-en"></a>

### English · Upgrading from v0.15.1

**v0.15.7 is the first public release after v0.15.1.** Versions 0.15.2 through 0.15.6 below identify development milestones included in this release. Install one ZIP directly. Both contain the same bilingual executable and guides. The English ZIP adds `Language.txt` for the first launch. An existing language preference takes precedence.

| Goal | Where to start |
| --- | --- |
| Find a feature, campaign or plugin | After scanning, press **Ctrl + K** and enter a name, a Workshop item link or a `map` command. |
| Pick a chapter before adjusting launch options | In **Campaigns**, select a chapter and click **Launcher →**. The command remains visible above the launch options. |
| Try preparing resources before turning or switching maps | Select **64-bit D3D9**, turn off **HD textures on demand** and check **Scene warmup** in the launch confirmation. Warmup is off by default and lasts one session. |
| Compare D3D9 with Vulkan | Match the mods, route, resolution and cap. Record a timed clip on each backend. In **Tools → Compare runs**, enable **Focused clips**. |

Use Windows x64, Steam Left 4 Dead 2 and .NET Framework 4.8 or a compatible runtime. The game stays 32-bit. **External rendering runs in its own 64-bit process.** D3D9 is built in. Vulkan needs the separate [DXVK 3.2.1 archive](https://github.com/doitsujin/dxvk/releases/tag/v3.2.1).

1. Click the version number in the old app to download the ZIP for your language. Installation is manual. The app is unsigned. For a browser download, check the ZIP against `SHA256SUMS.txt`.
2. Exit the game, wait for the original files to be restored, then close Desk, any dedicated server and JSGME. Keep your previous copy. Extract the new ZIP into a fresh writable folder outside the game.
3. To retain presets, backups and undo history, keep the same Windows account and game path. Before opening the new app, copy the entire old `L4D2Desk-Data` folder beside the new executable. Keep the original and avoid merging histories. Press **F5** and address any interrupted operation in **Backups & undo** first.

> **Use external rendering only on servers with VAC disabled.** Before joining a VAC-protected server, exit the game, wait for restoration, check that your Steam launch options omit `-insecure` and start the game normally through Steam.

#### 0.15.7 · Quick find, browsing and chapters

- **First scan.** Drop the game folder or `left4dead2.exe` into the window. Pasted paths can point to the `left4dead2` subfolder. Use **Ctrl + L** to edit the path and **Esc** to restore the last scanned folder. Drop mods or plugins after scanning.
- **Jump to a feature or item.** Use **Ctrl + K** or **Quick find**. Try “horde controls”, “admin”, a chapter, an `.smx` filename or a plugin package. Move with ↑ ↓, open with Enter and return with Esc. Workshop links and `map` commands are local search terms. Desk never follows the link, runs the command, installs or enables content from a search.
- **Search more fields.** Choose **Search the entire library** to include notes, authors and paths inside packages. From the search box, press Enter or ↓ to reach results. Changing the installation source clears old package matches. When enabled and disabled folders hold plugins with identical names, Desk prefers the original path.
- **Pick up where you left off.** Each sidebar section keeps its search, filters, order, selection, chapter and file search for this window. Reset stays in that section. Empty results offer a way to clear or widen the search. Clearing a search while reviewing a batch preserves check marks. Changing game folders or closing the window clears these positions.
- **Take a chapter to the launcher.** When the campaign and all known parts are present and enabled, click **Launcher →**. Desk selects the main menu and keeps your renderer. Use **Chapters** to go back or × to dismiss the reminder. A rescan, a folder change or a hotel start clears it. Launch the game yourself, wait for add-ons to load and paste the command into the console.
- **Browse large packages.** **Related files** lays out visible rows as you scroll. Paths and sizes have separate columns. Ctrl or Shift selects several rows. **Ctrl + C** copies package paths in order. Select **Text view** for part of a name or to include sizes. Return to **Overview** to manage an item in a short window.
- **Filter without waiting on old results.** Large searches run in the background and cancel on selection changes. **Ctrl + F** searches related files directly. Refine the path to narrow the first 2,000 matching lines.

![Quick find locates a fictional campaign’s third chapter from a map command](Docs%20文档/Images%20界面/quick-find-en.png)

With 350,000 simulated assets and 14 timed trials per version, median time from opening Related files to completed layout in a hidden window fell from 517.8 ms to 8.7 ms. The first 2,000 lines matched. This measures list layout in the manager only.

#### 0.15.6 · Preparing textures across campaigns

- **Prepare textures as the next campaign loads.** With Scene warmup enabled on 64-bit D3D9, idle slots still expire in the menu. The renderer briefly remembers their dimensions, formats and mip counts, then prepares matching slots once the next map starts creating textures in bulk. Each texture must be fully rewritten before drawing.
- **Allow for gaps between frames.** The renderer measures device work separately from gaps in presentation. It stops preparing slots under memory pressure, after repeated slow calls or as normal drawing resumes. Vulkan, HD textures on demand and launch defaults are unchanged.
- **Measure loading separately from play.** The [campaign transition and first HUD update tests](Docs%20文档/RENDERING.md#warmup-en-0156) found less waiting during the main redraw. File operations and the first HUD update can still stall the game.
- **Test upgrades from archived builds.** The local build script verifies known binaries in their archive location before using disposable fixtures to check undo after an upgrade. Tests added 0.15.5 as a starting point here and 0.15.6 in the final release.

#### 0.15.5 · First writes, allocation and HUD textures

- **Map changes.** With 64-bit D3D9 Scene warmup enabled, the renderer can reserve matching texture slots during idle gaps after a large batch of releases. It fills every level before drawing. Memory pressure or repeated slow driver calls stop preparation.
- **First writes.** The renderer skips redundant readback on the first complete write to eligible new texture levels. It preserves existing data on partial edits, read-only access and subsequent locks. The warmup tooltip shows the cumulative bytes skipped.
- **Allocation overhead.** Both external backends reuse a lock record and a small number of cleared lookup entries. Private data storage is allocated on demand.
- **HUD.** Scene warmup groups consecutive small edits to a single HUD texture. Drawing and other commands end the group. The HUD still appears on the game's schedule and the first draw may still hitch. [Test results and limitations](Docs%20文档/RENDERING.md#scene-warmup-0155)

#### 0.15.4 · Fewer repeated uploads after resource eviction

- **Map changes** can reuse copies of unchanged textures across repeated draws in 64-bit D3D9. Turn off HD textures on demand and enable **Scene warmup** for one launch. It remains off by default. Evictions, draws and queries still run.
- **Loading screens** can use measured idle gaps to prepare textures and meshes. Pending commands have priority. Slow preparation can back off or stop.
- **The launch page** reports texture reuse. Hover for shader reuse, estimated peak copy size and fallback status. The renderer skips copies without a reliable memory budget and discards affected copies on writes, reset or pressure.
- **Opt-in diagnostics** distinguish the first batch from rectangle updates. Health bars and teammate panels can still cause a hitch when first shown. The manager leaves confirmation dialogs, quality settings, frame limits and HUD visibility under your control. [Measurements and limits](Docs%20文档/RENDERING.md#scene-warmup-0154)
- The texture copy budget covers up to 2 GiB of image data on supported dedicated GPUs. Actual memory use depends on the driver.

#### 0.15.3 · First turns, loading and Vulkan fixes

- Both external backends can reuse an idle texture mapping, fetch several mip surfaces together and hand off short bursts of loading commands faster. Initial pixel reads, overlapping locks and device resets keep their existing behavior.
- **Scene warmup** uses idle gaps after presentation to prepare selected static textures and geometry before they come into view. When a map changes, it can reuse identical shaders on the same device. Choose 64-bit D3D9 and turn off HD textures on demand to see the checkbox in the launch confirmation. It is off by default and applies to one session.
- The launch page counts resource requests and actual shader reuse separately. Texture and geometry warmup yields under memory pressure or scheduling conflicts and can stop for the session without stopping the game. Run comparisons flag different warmup selections.
- Corrected shader readback lengths on Vulkan. Vertex declarations and both shader types now report their actual size even if the backend leaves an oversized destination capacity unchanged.
- Optional frame diagnostics separate resource exchanges, evictions and warmup work. See [test notes and limits](Docs%20文档/RENDERING.md#scene-warmup-0153). An immediate redraw after eviction and time spent presenting a frame can still cause stalls.
- When no cross-backend match exists, Compare runs can pair D3D9 runs that differ only in the recorded warmup setting. Mismatched settings disable the better/worse colors. Check the route and mods manually.

#### 0.15.2 · Earlier command replay and foreground capture

- Both external renderers can start replaying a portion of a frame while the game records later draws. Synchronous reads, command order and large uploads are preserved.
- A per-launch frame cap defaults to the game setting. Optional caps are 60, 90, 120, 144 and 165 FPS. Scripted horde tests retain their fixed 120 FPS cap. The Vulkan setup offers a link to the official package when missing.
- Timed capture defaults to 30 seconds, with a 60-second option. It pauses outside the game and waits at least five seconds for fresh frames on return. Manual capture keeps its previous behavior.
- Sustained drops in both foreground FPS and the system processor performance reading can trigger a non-blocking hint. No system settings change.
- **View clip** selects your saved clip even after the session ends. Use **Focused clips** in **Compare runs** to compare caps and slow-frame counts and percentages. Desk prefers a match on the other backend. Older histories still open. Normal launches do not create per-frame files. [Capture instructions](Docs%20文档/RENDERING.md#capture-en-0152)

#### Reading the measurements

v0.15.7 uses the renderer binaries from 0.15.6. These development comparisons have different baselines. The single-player tests used 43 packages on one PC at 2560 × 1440, capped at 60 FPS, with VAC disabled and the Director and teammate AI paused. The menu listed all 43 packages. Each map mounted the shared packages and the active campaign. One complete run per setting gives limited evidence for other devices, combat or multiplayer.

| Comparison | Observation | Scope |
| --- | --- | --- |
| 0.15.1 → 0.15.2, four nine-map runs | Mean synchronization wait per frame fell from 1.575 to 1.060 ms on D3D9 and from 0.817 to 0.391 ms on Vulkan. | P99.9 and the longest frame increased on both. |
| 0.15.3, D3D9 warmup off → on | Median peak wait on three first turns went from 50.05 to 9.85 ms. | This covers the selected turns only. |
| 0.15.3 → 0.15.4, D3D9 warmup on | The 16 redraw frames after resource evictions took 6.527 → 1.510 s in total. | Eight full transition intervals took 165.05 → 158.56 s, including scripted waits. |
| 0.15.4 → 0.15.5, D3D9 warmup on | Renderer waits in the highest-batch frame of each transition totaled 7.24 → 5.48 s. | Six transitions were faster and two slower. Only seven maps matched for the separate Vulkan comparison. |
| 0.15.5 → 0.15.6, D3D9 warmup on | The main redraw on map five took 2.86 → 2.24 s, including 1.50 → 0.86 s of renderer wait. | Eight full transitions took 156.32 → 155.94 s. Four were faster and four slower. |

**Remaining hitches.** On this route, a file-processing frame after the redraw on map five still took about 497 ms. The 19,970 other I/O operations are a process counter and cannot identify individual files. The first HUD frame on map one still took around 56 ms, including about 2.5 ms of renderer wait. Timings overlap. The independent process samplers are excluded from the release. [Conditions and limitations](Docs%20文档/RENDERING.md#warmup-en-0156)

**Release checks.** Isolated tests covered both languages, all 11 embedded resources, update selection, rendering, restoration and session handling. v0.15.7 recognized and undid a simulated import made by each of 20 older builds including v0.15.1 and 0.15.6. This final packaging pass did not launch the game or join a server. [Build and verify](Docs%20文档/README.en.md#build)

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
