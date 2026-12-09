# LAWMURF Tweaks — Booster Edition 2.2.0

Windows gaming booster with **90 gaming-focused controls**, category tabs, automatic game profiles, three boost modes, measured RAM popups and FPS recordings. The catalogue targets game CPU scheduling, power response, memory pressure, competing background activity, capture overhead and game input. Every control explains its game relevance and links a source. **All controls are available in Open, Performance and Ultimate performance**, as well as manual selections.

The performance audit removed **65 entries** from the earlier 133-control candidate and added **13 gaming controls**. Explorer appearance, desktop themes, advertising/privacy switches, clipboard clearing, shell suspension, separate Game Desktop and four unrelated service targets are absent from the active catalogue. Old recovery records can still restore earlier changes.

Results depend on hardware, cooling, game and background load; **no meaningful FPS gain was found in testing on one PC, and no FPS or latency gain is promised**. Input guards preserve gameplay continuity and pointer behaviour rather than increasing frame rate. 2.2.0 is **not code-signed**, so Windows SmartScreen may warn about an unknown publisher. Check the download's SHA-256 hash against [RELEASE-NOTES.md](RELEASE-NOTES.md) before running it. Live testing so far covers one Windows 11 PC; see [RELEASE-CHECKLIST.md](RELEASE-CHECKLIST.md).

## Install or run portable

Requires Windows 10/11 x64 and .NET Framework 4.8 or a compatible newer Framework. A .NET SDK is not required.

- **Installer:** `LawmurfTweaks-Setup-2.2.0.exe`, an offline per-user installer for `%LOCALAPPDATA%\Programs\LawmurfTweaks`. Startup remains optional.
- **Portable:** extract `LawmurfTweaks-v2.2.0-booster-win-x64.zip` and run `LawmurfTweaks.exe`.
- **Source:** `LawmurfTweaks-v2.2.0-github-source.zip`; see [PUBLISHING.md](PUBLISHING.md). No GitHub publication happens automatically.

Installer, portable and source packages include [the complete feature inventory](FEATURES-2.0.0.md) and the MIT `LICENSE`. End-user packages include the pinned PresentMon recorder for offline use.

## Tabs and automatic modes

The tabs are **Game (5), CPU & Power (14), Memory (3), Input (5), Recording (3), Apps (52) and Services (8)**, with additional **All** and **Selected** views. Search combines with the active tab. Category counts refer to independently selectable controls; aliases and process instances do not inflate them.

With **Choose tweaks automatically** enabled, select the default mode, then edit controls directly in its tabs. Each mode saves its own enabled/disabled overrides, applies them on game detection and restores owned changes when gameplay ends. Before gameplay the grid previews the mode configuration; browsing or editing starts no boost. **Customise modes** offers a detailed tabbed editor and **Reset this mode**. Restore an active boost before editing.

A game's explicit mode in **Games** takes precedence over the default. The caption identifies the effective mode being edited. **Keep apps running** exceptions apply after mode choices and protect the supported app family from both suspension and resource policies. Manual selections remain separate.

| Mode | Default background behaviour |
|---|---|
| Ultimate performance | Broadest optional-app reduction, including selected chat/music groups. Requests game power, unparking, priority and HighQoS, with pressure-aware RAM trimming. With Administrator, also pauses Windows Search indexing, diagnostics, Windows Update, Delivery Optimization, BITS and the Edge, Google, Mozilla and Adobe updaters. |
| Performance | Reduces optional browser/work/sync activity and requests game priority/HighQoS. Preserves communication/music groups. Uses pressure-aware RAM trimming. With Administrator, also pauses Windows Search indexing and diagnostics. |
| Open | Preserves visible app families. Eligible unfocused work/browser processes can receive lower CPU/memory priority and EcoQoS. Pauses only reviewed windowless utilities; leaves RAM trimming off. |

The 52/43/10 pause-group and 52/43/43 resource-group policies remain available before personal exceptions. Foreground families, games, the booster, Windows essentials, drivers, launchers, OBS and anti-cheat are protected. Pausing suspends an eligible process; it does not uninstall or terminate it. Paused calls, downloads, autosave and syncing wait until restoration.

## New game performance controls

The 13 additions are:

- **CPU performance:** minimum and maximum processor performance, boost mode, energy-performance preference, latency-hint performance and the plan's maximum-frequency ceiling.
- **Device power:** PCIe link-state power saving, storage idle timeout and wireless maximum-performance policy.
- **Game process:** normal memory-page priority for games whose priority was lowered, and honouring timer requests already made by a game on Windows 11.
- **Game configuration:** Windows Game Mode and background replay recording.

