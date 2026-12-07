using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using LawmurfTweaks;

public static class BackgroundResourceChecks
{
    public static void Run(Action<bool, string> Check, Func<string, Storage> Store)
    {
        Rules(Check); NativeAdapter(Check); Lifecycle(Check, Store); ReconcileSaveFailure(Check, Store);
    }
    private static void Rules(Action<bool, string> Check)
    {
        Check(BackgroundResourceRules.ApplyValues("background-cpu", new[] { 0x20u })[0] == 0x4000u && BackgroundResourceRules.ApplyValues("background-cpu", new[] { 0x8000u })[0] == 0x4000u, "background CPU policy lowers Normal/AboveNormal to BelowNormal without using Idle or realtime scheduling");
        foreach (uint priority in new[] { 0x40u, 0x80u, 0x100u, 0x4000u })
            Check(BackgroundResourceRules.ApplyValues("background-cpu", new[] { priority }) == null, "existing lower or protected scheduling classes are preserved: " + priority);
        Check(BackgroundResourceRules.ApplyValues("background-memory", new[] { 5u })[0] == 2 && BackgroundResourceRules.ApplyValues("background-memory", new[] { 1u }) == null, "memory priority is a low-page-priority hint while a pre-existing very-low setting is preserved");
        Check(BackgroundResourceRules.ApplyValues("background-eco", new[] { 1u, 2u, 2u }).SequenceEqual(new[] { 1u, 3u, 3u }), "EcoQoS sets only the execution-speed bit and retains other throttling flags");
        Check(BackgroundResourceRules.RestoreValues("background-eco", new[] { 1u, 3u, 3u }, new[] { 1u, 0u, 0u }, new[] { 1u, 1u, 1u }).SequenceEqual(new[] { 1u, 2u, 2u }), "EcoQoS restoration preserves later edits to unrelated timer-resolution flags");
        Check(BackgroundResourceRules.RestoreValues("background-cpu", new[] { 0x8000u }, new[] { 0x20u }, new[] { 0x4000u }) == null, "later external CPU priority edits are not overwritten by restore");
        Check(BackgroundResourceRules.RestoreValues("background-memory", new[] { 3u }, new[] { 5u }, new[] { 2u }) == null, "later external memory-priority edits are not overwritten by restore");
        bool invalid = false; try { BackgroundResourceRules.ApplyValues("background-memory", new[] { 0u }); } catch (InvalidDataException) { invalid = true; }
        Check(invalid, "invalid native memory-priority snapshots are rejected");
        invalid = false; try { BackgroundResourceRules.RestoreValues("background-cpu", new[] { 0x4000u }, new[] { 0x20u }, new[] { 0x40u }); } catch (InvalidDataException) { invalid = true; }
        Check(invalid, "recovery rejects snapshots that do not match this policy's applied value");
    }
    private static void NativeAdapter(Action<bool, string> Check)
    {
        var native = new Native(); var target = native.Add(301, "chrome"); var platform = new BackgroundResourceTweaks(native);
        var change = platform.Prepare("background-cpu", target.Pid, target.Name);
        target.Foreground = true; platform.Apply(change);
        Check(change.NoChange && target.Values["background-cpu"][0] == 0x20 && native.Mutations == 0, "native preparation/apply races preserve an app that becomes foreground");
        target.Foreground = false; change = platform.Prepare("background-cpu", target.Pid, target.Name); native.ForegroundAtCompare = true; platform.Apply(change);
        Check(change.NoChange && native.Mutations == 0, "the final native compare-and-set rechecks foreground eligibility before mutation");
        native.ForegroundAtCompare = false; target.Foreground = false; change = platform.Prepare("background-memory", target.Pid, target.Name); target.StartTicks++; platform.Apply(change);
        Check(change.NoChange && target.Values["background-memory"][0] == 5, "a PID reused after preparation never receives the old resource change");
        target.Suspended = true; Check(platform.Prepare("background-eco", target.Pid, target.Name) == null, "already suspended processes do not receive pointless soft resource controls");
        target.Suspended = false; target.Eligible = false; Check(platform.Prepare("background-eco", target.Pid, target.Name) == null, "native eligibility denial prevents every soft resource control");
        target.Eligible = true; Check(platform.Prepare("background-cpu", target.Pid, "Acrobat") == null, "the native app name must match the selected target rather than just its PID");
        target.StartTicks = 0; Check(platform.Prepare("background-cpu", target.Pid, target.Name) == null, "incomplete process identities never create recovery snapshots");
    }
    private static void Lifecycle(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var fixture = new Fixture(Store("resource-live")); fixture.Native.Add(301, "chrome");
        var options = Options("chrome"); fixture.Service.Start(options, new int[0], () => { });
        Check(fixture.Native.Mutations == 3 && fixture.Service.Journal.Tweaks.Count == 3 && fixture.Native.Journaled, "all three soft controls journal original values before fake native mutation");
        Check(fixture.Inventory.Captures == 1 && fixture.Inventory.LastNames.SetEquals(new[] { "chrome" }), "soft policies share one selected-name process snapshot at boost start");
        fixture.Service.IncludeGames(new int[0], false); fixture.Service.ReconcileResources(new int[0]);
        Check(fixture.Native.Mutations == 3 && fixture.Inventory.Captures == 3, "normal detection and focus checks do not repeatedly apply controls to an unchanged process instance");
        fixture.Native.Items[301].Foreground = true; fixture.Service.ReconcileResources(new int[0]);
        Check(fixture.Service.Journal.Tweaks.Count == 0 && fixture.Native.Items[301].Values["background-cpu"][0] == 0x20 && fixture.Native.Items[301].Values["background-memory"][0] == 5, "foreground promotion restores CPU, memory and QoS controls without ending the game boost");
        fixture.Native.Items[301].Foreground = false; fixture.Service.ReconcileResources(new int[0]);
        Check(fixture.Service.Journal.Tweaks.Count == 3 && fixture.Native.Mutations == 9, "an app returning to the background receives a fresh reversible policy snapshot");
        fixture.Service.Restore(); Check(!fixture.Service.Active && !fixture.Store.Exists("boost-journal.json") && fixture.Native.Mutations == 12, "normal restoration releases all resource controls and clears the recovery journal");

        fixture = new Fixture(Store("resource-exclusions")); fixture.Native.Add(301, "chrome"); fixture.Native.Add(302, "NvContainer");
        fixture.Native.Add(303, "Acrobat"); fixture.Native.Add(304, "AcroRd32").Foreground = true;
        fixture.Native.Add(305, "OneDrive"); fixture.Native.Add(306, "vivaldi").Eligible = false;
        fixture.Service.Start(Options("chrome", "NvContainer", "Acrobat", "AcroRd32", "OneDrive", "vivaldi"), new[] { 305 }, () => { });
        Check(fixture.Service.Journal.Tweaks.All(c => c.Pid == 301) && fixture.Native.Mutations == 3, "game PIDs, protected names, foreground alias families and inaccessible apps remain excluded from soft policies");
        fixture.Service.Restore();

        fixture = new Fixture(Store("resource-paused")); fixture.Native.Add(301, "chrome"); options = Options("chrome"); options.SuspendApps = true; options.BackgroundApps.Add("chrome"); options.TrackBackgroundApps = true;
        fixture.Service.Start(options, new int[0], () => { });
        Check(fixture.Native.Mutations == 0 && fixture.Pauses.Applies == 1 && fixture.Service.Journal.Tweaks.Single().Key == "suspend", "actually paused targets skip redundant soft controls");
        fixture.Service.Restore();
        fixture = new Fixture(Store("resource-fallback")); fixture.Native.Add(301, "chrome"); fixture.Pauses.Deny = true;
        fixture.Service.Start(options, new int[0], () => { });
        Check(fixture.Native.Mutations == 3 && fixture.Service.Journal.Tweaks.All(c => BackgroundResourceTweaks.IsKey(c.Key)), "a denied app pause can fall back to available CPU/memory/QoS controls");
        fixture.Service.Restore();

        fixture = new Fixture(Store("resource-new-process")); fixture.Native.Add(301, "chrome"); fixture.Service.Start(Options("chrome", "vivaldi"), new int[0], () => { });
        fixture.Native.Add(302, "vivaldi"); fixture.Service.IncludeGames(new int[0], false);
        Check(fixture.Service.Journal.Tweaks.Count == 6 && fixture.Native.Mutations == 6, "a later-started eligible app receives policy while existing identities remain unchanged");
        var reused = fixture.Native.Items[301]; reused.StartTicks++; reused.Reset(); fixture.Service.IncludeGames(new int[0], false);
        Check(fixture.Service.Journal.Tweaks.Count == 6 && fixture.Service.Journal.Tweaks.Where(c => c.Pid == 301).All(c => c.StartTicks == reused.StartTicks) && fixture.Native.Mutations == 9, "PID reuse discards old resource records and separately snapshots the new process identity");
        fixture.Service.Restore();

        fixture = new Fixture(Store("resource-snapshot-race")); fixture.Native.Add(301, "chrome"); fixture.Inventory.TickOffset = -1;
        fixture.Service.Start(Options("chrome"), new int[0], () => { });
        Check(fixture.Native.Mutations == 0 && fixture.Service.Journal.Tweaks.Count == 0, "enumeration/preparation identity races are rejected before applying any soft change"); fixture.Service.Restore();

        fixture = new Fixture(Store("resource-user-edits")); var edited = fixture.Native.Add(301, "chrome"); fixture.Service.Start(Options("chrome"), new int[0], () => { });
        edited.Values["background-cpu"] = new[] { 0x8000u }; edited.Values["background-memory"] = new[] { 3u }; edited.Values["background-eco"] = new[] { 1u, 3u, 3u }; edited.Foreground = true;
        fixture.Service.ReconcileResources(new int[0]);
        Check(edited.Values["background-cpu"][0] == 0x8000 && edited.Values["background-memory"][0] == 3 && edited.Values["background-eco"].SequenceEqual(new[] { 1u, 2u, 2u }), "foreground release preserves later CPU/memory edits and unrelated EcoQoS bits");
        edited.Foreground = false; fixture.Service.ReconcileResources(new int[0]);
        Check(edited.Values["background-cpu"][0] == 0x8000 && edited.Values["background-memory"][0] == 3 && fixture.Service.Journal.Tweaks.Count == 1, "policies relinquished to later user edits are not immediately reapplied when focus returns to the game"); fixture.Service.Restore();

        fixture = new Fixture(Store("resource-restore-pending")); fixture.Native.Add(301, "chrome"); fixture.Service.Start(Options("chrome"), new int[0], () => { });
        fixture.Native.FailRestore = true; fixture.Native.Items[301].Foreground = true; fixture.Service.ReconcileResources(new int[0]); int before = fixture.Native.Mutations;
        var repeat = fixture.Service.ReconcileResources(new int[0]);
        Check(fixture.Service.Journal.Tweaks.Count == 3 && fixture.Native.Mutations == before && !repeat.Any(s => s.Contains("restore pending")), "failed foreground restoration retains ownership, blocks reapplication and avoids repeated warning spam");
        fixture.Service.Restore(); Check(fixture.Service.Active && fixture.Store.Exists("boost-journal.json"), "failed final resource restoration retains the recoverable session journal");
        fixture.Native.FailRestore = false; fixture.Service.Restore(); Check(!fixture.Service.Active, "a later restoration retry completes the retained soft-resource records");

        fixture = new Fixture(Store("resource-facade-pending")); fixture.Native.Add(301, "chrome");
        options = Options("chrome", "OneDrive"); options.SuspendApps = true; options.TrackBackgroundApps = true; options.BackgroundApps.Add("OneDrive");
        var session = new GameProfileSession(fixture.Service); session.StartManual(options, new int[0], () => { });
        fixture.Native.FailRestore = true; var pending = session.Restore(); int capturesBefore = fixture.Inventory.Captures;
        fixture.Native.Add(302, "OneDrive"); fixture.Native.Add(303, "chrome");
        session.Include(new int[0]); session.ReconcileResources(new int[0]);
        Check(pending.RestorePending && fixture.Native.Mutations == 3 && fixture.Pauses.Applies == 0 && fixture.Service.Journal.Tweaks.Count == 3 && fixture.Inventory.Captures == capturesBefore, "the session facade blocks new pauses and soft policies while restoration remains pending");
        fixture.Native.FailRestore = false; session.Restore();

        fixture = new Fixture(Store("resource-recovery")); fixture.Native.Add(301, "chrome"); fixture.Service.Start(Options("chrome"), new int[0], () => { });
        var recovered = new BoostService(fixture.Store, new NoSystem(), fixture.Pauses, fixture.Inventory, new Pressure(), new BackgroundResourceTweaks(fixture.Native)); recovered.Recover();
        Check(!recovered.Active && fixture.Native.Items[301].Values["background-cpu"][0] == 0x20 && !fixture.Store.Exists("boost-journal.json"), "startup recovery routes resource journal keys to the correct adapter without reapplying the boost");

        fixture = new Fixture(Store("resource-unsupported")); fixture.Native.Add(301, "chrome"); fixture.Native.UnsupportedKey = "background-eco";
        fixture.Service.Start(Options("chrome"), new int[0], () => { }); fixture.Service.IncludeGames(new int[0], false);
        Check(fixture.Service.Journal.Tweaks.Count == 2 && fixture.Native.Mutations == 2 && fixture.Native.UnsupportedReads == 1, "an unsupported QoS API skips once while other available resource controls remain usable"); fixture.Service.Restore();

        fixture = new Fixture(Store("resource-partial")); fixture.Native.Add(301, "chrome"); fixture.Native.FailAfterWrite = true;
        fixture.Service.Start(Options("chrome"), new int[0], () => { });
        Check(fixture.Service.Journal.Tweaks.Count == 3 && fixture.Service.Journal.Tweaks.All(c => !c.ApplyCompleted), "partially applied native failures retain original/applied snapshots for recovery");
        fixture.Native.FailAfterWrite = false; fixture.Service.Restore();
        Check(!fixture.Service.Active && fixture.Native.Items[301].Values["background-memory"][0] == 5, "recovery restores resource controls even when the original apply did not report completion");

        fixture = new Fixture(Store("resource-restore-race")); var raced = fixture.Native.Add(301, "chrome");
        fixture.Service.Start(Options("chrome"), new int[0], () => { });
        fixture.Native.ChangeEcoAtRestore = true; raced.Foreground = true; fixture.Service.ReconcileResources(new int[0]);
        Check(fixture.Service.Journal.Tweaks.Count == 1 && fixture.Service.Journal.Tweaks.Single().Key == "background-eco",
            "a racing unrelated background QoS flag edit retains the foreground restoration record");
        fixture.Service.ReconcileResources(new int[0]);
        Check(fixture.Service.Journal.Tweaks.Count == 0 && raced.Values["background-eco"].SequenceEqual(new uint[] { 1, 0x20, 0x20 }),
            "the next foreground pass restores owned EcoQoS bits and preserves the concurrent flag edit");
        fixture.Service.Restore();
    }
    private static void ReconcileSaveFailure(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var fixture = new Fixture(Store("resource-reconcile-save-failure")); var app = fixture.Native.Add(301, "chrome");
        fixture.Service.Start(Options("chrome"), new int[0], () => { });
        app.Foreground = true;
        int mutations;
        using (var held = new FileStream(fixture.Store.FilePath("boost-journal.json.tmp"), FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var report = fixture.Service.ReconcileResources(new int[0]);
            mutations = fixture.Native.Mutations;
            var rows = fixture.Service.RecoverySnapshot().Rows.Where(row => BackgroundResourceTweaks.IsKey(RecoveryRow.KeyOf(row.Id))).ToList();
            Check(rows.Count == 3 && rows.All(row => row.State == RecoveryState.RetryAvailable && row.Reason == RecoveryReason.Unknown)
                && fixture.Service.Journal.Tweaks.Count == 3 && report.Any(line => line.Contains("recovery record could not be saved")),
                "a journal-write failure during the focus check is Unknown, never a Windows AccessDenied, and keeps the records");
        }
        fixture.Service.ReconcileResources(new int[0]);
        Check(fixture.Service.Journal.Tweaks.Count == 0 && fixture.Native.Mutations == mutations,
            "the next focus check saves the earlier Windows restore without repeating it");
        fixture.Service.Restore();
    }
    private static Preferences Options(params string[] names)
    { return new Preferences { HighPerformance = false, BlockWindowsKey = false, LowerBackgroundCpuPriority = true, LowerBackgroundMemoryPriority = true, BackgroundEcoQos = true, BackgroundResourceApps = names.ToList() }; }
    private sealed class Target
    {
        public int Pid; public long StartTicks; public string Name; public bool Foreground, Suspended; public bool Eligible = true;
        public readonly Dictionary<string, uint[]> Values = new Dictionary<string, uint[]>();
        public void Reset() { Values["background-cpu"] = new[] { 0x20u }; Values["background-memory"] = new[] { 5u }; Values["background-eco"] = new[] { 1u, 0u, 0u }; Suspended = false; }
    }
    private sealed class Native : IBackgroundResourceSystem
    {
        public readonly Dictionary<int, Target> Items = new Dictionary<int, Target>();
        public int Mutations, UnsupportedReads; public bool Journaled = true, ForegroundAtCompare, FailRestore, FailAfterWrite, ChangeEcoAtRestore; public string UnsupportedKey; public Storage Store;
        public Target Add(int pid, string name) { var t = new Target { Pid = pid, Name = name, StartTicks = 10000 + pid }; t.Reset(); Items[pid] = t; return t; }
        public BackgroundResourceProcess Inspect(int pid)
        {
            Target t; if (!Items.TryGetValue(pid, out t)) return null;
            return new BackgroundResourceProcess { Pid = t.Pid, StartTicks = t.StartTicks, Name = t.Name, Eligible = t.Eligible, Foreground = t.Foreground, Suspended = t.Suspended };
        }
        public uint[] Read(string key, int pid, long ticks)
        {
            Target t; if (!Items.TryGetValue(pid, out t) || t.StartTicks != ticks) return null;
            if (key == UnsupportedKey) { UnsupportedReads++; throw new NotSupportedException("fixture API unavailable"); }
            return (uint[])t.Values[key].Clone();
        }
        public bool CompareAndSet(string key, int pid, long ticks, uint[] expected, uint[] desired, bool background)
        {
            Target t; if (!Items.TryGetValue(pid, out t) || t.StartTicks != ticks) return false;
            if (background && ForegroundAtCompare) t.Foreground = true;
            if (background && (!t.Eligible || t.Foreground || t.Suspended)) return false;
            if (!background && FailRestore) throw new IOException("fixture native restore denied");
            if (!background && ChangeEcoAtRestore && key == "background-eco") { ChangeEcoAtRestore = false; t.Values[key][1] |= 0x20; t.Values[key][2] |= 0x20; return false; }
            if (!t.Values[key].SequenceEqual(expected)) return false;
            if (Store != null) Journaled &= Store.Read<BoostJournal>("boost-journal.json", () => null).Tweaks.Any(c => c.Key == key && c.Pid == pid && c.StartTicks == ticks);
            t.Values[key] = (uint[])desired.Clone(); Mutations++;
            if (background && FailAfterWrite) throw new IOException("fixture failed after applying");
            return true;
        }
    }
    private sealed class Inventory : IBackgroundProcessSource
    {
        private readonly Native native; public int Captures; public long TickOffset; public HashSet<string> LastNames;
        public Inventory(Native platform) { native = platform; }
        public List<BackgroundProcessSnapshot> Capture(IEnumerable<string> names)
        {
            Captures++; LastNames = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            return native.Items.Values.Where(t => LastNames.Contains(t.Name)).Select(t => new BackgroundProcessSnapshot { Pid = t.Pid, StartTicks = t.StartTicks + TickOffset, Name = t.Name, Foreground = t.Foreground, Manageable = t.Eligible }).ToList();
        }
    }
    private sealed class Pauses : ITweakPlatform
    {
        private readonly Native native; public int Applies; public bool Deny;
        public Pauses(Native platform) { native = platform; }
        public TweakChange Prepare(string key, int pid, string argument)
        { if (key != "suspend") throw new Exception("Unexpected native tweak: " + key); if (Deny) return null; var t = native.Items[pid]; return new TweakChange { Key = key, Pid = pid, StartTicks = t.StartTicks, Argument = argument, Original = "Running", Applied = "Suspended" }; }
        public void Apply(TweakChange change) { Applies++; native.Items[change.Pid].Suspended = true; }
        public void Restore(TweakChange change) { Target t; if (native.Items.TryGetValue(change.Pid, out t) && t.StartTicks == change.StartTicks) t.Suspended = false; }
    }
    private sealed class Fixture
    {
        public Storage Store; public Native Native; public Inventory Inventory; public Pauses Pauses; public BoostService Service;
        public Fixture(Storage store) { Store = store; Native = new Native { Store = store }; Inventory = new Inventory(Native); Pauses = new Pauses(Native); Service = new BoostService(Store, new NoSystem(), Pauses, Inventory, new Pressure(), new BackgroundResourceTweaks(Native)); }
    }
    private sealed class Pressure : IRamPressureSource { public bool IsHighPressure() { return false; } }
    private sealed class NoSystem : IBoostSystem
    { public string GetPowerScheme() { throw new Exception("Unexpected OS power query"); } public void SetPowerScheme(string value) { throw new Exception("Unexpected OS power mutation"); } public PriorityChange Inspect(int pid, int value) { throw new Exception("Unexpected game scheduling query"); } public bool IsSameProcess(PriorityChange c) { throw new Exception("Unexpected process query"); } public int GetPriority(int pid) { throw new Exception("Unexpected priority query"); } public void SetPriority(int pid, int value) { throw new Exception("Unexpected game scheduling mutation"); } }
}
