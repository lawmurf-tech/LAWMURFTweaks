using System;
using System.Collections.Generic;
using System.Linq;
using LawmurfTweaks;

// Service targets and mode defaults for 2.2.0. Installed services, image paths and Program Files
// folders are replaced with fixtures; no real service is read, stopped or started here.
public static class ServiceTargetChecks
{
    public static void Run(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var savedInstalled = ServiceTargets.InstalledServices; var savedImage = ServiceTargets.ImagePath; var savedRoots = ServiceTargets.ProgramFilesRoots;
        try
        {
            Catalogue(Check);
            Matching(Check);
            Modes(Check);
        }
        finally { ServiceTargets.InstalledServices = savedInstalled; ServiceTargets.ImagePath = savedImage; ServiceTargets.ProgramFilesRoots = savedRoots; }
    }

    private static void Catalogue(Action<bool, string> Check)
    {
        var services = TweakCatalog.Options.Where(o => o.Category == "Services").ToList();
        Check(services.Select(o => o.ServiceName).SequenceEqual(new[] { "WSearch", "DiagTrack", "DoSvc", "BITS", "updater-edge", "updater-google", "updater-mozilla", "updater-adobe" }),
            "the Services tab offers search, diagnostics, Delivery Optimization, BITS and four app updaters");
        Check(services.All(o => o.SourceUrl.StartsWith("https://", StringComparison.Ordinal) && o.Description.Contains("Administrator required") && !String.IsNullOrEmpty(o.PerformanceReason) && o.PerformanceReason != o.Description),
            "every service control states its game relevance, Administrator need and a source");
        foreach (string excluded in new[] { "SysMain", "PcaSvc", "Spooler", "MapsBroker", "Fax", "WinDefend", "WaaSMedicSvc", "UsoSvc", "Audiosrv" })
            Check(!ServiceTargets.CanPause(excluded), "a boost can't pause an excluded or protected service: " + excluded);
        Check(ServiceTargets.CanPause("wuauserv") && ServiceTargets.CanPause("DoSvc") && ServiceTargets.CanPause("BITS") && ServiceTargets.CanRestore("SysMain") && ServiceTargets.CanRestore("PcaSvc"),
            "Windows Update, Delivery Optimization and BITS can be paused, and older records stay restorable");
        Check(RecoveryRow.NameFor("service", "DoSvc") == "Delivery Optimization" && RecoveryRow.NameFor("service", "GoogleUpdaterService140.0.7339.0") == "Google updater"
            && RecoveryRow.NameFor("service", "unknown") == "Windows service", "Recovery names new services and versioned updater services");
        Check(BoostService.ReportLabel("service", "updater-google") == "Google updater" && BoostService.ReportLabel("service", "BITS") == "Background Intelligent Transfer (BITS)"
            && BoostService.ReportLabel("service", "GoogleUpdaterService140.0.7339.0") == "Google updater (GoogleUpdaterService140.0.7339.0)",
            "Activity names an updater group and a single service");
    }

