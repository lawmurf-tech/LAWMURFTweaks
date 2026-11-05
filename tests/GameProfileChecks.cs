using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using LawmurfTweaks;

public static class GameProfileChecks
{
    private const string Fortnite = @"C:\Games\Fortnite\FortniteClient-Win64-Shipping.exe";
    private const string Valorant = @"C:\Games\Valorant\VALORANT-Win64-Shipping.exe";
    private const string Terraria = @"C:\Games\Terraria\Terraria.exe";
    private const string Unknown = @"C:\Games\Custom\CustomGame.exe";

    public static void Run(Action<bool, string> Check, Func<string, Storage> Store)
    {
        ProfileRules(Check); Detection(Check); Selection(Check); Sessions(Check, Store); PriorityRetries(Check, Store);
    }

    private static void ProfileRules(Action<bool, string> Check)
    {
        var competitive = GameProfiles.Decide(GameProfiles.RecogniseExecutable(Fortnite));
        var general = GameProfiles.Decide(new Game { Name = "A custom tracked game", Executable = Unknown });
        var light = GameProfiles.Decide(GameProfiles.RecogniseExecutable(Terraria));
        var simulation = GameProfiles.Decide(GameProfiles.RecogniseExecutable(@"C:\Games\Cities2.exe"));
        Check(competitive.Key == "competitive" && Ids(competitive) == "cpu-core,filter,game-priority,game-qos,power,service-DiagTrack,service-MapsBroker,service-WSearch,sticky,toggle,windows-key", "competitive game rule selects eleven documented controls");
        Check(competitive.Options.UnparkCores && competitive.Options.PrioritiseGame && competitive.Options.PreventEfficiencyThrottling && !competitive.Options.DisableCpuIdle, "competitive rule independently selects unparking, game priority and execution QoS without disabling CPU idle states");
        Check(general.Key == "general" && Ids(general) == "filter,power,service-DiagTrack,service-WSearch,sticky,toggle,windows-key", "unknown tracked games receive the general seven-control preset");
        Check(light.Key == "light" && Ids(light) == "filter,service-DiagTrack,sticky,toggle,windows-key" && !light.Options.HighPerformance, "light-touch games select five controls and retain the current power plan");
        Check(simulation.Key == "simulation" && Ids(simulation) == "cpu-core,filter,game-priority,game-qos,power,service-DiagTrack,service-WSearch,sticky,toggle,windows-key", "simulation and strategy titles select their ten-control preset");
        Check(!general.Options.PreventEfficiencyThrottling && !general.Options.PrioritiseGame && !light.Options.PreventEfficiencyThrottling && !light.Options.PrioritiseGame, "general and light-touch profiles preserve the game's execution QoS and priority defaults");
        foreach (string stem in new[] { "FlightSimulator", "FlightSimulator2024", "Cities", "Cities2", "CivilizationVI", "CivilizationVI_DX12", "acs", "acs_x86" })
            Check(GameProfiles.Decide(GameProfiles.RecogniseExecutable(Path.Combine(@"C:\Fixtures", stem + ".exe"))).Key == "simulation", "simulation rule covers the named executable: " + stem);
        Check(GameProfiles.Decide(null).Key == "idle" && GameProfiles.Decide(null).EnabledIds.Count == 0, "no game produces an idle decision without enabled tweaks");
        var idle = GameProfiles.ForNoGame();
        Check(idle.AutoBoost && TweakCatalog.Options.All(o => !o.Read(idle)), "idle options remain ready for detection while selecting no tweaks");
        Check(GameProfiles.Decide(new Game { Name = "Counter Strike 2", Executable = Unknown }).Key == "competitive", "explicit tracked names use exact punctuation-normalised title fallback");
        Check(GameProfiles.Decide(new Game { Name = "Counter Strike 2 fan utility", Executable = Unknown }).Key == "general", "friendly-title fallback does not use partial-name guesses");
        Check(GameProfiles.Decide(new Game { Name = "GO", Executable = Unknown }).Key == "general", "short unrelated friendly names cannot trigger competitive presets");
        Check(GameProfiles.RecogniseExecutable(Valorant).Id == "auto-valorant", "recognition assigns a stable game identity");
        var siege = GameProfiles.RecogniseExecutable(@"D:\Games\RainbowSix.exe");
        var siegeDx = GameProfiles.RecogniseExecutable(@"D:\Games\RainbowSix_DX12.exe");
        Check(siege != null && siegeDx != null && siege.Id == siegeDx.Id, "known executable variants share their game's stable identity");
        Check(GameProfiles.RecogniseExecutable(Fortnite).Executable == Fortnite, "recognition preserves the actual executable path");
        Check(GameProfiles.RecogniseExecutable(@"C:\Games\FORTNITECLIENT-WIN64-SHIPPING.EXE") != null, "known executable matching is case-insensitive");
        foreach (string stem in GameProfiles.ExecutableNames)
        {
            var known = GameProfiles.RecogniseExecutable(Path.Combine(@"C:\Fixtures", stem + ".exe"));
            Check(known != null && !String.IsNullOrEmpty(known.Id), "exact known game alias is recognisable: " + stem);
            var decision = GameProfiles.Decide(known);
            Check(SafeAutomaticOptions(decision.Options) && decision.Options.DisableStickyKeys && decision.Options.DisableFilterShortcut && decision.Options.DisableToggleShortcut, "automatic rule includes safe shortcut guards and limits intrusive settings: " + stem);
            Check(decision.EnabledIds.SequenceEqual(TweakCatalog.Options.Where(o => o.Read(decision.Options)).Select(o => o.Id).OrderBy(id => id, StringComparer.Ordinal)), "automatic displayed choices match catalogue settings exactly: " + stem);
        }
        Check(GameProfiles.ExecutableNames.Distinct(StringComparer.OrdinalIgnoreCase).Count() == GameProfiles.SupportedExecutableCount, "supported-alias count describes distinct executable names");
        foreach (string name in new[] { "steam.exe", "EpicGamesLauncher.exe", "RiotClientServices.exe", "FortniteLauncher.exe", "game.exe", "Shipping.exe", "javaw.exe", "Mycs2.exe", "cod-helper.exe", "FortniteClient-Win64-Shipping-test.exe", "FortniteClient-Win64-Shipping.dll" })
            Check(GameProfiles.RecogniseExecutable(Path.Combine(@"C:\Fixtures", name)) == null, "auto recognition rejects launchers and broad lookalikes: " + name);
        Check(GameProfiles.RecogniseExecutable(null) == null && GameProfiles.RecogniseExecutable("") == null, "recognition handles missing executable paths");
        Check(SafeAutomaticOptions(general.Options) && SafeAutomaticOptions(light.Options) && SafeAutomaticOptions(simulation.Options) && SafeAutomaticOptions(idle), "fallback and idle profiles retain the automatic-action allowlist");
        competitive.Options.HighPerformance = false; competitive.Options.BackgroundApps.Add("Discord"); competitive.Options.Services.Add("Spooler"); competitive.EnabledIds.Clear();
        var fresh = GameProfiles.Decide(GameProfiles.RecogniseExecutable(Fortnite));
        Check(fresh.Options.HighPerformance && fresh.Options.BackgroundApps.Count == 0 && fresh.Options.Services.OrderBy(s => s, StringComparer.Ordinal).SequenceEqual(new[] { "DiagTrack", "MapsBroker", "WSearch" }) && fresh.EnabledIds.Count == 11, "profile decisions return independent fresh settings and action lists");
        Check(fresh.Signature == GameProfiles.Decide(GameProfiles.RecogniseExecutable(Valorant)).Signature, "games sharing the same setting rule share its stable signature");
        Check(new[] { fresh.Signature, general.Signature, light.Signature, simulation.Signature }.Distinct().Count() == 4, "different game setting sets have distinct signatures");
    }

