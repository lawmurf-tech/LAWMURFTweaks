using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using LawmurfTweaks;

// The real session-power backend is exercised through in-memory power plans.
// No native power write, service change or host boost is performed here.
public static class GamingPowerChecks
{
    public static void Run(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var definitions = GamingPowerCatalog.Options;
        Check(definitions.Count == 9 && definitions.Select(d => d.Id).Distinct().Count() == definitions.Count
            && definitions.Select(d => d.Group + ":" + d.Setting).Distinct().Count() == definitions.Count,
            "nine new AC gaming power controls target distinct documented settings");
        Check(definitions.All(d => d.SourceUrl.StartsWith("https://", StringComparison.Ordinal) && d.Category == "CPU & Power" && d.Description.Contains("AC") && d.Description.Contains("original plan")),
            "each session power control explains AC scope, restoration and its research reference");
        var old = new JavaScriptSerializer().Deserialize<Preferences>("{\"GamingPowerTweaks\":null}"); old.Normalize();
        Check(old.GamingPowerTweaks.Count == 0 && !old.HasPowerTweaks, "old settings receive an empty optional gaming-power selection");
        old.GamingPowerTweaks.Add(definitions[0].Id);
        Check(old.HasPowerTweaks && !old.UnparkCores && !old.DisableCpuIdle, "a new power control independently requests a copied session plan");

        var ordered = new MemoryPower(); var orderStore = Store("power-record-order"); ordered.RecordStore = orderStore;
        var orderAdapter = new GamingPowerTweaks(ordered, orderStore);
        var orderChange = orderAdapter.Prepare("power-session", 0, Request(definitions.Select(d => d.Id)));
        orderAdapter.Apply(orderChange);
        Check(ordered.RecordBeforeCopy && orderStore.Exists(GamingPowerTweaks.CreatedPlanFile(Target(orderChange))), "the session plan's ID is recorded before the copy is created");
        ordered = new MemoryPower { DuplicateFailure = true }; orderStore = Store("power-record-copy-failure"); ordered.RecordStore = orderStore;
        orderAdapter = new GamingPowerTweaks(ordered, orderStore);
        orderChange = orderAdapter.Prepare("power-session", 0, Request(definitions.Select(d => d.Id)));
        bool copyFailed = false; try { orderAdapter.Apply(orderChange); } catch (IOException) { copyFailed = true; }
        Check(copyFailed && !ordered.Plans.ContainsKey(Target(orderChange)) && !orderStore.Exists(GamingPowerTweaks.CreatedPlanFile(Target(orderChange))) && ordered.Active == MemoryPower.Original,
            "a failed plan copy leaves no copy, no ID record and the user's plan active");

        var memory = new MemoryPower(); var adapter = new GamingPowerTweaks(memory); string before = memory.OriginalData();
        var change = adapter.Prepare("power-session", 0, Request(definitions.Select(d => d.Id)));
        Check(memory.Mutations == 0 && change.Details.Count == 0, "preparing a copied game power plan performs no mutation");
        adapter.Apply(change); Guid target = Target(change);
        Check(memory.Active == target && memory.ReadsAfterLastWrite && memory.Writes == definitions.Count && memory.Activations == 1,
            "session power applies and verifies every supported AC value before activating the copy");
        Check(memory.OriginalData() == before && memory.Plans[target].Dc.OrderBy(p => p.Key).SequenceEqual(memory.Plans[MemoryPower.Original].Dc.OrderBy(p => p.Key)),
            "new game power controls preserve original AC values and every copied battery value");
        Check(change.Details.Count(line => line.Contains("AC session value applied")) == 9, "each applied gaming power control has its own activity result");
        adapter.Restore(change);
        Check(memory.Active == MemoryPower.Original && !memory.Plans.ContainsKey(target) && memory.OriginalData() == before,
            "session power restoration returns the original plan and removes only its owned copy");

        memory = new MemoryPower(); adapter = new GamingPowerTweaks(memory);
        memory.Unsupported.Add(definitions[0].Setting); memory.Plans[MemoryPower.Original].Ac[definitions[1].Setting] = definitions[1].Value;
        change = adapter.Prepare("power-session", 0, Request(new[] { definitions[0].Id, definitions[1].Id, definitions[2].Id })); adapter.Apply(change);
        Check(memory.Writes == 1 && change.Details.Any(d => d.Contains("unsupported")) && change.Details.Any(d => d.Contains("already configured")) && memory.Active == Target(change),
            "unsupported and already-set controls are skipped independently while a supported game control applies"); adapter.Restore(change);

        memory = new MemoryPower(); adapter = new GamingPowerTweaks(memory); memory.Unsupported.Add(definitions[0].Setting);
        change = adapter.Prepare("power-session", 0, Request(new[] { definitions[0].Id })); adapter.Apply(change);
        Check(change.NoChange && memory.Active == MemoryPower.Original && memory.Plans.Count == 2 && memory.Activations == 0,
            "an all-unsupported session removes its unneeded copy without activating a replacement plan");

        memory = new MemoryPower(); adapter = new GamingPowerTweaks(memory);
        change = adapter.Prepare("power-session", 0, Request(new[] { definitions[0].Id })); memory.Active = MemoryPower.Later;
        adapter.Apply(change);
        Check(change.NoChange && memory.Mutations == 0 && memory.Active == MemoryPower.Later,
            "a user power-plan change between prepare and apply is preserved without a mutation");

        memory = new MemoryPower(); adapter = new GamingPowerTweaks(memory);
        change = adapter.Prepare("power-session", 0, Request(new[] { definitions[0].Id })); adapter.Apply(change); target = Target(change);
        memory.Active = MemoryPower.Later; int activations = memory.Activations; string thirdPlan = adapter.RestoreAndGetSkipReason(change);
        Check(memory.Active == MemoryPower.Later && !memory.Plans.ContainsKey(target) && memory.Activations == activations, "restoration preserves a later user plan selection and deletes only the session copy");
        Check(thirdPlan != null && thirdPlan.Contains("active plan was kept") && change.RestoreSkipCode == RecoveryReason.Changed,
            "a third plan active after boost is reported as changed after boost, never as back how you had it");

        memory = new MemoryPower(); adapter = new GamingPowerTweaks(memory); memory.PartialFailure = definitions[0].Setting;
        change = adapter.Prepare("power-session", 0, Request(new[] { definitions[0].Id, definitions[1].Id })); adapter.Apply(change); target = Target(change);
        Check(memory.Plans[target].Ac[definitions[0].Setting] == memory.Plans[MemoryPower.Original].Ac[definitions[0].Setting]
            && memory.Plans[target].Ac[definitions[1].Setting] == definitions[1].Value && change.Details.Any(d => d.Contains("simulated post-write denial")),
            "a failed copied setting is rolled back before another successful game setting is activated"); adapter.Restore(change);

        memory = new MemoryPower(); adapter = new GamingPowerTweaks(memory); memory.RenameFailure = true;
        change = adapter.Prepare("power-session", 0, Request(new[] { definitions[0].Id })); bool failed = false;
        try { adapter.Apply(change); } catch (IOException) { failed = true; }
        target = Target(change); adapter.Restore(change);
        Check(failed && !memory.Plans.ContainsKey(target) && memory.Active == MemoryPower.Original,
            "a partially created power plan is recoverable even if naming failed before activation");

        memory = new MemoryPower(); adapter = new GamingPowerTweaks(memory);
        var original = memory.Plans[MemoryPower.Original];
        var performance = memory.Plans[new Guid(WindowsSystem.PerformanceScheme)];
        var sleep = new Guid("29f6c1db-86da-48c5-9fdb-f2b67b1f44da");
        original.Ac[sleep] = 88; original.Dc[sleep] = 44; performance.Ac[sleep] = 20; performance.Dc[sleep] = 10;
        change = adapter.Prepare("power-session", 0, Request(new[] { definitions[0].Id }, true)); adapter.Apply(change);
        var copy = memory.Plans[Target(change)];
        Check(memory.Active == Target(change) && copy.Ac[sleep] == 88 && copy.Dc[sleep] == 44
            && copy.Ac[GamingPowerTweaks.CpuMinimum] == 100 && copy.Ac[GamingPowerTweaks.CpuMaximum] == 100
            && copy.Dc[GamingPowerTweaks.CpuMinimum] == 5 && original.Ac[GamingPowerTweaks.CpuMinimum] == 5,
            "a high-performance session inherits the user's AC and battery values, changing only selected AC settings on the copy");
        adapter.Restore(change);
        Check(!change.WasAlreadyOriginal && memory.Active == MemoryPower.Original, "removing an active session plan is a real restore");
        adapter.Restore(change);
        Check(change.WasAlreadyOriginal, "a repeated power restore reports that the original is already back");

        memory = new MemoryPower { OriginalName = "Ultimate Performance" }; adapter = new GamingPowerTweaks(memory);
        change = adapter.Prepare("power-session", 0, Request(new[] { definitions[2].Id }, true)); adapter.Apply(change);
        Check(memory.Writes == 1 && memory.Plans[Target(change)].Ac[GamingPowerTweaks.CpuMinimum] == 5,
            "a copy of Ultimate Performance preserves its AC CPU minimum while applying selected session controls");
        adapter.Restore(change);

        memory = new MemoryPower(); adapter = new GamingPowerTweaks(memory);
        bool rejected = false;
        try { adapter.Prepare("power-session", 0, new JavaScriptSerializer().Serialize(new PlanRequest { Target = MemoryPower.Original.ToString() })); } catch (InvalidOperationException) { rejected = true; }
        Check(rejected && memory.Mutations == 0, "an existing power plan cannot be claimed as an owned session copy");

        var store = Store("gaming-power-recovery"); memory = new MemoryPower { Store = store }; adapter = new GamingPowerTweaks(memory, store);
        var service = new BoostService(store, new NoSystem(memory), adapter);
        service.Start(new Preferences { HighPerformance = false, BlockWindowsKey = false, GamingPowerTweaks = new List<string> { definitions[0].Id } }, new int[0], () => { });
        Check(memory.Journaled && service.Journal.Tweaks.Count == 1 && memory.Active != MemoryPower.Original,
            "the common boost journal precedes duplicate, copied-setting and active-plan mutations");
        string createdPlan = GamingPowerTweaks.CreatedPlanFile(memory.Active);
        Check(store.Read<string>(createdPlan, () => null) == memory.Active.ToString(),
            "the copied power plan GUID is recorded independently of the journal");
        var recovery = new BoostService(store, new NoSystem(memory), new GamingPowerTweaks(memory, store)); var report = recovery.Recover();
        var row = recovery.ReadLastRecovery().Rows.Single();
        Check(report.Any(line => line.Contains("Session power plan restored")) && row.State == RecoveryState.Restored && !row.OlderRecord
            && row.ReasonText(false).Contains("temporary copy was removed"),
            "a current session plan is shown and logged as restored after interrupted recovery");
        Check(!recovery.Active && memory.Active == MemoryPower.Original && memory.Plans.Count == 2 && !store.Exists("boost-journal.json") && !store.Exists(createdPlan),
            "a fresh service recovers a copied game power session from its persisted journal");

        // 2g M1: a plan the user picks during a session boost is kept, the record is finished and the next boost runs.
        store = Store("gaming-power-user-plan"); memory = new MemoryPower { Store = store }; adapter = new GamingPowerTweaks(memory);
        memory.Plans[MemoryPower.Later] = memory.Plans[MemoryPower.Original].Clone();
        service = new BoostService(store, new NoSystem(memory), adapter);
        var sessionOptions = new Preferences { HighPerformance = false, BlockWindowsKey = false, GamingPowerTweaks = new List<string> { definitions[0].Id } };
        service.Start(sessionOptions, new int[0], () => { });
        memory.Active = MemoryPower.Later;
        bool m1Blocked = false;
        try { service.Restore(); } catch (RecoveryRecordBlockedException) { m1Blocked = true; }
        Check(!m1Blocked && !service.Active && memory.Active == MemoryPower.Later && !store.Exists("boost-journal.json"),
            "a power plan picked during a session boost is kept and the recovery record is deleted without attention");
        bool nextRan = false;
        try { service.Start(sessionOptions, new int[0], () => { }); nextRan = service.Active; service.Restore(); } catch (RecoveryRecordBlockedException) { }
        Check(nextRan && !service.Active && !store.Exists("boost-journal.json"), "the next session boost is allowed after a user plan change");
    }
    private static string Request(IEnumerable<string> ids, bool performance = false)
    { return new JavaScriptSerializer().Serialize(new PlanRequest { Target = Guid.NewGuid().ToString(), PowerControls = ids.ToList(), HighPerformance = performance }); }
    private static Guid Target(TweakChange change)
    { return new Guid(new JavaScriptSerializer().Deserialize<PlanRequest>(change.Applied).Target); }
    private sealed class Plan
    {
        public Dictionary<Guid, uint> Ac = new Dictionary<Guid, uint>(), Dc = new Dictionary<Guid, uint>();
        public Plan Clone() { return new Plan { Ac = new Dictionary<Guid, uint>(Ac), Dc = new Dictionary<Guid, uint>(Dc) }; }
    }
    private sealed class MemoryPower : IGamingPowerPlatform, IPowerSchemeNames
    {
        public static readonly Guid Original = new Guid("11111111-1111-1111-1111-111111111111"), Later = new Guid("22222222-2222-2222-2222-222222222222");
        public readonly Dictionary<Guid, Plan> Plans = new Dictionary<Guid, Plan>();
        public readonly HashSet<Guid> Unsupported = new HashSet<Guid>();
        public Guid Active = Original, PartialFailure;
        public int Mutations, Writes, Activations;
        public bool Journaled = true, RenameFailure, ReadsAfterLastWrite, DuplicateFailure, RecordBeforeCopy;
        public Storage Store, RecordStore;
        public string OriginalName;
        public MemoryPower()
        {
            var plan = new Plan();
            foreach (var definition in GamingPowerCatalog.Options) { plan.Ac[definition.Setting] = definition.Value == 0 ? 1u : 0u; plan.Dc[definition.Setting] = 47; }
            plan.Ac[GamingPowerTweaks.CpuMinimum] = 5; plan.Dc[GamingPowerTweaks.CpuMinimum] = 5;
            plan.Ac[GamingPowerTweaks.CpuMaximum] = 90; plan.Dc[GamingPowerTweaks.CpuMaximum] = 70;
            Plans.Add(Original, plan); Plans.Add(new Guid(WindowsSystem.PerformanceScheme), plan.Clone());
        }
        public string OriginalData() { return String.Join(";", Plans[Original].Ac.OrderBy(p => p.Key).Select(p => p.Key + "=" + p.Value)); }
        public string GetActiveScheme() { return Active.ToString(); }
        public string GetPowerSchemeName(string guid) { return guid == Original.ToString() ? OriginalName : null; }
        public bool Exists(Guid scheme) { return Plans.ContainsKey(scheme); }
        public void Duplicate(Guid source, Guid target)
        {
            if (RecordStore != null) RecordBeforeCopy = RecordStore.Exists(GamingPowerTweaks.CreatedPlanFile(target));
            if (DuplicateFailure) throw new IOException("simulated copy failure");
            BeforeMutation(); Plans.Add(target, Plans[source].Clone());
        }
        public void Rename(Guid scheme) { if (RenameFailure) throw new IOException("simulated rename failure"); }
        public uint? ReadAc(Guid scheme, Guid group, Guid setting) { ReadsAfterLastWrite = true; uint value; return Unsupported.Contains(setting) || !Plans[scheme].Ac.TryGetValue(setting, out value) ? (uint?)null : value; }
        public void WriteAc(Guid scheme, Guid group, Guid setting, uint value)
        {
            if (scheme == Original || scheme == new Guid(WindowsSystem.PerformanceScheme)) throw new Exception("Attempt to modify an original power plan");
            BeforeMutation(); Writes++; ReadsAfterLastWrite = false; Plans[scheme].Ac[setting] = value;
            if (PartialFailure == setting) { PartialFailure = Guid.Empty; throw new IOException("simulated post-write denial"); }
        }
        public void Activate(Guid scheme) { BeforeMutation(); Activations++; Active = scheme; }
        public void Delete(Guid scheme) { BeforeMutation(); Plans.Remove(scheme); }
        private void BeforeMutation()
        {
            if (Store != null) { var journal = Store.Read<BoostJournal>("boost-journal.json", () => null); Journaled &= journal != null && journal.Tweaks.Any(t => t.Key == "power-session" && t.Original == Original.ToString()); }
            Mutations++;
        }
    }
    private sealed class NoSystem : IBoostSystem
    {
        private readonly MemoryPower memory;
        public NoSystem(MemoryPower memory) { this.memory = memory; }
        public string GetPowerScheme() { return memory.GetActiveScheme(); }
        public void SetPowerScheme(string value) { throw new Exception("Unexpected native power access"); }
        public PriorityChange Inspect(int pid, int priority) { throw new Exception("Unexpected process access"); }
        public bool IsSameProcess(PriorityChange value) { throw new Exception("Unexpected process access"); }
        public int GetPriority(int pid) { throw new Exception("Unexpected process access"); }
        public void SetPriority(int pid, int value) { throw new Exception("Unexpected process access"); }
    }
}