    private static void Matching(Action<bool, string> Check)
    {
        var images = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "edgeupdate", "\"C:\\PF86\\Microsoft\\EdgeUpdate\\MicrosoftEdgeUpdate.exe\" /svc" },
            { "edgeupdatem", "\"C:\\PF86\\Microsoft\\EdgeUpdate\\MicrosoftEdgeUpdate.exe\" /medsvc" },
            { "GoogleUpdaterService140.0.7339.0", "\"C:\\PF86\\Google\\GoogleUpdater\\140.0.7339.0\\updater.exe\" --system --windows-service --service=update" },
            { "GoogleUpdaterInternalService140.0.7339.0", "C:\\PF86\\Google\\GoogleUpdater\\140.0.7339.0\\updater.exe --system --windows-service --service=update-internal" },
            { "GoogleUpdaterServiceEvil", "\"C:\\PF86\\Google\\GoogleUpdater\\evil.exe\"" },
            { "gupdate", "\"C:\\Users\\someone\\AppData\\Local\\Temp\\GoogleUpdate.exe\" /svc" },
            { "MozillaMaintenance", "\"C:\\PF86\\Mozilla Maintenance Service\\maintenanceservice.exe\"" },
            { "AdobeARMservice", "\"C:\\PF86\\Common Files\\Adobe\\ARM\\1.0\\armsvc.exe\"" },
            { "edgeupdate-escape", "\"C:\\PF86\\Microsoft\\EdgeUpdate\\..\\..\\Other\\x.exe\"" }
        };
        ServiceTargets.ImagePath = name => { string value; return images.TryGetValue(name, out value) ? value : null; };
        ServiceTargets.ProgramFilesRoots = () => new[] { @"C:\PF86", @"C:\PF" };
        ServiceTargets.InstalledServices = () => images.Keys.Concat(new[] { "WSearch" });

        Check(ServiceTargets.ProgramFromImagePath("\"C:\\A B\\c.exe\" --x") == @"C:\A B\c.exe" && ServiceTargets.ProgramFromImagePath(@"C:\A\c.exe /svc") == @"C:\A\c.exe"
            && ServiceTargets.ProgramFromImagePath("svchost") == null && ServiceTargets.ProgramFromImagePath("") == null, "service image paths are read whether or not they are quoted");
        Check(ServiceTargets.Resolve("updater-google").SequenceEqual(new[] { "GoogleUpdaterInternalService140.0.7339.0", "GoogleUpdaterService140.0.7339.0" }),
            "the Google group finds versioned updater services in Google's folder only");
        Check(!ServiceTargets.CanPause("GoogleUpdaterServiceEvil") && !ServiceTargets.CanPause("gupdate"),
            "a non-version suffix or a program outside the vendor folder is never paused");
        Check(ServiceTargets.Resolve("updater-edge").SequenceEqual(new[] { "edgeupdate", "edgeupdatem" }) && ServiceTargets.Resolve("updater-mozilla").Single() == "MozillaMaintenance"
            && ServiceTargets.Resolve("updater-adobe").Single() == "AdobeARMservice", "each updater group resolves to its vendor's installed services");
        images["edgeupdate"] = images["edgeupdate-escape"];
        Check(!ServiceTargets.Resolve("updater-edge").Contains("edgeupdate"), "a path that climbs out of the vendor folder doesn't match");
        Check(ServiceTargets.Resolve("WSearch").Single() == "WSearch" && ServiceTargets.Resolve("DoSvc").Single() == "DoSvc", "single Windows services resolve to themselves");
        Check(ServiceTargets.Availability("updater-mozilla") == "Available", "an installed updater group shows as available");
        ServiceTargets.InstalledServices = () => new[] { "WSearch" };
        Check(ServiceTargets.Resolve("updater-adobe").Count == 0 && ServiceTargets.Availability("updater-adobe") == "Not installed", "an updater that isn't installed resolves to nothing");
        ServiceTargets.InstalledServices = () => { throw new UnauthorizedAccessException("fixture"); };
        Check(ServiceTargets.Resolve("updater-edge").Count == 0 && ServiceTargets.Availability("updater-edge") == "Unavailable", "an unreadable service list pauses nothing");
        ServiceTargets.ImagePath = name => { throw new System.Security.SecurityException("fixture"); };
        Check(!ServiceTargets.CanPause("MozillaMaintenance") && ServiceTargets.CanRestore("MozillaMaintenance"), "an unreadable image path blocks pausing but not restoring a stopped updater");
    }

    private static void Modes(Action<bool, string> Check)
    {
        Check(BoostModes.ServicesFor("open").Count == 0 && BoostModes.ServicesFor("performance").SequenceEqual(new[] { "WSearch", "DiagTrack" })
            && BoostModes.ServicesFor("ultimate").Count == 8, "Open adds no services, Performance pauses search and diagnostics, Ultimate adds updates traffic and app updaters");
        var light = new Game { Name = "Terraria", Executable = @"C:\Games\Terraria.exe" };
        var lightOpen = GameProfiles.DecideForMode(light, "open"); var lightPerformance = GameProfiles.DecideForMode(light, "performance"); var lightUltimate = GameProfiles.DecideForMode(light, "ultimate");
        Check(lightOpen.Options.Services.SequenceEqual(new[] { "DiagTrack" }) && !lightOpen.Options.PauseUpdates, "Open keeps the light title's own service choice");
        Check(lightPerformance.Options.Services.OrderBy(s => s).SequenceEqual(new[] { "DiagTrack", "WSearch" }) && !lightPerformance.Options.PauseUpdates,
            "Performance pauses search and diagnostics for every game type");
        Check(lightUltimate.Options.PauseUpdates && BoostModes.ServicesFor("ultimate").All(s => lightUltimate.Options.Services.Contains(s, StringComparer.OrdinalIgnoreCase)),
            "Ultimate pauses Windows Update and every reviewed service for every game type");
        Check(GameProfiles.DecideForMode(null, "ultimate").EnabledIds.Count == 0 && !GameProfiles.DecideForMode(null, "ultimate").Options.PauseUpdates, "no services are paused while waiting for a game");
        var admin = TweakCatalog.AdministratorOptions(lightUltimate.Options).Select(o => o.Id).ToList();
        Check(admin.Contains("updates") && admin.Contains("service-DoSvc") && admin.Count == 9, "the Administrator reminder lists Windows Update and all eight service controls for Ultimate");
    }
}