    private static bool SafeAutomaticOptions(Preferences p)
    {
        return p.AutoBoost && !p.DisableCpuIdle && !p.SuspendApps && !p.TrimWorkingSets && !p.SuspendExplorer && !p.GameDesktop
            && !p.LowerBackgroundCpuPriority && !p.LowerBackgroundMemoryPriority && !p.BackgroundEcoQos && p.BackgroundResourceApps.Count == 0
            && !p.DisableMouseAcceleration && !p.ClearClipboard && !p.PauseUpdates && p.BackgroundApps.Count == 0
            && p.Services.All(s => new[] { "WSearch", "DiagTrack", "MapsBroker" }.Contains(s, StringComparer.OrdinalIgnoreCase));
    }
    private static string Ids(GameProfileDecision decision) { return String.Join(",", decision.EnabledIds.OrderBy(s => s, StringComparer.Ordinal)); }
    private static GameProcessSnapshot Process(int pid, string path, long start = 1000)
    { return new GameProcessSnapshot { Pid = pid, Executable = path, StartTicks = start }; }
    private static GameDetectionSnapshot Snapshot(string path, int pid = 42, long start = 1000, bool foreground = true)
    { return GameDetector.Match(new[] { Process(pid, path, start) }, new Game[0], foreground ? pid : 0); }