The nine new power controls write only AC values in a copied session plan and leave the original plan intact. They preserve the current plan's battery values. When combined with these controls, Gaming power plan requests 100% minimum and maximum CPU performance on AC if a high-performance plan is not already active. On its own, it switches to High performance when needed. Individual unsupported or already-configured values are reported; no unsupported value is assumed to improve performance. Lower power-saving limits can increase heat and cause thermal throttling. These controls do not overclock hardware. Compare settings on the actual machine.

Memory priority is a page-retention hint, not a RAM reservation. Honouring timer requests does not create a new timer request, force a timer resolution or modify boot settings. Protected or inaccessible game processes are skipped. Process controls restore for the same PID and creation time and preserve detectable later edits.

Windows Game Mode and capture preferences use allowlisted per-user values. The game/capture component may need a restart before a changed preference has an effect; the app does not force it. New advanced controls are opt-in in every mode. Game capture, user DVR and background replay are separate preferences with overlapping effects, not three guaranteed gains.

## Retained controls and recovery

Game scheduling, temporary power/unparking, background CPU/memory/EcoQoS, pressure-aware working-set trimming, Windows Update pause, input guards and reviewed app pauses remain available. The service targets are **Windows Search indexing**, **Connected User Experiences**, **Delivery Optimization**, **BITS** and the **Edge, Google, Mozilla and Adobe updaters**; they matter when doing competing work and may provide no benefit while idle. An updater is paused only when its program is in its vendor's Program Files folder. Service controls need Administrator: the Booster page names them and offers **Restart as Administrator** before a game starts. Audio, security, networking, drivers, SysMain and anti-cheat services remain excluded.

**Games** can set Windows' graphics preference for a tracked game to **High performance** on PCs with more than one graphics adapter. Windows applies it the next time the game starts. Unticking, removing the game or uninstalling the app puts the previous choice back, and a choice you later make in Windows Settings is kept.

Each changed setting enters the recovery journal before mutation. Restoration compares owned state and preserves detectable later edits. Unsupported operations, no-ops and failed restoration are reported separately from selections. A pending restoration blocks replacement by another boost.

Saved older selections are filtered before a new boost: removed Windows preferences, clipboard/shell/desktop flags and retired services cannot run from legacy settings. Recovery uses a separate compatibility path so changes made by an older version can still return to their saved originals.

## Setup, tray and competitive guide

First-run setup has five steps: automatic/manual and boost mode, Competitive settings, optional administrator access, background/startup choices, and review. Upgrading an older setup requires a **one-time mode review before monitoring starts**, preserving games, manual choices and desktop preferences. Cancelling starts no new boost. Recovery of a previous session still runs at launch.

The administrator request is off by default, occurs only after Finish and applies to that setup session. Declining keeps standard access available. Startup never silently requests elevation. **Settings → App info → Review setup** reopens the wizard when no boost is active.

**Competitive setup** is a manual seven-entry guide across four pages: Game Mode, background recording, windowed-game optimisations, NVIDIA Reflex, optional GPU-scheduling comparison, Do not disturb and Steam background downloads. The guide opens Windows settings or official guidance and is not counted as additional tweaks. Only selected catalogue controls are applied by Boost; Game Mode and capture preferences also have catalogue entries. Review per game. GPU scheduling is not assumed better for every game; Reflex is configured inside supported games.

Closing the window keeps detection/restoration available in the tray when **Run in background** is enabled. Double-click the icon or use Open, Boost, Restore, Settings and Exit. Minimised/hidden windows collect telemetry less frequently. **Exit** restores first; failure keeps the app available to retry. Starting the same copy again opens its existing window. **Start with Windows** is optional and off by default; an additional preference starts hidden after setup. No Windows service or scheduled task is installed.

## RAM results and on-screen notifications

On-screen popups show boost activation, RAM optimisation and restoration without taking keyboard focus. The upgraded boost popup gives the measured RAM reduction a large MB readout, with before/after working-set values and the measured process count. Zero reduction, trimming off, skipped optimisation and unavailable measurements have distinct messages; the app does not invent RAM savings. A game-end summary appears after confirmed exit. Popups also work while the main window is in the tray; availability over exclusive fullscreen games depends on Windows and the game's display mode. They dismiss automatically or when clicked. Use **Settings → Show on-screen boost popups** to turn them off; the latest game result remains in **Performance & FPS**.

