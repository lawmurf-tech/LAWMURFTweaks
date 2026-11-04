using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using LawmurfTweaks;

public static class QosChecks
{
    public static void Run(Action<bool, string> Check, Func<string, Storage> Store)
    {
        Rules(Check); InvalidRecords(Check); Routing(Check, Store); SkippedAndFailed(Check, Store);
    }
    private static void Rules(Action<bool, string> Check)
    {
        foreach (var state in new[] { new uint[] { 1, 0, 0 }, new uint[] { 1, 0, 1 }, new uint[] { 1, 1, 1 } })
            Check(GameProcessTweakRules.HighQosValues(state).SequenceEqual(new uint[] { 1, 1, 0 }), "game QoS explicitly opts out of execution throttling from automatic or enabled policies");
        var original = new uint[] { 1, 0x80000002u, 0x40000003u }; var baseline = (uint[])original.Clone();
        var applied = GameProcessTweakRules.HighQosValues(original);
        Check(applied.SequenceEqual(new uint[] { 1, 0x80000003u, 0x40000002u }), "game QoS changes only the execution-speed control and state bits");
        Check(original.SequenceEqual(baseline) && !Object.ReferenceEquals(original, applied), "QoS planning keeps an independent unmodified baseline for recovery");
        applied[1] = 0; Check(original.SequenceEqual(baseline), "editing a planned QoS policy cannot alter the recovery snapshot");
        foreach (var state in new[] { new uint[] { 1, 1, 0 }, new uint[] { 1, 5, 4 }, new uint[] { 1, 0x80000001u, 0x40000000u } })
            Check(GameProcessTweakRules.HighQosValues(state) == null, "an already explicit HighQoS execution policy schedules no change");
        Check(Throws<ArgumentNullException>(() => GameProcessTweakRules.HighQosValues(null)), "missing process QoS snapshots are rejected");
        foreach (var state in new[] { new uint[0], new uint[] { 1 }, new uint[] { 1, 0 }, new uint[] { 0, 0, 0 }, new uint[] { 2, 0, 0 }, new uint[] { 1, 0, 0, 0 } })
            Check(Throws<ArgumentException>(() => GameProcessTweakRules.HighQosValues(state)), "invalid QoS structure sizes and versions are rejected");
    }
    private static void InvalidRecords(Action<bool, string> Check)
    {
        // These snapshots fail validation before any native process is queried
        // or opened. Valid Apply/Restore routes below use a fake platform only.
        var serializer = new JavaScriptSerializer();
        var invalid = new TweakChange { Key = "game-qos", Pid = 42, StartTicks = 1000,
            Original = serializer.Serialize(new uint[] { 1, 0, 1 }), Applied = serializer.Serialize(new uint[] { 1, 1, 1 }) };
        Check(Throws<InvalidDataException>(() => GameProcessTweaks.Apply(invalid)), "a QoS record that leaves execution throttling on is rejected before native access");
        Check(Throws<InvalidDataException>(() => GameProcessTweaks.Restore(invalid)), "corrupt QoS recovery snapshots cannot enter native restoration");
        invalid.Pid = 0;
        Check(Throws<InvalidDataException>(() => GameProcessTweaks.Apply(invalid)), "QoS records without a target process identity are rejected");
    }
    private static void Routing(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var store = Store("game-qos-routing"); var platform = new FakeQos(store); var service = new BoostService(store, new NoSystem(), platform);
        var preferences = new Preferences { HighPerformance = false, PreventEfficiencyThrottling = true };
        service.Start(preferences, new[] { 42, 42 }, () => { });
        Check(platform.Attempts(42) == 1 && platform.Applies == 1 && platform.Journaled && service.Journal.Tweaks.Count == 1, "game QoS applies once to each distinct tracked PID after its recovery record is persisted");
        Check(service.Journal.Options.PreventEfficiencyThrottling && !service.Journal.Options.PrioritiseGame && service.Journal.Processes.Count == 0, "QoS selection is independent of CPU process-priority changes");
        preferences.PreventEfficiencyThrottling = false;
        service.IncludeGames(new[] { 42, 43, 43 }, false); service.IncludeGames(new[] { 43 }, false);
        Check(platform.Attempts(42) == 1 && platform.Attempts(43) == 1 && platform.Applies == 2 && service.Journal.Tweaks.Count == 2, "new game children receive QoS once from the saved session options even when priority adjustment is off");
        service.SetGameForeground(false); service.SetGameForeground(true);
        Check(platform.FocusCalls == 0, "session QoS records do not enter input focus release or reapplication");
        service.Restore();
        Check(!service.Active && platform.Restores == 2 && platform.IsOriginal(42) && platform.IsOriginal(43) && !store.Exists("boost-journal.json"), "game QoS joins normal session restoration and journal cleanup");
        service.Start(new Preferences { HighPerformance = false, PreventEfficiencyThrottling = true }, new[] { 42 }, () => { });
        Check(platform.Attempts(42) == 2 && platform.Applies == 3, "a fresh session resets QoS attempt limits for a still-running game"); service.Restore();

        platform = new FakeQos(Store("game-qos-disabled")); service = new BoostService(platform.Store, new NoSystem(), platform);
        service.Start(new Preferences { HighPerformance = false, PreventEfficiencyThrottling = false }, new[] { 42 }, () => { }); service.IncludeGames(new[] { 43 }, false);
        Check(platform.Prepares.Count == 0 && service.Journal.Tweaks.Count == 0, "disabled game QoS neither applies at boost start nor to later child processes"); service.Restore();
    }
    private static void SkippedAndFailed(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var platform = new FakeQos(Store("game-qos-denied")); platform.Denied.Add(42);
        var service = new BoostService(platform.Store, new NoSystem(), platform);
        var options = new Preferences { HighPerformance = false, PreventEfficiencyThrottling = true };
        var report = service.Start(options, new[] { 42 }, () => { });
        for (int i = 0; i < 8; i++) service.IncludeGames(new[] { 42 }, false);
        Check(platform.Attempts(42) == 1 && platform.Applies == 0 && service.Journal.Tweaks.Count == 0 && report.Any(line => line.Contains("game-qos") && line.Contains("skipped")), "unsupported or denied game QoS is reported once per PID rather than retried every detection poll");
        service.IncludeGames(new[] { 43, 43 }, false);
        Check(platform.Attempts(43) == 1 && service.Journal.Tweaks.Count == 1, "one denied QoS target does not block a newly detected accessible game child");
        service.Restore(); service.Start(options, new[] { 42 }, () => { });
        Check(platform.Attempts(42) == 2, "a later boost may retry a previously denied QoS target"); service.Restore();

        platform = new FakeQos(Store("game-qos-already-set")); platform.Unchanged.Add(42); service = new BoostService(platform.Store, new NoSystem(), platform);
        service.Start(options, new[] { 42 }, () => { }); service.IncludeGames(new[] { 42 }, false);
        Check(platform.Attempts(42) == 1 && platform.Applies == 0 && service.Journal.Tweaks.Count == 0, "already explicit game HighQoS creates no mutation or recovery record"); service.Restore();

        platform = new FakeQos(Store("game-qos-partial")); platform.FailAfterApply.Add(42); service = new BoostService(platform.Store, new NoSystem(), platform);
        report = service.Start(options, new[] { 42 }, () => { });
        Check(service.Journal.Tweaks.Count == 1 && report.Any(line => line.Contains("partially applied")), "a partially applied game QoS change retains its original recovery snapshot");
        platform.FailAfterApply.Clear(); var recovery = new BoostService(platform.Store, new NoSystem(), platform); recovery.Recover();
        Check(!recovery.Active && platform.IsOriginal(42) && platform.Restores == 1, "startup recovery restores a partially applied game QoS action through its retained journal");

        platform = new FakeQos(Store("game-qos-pending")); service = new BoostService(platform.Store, new NoSystem(), platform);
        service.Start(options, new[] { 42 }, () => { }); platform.FailRestore = true; service.Restore();
        Check(service.Active && platform.Store.Exists("boost-journal.json"), "failed QoS restoration remains recoverable instead of dropping its record");
        platform.FailRestore = false; service.Restore(); Check(!service.Active && platform.IsOriginal(42), "pending game QoS restoration can be retried successfully");
    }
    private static bool Throws<T>(Action action) where T : Exception
    { try { action(); return false; } catch (T) { return true; } }
    private sealed class FakeQos : ITweakPlatform, IGameInputTweaks
    {
        public readonly Storage Store;
        public readonly Dictionary<int, int> Prepares = new Dictionary<int, int>();
        private readonly Dictionary<int, uint[]> states = new Dictionary<int, uint[]>();
        public readonly HashSet<int> Denied = new HashSet<int>(), Unchanged = new HashSet<int>(), FailAfterApply = new HashSet<int>();
        public bool Journaled = true, FailRestore;
        public int Applies, Restores, FocusCalls;
        public FakeQos(Storage store) { Store = store; }
        public int Attempts(int pid) { int value; return Prepares.TryGetValue(pid, out value) ? value : 0; }
        public bool IsOriginal(int pid) { uint[] state; return states.TryGetValue(pid, out state) && state.SequenceEqual(new uint[] { 1, 2, 3 }); }
        public TweakChange Prepare(string key, int pid, string argument)
        {
            if (key != "game-qos") throw new InvalidOperationException("Unexpected non-QoS native request.");
            Prepares[pid] = Attempts(pid) + 1;
            if (Denied.Contains(pid)) throw new NotSupportedException("simulated protected game");
            if (Unchanged.Contains(pid)) return null;
            uint[] state; if (!states.TryGetValue(pid, out state)) states[pid] = state = new uint[] { 1, 2, 3 };
            var serializer = new JavaScriptSerializer();
            return new TweakChange { Key = key, Pid = pid, StartTicks = 1000 + pid, Original = serializer.Serialize(state), Applied = serializer.Serialize(GameProcessTweakRules.HighQosValues(state)) };
        }
        public void Apply(TweakChange change)
        {
            var saved = Store.Read<BoostJournal>("boost-journal.json", () => null);
            if (saved == null || !saved.Tweaks.Any(item => item.Key == change.Key && item.Pid == change.Pid && item.Original == change.Original && item.Applied == change.Applied)) Journaled = false;
            states[change.Pid] = new JavaScriptSerializer().Deserialize<uint[]>(change.Applied); Applies++;
            if (FailAfterApply.Contains(change.Pid)) throw new IOException("simulated partial QoS write");
        }
        public void Restore(TweakChange change)
        {
            if (FailRestore) throw new IOException("simulated pending QoS restore");
            var serializer = new JavaScriptSerializer();
            if (states[change.Pid].SequenceEqual(serializer.Deserialize<uint[]>(change.Applied))) states[change.Pid] = serializer.Deserialize<uint[]>(change.Original);
            Restores++;
        }
        public void SetFocus(TweakChange change, bool foreground) { FocusCalls++; }
    }
    private sealed class NoSystem : IBoostSystem
    {
        public string GetPowerScheme() { throw new InvalidOperationException("Unexpected power request."); }
        public void SetPowerScheme(string value) { throw new InvalidOperationException("Unexpected power request."); }
        public PriorityChange Inspect(int pid, int value) { throw new InvalidOperationException("Unexpected priority request."); }
        public bool IsSameProcess(PriorityChange change) { throw new InvalidOperationException("Unexpected priority request."); }
        public int GetPriority(int pid) { throw new InvalidOperationException("Unexpected priority request."); }
        public void SetPriority(int pid, int value) { throw new InvalidOperationException("Unexpected priority request."); }
    }
}