    private static void Detection(Action<bool, string> Check)
    {
        var known = GameDetector.Match(new[] { Process(42, Fortnite) }, new Game[0], 42);
        Check(known.Games.Count == 1 && known.Games[0].Foreground && known.Games[0].Pids.SequenceEqual(new[] { 42 }), "known running games are matched without a manual library entry");
        Check(GameDetector.Match(new[] { Process(42, Unknown) }, new Game[0], 42).Games.Count == 0, "unknown untracked executables are not guessed to be games");
        var tracked = new Game { Id = "custom", Name = "My custom game", Executable = Unknown.ToLowerInvariant() };
        var match = GameDetector.Match(new[] { Process(43, Unknown) }, new[] { tracked }, 43);
        Check(match.Games.Count == 1 && Object.ReferenceEquals(match.Games[0].Game, tracked), "unknown configured executables match by full path without case sensitivity");
        Check(GameDetector.Match(new[] { Process(43, @"C:\Other\CustomGame.exe") }, new[] { tracked }, 43).Games.Count == 0, "a matching filename in another directory is not a tracked game");
        var renamed = new Game { Id = "saved-fortnite", Name = "My tournament game", Executable = Fortnite };
        Check(Object.ReferenceEquals(GameDetector.Match(new[] { Process(42, Fortnite) }, new[] { renamed }, 42).Games[0].Game, renamed), "configured game metadata is retained ahead of automatic labels");
        var processes = new[] { Process(44, Fortnite, 2000), Process(42, Fortnite), Process(42, Fortnite), Process(43, Terraria) };
        var several = GameDetector.Match(processes, new Game[0], 43);
        Check(several.Games.Count == 2 && several.AllPids.OrderBy(p => p).SequenceEqual(new[] { 42, 43, 44 }), "matching groups child processes and removes repeated PID entries");
        Check(several.Games.Single(g => g.Game.Executable == Terraria).Foreground && !several.Games.Single(g => g.Game.Executable == Fortnite).Foreground, "foreground state belongs to the correct game among multiple games");
        var reordered = GameDetector.Match(processes.Reverse(), new Game[0], 43);
        Check(several.Games.Single(g => g.Game.Executable == Fortnite).InstanceKey == reordered.Games.Single(g => g.Game.Executable == Fortnite).InstanceKey, "game instance identity is stable under snapshot process ordering");
        Check(Snapshot(Fortnite, 42, 1000).Games[0].InstanceKey != Snapshot(Fortnite, 42, 2000).Games[0].InstanceKey, "reused PID with a different start time has a new game instance identity");
        Check(GameDetector.Match(new[] { Process(0, Fortnite), Process(42, Fortnite, 0), Process(43, "") }, new Game[0], 0).Games.Count == 0, "invalid process identity snapshots do not become detected games");
    }

