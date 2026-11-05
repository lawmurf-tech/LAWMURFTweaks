# GitHub release preparation

The project repository is [lawmurf-tech/LAWMURFTweaks](https://github.com/lawmurf-tech/LAWMURFTweaks). Source is uploaded after local app, installer and archive checks. The installer remains an unsigned candidate; pushing source does not publish a downloadable public release.

1. Clone the project repository, or extract `LawmurfTweaks-v2.0.0-github-source.zip` into an empty folder when importing elsewhere. The archive excludes compiled outputs, user data, logs, private settings and test artifacts; `.gitignore` keeps them out of future commits. A first source build downloads and verifies the pinned PresentMon console binary/license; end-user installer and portable packages include them for offline use.
2. Choose the repository's license, publisher identity and support contact. This preparation does not choose a license or grant rights on the publisher's behalf.
3. Push `main`. **Windows build and checks** runs the PowerShell release pipeline on `windows-2022` with pinned official checkout/artifact actions. Repository-hosted CI has been prepared but has not run until the files are pushed.
4. Complete the independent Windows/game tests in RELEASE-CHECKLIST.md. Sign the app, build the installer from that signed app, then sign the installer and regenerate archives/hashes before public distribution. The default pipeline produces unsigned candidates.
5. For a draft candidate, push an existing tag such as `v2.0.0-rc.1`, then run **Prepare draft GitHub release** with that tag. It builds/tests the tagged source and creates a **draft prerelease** with the installer, portable ZIP, source ZIP, checksums and manifest. It never automatically publishes a public release or replaces an existing release.
6. Review the notes and attached assets in GitHub, complete signing/live checks for the final bytes, and publish when ready.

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