RAM optimisation touches eligible selected background apps only. Game processes, foreground app families and protected Windows, launcher, driver and anti-cheat processes are excluded. Automatic RAM work happens once at boost start when physical memory use is at least 80%; normal game detection does not repeatedly empty working sets. Open leaves it off, and manual selection can request a one-time trim without the automatic pressure threshold. The app does not purge the system file cache or standby list.

The RAM result reports the observed decrease in the trimmed processes' working sets. It is not a measurement of extra FPS, committed-memory reduction or a guaranteed increase in system-wide available RAM. Trimmed pages can be reloaded after apps resume; Activity records applied and skipped results.

## FPS comparison

Use **Start recording / Stop recording** in the top toolbar, the tray menu or **Performance & FPS**. Recording starts only when requested, for a running recognised or tracked game. Intel's signed PresentMon 2.6.0 x64 console recorder and redistribution notices are included in the offline installer and portable ZIP; there is no separate download, recorder selector, service or driver installation. Windows can request permission for a recording-only helper when Start is pressed. That helper traces FPS and stops when recording stops, the game closes or the owning app exits; it does not enable tweaks or change account groups.

For a usual-performance baseline, turn **Choose tweaks automatically** and manual **Auto-boost** off, restore an active boost, play the scene, press Start recording, then Stop recording. Enable your chosen tweaks and record the same scene again. **Performance & FPS** saves a comparison label for each graphics preset/route. Baselines match the executable path and label. Keep resolution, graphics settings, frame cap and background workload consistent; the app does not inspect those settings. A popup appears on Stop or game exit and can report positive or negative FPS differences. Valid FPS requires at least 300 frame intervals over 10 seconds; missing or invalid data is unavailable.

Every recording saves whether tweaks were ON/OFF, the selected controls, applied action groups, and timestamped changes. Changes during recording mark it mixed and exclude it from baseline and savings comparisons. Each recording is retained as its own JSON file in `Data/Recordings`, including recordings with unavailable FPS. The app keeps a compact recent index; **Details** shows saved tweak states and **All recording files** opens the full archive. In-progress state files are preserved after unexpected exits and are not used as baselines.

RAM, CPU and GPU are sampled once per second only while recording. System RAM is used physical memory in MB. CPU is total system utilisation; GPU is the busiest physical GPU engine after combining per-process engine counters. A supported WDDM driver/counter is required for GPU readings. Averages are weighted by sample duration, and saved values retain full floating-point precision. The popup displays baseline → recording averages and observed reductions/increases to two decimals: RAM in MB, CPU/GPU in percentage points (pp). Resource comparisons require at least 10-second recordings, five valid samples/seconds and at least **80% valid counter coverage** for each metric, on the same PC. Missing metrics remain unavailable rather than being treated as zero.

In **Performance & FPS**, choose a valid completed tweaks-off recording as a pinned usual-performance baseline. Newer recordings do not silently replace a pinned baseline; clear the choice to return to the latest eligible tweaks-off recording. Mixed, incomplete and invalid recordings cannot become baselines. Export recording summaries to CSV for comparison elsewhere; the archive JSON files remain unchanged. If the recent-recording index becomes unreadable, recovery preserves its original bytes and rebuilds available recent entries from completed archive files. Recovery warnings remain visible; unresolved storage errors are reported instead of silently changing the active baseline.

FPS is application presentation cadence (`MsBetweenPresents`) on the main presentation stream. It is not displayed/generated-frame FPS. A run-to-run difference does not prove tweaks caused an exact saving; lower GPU use alone can reflect less rendered work. CPU/RAM/GPU readings are never converted into FPS estimates. Raw per-frame captures are not retained; only bounded streaming aggregates and recording metadata are stored locally.

## Recovery, data and privacy

Open **Recovery** to see which changes were restored, which were skipped and which still need action. **Restore now** checks the whole session. **Retry** checks one change. The app saves the latest recovery summary so you can read the results the next time you open it.

Changes are journaled locally before application. Restoration checks process PID/start time or expected settings and preserves identifiable later edits. A recovery helper can restore after an unexpected exit; its generation identifies the owning session. Pending recovery prevents replacement. Input guards release on focus loss, restore and exit, reapplying only during the active game session. Enabled accessibility features and unrelated preferences are preserved.

Use **Restore** or **Ctrl+Alt+F12** to end a boost. A selected checkbox does not establish success; check Activity. Working-set trimming is a one-shot action; pages can reload when an app needs them again.

Installed data is in `%LOCALAPPDATA%\LawmurfTweaks\Data`; portable data is adjacent `Data`. Settings, history, logs and journals stay local. No account, telemetry upload, driver download or Internet updater is bundled. **Export diagnostics** creates a local file for review; the app does not send it. **My rig** reads hardware/telemetry without installing drivers. Detection can be incomplete and adapters can include disconnected devices.