    private static void Selection(Action<bool, string> Check)
    {
        var state = new GameSelectionState(); var a = Snapshot(Fortnite); var b = Snapshot(Terraria, 43);
        state.Observe(a); string original = state.Current.InstanceKey;
        state.Observe(new GameDetectionSnapshot());
        Check(state.Current != null && state.Current.InstanceKey == original && !state.ConfirmedExit, "one missing capture retains the selected game during the grace period");
        state.SuppressCurrent(); state.Observe(new GameDetectionSnapshot());
        Check(state.Current == null && state.ConfirmedExit, "the second consecutive missing capture confirms the game exit");
        state.Observe(a); state.SuppressCurrent(); state.Observe(new GameDetectionSnapshot()); state.Observe(a);
        Check(state.IsSuppressed, "manual restoration suppression survives one missing capture and a returning game");
        state.Observe(Snapshot(Fortnite, 42, 2000));
        Check(!state.IsSuppressed && state.Current.InstanceKey != original, "same-title PID reuse does not inherit suppression from the exited game instance");
        state.SuppressCurrent(); state.ResumeCurrent(); Check(!state.IsSuppressed, "explicit resume releases suppression for the current game");
        var both = GameDetector.Match(new[] { Process(42, Fortnite), Process(43, Terraria) }, new Game[0], 43);
        state.Observe(both); Check(state.Current.Game.Executable == Terraria, "foreground game wins when several games are detected");
        state.Observe(GameDetector.Match(new[] { Process(42, Fortnite), Process(43, Terraria) }, new Game[0], 0));
        Check(state.Current.Game.Executable == Terraria, "alt-tabbing away keeps the previous game profile stable");
        state.Observe(a); state.SuppressCurrent(); state.ClearSuppression(); Check(!state.IsSuppressed, "clearing suppression permits automatic boosting again");
        int token = state.Version; Check(state.Accepts(token), "current revision token permits a matching detection result");
        state.Invalidate(); Check(!state.Accepts(token) && state.Accepts(state.Version), "manual changes invalidate stale detection revision tokens");
        token = state.Version; state.SuppressCurrent(); Check(!state.Accepts(token), "manual suppression invalidates in-flight detection results");
        original = state.Current.InstanceKey; state.Close(); state.Observe(b);
        Check(!state.Accepts(state.Version) && state.Current.InstanceKey == original, "closed selection state rejects late results and observations");
    }

