# Release checklist — 1.8.0

Validation date: **2026-11-04**. Status: **unsigned release candidate, prepared locally for GitHub**. Automated mutation/installer tests use isolated fixtures and fake integration. They do not establish live Windows/game performance.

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
