using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using LawmurfTweaks;

internal static class LiveRegressionChecks
{
    private const string Journal = "boost-journal.json";
    private const string Original = "11111111-1111-1111-1111-111111111111";
    private const string Later = "22222222-2222-2222-2222-222222222222";
    private const string Generation = "11112222333344445555666677778888";

    public static void Run(Action<bool, string> check, Func<string, Storage> store)
    {
        ProcessAndPower(check, store("live-boost"));
        ReusedGamePid(check, store("live-reused-game"));
        StuckGameQosRestore(check, store("live-stuck-game-qos"));
        DamagedRecovery(check, store("live-damaged"));
        SessionPlanSetAside(check, store("live-setaside-keep"), SessionPlanChoice.KeepCurrent);
        SessionPlanSetAside(check, store("live-setaside-balanced"), SessionPlanChoice.SwitchToBalanced);
        SessionPlanOwnership(check, store("live-setaside-legacy"), store("live-setaside-same-name"));
        ProtectedGames(check, store("live-protected"));
        ExternalShutdown(check);
        Startup(check, store("live-startup"));
        Interface(check, store("live-ui"));
        // The protocol lives with the local evidence and is excluded from the published source package.
        string protocolPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "live-2.1.0", "item4-game-comparison-protocol-FILLED.md");
        if (File.Exists(protocolPath))
        {
            string protocol = File.ReadAllText(protocolPath);
            check(protocol.Contains("--stop_existing_session") && !protocol.Contains("--terminate_existing_session"),
                "the benchmark protocol uses the capture-and-replace flag");
        }
    }

    private static void ProcessAndPower(Action<bool, string> check, Storage store)
    {
        var fake = new FakeSystem { Name = "cmd", Priority = ProcessPriorityClass.Normal };
        var boost = new BoostService(store, fake);
        var options = new Preferences { HighPerformance = false, BlockWindowsKey = false, PrioritiseGame = true };
        int reads = 0;
        foreach (string path in new[] { @"C:\\Fake Games\\cmd.exe", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "unlisted-helper.exe"), null })
        {
            bool rejected = false;
            try { GameProcessTweaks.PrepareForImage(42, path, () => 1000, () => { reads++; return new uint[] { 1, 0, 0 }; }); }
            catch (InvalidOperationException) { rejected = true; }
            check(rejected && reads == 0, "QoS rejects a protected or unidentified executable before reading its policy");
        }
        check(GameProcessTweaks.PrepareForImage(42, @"C:\\Games\\game.exe", () => 1000, () => new uint[] { 1, 0, 0 }) != null,
            "QoS accepts the fake game outside the Windows folder");
        var report = boost.Start(options, new[] { 42 }, () => { });
        check(fake.PriorityWrites == 0 && boost.Journal.Processes.Count == 0 && report.Any(line => line.Contains("Protected Windows")),
            "protected priority targets are reported without changing priority");
        boost.Restore();
        fake.Name = "Game";
        foreach (var priority in new[] { ProcessPriorityClass.High, ProcessPriorityClass.RealTime, ProcessPriorityClass.AboveNormal })
        {
            fake.Priority = priority; report = boost.Start(options, new[] { 42 }, () => { });
            check(fake.PriorityWrites == 0 && boost.Journal.Processes.Count == 0 && report.Any(line => line.Contains("priority skipped (already")),
                "existing " + priority + " priority is kept and reported");
            var kept = boost.RecoveryItems.Single(item => item.Key == "game-priority");
            check(kept.State == RecoveryState.Skipped && kept.Before != null && kept.Applied == null,
                "a skipped " + priority + " priority row records its value but no value the boost never set");
            boost.Restore();
        }
        fake.Priority = ProcessPriorityClass.Normal; boost.Start(options, new[] { 42 }, () => { });
        fake.Priority = ProcessPriorityClass.BelowNormal; report = boost.Restore();
        check(fake.Priority == ProcessPriorityClass.BelowNormal && boost.RecoverySnapshot().Rows.Single().Reason == RecoveryReason.Changed
            && report.Any(line => line.Contains("current priority was kept")),
            "a priority edit during boost is preserved and logged");

        options = new Preferences { HighPerformance = true, BlockWindowsKey = false };
        fake.PlanName = "Ultimate Performance";
        boost.Start(options, new int[0], () => { });
        check(fake.PlanWrites == 0 && fake.Plan == Original, "the standalone power control keeps a copy of Ultimate Performance active");
        check(boost.RecoverySnapshot().Rows.Single(row => RecoveryRow.KeyOf(row.Id) == "active-power-plan").Before == "Ultimate Performance",
            "a copied Ultimate Performance plan is named in Recovery instead of Custom plan");
        boost.Restore();
        fake.PlanName = "My AC plan";
        boost.Start(options, new int[0], () => { });
        check(AppRuntime.ActivePowerLabel(fake) == "High performance", "the power chip reads the active boosted plan");
        report = boost.Restore();
        check(fake.Plan == Original && report.Contains("The original power plan was restored.")
            && store.RecentActivity().Any(line => line.Contains("original power plan was restored"))
            && AppRuntime.ActivePowerLabel(fake) == "My AC plan", "the power chip and Activity update after restoring the original plan");
        // 2g M1: a plan the user picks during a boost is their choice, so restore finishes and the record is deleted.
        boost.Start(options, new int[0], () => { }); fake.Plan = Later;
        string userPlanBlock = BlockNotice(() => report = boost.Restore());
        check(userPlanBlock == "" && fake.Plan == Later && !boost.Active && !store.Exists(Journal)
            && boost.RecoverySnapshot().Rows.Single().Reason == RecoveryReason.Changed
            && report.Any(line => line.Contains("different power plan was selected"))
            && store.RecentActivity().Any(line => line.Contains("different power plan was selected")),
            "a power plan changed during a boost is kept and logged, and the recovery record is deleted without attention");
        check(BlockNotice(() => boost.Start(options, new int[0], () => { })) == "" && boost.Active && fake.Plan == WindowsSystem.PerformanceScheme
            && BlockNotice(() => boost.Restore()) == "" && fake.Plan == Later && !store.Exists(Journal),
            "the next boost is allowed and restores to the user's newer plan");
        fake.Plan = Original;
        boost.Start(options, new int[0], () => { }); fake.Priority = ProcessPriorityClass.Normal;
        check(BlockNotice(() => boost.Restore()) == "" && fake.Plan == Original && !store.Exists(Journal),
            "a normal boost still restores the recorded original plan");

        boost.Start(options, new int[0], () => { });
        fake.DenyPlanWrites = true;
        boost.Restore();
        boost.IsElevated = () => true;
        string powerId = boost.RecoveryItems.Single().Id;
        check(BlockNotice(() => boost.TryStopTracking(powerId)).Contains("differs from the recorded original")
            && store.Exists(Journal) && fake.Plan == WindowsSystem.PerformanceScheme
            && boost.SetAsideDamagedJournal().Contains("High performance"),
            "stopping tracking an unresolved legacy plan still requires acknowledging the different active plan");
    }

    private static void ReusedGamePid(Action<bool, string> check, Storage store)
    {
        const string path = @"C:\Games\game.exe";
        var game = new GameProcessSnapshot { Pid = 42, StartTicks = 1000, Executable = path };
        var fake = new FakeSystem { Name = "game", Executable = path, Priority = ProcessPriorityClass.Normal, IdentityMatches = false };
        var qos = new ReusedQos(path);
        var boost = new BoostService(store, fake, qos);
        var options = new Preferences { HighPerformance = false, BlockWindowsKey = false, PrioritiseGame = true, PreventEfficiencyThrottling = true };
        var session = new GameProfileSession(boost);
        var report = session.StartManual(options, new[] { game }, () => { }).Messages;
        check(fake.PriorityWrites == 0 && qos.Writes == 0 && qos.Reads == 0 &&
            boost.Journal.Processes.Count == 0 && boost.Journal.Tweaks.Count == 0 &&
            report.Count(line => line.Contains(GameDetector.ProcessChanged)) == 2,
            "an identity replaced after detection and preparation skips both native scheduling writes and is logged");
        boost.Restore();

        fake.IdentityMatches = true;
        fake.Executable = @"C:\Games\different.exe";
        report = session.StartManual(options, new[] { game }, () => { }).Messages;
        check(fake.PriorityWrites == 0 && report.Any(line => line.Contains("priority " + GameDetector.ProcessChanged)),
            "boost preparation rejects a different executable even if start ticks match");
        boost.Restore();
    }

    private sealed class ReusedQos : ITweakPlatform
    {
        private readonly string path;
        private readonly uint[] original = { 1, 0, 0 };
        public int Reads, Writes;
        public ReusedQos(string path) { this.path = path; }
        public TweakChange Prepare(string key, int pid, string argument)
        { return GameProcessTweaks.PrepareForImage(pid, path, () => 1000, () => original); }
        public void Apply(TweakChange change)
        { GameProcessTweaks.ApplyToProcess(change, path, 2000, original, () => { Reads++; return original; }, () => Writes++); }
        public void Restore(TweakChange change) { throw new Exception("A skipped write must not be restored."); }
    }

    private static void StuckGameQosRestore(Action<bool, string> check, Storage store)
    {
        const string path = @"C:\Games\game.exe";
        const string marker = "watchdog-42-1000.json";
        var qos = new ExitingQos(path);
        var boost = new BoostService(store, new FakeSystem(), qos);
        var session = new GameProfileSession(boost);
        var games = new[] { new GameProcessSnapshot { Pid = 42, StartTicks = 1000, Executable = path } };
        var options = new Preferences { HighPerformance = false, PrioritiseGame = false, BlockWindowsKey = false, PreventEfficiencyThrottling = true };
        Action startWatchdog = () => store.Write(marker, boost.Journal.Generation);
        check(session.StartManual(options, games, startWatchdog).Started
            && !session.ShouldRetryGameQosRestore(TimeSpan.Zero), "H1 fixture starts a boost and leaves its running game alone");
        string firstGeneration = boost.Journal.Generation;
        var initial = session.Restore();
        check(initial.RestorePending && initial.Messages.Any(line => line.Contains("The game process could not be identified."))
            && store.Exists(Journal) && store.Exists(marker), "H1 reproduces the stuck restore while the original handle still appears live");
        AppRuntime.DeleteCompletedWatchdogMarker(store, marker);
        check(store.Exists(marker), "the watchdog marker stays while recovery is pending");
        check(!session.ShouldRetryGameQosRestore(TimeSpan.Zero) && !session.ShouldRetryGameQosRestore(TimeSpan.FromSeconds(1))
            && session.ShouldRetryGameQosRestore(TimeSpan.FromSeconds(2)), "H1 schedules its first retry after two seconds");
        check(session.RestoreChanges(null, null).RestorePending && !session.ShouldRetryGameQosRestore(TimeSpan.FromSeconds(5)),
            "an image query that still fails on a live process keeps recovery pending and backs off");
        qos.ExitDuringImageQuery = true;
        check(session.ShouldRetryGameQosRestore(TimeSpan.FromSeconds(6)), "H1 retries again after four seconds without a manual request");
        var retry = session.RestoreChanges(null, null);
        AppRuntime.DeleteCompletedWatchdogMarker(store, marker);
        check(!retry.RestorePending && !store.Exists(Journal) && !store.Exists(marker)
            && boost.RecoverySnapshot().Rows.Single(row => RecoveryRow.KeyOf(row.Id) == "game-qos").Reason == RecoveryReason.TargetGone
            && qos.PolicyReads == 0 && qos.PolicyWrites == 0, "H1 clears the recovery journal and marker when the game exits during the image query");
        check(!session.ShouldRetryGameQosRestore(TimeSpan.FromSeconds(36))
            && session.StartManual(options, games, startWatchdog).Started
            && boost.Journal.Generation != firstGeneration
            && store.Read<string>(marker, () => null) == boost.Journal.Generation,
            "H1 stops retrying and the next boost publishes a new watchdog generation");
        int priorImageReads = qos.ImageReads;
        check(!session.RestoreChanges(null, null).RestorePending && qos.ImageReads == priorImageReads,
            "an already-exited process with a retained handle skips the image query");
        AppRuntime.DeleteCompletedWatchdogMarker(store, marker);
        Console.WriteLine("PASSED H1 stuck-restore fixture: image query failed, automatic retry backed off, exit cleared the journal and marker, and the next boost published a new watchdog generation.");
    }

    private sealed class ExitingQos : ITweakPlatform, ITweakRecoveryResult
    {
        private readonly string path;
        private readonly uint[] original = { 1, 0, 1 }, applied = { 1, 1, 0 };
        private bool exited;
        public bool ExitDuringImageQuery;
        public int ImageReads, PolicyReads, PolicyWrites;
        public ExitingQos(string path) { this.path = path; }
        public TweakChange Prepare(string key, int pid, string argument)
        { return GameProcessTweaks.PrepareForImage(pid, path, () => 1000, () => original); }
        public void Apply(TweakChange change) { }
        public void Restore(TweakChange change) { RestoreAndGetSkipReason(change); }
        public string RestoreAndGetSkipReason(TweakChange change)
        {
            bool needsWrite;
            return GameProcessTweaks.RestoreForProcess(change, original, applied, () => exited ? 0 : 1000,
                () =>
                {
                    ImageReads++;
                    if (ExitDuringImageQuery) exited = true;
                    throw new Win32Exception(87, "The game process could not be identified.");
                }, () => { PolicyReads++; return applied; }, values => PolicyWrites++, out needsWrite);
        }
    }

    private static void SessionPlanSetAside(Action<bool, string> check, Storage store, SessionPlanChoice choice)
    {
        // 2g M2b: damaged record + LAWMURF session plan active -> Set aside resolves the plan -> two later boosts run and restore cleanly.
        var fake = new FakeSystem { Plan = Later, LaterName = GamingPowerTweaks.SessionPlanName };
        var boost = new BoostService(store, fake, sessionPowerPlatform: fake);
        File.WriteAllText(store.FilePath(Journal), "this is not json");
        string blocked = BlockNotice(() => boost.Recover());
        check(blocked != "" && blocked.Contains(GamingPowerTweaks.SessionPlanName) && boost.SessionPlanActive(),
            "a damaged record with the session plan active blocks until Set aside (" + choice + ")");
        bool balanced = choice == SessionPlanChoice.SwitchToBalanced;
        string createdPlan = GamingPowerTweaks.CreatedPlanFile(new Guid(Later));
        if (balanced)
        {
            store.Write(createdPlan, Later);
            fake.DenyPlanDeletion = true;
            bool failed = false;
            try { boost.SetAsideDamagedJournal(choice); }
            catch (UnauthorizedAccessException) { failed = true; }
            check(failed && store.Exists(Journal) && fake.Plan == Later && fake.PlanDeletes == 0 && store.Exists(createdPlan),
                "a failed deletion keeps the damaged record retryable and returns to the temporary plan");
            fake.DenyPlanDeletion = false;
            store.Write(BoostService.AcceptedPlanFile, Later);
            using (var locked = new FileStream(store.FilePath(BoostService.AcceptedPlanFile), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                failed = false;
                try { boost.SetAsideDamagedJournal(choice); }
                catch (InvalidDataException) { failed = true; }
                check(failed && store.Exists(Journal) && fake.Plan == Later && fake.PlanDeletes == 0,
                    "an unreadable saved choice prevents deleting the plan it may reference");
            }
        }
        string message = boost.SetAsideDamagedJournal(choice);
        check(!store.Exists(Journal) && !boost.SessionPlanActive()
            && (balanced ? fake.Plan == WindowsSystem.BalancedScheme && message.Contains("The temporary session plan was removed.")
                && fake.PlanDeletes == 1 && fake.LaterName == null && !store.Exists(BoostService.AcceptedPlanFile) && !store.Exists(createdPlan)
                : fake.Plan == Later && message.Contains("keep the current power plan") && fake.PlanDeletes == 0
                && store.Read<string>(BoostService.AcceptedPlanFile, () => null) == Later),
            "Set aside records the session plan choice (" + choice + ") without guessing the original plan");
        string expected = fake.Plan;
        var options = new Preferences { HighPerformance = true, BlockWindowsKey = false };
        for (int run = 1; run <= 2; run++)
        {
            var fresh = new BoostService(store, fake, sessionPowerPlatform: fake);
            bool clean = BlockNotice(() => fresh.Recover()) == ""
                && BlockNotice(() => fresh.Start(options, new int[0], () => { })) == "" && fresh.Active
                && BlockNotice(() => fresh.Restore()) == "" && !fresh.Active && fake.Plan == expected && !store.Exists(Journal);
            check(clean, "boost " + run + " after Set aside (" + choice + ") runs and restores cleanly without a new blocking record");
        }
        if (!balanced)
        {
            fake.Plan = WindowsSystem.BalancedScheme;
            fake.LaterName = null;
            new BoostService(store, fake, sessionPowerPlatform: fake).Recover();
            check(!store.Exists(BoostService.AcceptedPlanFile), "startup clears an accepted power-plan choice when the plan was deleted later");
        }
    }

    private static void SessionPlanOwnership(Action<bool, string> check, Storage legacy, Storage sameName)
    {
        var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
        string request = serializer.Serialize(new PlanRequest { Target = Later, HighPerformance = true, UnparkCores = true });
        // Match the 2g R8 evidence, which was truncated after the two complete snapshots.
        string prefix = "{\"Generation\":\"" + Generation
            + "\",\"OriginalPowerScheme\":null,\"AppliedPowerScheme\":null,\"Processes\":[],\"Tweaks\":[{\"Key\":\"power-session\",\"Argument\":"
            + serializer.Serialize(request) + ",\"Original\":\"" + Original + "\",\"Applied\":" + serializer.Serialize(request) + ",\"Exis";
        File.WriteAllText(legacy.FilePath(Journal), prefix);
        var fake = new FakeSystem { Plan = Later, LaterName = GamingPowerTweaks.SessionPlanName };
        string message = new BoostService(legacy, fake, sessionPowerPlatform: fake).SetAsideDamagedJournal(SessionPlanChoice.SwitchToBalanced);
        check(fake.Plan == WindowsSystem.BalancedScheme && fake.PlanDeletes == 1 && !legacy.Exists(Journal)
            && message.Contains("The temporary session plan was removed."),
            "a recoverable GUID in a truncated 2g journal identifies the temporary plan to delete");

        File.WriteAllText(sameName.FilePath(Journal), prefix.Replace(Later, "34567890-1234-4567-8901-234567890123"));
        fake = new FakeSystem { Plan = Later, LaterName = GamingPowerTweaks.SessionPlanName };
        var sameNameBoost = new BoostService(sameName, fake, sessionPowerPlatform: fake);
        message = sameNameBoost.SetAsideDamagedJournal(SessionPlanChoice.SwitchToBalanced);
        check(fake.Plan == WindowsSystem.BalancedScheme && fake.PlanDeletes == 0
            && fake.LaterName == GamingPowerTweaks.SessionPlanName && !sameName.Exists(Journal)
            && message.Contains("its origin could not be verified") && message.Contains(Later),
            "switching to Balanced preserves a user-created plan with the same display name when the recorded GUID differs");
        check(sameNameBoost.UnverifiedSessionPlan == new Guid(Later), "the kept plan is offered for a separate, confirmed deletion");
        fake.LaterName = "My plan";
        bool renamedRefused = false;
        try { sameNameBoost.DeleteUnverifiedSessionPlan(new Guid(Later)); } catch (InvalidOperationException) { renamedRefused = true; }
        check(renamedRefused && fake.PlanDeletes == 0, "a confirmed deletion still keeps a plan the user renamed meanwhile");
        fake.LaterName = GamingPowerTweaks.SessionPlanName; fake.Plan = Later;
        bool activeRefused = false;
        try { sameNameBoost.DeleteUnverifiedSessionPlan(new Guid(Later)); } catch (InvalidOperationException) { activeRefused = true; }
        check(activeRefused && fake.PlanDeletes == 0, "a confirmed deletion never removes the active plan");
        fake.Plan = WindowsSystem.BalancedScheme;
        message = sameNameBoost.DeleteUnverifiedSessionPlan(new Guid(Later));
        check(fake.PlanDeletes == 1 && fake.LaterName == null && sameNameBoost.UnverifiedSessionPlan == null && message.StartsWith("Deleted the power plan"),
            "after the user confirms, the leftover same-name plan is deleted");
        check(sameNameBoost.DeleteUnverifiedSessionPlan(new Guid(Later)) == "The power plan was already removed." && fake.PlanDeletes == 1, "deleting an already removed plan changes nothing");
        Console.WriteLine("PASSED power-plan ownership fixtures: removed the recorded 2g plan and preserved the user plan with the same name.");
    }

    private static void DamagedRecovery(Action<bool, string> check, Storage store)
    {
        var fake = new FakeSystem { Plan = WindowsSystem.PerformanceScheme };
        var boost = new BoostService(store, fake);
        string header = "{\"Generation\":\"" + Generation + "\",\"OriginalPowerScheme\":\"" + Original + "\",\"AppliedPowerScheme\":\"" + WindowsSystem.PerformanceScheme + "\",\"Processes\":[";
        File.WriteAllText(store.FilePath(Journal), header);
        check(ReadFails(boost, "other-generation") && fake.PlanWrites == 0, "a watchdog cannot act on an unreadable record");
        check(ReadFails(boost) && fake.Plan == Original && fake.PlanWrites == 1 && File.ReadAllText(store.FilePath(Journal)) == header,
            "startup salvages a complete legacy plan pair and retains the damaged record");
        check(boost.SetAsideDamagedJournal().Contains("already active") && !store.Exists(Journal)
            && File.ReadAllText(Directory.GetFiles(store.DirectoryPath, "boost-journal.damaged-*.json").Single()) == header,
            "setting aside a damaged record preserves its contents and frees the current journal path");
        foreach (string payload in new[] { "", "this is not json", "{}", "{\"Processes\":[]}", "{\"Nested\":" + header })
        {
            File.WriteAllText(store.FilePath(Journal), payload); fake.Plan = Later; fake.LaterName = GamingPowerTweaks.SessionPlanName;
            string blocked = BlockNotice(() => boost.Recover());
            check(blocked.Contains(GamingPowerTweaks.SessionPlanName) && blocked.Contains("couldn't tell which plan you had")
                && blocked.Contains("Power Options") && fake.PlanWrites == 1 && File.ReadAllText(store.FilePath(Journal)) == payload
                && BlockNotice(() => boost.Start(new Preferences(), new int[0], () => { })).Contains("New boosts wait")
                && boost.SetAsideDamagedJournal().Contains("could not be recovered"),
                "empty, invalid, or incomplete journals keep the named session plan and block new boosts until Set aside");
            fake.LaterName = null;
        }
        fake.Plan = Later;
        fake.LaterName = GamingPowerTweaks.SessionPlanName;
        store.Write(Journal, new BoostJournal { Generation = Generation });
        check(BlockNotice(() => boost.Recover()).Contains("Choose yours in Power Options") && store.Exists(Journal)
            && boost.SetAsideDamagedJournal().Contains(GamingPowerTweaks.SessionPlanName),
            "an active session plan blocks recovery completion even when the empty journal parses");
        fake.LaterName = null;
        File.WriteAllText(store.FilePath(Journal), header);
        check(ReadFails(boost) && fake.Plan == Later && fake.PlanWrites == 1, "truncated recovery leaves a later user plan active");
        boost.SetAsideDamagedJournal();
        store.Write(Journal, new BoostJournal { Generation = Generation });
        bool rejected = false;
        try { boost.SetAsideDamagedJournal(); } catch (InvalidOperationException) { rejected = true; }
        check(rejected && store.Exists(Journal), "a stale Set aside action cannot archive a readable replacement record");
        check(boost.Recover().Contains("Recovery checks finished. Nothing is left to restore.") && !store.Exists(Journal),
            "recovery reports completion after processing the record");
    }
    private static void ProtectedGames(Action<bool, string> check, Storage store)
    {
        // 2g M3: protected/system programs (the X1 list) are refused as games and never start a session.
        string cmd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
        string refusal = GameLibrary.ProtectedGameRefusal(cmd);
        check(refusal != null && refusal.Contains("cmd.exe") && refusal.Contains("can't be added as a game")
            && GameLibrary.ProtectedGameRefusal(@"D:\Fake Games\cmd.exe") != null
            && GameLibrary.ProtectedGameRefusal(@"C:\Games\game.exe") == null,
            "adding cmd.exe or another protected program as a game is refused with a plain message");
        var saved = new List<Game> { new Game { Name = "Command Prompt", Executable = cmd }, new Game { Name = "Game", Executable = @"C:\Games\game.exe" } };
        var processes = new[] {
            new GameProcessSnapshot { Pid = 4242, StartTicks = 1000, Executable = cmd },
            new GameProcessSnapshot { Pid = 4343, StartTicks = 2000, Executable = cmd } };
        var snapshot = GameDetector.Match(processes, saved, 4242);
        check(snapshot.Games.Count == 0 && snapshot.AllPids.Count == 0 && snapshot.SkippedProtected.Count == 1 && snapshot.SkippedProtected[0].Processes.Count == 2,
            "a protected program already in the saved list is skipped entirely: no session, power plan, services check, popup or journal");
        var fake = new FakeSystem();
        check(!store.Exists(Journal) && fake.PlanWrites == 0, "no recovery record or power change exists for the skipped program");
        var logged = new HashSet<string>(StringComparer.Ordinal);
        var first = GameLibrary.NewProtectedSkipNotices(snapshot, logged);
        var again = GameLibrary.NewProtectedSkipNotices(GameDetector.Match(processes, saved, 0), logged);
        check(first.Count == 2 && first[0].Contains("cmd.exe") && first[0].Contains("4242") && first[0].Contains("no boost session was started")
            && again.Count == 0, "the skip is logged once per process, not on every detection tick");
    }

    private static void ExternalShutdown(Action<bool, string> check)
    {
        // 2g M2: setup's --shutdown closes in every state, including recovery attention, and never surfaces the window.
        check(!AppRuntime.ExitMustPause(true, true, false) && !AppRuntime.ShowWindowOnExitProblem(true),
            "an external shutdown with a recovery record needing attention still exits without showing the window");
        check(AppRuntime.ExitMustPause(false, true, false) && AppRuntime.ShowWindowOnExitProblem(false)
            && !AppRuntime.ExitMustPause(false, true, true) && !AppRuntime.ExitMustPause(false, false, false),
            "a user's own Exit still pauses for unfinished restoration");
        check(AppRuntime.CloseRecoveryMessage(true).Contains("still pending")
            && AppRuntime.CloseRecoveryMessage(false).Contains("No recovery record is pending."),
            "shutdown logs the actual pending or cleared state of the recovery record");
    }

    private static bool ReadFails(BoostService service, string generation = null)
    {
        try { service.Recover(generation); return false; }
        catch (InvalidDataException) { return true; }
        catch (RecoveryRecordBlockedException) { return true; }
    }

    private static string BlockNotice(Action recover)
    {
        try { recover(); }
        catch (RecoveryRecordBlockedException error) { return error.Message; }
        return "";
    }

    private static void Startup(Action<bool, string> check, Storage store)
    {
        var data = new AppData { SetupCompleted = true, ModesConfigured = true, Desktop = new AppDesktopPreferences { RunInBackground = true, StartMinimized = true } };
        check(AppRuntime.ShouldStartHidden(false, data, false) && !AppRuntime.ShouldStartHidden(true, data, true)
            && data.Desktop.StartMinimized, "installer Finish opens the window and keeps the minimised preference for subsequent starts");
        store.Write("watchdog-123-1000.json", Generation);
        store.Write("watchdog-123-2000.json", Generation);
        store.Write("watchdog-unknown.json", Generation);
        Func<int, long, bool> current = (pid, ticks) => pid == 123 && ticks == 2000;
        store.Write(Journal, new BoostJournal { Generation = Generation });
        AppRuntime.CleanupStaleWatchdogMarkers(store, current);
        check(store.Exists("watchdog-123-1000.json"), "pending recovery retains watchdog markers");
        store.Delete(Journal);
        AppRuntime.CleanupStaleWatchdogMarkers(store, current);
        check(!store.Exists("watchdog-123-1000.json") && store.Exists("watchdog-123-2000.json") && store.Exists("watchdog-unknown.json"),
            "cleanup removes a stale PID and start-time pair while keeping live markers and unrelated files");
    }

    private static void Interface(Action<bool, string> check, Storage store)
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        store.Write("settings.json", new AppData { SetupCompleted = true, ModesConfigured = true, AutomaticGameProfiles = false });
        var assembly = Assembly.LoadFile(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "dist", "LawmurfTweaks.exe")));
        var type = assembly.GetType("LawmurfTweaks.AppWindow");
        var storage = Activator.CreateInstance(assembly.GetType("LawmurfTweaks.Storage"), new object[] { store.DirectoryPath });
        var controller = Activator.CreateInstance(type, new object[] { storage, true });
        var window = (Window)type.GetProperty("Window").GetValue(controller, null);
        try
        {
            var control = (DependencyObject)type.GetMethod("PreferenceLine", Private).Invoke(controller, new object[] {
                "Fixture preference", "Fixture", false, new Action<bool>(value => store.Write("toggle.json", value)), "fixture", true
            });
            var checkbox = LogicalTreeHelper.GetChildren(control).OfType<CheckBox>().Single();
            var toggle = (IToggleProvider)new CheckBoxAutomationPeer(checkbox).GetPattern(PatternInterface.Toggle);
            toggle.Toggle();
            check(checkbox.IsChecked == true && store.Read("toggle.json", () => false), "UI Automation Toggle writes the checked preference without Click");
            toggle.Toggle();
            check(checkbox.IsChecked == false && !store.Read("toggle.json", () => true), "UI Automation Toggle writes the unchecked preference");

            const string tweakId = "game-priority";
            var definitions = (System.Collections.IEnumerable)assembly.GetType("LawmurfTweaks.TweakCatalog").GetField("Options").GetValue(null);
            var definition = definitions.Cast<object>().Single(item => (string)item.GetType().GetProperty("Id").GetValue(item, null) == tweakId);
            var manual = (DependencyObject)type.GetMethod("TweakControl", Private).Invoke(controller, new[] { definition, null });
            var manualCheck = Tagged<CheckBox>(manual, tweakId);
            Toggle(manualCheck);
            check(store.Read("settings.json", () => new AppData()).Preferences.PrioritiseGame,
                "UI Automation Toggle enables and saves the manual CPU priority tweak");
            Toggle(manualCheck);
            check(!store.Read("settings.json", () => new AppData()).Preferences.PrioritiseGame,
                "UI Automation Toggle disables and saves the manual CPU priority tweak");

            foreach (bool enabled in new[] { true, false })
            {
                var dialog = (Window)type.GetMethod("CreateModeCustomizationDialog", Private).Invoke(controller, new object[] { BoostModes.Open });
                var choice = Tagged<CheckBox>(dialog, "mode-" + tweakId);
                if ((choice.IsChecked == true) != enabled) Toggle(choice);
                Tagged<Button>(dialog, "mode-customization-save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var saved = store.Read("settings.json", () => new AppData()).ModeCustomizations[BoostModes.Open];
                check((enabled ? saved.EnabledIds : saved.DisabledIds).Contains(tweakId),
                    "UI Automation Toggle changes the custom-mode draft and Save persists it");
            }

            type.GetMethod("SetRecoveryError", Private).Invoke(controller, new object[] {
                Activator.CreateInstance(assembly.GetType("LawmurfTweaks.RecoveryRecordBlockedException"),
                    new object[] { "Active power plan: LAWMURF gaming session. Choose yours in Power Options." }), Journal, false
            });
            type.GetMethod("SelectRecoveryPage").Invoke(controller, null);
            check(Children(window).OfType<Button>().Any(button => Equals(button.Content, "Set aside"))
                && Children(window).OfType<TextBlock>().Any(label => label.Text.Contains("Active power plan: LAWMURF gaming session")),
                "the blocked Recovery page names the active plan and offers Set aside");

            var gameType = assembly.GetType("LawmurfTweaks.RunningGame");
            var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
            var fixture = serializer.Deserialize(@"{""Game"":{""Name"":""Fake Game"",""Executable"":""C:\\Games\\fake.exe""},""Processes"":[{""Pid"":42,""StartTicks"":1000}]}", gameType);
            var notify = type.GetMethod("ShowBlockedBoostNotice", Private);
            notify.Invoke(controller, new[] { fixture }); notify.Invoke(controller, new[] { fixture });
            check(((TextBlock)window.FindName("StatusLabel")).Text.Contains("No boost for Fake Game")
                && store.RecentActivity().Count(line => line.Contains("No boost for Fake Game")) == 1,
                "a blocked game instance gets a clear status and one Activity message");
        }
        finally { window.Close(); }
    }

    private static T Tagged<T>(DependencyObject root, string tag) where T : FrameworkElement
    { return Children(root).OfType<T>().Single(control => Equals(control.Tag, tag)); }

    private static IEnumerable<DependencyObject> Children(DependencyObject node)
    {
        yield return node;
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
            foreach (var descendant in Children(child)) yield return descendant;
    }

    private static void Toggle(CheckBox check)
    { ((IToggleProvider)new CheckBoxAutomationPeer(check).GetPattern(PatternInterface.Toggle)).Toggle(); }

    private sealed class FakeSystem : IBoostSystem, IPowerSchemeNames, IGamingPowerPlatform
    {
        public string Plan = Original, PlanName, LaterName, Name, Executable;
        public bool IdentityMatches = true, DenyPlanWrites, DenyPlanDeletion;
        public ProcessPriorityClass Priority;
        public int PriorityWrites, PlanWrites, PlanDeletes;
        public string GetPowerScheme() { return Plan; }
        public string GetPowerSchemeName(string guid) { return guid == Original ? PlanName : guid == Later ? LaterName : null; }
        public void SetPowerScheme(string value)
        {
            if (DenyPlanWrites) throw new UnauthorizedAccessException("fixture denied power plan change");
            PlanWrites++; Plan = value;
        }
        string IGamingPowerPlatform.GetActiveScheme() { return Plan; }
        bool IGamingPowerPlatform.Exists(Guid scheme) { return scheme.ToString() == Later && LaterName != null; }
        void IGamingPowerPlatform.Delete(Guid scheme)
        {
            if (DenyPlanDeletion) throw new UnauthorizedAccessException("fixture denied power plan deletion");
            if (scheme.ToString() != Later || Plan != WindowsSystem.BalancedScheme) throw new InvalidOperationException("Unexpected plan deletion");
            LaterName = null; PlanDeletes++;
        }
        void IGamingPowerPlatform.Duplicate(Guid source, Guid target) { throw new NotSupportedException(); }
        void IGamingPowerPlatform.Rename(Guid scheme) { throw new NotSupportedException(); }
        uint? IGamingPowerPlatform.ReadAc(Guid scheme, Guid group, Guid setting) { throw new NotSupportedException(); }
        void IGamingPowerPlatform.WriteAc(Guid scheme, Guid group, Guid setting, uint value) { throw new NotSupportedException(); }
        void IGamingPowerPlatform.Activate(Guid scheme) { SetPowerScheme(scheme.ToString()); }
        public PriorityChange Inspect(int pid, int priority)
        { return new PriorityChange { Pid = pid, Name = Name, Executable = Executable, StartTicks = 1000, Original = (int)Priority, Applied = priority }; }
        public bool IsSameProcess(PriorityChange change) { return IdentityMatches; }
        public int GetPriority(int pid) { return (int)Priority; }
        public void SetPriority(int pid, int priority) { PriorityWrites++; Priority = (ProcessPriorityClass)priority; }
    }
}