    private static void Sessions(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var compA = GameProfiles.Decide(GameProfiles.RecogniseExecutable(Fortnite));
        var compB = GameProfiles.Decide(GameProfiles.RecogniseExecutable(Valorant));
        var general = GameProfiles.Decide(new Game { Name = "Custom game", Executable = Unknown });
        var f = new Fixture(Store("profile-session-switch"));
        var result = f.Session.Apply("game-a", compA, new[] { 42 }, f.Watchdog);
        Check(result.Started && f.Session.AppliedInstance == "game-a" && f.Session.AppliedProfile.Signature == compA.Signature, "automatic session records the applied game instance and decision");
        f.Trace.Clear(); result = f.Session.Apply("game-b", general, new[] { 43 }, f.Watchdog);
        Check(result.Started && Before(f.Trace, "restore:power-session", "watchdog") && Before(f.Trace, "priority:42:Normal", "watchdog"), "switching games restores old CPU/power actions before starting the next profile");
        Check(f.System.Priority(42) == ProcessPriorityClass.Normal && f.Session.AppliedInstance == "game-b", "game switch leaves the previous process at its original priority");
        f.Session.Restore();

        f = new Fixture(Store("profile-session-same-rule")); f.Session.Apply("fortnite-instance", compA, new[] { 42 }, f.Watchdog);
        int starts = f.Watchdogs, applies = f.Tweaks.ApplyCount; f.Trace.Clear();
        result = f.Session.Apply("fortnite-instance", GameProfiles.Decide(GameProfiles.RecogniseExecutable(Fortnite)), new[] { 42 }, f.Watchdog);
        Check(!result.Started && f.Watchdogs == starts && f.Tweaks.ApplyCount == applies && f.Trace.Count == 0, "repeated captures of the same game instance do not restart its boost");
        result = f.Session.Apply("fortnite-instance", compA, new[] { 42, 44 }, f.Watchdog);
        Check(!result.Started && f.Watchdogs == starts && f.System.Priority(44) == ProcessPriorityClass.AboveNormal, "a new child PID joins the existing game session without reapplying its power plan");
        f.Trace.Clear(); result = f.Session.Apply("valorant-instance", compB, new[] { 43 }, f.Watchdog);
        Check(result.Started && f.Watchdogs == starts + 1 && Before(f.Trace, "priority:42:Normal", "watchdog") && f.System.Priority(43) == ProcessPriorityClass.AboveNormal, "a different game using the same rule restores old targets and applies new targets");
        f.Session.Restore();

        f = new Fixture(Store("profile-session-pid-reuse")); f.Session.Apply("title:42@1", compA, new[] { 42 }, f.Watchdog); f.System.Restart(42); f.Trace.Clear();
        result = f.Session.Apply("title:42@2", compA, new[] { 42 }, f.Watchdog);
        Check(result.Started && f.System.Inspects(42) == 2 && f.System.Priority(42) == ProcessPriorityClass.AboveNormal, "same-title reused PID starts a fresh profile session with fresh process identity"); f.Session.Restore();

        f = new Fixture(Store("profile-session-pending-restore")); f.Session.Apply("game-a", compA, new[] { 42 }, f.Watchdog); f.Tweaks.FailRestore = true;
        starts = f.Watchdogs; result = f.Session.Apply("game-b", general, new[] { 43 }, f.Watchdog);
        Check(result.RestorePending && !result.Started && f.Watchdogs == starts && f.Service.Active, "failed old-profile restoration blocks the next profile from starting");
        Check(f.Session.RestorePending && f.Session.AppliedInstance == "game-a" && Object.ReferenceEquals(f.Session.AppliedProfile, compA), "restore failure preserves the applied profile instead of reporting the requested new profile");
        f.Tweaks.FailRestore = false; result = f.Session.Apply("game-b", general, new[] { 43 }, f.Watchdog);
        Check(result.Started && !result.RestorePending && !f.Session.RestorePending && f.Session.AppliedInstance == "game-b", "successful restore retry then starts the waiting game profile");
        result = f.Session.Apply(null, null, new int[0], f.Watchdog);
        Check(!result.Started && !result.RestorePending && !f.Service.Active && f.Session.AppliedProfile == null && f.Session.AppliedInstance == null, "confirmed game exit restores and clears the applied profile");
        f.Session.Restore();

        f = new Fixture(Store("profile-session-manual")); f.Session.Apply("automatic-game", compA, new[] { 42 }, f.Watchdog); f.Trace.Clear();
        result = f.Session.StartManual(new Preferences { HighPerformance = false, DisableStickyKeys = true }, new[] { 42 }, f.Watchdog);
        Check(result.Started && f.Session.AppliedInstance == "manual" && f.Session.AppliedProfile == null && Before(f.Trace, "restore:power-session", "watchdog") && f.Trace.Contains("apply:sticky"), "manual boost restores an automatic session before applying manual selections");
        result = f.Session.Restore(); Check(!result.RestorePending && !f.Service.Active && f.Session.AppliedInstance == null, "manual restore clears the manual session and its recorded state");
        f.Session.Apply("automatic-game", compA, new[] { 42 }, f.Watchdog); f.Tweaks.FailRestore = true; starts = f.Watchdogs;
        result = f.Session.StartManual(new Preferences { HighPerformance = false }, new int[0], f.Watchdog);
        Check(result.RestorePending && !result.Started && f.Watchdogs == starts && f.Session.AppliedInstance == "automatic-game", "manual start cannot bypass a pending automatic-profile restoration");
        f.Tweaks.FailRestore = false; f.Session.Restore();

        f = new Fixture(Store("profile-suppressed-foreground-return")); var selection = new GameSelectionState();
        var gameA = Snapshot(Fortnite, 42); var gameB = Snapshot(Valorant, 43);
        selection.Observe(gameA); selection.SuppressCurrent(); selection.Observe(gameB);
        f.Session.Apply(selection.Current.InstanceKey, compB, selection.Current.Pids, f.Watchdog);
        Check(f.Service.Active && !selection.IsSuppressed, "a different foreground game may boost while the earlier game instance remains paused");
        selection.Observe(gameA);
        if (selection.IsSuppressed && f.Service.Active && f.Session.AppliedInstance != selection.Current.InstanceKey) f.Session.Restore();
        Check(selection.IsSuppressed && !f.Service.Active && f.Session.AppliedInstance == null, "returning to a paused game restores the other game's boost and retains the paused instance suppression");
    }

    private static void PriorityRetries(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var f = new Fixture(Store("profile-priority-attempts")); f.System.Denied.Add(42);
        var options = new Preferences { HighPerformance = false, PrioritiseGame = true };
        f.Service.Start(options, new[] { 42 }, f.Watchdog);
        for (int i = 0; i < 8; i++) f.Service.IncludeGames(new[] { 42 }, true);
        Check(f.System.Inspects(42) == 1, "denied game priority is attempted once per PID during a session");
        f.Service.IncludeGames(new[] { 43, 43 }, true); f.Service.IncludeGames(new[] { 43 }, true);
        Check(f.System.Inspects(43) == 1 && f.System.Priority(43) == ProcessPriorityClass.AboveNormal, "new child process priority is attempted once without duplicate writes");
        f.Service.Restore(); f.Service.Start(options, new[] { 42 }, f.Watchdog);
        Check(f.System.Inspects(42) == 2, "starting a new session resets the denied-priority attempt limit"); f.Service.Restore();
    }

