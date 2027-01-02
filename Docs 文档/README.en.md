# L4D2 Desk · 64-bit external rendering and mod management

[中文主页](../README.md) · **[Download v0.16.1 for Windows x64 (English)](https://github.com/Carvyo/l4d2-desk/releases/download/v0.16.1/L4D2Desk-0.16.1-win-x64-en.zip)** · [中文 ZIP](https://github.com/Carvyo/l4d2-desk/releases/download/v0.16.1/L4D2Desk-0.16.1-win-x64.zip) · [Checksums and source](https://github.com/Carvyo/l4d2-desk/releases/tag/v0.16.1) · [User guide](../Source%20源码/Help.en.txt)

**[What’s new in v0.16.1](../CHANGELOG.md#v0161-en)** · Choose a map, then select **Play via Desk**. The game opens the map as soon as the Workshop list is ready. This works with the stock baseline and both 64-bit renderers, D3D9 and Vulkan. [Update from v0.16.0](#check-for-updates)

High-resolution textures can crowd the address space of **Left 4 Dead 2**. L4D2 Desk moves some graphics resources and drawing into a **separate 64-bit process**. The Steam game and its logic stay 32-bit.

![The 32-bit game submits draw calls to a separate 64-bit D3D9 or Vulkan renderer](Images%20界面/renderer.svg)

**D3D9 is built in. Vulkan uses an optional DXVK package.** [Compare launch modes and see past test results](#launch-options).

> **Use external rendering only on servers with VAC disabled.** Before joining a VAC-protected server, exit the game to stop external rendering, wait for the original files to be restored, then launch the game normally through Steam.

**Quick find** · After a scan, press **Ctrl + K** and type “horde controls”, “admin”, a chapter or a plugin. You can also paste a Workshop item link or a `map` command for a local lookup. Press Enter to open a result. For notes and paths inside packages, choose Search the entire library. Each sidebar section keeps your place in the current window.

**Map picker** · Click **Main menu → Choose map** in the lower left. Desk finds installed chapters under **Official**, **Imported** and **Workshop**. Search for a campaign, chapter, BSP filename or map ID. You can also click **Set launch map** in Campaigns. Use the arrow next to the play button to choose **Official Steam launch** or **Play via Desk**. Desk remembers the method for this game folder. Map choices last for the current window. Click play to start the game. [Check unavailable maps](RENDERING.md#map-launch-en)

**Still at the main menu?** Check the Workshop status in **Launch & render**. If Desk cannot confirm the list within 45 seconds, automatic map launch stops. Check your downloads and add-ons, then copy the map command from the picker and run it in the game console. **Official Steam launch** only passes launch options and keeps the previous wait when Workshop items are present.

In **Related files**, press **Ctrl + F** to search package paths. Hold Ctrl or Shift to select multiple rows, then press **Ctrl + C** to copy their paths. Use **Text view** to copy part of a name or include file sizes.

**Material lookup** · Desk checks your maps and add-ons before each 64-bit D3D9 or Vulkan launch. It creates temporary references to common infected materials and removes the pack on exit. Leave the option enabled or clear it for one run in the launch dialog. [How it works and how to recover](RENDERING.md#material-lookup)

**Crash diagnosis** · Open **Launch & render → Stability log**, select the affected run and choose **Copy diagnosis**. A matched game dump provides the exception type and any recognized module and offset. Otherwise, check the exit code and available renderer clues. For Steam launches, check **Game dump files**. [Reading and sharing a diagnosis](RENDERING.md#exit-diagnosis-en)

**Scene warmup** · Choose **64-bit D3D9**, turn off **HD textures on demand** and check **Scene warmup** in the launch dialog for one session. During a map change, Desk spreads old texture releases across frames and keeps eligible shaders for the new scene. The first HUD update and game-side loading can still hitch. [Setup and limits](RENDERING.md#warm-programs) · [Measured results](../CHANGELOG.md#results-0160-en)

You can also use the manager on its own to browse campaigns inside VPKs, check SourceMod dependencies and roll back supported file changes.

<picture>
  <source media="(prefers-color-scheme: light)" srcset="Images%20界面/map-picker-light-en.png">
  <img src="Images%20界面/map-picker-en.png" alt="Choose map with source filters, the Dark Carnival campaign and its Coaster chapter selected." width="100%">
</picture>

<sub>Open Main menu → Choose map in the sidebar. This example uses a test library. Your list depends on the files installed. [View the Campaigns page](Images%20界面/campaigns-en.png)</sub>

## Get started

Both portable ZIPs include the same bilingual app, `User Guide.txt` and `使用说明.txt`. The English ZIP adds a `Language.txt` file containing `en` to start in English. To switch languages, save your drafts and finish any active operation or rendering session. Click the language button in the lower left and confirm. The manager reopens and remembers your choice, which takes precedence over the package default.

1. Use 64-bit Windows with .NET Framework 4.8 or a compatible version and the Steam edition of Left 4 Dead 2. The executable is unsigned. Compare the ZIP's SHA-256 with `SHA256SUMS.txt` on the release page, then extract it into a writable folder outside the game installation.
2. Run `L4D2Desk.exe`. Check the path in the top right. If needed, drop the game folder or `left4dead2.exe` into the window, or paste the path to its `left4dead2` subfolder. Wait for Steam to finish syncing and press **F5**.
3. Open **Presets → Use current setup** to create a draft. Select **Include settings** if you also want to record recognized gameplay settings. Name the preset and click **Save preset**. Keep separate backups of important files.
4. Exit the game, dedicated server and JSGME. Review the file list in the preview before confirming any changes. Keep the `L4D2Desk-Data` folder next to the app. It holds local history, presets and backups. Press **F1** for help with the current page.

| In the app | What to do |
| --- | --- |
| Library | Search local add-ons and Workshop content. Use **Batch edit** to change multiple items together. |
| Campaigns | Choose a chapter and select **Set launch map** or **Copy command**. |
| Install plugins | Select a local plugin library, a package or a single SMX. Review required components and versions. |
| Import folder / Import | Select a folder or files, or drop them into the window. Review the detected contents before confirming. |
| More tools → Generated files | Record a baseline and inspect file changes after a session. Paths alone cannot identify every writer. |
| More tools → Admins | Select a local Steam account or enter an ID manually. Confirm permissions separately. |
| Backups & undo | Review backups and undo supported changes in order. |

Disabling a Workshop item preserves its files. Uninstalling a local copy does not cancel a subscription. To keep Steam from downloading it again, unsubscribe on the Workshop page.

### Common questions

| Situation | What to do |
| --- | --- |
| A campaign has multiple packages | Check the main map and its resources in **Campaigns**. When all parts are present and the switches are available, click **Enable set…**. Embedded VPKs stay inside their package. **Textures** protects recognized campaign resources. |
| A download includes `story_dir.vpk` and `story_000.vpk` | Keep the files together and select `story_dir.vpk`. Desk imports only the referenced volumes and gives the set one switch. The limit of 24 files per batch includes the index and its volumes. |
| An admin account lacks permissions or a menu | Check **My access**. Higher immunity grants no extra permissions. **Set owner** prepares a full-access draft that requires confirmation. For missing menus or commands, use **Review restore…** to check the components. Restoring them leaves permissions unchanged. |
| A setting cannot be saved | Values must meet both the plugin’s local limits and the built-in limits. Check **Diagnostics → Parameter limits** for conflicting ranges. |
| A backup or undo was interrupted | Keep the files, rescan and open the newest entry in **Backups & undo**. **Review cleanup** removes only an incomplete backup created before any game changes. **Preview recovery** lets you resume a rollback after verification. |

## Import a plugin pack

Open **Install plugins**. Keep your source on a local fixed drive outside the game folder. Preserve the package structure, for example `Downloads\Pack\JS-MODS\MyPlugin\left4dead2\addons\sourcemod`.

- **Folder** — Click **Select library… → Choose folder…** and select `Pack`, `JS-MODS`, `MyPlugin` or the package's `left4dead2` folder. If the manager finds more than one library, select the one you want.
- **Existing JSGME library** — Drop the `MODS` folder into Desk, or click **Choose file…** and select `JSGME.ini` or `JSGME.exe`. Desk locates and reads the library without running or replacing JSGME.
- **Copied path** — Click **Select library…**, paste a file or folder path and click **Scan source** or press **Enter**. If the manager suggests a source next to the app, check the path before continuing.
- **Archive or loose files** — Click **Choose file…** and select one unencrypted, single-volume ZIP or 7z archive. Direct 7z support depends on Windows. If it is unavailable, extract the archive first and select the folder or individual files. Import loose VPKs and SMX files in separate batches of up to 24 files each.

![Install plugins showing the dependencies for a sample plugin, including one to install alongside it](Images%20界面/plugins-en.png)

Click **Skipped** to see which packages were left out and why. Desk matches complete packages by path and SHA-256 to distinguish versions with identical layouts. A new package with just one eligible SMX can use the standalone dependency check. It may include `.sp` and `.inc` sources. Only the SMX is installed. Keep packages that require settings, translations or extensions intact.

Desk checks declared dependencies before you apply changes. Obtain plugins and their dependencies from trusted sources. Desk does not download them for you. Static checks can miss dynamic dependencies and cannot prove a plugin is safe or loaded in the game.

## Launch options

All three modes under **Launch & render** run in a window with `-insecure`. For your usual Steam launch, select **Main menu**, then use the arrow beside the play button to pick **Official Steam launch**. Before joining a protected server, make sure those options do not include `-insecure`. Check the [Steam Subscriber Agreement](https://store.steampowered.com/subscriber_agreement/) and applicable game terms before use.

Use **Stock baseline** to measure the 32-bit game's address space with your usual mods. Then try **64-bit D3D9** or **64-bit Vulkan** with the same map and settings. Vulkan requires a supported driver and the original `dxvk-3.2.1.tar.gz` archive from [DXVK v3.2.1](https://github.com/doitsujin/dxvk/releases/tag/v3.2.1). Keep the archive intact and click **Select package**.

**Comparing runs** · Match the map, mods and frame cap. Record a 30 or 60 second clip for each backend. Timed capture pauses outside the game and waits at least five seconds for fresh frames after you switch back. Use **View clip** to compare slow-frame counts and percentages. [How to compare](RENDERING.md#capture-en-0152)

Find **64-bit renderer + large hordes** at the top of **Presets**. Click **Select preset** to open **Launch & render**. Desk keeps Vulkan if selected, otherwise it picks 64-bit D3D9. The boost increases capacity. Open **Horde controls** to spawn more infected. Check **Remember** to keep the renderer, **Horde boost** and **HD textures on demand** for this game folder. Maps, spawn plans and tests are excluded.

![Compare modes in the manager, with the built-in 64-bit D3D9 renderer selected](Images%20界面/guide-en.png)

Exit the game and wait for restoration before relaunching, updating or verifying files. If recovery was interrupted, keep all backups and open **Launch & render → Restore originals** under the same Windows account. Stop if the file checks fail.

<details>
<summary><b>How much difference did the external renderer make in past tests?</b></summary>

- **Game address space · v0.12.0** — On *Dark Carnival · Highway* with 43 mod packages, peak address space usage in the 32-bit game was 3,046.3 and 3,047.4 MiB in two stock runs, 1,377.9 MiB with external D3D9 and 1,390.3 MiB with external Vulkan. The renderer uses its own memory. These numbers exclude that process and cannot measure total RAM or VRAM savings.
- **Frame times · v0.14.3** — In one nine-stage run per backend, the 99th percentile of in-scene frame intervals was 17.44 ms with external D3D9 and 14.75 ms with external Vulkan. The test used a Ryzen 9 7945HX and an RTX 4080 Laptop at 1440p with a 120 FPS cap. The Director and teammate AI were paused, so heavy combat can give different results.

See the [full test conditions and measurements in Chinese](RENDERING.md). Use **Tools → Compare runs** to compare your own results with the same map, mods and graphics settings.

</details>

## Check for updates

Click the **version number** in the lower left to check for the latest stable release on GitHub. In a narrow window, click the refresh icon there. You can turn off automatic checks in the same window. By default, the app checks in the background at startup, at most once every 24 hours. The check contacts only GitHub. The manager saves the setting, the time of the last attempt and the last version it found in `L4D2Desk-Data/updates.txt`.

When an update is available, click **Download ZIP** to get the package for your current interface language. The manager verifies its size and SHA-256. **It never installs updates automatically.** If a verifiable ZIP for your language is unavailable, click **View on GitHub** to see the release.

<a id="upgrade-0157"></a>
<a id="upgrade-0160"></a>
<a id="upgrade-0161"></a>

Before upgrading, exit the game, wait for restoration to finish and close the manager. Keep the old version and its entire `L4D2Desk-Data` folder, then extract the new version into a fresh writable folder. To migrate your data on this PC, copy the original `L4D2Desk-Data` folder beside the new executable before the first launch. Keep the original copy. Avoid merging two histories.

## Build

Use PowerShell 7, the Windows .NET Framework WPF runtime, a .NET SDK with Roslyn, MSVC for x86 and x64, and the Windows SDK. Close the game, dedicated server and JSGME before running the checks. Open a desktop session and run this from a clean checkout.

```powershell
pwsh -NoProfile -File ".\Source 源码\Build.ps1" -VerifyPortable
```

Add `-English` for the English-first portable folder. Both builds contain the same executable. The portable checks write to test folders only and require no game installation. The `Product` line points to the output folder. [Build details in Chinese](BUILD.md) · [Changes in English](../CHANGELOG.md#v0160-en)

Report problems in [Issues](https://github.com/Carvyo/l4d2-desk/issues/new/choose). Redact personal paths, account identifiers, credentials and admin data. Do not attach full logs or crash dumps.

Licensed under [GPL-3.0-only](../LICENSE). See [NOTICE.txt](../NOTICE.txt) for attribution and source availability. This independent project is unaffiliated with Valve. Releases exclude game files, DXVK binaries, third-party mods and plugins, personal settings, admin lists and backups.
