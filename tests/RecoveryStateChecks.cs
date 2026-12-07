using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using LawmurfTweaks;

internal static class RecoveryStateChecks
{
    private const string JournalName = "boost-journal.json";
    private const string GameMode = "windows-game-mode";

    public static void Run(Action<bool, string> check, Func<string, Storage> store)
    {
        AccessDeniedBeforeApply(check, store("recovery-denied"));
        LaterWindowsEditIsKept(check, store("recovery-user-edit"));
        InterruptedBoostRecovers(check, store("recovery-interrupted"));
        RetryAfterRestoreFailure(check, store("recovery-retry"));
        Version200JournalLoadsUnchanged(check, store("recovery-v200"));
        JournalWriteFailureRetainsRecovery(check, store("recovery-journal-write"));
        PowerAndPriorityHaveSeparateStates(check, store("recovery-power-priority"));
    }

    private static Preferences GameModeOnly()
    {
        return new Preferences
        {
            HighPerformance = false, BlockWindowsKey = false,
            WindowsSettings = new List<string> { GameMode }
        };
    }

    private static BoostService Service(Storage store, Registry registry)
    { return new BoostService(store, new FakeSystem(), new WindowsSettingsTweaks(registry, () => 30000, () => "Professional")); }

    private static RecoveryItem PreferenceState(BoostService service)
    { return service.RecoveryItems.Single(row => row.Key == WindowsSettingsTweaks.Key && row.Target == GameMode); }

    private static void AccessDeniedBeforeApply(Action<bool, string> check, Storage store)
    {
        var registry = new Registry { DenyRead = true };
        var service = Service(store, registry);
        service.Start(GameModeOnly(), new int[0], () => { });
        var item = PreferenceState(service);
        check(item.State == RecoveryState.Skipped && item.Reason.Contains("Access denied"), "denied preparation is skipped with the reason");
        check(service.Journal.Tweaks.Count == 0 && registry.Mutations == 0, "denied preparation creates no restore record or registry write");
        service.Restore();
        check(!service.Active && PreferenceState(service).State == RecoveryState.Skipped, "a skipped setting remains visible after restore");
    }

    private static void LaterWindowsEditIsKept(Action<bool, string> check, Storage store)
    {
        var registry = new Registry();
        var service = Service(store, registry);
        service.Start(GameModeOnly(), new int[0], () => { });
        var before = service.RecoveryItems;
        check(PreferenceState(service).State == RecoveryState.PendingRestore && service.Journal.Tweaks.Count == 1, "a journaled preference has one pending restore row");
        registry.Value = WindowsRegistryValue.From("later user choice");
        service.Restore();
        var item = PreferenceState(service);
        check(item.State == RecoveryState.Skipped && item.Reason.Contains("current value was kept"), "a later Windows edit is reported as skipped with a reason");
        check(registry.Mutations == 1 && Equals(registry.Value.Decode(), "later user choice") && !service.Active, "restore leaves the later Windows value and retires the record");
        check(before.Single().State == RecoveryState.PendingRestore && service.RecoveryItems.Count == 1, "new snapshots replace the row without mutating old snapshots");
    }

    private static void InterruptedBoostRecovers(Action<bool, string> check, Storage store)
    {
        var registry = new Registry { FailAfterWrite = true };
        var service = Service(store, registry);
        service.Start(GameModeOnly(), new int[0], () => { });
        var saved = store.Read<BoostJournal>(JournalName, () => null);
        check(!saved.Tweaks.Single().ApplyCompleted && registry.Value.Exists && PreferenceState(service).State == RecoveryState.PendingRestore, "an interrupted application keeps the pre-write journal and pending row");
        registry.FailAfterWrite = false;
        var reopened = Service(new Storage(store.DirectoryPath), registry);
        reopened.Recover();
        check(PreferenceState(reopened).State == RecoveryState.Restored && registry.Mutations == 2 && !registry.Value.Exists, "recovery restores an interrupted write using a fresh service");
        check(!reopened.Active && !store.Exists(JournalName), "interrupted boost recovery clears the completed journal");
    }

    private static void RetryAfterRestoreFailure(Action<bool, string> check, Storage store)
    {
        var registry = new Registry();
        var service = Service(store, registry);
        service.Start(GameModeOnly(), new int[0], () => { });
        registry.DenyDelete = true;
        service.Restore();
        var failed = PreferenceState(service);
        check(failed.State == RecoveryState.RetryAvailable && failed.Reason.Contains("Access denied"), "denied restore offers retry and shows the failure reason");
        check(service.Active && registry.Value.Exists && store.Read<BoostJournal>(JournalName, () => null).Tweaks.Count == 1, "denied restore retains its durable journal record");
        registry.DenyDelete = false;
        service.Restore();
        var restored = PreferenceState(service);
        check(restored.State == RecoveryState.Restored && restored.Reason == null && service.RecoveryItems.Count == 1, "retry updates the same row and clears the failure reason");
        check(!service.Active && !store.Exists(JournalName) && !registry.Value.Exists, "successful retry restores the fake registry and clears recovery");
    }