    private static bool Before(List<string> trace, string earlier, string later)
    { int a = trace.IndexOf(earlier), b = trace.IndexOf(later); return a >= 0 && b > a; }

    private sealed class Fixture
    {
        public readonly List<string> Trace = new List<string>();
        public readonly FakeSystem System;
        public readonly FakeTweaks Tweaks;
        public readonly BoostService Service;
        public readonly GameProfileSession Session;
        public int Watchdogs;
        public Fixture(Storage store)
        { System = new FakeSystem(Trace); Tweaks = new FakeTweaks(Trace); Service = new BoostService(store, System, Tweaks); Session = new GameProfileSession(Service); }
        public void Watchdog() { Watchdogs++; Trace.Add("watchdog"); }
    }
    private sealed class FakeSystem : IBoostSystem
    {
        private readonly List<string> trace;
        private readonly Dictionary<int, ProcessPriorityClass> priorities = new Dictionary<int, ProcessPriorityClass>();
        private readonly Dictionary<int, long> starts = new Dictionary<int, long>();
        private readonly Dictionary<int, int> inspections = new Dictionary<int, int>();
        private string scheme = "original-plan";
        public readonly HashSet<int> Denied = new HashSet<int>();
        public FakeSystem(List<string> events) { trace = events; }
        public ProcessPriorityClass Priority(int pid) { ProcessPriorityClass value; return priorities.TryGetValue(pid, out value) ? value : ProcessPriorityClass.Normal; }
        public int Inspects(int pid) { int count; return inspections.TryGetValue(pid, out count) ? count : 0; }
        private long Start(int pid) { long value; if (!starts.TryGetValue(pid, out value)) starts[pid] = value = 100000 + pid; return value; }
        public void Restart(int pid) { starts[pid] = Start(pid) + 1; priorities[pid] = ProcessPriorityClass.Normal; }
        public string GetPowerScheme() { return scheme; }
        public void SetPowerScheme(string value) { scheme = value; trace.Add("power:" + value); }
        public PriorityChange Inspect(int pid, int target)
        {
            inspections[pid] = Inspects(pid) + 1;
            if (Denied.Contains(pid)) throw new UnauthorizedAccessException("simulated process protection");
            return new PriorityChange { Pid = pid, Name = "fixture-game-" + pid, StartTicks = Start(pid), Original = (int)Priority(pid), Applied = target };
        }
        public bool IsSameProcess(PriorityChange change) { return Start(change.Pid) == change.StartTicks; }
        public int GetPriority(int pid) { return (int)Priority(pid); }
        public void SetPriority(int pid, int value) { priorities[pid] = (ProcessPriorityClass)value; trace.Add("priority:" + pid + ":" + priorities[pid]); }
    }
    private sealed class FakeTweaks : ITweakPlatform
    {
        private readonly List<string> trace;
        private readonly Dictionary<string, string> values = new Dictionary<string, string>();
        public bool FailRestore;
        public int ApplyCount;
        public FakeTweaks(List<string> events) { trace = events; }
        private static string Id(TweakChange change) { return change.Key + "|" + change.Pid + "|" + (change.Key == "service" ? change.Argument : ""); }
        public TweakChange Prepare(string key, int pid, string argument)
        {
            var change = new TweakChange { Key = key, Pid = pid, Argument = argument, Applied = key == "power-session" ? argument : "applied" };
            string before; change.Original = values.TryGetValue(Id(change), out before) ? before : "baseline"; return change;
        }
        public void Apply(TweakChange change) { ApplyCount++; values[Id(change)] = change.Applied; trace.Add("apply:" + change.Key); }
        public void Restore(TweakChange change)
        {
            if (FailRestore) { trace.Add("restore-failed:" + change.Key); throw new IOException("simulated pending restore"); }
            string current; if (values.TryGetValue(Id(change), out current) && current == change.Applied) values[Id(change)] = change.Original;
            trace.Add("restore:" + change.Key);
        }
    }
}
