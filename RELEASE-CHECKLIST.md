# Release checklist — 2.2.0

Status: **final release build prepared 2026-12-10 from branch `claude/2.2.0-known-issues`, after RC1 (2026-12-09); live-tested except the items marked not done** (one Windows 11 PC, one NVIDIA GPU, Among Us as the test game; service tests with the app restarted as Administrator). Pushing and publishing are the project owner's decisions.

## Automated

- [x] `release.ps1`: **1,609 app checks and 102 installer checks** passed, and `verify-release.ps1` verified hashes, versions, the portable ZIP (now with `LICENSE`), source exclusions and the 8-file installer payload (2026-12-09).
- [x] **Windows build and checks** passes on the pull request.

## Live checks (Windows 11 test PC)

Carried over from 2.1.x:

- [x] A real game boost restores itself when the game closes: Among Us in Performance; Firefox and Wallpaper Engine paused, all resumed and the journal cleared when the game closed (2026-12-09).
- [ ] PID reuse during a restore; the automatic restore retry; Stop tracking.
- [ ] **Switch to Balanced**, including the new "Delete leftover power plan?" confirmation.
- [x] The helper restores a boost after the app is ended abruptly: app process killed mid-boost; the helper resumed all 452 paused Firefox threads and cleared the journal within a second (2026-12-09).
- [ ] Optional: Narrator reads the Recovery button and rows, and the new Administrator banner.

New in 2.2.0:

