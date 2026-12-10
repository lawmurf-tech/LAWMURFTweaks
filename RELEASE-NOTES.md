# LAWMURF Tweaks 2.2.0

**Released 10 December 2026.** Publisher: **LAWMURF**. Licence: **MIT** (see `LICENSE`). This release is **not code-signed**. Report problems on the [GitHub Issues page](https://github.com/lawmurf-tech/LAWMURFTweaks/issues).

2.2.0 makes Performance and Ultimate do more with Windows' own background services, adds three app groups and a per-game graphics choice, and fixes the 2.1.1 known issues. Settings, tracked games and recovery records carry over from 2.1.x.

## What's new

- **Modes now decide which services pause.** Before, the game's type decided this, so Open paused the same services as Ultimate.
  - **Performance** pauses Windows Search indexing and Connected User Experiences (diagnostics) for every game.
  - **Ultimate** also pauses Windows Update, **Delivery Optimization** (update downloads and peer-to-peer uploads) and **BITS** (background downloads for Windows and apps).
  - **Open** is unchanged.
- **App updaters.** Ultimate also pauses the **Microsoft Edge**, **Google**, **Mozilla** and **Adobe Acrobat** updater services during play. You can turn them on in Performance. An updater is paused only when its program is in its vendor's Program Files folder. Updaters usually run briefly; if one isn't running, nothing changes.
- **Administrator reminder.** Service controls need Administrator. When the selected mode includes any and the app isn't running as Administrator, the Booster page names them and offers **Restart as Administrator** or **Not now**. It never appears during a boost, so the Windows permission prompt can't interrupt a game.
- **High-performance GPU per game.** On PCs with more than one graphics adapter, such as many laptops, **Games** can set Windows' graphics preference for a game to High performance. Windows applies it the next time the game starts. Unticking, removing the game or uninstalling the app puts the previous choice back. A choice you make later in Windows Settings is kept.
- **More app groups:** Windows Widgets, Wallpaper Engine and iCloud. Performance and Ultimate can pause them; Open pauses only iCloud syncing when it has no window.

The catalogue has **90 controls** (81 in 2.1.x). See `FEATURES-2.0.0.md` for each one, its source, and the ideas that were considered and left out.

## Fixed

- The installer and portable ZIP now include the MIT `LICENSE`.
- If the uninstaller's temporary folder is locked, it retries for about 20 seconds. A folder left behind by an earlier uninstall is removed the next time setup runs, if it holds only the uninstall helper.
- **Switch to Balanced:** if the app can't confirm it made the leftover "LAWMURF gaming session" plan, it now names the plan and asks whether to delete it, instead of leaving it for you to find in Power Options. The app also records the plan's ID before creating it, so this should no longer happen with new boosts.
- Setup can close the app when it's running as Administrator. Before, updating after **Restart as Administrator** failed with "A running LAWMURF process could not be verified". If setup still can't close it, it says to choose **Exit app**. Found in live testing.
- A slow service, such as Windows Search, is no longer reported as failed when it takes more than 4 seconds to stop, and its restore is no longer left pending while it's starting again. Found in live testing.
- Activity names the service in every line about it (paused, restored or skipped), for example "Windows Search indexing (WSearch): restore checked", instead of "service".
- If recording fails or can't be saved while a game is in front, the app no longer opens a warning box over the game, which pulled full-screen games out of focus. It notes the failure in the status line and Activity, and shows the usual corner popup, which doesn't take focus. Found in live testing (after release candidate 1).

## Testing

Automated: 1,612 app checks and 102 installer checks passed, and the release packages passed final verification.

Live, on one Windows 11 PC with one graphics adapter (2026-12-09):

- The upgrade from 2.1.1 kept 40 tracked games, added `LICENSE` and removed 10 leftover uninstall folders.
- The Administrator reminder listed the right controls in each mode, and Activity named the skipped services.
- A Performance boost with a real game paused and resumed Firefox and Wallpaper Engine.
- Ending the app mid-boost: the helper restored everything.
- **Restart as Administrator** relaunched the app with Administrator rights.
- As Administrator, Performance and Ultimate boosts stopped Windows Search indexing and BITS during the game and started them again afterwards. Services that weren't running were left alone, and Adobe's updater was reported as not installed.
- Setup updated the app while it was running as Administrator, after closing it itself.
- The GPU option stayed hidden on this single-GPU PC.

Live with release candidate 1 (2026-12-10):

- Declining the Windows permission prompt kept the app open with standard access.
- As Administrator, Ultimate stopped Delivery Optimization during the game and started it again afterwards. Windows Update was left running because Windows was installing updates, as designed.
- Uninstalling while the app ran as Administrator closed the app, removed the app, shortcut, startup entry and Installed apps entry, left no temporary folder, and kept settings and tracked games. Reinstalling kept them too.
- 3DMark Time Spy (one run per mode, standard access, so services weren't paused):

  | Mode | Time Spy | Graphics | CPU |
  |---|---|---|---|
  | Off | 15,515 | 17,462 | 9,508 |
  | Ultimate | 15,585 (+0.5%) | 17,484 (+0.1%) | 9,649 (+1.5%) |
  | Performance | 15,673 (+1.0%) | 17,537 (+0.4%) | 9,784 (+2.9%) |

  **No meaningful difference.** The runs were done in this order, and scores rose with each run, so warm-up may explain the small gains. One run per mode can't separate differences this small from normal variation. The boost restored itself after each run.

**Not tested live:**

- the GPU preference on a PC with two graphics adapters;
- stopping and restarting Windows Update itself while Windows isn't installing updates (it was never idle and running during testing);
- a benchmark compared with 2.1.1;
- the fix for recording errors during a game (it's covered by automated checks).

Details are in `RELEASE-CHECKLIST.md`.

## Known issues

- Service controls need the app to run as Administrator. Otherwise they're skipped without changes.
- An updater's own schedule can start it again during a game. The app reports this and doesn't stop it again.
- While Windows is installing updates, Windows can start Windows Search again soon after the app pauses it. The app leaves it running, but Activity still says the pause was applied. Windows Update itself is left running while Windows is servicing.
- Without Administrator, starting a recording shows Windows' permission prompt, which takes a full-screen game out of full screen. Start recording before you go back into the game.
- The FPS recorder follows one game program, so it can't record benchmarks such as 3DMark Time Spy that start a new program for each test. Use the benchmark's own score instead.
- After uninstalling and reinstalling, setup's last page says "Open it to complete first-time setup" even when your kept settings already have it done. The app opens normally.
- The app and installer aren't signed, so Windows SmartScreen may warn about an unknown publisher.

## Checking your download

This release isn't code-signed, so Windows SmartScreen may say the publisher is unknown. Before running a file, check that its SHA-256 hash matches this list. In PowerShell, run `Get-FileHash "$HOME\Downloads\LawmurfTweaks-Setup-2.2.0.exe" -Algorithm SHA256`, changing the folder if you saved the file somewhere else. PowerShell shows the hash in capital letters, which is fine.

| File | SHA-256 |
| --- | --- |
| `LawmurfTweaks-Setup-2.2.0.exe` | `62eec4e13e43e8162a1cc5920c42bc67bc071a5c56e2ec4214911813ae241c0a` |
| `LawmurfTweaks-v2.2.0-booster-win-x64.zip` | `88c3c2456a8b983eb081bd99d7afb2b04d78b36875b44e5a7b90644298eb2f41` |
| `LawmurfTweaks.exe` (inside the installer and the portable ZIP) | `9d2ee0d46c84b164687986fcc47914d1b136f986480e98f2af3c87b7befe588d` |

The source ZIP's hash is in `SHA256SUMS.txt`. It can't be listed here because the source ZIP contains these notes. If a hash doesn't match, don't run the file, and report it on the Issues page.

---

# LAWMURF Tweaks 2.1.1

Prepared on **9 December 2026**. Publisher: **LAWMURF**. Licence: **MIT** (see `LICENSE`). This release is **not code-signed**. Report problems on the [GitHub Issues page](https://github.com/lawmurf-tech/LAWMURFTweaks/issues).

2.1.1 fixes Recovery page bugs listed as known issues in 2.1.0. It adds no new tweaks and doesn't change how changes are made or restored. Settings, tracked games and recovery records carry over from 2.1.0.

## Fixed

- **Sidebar badge.** If the recovery record can't be read, the Recovery badge now shows **!** instead of staying hidden while the page says Recovery needs attention.
- **Screen readers.** The sidebar's Recovery button always has a name, including on the Recovery page, and says "needs attention" when the record can't be read. Rows no longer read out a hidden "Some details weren't recorded" message.
- **Row wording.**
  - A skipped priority row no longer shows a "Boost set" value the boost never applied (for example "Before: High · Boost set: Above normal" now reads "Before: High").
  - A copied plan such as Ultimate Performance shows its name from Windows instead of "Custom plan". The name is read when the row is recorded, so rows saved by 2.1.0 still say "Custom plan".
  - A service skipped because the app wasn't open as Administrator now says so, instead of "Windows blocked this during the boost".
- **Log.** The "Booster closed" recovery message is written once at shutdown, not twice.
- **Booster page during a manual boost.** The status line no longer says "No active boost" while a boost is running, and the game panel says "Boost active · no game detected" instead of "Waiting for a game".
- **Recovery summary.** A manual boost without a game reads "Last boost: Manual · …" instead of "Manual · Manual".
- **Activity log.** Startup logs "Booster opened." and only adds "Waiting for setup" when setup hasn't been completed.

## Testing

Automated checks cover each fix: 1,502 app checks and 87 installer checks passed. Live, on the one Windows 11 test PC on 9 December 2026, with these exact files: setup updated an installed 2.1.1 test build and kept settings and 40 tracked games; a manual boost with no game running started and restored, with the power plan unchanged; the new Booster, Recovery and log wording showed as expected; and the app logged "Booster closed" once at exit. Restoring a real game's changes on 2.1.1 hasn't been tested live yet, and none of the fixes has been tried with a screen reader. Everything listed under 2.1.0's *Known limitations* below still applies.

## Known issues

- If the uninstaller's temporary folder is locked during cleanup, it can be left behind. The uninstall itself completes.
- If the app didn't record the "LAWMURF gaming session" plan's ID, **Switch to Balanced** leaves that plan in Power Options. You can delete it there.
- Service controls need the app to run as Administrator. Otherwise they're skipped without changes.
- The app and installer aren't signed, so Windows SmartScreen may warn about an unknown publisher.

## Checking your download

This release isn't code-signed, so Windows SmartScreen may say the publisher is unknown. Before running a file, check that its SHA-256 hash matches this list. In PowerShell, run `Get-FileHash "$HOME\Downloads\LawmurfTweaks-Setup-2.1.1.exe" -Algorithm SHA256`, changing the folder if you saved the file somewhere else. PowerShell shows the hash in capital letters, which is fine.

| File | SHA-256 |
| --- | --- |
| `LawmurfTweaks-Setup-2.1.1.exe` | `7fc33ffd39448d7bb044e4c85f7c61c8e7baee36c1c965a40e267ce2b4f4863a` |
| `LawmurfTweaks-v2.1.1-booster-win-x64.zip` | `53901368cb17d36200b964b3d5bcb97cabd8ff961e50a9a439c89cec3f163a7a` |
| `LawmurfTweaks.exe` (inside the installer and the portable ZIP) | `06ebe3a914942fa6984919faaddc6814a4aa6b756b6706f09465dafa19f32d41` |

The source ZIP's hash is in `SHA256SUMS.txt`. It can't be listed here because the source ZIP contains these notes. If a hash doesn't match, don't run the file, and report it on the Issues page.

---

# LAWMURF Tweaks 2.1.0

Prepared on **7 December 2026**. Publisher: **LAWMURF**. Licence: **MIT** (see `LICENSE`). This release is **not code-signed**; see *Checking your download* below. Report problems on the [GitHub Issues page](https://github.com/lawmurf-tech/LAWMURFTweaks/issues).

2.1.0 makes recovery after a boost clearer and more reliable. It adds no new tweaks: the catalogue is still the 81 controls from 2.0.0. Settings and tracked games carry over when you upgrade. If the installed version still has a change it can't restore, setup stops without changing anything. Open the app, choose **Restore**, then run setup again.

Requires Windows 10/11 x64 and .NET Framework 4.8 or a compatible newer Framework. It has been tested live on one Windows 11 PC only. Windows 10 and other hardware haven't been tested.

## What's new

- **Recovery page.** After a boost, each Windows change the app made is listed as Restored, Pending restore, Skipped (with a reason) or Retry available. Each row shows the value **Before** the boost and the value the boost set. It doesn't read the current value back from Windows. A banner, a sidebar badge and a tray icon marker appear when something still needs restoring. **Restore now** retries everything, and a row's **Retry** tries just that change.
- **Stop tracking.** If Windows refuses to put a setting back even when the app runs as Administrator, you can confirm that the app should stop tracking it. The app changes nothing in Windows when you do this. It's offered for Windows settings only, not for games, apps or services.
- **Last-session summary.** A short summary is kept after everything is restored, so you can still see what happened.
- **Damaged recovery records.** A damaged or incomplete record no longer shows a raw error. The app keeps the file, explains the problem and offers **Set aside**. If the boost's power plan, "LAWMURF gaming session", is still active, Set aside asks you to choose **Switch to Balanced** or **Keep the current plan**. It never guesses which plan you had before.
- **Your changes are kept.** If you change the power plan or a game's priority during a boost, recovery keeps your choice and notes it in Activity. This is no longer treated as an error.

## Fixes found by live testing

- Programs that are part of Windows, such as `cmd.exe`, and the app's other protected programs are never boosted and can't be added as games. Before changing a game's priority or power-throttling setting, the app checks it is still the same game.
- Declining the Windows permission prompt for FPS recording no longer crashes the app.
- The "LAWMURF gaming session" power plan is copied from your own active plan, so your battery and other power settings stay the same. This was checked live on an earlier 2.1.0 build.
- When a game closes, its boost is restored by itself, even if the closed game takes a moment to disappear completely. If restoring the game's settings can't finish straight away, the app tries again automatically: after about 2 seconds at first, then at most every 30 seconds.
- Setup asks a running app to restore and close. If a recovery record is still pending, setup stops and keeps it, so nothing is lost.
- **Switch to Balanced** deletes the "LAWMURF gaming session" plan only when the app recorded that plan's ID. Your own plans with the same name are kept.
- Settings checkboxes now save however they're changed, including by accessibility tools. Automated tests check this with Windows UI Automation, and the settings were checked live by clicking. It hasn't been tried with a screen reader or Voice Access yet.
- Activity explains more clearly when a priority was already set, a power plan was restored and recovery finished. Setup's wording now fits upgrades. The uninstaller cleans up its temporary folder, and leftover crash-recovery files are cleared.

## Performance

Every boost mode was benchmarked with the FINAL FANTASY XIV Dawntrail benchmark on one PC. **No mode gave a meaningful speed-up.**

- **Earlier 2.1.0 build, 24 runs measured with PresentMon:** no measurable change in average FPS in any mode (all within ±2%). 1% lows vary more, so that test can only rule out changes bigger than about 5%. That build also handled power plans differently in some modes.
- **This build, 9 benchmark-score runs:** Performance scored about 1.4% higher than no boost in each of three rounds. That is below the 2% we count as meaningful. Ultimate showed no clear difference. Three runs per mode can't measure differences this small precisely, and Open mode wasn't included.

LAWMURF Tweaks does not promise extra FPS. Results depend on the PC, the game and what else is running. To compare on your own PC, use **Start recording**. Windows will ask for Administrator permission, and nothing is recorded without it.

## Validation

- **Automated:** 1,492 app checks and 87 installer checks passed, including a check that all seven files inside the installer match the tested build.
- **Live, on one Windows 11 test PC, 5–7 December 2026 (this build unless stated):**
  - Upgrade from 2.0.0 kept settings and tracked games.
  - Uninstall removed the program, uninstall entry, startup entry and Start Menu shortcut, and kept the data folder.
  - The boost restored itself after the game closed in 4 of 4 targeted runs and 6 of 6 boosted benchmark runs.
  - FPS recording worked with a real DirectX game: 55,793 frames, 162.27 average FPS, a valid recording.
  - Repair while the app was running passed on an earlier 2.1.0 build.
  - Setup stopped and kept a pending recovery record on an earlier 2.1.0 build.

## Known limitations / not verified live

None of these has been tested live on this build (2h), and most haven't been tested live on any build. An earlier 2.1.0 build did have a PresentMon FPS comparison (see *Performance*). Automated tests cover the first four.

- **PID reuse:** another program reusing a closed game's process number during a restore.
- **The automatic restore retry.**
- **Switch to Balanced** removing the "LAWMURF gaming session" plan.
- **Stop tracking.**
- **The background helper restoring a later game's boost** if the app closes unexpectedly.
- **PresentMon and Superposition:** a PresentMon FPS comparison between modes, and the Superposition benchmark.
- **A clean-machine install.**

Also not tested live yet:

- upgrading while 2.0.0 has a change it can't restore;
- Windows 10 and any PC other than the one Windows 11 test PC;
- screen readers and Voice Access.

The final change that limits plan deletion to the recorded plan ID has automated tests but hasn't had its own independent review.

## Known issues

- If the uninstaller's temporary folder is locked during cleanup, it can be left behind. The uninstall itself completes.
- If the app didn't record the "LAWMURF gaming session" plan's ID, **Switch to Balanced** leaves that plan in Power Options. You can delete it there.
- The Recovery badge in the sidebar can show "0" while the page says Recovery needs attention.
- With a screen reader, the sidebar's Recovery button can lose its name on the Recovery page, and rows can read out a hidden "Some details weren't recorded" message.
- Some Recovery wording is misleading. A skipped priority row can show "Before: High · Boost set: Above normal". Ultimate Performance can appear as "Custom plan". Services that need Administrator are described as "Windows blocked this during the boost".
- One recovery message can appear twice in the log at shutdown.
- Service controls need the app to run as Administrator. Otherwise they're skipped without changes.
- The app and installer aren't signed, so Windows SmartScreen may warn about an unknown publisher.

## Release files

- `LawmurfTweaks-Setup-2.1.0.exe`: offline per-user installer.
- `LawmurfTweaks-v2.1.0-booster-win-x64.zip`: portable app, control inventory and recorder.
- `LawmurfTweaks-v2.1.0-github-source.zip`: source, tests, inventory and workflows.
- `SHA256SUMS.txt` and `release-manifest.json`: hashes and validation records.

The unsigned app and installer are the exact files tested live. They weren't rebuilt for release. They were built before the `LICENSE` file was added, so the installer and portable ZIP don't contain it, and their README has no publisher or support section. The licence and those details are in the source ZIP and the repository. If the files are ever signed, they change, so signed copies need new hashes and an updated note.

## Checking your download

This release isn't code-signed, so Windows SmartScreen may say the publisher is unknown. Before running a file, check that its SHA-256 hash matches this list. In PowerShell, run `Get-FileHash "$HOME\Downloads\LawmurfTweaks-Setup-2.1.0.exe" -Algorithm SHA256`, changing the folder if you saved the file somewhere else. PowerShell shows the hash in capital letters, which is fine.

| File | SHA-256 |
| --- | --- |
| `LawmurfTweaks-Setup-2.1.0.exe` | `0afcc3a07df32ced7d0537af2c84eb515aed376c24225c19dca2132f5e0a46e3` |
| `LawmurfTweaks-v2.1.0-booster-win-x64.zip` | `6427955553fb7fd388adf3681290f392cf3d5cfb33da95d879bf891ae7e7c781` |
| `LawmurfTweaks.exe` (inside the installer and the portable ZIP) | `bd35c5322b188e4e23a420ff7d857b4f7f20750ca92aac20c36a1dbaa7daa6d0` |

The source ZIP's hash is in `SHA256SUMS.txt`. It can't be listed here because the source ZIP contains these notes. If a hash doesn't match, don't run the file, and report it on the Issues page.

---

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
