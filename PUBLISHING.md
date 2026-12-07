# GitHub release preparation

The project repository is [lawmurf-tech/LAWMURFTweaks](https://github.com/lawmurf-tech/LAWMURFTweaks). Publisher: **LAWMURF**. Licence: **MIT** ([LICENSE](LICENSE)). Support: [GitHub Issues](https://github.com/lawmurf-tech/LAWMURFTweaks/issues). Security reports: see [SECURITY.md](SECURITY.md). Pushing source does not publish a downloadable release, but on a public repository it makes the source and its licence public straight away.

## Publishing 2.1.0 (unsigned, build 2h)

2.1.0 ships the exact app and installer that were tested live, unsigned. The tested 2h app, installer and portable ZIP are kept outside the repository and aren't rebuilt. The source ZIP is built from the final release commit, and `SHA256SUMS.txt` lists the hash of that build.

Before pushing, the owner confirms the MIT licence ("Copyright (c) 2026 LAWMURF"), the publisher name LAWMURF and releasing 2.1.0 unsigned.

1. Push `main` and the `v2.1.0` tag. **Windows build and checks** then runs the PowerShell release pipeline on `windows-2022`. Its CI build is a check only: its files are new builds, not the tested ones.
2. When the owner decides to publish, make the repository public if it isn't already, and check that Issues are turned on. Private vulnerability reporting, the Issues links and the release downloads only work for other people on a public repository.
3. Turn on private vulnerability reporting in the repository's security settings, then set the repository's **Watch** setting to include security alerts so reports reach you.
4. Create a release from the existing `v2.1.0` tag. Upload the installer, portable ZIP, source ZIP, `SHA256SUMS.txt` and `release-manifest.json` from the tested release folder. Use the 2.1.0 section of RELEASE-NOTES.md as the description, and check that the hashes in the description match `SHA256SUMS.txt`.
5. Don't run **Prepare draft GitHub release** for 2.1.0. It rebuilds from source, so its files wouldn't match the tested hashes in the release notes.

## General steps for later versions

1. Clone the project repository. The source archive excludes compiled outputs, user data, logs, private settings and test artifacts; `.gitignore` keeps them out of future commits. A first source build downloads and verifies the pinned PresentMon console binary/license; end-user installer and portable packages include them for offline use.
2. Push `main`. **Windows build and checks** runs the PowerShell release pipeline on `windows-2022` with pinned official checkout/artifact actions.
3. Decide which files you'll release: GitHub's draft build (step 4) or local files uploaded by hand, as for 2.1.0. Run the independent Windows/game tests in RELEASE-CHECKLIST.md on those exact files. The default pipeline produces unsigned files. To sign, sign the app, build the installer from that signed app, sign the installer, regenerate the archives and hashes, and upload those files by hand.
4. For a draft built by GitHub, push an existing tag such as `v2.2.0-rc.1`, then run **Prepare draft GitHub release** with that tag. It builds/tests the tagged source and creates a **draft prerelease** with the installer, portable ZIP, source ZIP, checksums and manifest. It never automatically publishes a public release or replaces an existing release. Those files are GitHub's builds, so live tests must be run on them, not on a local build.
5. Review the notes and attached assets in GitHub, complete the live checks for the final bytes, and publish when ready.

For future source changes, clone the existing repository so its history is preserved:

```powershell
git clone https://github.com/lawmurf-tech/LAWMURFTweaks.git
cd LAWMURFTweaks
# Make changes, then run the full checks before committing.
.\release.ps1
git add .
git commit -m "Prepare reviewed LAWMURF Tweaks candidate"
git push origin main
```

An extracted source ZIP is a snapshot without Git history. Compare or copy reviewed source changes into a clone before pushing to this existing repository. Keep generated binaries, Data, logs and test fixtures out of the source commit. Check [GitHub Actions](https://github.com/lawmurf-tech/LAWMURFTweaks/actions) for the status of the pushed commit.

See GitHub's [draft-release documentation](https://docs.github.com/en/repositories/releasing-projects-on-github/automatically-generated-release-notes) and [Actions .NET guide](https://docs.github.com/en/actions/tutorials/build-and-test-code/net). No GitHub credentials belong in this source tree.