- [x] Without Administrator, the Booster page names the service controls: 2 in Open and Performance, 9 in Ultimate (with Windows Update and the four updaters) (2026-12-09).
- [x] Activity names skipped services, e.g. "Windows Search indexing (WSearch): skipped without changes" (2026-12-09).
- [x] **Restart as Administrator** relaunches elevated (UAC approved by the owner, 2026-12-09).
- [x] Declining the prompt continues with standard access: the app stayed open, showed "Continuing with standard access" and logged the decline (RC1, 2026-12-10).
- [ ] **Found:** after **Restart as Administrator**, updating fails with "A running LAWMURF process could not be verified". Standard-access setup can't inspect the elevated app, and the message doesn't say to exit it from the tray. **Fixed and re-tested live (2026-12-09):** standard-access setup couldn't read the elevated app's modules to confirm its path. It now uses the limited path query, and with the app running as Administrator it closed the app and updated (settings and 40 games kept). If it ever can't close the app, it says to choose Exit app.
- [x] Updating with the fixed build after exiting the elevated app kept settings; on exit the app cleared the pending Windows Search record (2026-12-09).
- [x] As Administrator in Performance: `WSearch` stopped during the game and running again when it closed; `DiagTrack`, already disabled, was left alone (Among Us, 2026-12-09).
- [x] As Administrator in Ultimate (Among Us, 2026-12-09): `BITS` stopped during the game and running again afterwards. `wuauserv`, `DoSvc`, `DiagTrack` and the Edge, Google and Mozilla updaters weren't running and were left alone. Adobe was reported as not installed.
- [x] **Found and fixed:** Windows Search took longer than 4 s to stop and to start. The boost reported an error, and the restore stayed pending with Search already running again. Now a stop or start that Windows has accepted counts as done (`9d7b6fd`). Re-tested with the fixed build (Ultimate, Among Us, 2026-12-09): `WSearch` and `BITS` stopped during the game, both running again afterwards, and nothing was left pending.
- [x] `DoSvc` running at game start: stopped during the game, running again afterwards (RC1, Ultimate, as Administrator, 2026-12-10).
- [x] `wuauserv` running during an update check: left running with "Windows servicing or a pending restart was detected; Windows Update left running." In 17 minutes it never ran while the update workers were idle (it stopped by itself first), so stopping and restarting `wuauserv` itself wasn't observed live. It uses the same stop and restart code as `WSearch`, `BITS` and `DoSvc`.
- [x] **Limitation found:** during the update check, the app stopped `WSearch`, and Windows started it again about a second later (`SearchIndexer` started at 15:29:10). Restore found it running, which is correct, but Activity only said "applied". Known issue for the notes: pausing Windows Search may not stick while Windows is installing updates.
- [x] An updater that is installed but not running changes nothing (Edge, Google, Mozilla); one that isn't installed is reported as not installed (Adobe) (2026-12-09).
- [x] Wallpaper Engine is paused (28 of 28 threads) and resumed (2026-12-09).
- [ ] Widgets and iCloud are paused and resumed (not running on the test PC).
- [ ] On a PC with two GPUs: the GPU choice appears in Games, shows in Settings > System > Display > Graphics, and is put back on untick, game removal and uninstall.
- [x] On a single-GPU PC it's hidden (RTX 4070 only, 2026-12-09).
- [x] Upgrade from 2.1.1 keeps settings and tracked games and adds `LICENSE`: 40 tracked games kept, receipt lists 10 files including `LICENSE` (2026-12-09).
- [x] Setup removes leftover `LawmurfTweaks-Uninstall-*` folders from earlier uninstalls: all 10 on the test PC were removed by the upgrade (2026-12-09).
- [x] Uninstall with the app running as Administrator (RC1, 2026-12-10): setup closed the app; the app folder, shortcut, startup entry and Installed apps entry were removed; no `LawmurfTweaks-Uninstall-*` folder was left in `%TEMP%`; settings, 40 tracked games and the data folder were kept; all 23 existing Windows graphics preferences were unchanged (the app had set none).
- [ ] Uninstall with the temporary folder deliberately locked (not tried).
- [x] Reinstall after uninstall: RC1 files, settings and games kept; the app opened straight to the Booster page. **Wording issue (predates 2.2.0):** setup's last page still says "Open it to complete first-time setup" when kept settings already have setup completed.
- [x] Benchmark (RC1, 2026-12-10, standard access): the FFXIV benchmark isn't installed on this PC, so 3DMark Time Spy was used, with 3DMark's own scores, one run each. Off 15,515 (GPU 17,462, CPU 9,508); Ultimate 15,585 (17,484, 9,649); Performance 15,673 (17,537, 9,784). Run in that order, and scores rose with each run, so warm-up may explain it: no meaningful difference. Each boost restored itself.
- [ ] Benchmark compared with 2.1.1 (not done).
- [x] **Problem found:** the FPS recorder can't follow Time Spy, which starts a new `3DMarkTimeSpy.exe` for each test, so recording failed after 4 seconds. The failure then showed a modal "Action could not be completed" box over the full-screen benchmark, which took focus: one run stalled in Graphics Test 1, and the next was rejected as "Windowed mode". Fixed after RC1: while a game runs and the app isn't the active window, a recording failure goes to the status line, Activity and the non-activating corner popup instead of a modal box (3 new checks; 1,612 app checks pass).
- [ ] Live re-test of that fix (2026-12-10, fixed build over RC1, standard access, recording started from the app during a Time Spy run): **not exercised.** Both times, recording *started* after the Windows permission prompt was approved, so the failure path never ran.
- [x] **Problem found in the re-test:** after the permission prompt closed, LAWMURF Tweaks stayed in front of the full-screen benchmark (seen every second for 40 s), and Time Spy hung in its demo both times. The tester couldn't close it and had to restart Windows. Starting a recording mid-game without Administrator, which needs the prompt, isn't safe with a full-screen game. Installed app and settings were put back to RC1 afterwards.
- [x] Tried and dropped: handing focus back to the game after the prompt. A live check with a windowed test program showed the app is already in front when recording starts (as it is whenever recording is started from the app or its tray menu), so the change never ran. The hangs needed recording to be started behind a full-screen game, which only the test automation did. Listed in the notes as a known issue instead: start recording before going back into a full-screen game.
- [x] Changing mode during a boost restored the old mode's changes and applied the new mode straight away, and closing the game restored it cleanly.
- [ ] Optional: Windows 10 install, boost and restore smoke test.

## Release

