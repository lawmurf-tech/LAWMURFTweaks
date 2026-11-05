# LAWMURF Tweaks 2.0.0

Prepared on **5 November 2026** as a local, unsigned gaming-performance candidate.

## Review fixes

- Retains game-process and background-resource recovery records when an unrelated flag edit races with restoration; retries preserve that edit.
- Rolls back automatic/manual and recommended-profile changes if saving settings fails.
- Added regression coverage; the reviewed build passed 1,264 app and 74 installer checks.

## Performance-only audit

The active catalogue now contains **81 gaming-focused controls**. Removed **65 entries** from the earlier candidate: 58 desktop/privacy/appearance preferences, clipboard clearing, Explorer suspension, Game Desktop and four service targets without a direct gaming workload justification. Their old selections cannot apply in a new boost. Existing journals retain a compatibility route to restore earlier changes.

Every active control now explains its game relevance and links a primary source. This describes a mechanism, not proof of an FPS gain. Input guards preserve gameplay continuity and pointer behaviour rather than increasing rendering speed. App/service reductions help when there is competing work; idle targets can have little effect.

## Thirteen new gaming controls

- **Nine AC power policies:** CPU minimum/maximum performance, boost mode, energy-performance preference, latency-hint response, frequency ceiling, PCIe link-state power saving, storage idle timeout and wireless power mode.
- **Two game process policies:** restore normal game memory priority when it was lowered, and honour the game's existing timer-resolution requests on Windows 11.
- **Two gaming preferences:** Windows Game Mode and background replay recording.

Power policies modify an owned copy of a power plan, preserve DC/battery values and the original plan, verify writes and report individual unsupported/no-op settings. Higher power use and thermal throttling can make some choices worse. Process policies check PID/creation-time identity, preserve unrelated flags and later edits, and do not reserve RAM or force a timer resolution. Capture/Game Mode preferences may require a component/game relaunch; no restart is forced. Advanced additions remain opt-in.

## Tabs, automatic modes and RAM popups retained

The tabs are **Game, CPU & Power, Memory, Input, Recording, Apps and Services**, plus All and Selected. Every active tweak is directly selectable in Open, Performance and Ultimate performance and feeds the actual automatic game policy. Each mode saves its own selections; per-game overrides and keep-running exceptions retain precedence. Manual choices remain independent. No boost runs while only previewing configuration.

Measured RAM popups retain the large MB readout, before/after working sets, game/mode context and measured-process counts. Zero/off/skipped/unavailable results remain distinct. Net reductions account for measured apps that grow; the number is observed at boost start and can change as pages reload. FPS recordings, pinned baselines and archive retention remain available.

## Candidate files

- `LawmurfTweaks-Setup-2.0.0.exe`: offline per-user installer.
- `LawmurfTweaks-v2.0.0-booster-win-x64.zip`: portable app, inventory and recorder.
- `LawmurfTweaks-v2.0.0-github-source.zip`: complete source, tests, inventory and workflows.

Validation: **1,264 application checks and 74 installer staging checks passed**. Versions, payloads and archive hashes verified. Physical junction testing was skipped after Access denied.

See [FEATURES-2.0.0.md](FEATURES-2.0.0.md) for all controls and sources, and [RELEASE-CHECKLIST.md](RELEASE-CHECKLIST.md) for validation. Native mutation tests use fakes. Live Windows/hardware effects, cooling, actual game performance, signing and publication remain independent checks. No public release is published by this preparation.

---

# LAWMURF Tweaks 1.9.5

This release expands automatic background management and adds per-game choices, app exceptions and recording tools. Its goal is to reduce competing work while gaming. Actual performance changes depend on hardware, the game and background load; no measured FPS gain is claimed by the release build.

