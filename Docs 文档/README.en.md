# L4D2 Desk · 64-bit external rendering and mod management

[中文主页](../README.md) · **[Download v0.15.0 for Windows x64 (English)](https://github.com/Carvyo/l4d2-desk/releases/download/v0.15.0/L4D2Desk-0.15.0-win-x64-en.zip)** · [中文 ZIP](https://github.com/Carvyo/l4d2-desk/releases/download/v0.15.0/L4D2Desk-0.15.0-win-x64.zip) · [Checksums and source](https://github.com/Carvyo/l4d2-desk/releases/tag/v0.15.0) · [User guide](../Source%20源码/Help.en.txt)

High-resolution textures can crowd the address space of **Left 4 Dead 2**. L4D2 Desk moves some graphics resources and drawing into a **separate 64-bit process**. The Steam game and its logic stay 32-bit.

![The 32-bit game submits draw calls to a separate 64-bit D3D9 or Vulkan renderer](Images%20界面/renderer.svg)

**D3D9 is built in. Vulkan uses an optional DXVK package.** [Compare launch modes and see past test results](#launch-options).

> **Use external rendering only on servers with VAC disabled.** Before joining a VAC-protected server, exit the game to stop external rendering, wait for the original files to be restored, then launch the game normally through Steam.

You can also use the manager on its own to browse campaigns inside VPKs, check SourceMod dependencies and roll back supported file changes.

<picture>
  <source media="(prefers-color-scheme: light)" srcset="Images%20界面/campaigns-light-en.png">
  <img src="Images%20界面/campaigns-en.png" alt="Select a campaign on the left and copy a chapter's map command on the right." width="100%">
</picture>

<sub>Select a chapter in Campaigns and click Copy command. The screenshot uses fictional maps, IDs and paths.</sub>

## Get started

Both portable ZIPs include the same bilingual app, `User Guide.txt` and `使用说明.txt`. The English ZIP adds a `Language.txt` file containing `en` to start in English. To switch languages, save your drafts and finish any active operation or rendering session. Click the language button in the lower left and confirm. The manager reopens and remembers your choice, which takes precedence over the package default.

1. Use 64-bit Windows with .NET Framework 4.8 or a compatible version and the Steam edition of Left 4 Dead 2. The executable is unsigned. Compare the ZIP's SHA-256 with `SHA256SUMS.txt` on the release page, then extract it into a writable folder outside the game installation.
2. Run `L4D2Desk.exe`. Check the path in the top right. It should be the folder containing `left4dead2.exe`. Wait for Steam to finish syncing and press **F5**.
3. Open **Presets → Use current setup** to create a draft. Select **Include settings** if you also want to record recognized gameplay settings. Name the preset and click **Save preset**. Keep separate backups of important files.
4. Exit the game, dedicated server and JSGME. Review the file list in the preview before confirming any changes. Keep the `L4D2Desk-Data` folder next to the app. It holds local history, presets and backups. Press **F1** for help with the current page.

| In the app | What to do |
| --- | --- |
| Library | Search local add-ons and Workshop content. Use **Batch edit** to change multiple items together. |
| Campaigns | Select a campaign, pick a chapter and click **Copy command** to copy its map command. |
| Install plugins | Select a local plugin library, a package or a single SMX. Review required components and versions. |
| Import folder / Import | Select a folder or files, or drop them into the window. Review the detected contents before confirming. |
| More tools → Generated files | Record a baseline and inspect file changes after a session. Paths alone cannot identify every writer. |
| More tools → Admins | Select a local Steam account or enter an ID manually. Confirm permissions separately. |
| Backups & undo | Review backups and undo supported changes in order. |

Disabling a Workshop item preserves its files. Uninstalling a local copy does not cancel a subscription. To keep Steam from downloading it again, unsubscribe on the Workshop page.

## Import a plugin pack

Open **Install plugins**. Keep your source on a local fixed drive outside the game folder. Preserve the package structure, for example `Downloads\Pack\JS-MODS\MyPlugin\left4dead2\addons\sourcemod`.

- **Folder** — Click **Select library… → Choose folder…** and select `Pack`, `JS-MODS`, `MyPlugin` or the package's `left4dead2` folder. If the manager finds more than one library, select the one you want.
- **Copied path** — Click **Select library…**, paste a file or folder path and click **Scan source** or press **Enter**. If the manager suggests a source next to the app, check the path before continuing.
- **Archive or loose files** — Click **Choose file…** and select one unencrypted, single-volume ZIP or 7z archive. Direct 7z support depends on Windows. If it is unavailable, extract the archive first and select the folder or individual files. Import loose VPKs and SMX files in separate batches of up to 24 files each.

![Install plugins showing the dependencies for a sample plugin, including one to install alongside it](Images%20界面/plugins-en.png)

The manager checks the installation manifest, file fingerprints and declared dependencies before you apply changes. Obtain plugins and their dependencies from trusted sources. L4D2 Desk does not download them for you. Static checks can miss dynamic dependencies and cannot prove a plugin is safe or that it loaded in the game.

## Launch options

All three modes under **Launch & render** run in a window with `-insecure`. **Play on Steam** in the lower left keeps your Steam launch options. Before joining a protected server, make sure those options do not include `-insecure`. Check the [Steam Subscriber Agreement](https://store.steampowered.com/subscriber_agreement/) and applicable game terms before use.

Use **Stock baseline** to measure the 32-bit game's address space with your usual mods. Then try **64-bit D3D9** or **64-bit Vulkan** with the same map and settings. Vulkan requires a supported driver and the original `dxvk-3.2.1.tar.gz` archive from [DXVK v3.2.1](https://github.com/doitsujin/dxvk/releases/tag/v3.2.1). Keep the archive intact and click **Select package**.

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

Before upgrading, exit the game, wait for restoration to finish and close the manager. Keep the old version and its entire `L4D2Desk-Data` folder, then extract the new version into a fresh writable folder. To migrate your data on this PC, copy the original `L4D2Desk-Data` folder beside the new executable before the first launch. Keep the original copy. Avoid merging two histories.

## Build

Use PowerShell 7, the Windows .NET Framework WPF runtime, a .NET SDK with Roslyn, MSVC for x86 and x64, and the Windows SDK. Open a desktop session and run this from a clean checkout.

```powershell
pwsh -NoProfile -File ".\Source 源码\Build.ps1" -VerifyPortable
```

Add `-English` for the English-first portable folder. Both builds contain the same executable. The portable checks use synthetic fixtures and require no game installation. The `Product` line points to the output folder. [Build details](BUILD.md) and [changes](../CHANGELOG.md) are available in Chinese.

Report problems in [Issues](https://github.com/Carvyo/l4d2-desk/issues/new/choose). Redact personal paths, account identifiers, credentials and admin data. Do not attach full logs or crash dumps.

Licensed under [GPL-3.0-only](../LICENSE). See [NOTICE.txt](../NOTICE.txt) for attribution and source availability. This independent project is unaffiliated with Valve. Releases exclude game files, DXVK binaries, third-party mods and plugins, personal settings, admin lists and backups.