To update portable copies, exit first, replace program files and keep `Data`. For installed copies, run the newer setup. It requests graceful shutdown and waits for recovery helpers; unresolved restoration blocks replacement. It never force-kills a game. Uninstall removes only owned files, registration and shortcuts, preserving data. Its temporary helper can remain for Windows temporary-file cleanup. Installed/portable defaults stay separate; do not combine live journals. `--data-dir "C:\Some\Folder"` overrides the data location for isolated testing.

## Build and verify

```powershell
.\build.ps1 -Test
.\release.ps1
```

Uses Windows' .NET Framework compiler without NuGet, npm or a .NET SDK. On the first source build, `prepare-dependencies.ps1` downloads the official PresentMon executable and MIT license from pinned upstream URLs and verifies their SHA-256 hashes; later builds use that verified local cache. End-user installation is offline. The release script builds/tests the app and installer, creates portable/source archives, generates SHA-256 hashes and a manifest, then verifies final archive bytes and the embedded payload. Separate commands: `build.ps1`, `build-installer.ps1`, `package.ps1`, `package-source.ps1` and `verify-release.ps1`. See `THIRD-PARTY-NOTICES.txt` for the recorder's source, version and license.

Tests use isolated fixtures and fake native mutations for mode policies, newly started processes, identity races, restoration, mode changes, setup migration/rollback and recovery. Production WPF pages and all three modes render at minimum size without showing windows. Native telemetry/snapshots are read-only. Tests do not pause live apps, change Windows settings, install the app, request UAC, open external links or launch games. Live install, startup, tray, UAC, anti-cheat compatibility and repeatable frame-time benchmarks remain independent checks. See [CONTRIBUTING.md](CONTRIBUTING.md) and [SECURITY.md](SECURITY.md).

## Publisher, licence and support

- **Publisher:** LAWMURF.
- **Licence:** MIT; see [LICENSE](LICENSE). The bundled PresentMon recorder keeps Intel's own MIT licence; see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
- **Support:** report problems or ask questions on the [GitHub Issues page](https://github.com/lawmurf-tech/LAWMURFTweaks/issues). Leave out personal details, and read any diagnostics file before attaching it.
- **Security problems:** follow [SECURITY.md](SECURITY.md). Never describe a security problem in a public issue.
- **Signing:** releases are currently unsigned. Each release lists SHA-256 hashes so you can check the download.

## References

Game controls were researched against Microsoft power-management and process-policy documentation, hardware-vendor guidance and primary OBS capture code. Every active control links its mechanism/source in [FEATURES-2.0.0.md](FEATURES-2.0.0.md). Documentation of a mechanism is not benchmark evidence for this app.

Classic booster scope draws on Razer's [Cortex guide](https://dl.razerzone.com/master-guides/RazerCortex/v10.5/CortexOMG-ENG.pdf) and [overview](https://www.razer.com/gb-en/cortex/booster). This independent app is unaffiliated and does not reproduce Razer's proprietary algorithm.

Windows behaviour follows Microsoft's [game shortcut guidance](https://learn.microsoft.com/en-us/windows/win32/dxtecharts/disabling-shortcut-keys-in-games), [input API](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-systemparametersinfow), [QoS guidance](https://learn.microsoft.com/en-us/windows/win32/procthread/quality-of-service), [process information API](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-setprocessinformation), [memory-priority definitions](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/ns-processthreadsapi-memory_priority_information) and [service descriptions](https://learn.microsoft.com/en-us/windows/iot/iot-enterprise/optimize/services). Foreground games can already receive HighQoS. Memory priority guides Windows' page-trimming choices; it does not reserve memory for the game. Dedicated-device service guidance is not a recommendation to stop all optional services on a gaming PC.

The manual guide links to [NVIDIA latency guidance](https://www.nvidia.com/en-us/geforce/guides/system-latency-optimization-guide/), [Xbox Captures](https://support.xbox.com/en-US/help/games-apps/game-setup-and-play/adjust-capture-settings-windows-10), [windowed games](https://support.microsoft.com/en-us/windows/hardware/display-graphics/optimizations-for-windowed-games-in-windows-11), [Do not disturb](https://support.microsoft.com/en-us/windows/experience/notifications-and-do-not-disturb-in-windows) and [Steam downloads](https://help.steampowered.com/en/faqs/view/4F9E-6328-E9B8-47F9). These are guidance, not benchmark results for this app.
