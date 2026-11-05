using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using LawmurfTweaks;

// Tests new-session boundaries and old-session recovery through fakes only.
public static class PerformanceScopeChecks
{
    private static readonly string[] Retired = { "clipboard", "explorer", "game-desktop", "service-PcaSvc", "service-Spooler", "service-MapsBroker", "service-Fax" };
    public static void Run(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var catalogue = TweakCatalog.Options;
        Check(catalogue.All(t => !String.IsNullOrWhiteSpace(t.PerformanceReason) && !String.IsNullOrWhiteSpace(t.SourceUrl)
            && Uri.IsWellFormedUriString(t.SourceUrl, UriKind.Absolute)), "every selectable gaming control explains its performance or input-continuity mechanism and links a primary reference");
        Check(!catalogue.Any(t => Retired.Contains(t.Id) || new[] { "Desktop", "Explorer", "Privacy", "Search", "Notifications" }.Contains(t.Category)),
            "the active catalogue excludes clipboard clearing, shell tricks, idle services and unrelated desktop/privacy controls");
        Check(WindowsSettingsCatalog.Options.Select(t => t.Id).OrderBy(s => s).SequenceEqual(new[] { "windows-background-capture", "windows-game-capture", "windows-game-dvr", "windows-game-mode" }),
            "only Game Mode and gameplay-capture preferences remain selectable in the registry catalogue");
        Check(catalogue.Count(t => WindowsSettingsCatalog.Find(t.Id) != null) == WindowsSettingsCatalog.Options.Count,
            "legacy recovery-only Windows definitions do not inflate the selectable feature count");

        var serializer = new JavaScriptSerializer();
        string active = WindowsSettingsCatalog.Options.First().Id;
        var legacy = new Preferences { HighPerformance = false, BlockWindowsKey = false, ClearClipboard = true, SuspendExplorer = true, GameDesktop = true,
            Services = new List<string> { "PcaSvc", "Spooler", "MapsBroker", "Fax", "WSearch", "DiagTrack", "WinDefend" },
            WindowsSettings = new List<string> { "windows-extensions", "windows-dark-apps", "windows-advertising-id", "unknown-setting", active },
            GamingPowerTweaks = new List<string> { "unknown-power-setting" } };
        string original = serializer.Serialize(legacy);
        var current = PerformanceScope.ForSession(legacy);
        Check(!current.ClearClipboard && !current.SuspendExplorer && !current.GameDesktop
            && current.Services.OrderBy(s => s).SequenceEqual(new[] { "DiagTrack", "WSearch" }) && current.WindowsSettings.SequenceEqual(new[] { active })
            && current.GamingPowerTweaks.Count == 0, "saved retired and unknown selections cannot enter a fresh gaming session");
        current.Services.Clear(); current.WindowsSettings.Clear();
        Check(serializer.Serialize(legacy) == original, "new-session filtering clones saved selections instead of mutating the caller or old recovery data");
        var nullable = serializer.Deserialize<Preferences>("{\"BackgroundApps\":null,\"Services\":null,\"WindowsSettings\":null,\"GamingPowerTweaks\":null}");
        var normalized = PerformanceScope.ForSession(nullable);
        Check(normalized.BackgroundApps != null && normalized.Services != null && normalized.WindowsSettings != null && normalized.GamingPowerTweaks != null,
            "previous-version null selection lists normalize before session filtering");

        var store = Store("perf-boundary"); var platform = new FakePlatform(); var service = new BoostService(store, new NoSystem(), platform);
        service.Start(legacy, new int[0], () => { });
        Check(service.Journal != null && !service.Journal.Options.ClearClipboard && !service.Journal.Options.SuspendExplorer && !service.Journal.Options.GameDesktop,
            "BoostService journals the filtered new-session options even when called directly with old saved preferences");
        Check(platform.Applied.OrderBy(s => s).SequenceEqual(new[] { "service:DiagTrack", "service:WSearch", "windows-setting:" + active }),
            "the new-session mutation pipeline receives only the retained contention services and selected gameplay preference");
        service.Restore();

        foreach (var mode in BoostModes.All)
        {
            var choices = new ModeCustomization(); foreach (string id in Retired.Concat(new[] { "windows-extensions", "windows-advertising-id" })) choices.Set(id, true);
            var decision = AutomaticPolicy.Build(new Game { Name = "Scope game", Executable = @"C:\Games\ScopeGame.exe" }, mode.Id, null,
                new Dictionary<string, ModeCustomization> { { mode.Id, choices } });
            Check(!decision.EnabledIds.Any(id => Retired.Contains(id) || id == "windows-extensions" || id == "windows-advertising-id")
                && !decision.Options.ClearClipboard && !decision.Options.SuspendExplorer && !decision.Options.GameDesktop,
                "retired saved mode overrides remain inert in automatic " + mode.Name);
        }
        LegacyRecovery(Check, Store);
    }
    private static void LegacyRecovery(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var definition = WindowsSettingsCatalog.Find("windows-extensions");
        Check(definition != null && WindowsSettingsCatalog.FindActive(definition.Id) == null,
            "a retired Windows preference remains addressable for recovery but is absent from new-session lookup");
        var registry = new FakeRegistry { Current = definition.Applied };
        var adapter = new WindowsSettingsTweaks(registry, () => 30000);
        bool refused = false;
        try { refused = adapter.Prepare("windows-setting", 0, definition.Id) == null; }
        catch (InvalidOperationException) { refused = true; }
        Check(refused && registry.Mutations == 0, "retired Windows preferences cannot be freshly prepared for mutation");
        var json = new JavaScriptSerializer();
        var journal = new BoostJournal { Generation = "legacy-performance-scope", Options = new Preferences { ClearClipboard = true, SuspendExplorer = true, GameDesktop = true },
            Tweaks = new List<TweakChange> {
                new TweakChange { Key = "windows-setting", Argument = definition.Id, Original = json.Serialize(new WindowsRegistryValue()), Applied = json.Serialize(definition.Applied), Existed = false, ValueKind = 0, ApplyCompleted = true },
                new TweakChange { Key = "explorer", Pid = 42, Original = "Running", Applied = "Suspended", ApplyCompleted = true },
                new TweakChange { Key = "service", Argument = "MapsBroker", Original = "Running", Applied = "Stopped", ApplyCompleted = true }
            } };
        var store = Store("perf-recovery"); store.Write("boost-journal.json", journal);
        var platform = new FakePlatform(adapter); var service = new BoostService(store, new NoSystem(), platform); service.Recover();
        Check(!registry.Current.Exists && registry.Mutations == 1 && platform.Restored.Contains("explorer:") && platform.Restored.Contains("service:MapsBroker")
            && !service.Active && !store.Exists("boost-journal.json"),
            "recovery still restores an old desktop preference, shell suspension and retired service even though fresh sessions reject them");
    }
    private sealed class FakeRegistry : IWindowsSettingsRegistry
    {
        public WindowsRegistryValue Current = new WindowsRegistryValue(); public int Mutations;
        public WindowsRegistryValue Read(string path, string name) { return Current; }
        public void Write(string path, string name, WindowsRegistryValue value) { Current = value; Mutations++; }
        public void Delete(string path, string name) { Current = new WindowsRegistryValue(); Mutations++; }
    }
    private sealed class FakePlatform : ITweakPlatform
    {
        private readonly WindowsSettingsTweaks registry;
        public readonly List<string> Applied = new List<string>(), Restored = new List<string>();
        public FakePlatform(WindowsSettingsTweaks registry = null) { this.registry = registry; }
        public TweakChange Prepare(string key, int pid, string argument)
        { return new TweakChange { Key = key, Pid = pid, Argument = argument, Original = "Original", Applied = "Applied" }; }
        public void Apply(TweakChange change) { Applied.Add(change.Key + ":" + change.Argument); }
        public void Restore(TweakChange change)
        { if (change.Key == "windows-setting" && registry != null) registry.Restore(change); Restored.Add(change.Key + ":" + change.Argument); }
    }
    private sealed class NoSystem : IBoostSystem
    {
        public string GetPowerScheme() { throw new Exception("Unexpected live power read"); }
        public void SetPowerScheme(string value) { throw new Exception("Unexpected live power mutation"); }
        public PriorityChange Inspect(int pid, int priority) { throw new Exception("Unexpected live process read"); }
        public bool IsSameProcess(PriorityChange value) { throw new Exception("Unexpected live process read"); }
        public int GetPriority(int pid) { throw new Exception("Unexpected live process read"); }
        public void SetPriority(int pid, int priority) { throw new Exception("Unexpected live process mutation"); }
    }
}