- **73 controls:** 18 game/resource controls, 49 app groups and 6 service pauses. New app groups cover Vivaldi, Waterfox, Notepad++, Sublime Text, IntelliJ IDEA, PyCharm, WebStorm, JetBrains Rider, Android Studio, GitHub Desktop, Everything search and MEGA Desktop. Aliases remain part of one app group.
- Three new reversible controls lower eligible background CPU priority, lower memory-page priority and request EcoQoS. Apps remain running. Original values are journaled for the same process instance, foreground families regain owned resource settings, and identifiable later user changes are preserved.
- **Open:** visible apps stay open while eligible unfocused work/browser apps receive resource policies across 40 groups. Its windowless-only pause list grows to 9 utility groups. Communication/music remain protected.
- **Performance:** reviews 40 pause groups, requests game Above normal priority and HighQoS for every game tier, and can apply resource controls to eligible targets that remain running. Communication/music remain protected.
- **Ultimate performance:** reviews 49 pause groups, including optional chat/music, and requests game power, AC core-unparking, priority and HighQoS for every tier. Eligible targets that remain running can receive resource controls.
- Performance/Ultimate retain one initial RAM-pressure check and trim only successfully paused eligible apps at 80% physical memory use or higher. Open leaves working-set trimming off. Competitive selections before exclusions total **64 / 55 / 23** in Ultimate / Performance / Open; selected counts do not establish applied changes or performance gains.
- Search tweaks by title, description or executable. Filter Game, Apps, Services or Selected controls. **Keep apps running** excludes complete supported families from automatic pause/resource policies, and **Games** offers a mode override per tracked executable. A live session line reports successful pause/resource process counts separately from selected controls.
- Pin a valid completed tweaks-off recording as the usual-performance baseline; newer runs do not replace a pinned choice. Export recording summaries to CSV, keep full archive JSON files, and recover completed entries from an unreadable recent index while preserving the original bytes.
- Resource comparisons now require at least 80% valid counter coverage, in addition to duration/sample requirements. Missing, mixed and invalid recordings remain explicit. FPS and RAM/CPU/GPU values describe observed differences between comparable runs.
- The standalone PresentMon 2.6.0 recorder remains included with its license in the installer and portable ZIP. Start/Stop recording, saved tweak states, game-end popups and local-only data remain available.

## Downloads

- `LawmurfTweaks-Setup-1.9.5.exe`: per-user offline installer with the FPS recorder.
- `LawmurfTweaks-v1.9.5-booster-win-x64.zip`: portable program files and recorder.
- `LawmurfTweaks-v1.9.5-github-source.zip`: source and build workflows without personal data or generated outputs. The first source build downloads hash-pinned recording dependencies.
- `SHA256SUMS.txt` and `release-manifest.json`: final artifact integrity and validation records.

Requires Windows 10/11 x64 and .NET Framework 4.8 or compatible newer Framework. This is an unsigned candidate. Automated checks use fixtures and fake native mutations; independent Windows/game benchmarks, UAC and publisher-signing checks remain in `RELEASE-CHECKLIST.md`.

## Updating

Exit portable copies before replacing program files and preserve `Data`. Run the newer setup for installed copies; pending restoration blocks replacement. Games, manual preferences and recording archives stay local and are preserved. Review the expanded mode descriptions and use Keep apps running for automatic exceptions. Resource controls skip unavailable/protected targets and report results in Activity. No service, driver or account-group change is installed for recording.

## Previous release — 1.9.0

RAM optimisation, larger selections and on-screen session feedback are the focus of this release.

- Larger selection rows and checkbox targets make the 58-control grid easier to use. Smaller windows scroll to keep controls reachable.
- Performance and Ultimate request pressure-aware background RAM optimisation once at boost start. Open keeps RAM trimming off. Eligible apps only are considered; game, foreground, Windows, driver, launcher and anti-cheat protections remain.
- RAM results show measured working-set reductions and skipped targets. No system-wide cache purge or repeated trim runs during gameplay.
- Popups show activation, RAM results, restoration and the session result after confirmed game exit. They do not take keyboard focus and can appear while the main window is in the tray.
- Start / Stop recording is available in the top toolbar, tray menu and Performance & FPS. Intel's signed, hash-pinned PresentMon 2.6.0 recorder is included in the installer and portable ZIP with its MIT notice. There is no manual dependency setup. Windows can request permission for the recording-only helper when recording begins; no service or account-group change is installed.
- Every recording saves FPS, system RAM/CPU/GPU averages, whether tweaks were ON/OFF, selected controls, applied action groups and timestamped changes. Recordings remain as individual JSON files even after they leave the compact recent index; FPS-unavailable recordings are retained too. The app exposes recording details and the full recording folder.
- Stop/game-end popups compare matching tweaks-off and tweaks-on recordings. RAM is shown in MB and CPU/GPU usage differences in percentage points, with baseline and recording averages to two decimals and unrounded aggregates stored. Valid FPS requires 300 frame intervals over 10 seconds; resource comparisons need at least 10-second recordings and five valid samples/seconds for each metric. Mixed sessions, missing counters and negative differences are handled explicitly. These are measured differences between runs, not proof of an exact tweak-caused saving.
- Competitive automatic selections now total 49 / 40 / 18 actions in Ultimate / Performance / Open. Applied and skipped results remain separate from selected counts.
- Application, installer and package metadata advance together to 1.9.0. Build/package scripts read the release version from `VERSION`.