- [x] Pre-release: RC1 notes, manifest status and hashes filled in; files copied to `releases\2.2.0\` (2026-12-09).
- [x] Published the pre-release **LAWMURF Tweaks 2.2.0 RC1** from tag `v2.2.0-rc.1` (commit `7f7ce75`, **Windows build and checks** passed) on 2026-12-09, with the tested files uploaded by hand. The downloaded assets match `SHA256SUMS.txt`, and 2.1.1 stays the latest release.
- [x] Final notes, `ReleaseDate` 2026-12-10 and manifest status set; release rebuilt with the recording-error fix (2026-12-10): `release.ps1` passed **1,612 app checks and 102 installer checks** and verified the packages; hashes put in the notes, then `release.ps1 -RefreshSourceOnly` rebuilt the source ZIP, hash list and manifest.
- [ ] Merge the pull request, tag `v2.2.0` from main and publish with the files in `releases\2.2.0\`, on the owner's go-ahead.

# Release checklist — 2.1.1 Recovery fixes

Status: **unsigned release candidate, built from 8211c22 on 2026-12-09**. Pushing and publishing are the project owner's decisions.

- [x] `build.ps1 -Test` passes on Windows, including the new Recovery checks (badge "!" on an unreadable record, Recovery button name, hidden older-record note, skipped priority and service wording, Ultimate Performance plan name): **1,502 app checks and 87 installer checks** in `release.ps1`.
- [x] **Windows build and checks** passes on the pull requests (#2, #3).
- [x] Live on the Windows 11 test PC: setup updated an installed 2.1.1 test build ("Update / repair") and kept settings and 40 tracked games. An earlier 2.1.1 test build was installed over the previous version the same day, also keeping them. No recovery record was pending either time.
- [ ] Live: a boost restores itself after the game closes, and Recovery shows the expected rows. Only a manual boost with no game was tested (0 tweak records; power plan kept and restored as unchanged).
- [x] Live: the shutdown log shows "Booster closed" once, and startup logs "Booster opened." without "Waiting for setup".
- [ ] Optional: Narrator reads the Recovery button and rows correctly.
- [x] Fill in the SHA-256 hashes in RELEASE-NOTES.md from the tested files.
- [ ] Rebuild only the source ZIP from the final commit, update its line in `SHA256SUMS.txt` and `release-manifest.json`, then tag `v2.1.1` and upload the tested files.

# Release checklist — 2.1.0 recovery revision

Validation date: **2026-12-07**. Status: **published 2026-12-07 as an unsigned release (build 2h)**. The owner confirmed the licence, publisher name and unsigned release on 2026-12-07, then pushed `main` and the `v2.1.0` tag, published the GitHub release and turned on private vulnerability reporting.

## Automated candidate checks

- [x] `build.ps1 -Test`: **1,492 app checks passed** for build 2h.
- [x] `build-installer.ps1`: **87 installer checks passed**, including the physical junction fixture and verification of all seven embedded files.
- [x] Independent review of the first 2h draft: the game QoS restore was OK. One P1 was found in plan deletion: a user's plan with the same name could be deleted. The fix deletes only a plan whose recorded ID matches, and the author's fixtures cover it.
- [ ] Independent review of the final recorded-ID plan-deletion fix.
- [x] Second reviewer: a fresh rebuild of the source differed from the candidate only in build stamps. No new code findings were reported.
- [x] Release packaging used the exact live-tested app and installer without rebuilding. `verify-release.ps1` checked the hashes, versions, portable ZIP, source exclusions and installer payload.

## Live checks on one Windows 11 PC (5–7 December 2026)

- [x] Upgrade from 2.0.0 shows the upgrade wording and keeps settings and tracked games (2h and 2g).
- [x] Repair while the app is running (2f).
- [x] Uninstall removes the program folder, uninstall key, Run value and shortcut, and keeps the data folder (2h).
- [x] Boost restores itself after the game closes: 4/4 targeted and 6/6 boosted benchmark runs, with no journal left (2h). Watchdog-marker clearing wasn't reported separately.
- [x] App FPS recording with a real DirectX game: recording 041e75d1, 162.27 average FPS, valid (2h).
- [x] The session power plan is copied from the user's plan, with DC settings unchanged, and is deleted on restore (2f).
- [x] Settings save when changed in the settings dialog, custom mode and manual mode (2f). UI Automation toggles are covered by automated tests only. Not tested with a screen reader or Voice Access.
- [x] Protected programs are refused as games, and a saved `cmd.exe` starts no session (2g).
- [x] Setup stops and keeps a pending recovery record (2g, rated Partial because the log wording contradicted itself). The 2h log change wasn't rechecked.
- [x] FFXIV benchmark showed no meaningful difference. Earlier build: 24 PresentMon FPS runs covering all modes. 2h: 9 score-only runs without Open, P +1.36% and U +0.43%.
- [ ] PID reuse during a restore (automated fixture only).
- [ ] Automatic game-restore retry on real hardware (automated fixture only).
- [ ] **Switch to Balanced** removing the recorded temporary plan on 2h (automated fixture only).
- [ ] Stop tracking (automated tests only).
- [ ] The helper restores a second boost after the app is ended abruptly (2h; not run live).
- [ ] Upgrade while 2.0.0 has a change it can't restore.
- [ ] Superposition, and a PresentMon FPS comparison between modes on 2h (these needed Administrator prompts).
- [ ] Clean-machine install, Windows 10, and the 39 Windows compatibility rows not yet tested in item 3.

## Release preparation

The source ZIP is built from the release commit, so it includes `LICENSE`. The app, installer and portable ZIP are the tested 2h files and aren't rebuilt.

- [x] Release wording prepared for an unsigned 2.1.0: the release notes say it isn't code-signed and list the SHA-256 hashes of the installer, portable ZIP and app (2026-12-07).
- [x] Licence, publisher and support wording added: MIT licence (copyright LAWMURF), publisher LAWMURF, support through GitHub Issues, and SECURITY.md pointing to private vulnerability reporting, which is turned on after the push (2026-12-07).
- [x] Before pushing, the project owner confirmed (2026-12-07) the MIT licence with "Copyright (c) 2026 LAWMURF", the publisher name LAWMURF and releasing 2.1.0 unsigned. Once the repository is public, the licence can't be withdrawn from copies people have already taken.
- [x] Pushed `main` and the `v2.1.0` tag (commit `62bff38`). **Windows build and checks** passed on that commit: [run 47927508889](https://github.com/lawmurf-tech/LAWMURFTweaks/actions/runs/47927508889) (2026-12-07).
- [x] The repository is public and Issues are turned on (checked 2026-12-08).
- [x] Private vulnerability reporting is turned on (checked 2026-12-08).
- [ ] Set the repository's **Watch** setting to include security alerts so reports reach the owner. This is a per-account setting and couldn't be checked from the repository.
- [x] Published the GitHub release **LAWMURF Tweaks 2.1.0** from the `v2.1.0` tag on 2026-12-07, with the tested files uploaded by hand: the installer, portable ZIP, source ZIP, `SHA256SUMS.txt` and `release-manifest.json`. **Prepare draft GitHub release** wasn't used, because it rebuilds from source and its files wouldn't match the tested hashes.
- [ ] Next build: ship `LICENSE` in the installer and portable ZIP. 2.1.0 ships only `README.md`, which names the MIT licence but doesn't contain its text, and the MIT licence asks for the copyright and permission notice to go with every copy. Add `LICENSE` to the payload list in `installer/InstallerCore.cs` (`PayloadNames`), `build-installer.ps1`, `package.ps1` and both lists in `verify-release.ps1`, and update the "seven embedded files" wording. 2.1.0 stays as published, because rebuilding it would change the tested hashes.
- [ ] If the app is ever signed, build the installer from the signed app, sign the installer, regenerate the archives and hashes, update the release notes and re-run `verify-release.ps1`.

---

# Release checklist — 2.0.0 gaming performance revision

Validation date: **2026-11-05**. Status: **unsigned candidate, verified locally**. The revised application suite passed **1,264 checks**, and installer staging passed **74 checks** (1,338 total). The earlier 133-control candidate has been replaced by the gaming-focused 81-control catalogue. Mutation tests use fakes or isolated staging: no host boost, host installation, UAC prompt, live game benchmark, signing or publication was performed. Older validation records below are historical.

## Code review before source push

- Fixed game-timer and background EcoQoS restoration races: an unrelated flag change between read and compare/write now retains the journal until the owned state is restored or ownership has actually changed.
- Fixed automatic/manual and Manual recommended save failures so the in-memory monitoring policy and manual selections roll back with the failed settings write.
- Added six regression checks for those cases; the full release pipeline passed 1,264 application and 74 staging checks. Actual native mutations remain fake-only.

## Automated candidate checks

- [x] Application and test compilation; complete suite **1,264 checks passed** for the current 81 controls and mode policies.
- [x] Every active entry has a game-resource/input-continuity mechanism and source; unrelated desktop/privacy controls, clipboard clearing, Explorer suspension, Game Desktop and four service targets are absent from new requests.
- [x] Retired/unknown saved preferences are filtered at BoostService.Start and application-load boundaries without mutating old recovery records. Legacy registry, shell and service journals still restore.
- [x] All 81 controls participate in the common catalogue and all three automatic modes. Actual tab editing, per-mode save/reset/cancel, app exceptions, per-game overrides, idle preview, stale controls and save rollback covered.
- [x] **Nine new AC power policies** use an injected copied-plan backend: original and copied DC values preserved; individual unsupported/no-op controls, read/write verification, post-write rollback, partial-copy recovery, intervening/later user plan choices and final copy cleanup covered.
- [x] **Two new game-process policies** use fake native adapters: memory Normal (5) and timer-request flag ownership, same-process identity, apply races, no-ops, access failure, partial mutation, recovery/retry and cooperation with game QoS covered. No live process policy mutation occurs.
- [x] Active gaming registry preferences retain exact type/absence/data snapshots, pre-mutation journaling, write verification, later-edit preservation, tamper rejection and recovery tests. Retired registry preferences can restore but cannot be newly applied.
- [x] Production tab layouts rendered at minimum width; all active controls reachable in the main tabs and detailed mode editor. RAM popup renders retain prominent net MB reductions and normal/long-name layout checks. Hidden renders do not establish visible-window/keyboard/gameplay compatibility.
- [x] **74 installer staging checks passed**, including previous 1.9.5/legacy receipts, ownership conflicts, rollback, uninstall and data preservation. Physical junction capability fixture **skipped: Access denied**; not counted as passed.
- [x] Final versions/hashes, exact seven-file portable payload, pinned recorder bytes, source exclusions and embedded installer extraction verified. Inventory included in every package. Current results/hashes recorded in dist/release-manifest.json and dist/SHA256SUMS.txt.

## Candidate integrity record

| Component | Result |
|---|---|
| Application / installer | 1,264 / 74 checks passed; fake native mutations and staging fixtures. |
| Catalogue | 81 controls; 65 earlier entries retired and 13 gaming controls added. |
| Tabs | Game 5, CPU & Power 14, Memory 3, Input 5, Recording 3, Apps 49, Services 2, plus All/Selected. |
| Version | 2.0.0.0 app and installer, matching VERSION. |
| Power policies | AC writes to an owned copy; no writes to original/DC indexes. Explicit High performance selection can choose a base with a different battery policy. |
| Junction fixture | Skipped after Access denied; independent check pending. |
| Actual game/thermal effects | Not benchmarked. Mechanism documentation and test counts are not FPS evidence. |
| Signing / publication | Unsigned; no GitHub publication or remote CI execution. |

## Independent Windows and game checks

- [ ] Compare each advanced power setting with defaults on supported Windows 10/11 hardware, including hybrid CPUs, thermal/power limits, battery transitions, Modern Standby, PCIe and wireless driver support.
- [ ] Verify Game Mode/capture preference effects and restoration before/after component or game relaunch; automatic changes made after detection must not be assumed effective on that launch.
- [ ] Exercise protected games, process restarts/PID reuse, unavailable APIs, later edits, forced exits and old-journal recovery on real systems.
- [ ] Test visible tab navigation, keyboard/screen-reader access, high DPI, tray controls, UAC and non-activating RAM popups during actual gameplay.
- [ ] Complete signed installer/update/uninstall/startup checks and repeated comparable game benchmarks before making performance claims.

---

## Historical 1.9.5 validation record

# Release checklist — 1.9.5

Validation date: **2026-11-05**. Status: **unsigned release candidate, verified locally**. The 1.9.5 release pipeline passed **999 application checks and 66 installer staging checks**. Native process-policy mutations use fakes; no host installation, UAC prompt, live game benchmark, publisher signing or GitHub publication was performed. Previous-version results remain historical records.

## Automated 1.9.5 candidate checks

- [x] Application build and complete suite: **999 checks passed**, including 73 distinct controls, 49 app groups and all three mode policies.
- [x] **41 background resource checks** exercise reversible CPU/memory/EcoQoS policies through fakes: foreground/game/protected-family exclusions, current-session and PID/start-time identity checks, journal-before-mutation, later-edit preservation, focus restoration/reapplication, failed restoration and unavailable support.
- [x] Pause/resource targets share a snapshot; suspended identities do not also receive resource controls. Existing one-shot, pressure-aware working-set trimming remains covered.
- [x] **38 quality-of-life checks** cover per-game default/override modes, app-family exceptions, search/category filtering, saved manual settings, baseline actions and stale control guards. Games Set executable/Remove actions cannot change the library after boosting begins.
- [x] Hidden production UI renders cover minimum supported layouts, larger targets, reachable results, game mode pickers and recording actions. No live window focus or keyboard-only navigation claim is made by renders.
- [x] **27 recording stability checks** cover baseline pin/clear behavior, CSV export, retained archives, transactional history updates, index recovery and at least 80% valid resource-counter coverage. New process-policy and recording tests perform no live game tuning or UAC interaction.
- [x] Installer staging suite: **66 checks passed**, including bundled recorder/license, legacy-receipt upgrades, ownership conflicts and uninstall/data preservation. The physical junction fixture was explicitly skipped after **Access denied** and is not counted as passed.
- [x] `release.ps1` verified 1.9.5 executable/installer/package versions, SHA-256 hashes, the exact six-file portable payload, pinned PresentMon bytes, source private-data exclusions and standalone embedded installer extraction. No host installation was performed.

## 1.9.5 candidate integrity record

| Component | Recorded result |
|---|---|
| Application | **999 checks passed**; native process-policy mutations use fakes. |
| Installer | **66 staging checks passed**; no host installation. |
| Combined automated checks | **1,065 passed.** |
| Portable/source archives and embedded setup payload | Passed: exact portable contents, private-data exclusions, matching versions/hashes and standalone embedded extraction verified for 1.9.5. |
| Physical junction capability fixture | Skipped: Access denied; not counted as a pass. Live validation remains pending. |
| Bundled recorder | PresentMon 2.6.0 x64 packaged bytes match the official pinned SHA-256; MIT notice included. |
| Live game performance | Not benchmarked. Mode/action counts are not FPS evidence. |
| Publisher signing | Not performed; candidate is unsigned. |
| GitHub CI/publication | No remote execution or publication claimed by local packaging. |

## Independent 1.9.5 Windows/game checks

- [ ] Exercise Open with visible work/browser apps, foreground switching, multiple windows and supported helpers. Owned resource priorities should restore on focus; eligible background work can be managed again after focus loss.
- [ ] Exercise Performance while using Discord/music/calls, and Ultimate with optional apps/unsaved work. Verify only eligible groups change and game, Windows, security, driver, launcher and anti-cheat processes remain available.
- [ ] Compare repeated identical game scenes with no boost and each mode. Record hardware, settings, frame cap, average FPS, frame times, background load and temperatures. Measure before attributing a substantial gain to the new policies.
- [ ] Verify Windows 10/11 resource API availability, access denials, pending recovery, app/PID restart, later user edits and precise restoration.
- [ ] Exercise Start/Stop recording, approved/declined UAC, game exit during startup, helper cleanup and tray mode. Pin/clear an unboosted baseline and check positive/negative comparisons plus missing-counter messages.
- [ ] Check per-game overrides and keep-app exceptions with real installations; test migration, keyboard-only navigation, high DPI, scrolling and popup focus behavior.
- [ ] Complete clean-machine install/update/repair/uninstall, startup, publisher signing and the general public-distribution checks retained below.

## Historical 1.9.0 validation record

Validation date: **2026-11-04**. Status: **unsigned release candidate, verified locally**. Automated mutation checks use isolated fixtures and fakes; no host installation, live game benchmark or publisher signing was performed. Historical results below describe their named versions.

## Automated 1.9.0 candidate checks

- [x] Application build and complete test suite: **816 checks passed**, including recorded tweak states, retained recording files, duration-weighted RAM/CPU/GPU comparisons, exclusion of post-game idle samples, FPS parsing, helper argument validation and production UI layouts. Native mutations use fakes; tests do not launch a live recording helper, UAC prompt or game. Resource lifetime uses an isolated owned test process.
- [x] Installer staging suite: **66 checks passed**, including bundled recorder files/notices, upgrades from older receipts, conflicting unowned files and receipt-specific uninstall. The physical junction capability fixture was explicitly skipped after **Access denied** and is not counted as a pass.
- [x] Larger selection controls remain reachable through the scroll extent at minimum window size; all 58 actions and automatic mode selections are checked in production layout renders.
- [x] Shared desktop notification layout renders without showing a window. Popup properties disable activation and taskbar entries; persisted game summaries, popup migration and recorder/scenario editing locks are checked.
- [x] Fake-platform RAM checks cover a single session-start pressure check, no recurring trim, successfully paused targets, protected/foreground/game exclusions, identity races, unavailable measurements and skipped actions.
- [x] FPS fixture checks require valid frame data and a matching executable/scenario baseline; absent/invalid capture, lower FPS and mixed sessions do not invent gains or replace a valid baseline.
- [x] `release.ps1` verified candidate SHA-256 hashes, executable/installer versions, exact portable contents, source private-data exclusions and standalone embedded payload extraction for 1.9.0.

## 1.9.0 candidate integrity record

| Component | Recorded result |
|---|---|
| Application | 816 checks passed; native mutations use fakes. |
| Installer | 66 staging checks passed; no host installation. |
| Combined automated checks | **882 passed.** |
| Physical junction capability fixture | Skipped: Access denied; not counted as a pass. Live validation remains pending. |
| Standalone embedded installer payload | Version and SHA-256 verification passed for 1.9.0 without installation. |
| Portable/source archives and artifact hashes | Passed: portable contents match the tested build, source excludes private/generated data, and artifact versions/hashes match. |
| Included recorder | Official PresentMon 2.6.0 x64 SHA-256 and Intel Authenticode signature verified; console help runs without extra runtime installation. License included. |
| Live PresentMon capture and game performance | A standard-access trace smoke attempt was denied by Windows; no game frames were captured or benchmarked. Elevated recording-helper/UAC behavior requires independent live validation. Parser/comparison tests use fixtures. |
| Clean-machine installation, startup, tray and UAC | Not performed by the automated release checks. |
| Publisher signing | Not performed; application and setup are unsigned candidates. |
| GitHub CI/draft workflow | Prepared locally; not executed or published on GitHub. |

## Independent 1.9.0 Windows/game checks

- [ ] Verify included PresentMon capture through Start/Stop in toolbar/tray on Windows 10/11. Exercise approved/declined UAC, game exit during startup, helper cleanup, standard/administrator accounts and recording while the app is hidden. Failed tracing must leave boosting/restoration usable.
- [ ] Record an unboosted baseline and repeated equivalent boosted runs; check positive and negative comparisons and no-baseline/no-capture messages. Keep resolution, game settings, frame cap and benchmark route consistent.
- [ ] Verify RAM pressure behavior on low- and high-memory systems; compare working-set results against observed processes and check resume/page-reload behavior.
- [ ] Confirm popups take no keyboard focus, close cleanly, work from tray mode and respect available monitor work areas. Check borderless and exclusive fullscreen games separately.
- [ ] Verify live keyboard-only navigation, high-DPI selection targets and scrolling on supported Windows display configurations.
- [ ] Check game exit, game/process restart, switching games/modes, manual Restore, pending recovery and app exit while a capture is active.
- [ ] Complete signing, install/update/uninstall, startup, UAC, high-DPI, accessibility and independent game checks listed in the historical general checklist below.

## Historical 1.8 validation record

Validation date: **2026-11-04**. Status: **unsigned release candidate, prepared locally for GitHub**. Automated mutation/installer tests use isolated fixtures and fake integration. They do not establish live Windows/game performance.

## Code review before source push

- Fixed game-timer and background EcoQoS restoration races: an unrelated flag change between read and compare/write now retains the journal until the owned state is restored or ownership has actually changed.
- Fixed automatic/manual and Manual recommended save failures so the in-memory monitoring policy and manual selections roll back with the failed settings write.
- Added six regression checks for those cases; the full release pipeline passed 1,264 application and 74 staging checks. Actual native mutations remain fake-only.

## Automated candidate checks

- [x] Application build and tests: **741 checks passed**.
- [x] Installer staging suite: **58 checks passed**. The physical junction fixture was denied by the restricted environment, explicitly skipped and not counted as passed.
- [x] Mode policies cover 37 / 28 / 7 app groups; Discord/communication exclusions, graphics/driver protection, visible-window families and foreground/game exclusions are exercised.
- [x] Background lifecycle checks cover newly started apps, one attempt per process identity, PID reuse/races, journaling before pauses, restoration failure and restore-before-mode-switch ordering.
- [x] Existing setup migration requires mode review. Inspection-only Finish persists the reviewed mode; failed persistence rolls back setup and mode. Hidden launch is blocked while review is pending.
- [x] Production renders cover three modes and all 58 controls at minimum size, five first-run pages, Settings, Competitive guide and My rig.
- [x] Read-only native snapshots, pure input/QoS policies, fake recovery/watchdog generations and preservation of later user edits remain covered. No live process pause, game boost, installation or UAC prompt is executed by these checks.
- [x] Seven PowerShell build/release scripts parse successfully. GitHub workflow files have been reviewed locally; actual repository-hosted execution remains pending.
- [x] Final archive, SHA-256, version and standalone installer extraction verification passed through `release.ps1`.
- [x] A fresh extraction of the GitHub source archive built successfully and passed all 741 app checks without relying on the existing workspace outputs.

## Candidate integrity record

| Component | Recorded result |
|---|---|
| Application | 741 checks passed; native mutations use fakes. |
| Installer | 58 staging checks passed; no host installation. |
| Combined automated checks | **799 passed.** |
| Embedded installer payload | Version and SHA-256 verification passed for 1.8.0. |
| Final portable/source archives and checksums | Passed: portable files match the tested build; source excludes data/generated outputs; artifact hashes and versions match. |
| Standalone setup without adjacent configuration | Passed: three embedded payload files extracted without installation and matched the tested build hashes. |
| Physical junction fixture | Skipped: Access denied. Live validation remains pending. |
| GitHub CI/draft workflow | Prepared locally; not executed or published on GitHub. |
| FPS/latency or frame-time improvement | Not measured. No performance gain claimed. |
| Publisher signing | Not performed. |

## Independent Windows/game checks

Use isolated Windows 10/11 x64 machines or VMs. Record the Windows version, app version, game/settings and outcome for each scenario.

- [ ] Fresh per-user installation, prerequisite handling, shortcuts and Installed apps entry under a standard account.
- [ ] First-run and legacy mode review: Cancel, Back/Next retention, keyboard navigation, standard/administrator choice and declined UAC.
- [ ] Ultimate with optional apps and unsaved documents: only eligible groups pause; Windows, game, audio, driver, launcher, anti-cheat and protected recording processes remain usable; Restore returns paused work.
- [ ] Performance with Discord voice, Spotify and NVIDIA/AMD tools; verify they keep working while eligible browser/work/sync apps pause.
- [ ] Open with visible and tray-only sync/download utilities; verify visible app families stay responsive and selected windowless utilities resume.
- [ ] App launches during a session, Alt-Tab, game restart, game switch, mode switch, manual Restore, pending recovery, crash recovery and exit. Check active accessibility features remain intact.
- [ ] Compare repeated identical competitive-game runs with Open, Performance, Ultimate and no boost. Record average FPS, 1% lows/frame times, latency if measured, temperatures and background load. Keep a mode only where evidence supports it.
- [ ] Supported/native game QoS, Above normal priority, PID reuse and exact restoration; protected/unsupported operations skip cleanly.
- [ ] Administrator service pauses, dependants, declined elevation and later relaunch; no antivirus, anti-cheat or driver service is stopped.
- [ ] Tray Open/Boost/Restore/Settings/Exit, reopen by shortcut, exit during in-flight work and failed restoration.
- [ ] Startup opt-in, sign-out/in, visible/hidden launch, disable startup and verify removal of the app-owned Run entry.
- [ ] Upgrade/repair/uninstall while hidden or active; graceful shutdown, recovery helper completion, data preservation and no forced termination.
- [ ] Interrupted update, invalid installation paths and actual directory-junction/reparse fixtures.
- [ ] My rig on a second PC, unavailable hardware data, high DPI and keyboard-only operation.

## GitHub and public-distribution checks

- [ ] Choose repository, publisher identity, license and support/security contact. Source packaging does not choose a license on the owner's behalf.
- [ ] Push reviewed source, run the prepared Windows CI and record its result. GitHub workflow execution is not claimed by local checks.
- [ ] Sign/timestamp the application with the publisher's trusted Authenticode certificate, build the installer using that signed app, then sign/timestamp setup last.
- [ ] Regenerate archives, hashes and manifest for the exact final signed bytes; verify both signatures and standalone extraction again.
- [ ] Complete independent Windows/game checks above, review notes/assets and create/review a draft prerelease before publication.

Signing does not promise immediate reputation. See [Microsoft's publisher guidance](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation). The default build pipeline deliberately labels its unsigned artifacts as candidates.

## Historical 1.7 validation record

Validation date: **2026-11-04**. Version: **1.7.0**. Build status: **unsigned release candidate**.

| Component | Recorded result |
|---|---|
| Application — `build.ps1 -Test` | 681 checks passed. |
| Installer — `build-installer.ps1` | 58 staging checks passed. |
| Combined automated checks | **739 passed.** |
| Embedded payload | Version and SHA-256 bundle verification passed for 1.7.0. |
| Standalone setup without sidecar configuration | Not yet recorded for 1.7. |
| Portable ZIP | `LawmurfTweaks-v1.7.0-booster-win-x64.zip` created from the program-file allowlist. Final candidate hashes are generated separately. |
| Layout checks | Five setup pages, two Settings pages, seven guide entries across four pages and the 58-control minimum-window grid passed. |
| Game QoS and priority | Pure/fake policy, journaling, process inclusion and independent priority persistence checks passed. No native process QoS change is claimed by these tests. |
| Physical junction fixture | **Skipped: sandbox Access denied when creating the fixture. Not counted as a pass.** The live junction scenario remains pending. |
| Live installation, logon, tray, UAC and game behaviour | Not claimed by fixture tests. Clean-machine gates remain pending. |
| Publisher signing | Not performed. Public-distribution gates remain pending. |

The reproducible build/test/package workflow is available in `release.ps1`. Record the final component results above; recreate hashes after any later signing or packaging change.

## Historical 1.6 validation record

Validation date: **2026-11-04**. Version: **1.6.0**. Build status: **unsigned release candidate**.

| Component | Recorded result |
|---|---|
| Application — `build.ps1 -Test` | 592 checks passed. |
| Installer — `build-installer.ps1` | 58 staging checks passed. |
| Combined automated checks | **650 passed.** |
| Embedded payload | SHA-256 bundle verification passed. |
| Standalone setup executable | `--verify` passed without an adjacent runtime configuration file. |
| Layout review | Three first-run pages, two Settings pages, Booster, populated My rig and installer preview inspected through hidden renders. |
| Physical junction fixture | **Skipped: Access denied when creating the fixture. Not counted as a pass.** Reparse guards were reviewed in source; the live junction scenario remains pending. |
| Live installation, logon and tray interaction | Not executed against the host. Clean-machine gates remain pending. |
| Publisher signing | Not performed. Public-distribution gates remain pending. |

The reproducible build/test/package workflow is available in `release.ps1`; the table records the component results from final integration. Candidate artifact checksums are generated by the release pipeline. Recreate checksums after any later signing or packaging change.

The remaining clean-machine and publisher gates above are intentionally unchecked. Automated fixture results do not claim live Windows installation, startup, tray interaction or game performance validation.
