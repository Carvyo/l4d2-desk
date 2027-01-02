# 64 位外置渲染 · 启动、还原与实测

[返回主页](../README.md) · [完整操作手册](../Source%20源码/Help.txt)

![32 位游戏和 64 位渲染器各自处理的工作](Images%20界面/renderer.svg)

外置渲染主要缓解高清 MOD 对游戏进程地址空间的压力。桥接组件把绘制命令送到独立的 `DeskRender64` 进程，部分贴图等资源也由它管理。游戏逻辑、脚本和一部分资源仍受 32 位进程的限制。可以分别看[游戏地址占用](#游戏地址占用对照)和[帧时间](#一次九关对照)，两者回答的是不同问题。

## 先选入口

> **本程序的外置渲染功能仅限在未启用 VAC 的服务器上使用。** 如需进入受 VAC 保护的服务器，请先退出游戏以关闭外置渲染，等待原版组件还原后，再通过 Steam 正常启动游戏。

仅关闭管理器窗口不会结束正在运行的外置渲染。在左下角选「主菜单」，再点启动按钮右边的箭头选「Steam 官方启动」，即可沿用你的 Steam 启动项。进入受保护的服务器前，请确认启动项里没有 `-insecure`。

「启动与渲染」里的原版对照、64 位 D3D9 和 64 位 Vulkan 都以窗口模式启动，并为本局添加 `-insecure`。游戏进程始终是 32 位。实验功能涉及临时文件和特定版本的本地副本，使用前请备份，核对适用的[Steam 订户协议](https://store.steampowered.com/subscriber_agreement/)和游戏规则。本项目未经 Valve 认证。

![四种启动方式及使用范围](Images%20界面/guide.png)

1. 首次比较时保持相同的地图、MOD、分辨率、画质和帧率上限。先用「原版对照」记录地址空间，再尝试「64 位 D3D9」。原版对照没有独立渲染的帧率数据。
2. 如需比较 Vulkan，从 [DXVK v3.2.1 官方发布页](https://github.com/doitsujin/dxvk/releases/tag/v3.2.1)下载 `dxvk-3.2.1.tar.gz`，保持压缩格式。点「选择组件包」，或把原包放在 `L4D2Desk.exe` 旁边。程序会核对整包，不能改用另一版本或重新压缩的文件。
3. 做基准测试时，先确认「大尸潮增强」和「高清纹理按需加载」都已关闭。需要减少大贴图占用时，再试按需加载。它会预取已核对的静态纹理。来不及预取时仍需同步读取，突然换场景可能停顿。
4. 「大尸潮增强」是独立选项，只支持已经核对的游戏版本。它会为本局准备本地副本，扩大骨骼池和默认线程栈。单独开启不会刷怪或调整数量上限。未知版本、组件冲突或来源无法确认时请停用该选项。高负载测试仍可能卡顿或崩溃。

DXVK 原包的预期 SHA-256 为 `18798917339C189A6B310F7F72A52FB85BBFFC3B2C947B7934B5D271E522405C`。管理器和源码包都不附带它。

<a id="map-launch"></a>

## 从左下角选地图和启动方式

1. 点启动按钮上方的「主菜单」或当前地图名，选「选择地图」。每次打开都会在后台读取本机的地图和附加内容清单。左列选战役，右列选关卡，可以搜索关卡名、地图代码、BSP 文件名和工坊编号。粘贴 map 命令只会搜索。双击关卡或按 Enter 选定，Esc 取消。
2. 点启动按钮右侧的箭头，选「Steam 官方启动」或「管理器启动」。首次使用默认 Steam。选择按游戏目录单独保存在 L4D2Desk-Data 中，不需要勾选渲染设置里的「记住选择」。切换方式不会启动游戏。地图只保留在当前窗口中，同一目录按 F5 会保留未变化的选择。
3. 点启动按钮。通过 Steam 选图时，Steam 可能会要求确认本次参数。管理器启动会先显示所选关卡和渲染选项，请检查后确认。

**0.16.1 的等待方式**　想在工坊内容就绪后尽快进图，用「管理器启动」。原版对照、D3D9 和 Vulkan 都支持。没有需要等待的工坊包时直接开图。有启用的工坊包时，Desk 在游戏刷新清单后检查启用的条目。清单稳定至少半秒才会发出开图信号。在此之前请留在主菜单。清单只能说明登记状态，进图后实际加载的包数可能因地图而异。

「启动与渲染」会显示等待状态。45 秒内未能确认时，Desk 停止自动进图，避免在后续游玩时突然切换地图。请检查下载和附加内容。若游戏设置或 MOD 影响自动开图，可从选图窗口复制命令，等加载完成后粘贴到控制台。管理器只在等待时为本局生成两份临时选图配置，退出后核对清理。意外中断时请在「启动与渲染」还原原版文件。

**Steam 官方启动**只传启动参数，不写选图配置。有工坊包或无法核对清单时，仍会等待 9000 个游戏步，实际时间取决于帧率。无工坊包时直接开图。

选图窗口只列出实际找到的关卡。官方目录按已安装的本体、DLC 和更新文件识别。额外的 BSP 和本地 VPK 归入「本地导入」，addons/workshop 中的 VPK 归入「创意工坊」。分包共用同一战役，配套资源不占关卡名额。新的地图代码无需预先登记。这里的分类描述文件位置，无法证明来源或游戏内兼容性。

没找到地图时，点「查看不可用」。检查附加内容清单是否已登记并开启、分包是否齐全、是否有多个启用的文件使用同一个地图代码。没有下载到游戏目录的订阅、只有战役说明却没有关卡文件的包、无法用于单条地图命令的名称，都不会成为启动目标。普通选图没有自动退出。旅馆快测在「启动与渲染 → 诊断工具」里，尸潮控制使用单独的起点。

<a id="map-launch-en"></a>

### Choose a map and launch method

Open **Main menu → Choose map** above the play button. Each visit checks installed maps. Choose an official campaign, an imported VPK or BSP, or a downloaded Workshop map. The search box accepts names, map IDs, BSP filenames, Workshop IDs and map commands. Press Enter to select or Esc to cancel. **Unavailable** explains disabled add-ons, unconfirmed switches, missing parts and conflicting IDs.

The arrow beside the play button changes your launch method. Desk remembers the method for each game folder. Maps last for this window. Click play when ready. Steam may ask you to confirm this run’s launch options. Desk launches show a review first. **Tools → Hotel test** is separate and exits automatically.

**Play via Desk in 0.16.1** opens the map directly if there are no Workshop items to load. Otherwise, stay at the menu while Desk checks the refreshed list for the previously enabled items. The list must remain stable for at least half a second. Its entries cannot guarantee that every mod works in the level. See **Launch & render** for the current status.

If Desk cannot confirm the list within 45 seconds, automatic map launch stops for this run. Check your downloads and add-ons. Use **Copy command** and paste the command into the console when loading is complete. Desk verifies and removes its two temporary map files on exit. If cleanup is interrupted, open **Launch & render → Restore originals**.

**Official Steam launch** uses launch arguments only. Steam keeps the previous 9,000-step wait if Workshop packages are present or the list cannot be verified. The actual duration varies with frame rate. An installation without Workshop items skips the delay.

## 启动组合与偏好保存

1. 打开「玩法预设」，在顶部「64 位渲染 + 大尸潮增强」点「选择组合」。Desk 会跳到「启动与渲染」，沿用已选的 Vulkan，否则选用 64 位 D3D9。启动位置切回主菜单，游戏不会自动启动。
2. 如需下次沿用，勾选「记住选择」。Desk 按游戏目录分别保存渲染方式、大尸潮增强和高清纹理按需加载。取消勾选即可清除这三项偏好。启动位置、刷怪和压测计划不会保存，每次启动仍需确认。
3. 平常游玩时，核对左下角的启动位置后点「管理器启动」。需要增加感染者时，请另开「尸潮控制」。这些方案仅供本机单人战役，720 和 780 档需先核实本局增强已生效，才会部署脚本。

<a id="warm-programs"></a>

## v0.16.0 · 减少换图后首次绘制的停顿

选择「64 位 D3D9」，关闭「高清纹理按需加载」，在启动确认中勾选「场景预热」。此项默认关闭，只对本局生效。以下更改不影响 Vulkan 和 Steam 启动。

旧的暂存期限按提交画面的次数计算。即使你还在看加载画面，游戏也会继续提交画面，部分着色器在新地图第一次使用前就已过期。驱动处理第一次绘制时，排在后面的资源请求也会等。改动后，渲染器优先保留换图前用过的对象。首次出现的新材质仍可能停顿。

- 启用「场景预热」后，同一个 D3D9 设备可以短暂保留游戏刚释放、已解绑的顶点和像素着色器。只考虑不超过 8 KiB 的 Shader Model 2.0 和 3.0 程序，2.0 程序须曾经绑定过才会暂存。重建时逐字节核对，在每次检查的至多 12 个同码候选中优先取回曾经绑定的对象。每次取回都从暂存列表移除，不合并仍在使用的实例。首次操作状态块时清空暂存，之后只允许保留从未绑定过的 3.0 对象。
- 每台设备最多暂存 1,536 个闲置对象，其中曾经绑定过的最多 256 个。曾绑定的对象超过 3,600 次呈现或约 60 秒即不能复用，其他对象沿用 240 次呈现或约 45 秒的期限。各组均以先达到的条件为准。每次呈现最多清理 12 个过期对象，取用时再次检查。活跃与闲置对象用于比较的字节码合计不超过 8 MiB，驱动内存另计。设备重置、呈现失败、切换软件顶点处理或退出时清空。内存压力过高时暂时退让。创建新着色器时如遇内存不足且还有暂存条目，清空暂存后仅重试一次。整个过程不向磁盘写入着色器。

**场景预热的内存开销。** 着色器和贴图副本分别管理。贴图副本的估算上限仍为 2 GiB，同时受显存和系统内存余量限制。实际显存还包括其他纹理、几何数据和驱动分配。想比较两版差异，应在相同地图、MOD、画质、功耗和帧率上限下，两版都开启「场景预热」。取消勾选会同时关闭多种优化。

**v0.16.0 · Shader reuse.** To try this, choose **64-bit D3D9**, disable **HD textures on demand**, then enable **Scene warmup** for this launch. The renderer retains up to 256 unbound, previously used shaders for up to 3,600 presents or about 60 seconds, whichever comes first. The original 1,536-object and 8 MiB bytecode limits still apply. Brand-new materials and game-side loading can still cause a hitch. For a version comparison, keep Scene warmup enabled in both builds.

<a id="texture-retirement"></a>

## v0.16.0 · 换图时如何释放旧贴图

选择「64 位 D3D9」，关闭「高清纹理按需加载」，在启动确认中勾选「场景预热」即可试用。此选项默认关闭，只对本局生效。要做对照，下一局保持地图、MOD、画质、帧率上限和功耗限制一致，取消「场景预热」。这个开关还控制其他预热功能，单独确认本次改动的收益需要两个版本都开启预热。

当游戏清理资源后又集中释放贴图时，渲染器可以把最后一次释放放在两批命令的间隙执行。游戏里的旧句柄立即失效。渲染器只短暂保留已有贴图的引用，每处理一张都重新检查游戏命令。这个步骤不复制贴图，也不把旧内容交给新贴图。

- 仅处理符合条件的托管二维贴图。每次清理后限定在随后 64 帧内的一批操作。每批最多 384 张，单张按带行对齐的图像数据估算不超过 16 MiB。
- 同时检查显存预算、可用物理内存和可用提交量。暂留数据最多按 448 MiB 估算，另受显存余量和两种可用内存各自的十二分之一限制。无法确认预算就沿用正常释放。实际内存和显存占用取决于驱动。
- 空闲时逐张释放。绘制连续时，按贴图大小和数量估算工作量，尽量分到随后 4 帧。暂留达到 64 张时，提高单次释放在估算中的权重，避免小贴图集中到同一帧。权重按这批最初暂留的数量确定，后续只扣除已完成的工作。它只影响释放顺序中的分帧位置，显存与内存上限不变。每帧只补足还没释放的份额，同一帧内多次提交不会重复扣除。经过 4 帧或 250 毫秒后，在下一批命令开始前清空剩余引用。设备重置、显存查询、再次清理和退出也会清空。创建资源遇到内存不足时，先释放暂留资源和可回收的副本，再尝试一次。
- 此处只处理换图后段。在渲染器收到释放命令之前，游戏还会准备模型和材质。第一次显示 HUD 也有独立耗时。请同时观察目标帧和随后几十帧，避免把延迟转移当成提速。

### v0.16.0 · Texture release on map changes

On **64-bit D3D9**, leave **HD textures on demand** off and check **Scene warmup** for one launch. Game handles expire at the original release. The renderer may hold an extra reference to an existing managed texture until the next idle slot. One burst per eviction can qualify, with at most 384 images and an estimated 448 MiB subject to available memory. An unsupported adapter or missing budget leaves the usual path in place. During continuous drawing, the renderer allows up to four frames to finish the batch. For batches of at least 64 textures, it assigns more weight to each release when dividing up the work. This weight stays fixed as idle periods drain the batch. It does not affect the memory limit. After four frames or 250 ms, the next batch drains any remaining references. Resets, memory queries and shutdown also drain the queue. Material processing and the first HUD update can still cause a hitch. Keep the map, mods, graphics settings, frame cap and power limits the same when comparing runs. Check the surrounding frames as well as the time spent waiting for resources.

<a id="exit-diagnosis"></a>
## 游戏突然退出后

1. 等管理器完成还原，打开「启动与渲染 → 稳定性记录」，选择出问题的那一局。看到待还原提示时，先处理临时文件。
2. 有匹配的游戏转储时，先看异常类型、模块和相对偏移。多次在同一位置出错，适合用同一张地图、视角和尸潮规模复测。这个位置只能说明异常在哪发生。
3. 没有转储时，核对退出码、渲染器状态与最后的读数。超时仅表示等待应答超时。未知退出码、手动结束和未完整采样都不能单独证明崩溃。出现图形错误可用另一后端或原版对照复测。
4. 点击「复制诊断」后先检查内容，再决定是否分享。若用「Steam 启动」，请直接查看「游戏转储文件」并复制转储摘要。管理器没有跟踪 Steam 会话，可能没有采样和退出码。

每个游戏目录保留最近 18 局。已有的稳定性记录格式不变，附加线索保存在同目录的 `stability.exits`。只读取最近至多 24 份符合命名规则的游戏转储的必要元数据。仅在进程号与退出时间匹配且结果唯一时自动关联。没有识别到模块时不会保存完整路径。原始转储留在原处，Desk 不上传诊断或转储。

管理器自身遇到未处理的托管异常时，尝试在 `L4D2Desk-Data\manager-error.txt` 保存最近一次摘要。这里仅记录版本、时间、阶段、异常类型、错误码与程序内位置。系统强制终止、不可写目录或严重运行时故障可能无法留下记录。

<a id="exit-diagnosis-en"></a>
### Reading and sharing a diagnosis

Open **Launch & render → Stability log** after recovery. Select a run and use **Copy diagnosis**. Only a unique match near exit with the same process ID links a dump to the run. A module and offset describe where the exception surfaced. Check for a repeat on the same map before attributing it to a mod. Compare the other backend or Stock baseline for renderer warnings. A timeout, a nonzero code or missing samples alone cannot establish what crashed.

For Steam launches, look under **Game dump files** and choose **Copy dump summary**. Desk reads the necessary metadata from up to 24 recent local game dumps and keeps extra clues for the latest 18 monitored runs in `stability.exits`. It never uploads or copies a dump. Review the summary before sharing. The last unhandled managed failure of Desk itself can leave a separate `L4D2Desk-Data\manager-error.txt` containing the app version, time, stage, exception type, code and application method.

<a id="material-lookup"></a>
## 材质查找优化

在「启动与渲染」选择 64 位 D3D9 或 64 位 Vulkan，点启动，保留默认勾选的「材质查找优化」。不用额外下载或把文件放进工坊目录。若要单独比较，下一局在确认框里取消勾选并保持路线、地图、MOD 与帧率上限不变。这个选项与「场景预热」相互独立，不影响 Steam 启动和原版对照。

- **启动前**　管理器检查游戏的搜索顺序、资源包、散装资源和地图内嵌文件，解析模型声明的材质查找目录。只为原版普通感染者模型中缺失的首选路径创建引用，已知的查找链须指向同一份原版材质。冲突、去向不明和用户替换的资源跳过。无法可靠读取资源表、检查超时或没有可用条目时，本局不挂临时包。
- **游戏内**　游戏通过常规模组入口发现 `left4dead2/addons/desk_materials_<随机标识>.vpk`。包内有说明和引用，原版材质、地图及 MOD 保持原样。正在游戏中时请不要手动编辑这个包、启停或安装模组。界面显示本局的引用数量。数量不等于节省的查找次数，实际加载仍受游戏设置和地图影响。
- **退出后**　守护进程核对临时包内容，移除本局文件，并从当前 `addonlist.txt` 中移除该条记录，保留其他勾选、顺序和注释。若发生中断，先完全退出游戏，再回到同一游戏目录下的「启动与渲染」执行还原。文件内容冲突时会保留现场，请先核对原因，切勿按文件名前缀批量删除。
- **比较**　「性能对比」区分不同的材质引用集合。生成相同数量的引用仍可能对应不同的路径。资源检查跳过或无法确认清单时，请查看单局记录。测试时要同时看过图全过程、首次可操作画面与后续移动，避免把提前完成一部分工作当成整段提速。

### Material lookup

The launch dialog enables this option by default for both external renderers. Clear it to compare one run. It is independent of Scene warmup. Steam launch and the stock comparison do not use the temporary pack.

Desk checks the local search order, game archives, add-ons, loose files and embedded map assets. It creates references for missing first choices only when known model lookups agree on a stock common infected material. Conflicts are skipped. If the check times out, the order is uncertain or nothing qualifies, the game starts without a lookup pack. Reference counts do not measure performance.

Leave the add-ons alone while playing. After the game closes, Desk checks and removes its temporary VPK and the matching entry in the current add-on list. It preserves other entries and their order. For interrupted runs, close the game and use the restore action for the same installation. Check any reported conflict before retrying. Do not delete files by prefix.

## v0.16.0 的实测与早期版本对照

[看 v0.16.0 各阶段的实测结果](../CHANGELOG.md#results-0160-zh) · [v0.16.0 measurements in English](../CHANGELOG.md#results-0160-en)

### v0.15.7 及更早的测试

v0.15.7 沿用 0.15.6 的渲染组件。下文按开发阶段保留当时的测试条件和版本号。不同阶段的对照基线不同，各表的改善幅度不能累加。查看[v0.15.7 完整更新记录](../CHANGELOG.md#v0157-zh)。

- 想比较 D3D9 和 Vulkan 时，先看[本局帧率上限和前台采样](#frame-capture-0152)。
- 在 D3D9 下首次转身、换图时遇到停顿，可分别参考[首次转向](#scene-warmup-0153)、[换图重画](#scene-warmup-0154)、[首次写入与界面更新](#scene-warmup-0155)、[跨战役加载](#scene-warmup-0156)。场景预热默认关闭，每次启动单独选择。
- [English release notes](../CHANGELOG.md#v0157-en) · [Capturing and comparing runs](#capture-en-0152) · [Scene warmup results](#warmup-en-0156)

<a id="scene-warmup-0156"></a>

## 0.15.6 · 跨战役的贴图准备

在「启动与渲染」中选 **64 位 D3D9**，关闭「高清纹理按需加载」。点击「启动游戏」后，在确认窗口勾选 **场景预热**。默认关闭，只对这一局生效。Vulkan 仍可选择，沿用原有逻辑。

### 回到菜单时，显存如何处理

上一版可能在退出旧地图时就预留显存。测试路线中，菜单停留了七百多帧。新图开始加载之前，预留的空位已经超过 240 次呈现的回收期限。

现在只需短暂保留一份贴图规格表。它包含尺寸、格式、层数及逻辑大小，最多 1,536 项。它不含贴图内容、对象编号或指针。符合以下条件才会重新准备空间。

- 在一帧中集中释放至少 384 张合适的贴图，或者一批真实用过的空位到期且至少 384 个空位可回收。过期的空位照常释放，未被使用的空位无法单独触发下一批。
- 等待最多 45 秒。后续某帧开始批量创建至少 32 张符合条件的贴图，并且当帧绘制量仍较低，才开始分配。取消加载、设备重置、正常场景绘制恢复时放弃准备。
- 仍由设备线程在没有待处理命令时逐个创建。每帧设备调用累计达到 10 毫秒便让出，单批到约 167 毫秒停止。加载过程中的长间隔不计入设备调用预算。另有 6 秒和 40 次后续呈现的限制。单次驱动调用无法抢占，一次达到 8 毫秒就让出下一帧，第二次慢调用或一次达到 20 毫秒就停止。
- 沿用显存余量检查与 2 GiB 的贴图逻辑上限。内存或显存紧张时退让。新内容必须把所有层完整写入后才可绘制。贴图逻辑大小不等于驱动的实际占用。

### 九关对照

本机测试用原有的 43 个包。菜单核对全部包，进图后核对 41 个共享包和当前战役包。两版都用 2560 × 1440、60 FPS 上限、64 位 D3D9 场景预热，关闭高清纹理按需加载。非 VAC 单机，固定路线和 365 个转向标记，暂停导演和队友。每版取一局处理器性能稳定、路线和脚本一致的完整记录，使用同一算法重新统计。0.15.5 采用上轮留存的完整记录，另一次复测在进入第五关后出现降速，整局不纳入对照。

| 实测项目 | 0.15.5 | 0.15.6 |
| --- | ---: | ---: |
| 第四关经菜单进入第五关，整段用时 | 47.69 秒 | 47.53 秒 |
| 第五关提交批次最多的一帧 | 2.86 秒 | 2.24 秒 |
| 这一帧内累计等待渲染 | 1.50 秒 | 0.86 秒 |
| 随后一次密集文件操作所在的帧 | 505 毫秒 | 497 毫秒 |
| 八次换图，提交批次最多的八帧合计 | 14.22 秒 | 13.18 秒 |
| 八次换图，从上关末次到下关首次转向 | 156.32 秒 | 155.94 秒 |
| 游玩区间前台帧 P99 | 22.69 毫秒 | 22.28 毫秒 |
| 游玩区间最慢前台帧 | 63.41 毫秒 | 71.27 毫秒 |

等待已包含在重画帧内，重画帧已包含在整段用时内。八次整段换图有四次缩短、四次增加，合计差距约 0.25%。新版本的 14,205 个前台游玩帧中，没有达到 100 毫秒的帧。加载时有 127 帧达到这一阈值。旧版另一局在处理器降速之前，第五关重画等待 1.68 秒，随后约 504 毫秒的停顿再次出现。小样本不能代表其他硬件、尸潮或联机表现。

### 仍可复现的两处停顿

- **跨战役后的文件处理。** 从第四关 `tumtara_l4d1_legacy` 切换到第五关 `rp1_cozinha`，重画之后的一帧反复记录到 19,970 次 [其他 I/O 操作](https://learn.microsoft.com/en-us/windows/win32/api/winnt/ns-winnt-io_counters)。此计数不等于文件数或物理读盘次数。独立采样中，约 161 毫秒内增加了 9,692 次此类操作，进程的读写字节与缺页计数没有变化。此时游戏窗口线程采样集中在文件系统模块和 [NtCreateFile](https://learn.microsoft.com/en-us/windows/win32/api/winternl/nf-winternl-ntcreatefile)。直接从第五关开始，或从这张图退到菜单再重新进入，对应帧都没有这批操作。尚不能确定涉及哪些文件或操作是否成功。
- **首次显示血条和队友信息。** 新版首关这帧约 56 毫秒，约 40 毫秒后才提交第一批命令，帧内渲染等待合计约 2.5 毫秒。独立采样观察到游戏窗口线程先集中运行 Steam 组件，随后出现字体宽度和字形处理。窗口线程与提交线程可能不同。时间重合不能直接归因。提前准备常见系统字体的对照未显示收益，未纳入程序。

这些额外的进程采样仅用于独立的本地测试。交付程序没有包含这些采样器，也不更改游戏的搜索路径或配置来规避加载。

<a id="warmup-en-0156"></a>

### English summary

With **64-bit D3D9** selected and **HD textures on demand** off, check **Scene warmup** at launch. The renderer lets idle slots expire in the menu, retains a short list of texture specifications and waits for the next map to create textures in bulk. The option lasts for one session.

In two complete nine-map runs with matching scripts and a 60 FPS cap, the main redraw on map five took 2.86 s on 0.15.5 and 2.24 s on 0.15.6. The renderer wait inside it went from 1.50 s to 0.86 s. Total time over eight transitions, including scripted waits, changed only from 156.32 s to 155.94 s. Four transitions were faster and four slower. The later half-second file-processing frame and the first HUD hitch remain. These local, non-VAC tests used the same 43 packages, with the director and teammates paused. They do not measure live combat or multiplayer performance.

<a id="scene-warmup-0155"></a>

## 0.15.5 · 换图加载与 HUD 首次显示

**想缩短换图时的长停顿**，请在「启动与渲染」选择 **64 位 D3D9**，关闭「高清纹理按需加载」。点「启动游戏」，在确认窗口勾选 **场景预热**。预热默认关闭，仅本局生效。将鼠标停在预热状态上可以查看首次完整写入的层数及累计省去的回读量。同一块内存可能多次复用，这个累计量不能用来估算节省了多少显存或磁盘读取。

### 哪些工作可以提前做

1. **在空档准备贴图。** 换图时，如果同一帧释放至少 384 个符合条件的资源且绘制量低，外置渲染器按尺寸、层数和格式记录最多 1,536 个规格。仅在设备线程空闲时逐个准备空位。准备窗口最多约一秒或 24 帧，每帧达到 10 毫秒便停止本帧的准备，累计达到约 167 毫秒就结束。单个驱动调用无法中途打断。单次达到 8 毫秒会让出下一帧，第二次慢调用、单次达到 20 毫秒或出现显存压力都会停止准备。它与原有换图副本共用容量预算，在绘制前仍须填满每一级。
2. **省去新贴图的回读。** 首次整层可写锁定时，如果该层尚未被使用，临时区直接清零。仅用于 16 KiB 至 16 MiB 范围内的普通二维托管贴图层，支持 DXT1、DXT3、DXT5、A8R8G8B8 和 X8R8G8B8。只读、局部改动和已有内容按原流程处理。符合条件的大块连续写入可让外置进程的辅助线程提前触及目标内存页，交还内存前等待它完成。辅助线程不调用图形接口。
3. **减少重复分配。** 两个外置后端都可以直接使用首个锁定记录，并复用少量已清空的索引节点。附加属性按需创建。单独的 12,507 对象测试中，分配请求从 62,535 降至 16,551。这项统计只覆盖包装对象，不能推算整个游戏的内存占用。
4. **合并连续的 HUD 贴图更新。** 同一张 256 × 256 的托管贴图连续更新至少 32 个小矩形且累计达到 16 KiB 时，若上一次解锁尚未提交，后续更新可共用一次映射。每帧至多扩展一个映射，遇到其他命令、提交或地址空间不足即走保守路径。较大的映射可能增加复制量。保留 HUD 显示时机、内容和每一次绘制。

### 如何读这些结果

D3D9 两版都开启场景预热。由 0.15.4 到 0.15.5，八次换图合计从 **158.35 秒降至 156.32 秒**，六次更快，两次更慢。第一次换图从 20.08 秒降至 19.20 秒。每次换图取提交批次最多的一帧，八帧内的渲染等待合计从 **7.24 秒降至 5.48 秒**，这八帧的游戏进程逻辑读取量均合计约 12.65 GiB。之后 16 帧清理重画合计 1.50 秒和 1.55 秒。显存采样峰值均为 2,342 MiB。

**还未解决的两处停顿**

- 第五关加载期间，重画之后的慢帧从 499 毫秒变为 505 毫秒。新版该帧的渲染等待为 21 毫秒。游戏进程在相近时间段逻辑读取约 132 MiB，私有提交量净增约 124 MiB。两版的这个采样窗口还都记录了 19,970 次读写以外的 I/O 操作。按同样方法取其他关卡重画后的最长帧，最多只有 20 次。仅凭汇总计数无法确定具体文件、调用或设备。
- 首关 HUD 出现附近的慢帧从 56.4 毫秒变为 63.4 毫秒。尽管整帧提交批次从 106 降到 40，首批提交前就用了 42.9 毫秒。单独推迟 HUD 的诊断只把停顿拆开，产品不会隐藏血条、队友或计分信息。D3D9 操作区间的帧时间 P99 为 22.07 和 22.69 毫秒。

测量以开局显示、八次完整换图、换图内的大批提交和正常操作分别计时。它们有重叠，不能相加。换图间隔包含固定等待，主动转向的统计不包含加载时间。使用原有 43 个包、2560 × 1440、60 FPS 上限和本地非 VAC 单机，路线包含两个战役的九关。D3D9 每版各一局完整九关。测试中暂停自动导演和队友，实战、其他设备和不同画质的结果可能不同。

Vulkan 只比较前七关，同一后端每版各 259 个转向标记。两局均在此后遇到整机处理器降速并超时。旧版在第八关没有完成转向，新版走完第九关返回起点时超时。旧版还记录了一次无法确定时间的脚本错误，这组数据仅作辅助参考。六次换图合计 130.40 → 129.99 秒，前台操作帧时间 P99 为 20.90 → 20.89 毫秒，首关 HUD 附近的慢帧为 63.3 → 61.9 毫秒。第五关的慢帧为 473.3 → 482.6 毫秒，与两版 D3D9 一样，均在第二次清理重画后第七帧，均记录了 19,970 次其他 I/O。

[进程读取计数](https://learn.microsoft.com/en-us/windows/win32/api/winnt/ns-winnt-io_counters)包含由缓存满足的请求，不能当作物理磁盘吞吐。[进程私有提交量](https://learn.microsoft.com/en-us/windows/win32/api/psapi/ns-psapi-process_memory_counters_ex)的变化反映净增减，无法列出每一次分配。[工作集事件](https://learn.microsoft.com/en-us/windows/win32/api/psapi/nf-psapi-getwschangesex)只能提示新增页面和访问来源，采样丢失时还会漏记。看到多个事件同时发生，仍需单独试验才能判断原因。产品不启用这些额外的诊断采样。

### English · loading and the first HUD frame

Choose **64-bit D3D9** in the launch panel, turn off on-demand HD textures, then enable **Scene warmup** in the launch dialog. It defaults to off and lasts for one session. During quiet loading intervals the renderer can reserve empty texture slots, then fill every mip before drawing. It can also skip copying old data from a fresh texture level, prepare pages on the host CPU, and merge consecutive small HUD updates when no intervening command has been submitted. Both backends use fewer temporary allocations. The tooltip shows cumulative avoided readback traffic. The game still loads its assets and draws its HUD at the usual time.

On one nine-map pass per build, D3D9 renderer waits within the eight largest submission bursts fell from **7.24 s to 5.48 s** in total. All eight map transitions together took **158.35 s → 156.32 s**, with six faster and two slower. The first HUD interval took 56.4 ms → 63.4 ms. A later loading frame on map five still took about half a second. Replaying the same scripted turns at 60 FPS with the Director and bots paused measures these scenarios only. Logical process reads include cache hits, and private commit is a net change.

For Vulkan, the exploratory comparison covers seven maps. Both sessions later slowed and reached the time limit. The older build stopped on map eight and recorded a script error of unknown timing. The newer build completed map nine but did not return to the starting map in time. The six matched transitions took 130.40 → 129.99 s in total. Active P99 was 20.90 → 20.89 ms and the first HUD interval was 63.3 → 61.9 ms. All four runs showed the same count of 19,970 other I/O operations near the long frame on map five. A process counter cannot identify the responsible call.

<a id="scene-warmup-0154"></a>

## 0.15.4 · 换图重画与首屏

**先看是否适用。** 如果 64 位 D3D9 在换图后反复停顿，进入「启动与渲染」，关闭「高清纹理按需加载」，点「启动游戏」，在确认窗口勾选 **场景预热**。这个选项默认关闭，每次只对当前游戏生效。Vulkan 和原版对照保持原有流程。

启动页显示本局的预热请求数。出现「换图复用」后，将鼠标停在状态上可以查看贴图副本的估算峰值和着色器复用次数。游戏再次清理后，同一张贴图第一次成功用副本绘制时记一次。显示零次可能是本局没有发生重复绘制，也可能是设备不符合条件。副本峰值按各级图像数据大小计算，驱动的实际显存开销另有采样。

### 为什么换图时会停两次

游戏装入新地图后，有时会连续要求 D3D9 [清理托管资源](https://learn.microsoft.com/en-us/windows/win32/api/d3d9/nf-d3d9-idirect3ddevice9-evictmanagedresources)，随后再画同一批静态贴图。旧路径会让显卡重新接收大量相同内容。新路径仍执行每次清理、绘制、回读和查询，在满足条件时临时替换绘制所用的贴图，绘制后恢复原对象。

- 只在两帧内出现至少 96 张符合条件的新贴图，且清理后集中进行索引绘制时开始收集。首次建副本前先观察 16 张不同的完整贴图。连续装入时，已有的同规格空位可以在下一次重画之前填入新内容。
- 只处理完整上传的普通二维托管贴图，包括 DXT1、DXT3、DXT5、A8R8G8B8 和 X8R8G8B8。每一级都从原对象读取，按行复制到系统内存，再通过 [UpdateTexture](https://learn.microsoft.com/en-us/windows/win32/api/d3d9/nf-d3d9-idirect3ddevice9-updatetexture) 写入当前设备。旧空位按宽、高、格式和级数匹配，必须先重填全部内容。修改贴图、局部更新、改变细节级别、显式预加载等都会使相应副本失效。应用状态块时清除跟踪的绑定。
- 副本仅适用于可唯一识别且有至少 6 GiB 专用显存的硬件适配器。通过 [DXGI 查询当前进程本地显存预算](https://learn.microsoft.com/en-us/windows/win32/api/dxgi1_4/nf-dxgi1_4-idxgiadapter3-queryvideomemoryinfo)，要求预算至少 5 GiB、余量至少 1,536 MiB、可用物理内存和提交余量各至少 2 GiB。数据缺失即跳过。副本数据总量上限取 2 GiB、预算四分之一、余量扣除 1,280 MiB 后的最小值。临时中转贴图另限 96 MiB。
- 未再利用的空位最多保留约 240 帧或 20 秒，在后续提交画面时检查。显存收紧时优先清空空位，必要时释放全部副本并暂停创建。设备重置和进程退出也会释放副本。游戏自身创建纹理、缓冲或表面时若内存不足，且没有生成对象，会在回收副本后重试一次。
- 首关以预加载为主。连续清理停止后，若有大量可预热资源，加载画面在一次成功查询后又出现空隙，就在设备线程分批调用 [PreLoad](https://learn.microsoft.com/en-us/windows/win32/api/d3d9/nf-d3d9-idirect3dresource9-preload)。每次只做一个资源，随后检查新命令和退出信号。每段最多准备 32 MiB，到 5 毫秒后停止发起新调用。单次驱动调用可能超过这个时间。恢复正常绘制后使用更小的日常预算。

### 首次出现血条和队友信息

首个场景绘制完成后，测试路线还会关闭游戏确认界面并开始转向。将这两个操作拆开后，较长的停顿跟着关闭界面的时机移动。游戏内的界面统计显示，此时首次出现本地玩家、队友和血量面板。游戏内置计时也记录到界面绘制耗时上升。不同统计范围的峰值不能累加。正式程序不发送测试用的 `gameui_hide`，也不替玩家确认、隐藏 HUD 或减少绘制。

开发诊断需要同时启用 `-desk-frames -desk-replay -desk-activity`。在逐帧文件中，`send_us` 和 `host_start_us` 分别从上次提交画面结束计到首次发出一批命令、渲染器开始接收该帧的工作。`rects` 统计带明确矩形的二维贴图或表面锁定，可能覆盖整级。另记首末时刻、锁定过程的累计耗时和字节数。计时可能互相包含。常规启动不生成逐帧文件。

### 九关对照 · 2026-12-31

本机 RTX 4080 Laptop GPU，2560 × 1440，帧率上限 60。使用非 VAC 本地单机、原有 43 个 MOD，关闭高清纹理按需加载。菜单核对全部 43 个包，每关挂载 41 个通用包和当前战役包，各关合并覆盖全部 43 个包。暂停导演和机器人，按同一脚本走九关、365 个动作标记，最后回首图只核对挂载。每个设置各取一局完整结果。0.15.3 取自上轮同机同路线，重新核对了两个渲染组件的文件摘要。

| 版本与设置 | 重画合计 (s) | 其中等待渲染器 (s) | 重画 ≥100 ms | 八次完整间隔 (s) | 首个场景 (ms) | 首次界面 (ms) | 动作 P99 (ms) | 动作最慢 (ms) |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 0.15.3 D3D9，开启预热 | 6.527 | 5.428 | 16/16 | 165.05 | 339.0 | 61.5 | 21.93 | 61.5 |
| 0.15.4 D3D9，开启预热 | 1.510 | 0.411 | 3/16 | 158.56 | 203.1 | 63.7 | 21.90 | 124.2 |
| 0.15.4 Vulkan | 1.159 | 0.109 | 3/16 | 155.76 | 161.7 | 63.1 | 20.94 | 63.1 |

- 每次换图的集中装入帧按提交批次最多定位。此帧之后到下关开始操作前有两帧伴随资源清理，表中的重画耗时是这 16 帧的总和。两版均开启预热时，重画耗时缩短 76.9%，其中以查询结束的往返等待从 5.025 秒降至 0.065 秒。八次完整间隔从 165.05 秒降至 158.56 秒，约缩短 3.9%，包含脚本等待和跨战役的菜单时间。
- 另取每次换图第二次重画之后的 60 帧，共 480 帧。D3D9 两版分别用时 10.721、10.949 秒，其中等渲染器 1.637、2.637 秒，达到 100 毫秒的帧为 15、16 个。合计 16 帧重画与后续 480 帧，时长从 17.248 秒降到 12.459 秒。第五关加载中另有一帧 508 毫秒，仍未解决。
- 第 2 至第 4 关仍各有一帧需要 244–273 毫秒。每帧新建 1,042–1,064 个资源，上传约 42–44 MiB。观测到游戏进程在这些帧内的读取计数增加约 82–87 MiB，包含可能命中系统缓存的读取。单独等待渲染器的部分为 50–58 毫秒。另比较进入第二关时靠后的一轮集中读取，原生 D3D9、外置 D3D9 和 Vulkan 的游戏进程计数增量分别约 220.5、221.5 和 224.0 MiB。这些采样区间覆盖多帧，无法区分物理磁盘读取和系统缓存命中。
- 首个场景用首关最后一次重画后第 96 至 364 帧中渲染器用时最长的帧定位。装入开始到该帧结束，预热两版用时 6.325 和 6.208 秒。首次界面取首个转向标记后 600 毫秒内最慢的一帧。新版预热该帧为 63.699 毫秒，第一批命令发出前已过 42.591 毫秒，全帧等待渲染器 2.782 毫秒。相同位置的 Vulkan 帧为 63.134 毫秒，首次提交前 43.034 毫秒，等待渲染器 1.923 毫秒。另用旧版渲染器拆开关界面和转向，先后相隔约 13 秒，各看 700 毫秒。先关界面时两者最慢帧分别为 59.2 和 19.9 毫秒，先转向时分别为 46.8 和 22.8 毫秒。**首关这一次停顿仍在。**
- 原生 D3D9 和外置 D3D9 另做了同一首关的游戏内计时对照，游戏内 HUD 绘制（`VGui_DrawHud`）峰值分别为 22.34 和 22.19 毫秒。两次各执行一轮，使用相同的首关脚本和 MOD。原生组没有加载 Desk 渲染器，内置计时仅覆盖局部工作，不能将它和 63.7 毫秒整帧直接比较。
- 另一次只改 HUD 显示时机的首关对照中，正常显示时最慢 58.1 毫秒。推迟显示约两秒后，关闭确认框时最慢 35.5 毫秒，恢复 HUD 时又有一帧 40.8 毫秒。全段达到 25 毫秒的帧从 1 个增加到 4 个。这会让玩家暂时看不到血量与队友信息，成品保留原显示时机。
- 动作段从每关首次转向标记到最后一次标记之前，只统计前台帧。新版预热有一帧 124.2 毫秒出现在第五关第 46 号转向标记之后，其中等待渲染器 1.47 毫秒。两条线程的采样周期计数有约 79 毫秒未增长，具体原因未确认。不能据此保证实际游玩不再卡顿。
- 正式统计以完整九关为单位。独立复跑的前 3 次换图中，旧版开预热两局六帧合计 2.742 和 2.787 秒，新版关预热 2.534 秒，新版开预热 0.940 秒。另一次同版开关对照中，前五次换图重画由 4.598 降至 1.164 秒，首景由 339.8 降至 203.1 毫秒，界面慢帧为 64.3 和 63.7 毫秒。额外局次后来遇到处理器读数持续降至约 22%，仅对照降速前路线完整的部分。
- 重画副本在本局记录到 31,355 次清理后的复用，估算数据峰值 1,888 MiB。旧版和新版预热的渲染进程专用显存采样峰值分别是 2,293 和 2,342 MiB，进程专用内存采样峰值分别是 4,669 和 4,793 MiB。采样约每秒一次，可能漏掉瞬间峰值。副本数据与显存采样有重叠。

另在独立测试中，预热关闭、开启以及 Vulkan 各读回 2,352 个颜色样本。五种格式、四个层级、局部更新、状态块和重置检查均通过。九关实机测试没有逐帧核对画面，也未测试多人联机。

### English guide to redraws in 0.15.4

If map changes hitch, choose **64-bit D3D9**, turn off **HD textures on demand** and select **Scene warmup** when you launch. It is off by default and lasts one session. Hover over the status during play to see the estimated peak size of texture copies. After an eviction, a texture only counts once when drawn again. Vulkan and stock rendering keep their existing behavior.

The renderer uses short idle gaps to prepare the opening scene. For repeated draws after a map change, it can keep a second copy of selected static textures on the current device. It reads every mip level, checks the actual texture binding, draws and restores the original binding. Writes invalidate the copy. Recycling an allocation always replaces the old image first.

Copies require a unique hardware adapter with at least 6 GiB of dedicated video memory and a reliable local budget of at least 5 GiB. The renderer limits image data to the smallest of 2 GiB, a quarter of the budget and the available headroom minus 1,280 MiB. Temporary staging images have a separate 96 MiB limit. Low memory, a failed device or a reset can release the copies. Leave Scene warmup off on the next launch to revert.

### Local measurements · 2026-12-31

One complete non-VAC single-player run per setting on an RTX 4080 Laptop GPU, 2560 × 1440 at a 60 FPS cap. The menu listed 43 mods. Each map mounted 41 common packages and its own campaign. The same nine-map route had 365 action markers, with bot AI and the director stopped. The 0.15.3 warmup run came from the preceding round on this machine. The client and host binaries matched by SHA-256.

| Version and setting | Redraws (s) | Renderer wait in redraws (s) | Redraws ≥100 ms | Eight full gaps (s) | Opening scene (ms) | First HUD (ms) | Action P99 (ms) | Worst action (ms) |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 0.15.3 D3D9, warmup on | 6.527 | 5.428 | 16/16 | 165.05 | 339.0 | 61.5 | 21.93 | 61.5 |
| 0.15.4 D3D9, warmup on | 1.510 | 0.411 | 3/16 | 158.56 | 203.1 | 63.7 | 21.90 | 124.2 |
| 0.15.4 Vulkan | 1.159 | 0.109 | 3/16 | 155.76 | 161.7 | 63.1 | 20.94 | 63.1 |

Each map change had two frames with managed-resource evictions after the main load. With warmup enabled in both builds, those 16 frames took 76.9% less time. Total gaps between the last and first actions on successive maps fell by 3.9%, including scripted delays and menu time. Maps 2–4 still had one 244–273 ms redraw each. The renderer created over 1,000 resources in each of these frames. On map two the game process also showed a late burst of reads on native D3D9 and both external backends, about 220–224 MiB over multiple frames. These counters include reads served from system caches.

The 60 frames following each redraw pair took 10.721 s in total on the previous D3D9 build and 10.949 s in this preview. The number of frames at or above 100 ms in this sample rose from 15 to 16. Including the two redraws per map change, the 496 selected frames fell from 17.248 s to 12.459 s. A separate 508 ms frame remains while loading map five.

The opening scene frame was faster. The later HUD hitch measured 63.1 ms on Vulkan and 63.7 ms on D3D9. On D3D9, 42.6 ms elapsed before the first submitted batch. The game spent 2.8 ms waiting for the renderer over the whole frame. When the two actions were separated, the slow frame followed dismissal of the confirmation dialog. In a separate first-map test, the built-in VGui_DrawHud timer peaked at 22.34 ms on native D3D9 and 22.19 ms on the diagnostic D3D9 bridge. These are individual profiling scopes, one run each. Native D3D9 used no Desk renderer. Its full frame interval was not measured. A different 124.2 ms outlier occurred on map five. Its cause is unknown. The action statistics cover foreground frames between the first and last turn marker on each map.

In a separate HUD test, the longest frame was 58.1 ms with normal timing. Delaying the HUD by about two seconds split the hitch into 35.5 ms and 40.8 ms frames. The number of frames at or above 25 ms rose from one to four. The app keeps the original HUD timing.

A separate same-build comparison of the first five map changes measured 4.598 s without warmup and 1.164 s with warmup. The corresponding HUD frames were 64.3 and 63.7 ms. Extra runs that slowed to about 22% of nominal processor performance are excluded from full-route results. The redraw cache peaked at an estimated 1,888 MiB of image data. Separate tests read back 2,352 correct color samples per mode with warmup off, on and under Vulkan. The actual game runs had no frame-by-frame image comparison or multiplayer test.

<a id="scene-warmup-0153"></a>

## 0.15.3 · 首次转向与加载

**先照常启动。** 两个外置后端的加载优化都自动生效。如果在 64 位 D3D9 下第一次转进新房间会顿一下，再试场景预热。

1. 在「启动与渲染」选择「64 位 D3D9」，关闭「高清纹理按需加载」，启动时在确认窗口勾选「场景预热」。只影响本局。没有该选项时请先看后端和高清纹理设置。
2. 回到同一张地图，按相同路线首次转身，再重走一次。对比开启和关闭时，保持 MOD、分辨率、帧率上限和进图后的等待时间相同。两次都从重新启动的游戏开始。首次转身、已看过的方向和进图前几秒应分别观察。
3. 启动页会显示本局交给驱动的预热请求数，以及成功复用的着色器数量。前者不能保证资源已在显存中，后者也包括之前没有用来绘制过的对象。显存不足、画面刚恢复或下一批绘制已到时，会暂停或让出时间。某次驱动调用阻挡后续提交约 25 毫秒，或三次各约 8 毫秒，贴图和模型预热就会在本局停用。正在执行的单次调用仍可能超时。若开局反而更卡，下次保持不勾选即可。
4. 用「性能对比」核对设置。定时片段会跳过刚切回前台的准备时间。需要比较读取地图时的停顿时，也要查看整局记录。

**适用范围。** 游戏仍是 32 位。64 位渲染器能减少与游戏来回交接的开销，但引擎仍要载入地图、解压数据，首次出现的着色器仍可能需要驱动处理。外置渲染用于未开启 VAC 的服务器。要进入 VAC 保护的服务器，请先退出游戏，等管理器还原后从 Steam 正常启动。

### English guide to scene warmup in 0.15.3

Both external renderers use the new texture loading path automatically. If turning toward a new area for the first time causes a hitch, select **64-bit D3D9**, turn off **HD textures on demand**, then enable **Scene warmup** in the launch dialog. This opt-in setting lasts for one launch. The renderer uses short gaps to prepare static textures and geometry. It can also reuse recently released, byte-identical shaders on the same device. Reuse can save work across map changes, although brand-new materials can still stall on first draw. The driver may use extra memory.

Compare separate launches with the same maps, mods, graphics settings and frame cap. Try to enter each room after the same delay. Check the moments just before turning as well as the first turn. A second pass in the same session may already have the required resources in memory. Only use external rendering on servers without VAC protection. To join a VAC-secured server, exit the game, wait for Desk to restore the original files and start normally through Steam.

### 等待时间来自哪里

- 连续读取纹理时，游戏侧最多保留一个不超过 16 MiB 的空闲映射。可用虚拟地址空间不足、需要不同映射、提交画面或重置时放弃复用。新锁仍会看到原有内容。已锁定的资源不能借给另一次锁定。
- 获取普通托管纹理的第 0、1 级表面后，可以在同一次返回里附上后续级别。句柄分配、重复索引或资源所有权不满足要求时，继续逐级获取。完成预取不等于资源已经上屏。
- 密集小请求在满足条件时通过共享标志短暂交接，超时使用原来的事件等待。低于四个可用逻辑处理器、高清纹理按需加载和逐条调试时保留事件路径。不会跳过游戏要求的读回、查询、重置或清理。
- 场景预热在设备线程提交画面并回复之后，利用空隙调用 [PreLoad](https://learn.microsoft.com/en-us/windows/win32/api/d3d9/nf-d3d9-idirect3dresource9-preload)。预热的是通过检查的静态托管资源。预算随最近的空隙变化，约 2 毫秒后不再安排下一次调用。显存余量仅作[粗略估计](https://learn.microsoft.com/en-us/windows/win32/api/d3d9/nf-d3d9-idirect3ddevice9-getavailabletexturemem)。命令或退出信号到达后，优先处理这些信号。
- 游戏要求[清理托管显存](https://learn.microsoft.com/en-us/windows/win32/api/d3d9/nf-d3d9-idirect3ddevice9-evictmanagedresources)时仍会执行。恢复预热至少需要八次画面提交，且最近三帧各有足够的绘制。如果游戏在同一帧立即重画大量贴图，就没有空隙可以利用。帧末交给显示系统的时间也可能很长。
- 以下两条记录的是 0.15.3 版的时限与支持范围。当前开发版的变化见[换图后首次绘制](#warm-programs)。
- 启用「场景预热」后，同一个 D3D9 设备可以短暂保留游戏刚释放、已解绑的顶点和像素着色器。只有不超过 8 KiB 的 Shader Model 3 程序可参与。重建时逐字节核对，优先取回曾经绑定的对象。每次取回都从暂存列表移除，不合并仍在使用的实例。出现状态块操作会清空暂存，此后只允许保留从未绑定过的对象。
- 每台设备最多保留 1,536 个闲置对象。活跃与闲置对象用于比较的字节码合计不超过 8 MiB，驱动内存另计。超过 240 次呈现或约 45 秒的条目不能再取用，呈现时分批清理。设备重置、呈现失败、切换软件顶点处理或退出时清空。内存压力过高时暂时退让。新着色器创建因内存不足失败时，若有暂存条目，释放后仅重试一次。整个过程不向磁盘写入着色器。

### 开发验证

独立的 DXVK 3.2.1 检查中，同一段顶点着色器代码先查长度得到 452 字节，再取内容可以逐字节对上。直接传进 65,536 字节的缓冲区时，返回的长度仍是 65,536。像素着色器也有相同现象。外置渲染器现在按 [GetFunction](https://learn.microsoft.com/en-us/windows/win32/api/d3d9/nf-d3d9-idirect3dvertexshader9-getfunction) 和 [GetDeclaration](https://learn.microsoft.com/en-us/windows/win32/api/d3d9/nf-d3d9-idirect3dvertexdeclaration9-getdeclaration) 的两步读法，先查长度再取内容。两步都在渲染器内部完成。探针检查返回值、实际内容、容量不足与尾部空余区域。这项修正针对返回值的准确性，没有把它当作卡顿原因。

日常启动不写逐帧表。隔离探针同时传入三个标志 `-desk-frames -desk-replay -desk-activity` 才记录扩展表。逐帧的 `wait_us` 是提交线程等待，包含进程调度和驱动执行。`host_present_us` 是设备线程在画面提交函数内的时间。两者会重叠。`resource_wait_us` 与 `evict_wait_us` 按一批命令最后一条同步调用分类，可能包含此前排队的工作。`hint_us` 是预热占用的时间，`overlap_us` 是预热结束晚于下一批提交的时间。上述各项不能相加作为总卡顿时间。

### 九关实测 · 2026-12-31

**同一版 D3D9，预热开关能改变什么？** 交付组件用同一套 43 个 MOD、2560 × 1440、60 FPS 上限，在三个训练场变体各测一次首次转到 270°。按每关的最大渲染等待取中位数，关闭时为 50.05 毫秒，开启后为 9.85 毫秒。第一个变体仍有一帧约 42 毫秒。另一次未完局在处理器降速前走完相同的前四关，开启时的中位数为 7.94 毫秒。

| 训练场 | 关闭时的等待 | 开启时的等待 | 关闭时最长帧 | 开启时最长帧 |
|---|---:|---:|---:|---:|
| tumtara_l4d1 | 47.05 ms | 21.62 ms | 68.77 ms | 42.47 ms |
| tumtara_legacy | 51.06 ms | 9.85 ms | 71.33 ms | 27.76 ms |
| tumtara_l4d1_legacy | 50.05 ms | 1.42 ms | 71.56 ms | 21.22 ms |

表中两项指标的窗口都从动作标记前 120 毫秒开始，一直取到下一次动作标记，以免遗漏比标记更早出现的慢帧。前四关动作段 P99 分别为 20.859 和 20.865 毫秒。这次改善集中在个别首次转向。单独预热纹理和模型的中间版仍等了 53.21 毫秒。

**装入和游玩分开看。** 下表每行是一局完整路线。对每关取动作前提交批次最多的一帧，九帧合计衡量集中装入。八次换图从前一关最后动作到下一关第一个动作，含脚本等待，不能与九个装入帧的合计相加。P99 和超过 50 毫秒的帧数只统计前台动作段。

| 外置渲染 | 集中装入合计 | 其中等待 | 游戏线程 CPU 采样 | 八次换图间隔合计 | 动作 P99 | 超过 50 ms |
|---|---:|---:|---:|---:|---:|---:|
| 0.15.2 D3D9 | 28.99 s | 15.76 s | 13.67 s | 182.48 s | 22.64 ms | 8 |
| 0.15.3 D3D9 开预热 | 20.37 s | 11.01 s | 9.66 s | 165.05 s | 21.89 ms | 1 |
| 0.15.2 Vulkan | 21.58 s | 9.22 s | 12.53 s | 165.87 s | 20.92 ms | 1 |
| 0.15.3 Vulkan | 14.51 s | 5.63 s | 9.03 s | 154.36 s | 21.07 ms | 1 |

旧版 D3D9 第五关的集中装入帧跨过一次前后台切换。两边同时剔除该关，剩余八个装入帧合计仍从 24.79 降到 17.34 秒，主线程 CPU 采样从 11.66 降到 8.20 秒。采样仅包含帧内同时读到的首末计数，不能与渲染等待直接相加。

**保持默认设置时，进图还会快吗？** 取三局都完整跑过的前四关，四个集中装入帧均在前台。0.15.2 D3D9 合计 12.38 秒，0.15.3 关闭预热时为 9.56 秒，开启时为 8.70 秒。装入路径的改动不要求开启预热。未随机化游戏运行顺序，不能把两个新版结果之间的差距完全归给开关。

从上关动作结束到下一关开始，把八次换图中所有达到 100 毫秒的帧都计入，D3D9 从 183 帧降到 132 帧，这些帧合计从 74.45 秒降至 57.76 秒。Vulkan 从 137 帧降到 118 帧，合计从 56.24 秒降到 46.96 秒。Vulkan 在集中装入结束之后的这部分长帧合计反而从 2.81 秒升到 3.25 秒。不同阶段的变化方向并不一致。

**还会卡在哪里？**

- 换图中，集中装入结束后到首个动作前，D3D9 预热版每次换图仍有两帧等待图形查询超过 100 毫秒，16 帧累计等了 5.03 秒。独立计时版的 8 个例子里，每帧回收托管资源约 2 毫秒，随后有 1,621 至 2,345 次绘制，绘制调用合计 282 至 462 毫秒。游戏要求的回收和查询仍会执行。两局 Vulkan 在相同阶段没有这种长等待，其他阶段仍会卡顿。
- 首关开局约 0.28 秒后，两个后端都有约 62 毫秒的慢帧，其中等待渲染不到 4 毫秒。追加短测将设置人物位置推后约两秒，慢帧仍出现在开局。尚未确认具体游戏函数。
- 每种完整配置只跑了一局。使用 RTX 4080 Laptop，40 个工坊包和 3 个手动包。每关核对 41 个公共包加当前地图包，九关合并覆盖 43 个。未开启高清纹理按需加载，导演和队友暂停，按固定路线测试。处理器降速导致未跑完的两局仅用于局部诊断。未专门清除缓存，不外推到联机、尸潮或其他硬件。

### Results on the local test machine

On the same 0.15.3 D3D9 build, median peak wait on the first 270° turn in three test rooms fell from 50.05 to 9.85 ms with scene warmup. The first four maps had nearly identical P99 frame times with warmup off and on. Across nine selected load frames, D3D9 took 28.99 s in the local 0.15.2 build and 20.37 s in 0.15.3 with warmup. Vulkan went from 21.58 to 14.51 s. Those sums cover just one busy frame per map. Each complete configuration ran once with 43 mods at a 60 FPS cap. D3D9 still paused during bulk redraws. Both backends had a separate hitch shortly after the first map started.

With D3D9 warmup off, the first four selected load frames took 9.56 s in this preview, compared with 12.38 s before. The loading changes apply automatically. For fresh materials the first draw can still be expensive. If a driver call delays later frames, leave Scene warmup off on the next launch. One Vulkan run in the separate 36-run turn simulation missed the process exit deadline after the renderer had finished writing its log. Both full Vulkan game runs confirmed clean exits.

### 本地隔离实验 · 2026-12-31

这组测试在 RTX 4080 Laptop GPU 上运行。独立的 32 位测试程序调用实际外置渲染器，画面为 2560 × 1440、8 倍多重采样。取 43 个包中 2,482 条纹理头信息，展开动画帧后生成 2,011 张纯色贴图和 494 个立方体纹理。没有加载真实关卡。主要场景按 60 FPS 节奏运行，交替次序、每组设置各三轮。

新模型场景中，两段纹理创建和填充合计约 1.69 GiB。D3D9 默认路径在 0.15.2 和 0.15.3 分别用了 1,841 和 612 毫秒，Vulkan 分别用了 1,551 和 380 毫秒。按整个装入帧统计提交线程等待，D3D9 从 1,367 降至 673 毫秒，Vulkan 从 1,032 降至 372 毫秒。读盘、引擎解析、模型处理和后续重画另计。下表对比在 0.15.3 同一外置 D3D9 后端关闭与开启场景预热的结果。

| 场景 | 首次绘制等待中位数 | 观察段最长帧间隔 | 超过 33.33 毫秒的帧数 |
|---|---:|---:|---:|
| 旧贴图已重画，首次使用新模型 | 6.57 → 0.60 ms | 42.05 → 20.52 ms | 2 → 0 |
| 首次使用新贴图 | 16.33 → 0.80 ms | 46.88 → 47.12 ms | 36 → 1 |
| 清理后首次使用旧贴图和新模型 | 24.51 → 0.92 ms | 60.19 → 25.75 ms | 75 → 0 |

每轮约四秒准备期后分 26 组首次绘制。首次等待先取组中位数，再取三轮中位数。每格长帧统计覆盖 2,433 个帧间隔，包含准备期、重复绘制和间隔帧，排除集中加载、强制重画和专用的逐组像素校验帧。新贴图场景中，单次预热与下一批指令最多重叠 14.99 毫秒，清理后重载时最多重叠 9.24 毫秒。驱动已经开始的一次调用无法中途打断。只给新贴图留约 0.8 秒准备的单轮试验中，开预热时最长帧为 37.01 毫秒。

**关闭逐帧记录后的表现。** 在测试端测量从开始绘制到提交返回的时间。连续创建同样的 15 个着色器、释放、再创建，做了 12 轮。释放前已经绘制时，预热关和开的首次提交时间中位数分别为 45.44 和 2.86 毫秒。释放前从未绘制时，分别为 50.34 和 42.35 毫秒。这个开关同时影响纹理、模型预热和着色器复用。测试端计时包含自己的调用开销。

关闭逐帧记录后，新模型场景的两段纹理装入时间中位数在 D3D9 下从 1,826 毫秒降到 620 毫秒，在 Vulkan 下从 1,545 毫秒降到 369 毫秒。这里只改版本，两边都保持默认的关闭预热状态。

主对照共 75 轮，核对了 64,317 次画面提交和 1,950 组画面，75 轮正常退出。单独关闭逐帧记录的 33 轮资源装入和转向测试中，33 轮正常退出。另外 36 轮视角复现中，交付版 Vulkan 有一轮在写完记录后未按时退出。早期开发版和独立的间歇装入实验也出现过这种情况。两局 Vulkan 实机测试均正常退出。退出状态与绘制正确性分开记录。不能保证所有机器都能按时结束。

**为什么不直接把所有资源重载一遍？** 独立 64 位程序直接调用系统 D3D9 时，重复绘制相同资源耗时中位数为 2.63 毫秒。清理托管显存后立即重画耗时 383.50 毫秒，其中清理操作本身约 2.11 毫秒。先整批预热再画合计 394.41 毫秒。集中预热仍要支付这次开销。场景预热仅在出现合适的间隙时分批准备，保留游戏要求的清理和查询。

<a id="frame-capture-0152"></a>

## 0.15.2 · 减少游戏等渲染的时间

**起步建议**　在下列测试机上，先试 64 位 Vulkan，启动确认中选 60 FPS。没有可用的组件包时，先用 64 位 D3D9。帧率上限默认跟随游戏，只用于本次启动，不改 Steam 启动项。尸潮脚本沿用固定的 120 FPS 上限。实际帧率还会受游戏、驱动及其他限制影响。

1. 进图后找一段能重复的走位或转身。在「启动与渲染」选定时 30 或 60 秒，点「开始采样」后切回游戏。请让管理器保持开启。
2. 回到前台后，等待至少 5 秒且读到新帧才计时。切窗或长时间缺少焦点记录时会暂停，回到游戏后再等至少 5 秒，然后接着计时。复测转身时，请等计时开始再转身。准备期可能错过刚进图的停顿。定期检查窗口可能漏掉极短的切换。菜单、读图、暂停期间游戏仍可能在前台。
3. 保存后点「查看片段」。即使退出时多了一条整局记录，这个入口仍会选中刚测的片段。要对比两次游玩，用「诊断工具 → 性能对比 → 只看前台片段」。手动片段会计入切窗时间。先核对场景、MOD、分辨率和上限，再看超过 33.33 ms 的慢帧占比和数量。旧记录不确定的上限显示为横线。
4. 如果持续掉帧时系统报告的处理器性能也持续偏低，启动本局的管理器会给出提示。该提示来自整机计数器和游戏帧率。它无法判断散热、供电或单帧卡顿的具体原因，不会自动更改系统设置。

### 60 FPS 前台对照

下表比较 v0.15.1 和 0.15.2 的渲染组件。实际顺序是旧 D3D9、新 Vulkan、新 D3D9、旧 Vulkan。每组一局九关，四张训练场加五张战役图。2560 × 1440、8× MSAA、RTX 4080 Laptop，关闭按需纹理和尸潮，暂停导演与队友 AI。每局在菜单核对 40 个工坊包和 3 个本地包。进图后是 41 个公共包和当前战役的一个地图包，两套地图的主包轮换。

| 64 位后端 | 版本 | 完整前台帧间隔 | 每帧同步等待 | P99 | P99.9 | 最长 | 超过 50 ms |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| D3D9 | 0.15.1 | 14,138 | 1.575 ms | 22.605 ms | 37.706 ms | 74.812 ms | 10 |
| D3D9 | 0.15.2 预览 | 14,136 | 1.060 ms | 22.311 ms | 38.550 ms | 80.598 ms | 7 |
| Vulkan | 0.15.1 | 14,153 | 0.817 ms | 21.059 ms | 26.871 ms | 64.921 ms | 1 |
| Vulkan | 0.15.2 预览 | 14,150 | 0.391 ms | 20.790 ms | 27.859 ms | 75.335 ms | 1 |

两种后端的平均等待均缩短，P99.9 和最大帧间隔均增大。四组 56,577 个完整前台间隔都在 100 ms 以内。加入每局 9 个跨采样起点的间隔后，旧 D3D9 多出一次 217.779 ms，其中同步等待 8.901 ms。启动、菜单和切图另计。每组只有一次实测，缓存状态和运行顺序可能影响结果。不要据此推断 120 FPS、战斗场景或其他电脑的表现。

### 命令提交与诊断

- 游戏仍以 32 位运行。两种后端共用同一条 D3D9 命令通道，协议版本 10。2 MiB 命令区可以交替使用两个 1 MiB 区段。累积 96 次常规绘制后，可将已写好的部分交给渲染进程。若上次尚未结束，游戏可继续写入另一区段，每增加 24 次绘制再查一次状态，避免循环空等。没有在途命令时，大块上传仍可使用完整命令区。
- 每个设备至多有一批已提交命令等待确认。命令保序，回读、查询、提交画面与 Reset 仍有同步点。一次提交拆成多批后，每帧批次数可能增加。评估时请结合等待时间和实际帧间隔。
- 仅供独立测试程序使用的 `-desk-frames` 保留原有 8 列。额外启用 `-desk-replay` 可记录提前提交批数、等待、渲染端时间、呈现时间、可重叠时间、查询等待、EVENT 读取及未就绪次数。游戏侧计时包含发出与收回批次的开销，未包含每次非阻塞轮询的开销。渲染端时间包含驱动和调度。两端时间可能重叠，不能相加或直接当作 GPU 时间。日常启动不生成逐帧文件。

<a id="capture-en-0152"></a>

### English · comparing clips in 0.15.2

Both 64-bit backends now start replaying part of a frame while the 32-bit game records later commands. On the test laptop, try Vulkan with a 60 FPS launch cap, or D3D9 without the optional DXVK package. The cap defaults to the game's setting and only applies to this launch. Use external rendering only on servers without VAC. Exit the game and verify that the original files are restored before using Steam to join a VAC-protected server.

To measure gameplay, start a timed capture on a repeatable route and switch back to the game. Recording waits for at least five seconds of fresh foreground data and pauses when you switch away. Keep Desk open. **View clip** opens the saved clip even after a full session is added. In **Tools → Compare runs**, use **Focused clips** to exclude manual captures and full sessions. Compare the same scene, mods, settings and cap. The four runs in the table above showed less average waiting on both backends. Both the worst interval and P99.9 increased. These capped runs do not establish a fix for every hitch.

## 退出与恢复

- 游戏运行期间，请保持管理器的数据目录和游戏文件原样。等本局退出并显示还原完成，再启动下一局、更新、验证游戏文件或改动 MOD。
- 独立渲染会临时使用游戏的 `bin\dxvk_d3d9.dll` 路径，原件保存在 `bin\DeskRender\original.bin`。保留整个恢复目录。
- 若断电或意外中断，请完全退出游戏，用原 Windows 用户打开同版管理器，进入「启动与渲染 → 还原原版组件」。
- 如果提示指纹不符或文件冲突，保留原件、备份和提示信息。先核对其他管理器或游戏更新造成的改动。不要清空 `bin` 或盲目覆盖文件。Steam 验证可能保留额外文件。
- 统计写入不完整时，管理器优先还原文件。可在「稳定性记录」查看已采集部分。检查两个目录的可写权限与剩余空间后再复测。
- **v0.15.1** 如提示「尸潮脚本准备失败」，退出游戏并等原版组件还原，在「稳定性记录」核对是「脚本安装失败」还是「脚本锁定失败」。检查目录写入权限和文件占用后再试。准备失败的场次不参与性能对比。

## 游戏地址占用对照

这是 **v0.12.0 的历史测试**。在「黑色狂欢节 · 高速公路」挂载同一套 43 个包，依次将尸潮预算调到 260、520、780。各局实际同时存活峰值略有不同。游戏进程的地址占用峰值越低、最大连续空闲区的最低值越高，越有利于后续分配大块内存。

| 本地方式 | 同时存活峰值 | 游戏地址占用峰值 | 最大连续空闲区低点 |
| --- | ---: | ---: | ---: |
| 原版 D3D9 | 763 | 3,046.3 MiB | 982.2 MiB |
| 原版 D3D9 复测 | 775 | 3,047.4 MiB | 988.3 MiB |
| 外置 64 位 D3D9 | 778 | 1,377.9 MiB | 1,760.2 MiB |
| 外置 64 位 Vulkan | 776 | 1,390.3 MiB | 1,775.7 MiB |

这里只统计 **32 位游戏进程**。外置进程自身也会消耗内存，表中差值不能用来估计整机内存或显存节省量。不同地图和模组的结果会有差异，这组数据也无法预测帧率或保证不再崩溃。

## 一次九关对照

下面是 v0.14.3 的一组前台实测，供选择测试起点。两种后端各跑一局，先 Vulkan 后 D3D9。测试机为 Ryzen 9 7945HX 和 RTX 4080 Laptop，使用 2560 × 1440、8 倍抗锯齿、120 FPS 上限。两局使用同一组 43 个模组包，经过训练场四个变体和五个战役关卡。

| 前台补测 | 场景内帧间隔 | P99 | 最长 | 超过 50 ms | 超过 100 ms |
| --- | ---: | ---: | ---: | ---: | ---: |
| 64 位 D3D9 | 26,967 | 17.44 ms | 133.27 ms | 11 | 1 |
| 64 位 Vulkan | 27,935 | 14.75 ms | 46.49 ms | 0 | 0 |

P99 表示约 99% 的帧间隔不超过该值。两局按固定路线移动和转向，关闭声音、高清按需和大尸潮增强，暂停导演与队友 AI。表格保留全部 54,902 个场景内间隔，排除菜单、加载和换图。其中 54,858 个有完整前台采样，另 44 个覆盖不足。D3D9 最长帧与脚本性能告警重叠，无法确定具体等待对象。

另外四局允许窗口自然切换，出现过 11 次超过 100 ms 的间隔，均在后台观测到。前后台样本时长不同，不能据此认定后台状态是原因。这些结果无法预测其他电脑、复杂战斗或不同 MOD 组合的表现。请用「诊断工具 → 性能对比」在自己的场景下复测。
