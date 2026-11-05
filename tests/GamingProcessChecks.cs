using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using LawmurfTweaks;

public static class GamingProcessChecks
{
    public static void Run(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var memory = new uint[] { 2 };
        Check(GamingProcessPolicyRules.ApplyValues("game-memory", memory).SequenceEqual(new uint[] { 5 }) && memory[0] == 2,
            "game memory planning restores normal page priority without mutating its baseline");
        Check(GamingProcessPolicyRules.ApplyValues("game-memory", new uint[] { 5 }) == null,
            "normal game memory priority is not redundantly changed");
        Check(GamingProcessPolicyRules.RestoreValues("game-memory", new uint[] { 4 }, memory, new uint[] { 5 }) == null,
            "a later game-memory priority edit is preserved during restoration");
        var baseline = new uint[] { 1, 0x40, 0x45 };
        var timer = GamingProcessPolicyRules.ApplyValues("game-timer", baseline);
        Check(timer.SequenceEqual(new uint[] { 1, 0x44, 0x41 }) && baseline.SequenceEqual(new uint[] { 1, 0x40, 0x45 }),
            "honouring game timer requests changes only the owned ignore-timer control and state bits");
        Check(GamingProcessPolicyRules.ApplyValues("game-timer", new uint[] { 1, 4, 0 }) == null,
            "an already explicit honour-timer policy is a no-op");
        var edited = (uint[])timer.Clone(); edited[1] &= ~4u;
        Check(GamingProcessPolicyRules.RestoreValues("game-timer", edited, baseline, timer) == null,
            "a later edit of the owned timer control bit is not overwritten");

        foreach (bool qosFirst in new[] { true, false })
        {
            var first = qosFirst ? GameProcessTweakRules.HighQosValues(baseline) : GamingProcessPolicyRules.ApplyValues("game-timer", baseline);
            var both = qosFirst ? GamingProcessPolicyRules.ApplyValues("game-timer", first) : GameProcessTweakRules.HighQosValues(first);
            var current = (uint[])both.Clone(); current[1] |= 0x20; current[2] |= 0x20;
            var restoredSecond = qosFirst ? GamingProcessPolicyRules.RestoreValues("game-timer", current, first, both) : GameProcessTweakRules.RestoreHighQosValues(current, first, both);
            var restoredFirst = qosFirst ? GameProcessTweakRules.RestoreHighQosValues(restoredSecond, baseline, first) : GamingProcessPolicyRules.RestoreValues("game-timer", restoredSecond, baseline, first);
            Check(restoredFirst.SequenceEqual(new uint[] { 1, 0x60, 0x65 }),
                "game QoS and timer policies compose and restore independently while preserving a later unrelated flag: " + (qosFirst ? "QoS first" : "timer first"));
        }

        var platform = new MemoryProcesses(); var adapter = new GamingProcessPolicies(platform);
        var prepared = adapter.Prepare("game-memory", 42, null);
        Check(prepared != null && prepared.StartTicks == 4200 && platform.Mutations == 0,
            "preparing a game process policy records identity and original values without a mutation");
        platform.StartTicks = 4300; adapter.Apply(prepared);
        Check(prepared.NoChange && platform.Mutations == 0, "a reused game PID is skipped between prepare and apply");
        platform.StartTicks = 4200; platform.Eligible = false;
        Check(adapter.Prepare("game-memory", 42, null) == null, "protected or ineligible games are excluded before policy preparation");
        platform.Eligible = true; prepared = adapter.Prepare("game-memory", 42, null); platform.Memory = new uint[] { 3 }; adapter.Apply(prepared);
        Check(prepared.NoChange && platform.Mutations == 0 && platform.Memory[0] == 3,
            "a memory-priority edit racing with apply is left intact");
        platform.Memory = new uint[] { 2 }; prepared = adapter.Prepare("game-memory", 42, null); adapter.Apply(prepared);
        platform.Memory = new uint[] { 4 }; int changes = platform.Mutations; adapter.Restore(prepared);
        Check(platform.Mutations == changes && platform.Memory[0] == 4, "real policy restoration preserves a later game-memory priority edit");
        bool rejected = false;
        var tampered = new JavaScriptSerializer().Deserialize<TweakChange>(new JavaScriptSerializer().Serialize(prepared)); tampered.Applied = "[6]";
        try { adapter.Restore(tampered); } catch (InvalidDataException) { rejected = true; }
        Check(rejected && platform.Mutations == changes, "invalid gaming policy snapshots cannot enter native restoration");

        var store = Store("game-policies"); platform = new MemoryProcesses { Store = store }; adapter = new GamingProcessPolicies(platform);
        var service = new BoostService(store, new NoSystem(), adapter);
        var options = new Preferences { HighPerformance = false, BlockWindowsKey = false, NormalGameMemoryPriority = true, HonorGameTimerResolution = true };
        service.Start(options, new[] { 42, 42 }, () => { });
        Check(platform.Journaled && platform.Mutations == 2 && service.Journal.Tweaks.Count == 2,
            "both new game policies are journaled before mutation and duplicate game PIDs are not applied twice");
        service.IncludeGames(new[] { 42 }, false);
        Check(platform.Mutations == 2, "normal game detection does not repeatedly rewrite owned process policies");
        var recovered = new BoostService(store, new NoSystem(), adapter); recovered.Recover();
        Check(platform.Memory[0] == 2 && platform.Timer.SequenceEqual(new uint[] { 1, 0, 5 }) && !recovered.Active && !store.Exists("boost-journal.json"),
            "a fresh service restores both game policies from the persisted journal");

        store = Store("game-policy-fail"); platform = new MemoryProcesses { Store = store, FailAfterWrite = true }; adapter = new GamingProcessPolicies(platform);
        service = new BoostService(store, new NoSystem(), adapter); options.HonorGameTimerResolution = false; service.Start(options, new[] { 42 }, () => { });
        Check(service.Journal.Tweaks.Count == 1 && platform.Memory[0] == 5,
            "a process write that fails after mutation retains its recovery record");
        platform.FailAfterWrite = false; platform.DenyWrites = true; service.Restore();
        Check(service.Active && store.Exists("boost-journal.json"), "denied game policy restoration remains pending for retry");
        platform.DenyWrites = false; service.Restore();
        Check(!service.Active && platform.Memory[0] == 2, "retry restores a partially applied game-memory policy");

        store = Store("game-timer-race"); platform = new MemoryProcesses { Store = store }; adapter = new GamingProcessPolicies(platform);
        service = new BoostService(store, new NoSystem(), adapter);
        service.Start(new Preferences { HighPerformance = false, BlockWindowsKey = false, HonorGameTimerResolution = true }, new[] { 42 }, () => { });
        platform.ChangeTimerAtCompare = true; service.Restore();
        Check(service.Active && store.Exists("boost-journal.json") && service.Journal.Tweaks.Single().Key == "game-timer",
            "a concurrent unrelated timer flag edit retains the owned game policy recovery record");
        service.Restore();
        Check(!service.Active && platform.Timer.SequenceEqual(new uint[] { 1, 0x20, 0x25 }),
            "retry restores the game timer policy while preserving the flag that raced with restore");
    }
    private sealed class MemoryProcesses : IGamingProcessSystem
    {
        public long StartTicks = 4200;
        public bool Eligible = true, Journaled = true, FailAfterWrite, DenyWrites, ChangeTimerAtCompare;
        public uint[] Memory = new uint[] { 2 }, Timer = new uint[] { 1, 0, 5 };
        public int Mutations;
        public Storage Store;
        public GamingPolicyProcess Inspect(int pid) { return new GamingPolicyProcess { Pid = pid, StartTicks = StartTicks, Eligible = Eligible }; }
        public uint[] Read(string key, int pid, long ticks) { return ticks == StartTicks && Eligible ? (uint[])(key == "game-memory" ? Memory : Timer).Clone() : null; }
        public bool CompareAndSet(string key, int pid, long ticks, uint[] expected, uint[] desired)
        {
            if (ChangeTimerAtCompare && key == "game-timer") { ChangeTimerAtCompare = false; Timer[1] |= 0x20; Timer[2] |= 0x20; return false; }
            if (DenyWrites) return false;
            var current = Read(key, pid, ticks); if (current == null || !current.SequenceEqual(expected)) return false;
            if (Store != null)
            {
                var journal = Store.Read<BoostJournal>("boost-journal.json", () => null);
                Journaled &= journal != null && journal.Tweaks.Any(t => t.Key == key && t.Pid == pid && t.StartTicks == ticks && t.Original != null && t.Applied != null);
            }
            if (key == "game-memory") Memory = (uint[])desired.Clone(); else Timer = (uint[])desired.Clone();
            Mutations++;
            if (FailAfterWrite) throw new IOException("simulated post-write process-policy failure");
            return true;
        }
    }
    private sealed class NoSystem : IBoostSystem
    {
        public string GetPowerScheme() { throw new Exception("Unexpected live power access"); }
        public void SetPowerScheme(string value) { throw new Exception("Unexpected live power mutation"); }
        public PriorityChange Inspect(int pid, int priority) { throw new Exception("Unexpected live priority access"); }
        public bool IsSameProcess(PriorityChange value) { throw new Exception("Unexpected live priority access"); }
        public int GetPriority(int pid) { throw new Exception("Unexpected live priority access"); }
        public void SetPriority(int pid, int priority) { throw new Exception("Unexpected live priority mutation"); }
    }
}
