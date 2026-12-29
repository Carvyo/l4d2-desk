# L4D2 Desk · 64-bit external rendering and mod management

[中文主页](../README.md) · [Download for Windows x64](https://github.com/Carvyo/l4d2-desk/releases/download/v0.14.3/L4D2Desk-0.14.3-win-x64.zip) · [Checksums and source](https://github.com/Carvyo/l4d2-desk/releases/tag/v0.14.3)

High-resolution textures can crowd the address space of **Left 4 Dead 2**. L4D2 Desk moves some graphics resources and drawing into a **separate 64-bit process**. The Steam game and its logic stay 32-bit.

![The 32-bit game submits draw calls to a separate 64-bit D3D9 or Vulkan renderer](Images%20界面/renderer.svg)

**D3D9 is built in. Vulkan uses an optional DXVK package.** [Compare launch modes and see test results](RENDERING.md).

> **Use external rendering only on servers with VAC disabled.** Before joining a VAC-protected server, exit the game to stop external rendering, wait for the original files to be restored, then launch the game normally through Steam.

You can also use the manager on its own to browse campaigns inside VPKs, check SourceMod dependencies and roll back supported file changes. The v0.14.3 interface is in Simplified Chinese.

![Campaign browser with generated sample maps](Images%20界面/campaigns.png)

## Get started

1. Install .NET Framework 4.8 or a compatible version on 64-bit Windows. Download the **win-x64** archive and extract it into a writable folder outside your game installation. The executable is unsigned. Compare the archive's SHA-256 with `SHA256SUMS.txt` on the release page.
2. Run `L4D2Desk.exe`. Check the path in the top right. It should be the folder containing `left4dead2.exe`. Wait for Steam to finish syncing and press **F5**.
3. Use **玩法预设** to save a preset of supported switches and settings. Keep separate backups of important files. Exit the game, dedicated server and JSGME before applying changes.
4. Read the change preview before confirming. Keep the adjacent `L4D2Desk-Data` folder, which holds local history, presets and backups. To undo an operation, open **备份与撤销**.

| In the app | What to do |
| --- | --- |
| 内容库 | Search local add-ons and Workshop content. Use 批量管理 for multiple selections. |
| 地图战役 | Select a campaign, pick a chapter and click 复制命令 to copy its map command. |
| 插件安装 | Choose your local JS-MODS library or a single SMX. Review required components and versions. No third-party plugin binaries are bundled or downloaded for you. |
| 更多管理 → 生成文件 | Record a baseline and inspect file changes after a session. Path matching cannot identify every writer. |
| 更多管理 → 管理员 | Select a local Steam account or enter an ID manually. Confirm permissions separately. |
| 备份与撤销 | Review backups and undo supported changes in order. |

Disabling a Workshop item preserves its files. Uninstalling a local copy does not cancel a subscription. To keep Steam from downloading it again, unsubscribe on the Workshop page.

## Launch options

All three modes under 启动与渲染 run in a window with `-insecure`. Steam 启动 in the lower left keeps your Steam launch options. Before joining a protected server, make sure those options do not include `-insecure`. Check the [Steam Subscriber Agreement](https://store.steampowered.com/subscriber_agreement/) and applicable game terms before use.

The game remains a 32-bit process. The optional D3D9 and Vulkan modes run a separate 64-bit renderer. Vulkan requires a supported driver and the original `dxvk-3.2.1.tar.gz` archive from [DXVK v3.2.1](https://github.com/doitsujin/dxvk/releases/tag/v3.2.1). Keep the archive intact.

Exit the game and wait for restoration before relaunching, updating or verifying files. If recovery was interrupted, keep all backups and open **启动与渲染 → 还原原版组件** under the same Windows account. Stop if the file checks fail. See the [Chinese rendering guide](RENDERING.md) for details and measurements.

## Build

Use PowerShell 7, the Windows .NET Framework WPF runtime, a .NET SDK with Roslyn, MSVC for x86 and x64, and the Windows SDK. Open a desktop session and run this from a clean checkout.

```powershell
pwsh -NoProfile -File ".\Source 源码\Build.ps1" -VerifyPortable
```

The portable checks use synthetic fixtures and require no game installation. The `Product` line points to the output folder. [Build details](BUILD.md) and [changes](../CHANGELOG.md) are available in Chinese.

Report problems in [Issues](https://github.com/Carvyo/l4d2-desk/issues/new/choose). Redact personal paths, account identifiers, credentials and admin data. Do not attach full logs or crash dumps.

Licensed under [GPL-3.0-only](../LICENSE). See [NOTICE.txt](../NOTICE.txt) for attribution and source availability. This independent project is unaffiliated with Valve. No game assets or DXVK binaries are included.
