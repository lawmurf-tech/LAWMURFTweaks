using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LawmurfTweaks;

internal static class Tests
{
    private static int checks;
    private static string root;
    private static void Check(bool condition, string description)
    { checks++; if (!condition) throw new Exception("FAIL: " + description); }
    private static void Throws<T>(Action action, string description) where T : Exception
    { bool thrown = false; try { action(); } catch (T) { thrown = true; } Check(thrown, description); }
    private static Storage Store(string name) { return new Storage(Path.Combine(root, name)); }
    [STAThread]
    public static int Main()
    {
        if (Environment.GetCommandLineArgs().Contains("--recorder-exit-probe")) return 0;
        if (Environment.GetCommandLineArgs().Contains("--preset-probe")) { System.Threading.Thread.Sleep(30000); return 0; }
        root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "artifacts", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        Directory.CreateDirectory(root);
        try
        {
            StorageChecks(); CatalogChecks(); PresetGuardChecks(); WindowsKeyChecks(); InputChecks.Run(Check, Store); QosChecks.Run(Check, Store); LegacyRecoveryChecks(); AdvancedChecks(); ScopeChecks(); DiscoveryChecks(); MetricsChecks(); GameProfileChecks.Run(Check, Store); InterfaceChecks(); ReleaseChecks.Run(Check, root);
            ModeChecks.Run(Check, Store, root);
            RamChecks.Run(Check, Store); RamPopupChecks.Run(Check, root); PerformanceChecks.Run(Check, Store);
            PerformanceUiChecks.Run(Check, root);
            RecordingChecks.Run(Check, Store);
            BackgroundResourceChecks.Run(Check, Store);
            Quality195Checks.Run(Check, Store, root);
            Recording195Checks.Run(Check, Store);
            Version200Checks.Run(Check, Store);
            RecoveryStateChecks.Run(Check, Store);
            RecoveryPanelChecks.Run(Check, Store);
            TweakTabChecks.Run(Check, Store);
            PerformanceScopeChecks.Run(Check, Store);
            GamingProcessChecks.Run(Check, Store);
            GamingPowerChecks.Run(Check, Store);
            LiveRegressionChecks.Run(Check, Store);
            ServiceTargetChecks.Run(Check, Store);
            GpuPreferenceChecks.Run(Check, Store);
            Console.WriteLine("\n" + checks + " checks passed. Fixtures and rendered views: " + root); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
    private static void StorageChecks()
    {
        var store = Store("storage"); var data = new AppData(); data.Games.Add(new Game { Id = "g", Name = "Example", Executable = @"C:\Games\game.exe" });
        store.Write("settings.json", data); var loaded = store.Read<AppData>("settings.json", () => null);
        Check(loaded.Games[0].Name == "Example" && loaded.Preferences.HighPerformance, "settings and tracked executables round-trip");
        Check(!loaded.Preferences.DisableCpuIdle && !loaded.Preferences.SuspendExplorer && !loaded.Preferences.SuspendApps && !loaded.Preferences.ClearClipboard, "intrusive Cortex specials default off on every rig");
        data.Preferences.AutoBoost = true; store.Write("settings.json", data); Check(store.Read<AppData>("settings.json", () => null).Preferences.AutoBoost, "settings update atomically");
        File.WriteAllText(store.FilePath("invalid.json"), "{bad"); Throws<InvalidDataException>(() => store.Read<AppData>("invalid.json", () => null), "corrupt state is preserved and reported");
        var old = new JavaScriptSerializer().Deserialize<AppData>("{\"Preferences\":{\"HighPerformance\":true},\"Games\":[]}"); old.Preferences.Normalize();
        Check(old.Preferences.Services != null && old.Preferences.BackgroundApps != null, "previous-version settings receive new empty selection lists");
    }
    private static BoostService Start(Storage store, FakeSystem system)
    { var service = new BoostService(store, system, new FakeTweaks(store)); service.Start(new Preferences { PrioritiseGame = true }, new[] { 42 }, () => { }); return service; }
    private static void CatalogChecks()
    {
        Check(TweakCatalog.Options.Count > 49 && TweakCatalog.Options.Select(o => o.Id).Distinct().Count() == TweakCatalog.Options.Count, "the gaming catalogue has distinct controls alongside its reviewed background app targets");
        Check(TweakCatalog.Options.Count(o => o.Category == "Apps") == 52 && TweakCatalog.Options.Where(o => o.Category == "Services").Select(o => o.ServiceName).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(new[] { "BITS", "DiagTrack", "DoSvc", "WSearch", "updater-adobe", "updater-edge", "updater-google", "updater-mozilla" }), "the gaming catalogue has 52 competing app targets and only the reviewed service targets");
        Check(TweakCatalog.Options.Where(o => o.Category == "Apps").Select(o => o.ProcessName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 52, "app pause presets target 52 distinct canonical executable names");
        foreach (var option in TweakCatalog.Options)
        {
            var prefs = new Preferences(); foreach (var reset in TweakCatalog.Options) reset.Write(prefs, false);
            option.Write(prefs, true);
            Check(option.Read(prefs) && TweakCatalog.Options.Count(o => o.Read(prefs)) == 1, "independent selection round-trips: " + option.Title);
            option.Write(prefs, false); Check(!option.Read(prefs), "selection can be removed: " + option.Id);
        }
        var existing = new Preferences { AutoBoost = true, DisableCpuIdle = true, SuspendExplorer = true, SuspendApps = true };
        existing.BackgroundApps.Add("Discord"); existing.Services.Add("Spooler");
        var recommended = TweakCatalog.ApplyRecommended(existing);
        Check(recommended.HighPerformance && recommended.BlockWindowsKey && recommended.DisableStickyKeys && recommended.DisableFilterShortcut && recommended.DisableToggleShortcut && TweakCatalog.Options.Count(o => o.Read(recommended)) == 5, "recommended profile selects gaming power, Windows-key blocking and three safe shortcut guards");
        Check(recommended.AutoBoost && recommended.BackgroundApps.Count == 0 && recommended.Services.Count == 0 && !recommended.DisableCpuIdle && !recommended.SuspendExplorer && !recommended.DisableMouseAcceleration, "recommended profile preserves auto-boost and clears intrusive and pointer-acceleration selections");
        Check(TweakCatalog.IsKnownApp("onedrive") && TweakCatalog.IsKnownApp("Dropbox") && !TweakCatalog.IsKnownApp("lsass"), "windowless management is limited to explicit app presets");
        Check(!WindowsTweaks.AllowedServices.ContainsKey("SysMain"), "SysMain remains available to Windows rather than being paused for the option count");
        var acrobat = TweakCatalog.Options.Single(o => String.Equals(o.ProcessName, "Acrobat", StringComparison.OrdinalIgnoreCase));
        Check(acrobat.ProcessNames.Contains("AcroRd32", StringComparer.OrdinalIgnoreCase) && TweakCatalog.IsKnownApp("ACRORD32"), "Acrobat Reader is a supported alias of the Acrobat action");
        var aliasSelection = new Preferences(); foreach (var reset in TweakCatalog.Options) reset.Write(aliasSelection, false);
        aliasSelection.SuspendApps = true; aliasSelection.BackgroundApps.Add("AcroRd32");
        Check(acrobat.Read(aliasSelection) && TweakCatalog.Options.Count(o => o.Read(aliasSelection)) == 1, "an alias-only saved selection counts as one Acrobat action");
        acrobat.Write(aliasSelection, false);
        Check(!acrobat.Read(aliasSelection) && !aliasSelection.BackgroundApps.Contains("AcroRd32", StringComparer.OrdinalIgnoreCase), "clearing the Acrobat action also clears its saved Reader alias");
        acrobat.Write(aliasSelection, true);
        Check(acrobat.Read(aliasSelection) && TweakCatalog.Options.Count(o => o.Read(aliasSelection)) == 1, "selecting an aliased app never pads the catalogue action count");
        foreach (string name in new[] { "OUTLOOK", "thunderbird", "GoogleDriveFS", "nextcloud", "qbittorrent" })
            Check(TweakCatalog.IsKnownApp(name) && TweakCatalog.Options.Count(o => String.Equals(o.ProcessName, name, StringComparison.OrdinalIgnoreCase)) == 1, "new app pause has one explicit executable target: " + name);
        var core = TweakCatalog.Options.Single(o => o.Id == "cpu-core"); var priority = TweakCatalog.Options.Single(o => o.Id == "game-priority");
        var independent = new Preferences { HighPerformance = false };
        core.Write(independent, true);
        Check(independent.UnparkCores && !independent.PrioritiseGame && core.Read(independent) && !priority.Read(independent), "CPU unparking can be selected without changing game process priority");
        priority.Write(independent, true); core.Write(independent, false);
        Check(!independent.UnparkCores && independent.PrioritiseGame && !core.Read(independent) && priority.Read(independent), "game priority remains selected when CPU unparking is removed");
        var previous = new JavaScriptSerializer().Deserialize<Preferences>("{\"UnparkCores\":true,\"PrioritiseGame\":true}");
        Check(core.Read(previous) && priority.Read(previous), "saved earlier CPU-and-priority preferences retain both independent selections");
    }
    private static void WindowsKeyChecks()
    {
        var filter = new WindowsKeyFilter();
        Check(filter.ShouldBlock(0x5B, 0x100, true), "left Windows-key press is blocked during the game");
        Check(filter.ShouldBlock(0x5B, 0x101, false), "blocked Windows-key release stays paired after focus changes");
        Check(filter.ShouldBlock(0x5C, 0x104, true) && filter.ShouldBlock(0x5C, 0x105, false), "right Windows-key system messages are blocked and released as a pair");
        Check(!filter.ShouldBlock(0x5B, 0x100, false) && !filter.ShouldBlock(0x5B, 0x101, true), "a press allowed outside the game keeps its release when focus enters the game");
        Check(!filter.ShouldBlock(0x41, 0x100, true) && !filter.ShouldBlock(0x7B, 0x100, true), "ordinary keys and the restore shortcut key remain unaffected");
        filter.ShouldBlock(0x5B, 0x100, true);
        Check(filter.ShouldBlock(0x5B, 0x100, false) && filter.ShouldBlock(0x5B, 0x101, false), "held-key repeats remain paired when boost is restored mid-press");
    }
    private static void PresetGuardChecks()
    {
        string path = Path.Combine(root, "OneDrive.exe");
        File.Copy(Assembly.GetExecutingAssembly().Location, path);
        using (var probe = Process.Start(new ProcessStartInfo(path, "--preset-probe") { UseShellExecute = false, CreateNoWindow = true }))
        {
            try
            {
                Check(probe != null && !probe.WaitForExit(200), "isolated tray-process probe starts without a window");
                Check(!WindowsSystem.CanManage(probe), "generic arbitrary-process selection retains its visible-window guard");
                Check(TweakCatalog.IsKnownApp(probe.ProcessName) && WindowsSystem.CanManage(probe, true), "explicit known app preset supports verified windowless processes");
            }
            finally { if (probe != null && !probe.HasExited) { probe.Kill(); probe.WaitForExit(); } }
        }
    }
    private static void LegacyRecoveryChecks()
    {
        var system = new FakeSystem(); var store = Store("legacy"); var service = Start(store, system);
        Check(system.Scheme == WindowsSystem.PerformanceScheme && system.Priority == (int)ProcessPriorityClass.AboveNormal, "game power and priority actions apply through fake platform");
        Check(store.Exists("boost-journal.json"), "boost journal is persisted"); service.Restore();
        Check(system.Scheme == "original" && system.Priority == (int)ProcessPriorityClass.Normal && !service.Active, "restore returns original power and process priority");
        system = new FakeSystem(); store = Store("crash"); Start(store, system); var recovery = new BoostService(store, system, new FakeTweaks(store)); recovery.Recover();
        Check(!recovery.Active && system.Scheme == "original", "fresh service recovers an interrupted session");
        system = new FakeSystem(); store = Store("newer-values"); service = Start(store, system); system.Scheme = "manual"; system.Priority = (int)ProcessPriorityClass.Idle;
        service.Restore(); Check(!service.Active && !store.Exists("boost-journal.json"), "a later power plan and priority are the user's choice: restore finishes and deletes the record (2g M1)");
        Check(system.Scheme == "manual" && system.Priority == (int)ProcessPriorityClass.Idle, "newer manual power/priority changes are preserved");
        system = new FakeSystem(); service = Start(Store("reused-id"), system); system.IdentityMatches = false; service.Restore();
        Check(system.Priority == (int)ProcessPriorityClass.AboveNormal, "restoration ignores a reused process ID");
        system = new FakeSystem(); service = Start(Store("retry"), system); system.FailRestore = true; service.Restore();
        Check(service.Active, "failed restoration keeps journal for retry"); system.FailRestore = false; service.Restore(); Check(!service.Active, "pending restoration can be retried");
        store = Store("missing-watchdog"); system = new FakeSystem(); service = new BoostService(store, system, new FakeTweaks(store));
        Throws<InvalidOperationException>(() => service.Start(new Preferences(), new int[0], () => { throw new InvalidOperationException("helper missing"); }), "boost is cancelled if the recovery helper cannot start");
        Check(!service.Active && system.Scheme == "original", "watchdog failure makes no system mutations");
        store = Store("v1-journal"); system = new FakeSystem { Scheme = WindowsSystem.PerformanceScheme };
        File.WriteAllText(store.FilePath("boost-journal.json"), "{\"OriginalPowerScheme\":\"original\",\"AppliedPowerScheme\":\"" + WindowsSystem.PerformanceScheme + "\",\"Processes\":[]}");
        service = new BoostService(store, system, new FakeTweaks(store)); service.Recover();
        Check(!service.Active && system.Scheme == "original", "version 1.0 recovery journals remain recoverable");
    }
    private static void AdvancedChecks()
    {
        var store = Store("advanced"); var platform = new FakeTweaks(store); var system = new FakeSystem(); var service = new BoostService(store, system, platform);
        var prefs = new Preferences { UnparkCores = true, DisableCpuIdle = true, DisableStickyKeys = true, PauseUpdates = true, SuspendExplorer = true, Services = new List<string> { "WSearch" } };
        service.Start(prefs, new int[0], () => { });
        Check(platform.Actions.SequenceEqual(new[] { "power-session", "service:wuauserv", "service:WSearch", "sticky" }), "only selected gaming power, update, indexing and input controls enter the new-session pipeline");
        Check(platform.Journaled, "every advanced mutation has a prior recovery record");
        var plan = new JavaScriptSerializer().Deserialize<PlanRequest>(service.Journal.Tweaks.First(t => t.Key == "power-session").Applied);
        Guid guid; Check(Guid.TryParse(plan.Target, out guid) && plan.UnparkCores && plan.DisableCpuIdle, "CPU power settings use a predetermined unique temporary plan ID");
        Check(system.Scheme == "original", "advanced power plan handling does not independently overwrite the original plan");
        service.Restore(); Check(!service.Active && platform.Values.Values.All(v => v == "baseline"), "advanced changes restore their recorded originals");
        Check(platform.Restored.Take(2).SequenceEqual(new[] { "sticky", "service:WSearch" }) && !platform.Actions.Contains("explorer"), "new sessions ignore the retired shell suspension and restore selected input/service controls");
        store = Store("partial"); platform = new FakeTweaks(store) { FailAfterApply = "sticky" }; service = new BoostService(store, new FakeSystem(), platform);
        var report = service.Start(new Preferences { HighPerformance = false, DisableStickyKeys = true }, new int[0], () => { });
        Check(service.Journal.Tweaks.Count == 1 && report.Any(s => s.Contains("partially applied")), "partial application keeps its recovery record and reports the failure");
        platform.FailAfterApply = null; var fresh = new BoostService(store, new FakeSystem(), platform); fresh.Recover();
        Check(!fresh.Active && platform.Values["sticky"] == "baseline", "reopening recovers a partially applied advanced action");
        store = Store("pending-advanced"); platform = new FakeTweaks(store); service = new BoostService(store, new FakeSystem(), platform);
        service.Start(new Preferences { HighPerformance = false, DisableStickyKeys = true }, new int[0], () => { }); platform.FailRestore = true; service.Restore();
        Check(service.Active && store.Exists("boost-journal.json"), "advanced restore failure preserves retryable state"); platform.FailRestore = false; service.Restore(); Check(!service.Active, "advanced restore succeeds on retry");
        store = Store("newer-advanced"); platform = new FakeTweaks(store); service = new BoostService(store, new FakeSystem(), platform);
        service.Start(new Preferences { HighPerformance = false, DisableStickyKeys = true }, new int[0], () => { }); platform.Values["sticky"] = "user-change"; service.Restore();
        Check(platform.Values["sticky"] == "user-change", "advanced restoration preserves newer manually changed state");
        store = Store("already-set"); platform = new FakeTweaks(store) { NoOp = true }; service = new BoostService(store, new FakeSystem(), platform);
        service.Start(new Preferences { HighPerformance = false, DisableStickyKeys = true }, new int[0], () => { });
        Check(service.Journal.Tweaks.Count == 0 && platform.Actions.Count == 0, "already-configured tweaks are skipped without writes"); service.Restore();
        store = Store("desktop-key-guard"); platform = new FakeTweaks(store); service = new BoostService(store, new FakeSystem(), platform);
        service.Start(new Preferences { HighPerformance = false, BlockWindowsKey = true }, new int[0], () => { });
        Check(!store.Exists("desktop-key-guard.off") && store.Exists("boost-journal.json"), "Game Desktop key guard is armed only for an active selected boost");
        service.Restore(); Check(store.Exists("desktop-key-guard.off") && !store.Exists("boost-journal.json"), "restore releases Game Desktop Windows-key blocking even while its game keeps running");
        store = Store("named-service-lines"); platform = new FakeTweaks(store); service = new BoostService(store, new FakeSystem(), platform);
        var started = service.Start(new Preferences { HighPerformance = false, Services = new List<string> { "WSearch" } }, new int[0], () => { });
        var restored = service.Restore();
        Check(started.Contains("Windows Search indexing (WSearch): applied.") && restored.Contains("Windows Search indexing (WSearch): restore checked.") && !started.Concat(restored).Any(l => l.StartsWith("service", StringComparison.Ordinal)),
            "Activity names the service it paused and restored");
        store = Store("externally-stopped-service"); platform = new FakeTweaks(store) { ExternalServiceStop = true }; service = new BoostService(store, new FakeSystem(), platform);
        service.Start(new Preferences { HighPerformance = false, Services = new List<string> { "WSearch" } }, new int[0], () => { });
        Check(service.Journal.Tweaks.Count == 0, "service stopped before our stop request leaves no restart record");
        service.Restore(); Check(platform.Values["service:WSearch"] == "externally-stopped" && platform.Restored.Count == 0, "restore does not start a service this boost never stopped");
        foreach (string name in TweakCatalog.Options.Where(t => t.Category == "Services").Select(t => t.ServiceName))
        {
            store = Store("service-route-" + name); platform = new FakeTweaks(store); service = new BoostService(store, new FakeSystem(), platform);
            service.Start(new Preferences { HighPerformance = false, Services = new List<string> { name } }, new int[0], () => { }); service.Restore();
            Check(platform.Actions.Contains("service:" + name) && platform.Restored.Contains("service:" + name), "service option has an apply-and-restore route: " + name);
        }
    }
    private static void ScopeChecks()
    {
        var windows = new WindowsTweaks();
        foreach (string key in new[] { "game-mode", "eco-qos", "capture", "affinity", "minimise", "pcie", "usb" })
            Throws<InvalidOperationException>(() => windows.Prepare(key, 0, null), "non-Cortex tweak rejected: " + key);
        Throws<InvalidOperationException>(() => windows.Prepare("service", 0, "WinDefend"), "security service cannot enter the booster service list");
        Check(!WindowsTweaks.AllowedServices.ContainsKey("Audiosrv") && !WindowsTweaks.AllowedServices.ContainsKey("vgc") && !WindowsTweaks.AllowedServices.ContainsKey("Dhcp"), "audio, anti-cheat and network services are excluded");
        Check(BoostService.ReportLabel("service", "WSearch") == "Windows Search indexing (WSearch)" && BoostService.ReportLabel("service", "wuauserv") == "Pause automatic updates (wuauserv)"
            && BoostService.ReportLabel("power-session", "x") == "power-session", "Activity skip lines name the service they are about");
        string channelData = Path.Combine(Path.GetTempPath(), "lawmurf-channel-" + Guid.NewGuid().ToString("N"));
        bool firstInstance;
        using (var instance = AppInstanceChannel.CreateInstanceMutex(channelData, out firstInstance))
        using (var channel = new AppInstanceChannel(channelData, () => { }, () => { }))
        {
            var user = System.Security.Principal.WindowsIdentity.GetCurrent().User;
            Func<System.Security.AccessControl.AuthorizationRuleCollection, bool> grantsUser = rules => rules.Cast<System.Security.AccessControl.AccessRule>()
                .Any(r => r.IdentityReference.Equals(user) && r.AccessControlType == System.Security.AccessControl.AccessControlType.Allow);
            bool eventOpen, mutexOpen;
            using (var signal = System.Threading.EventWaitHandle.OpenExisting(AppInstanceChannel.InstanceName(channelData) + "-Shutdown", System.Security.AccessControl.EventWaitHandleRights.ReadPermissions))
                eventOpen = grantsUser(signal.GetAccessControl().GetAccessRules(true, false, typeof(System.Security.Principal.SecurityIdentifier)));
            mutexOpen = grantsUser(instance.GetAccessControl().GetAccessRules(true, false, typeof(System.Security.Principal.SecurityIdentifier)));
            Check(firstInstance && eventOpen && mutexOpen && AppInstanceChannel.SignalExisting(channelData, false) == 1,
                "the instance lock and signals grant the signed-in user access, so setup can ask an app running as Administrator to exit");
        }
        var properties = typeof(Preferences).GetProperties().Select(p => p.Name).ToList();
        Check(properties.Contains("PreventEfficiencyThrottling") && properties.Contains("GamingPowerTweaks") && !properties.Contains("DisableSecurity") && !properties.Contains("RealtimePriority"), "preferences expose reviewed gaming QoS and power controls without security-disable or realtime-priority switches");
    }
    private static void DiscoveryChecks()
    {
        string text = "\"appid\" \"123\"\n\"name\" \"Example Game\"\n\"path\" \"D:\\\\SteamLibrary\"";
        Check(GameLibrary.VdfValue(text, "appid") == "123" && GameLibrary.VdfValue(text, "name") == "Example Game", "Steam manifest parser identifies tracked games");
        Check(GameLibrary.VdfValue(text, "path") == @"D:\SteamLibrary" && GameLibrary.VdfValue(text, "missing") == "", "Steam manifest parser handles escaped paths and missing fields");
    }
    private static void MetricsChecks()
    {
        var sample = new Telemetry().Read();
        Check(sample.Cpu >= 0 && sample.Cpu <= 100, "live CPU reading has a valid range");
        Check(sample.TotalMemoryMb > 0 && sample.UsedMemoryMb <= sample.TotalMemoryMb, "live RAM reading reports actual capacity");
        string plan = new WindowsSystem().GetPowerScheme();
        Check(WindowsTweaks.PlanExists(Guid.Parse(plan)), "read-only native power enumeration finds the current Windows plan");
        var native = new WindowsTweaks(); var serializer = new JavaScriptSerializer();
        foreach (string key in new[] { "sticky", "filter", "toggle" })
        {
            var state = native.Prepare(key, 0, null);
            Check(state == null || (serializer.Deserialize<uint[]>(state.Original).Length == (key == "filter" ? 6 : 2)
                && InputTweakRules.AccessibilityShortcutValues(serializer.Deserialize<uint[]>(state.Original)).SequenceEqual(serializer.Deserialize<uint[]>(state.Applied))), key + " native read-only snapshot applies only the safe shortcut rule");
        }
        var mouse = native.Prepare("mouse-acceleration", 0, null);
        Check(mouse == null || InputTweakRules.MouseAccelerationValues(serializer.Deserialize<int[]>(mouse.Original)).SequenceEqual(serializer.Deserialize<int[]>(mouse.Applied)), "mouse snapshot reads acceleration thresholds without changing native input settings");
    }
    private static void InterfaceChecks()
    {
        string exe = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "dist", "LawmurfTweaks.exe")); var assembly = Assembly.LoadFile(exe);
        var storage = Activator.CreateInstance(assembly.GetType("LawmurfTweaks.Storage"), new object[] { Path.Combine(root, "ui-data") });
        var type = assembly.GetType("LawmurfTweaks.AppWindow"); var controller = Activator.CreateInstance(type, new object[] { storage, true });
        var window = (Window)type.GetProperty("Window").GetValue(controller, null);
        var navigation = (StackPanel)window.FindName("Navigation");
        Check(navigation.Children.Count == 3 && ((Button)navigation.Children[0]).Content.ToString().Contains("Booster")
            && ((Button)navigation.Children[1]).Content.ToString().Contains("My rig")
            && System.Windows.Automation.AutomationProperties.GetName((Button)navigation.Children[2]) == "Recovery",
            "production navigation lists Booster, My rig, and Recovery in order");
        var host = (StackPanel)window.FindName("PageHost"); string visible = TextOf(host);
        Check(Descendants(host).OfType<CheckBox>().Any(c => Convert.ToString(c.Tag) == "automatic-mode" && c.IsChecked == true), "automatic profile selection is enabled on the focused gaming tab");
        Check(!Descendants(host).OfType<Expander>().Any(), "booster options have no collapsed sections or submenus");
        var tabs = Descendants(host).OfType<TabControl>().Single(t => Convert.ToString(t.Tag) == "tweak-tabs");
        Check(Convert.ToString(((TabItem)tabs.SelectedItem).Tag) == "Game", "the booster starts with the focused Game tab rather than a single combined list");
        Render(window, "booster-tabs-default-1080.png", 1080, 709);
        tabs.SelectedItem = tabs.Items.Cast<TabItem>().Single(t => Convert.ToString(t.Tag) == "All");
        var allTweaks = Descendants(host).OfType<System.Windows.Controls.Primitives.UniformGrid>().Single(p => Convert.ToString(p.Tag) == "all-tweaks");
        Check(Descendants(allTweaks).OfType<CheckBox>().Count(c => c.Tag is string) == TweakCatalog.Options.Count, "every tweak checkbox shares one searchable list");
        Check(allTweaks.Columns == 4 && allTweaks.Rows == (TweakCatalog.Options.Count + 3) / 4, "the full catalogue retains larger targets in a four-column matrix");
        Check(Descendants(allTweaks).OfType<CheckBox>().Any(c => c.IsHitTestVisible && c.IsChecked == true), "waiting automatic mode previews its saved choices and permits direct mode editing");
        Check(Descendants(host).OfType<Button>().Any(b => Convert.ToString(b.Tag) == "competitive-setup"), "the main booster exposes the manual competitive setup guide");
        Render(window, "booster-simple.png"); CheckFits(window, host, "automatic waiting view at 1280×880");
        Render(window, "booster-simple-1080.png", 1080, 709); CheckFits(window, host, "automatic waiting view at minimum native client size");
        var tags = new HashSet<string>(Descendants(host).OfType<CheckBox>().Where(c => c.Tag is string).Select(c => (string)c.Tag));
        var productionCatalog = (System.Collections.IEnumerable)assembly.GetType("LawmurfTweaks.TweakCatalog").GetField("Options").GetValue(null);
        foreach (var item in productionCatalog) { string id = (string)item.GetType().GetProperty("Id").GetValue(item, null); Check(tags.Contains(id), "production interface exposes built-in action: " + id); }
        var navigate = type.GetMethod("Navigate", BindingFlags.Instance | BindingFlags.NonPublic);
        var gameType = assembly.GetType("LawmurfTweaks.Game"); var game = Activator.CreateInstance(gameType);
        gameType.GetProperty("Name").SetValue(game, "Fortnite", null); gameType.GetProperty("Executable").SetValue(game, @"C:\Games\FortniteClient-Win64-Shipping.exe", null);
        type.GetField("activeGame", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(controller, game);
        object decision = assembly.GetType("LawmurfTweaks.GameProfiles").GetMethod("Decide").Invoke(null, new[] { game });
        type.GetField("profileDecision", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(controller, decision); navigate.Invoke(controller, new object[] { "Booster" });
        Render(window, "booster-auto-fortnite.png"); CheckFits(window, host, "detected competitive profile at 1280×880");
        Check(TextOf(host).Contains("Fortnite") && TextOf(host).Contains("Competitive"), "detected game and the selected title preset are shown together");
        allTweaks = Descendants(host).OfType<System.Windows.Controls.Primitives.UniformGrid>().Single(p => Convert.ToString(p.Tag) == "all-tweaks");
        var effective = type.GetMethod("DecideAutomatic", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(controller, new[] { game });
        var effectiveIds = (IEnumerable<string>)effective.GetType().GetProperty("EnabledIds").GetValue(effective, null);
        Check(Descendants(allTweaks).OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => Convert.ToString(c.Tag)).OrderBy(x => x).SequenceEqual(effectiveIds.OrderBy(x => x)), "the detected title shows the effective automatic mode choices rather than an unrelated manual selection");
        Render(window, "booster-auto-fortnite-1080.png", 1080, 709); CheckFits(window, host, "detected competitive profile at minimum native client size");
        type.GetMethod("Recommended", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(controller, null);
        Check(Descendants(host).OfType<CheckBox>().Any(c => Convert.ToString(c.Tag) == "automatic-mode" && c.IsChecked == false), "manual recommended override switches out of automatic mode");
        Render(window, "booster-manual.png", 1080, 709); CheckFits(window, host, "manual override at minimum native client size");
        CompetitiveGuideChecks(type, controller);
        navigate.Invoke(controller, new object[] { "My rig" }); Render(window, "my-rig.png");
        Check(TextOf(host).Contains("No device-specific tweaks are applied."), "My rig is explicitly informational");
        CheckFits(window, host, "My rig waiting view");
        Check(!TextOf(host).Contains("Apply preset") && !TextOf(host).Contains("Clean system"), "removed cleaner/profile features are absent");
        window.Close();
        var rigType = assembly.GetType("LawmurfTweaks.RigInfo"); object rig = rigType.GetMethod("Scan").Invoke(null, null); string report = (string)rigType.GetMethod("Report").Invoke(rig, null);
        Check(report.Contains("Processor") && report.Contains("Graphics") && report.Contains("Memory") && report.Contains("Storage") && report.Contains("Displays"), "real read-only rig scan produces hardware report with fallback detection");
        // A second isolated controller verifies filled hardware cards, without showing a window.
        controller = Activator.CreateInstance(type, new object[] { storage, true }); window = (Window)type.GetProperty("Window").GetValue(controller, null); host = (StackPanel)window.FindName("PageHost");
        type.GetField("rig", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(controller, rig); navigate.Invoke(controller, new object[] { "My rig" });
        Render(window, "my-rig-loaded.png", 1080, 709); CheckFits(window, host, "My rig with populated device summaries at minimum size"); window.Close();
    }
    private static void CompetitiveGuideChecks(Type type, object controller)
    {
        var guide = (Window)type.GetMethod("CreateCompetitiveSetupDialog", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(controller, null);
        var expected = new[] { "Windows Game Mode", "Background gameplay recording", "Optimizations for windowed games", "NVIDIA Reflex", "Hardware-accelerated GPU scheduling", "Do not disturb", "Steam background downloads" };
        var seen = new HashSet<string>();
        for (int page = 0; page < 4; page++)
        {
            Render(guide, "competitive-setup-" + (page + 1) + ".png", 780, 499);
            var content = (FrameworkElement)guide.Content;
            var cards = Descendants(content).OfType<Border>().Where(b => Convert.ToString(b.Tag) == "competitive-guide-step").ToList();
            Check(cards.Count == (page < 3 ? 2 : 1), "competitive setup page " + (page + 1) + " presents the correct number of steps");
            foreach (var card in cards)
            {
                string title = Descendants(card).OfType<TextBlock>().Select(t => t.Text).Single(expected.Contains);
                Check(seen.Add(title), "competitive setup shows each step once: " + title);
                Check(FitsWithin(card, content) && Descendants(card).OfType<Button>().All(b => FitsWithin(b, card)), "competitive setup card and action buttons fit inside their page: " + title);
            }
            var next = Descendants(content).OfType<Button>().Single(b => Convert.ToString(b.Tag) == "competitive-guide-next");
            var previous = Descendants(content).OfType<Button>().Single(b => Convert.ToString(b.Tag) == "competitive-guide-previous");
            Check(next.IsEnabled == (page < 3) && previous.IsEnabled == (page > 0), "competitive setup navigation reflects page boundaries: " + (page + 1));
            Check(FitsWithin(next, content) && FitsWithin(previous, content) && !Descendants(content).OfType<ScrollViewer>().Any(), "competitive setup pager remains visible without scrolling: " + (page + 1));
            if (page < 3) next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        Check(seen.SetEquals(expected), "all seven manual competitive setup steps are reachable across four pages");
        guide.Close();
    }
    private static bool FitsWithin(FrameworkElement child, FrameworkElement container)
    {
        Point start = child.TranslatePoint(new Point(0, 0), container), end = child.TranslatePoint(new Point(child.ActualWidth, child.ActualHeight), container);
        return start.X >= -1 && start.Y >= -1 && end.X <= container.ActualWidth + 1 && end.Y <= container.ActualHeight + 1;
    }
    private static string TextOf(DependencyObject element)
    {
        var text = new StringBuilder(); var block = element as TextBlock; if (block != null) text.AppendLine(block.Text);
        foreach (object child in LogicalTreeHelper.GetChildren(element)) { var dep = child as DependencyObject; if (dep != null) text.Append(TextOf(dep)); }
        return text.ToString();
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject element)
    {
        yield return element;
        foreach (object child in LogicalTreeHelper.GetChildren(element)) { var dependency = child as DependencyObject; if (dependency != null) foreach (var descendant in Descendants(dependency)) yield return descendant; }
    }
    private static void CheckFits(Window window, StackPanel host, string description)
    {
        var scroll = (ScrollViewer)window.FindName("PageScroll");
        Check(scroll.VerticalScrollBarVisibility == ScrollBarVisibility.Auto && scroll.HorizontalScrollBarVisibility == ScrollBarVisibility.Disabled, description + " supports vertical scrolling for larger controls");
        var last = host.Children.OfType<FrameworkElement>().Last();
        Point bottom = last.TranslatePoint(new Point(0, last.ActualHeight), scroll);
        Check(bottom.Y <= scroll.ExtentHeight + scroll.Padding.Top + 1, description + " keeps the final row reachable in the scroll extent");
        var grid = Descendants(host).OfType<System.Windows.Controls.Primitives.UniformGrid>().FirstOrDefault(p => Convert.ToString(p.Tag) == "all-tweaks");
        if (grid != null) Check(Descendants(grid).OfType<CheckBox>().All(c => FitsWithin(c, grid) && c.ActualHeight >= 20), description + " keeps all larger selection targets reachable without overlap");
    }
    private static void Render(Window window, string name, int width = 1280, int height = 880)
    {
        var content = (FrameworkElement)window.Content; content.Measure(new Size(width, height)); content.Arrange(new Rect(0, 0, width, height)); content.UpdateLayout();
        var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); image.Render(content); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
        using (var stream = File.Create(Path.Combine(root, name))) encoder.Save(stream);
    }
    private sealed class FakeSystem : IBoostSystem
    {
        public string Scheme = "original";
        public int Priority = (int)ProcessPriorityClass.Normal;
        public bool IdentityMatches = true, FailRestore;
        public string GetPowerScheme() { return Scheme; }
        public void SetPowerScheme(string value) { if (FailRestore && value == "original") throw new IOException("simulated restore failure"); Scheme = value; }
        public PriorityChange Inspect(int pid, int target) { return new PriorityChange { Pid = pid, StartTicks = 123, Name = "test-game", Original = Priority, Applied = target }; }
        public bool IsSameProcess(PriorityChange change) { return IdentityMatches; }
        public int GetPriority(int pid) { return Priority; }
        public void SetPriority(int pid, int value) { if (FailRestore && value == (int)ProcessPriorityClass.Normal) throw new IOException("simulated restore failure"); Priority = value; }
    }
    private sealed class FakeTweaks : ITweakPlatform
    {
        private readonly Storage store;
        public readonly Dictionary<string, string> Values = new Dictionary<string, string>();
        public readonly List<string> Actions = new List<string>(), Restored = new List<string>();
        public string FailAfterApply;
        public bool Journaled = true, FailRestore, NoOp, ExternalServiceStop;
        public FakeTweaks(Storage value) { store = value; }
        private string Id(TweakChange change) { return change.Key + (change.Key == "service" ? ":" + change.Argument : ""); }
        public TweakChange Prepare(string key, int pid, string argument)
        {
            if (NoOp) return null;
            var change = new TweakChange { Key = key, Pid = pid, Argument = argument, Original = "baseline", Applied = key == "power-session" ? argument : "boosted" };
            Values[Id(change)] = "baseline"; return change;
        }
        public void Apply(TweakChange change)
        {
            var journal = store.Read<BoostJournal>("boost-journal.json", () => null);
            if (journal == null || !journal.Tweaks.Any(t => t.Key == change.Key && t.Pid == change.Pid && t.Argument == change.Argument)) Journaled = false;
            if (ExternalServiceStop && change.Key == "service") { change.NoChange = true; Values[Id(change)] = "externally-stopped"; return; }
            Actions.Add(Id(change)); Values[Id(change)] = change.Applied;
            if (FailAfterApply == change.Key) throw new IOException("simulated partially applied action");
        }
        public void Restore(TweakChange change)
        {
            if (FailRestore) throw new IOException("simulated restore failure"); Restored.Add(Id(change));
            if (Values[Id(change)] == change.Applied) Values[Id(change)] = change.Original;
        }
    }
}