    private static void Version200JournalLoadsUnchanged(Action<bool, string> check, Storage store)
    {
        // Literal 2.0.0 shape, independent of the serializer and result model under test.
        const string journal = @"{""Generation"":""0123456789abcdef0123456789abcdef"",""OriginalPowerScheme"":null,""AppliedPowerScheme"":null,""Processes"":[],""StartedUtc"":""\/Date(1793894400000)\/"",""Tweaks"":[{""Key"":""windows-setting"",""Argument"":""windows-game-mode"",""Original"":""{\""Exists\"":false,\""Kind\"":0,\""Data\"":null}"",""Applied"":""{\""Exists\"":true,\""Kind\"":4,\""Data\"":\""1\""}"",""Existed"":false,""ValueKind"":0,""Pid"":0,""StartTicks"":0,""WindowHandle"":0,""ApplyCompleted"":true,""NoChange"":false,""Details"":null}],""Options"":{""HighPerformance"":false,""WindowsSettings"":[""windows-game-mode""]}}";
        string path = store.FilePath(JournalName);
        File.WriteAllText(path, journal);
        var registry = new Registry { Value = WindowsRegistryValue.From(1), DenyDelete = true };
        var service = Service(store, registry);
        service.Recover("0123456789abcdef0123456789abcdef");
        check(PreferenceState(service).State == RecoveryState.RetryAvailable && File.ReadAllText(path) == journal, "2.0.0 journal loads without migration or rewrite when recovery is denied");
        registry.DenyDelete = false;
        service.Restore();
        check(PreferenceState(service).State == RecoveryState.Restored && !store.Exists(JournalName) && !registry.Value.Exists, "the unchanged 2.0.0 snapshots restore correctly on retry");
    }

    private static void JournalWriteFailureRetainsRecovery(Action<bool, string> check, Storage store)
    {
        var registry = new Registry();
        var service = Service(store, registry);
        service.Start(GameModeOnly(), new int[0], () => { });
        using (var held = new FileStream(store.FilePath(JournalName + ".tmp"), FileMode.Create, FileAccess.Write, FileShare.None))
        {
            service.Restore();
            check(!registry.Value.Exists && PreferenceState(service).State == RecoveryState.RetryAvailable, "a failed journal commit remains retryable even after Windows restoration");
            check(service.Journal.Tweaks.Count == 1 && store.Read<BoostJournal>(JournalName, () => null).Tweaks.Count == 1, "a failed journal commit keeps in-memory and durable ownership");
        }
        int reads = registry.Reads;
        service.Restore();
        check(!service.Active && registry.Mutations == 2 && registry.Reads == reads && PreferenceState(service).State == RecoveryState.Restored, "retry finishes the journal commit without re-running Windows restoration");
    }

    private static void PowerAndPriorityHaveSeparateStates(Action<bool, string> check, Storage store)
    {
        var system = new FakeSystem();
        var service = new BoostService(store, system, new WindowsSettingsTweaks(new Registry(), () => 30000, () => "Professional"));
        service.Start(new Preferences { HighPerformance = true, PrioritiseGame = true, BlockWindowsKey = false }, new[] { 42 }, () => { });
        check(service.RecoveryItems.Count == 2 && service.RecoveryItems.All(row => row.State == RecoveryState.PendingRestore), "active power plan and game priority have distinct pending rows");
        system.Scheme = "later choice";
        bool planBlocked = false;
        try { service.Restore(); }
        catch (RecoveryRecordBlockedException) { planBlocked = true; }
        check(!planBlocked && !service.Active && !store.Exists(JournalName), "a later plan is the user's choice: restore finishes and deletes the record without attention (2g M1)");
        var power = service.RecoveryItems.Single(row => row.Key == "active-power-plan");
        var priority = service.RecoveryItems.Single(row => row.Key == "game-priority");
        check(power.State == RecoveryState.Skipped && power.Reason.Contains("different power plan") && system.Scheme == "later choice", "legacy power restore preserves a later plan choice and reports the skip");
        check(priority.State == RecoveryState.Restored && priority.ProcessId == 42 && priority.ProcessStartTicks == 123 && system.Priority == (int)ProcessPriorityClass.Normal, "game priority is restored with a stable process identity in its row");
    }

    private sealed class Registry : IWindowsSettingsRegistry
    {
        public WindowsRegistryValue Value = new WindowsRegistryValue();
        public bool DenyRead, DenyDelete, FailAfterWrite;
        public int Mutations, Reads;

        public WindowsRegistryValue Read(string path, string name)
        {
            Reads++;
            if (DenyRead) throw new UnauthorizedAccessException("Access denied reading the preference.");
            return Value;
        }

        public void Write(string path, string name, WindowsRegistryValue value)
        {
            Mutations++;
            Value = value;
            if (FailAfterWrite) throw new IOException("Interrupted after preference write.");
        }

        public void Delete(string path, string name)
        {
            if (DenyDelete) throw new UnauthorizedAccessException("Access denied restoring the preference.");
            Mutations++;
            Value = new WindowsRegistryValue();
        }
    }

    private sealed class FakeSystem : IBoostSystem
    {
        public string Scheme = "original";
        public int Priority = (int)ProcessPriorityClass.Normal;
        public string GetPowerScheme() { return Scheme; }
        public void SetPowerScheme(string scheme) { Scheme = scheme; }
        public PriorityChange Inspect(int pid, int value)
        { return new PriorityChange { Pid = pid, Name = "Example game", StartTicks = 123, Original = Priority, Applied = value }; }
        public bool IsSameProcess(PriorityChange change) { return change.Pid == 42 && change.StartTicks == 123; }
        public int GetPriority(int pid) { return Priority; }
        public void SetPriority(int pid, int value) { Priority = value; }
    }
}
