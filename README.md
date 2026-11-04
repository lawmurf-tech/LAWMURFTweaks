# LAWMURF Tweaks — Booster Edition 1.8

Windows gaming booster with **Booster** and **My rig** pages, automatic game profiles, three boost modes, first-run setup and background tray controls. All **58 controls** fit in one menu without scrolling. The interface uses solid black, white and grayscale colours with square corners.

This app aims to reduce optional background activity during gameplay. Results depend on the game and running apps; **no FPS or latency improvement has been benchmarked or promised**. This is an **unsigned release candidate**. Publisher signing and independent Windows/game checks remain in [RELEASE-CHECKLIST.md](RELEASE-CHECKLIST.md).

## Install or run portable

Requires Windows 10/11 x64 and .NET Framework 4.8 or compatible newer Framework. The .NET SDK is not required. Use [Microsoft's runtime download](https://dotnet.microsoft.com/en-us/download/dotnet-framework) if needed.

- **Installer:** run `LawmurfTweaks-Setup-1.8.0.exe`. It installs offline for your account at `%LOCALAPPDATA%\Programs\LawmurfTweaks`, offers shortcuts and adds a Windows Installed apps entry. Installation does not enable Windows startup.
- **Portable:** extract `LawmurfTweaks-v1.8.0-booster-win-x64.zip` into a writable folder and run `LawmurfTweaks.exe`.
- **GitHub source:** extract `LawmurfTweaks-v1.8.0-github-source.zip`. See [PUBLISHING.md](PUBLISHING.md) for the prepared Windows CI and draft-release workflows. No repository or release is created automatically.

## Three boost modes

With **Choose tweaks automatically** enabled, select a mode above the grid. The detected game chooses game controls; the mode chooses which optional apps can pause. **Performance** is the default reviewed during setup.

| Mode | Background app policy | Eligible app groups |
|---|---|---|
| **Ultimate performance** | Broadest optional-app reduction: browsers, chat, music, work and sync apps can pause. Requests available session power, core-unparking, game-priority and QoS controls for every game tier. | 37 |
| **Performance** | Pauses optional browsers, work and sync apps. Preserves Discord, Spotify, Teams, Zoom, Slack, WhatsApp, Phone Link, Telegram and Signal. | 28 |
| **Open** | Keeps most apps open. Pauses selected sync, download and desktop utilities only when their process family has no visible window. | 7 |

Open targets OneDrive, Dropbox, Google Drive, Nextcloud, qBittorrent, Adobe Creative Cloud and Rainmeter. A visible window in a selected app family protects its helpers too. Every mode excludes foreground app families, detected games, the booster, essential Windows components, driver tools, supported launchers and anti-cheat. NVIDIA/AMD tools and OBS are protected in every mode. Ultimate reduces eligible optional activity as far as this allowlist permits; essential Windows processes remain running.

**Pausing suspends eligible processes; it does not terminate or uninstall apps.** Audio, calls, browser tabs, autosave, mail, syncing and transfers in paused apps stop progressing until restoration. Unsaved work stays in memory. Helpers with other names can continue. Choose Performance to retain communication apps, Open to retain most visible apps, or manual control for individual exceptions.

Selected names are scanned together in one process snapshot per pass. Automatic sessions also consider newly started eligible apps at normal game-detection intervals, usually every four seconds. Each process identity is attempted once per session. Inaccessible, protected, already suspended and foreground targets are skipped. Mode changes restore the previous session before another starts; pending restoration blocks replacement.

## Game-based choices and manual control

Baseline game presets are Competitive (11 controls), Simulation/strategy (10), General (7) and Light touch (5). Mode app groups are added. A competitive title shows **48 / 39 / 18 selected actions** in Ultimate / Performance / Open. Selection counts are policy choices, not counts of successful changes or performance scores. Waiting for a game selects no automatic actions.

Competitive selects the temporary gaming power plan, AC core unparking, Above normal game priority, High QoS, Windows-key blocking, three accessibility-shortcut guards and optional Windows Search, Connected User Experiences and Downloaded Maps service pauses. Simulation/strategy omits only the offline-map pause. General uses power, the four input guards and search/diagnostic pauses. Light touch keeps the current power plan, uses the four input guards and pauses optional diagnostic collection. Ultimate adds the four CPU/process controls to all tiers. No mode automatically clears the clipboard, trims RAM, pauses Windows Update, suspends Explorer, disables CPU idle or launches a separate desktop.

Built-in recognition covers **24 titles through 35 exact executable aliases**: Fortnite, Valorant, Counter-Strike 2, Apex Legends, PUBG, Overwatch 2, Call of Duty, Rainbow Six Siege, Microsoft Flight Simulator, Microsoft Flight Simulator 2024, Cities: Skylines, Cities: Skylines II, Civilization VI, Assetto Corsa, Cyberpunk 2077, Elden Ring, Baldur's Gate 3, Red Dead Redemption 2, Grand Theft Auto V, Stardew Valley, Terraria, Balatro, Celeste and Among Us. Local Steam/Epic manifests are also imported. Use **Games** to add or correct a gameplay executable. Launchers, arbitrary `java.exe` and generic `Shipping.exe` names are not treated as games.

Tracked games use full executable-path matching. Detection checks the current Windows session and process creation time; inaccessible/protected games can remain undetected. The foreground game takes precedence. While a non-game app is foreground, the previously selected running game remains selected. Two consecutive empty detections confirm exit, normally about eight seconds. A fresh process instance can start a new session for the same title.

Turn off **Choose tweaks automatically** for individual manual choices. The active session restores first; saved manual selections remain separate. **Manual recommended** selects five controls: Gaming power plan, Disable Windows key and the three accessibility-shortcut guards. It preserves manual Auto-boost and clears other actions. In **Games**, manual Auto-boost can apply saved choices on detection. Three-mode policies apply to automatic profiles; manual choices operate individually.

## The 58 controls

The catalogue has **15 game controls, 37 named app-pause presets and 6 service pauses**. These are selectable target actions, not 58 optimisation algorithms. Every PC gets the same catalogue; CPU/GPU models do not choose tweaks. Permissions and installed software determine availability. Applied/skipped results appear in **Activity**.

| Game control | Session behaviour |
|---|---|
| Gaming power plan | Uses High performance; restores the previous plan. CPU settings use a copied session plan. |
| Enable CPU Core | Keeps cores unparked on AC power. Separate from priority. |
| Game priority | Requests Above normal for tracked game processes, preserving existing higher priorities. |
| Game QoS | Requests High QoS by disabling execution-speed throttling. Unsupported/protected/already configured processes are skipped. |
| Disable CPU Sleep Mode | Manual: disables AC processor idle states. Can increase heat and reported CPU usage. |
| Disable Windows key | Blocks Windows keys while a tracked game has focus. Does not record keyboard input. |
| Block Sticky Keys shortcut | Prevents the repeated-Shift prompt only if the feature was off. |
| Block Filter Keys shortcut | Prevents the held-right-Shift prompt, preserving an enabled feature and timing. |
| Block Toggle Keys shortcut | Prevents the held-Num-Lock prompt while preserving an enabled feature. |
| Disable pointer acceleration | Manual aiming preference; preserves speed and thresholds. Raw-input games bypass it. |
| Clean background-app RAM | Manual one-shot trim of selected apps. Reloading pages later can cause stutter. |
| Clear clipboard | Manual irreversible one-shot action; history/cloud clipboard are unchanged. |
| Pause automatic updates | Manual idle Windows Update pause; administrator required, servicing/pending restarts excluded. |
| Pause Windows Explorer | Manual suspension of the verified shell; requires the restore shortcut. |
| Use Game Desktop | Manual direct-executable launch on a separate desktop with return controls. |

App groups: Chrome, Edge, Firefox, Brave, Opera/Opera GX, Spotify, Discord, Teams, Zoom, Slack, WhatsApp, OneDrive, Dropbox, Adobe Creative Cloud, Phone Link, Notion, Visual Studio Code, Cursor, Visual Studio, Word, Excel, PowerPoint, Acrobat/Reader, Photoshop, Illustrator, Lightroom, Figma, Postman, Obsidian, Telegram, Signal, Rainmeter, classic Outlook, Thunderbird, Google Drive, Nextcloud and qBittorrent. Acrobat/Reader and Opera/GX aliases each count as one group. New Outlook, shared Edge WebView processes and unrelated Adobe helpers are excluded. Google Drive streamed-file access can pause along with syncing.

**Other apps** lists additional eligible visible applications for manual selection; these dynamic entries do not inflate the fixed count. Manual app selections pause matching eligible processes present at boost start without later-app tracking.

Services: Windows Search (`WSearch`), Program Compatibility Assistant (`PcaSvc`), Connected User Experiences (`DiagTrack`), Print Spooler (`Spooler`), Downloaded Maps Manager (`MapsBroker`) and Fax (`Fax`). Their indexing, compatibility monitoring, diagnostics, printing, offline-map or fax features pause. Only installed, running, stoppable services without active dependants are stopped; startup types remain unchanged. Audio, networking, security and anti-cheat services are excluded. Standard-access sessions skip actions needing administrator access and report them. SysMain is absent; older journals can still restore it.

## Setup, tray and competitive guide

First-run setup has five steps: automatic/manual and boost mode, Competitive settings, optional administrator access, background/startup choices, and review. Upgrading an older setup requires a **one-time mode review before monitoring starts**, preserving games, manual choices and desktop preferences. Cancelling starts no new boost. Recovery of a previous session still runs at launch.

The administrator request is off by default, occurs only after Finish and applies to that setup session. Declining keeps standard access available. Startup never silently requests elevation. **Settings → App info → Review setup** reopens the wizard when no boost is active.

**Competitive setup** is a manual seven-entry guide across four pages: Game Mode, background recording, windowed-game optimisations, NVIDIA Reflex, optional GPU-scheduling comparison, Do not disturb and Steam background downloads. It opens Windows settings or official guidance; Boost does not apply or count these among the 58 actions. Review per game. GPU scheduling is not assumed better for every game; Reflex is configured inside supported games.

Closing the window keeps detection/restoration available in the tray when **Run in background** is enabled. Double-click the icon or use Open, Boost, Restore, Settings and Exit. Minimised/hidden windows collect telemetry less frequently. **Exit** restores first; failure keeps the app available to retry. Starting the same copy again opens its existing window. **Start with Windows** is optional and off by default; an additional preference starts hidden after setup. No Windows service or scheduled task is installed.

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

Uses Windows' .NET Framework compiler without NuGet, npm or a .NET SDK. The release script builds/tests the app and installer, creates portable/source archives, generates SHA-256 hashes and a manifest, then verifies the final archive bytes and embedded payload. Separate commands: `build.ps1`, `build-installer.ps1`, `package.ps1`, `package-source.ps1` and `verify-release.ps1`.

Tests use isolated fixtures and fake native mutations for mode policies, newly started processes, identity races, restoration, mode changes, setup migration/rollback and recovery. Production WPF pages and all three modes render at minimum size without showing windows. Native telemetry/snapshots are read-only. Tests do not pause live apps, change Windows settings, install the app, request UAC, open external links or launch games. Live install, startup, tray, UAC, anti-cheat compatibility and repeatable frame-time benchmarks remain independent checks. See [CONTRIBUTING.md](CONTRIBUTING.md) and [SECURITY.md](SECURITY.md).

## References

Classic booster scope draws on Razer's [Cortex guide](https://dl.razerzone.com/master-guides/RazerCortex/v10.5/CortexOMG-ENG.pdf) and [overview](https://www.razer.com/gb-en/cortex/booster). This independent app is unaffiliated and does not reproduce Razer's proprietary algorithm.

Windows behaviour follows Microsoft's [game shortcut guidance](https://learn.microsoft.com/en-us/windows/win32/dxtecharts/disabling-shortcut-keys-in-games), [input API](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-systemparametersinfow), [QoS guidance](https://learn.microsoft.com/en-us/windows/win32/procthread/quality-of-service) and [service descriptions](https://learn.microsoft.com/en-us/windows/iot/iot-enterprise/optimize/services). Foreground games can already receive High QoS. Dedicated-device service guidance is not a recommendation to stop all optional services on a gaming PC.

The manual guide links to [NVIDIA latency guidance](https://www.nvidia.com/en-us/geforce/guides/system-latency-optimization-guide/), [Xbox Captures](https://support.xbox.com/en-US/help/games-apps/game-setup-and-play/adjust-capture-settings-windows-10), [windowed games](https://support.microsoft.com/en-us/windows/hardware/display-graphics/optimizations-for-windowed-games-in-windows-11), [Do not disturb](https://support.microsoft.com/en-us/windows/experience/notifications-and-do-not-disturb-in-windows) and [Steam downloads](https://help.steampowered.com/en/faqs/view/4F9E-6328-E9B8-47F9). These are guidance, not benchmark results for this app.