## Downloads

- `LawmurfTweaks-Setup-1.9.0.exe`: per-user offline installer.
- `LawmurfTweaks-v1.9.0-booster-win-x64.zip`: portable program files.
- `LawmurfTweaks-v1.9.0-github-source.zip`: source and GitHub workflows without personal data or generated outputs.
- `SHA256SUMS.txt` and `release-manifest.json`: candidate integrity and validation records.

Requires Windows 10/11 x64 and .NET Framework 4.8 or compatible newer Framework. This is an unsigned candidate. Signing, independent Windows/game testing and repeatable frame-time benchmarks remain separate checks in `RELEASE-CHECKLIST.md`. No measured FPS improvement for this app is claimed by the release tests.

## Updating

Exit portable copies before replacing program files and keep `Data`. Run the new setup for installed copies; unresolved recovery blocks replacement. Existing reviewed modes and saved manual choices remain available. Installed data stays in `%LOCALAPPDATA%\LawmurfTweaks\Data`; uninstall preserves it. The recorder is installed automatically. Start/Stop a scene with tweaks off, then repeat with tweaks on, to create a comparison.

## Previous release — 1.8.0

Three automatic boost modes now control optional background activity alongside the detected game's preset.

- **Ultimate performance:** broadest optional-app reduction with 37 eligible app groups, plus available session power, core-unparking, Above normal game priority and High QoS across all game tiers.
- **Performance:** pauses browsers, work and sync apps across 28 groups while keeping Discord, music, calls and listed communication apps available. NVIDIA/AMD tools stay protected.
- **Open:** keeps most apps open and only pauses seven selected sync/download/desktop utility groups when their process family has no visible window.
- Every mode preserves essential Windows components, drivers, launchers, anti-cheat, detected games and foreground app families. Eligible apps are suspended and resumed after gameplay. Ultimate does not terminate essential processes.
- Automatic sessions detect newly started eligible apps. One process snapshot per pass replaces repeated per-name enumeration. PID/start-time checks and journaling guard each pause.
- Mode changes restore the previous session first. Pending recovery blocks replacement; saved manual selections stay independent.
- The mode selector fits above the 58-control grid. Solid black-and-white colours, square corners and the menu without scrolling remain.
- Setup includes the mode choice. Existing users review it once before monitoring, preserving games, manual choices and desktop preferences. Failed saves keep review pending.
- GitHub preparation adds pinned Windows CI, a manual draft-prerelease workflow, issue templates, contribution/security guidance, source packaging, checksums and final archive/payload verification. Workflows are prepared locally and have not run on GitHub.

Five-step setup, optional administrator access, Competitive guide, My rig, tray controls, startup opt-in, data-preserving install/update/repair/uninstall and watchdog recovery remain available.

## Downloads

- `LawmurfTweaks-Setup-1.8.0.exe`: per-user offline installer.
- `LawmurfTweaks-v1.8.0-booster-win-x64.zip`: portable program files.
- `LawmurfTweaks-v1.8.0-github-source.zip`: source and GitHub workflows without personal data or generated outputs.
- `SHA256SUMS.txt` and `release-manifest.json`: candidate integrity and validation records.

Requires Windows 10/11 x64 and .NET Framework 4.8 or compatible newer Framework. These are unsigned release candidates. Publisher signing, clean-machine checks and live competitive-game/frame-time comparisons remain outstanding. No measured FPS or latency gain is claimed. Read `RELEASE-CHECKLIST.md` and `PUBLISHING.md` before public distribution.

## Updating

Exit portable copies before replacing program files and keep `Data`. Run the new setup for installed copies; unresolved recovery blocks replacement. Installed data stays in `%LOCALAPPDATA%\LawmurfTweaks\Data`. First 1.8 launch requires the one-time mode review before automatic boosting. Uninstall preserves user data.
