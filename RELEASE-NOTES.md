# LAWMURF Tweaks 1.8.0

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