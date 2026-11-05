# LAWMURF Tweaks — Booster Edition 1.9.5

Windows gaming booster with **Booster** and **My rig** pages, automatic game profiles, three boost modes, first-run setup and background tray controls. The **73 controls** include reversible background CPU, memory-priority and EcoQoS policies. Search by name or executable, filter by category or selected controls, keep chosen apps running and choose a mode per game. Larger selection targets remain accessible through scrolling. The interface uses solid black, white and grayscale colours with square corners.

This app aims to reduce optional background activity during gameplay. Results depend on the game and running apps; **no FPS or latency improvement has been benchmarked or promised**. This is an **unsigned release candidate**. Publisher signing and independent Windows/game checks remain in [RELEASE-CHECKLIST.md](RELEASE-CHECKLIST.md).

## Install or run portable

Requires Windows 10/11 x64 and .NET Framework 4.8 or compatible newer Framework. The .NET SDK is not required. Use [Microsoft's runtime download](https://dotnet.microsoft.com/en-us/download/dotnet-framework) if needed.

- **Installer:** run `LawmurfTweaks-Setup-1.9.5.exe`. It installs offline for your account at `%LOCALAPPDATA%\Programs\LawmurfTweaks`, offers shortcuts and adds a Windows Installed apps entry. Installation does not enable Windows startup.
- **Portable:** extract `LawmurfTweaks-v1.9.5-booster-win-x64.zip` into a writable folder and run `LawmurfTweaks.exe`.
- **GitHub source:** extract `LawmurfTweaks-v1.9.5-github-source.zip`. See [PUBLISHING.md](PUBLISHING.md) for the prepared Windows CI and draft-release workflows. No repository or release is created automatically.

## Three boost modes

With **Choose tweaks automatically** enabled, select a default mode above the grid. The detected game chooses its baseline game controls; the mode adds background-app and resource policies. **Performance** is the default reviewed during setup. A mode set for an individual title in **Games** takes precedence over the default.

| Mode | Background app policy | Pause groups | Resource-policy groups |
|---|---|---|---|
| **Ultimate performance** | Broadest reviewed app reduction, including optional chat/music. Requests available game power, core-unparking, Above normal priority and HighQoS for every tier. Eligible targets that stay running can receive lower CPU/memory priority and EcoQoS. | 49 | 49 |
| **Performance** | Pauses optional browser, work, search and sync apps. Requests game priority and HighQoS for every tier. Preserves Discord, Spotify, Teams, Zoom, Slack, WhatsApp, Phone Link, Telegram and Signal from both pause and resource policies. | 40 | 40 |
| **Open** | Keeps visible apps running. Unfocused work/browser apps can receive lower CPU/memory priority and EcoQoS; their resource settings restore when focused. Pauses selected utilities only when their family has no visible window. Communication and music remain available. | 9 | 40 |

Open's pause list is OneDrive, Dropbox, Google Drive, Nextcloud, qBittorrent, Adobe Creative Cloud, Rainmeter, Everything search and MEGA Desktop. A visible window protects its supported app family from suspension. Open's separate resource policy keeps eligible unfocused work/browser apps running with less scheduling priority. Every mode excludes foreground families, detected games, the booster, essential Windows components, driver tools, supported launchers and anti-cheat. NVIDIA/AMD tools and OBS remain protected. Only reviewed, accessible targets in the current Windows session are eligible.

**Pausing suspends eligible processes; it does not terminate or uninstall apps.** Audio, calls, browser tabs, autosave, mail, syncing and transfers in paused apps stop progressing until restoration. Unsaved work stays in memory. Helpers with other names can continue. Choose Performance to retain communication apps, Open to retain most visible apps, or manual control for individual exceptions.

Pause and resource targets share one process snapshot per pass. Automatic sessions also consider later-started eligible apps at normal detection intervals, usually every four seconds. Pause attempts are limited per process identity. Resource controls skip apps actually paused by this session; they can reduce the priority of an eligible app that remains running instead. Foreground changes trigger restoration of owned resource settings for that family; losing focus can make it eligible again. Inaccessible, protected, already suspended and foreground targets are skipped. Mode changes restore the previous session before another starts; pending restoration blocks replacement.

**Keep apps running** excludes a chosen app and its supported aliases from automatic pause and resource policies in all three modes. Restore an active boost before editing; changes apply on the next boost. Manual selections remain independent. In **Games**, choose **Use default mode**, **Open**, **Performance** or **Ultimate performance** for each tracked executable. Changing the default does not replace an active game's explicit override.

## Game-based choices and manual control

Baseline game presets are Competitive (11 controls), Simulation/strategy (10), General (7) and Light touch (5). Mode app groups, resource controls and optional RAM control are added. Before personal exclusions, a competitive title shows **64 / 55 / 23 selected actions** in Ultimate / Performance / Open. Selection counts are policy choices, not counts of successful changes or performance scores. Waiting for a game selects no automatic actions.

The base Competitive preset selects the temporary gaming power plan, AC core unparking, Above normal game priority, HighQoS, Windows-key blocking, three accessibility-shortcut guards and optional search, diagnostic and offline-map service pauses. Simulation/strategy omits only the offline-map pause. General uses power, the four input guards and search/diagnostic pauses. Light touch keeps the current plan, uses the four input guards and pauses optional diagnostic collection. Performance and Ultimate now add game priority and HighQoS to every tier; Ultimate also requests gaming power and core unparking for every tier. All modes add reviewed background CPU/memory/EcoQoS policies. Performance and Ultimate retain one-time pressure-aware trimming of successfully paused apps; Open leaves working-set trimming off. No mode automatically clears the clipboard, pauses Windows Update, suspends Explorer, disables CPU idle or launches a separate desktop.

Built-in recognition covers **24 titles through 35 exact executable aliases**: Fortnite, Valorant, Counter-Strike 2, Apex Legends, PUBG, Overwatch 2, Call of Duty, Rainbow Six Siege, Microsoft Flight Simulator, Microsoft Flight Simulator 2024, Cities: Skylines, Cities: Skylines II, Civilization VI, Assetto Corsa, Cyberpunk 2077, Elden Ring, Baldur's Gate 3, Red Dead Redemption 2, Grand Theft Auto V, Stardew Valley, Terraria, Balatro, Celeste and Among Us. Local Steam/Epic manifests are also imported. Use **Games** to add or correct a gameplay executable. Launchers, arbitrary `java.exe` and generic `Shipping.exe` names are not treated as games.

Tracked games use full executable-path matching. Detection checks the current Windows session and process creation time; inaccessible/protected games can remain undetected. The foreground game takes precedence. While a non-game app is foreground, the previously selected running game remains selected. Two consecutive empty detections confirm exit, normally about eight seconds. A fresh process instance can start a new session for the same title.

Turn off **Choose tweaks automatically** for individual manual choices. The active session restores first; saved manual selections remain separate. **Manual recommended** selects five controls: Gaming power plan, Disable Windows key and the three accessibility-shortcut guards. It preserves manual Auto-boost and clears other actions. In **Games**, manual Auto-boost can apply saved choices on detection. Three-mode policies apply to automatic profiles; manual choices operate individually.

## The 73 controls

The catalogue has **18 game/resource controls, 49 named app-pause presets and 6 service pauses**. Every PC gets the same catalogue; CPU/GPU models do not choose tweaks. Permissions, Windows support and installed software determine availability. A live session line shows process counts for successful pauses and active resource controls, with the measured RAM result when available. **Activity** reports applied and skipped results separately from selections. Search matches names, descriptions and supported executable aliases; category filters include **Game**, **Apps**, **Services** and **Selected**.

| Game control | Session behaviour |
|---|---|
| Gaming power plan | Uses High performance; restores the previous plan. CPU settings use a copied session plan. |
| Enable CPU Core | Keeps cores unparked on AC power. Separate from priority. |
| Game priority | Requests Above normal for tracked game processes, preserving existing higher priorities. |
| Game QoS | Requests High QoS by disabling execution-speed throttling. Unsupported/protected/already configured processes are skipped. |
| Lower background CPU priority | Requests Below normal priority for eligible unfocused work/browser apps; existing lower priorities stay lower. Apps keep running. |
| Lower background memory priority | Gives eligible background pages low priority so Windows can prefer other pages under memory pressure. Does not empty working sets or reserve RAM. |
| Background app EcoQoS | Requests energy-efficient execution for eligible unfocused apps; work can take longer. Support depends on Windows. Unrelated flags are preserved. |
| Disable CPU Sleep Mode | Manual: disables AC processor idle states. Can increase heat and reported CPU usage. |
| Disable Windows key | Blocks Windows keys while a tracked game has focus. Does not record keyboard input. |
| Block Sticky Keys shortcut | Prevents the repeated-Shift prompt only if the feature was off. |
| Block Filter Keys shortcut | Prevents the held-right-Shift prompt, preserving an enabled feature and timing. |
| Block Toggle Keys shortcut | Prevents the held-Num-Lock prompt while preserving an enabled feature. |
| Disable pointer acceleration | Manual aiming preference; preserves speed and thresholds. Raw-input games bypass it. |
| Clean background-app RAM | One-shot working-set trim of eligible selected apps, with measured before/after results. Automatic Performance/Ultimate check memory pressure first. Reloading pages later can cause stutter. |
| Clear clipboard | Manual irreversible one-shot action; history/cloud clipboard are unchanged. |
| Pause automatic updates | Manual idle Windows Update pause; administrator required, servicing/pending restarts excluded. |
| Pause Windows Explorer | Manual suspension of the verified shell; requires the restore shortcut. |
| Use Game Desktop | Manual direct-executable launch on a separate desktop with return controls. |

App groups: Chrome, Edge, Firefox, Brave, Opera/Opera GX, Spotify, Discord, Teams, Zoom, Slack, WhatsApp, OneDrive, Dropbox, Adobe Creative Cloud, Phone Link, Notion, Visual Studio Code, Cursor, Visual Studio, Word, Excel, PowerPoint, Acrobat/Reader, Photoshop, Illustrator, Lightroom, Figma, Postman, Obsidian, Telegram, Signal, Rainmeter, classic Outlook, Thunderbird, Google Drive, Nextcloud, qBittorrent, Vivaldi, Waterfox, Notepad++, Sublime Text, IntelliJ IDEA, PyCharm, WebStorm, JetBrains Rider, Android Studio, GitHub Desktop, Everything search and MEGA Desktop. Aliases count once per group. New Outlook, shared Edge WebView processes, generic Java/Node/Python processes, IDE build/debug helpers and unrelated Adobe helpers are excluded. Google Drive streamed-file access can pause with syncing.

The three background resource controls are journaled before changes and restore original values for the same process instance. Restoration preserves identifiable later edits. Foreground families regain their owned resource settings; pending restoration remains available to retry. These controls manage competing work and memory-page priority, so their effect depends on actual background load. They do not guarantee additional FPS, reserve RAM or change GPU clocks.

**Other apps** lists additional eligible visible applications for manual selection; these dynamic entries do not inflate the fixed count. Manual app selections pause matching eligible processes present at boost start without later-app tracking.

Services: Windows Search (`WSearch`), Program Compatibility Assistant (`PcaSvc`), Connected User Experiences (`DiagTrack`), Print Spooler (`Spooler`), Downloaded Maps Manager (`MapsBroker`) and Fax (`Fax`). Their indexing, compatibility monitoring, diagnostics, printing, offline-map or fax features pause. Only installed, running, stoppable services without active dependants are stopped; startup types remain unchanged. Audio, networking, security and anti-cheat services are excluded. Standard-access sessions skip actions needing administrator access and report them. SysMain is absent; older journals can still restore it.

## Setup, tray and competitive guide

First-run setup has five steps: automatic/manual and boost mode, Competitive settings, optional administrator access, background/startup choices, and review. Upgrading an older setup requires a **one-time mode review before monitoring starts**, preserving games, manual choices and desktop preferences. Cancelling starts no new boost. Recovery of a previous session still runs at launch.

The administrator request is off by default, occurs only after Finish and applies to that setup session. Declining keeps standard access available. Startup never silently requests elevation. **Settings → App info → Review setup** reopens the wizard when no boost is active.

**Competitive setup** is a manual seven-entry guide across four pages: Game Mode, background recording, windowed-game optimisations, NVIDIA Reflex, optional GPU-scheduling comparison, Do not disturb and Steam background downloads. It opens Windows settings or official guidance; Boost does not apply or count these among the 73 actions. Review per game. GPU scheduling is not assumed better for every game; Reflex is configured inside supported games.

Closing the window keeps detection/restoration available in the tray when **Run in background** is enabled. Double-click the icon or use Open, Boost, Restore, Settings and Exit. Minimised/hidden windows collect telemetry less frequently. **Exit** restores first; failure keeps the app available to retry. Starting the same copy again opens its existing window. **Start with Windows** is optional and off by default; an additional preference starts hidden after setup. No Windows service or scheduled task is installed.

## RAM results and on-screen notifications

On-screen popups show boost activation, RAM optimisation and restoration without taking keyboard focus. A game-end summary appears after confirmed exit. Popups also work while the main window is in the tray; availability over exclusive fullscreen games depends on Windows and the game's display mode. They dismiss automatically or when clicked. Use **Settings → Show on-screen boost popups** to turn them off; the latest game result remains in **Performance & FPS**.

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

Changes are journaled locally before application. Restoration checks process PID/start time or expected settings and preserves identifiable later edits. A recovery helper can restore after an unexpected exit; its generation identifies the owning session. Pending recovery prevents replacement. Input guards release on focus loss, restore and exit, reapplying only during the active game session. Enabled accessibility features and unrelated preferences are preserved.

Use **Restore** or **Ctrl+Alt+F12** to end a boost. A selected checkbox does not establish success; check Activity. One-shot manual actions such as clipboard clearing cannot be undone.

Installed data is in `%LOCALAPPDATA%\LawmurfTweaks\Data`; portable data is adjacent `Data`. Settings, history, logs and journals stay local. No account, telemetry upload, driver download or Internet updater is bundled. **Export diagnostics** creates a local file for review; the app does not send it. **My rig** reads hardware/telemetry without installing drivers. Detection can be incomplete and adapters can include disconnected devices.

To update portable copies, exit first, replace program files and keep `Data`. For installed copies, run the newer setup. It requests graceful shutdown and waits for recovery helpers; unresolved restoration blocks replacement. It never force-kills a game. Uninstall removes only owned files, registration and shortcuts, preserving data. Its temporary helper can remain for Windows temporary-file cleanup. Installed/portable defaults stay separate; do not combine live journals. `--data-dir "C:\Some\Folder"` overrides the data location for isolated testing.

## Build and verify

```powershell
.\build.ps1 -Test
.\release.ps1
```

Uses Windows' .NET Framework compiler without NuGet, npm or a .NET SDK. On the first source build, `prepare-dependencies.ps1` downloads the official PresentMon executable and MIT license from pinned upstream URLs and verifies their SHA-256 hashes; later builds use that verified local cache. End-user installation is offline. The release script builds/tests the app and installer, creates portable/source archives, generates SHA-256 hashes and a manifest, then verifies final archive bytes and the embedded payload. Separate commands: `build.ps1`, `build-installer.ps1`, `package.ps1`, `package-source.ps1` and `verify-release.ps1`. See `THIRD-PARTY-NOTICES.txt` for the recorder's source, version and license.

Tests use isolated fixtures and fake native mutations for mode policies, newly started processes, identity races, restoration, mode changes, setup migration/rollback and recovery. Production WPF pages and all three modes render at minimum size without showing windows. Native telemetry/snapshots are read-only. Tests do not pause live apps, change Windows settings, install the app, request UAC, open external links or launch games. Live install, startup, tray, UAC, anti-cheat compatibility and repeatable frame-time benchmarks remain independent checks. See [CONTRIBUTING.md](CONTRIBUTING.md) and [SECURITY.md](SECURITY.md).

## References

Classic booster scope draws on Razer's [Cortex guide](https://dl.razerzone.com/master-guides/RazerCortex/v10.5/CortexOMG-ENG.pdf) and [overview](https://www.razer.com/gb-en/cortex/booster). This independent app is unaffiliated and does not reproduce Razer's proprietary algorithm.

Windows behaviour follows Microsoft's [game shortcut guidance](https://learn.microsoft.com/en-us/windows/win32/dxtecharts/disabling-shortcut-keys-in-games), [input API](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-systemparametersinfow), [QoS guidance](https://learn.microsoft.com/en-us/windows/win32/procthread/quality-of-service), [process information API](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-setprocessinformation), [memory-priority definitions](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/ns-processthreadsapi-memory_priority_information) and [service descriptions](https://learn.microsoft.com/en-us/windows/iot/iot-enterprise/optimize/services). Foreground games can already receive HighQoS. Memory priority guides Windows' page-trimming choices; it does not reserve memory for the game. Dedicated-device service guidance is not a recommendation to stop all optional services on a gaming PC.

The manual guide links to [NVIDIA latency guidance](https://www.nvidia.com/en-us/geforce/guides/system-latency-optimization-guide/), [Xbox Captures](https://support.xbox.com/en-US/help/games-apps/game-setup-and-play/adjust-capture-settings-windows-10), [windowed games](https://support.microsoft.com/en-us/windows/hardware/display-graphics/optimizations-for-windowed-games-in-windows-11), [Do not disturb](https://support.microsoft.com/en-us/windows/experience/notifications-and-do-not-disturb-in-windows) and [Steam downloads](https://help.steampowered.com/en/faqs/view/4F9E-6328-E9B8-47F9). These are guidance, not benchmark results for this app.
