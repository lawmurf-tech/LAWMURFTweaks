# Contributing

Build on Windows 10/11 x64 with .NET Framework 4.8 using `./build.ps1 -Test` in PowerShell. Run `./release.ps1` for app checks, installer staging checks, payload verification and candidate packaging. No package restore or .NET SDK is needed.

Keep optimisation changes reversible, journal before mutation and verify process creation times. Preserve user changes made after the app applied a setting. New process policies must exclude the game, Windows components, security tools, drivers and game launchers. Use fake mutation platforms in tests; automated checks must not boost the host or install/uninstall the app on the host.

Include the trigger, resulting behaviour and relevant test results in a pull request. Do not claim FPS improvements without game benchmarks, frame-time data, settings and hardware details.
