using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace LawmurfTweaks
{
    public enum StopTrackingResult { Stopped, NotAllowed, NotAdministrator, RecoveryBusy }
    // What Set aside does about a temporary session plan that is still active.
    public enum SessionPlanChoice { None, SwitchToBalanced, KeepCurrent }

    internal sealed class RecoveryRecordBlockedException : IOException
    {
        public RecoveryRecordBlockedException(string message) : base(message) { }
    }

    public sealed partial class BoostService
    {
        public const string RecoveryBusyMessage = "Recovery is already running. Try again in a moment.";
        private Func<bool> isElevated = () => WindowsTweaks.IsAdministrator;
        private TimeSpan recoveryGateWait = TimeSpan.FromSeconds(5);
        // Replaceable so checks can use a fake; the live app always asks Windows.
        public Func<bool> IsElevated { get { return isElevated; } set { isElevated = value ?? (() => WindowsTweaks.IsAdministrator); } }
        // How long Restore and Stop tracking wait for another process's recovery before giving up without writing.
        public TimeSpan RecoveryGateWait { get { return recoveryGateWait; } set { recoveryGateWait = value; } }
        private readonly Storage store;
        private string blockedRecoveryRecord;
        private readonly IBoostSystem system;
        private readonly IGamingPowerPlatform powerPlans;
        private readonly ITweakPlatform tweaks;
        private readonly IBackgroundProcessSource backgrounds;
        private readonly IRamPressureSource ramPressure;
        private readonly ITweakPlatform resourceTweaks;
        private readonly HashSet<string> resourceAttempts = new HashSet<string>();
        private readonly HashSet<string> resourceRestoreWarnings = new HashSet<string>();
        private readonly HashSet<string> backgroundAttempts = new HashSet<string>();
        private readonly HashSet<Tuple<int, long>> priorityAttempts = new HashSet<Tuple<int, long>>();
        private readonly HashSet<Tuple<int, long>> qosAttempts = new HashSet<Tuple<int, long>>();
        private readonly HashSet<string> gamingPolicyAttempts = new HashSet<string>();
        private readonly Dictionary<TweakChange, string> restoredBeforeSave = new Dictionary<TweakChange, string>();
        private readonly ConcurrentDictionary<Tuple<string, string, int, long>, RecoveryItem> recoveryItems =
            new ConcurrentDictionary<Tuple<string, string, int, long>, RecoveryItem>();

        // Take a fresh, read-only snapshot after a boost or restore operation. The UI can
        // read it from its own thread while the service runs on a worker.
        public IReadOnlyList<RecoveryItem> RecoveryItems
        {
            get { return Array.AsReadOnly(recoveryItems.Values.OrderBy(item => item.Key, StringComparer.Ordinal)
                .ThenBy(item => item.Target, StringComparer.Ordinal).ThenBy(item => item.ProcessId)
                .ThenBy(item => item.ProcessStartTicks).ToArray()); }
        }
        public BoostJournal Journal { get; private set; }
        public RamOptimizationResult LastRamOptimization { get; private set; }
        public bool Active { get { return Journal != null; } }
        public BoostService(Storage storage, IBoostSystem platform, ITweakPlatform advanced = null, IBackgroundProcessSource backgroundSource = null, IRamPressureSource memoryPressure = null, ITweakPlatform backgroundResourcePlatform = null, IGamingPowerPlatform sessionPowerPlatform = null)
        {
            store = storage; system = platform; tweaks = advanced ?? new WindowsTweaks(store: store);
            backgrounds = backgroundSource ?? new WindowsBackgroundProcessSource();
            ramPressure = memoryPressure ?? new WindowsRamPressureSource();
            resourceTweaks = backgroundResourcePlatform ?? new BackgroundResourceTweaks();
            powerPlans = sessionPowerPlatform ?? (platform is WindowsSystem ? new NativeGamingPowerPlatform() : null);
        }
        public List<string> Recover(string expectedGeneration = null)
        {
            using (var recoveryGate = new System.Threading.Mutex(false, RecoveryGateName))
            {
                bool entered = false;
                try
                {
                    try { entered = recoveryGate.WaitOne(TimeSpan.FromSeconds(30)); }
                    catch (System.Threading.AbandonedMutexException) { entered = true; }
                    if (!entered) throw new TimeoutException("Recovery is still running in another LAWMURF Tweaks process. Try opening the app again shortly.");
                    if (expectedGeneration == null) ClearMissingAcceptedPowerPlan();
                    if (store.Exists("boost-journal.json"))
                    {
                        string saved = File.ReadAllText(store.FilePath("boost-journal.json"));
                        BoostJournal candidate;
                        try { candidate = ReadJournal(saved); }
                        catch (InvalidDataException)
                        {
                            if (expectedGeneration != null) throw;
                            throw BlockRecoveryRecord("The recovery record is incomplete. " + RestorePlanFromDamagedJournal(saved));
                        }
                        if (expectedGeneration != null && !String.Equals(candidate.Generation, expectedGeneration, StringComparison.Ordinal))
                            return new List<string>();
                        blockedRecoveryRecord = null;
                        Journal = candidate;
                        if (Journal.Tweaks == null) Journal.Tweaks = new List<TweakChange>();
                        if (Journal.Processes == null) Journal.Processes = new List<PriorityChange>();
                        recoveryItems.Clear();
                        restoredBeforeSave.Clear();
                        BeginRecoverySummary(true);
                        foreach (var change in Journal.Tweaks) SetRecovery(change, RecoveryState.PendingRestore, code: RecoveryReason.Interrupted);
                        foreach (var priority in Journal.Processes) SetPriorityRecovery(priority, RecoveryState.PendingRestore, code: RecoveryReason.Interrupted);
                        if (!String.IsNullOrEmpty(Journal.OriginalPowerScheme)) SetPowerRecovery(RecoveryState.PendingRestore, code: RecoveryReason.Interrupted);
                        return Restore();
                    }
                    return new List<string>();
                }
                finally { if (entered) recoveryGate.ReleaseMutex(); }
            }
        }
        // One name per data folder, shared by the app, the elevated restart and the watchdog helper.
        public string RecoveryGateName
        {
            get
            {
                string identity = Storage.Hash(System.Text.Encoding.UTF8.GetBytes(store.DirectoryPath.TrimEnd(System.IO.Path.DirectorySeparatorChar).ToUpperInvariant())).Substring(0, 24);
                return @"Local\LawmurfTweaks-Recovery-" + identity;
            }
        }
        // Runs work only while holding the recovery mutex. Win32 mutexes are re-entrant per thread,
        // so Recover -> Restore on one thread does not wait on itself.
        private T WithRecoveryGate<T>(Func<T> work, Func<T> whenBusy)
        {
            using (var recoveryGate = new System.Threading.Mutex(false, RecoveryGateName))
            {
                bool entered = false;
                try
                {
                    try { entered = recoveryGate.WaitOne(recoveryGateWait); }
                    catch (System.Threading.AbandonedMutexException) { entered = true; }
                    if (!entered) return whenBusy();
                    return work();
                }
                finally { if (entered) recoveryGate.ReleaseMutex(); }
            }
        }
        public List<string> Start(Preferences prefs, IEnumerable<int> gamePids, Action startWatchdog, string gameName = null)
        { return Start(prefs, gamePids.Select(pid => new GameProcessSnapshot { Pid = pid }), startWatchdog, gameName); }

        internal List<string> Start(Preferences prefs, IEnumerable<GameProcessSnapshot> games, Action startWatchdog, string gameName = null)
        {
            var report = new List<string>();
            if (Active) return report;
            if (blockedRecoveryRecord != null && store.Exists("boost-journal.json"))
                throw new RecoveryRecordBlockedException(blockedRecoveryRecord);
            priorityAttempts.Clear();
            qosAttempts.Clear();
            gamingPolicyAttempts.Clear();
            backgroundAttempts.Clear();
            resourceAttempts.Clear(); resourceRestoreWarnings.Clear();
            prefs = PerformanceScope.ForSession(prefs);
            LastRamOptimization = new RamOptimizationResult { Requested = prefs.TrimWorkingSets, Automatic = prefs.PressureAwareRamTrim };
            if (prefs.BlockWindowsKey) store.Delete("desktop-key-guard.off"); else store.Write("desktop-key-guard.off", true);
            Journal = new BoostJournal { Generation = Guid.NewGuid().ToString("N"), StartedUtc = DateTime.UtcNow, GameName = gameName, HasRecoveryDetails = true, Options = new JavaScriptSerializer().Deserialize<Preferences>(new JavaScriptSerializer().Serialize(prefs)) };
            store.Write("boost-journal.json", Journal);
            try { startWatchdog(); }
            catch { store.Delete("boost-journal.json"); Journal = null; throw; }
            recoveryItems.Clear();
            BeginRecoverySummary(false);
            if (prefs.HasPowerTweaks)
            {
                var request = new PlanRequest { Target = Guid.NewGuid().ToString(), HighPerformance = prefs.HighPerformance, UnparkCores = prefs.UnparkCores, DisableCpuIdle = prefs.DisableCpuIdle, PowerControls = new List<string>(prefs.GamingPowerTweaks) };
                TryTweak("power-session", 0, new JavaScriptSerializer().Serialize(request), report);
            }
            else if (prefs.HighPerformance) TryLegacyPower(report);
            var targets = games.ToList();
            var gameIds = new HashSet<int>(targets.Select(game => game.Pid));
            ApplyGameScheduling(targets, prefs.PrioritiseGame, prefs.PreventEfficiencyThrottling, report);
            IncludeGamingPolicies(gameIds, prefs, report);
            if (prefs.PauseUpdates) TryTweak("service", 0, "wuauserv", report);
            foreach (string selected in prefs.Services.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var names = ResolveService(selected);
                if (names.Count == 0) { report.Add(ReportLabel("service", selected) + ": not installed; nothing to pause."); continue; }
                foreach (string service in names) TryTweak("service", 0, service, report);
            }
            IncludeBackgroundApps(prefs, gameIds, report, true);
            LastRamOptimization.Complete();
            if (LastRamOptimization.Requested) report.Add(LastRamOptimization.Message);
            if (prefs.SuspendExplorer) TryTweak("explorer", 0, null, report);
            if (prefs.DisableStickyKeys) TryTweak("sticky", 0, null, report);
            if (prefs.DisableFilterShortcut) TryTweak("filter", 0, null, report);
            if (prefs.DisableToggleShortcut) TryTweak("toggle", 0, null, report);
            if (prefs.DisableMouseAcceleration) TryTweak("mouse-acceleration", 0, null, report);
            foreach (string setting in prefs.WindowsSettings.Distinct(StringComparer.Ordinal))
            {
                var definition = WindowsSettingsCatalog.FindActive(setting);
                if (definition == null) { report.Add("Unknown Windows preference skipped: " + setting); continue; }
                var change = TryTweak(WindowsSettingsTweaks.Key, 0, setting, report);
                if (change != null) report.Add(definition.Title + ": preference saved for this session. " + definition.Activation);
            }
            try { WriteRecoveryCheckpoint(); }
            catch (System.IO.IOException error) { store.Log("Initial recovery summary could not be saved: " + error.Message); }
            catch (UnauthorizedAccessException error) { store.Log("Initial recovery summary could not be saved: " + error.Message); }
            catch (System.Security.SecurityException error) { store.Log("Initial recovery summary could not be saved: " + error.Message); }
            report.Add("Boost session started. " + Journal.Processes.Count + " priority record(s), " + Journal.Tweaks.Count + " tweak record(s). Review the activity list for applied/skipped results.");
            foreach (string message in report) store.Log(message);
            return report;
        }
        public void IncludeGames(IEnumerable<int> pids, bool prioritise)
        { IncludeGames(pids.Select(pid => new GameProcessSnapshot { Pid = pid }), prioritise); }

        internal void IncludeGames(IEnumerable<GameProcessSnapshot> games, bool prioritise)
        {
            if (!Active) return;
            var report = new List<string>();
            var targets = games.ToList();
            var gameIds = new HashSet<int>(targets.Select(game => game.Pid));
            ApplyGameScheduling(targets, prioritise, Journal.Options != null && Journal.Options.PreventEfficiencyThrottling, report);
            if (Journal.Options != null) IncludeGamingPolicies(gameIds, Journal.Options, report);
            if (Journal.Options != null && (Journal.Options.TrackBackgroundApps || Journal.Options.HasBackgroundResourceTweaks)) IncludeBackgroundApps(Journal.Options, gameIds, report);
            foreach (var message in report) store.Log(message);
        }

        private void ApplyGameScheduling(IEnumerable<GameProcessSnapshot> games, bool prioritise, bool qos, List<string> report)
        {
            foreach (var game in games)
            {
                var identity = Tuple.Create(game.Pid, game.StartTicks);
                if (prioritise && priorityAttempts.Add(identity)) TryPriority(game, (int)ProcessPriorityClass.AboveNormal, report);
                if (qos && qosAttempts.Add(identity)) TryTweak("game-qos", game.Pid, game.Executable, report, game.StartTicks);
            }
        }
        private void IncludeGamingPolicies(IEnumerable<int> pids, Preferences options, List<string> report)
        {
            foreach (int pid in pids)
                foreach (string key in new[] { "game-memory", "game-timer" })
                    if ((key == "game-memory" ? options.NormalGameMemoryPriority : options.HonorGameTimerResolution) && gamingPolicyAttempts.Add(key + ":" + pid))
                        TryTweak(key, pid, null, report);
        }
        private void IncludeBackgroundApps(Preferences options, IEnumerable<int> games, List<string> report, bool initialPass = false)
        {
            bool pauseRequested = (options.SuspendApps || options.TrimWorkingSets) && options.BackgroundApps.Count > 0;
            bool resourcesRequested = options.HasBackgroundResourceTweaks && options.BackgroundResourceApps.Count > 0;
            if (!pauseRequested && !resourcesRequested) return;
            // RAM trimming is a single session-start pass. Newly started apps can
            // still be paused by automatic mode without recurring paging work.
            bool trim = initialPass && options.TrimWorkingSets;
            if (trim && options.PressureAwareRamTrim)
            {
                try
                {
                    LastRamOptimization.PressureHigh = ramPressure.IsHighPressure();
                    if (!LastRamOptimization.PressureHigh)
                    { trim = false; LastRamOptimization.Message = "RAM optimisation checked: below 80% physical memory use; app working sets kept."; }
                }
                catch (Exception error)
                { trim = false; LastRamOptimization.Message = "RAM optimisation skipped: memory pressure could not be read. " + error.Message; }
            }
            try
            {
                var names = (pauseRequested ? options.BackgroundApps : new List<string>()).Concat(resourcesRequested ? options.BackgroundResourceApps : new List<string>()).Distinct(StringComparer.OrdinalIgnoreCase);
                var snapshot = backgrounds.Capture(names);
                var targets = pauseRequested ? BackgroundAppPolicy.Select(snapshot, options, games) : new List<BackgroundProcessSnapshot>();
                foreach (var target in targets)
                {
                    string identity = target.Pid + "@" + target.StartTicks;
                    TweakChange suspended = null;
                    if (options.SuspendApps && (initialPass || options.TrackBackgroundApps) && backgroundAttempts.Add("suspend:" + identity)) suspended = TryTweak("suspend", target.Pid, target.Name, report, target.StartTicks);
                    if (trim && backgroundAttempts.Add("trim:" + identity))
                    {
                        // Automatic trims are restricted to apps this session
                        // successfully paused, so pages stay unused during play.
                        if (options.PressureAwareRamTrim && suspended == null) { LastRamOptimization.SkippedProcesses++; continue; }
                        LastRamOptimization.Record(TryTweak("trim", target.Pid, target.Name, report, target.StartTicks));
                    }
                }
                if (resourcesRequested || Journal.Tweaks.Any(t => BackgroundResourceTweaks.IsKey(t.Key))) ReconcileResourceSnapshot(snapshot, options, games, report);
            }
            catch (Exception error)
            {
                report.Add("Background app scan skipped: " + error.Message);
                if (trim) LastRamOptimization.Message = "RAM optimisation could not finish its background app scan. " + error.Message;
            }
        }
        public List<string> ReconcileResources(IEnumerable<int> gamePids)
        {
            var report = new List<string>();
            if (!Active || Journal.Options == null || !Journal.Options.HasBackgroundResourceTweaks) return report;
            var options = Journal.Options;
            try { ReconcileResourceSnapshot(backgrounds.Capture(options.BackgroundResourceApps.Concat(options.BackgroundApps).Distinct(StringComparer.OrdinalIgnoreCase)), options, gamePids, report); }
            catch (Exception error) { report.Add("Background resource focus check skipped: " + error.Message); }
            foreach (string message in report) store.Log(message);
            return report;
        }
        private void ReconcileResourceSnapshot(List<BackgroundProcessSnapshot> snapshot, Preferences options, IEnumerable<int> games, List<string> report)
        {
            var suspended = new HashSet<string>(Journal.Tweaks.Where(t => t.Key == "suspend" && t.ApplyCompleted && !t.NoChange).Select(t => t.Pid + "@" + t.StartTicks));
            var targets = BackgroundAppPolicy.SelectResources(snapshot, options, games).Where(p => !suspended.Contains(p.Pid + "@" + p.StartTicks)).ToList();
            var eligible = new HashSet<string>(targets.Select(p => p.Pid + "@" + p.StartTicks));
            foreach (var change in Journal.Tweaks.Where(t => BackgroundResourceTweaks.IsKey(t.Key)).ToList())
            {
                string identity = change.Pid + "@" + change.StartTicks;
                if (eligible.Contains(identity)) continue;
                string attempt = change.Key + ":" + identity;
                string skipReason;
                bool reapply;
                if (restoredBeforeSave.TryGetValue(change, out skipReason)) reapply = skipReason == null; // Windows part already done; only the save is left.
                else
                {
                    try
                    {
                        var tracking = resourceTweaks as IBackgroundResourceRestoration;
                        if (tracking != null) reapply = tracking.RestoreForForeground(change, out skipReason);
                        else { skipReason = RestoreTweak(change); reapply = skipReason == null; }
                        restoredBeforeSave[change] = skipReason;
                    }
                    catch (Exception error)
                    {
                        SetRecovery(change, RecoveryState.RetryAvailable, error.Message, RecoveryRow.Failure(error));
                        if (resourceRestoreWarnings.Add(attempt)) report.Add("Background resource restore pending for " + change.Argument + ": " + error.Message);
                        continue;
                    }
                }
                try
                {
                    SetRecovery(change, CompletedState(skipReason), skipReason);
                    RemoveRecoveryRecord(Journal.Tweaks, change);
                    restoredBeforeSave.Remove(change);
                    if (reapply) resourceAttempts.Remove(attempt); // Later background use can receive a fresh snapshot.
                    resourceRestoreWarnings.Remove(attempt);
                    report.Add(change.Key + " [" + change.Argument + "]: released for foreground, protected or exited app; later user edits preserved.");
                }
                catch (Exception error)
                {
                    // The app's own record file failed to save. That is not Windows refusing the change,
                    // so never label it as AccessDenied (which would offer the Administrator fixes).
                    SetRecovery(change, RecoveryState.RetryAvailable, error.Message, RecoveryReason.Unknown);
                    if (resourceRestoreWarnings.Add(attempt)) report.Add("Background resource restore pending for " + change.Argument + ": the recovery record could not be saved. " + error.Message);
                }
            }
            // Use one ownership index for the pass rather than scanning the
            // growing journal once for every process/control combination.
            var owned = new HashSet<string>(Journal.Tweaks.Where(t => BackgroundResourceTweaks.IsKey(t.Key)).Select(t => t.Key + ":" + t.Pid + "@" + t.StartTicks));
            foreach (var target in targets)
            {
                string identity = target.Pid + "@" + target.StartTicks;
                foreach (string key in new[] { "background-cpu", "background-memory", "background-eco" })
                {
                    bool selected = key == "background-cpu" ? options.LowerBackgroundCpuPriority : key == "background-memory" ? options.LowerBackgroundMemoryPriority : options.BackgroundEcoQos;
                    string attempt = key + ":" + identity;
                    if (!selected || owned.Contains(attempt) || !resourceAttempts.Add(attempt)) continue;
                    TryTweak(key, target.Pid, target.Name, report, target.StartTicks);
                }
            }
        }
        // Updater groups expand to the vendor services installed on this PC. Fake platforms in tests receive the selected key unchanged.
        private IList<string> ResolveService(string selected)
        { return tweaks is WindowsTweaks ? ServiceTargets.Resolve(selected) : new List<string> { selected }; }
        private ITweakPlatform PlatformFor(string key) { return BackgroundResourceTweaks.IsKey(key) ? resourceTweaks : tweaks; }
        public void SetGameForeground(bool foreground)
        {
            var input = tweaks as IGameInputTweaks;
            if (!Active || input == null) return;
            foreach (var change in Journal.Tweaks)
            {
                if (change.Key != "sticky" && change.Key != "filter" && change.Key != "toggle" && change.Key != "mouse-acceleration") continue;
                try { input.SetFocus(change, foreground); }
                catch (Exception e) { store.Log(change.Key + ": focus update skipped: " + e.Message); }
            }
        }
        // Activity names the service a line is about, e.g. "Windows Search indexing (WSearch)", not just "service".
        internal static string ReportLabel(string key, string argument)
        {
            if (key != "service" || String.IsNullOrEmpty(argument)) return key;
            var group = ServiceTargets.Find(argument);
            if (group != null && group.IsGroup) return group.DisplayName;
            string name = RecoveryRow.NameFor(key, argument);
            return name.EndsWith("(" + argument + ")", StringComparison.OrdinalIgnoreCase) ? name : name + " (" + argument + ")";
        }
        private TweakChange TryTweak(string key, int pid, string argument, List<string> report, long expectedStartTicks = 0)
        {
            TweakChange change = null;
            bool journaled = false;
            try
            {
                var platform = PlatformFor(key);
                if (key == "game-qos" && platform is WindowsTweaks && (expectedStartTicks <= 0 || String.IsNullOrWhiteSpace(argument)))
                {
                    report.Add(key + ": " + GameDetector.ProcessChanged);
                    return null;
                }
                change = key == "game-qos" && platform is WindowsTweaks
                    ? GameProcessTweaks.Prepare(pid, expectedStartTicks, argument)
                    : platform.Prepare(key, pid, argument);
                if (change == null)
                {
                    SetRecovery(key, argument, pid, expectedStartTicks, RecoveryState.Skipped, "Already configured or not applicable.");
                    report.Add(ReportLabel(key, argument) + ": already configured or not applicable.");
                    return null;
                }
                if (key == "game-qos" && expectedStartTicks != 0 &&
                    !GameDetector.MatchesProcess(expectedStartTicks, argument, change.StartTicks, change.ProcessImage))
                {
                    SetRecovery(key, null, pid, expectedStartTicks, RecoveryState.Skipped, GameDetector.ProcessChanged, RecoveryReason.TargetGone);
                    report.Add(key + ": " + GameDetector.ProcessChanged);
                    return null;
                }
                if (expectedStartTicks != 0 && change.StartTicks != expectedStartTicks)
                {
                    SetRecovery(key, argument, pid, expectedStartTicks, RecoveryState.Skipped, "The process identity changed before apply.");
                    report.Add(key + ": process identity changed before applying; left unchanged.");
                    return null;
                }
                AddRecoveryRecord(Journal.Tweaks, change);
                journaled = true;
                SetRecovery(change, RecoveryState.PendingRestore);
                platform.Apply(change);
                change.ApplyCompleted = true;
                store.Write("boost-journal.json", Journal);
                if (change.Details != null) report.AddRange(change.Details);
                if (change.NoChange || key == "trim")
                {
                    SetRecovery(change, RecoveryState.Skipped, change.NoChange
                        ? (change.Details == null || change.Details.Count == 0 ? "No change was applied." : String.Join(" ", change.Details))
                        : "Working-set trimming has no setting to restore.");
                    RemoveRecoveryRecord(Journal.Tweaks, change);
                    if (change.NoChange) { report.Add(ReportLabel(key, change.Argument ?? argument) + ": no action was needed; no restore scheduled."); return null; }
                }
                if (key != "trim") SetRecovery(change, RecoveryState.PendingRestore);
                bool focusControl = key == "sticky" || key == "filter" || key == "toggle" || key == "mouse-acceleration";
                report.Add((key == "service" ? ReportLabel(key, change.Argument ?? argument) : key + (String.IsNullOrEmpty(argument) || (key == "power-session" || key == "game-qos") ? "" : " [" + argument + "]")) + (focusControl ? ": session control ready; follows game focus." : ": applied."));
                return change;
            }
            catch (Exception error)
            {
                string reason = error.Message;
                if (journaled && (change.NoChange || key == "trim"))
                {
                    try { RemoveRecoveryRecord(Journal.Tweaks, change); journaled = false; }
                    catch (Exception saveError) { reason += " Recovery journal update failed. " + saveError.Message; }
                }
                if (change == null) SetRecovery(key, argument, pid, expectedStartTicks, RecoveryState.Skipped, reason, RecoveryRow.Failure(error));
                else SetRecovery(change, journaled ? RecoveryState.PendingRestore : RecoveryState.Skipped, reason, journaled ? RecoveryReason.NotAttempted : RecoveryRow.Failure(error));
                report.Add(ReportLabel(key, argument) + (key == "trim" ? ": trim skipped or measurement unavailable; no reversible setting changed. " : journaled ? ": may have been partially applied; recovery record retained. " : ": skipped without changes. ") + reason);
                return null;
            }
        }
        private void TryPriority(GameProcessSnapshot game, int value, List<string> report)
        {
            int pid = game.Pid;
            PriorityChange change = null;
            bool journaled = false;
            try
            {
                var windows = system as WindowsSystem;
                if (windows != null && (game.StartTicks <= 0 || String.IsNullOrWhiteSpace(game.Executable)))
                {
                    report.Add("Process " + pid + ": priority " + GameDetector.ProcessChanged);
                    return;
                }
                change = windows == null ? system.Inspect(pid, value) : windows.Inspect(game, value);
                if (game.StartTicks != 0 && !GameDetector.MatchesProcess(game.StartTicks, game.Executable, change.StartTicks, change.Executable))
                {
                    SetRecovery("game-priority", null, pid, game.StartTicks, RecoveryState.Skipped, GameDetector.ProcessChanged, RecoveryReason.TargetGone);
                    report.Add("Process " + pid + ": priority " + GameDetector.ProcessChanged);
                    return;
                }
                if (WindowsSystem.IsProtectedName(change.Name))
                { SetPriorityRecovery(change, RecoveryState.Skipped, WindowsSystem.ProtectedGameMessage, applied: false); report.Add(change.Name + ": priority skipped (" + WindowsSystem.ProtectedGameMessage + ")"); return; }
                if (change.Original == value)
                { SetPriorityRecovery(change, RecoveryState.Skipped, "The game already has the requested priority.", applied: false); report.Add(change.Name + ": priority skipped (already set)."); return; }
                if (change.Original == (int)ProcessPriorityClass.High || change.Original == (int)ProcessPriorityClass.RealTime)
                { SetPriorityRecovery(change, RecoveryState.Skipped, "The game's existing higher priority was kept.", applied: false); report.Add(change.Name + ": priority skipped (already " + (change.Original == (int)ProcessPriorityClass.High ? "High" : "Realtime") + "; kept)."); return; }
                AddRecoveryRecord(Journal.Processes, change);
                journaled = true;
                SetPriorityRecovery(change, RecoveryState.PendingRestore);
                bool processChanged;
                if (!TryChangeGamePriority(change, change.Original, value, out processChanged, game.StartTicks > 0))
                {
                    string reason = processChanged ? GameDetector.ProcessChanged : "skipped (priority changed before apply)";
                    SetPriorityRecovery(change, RecoveryState.Skipped, reason, applied: false);
                    RemoveRecoveryRecord(Journal.Processes, change);
                    report.Add(change.Name + ": priority " + reason);
                    return;
                }
                report.Add(change.Name + ": priority adjusted.");
            }
            catch (Exception error)
            {
                if (change == null) SetRecovery("game-priority", null, pid, 0, RecoveryState.Skipped, error.Message);
                else SetPriorityRecovery(change, journaled ? RecoveryState.PendingRestore : RecoveryState.Skipped, error.Message, applied: journaled);
                report.Add("Process " + pid + (journaled ? " priority apply could not be confirmed: " : " unchanged: ") + error.Message);
            }
        }
        private bool TryChangeGamePriority(PriorityChange change, int expected, int value, out bool processChanged, bool verifyIdentity = false)
        {
            var windows = system as WindowsSystem;
            if (windows != null) return windows.TryChangeGamePriority(change, expected, value, out processChanged);
            processChanged = verifyIdentity && !system.IsSameProcess(change);
            if (processChanged) return false;
            system.SetPriority(change.Pid, value);
            return true;
        }

        private void TryLegacyPower(List<string> report)
        {
            bool journaled = false;
            try
            {
                string original = system.GetPowerScheme();
                if (WindowsSystem.IsHighPerformancePlan(original, system as IPowerSchemeNames))
                {
                    const string kept = "The current high-performance power plan was already active, so it was kept.";
                    SetPowerRecovery(RecoveryState.Skipped, kept, before: original);
                    report.Add(kept);
                    return;
                }
                Journal.OriginalPowerScheme = original;
                Journal.AppliedPowerScheme = WindowsSystem.PerformanceScheme;
                try { store.Write("boost-journal.json", Journal); }
                catch { Journal.OriginalPowerScheme = null; Journal.AppliedPowerScheme = null; throw; }
                journaled = true;
                SetPowerRecovery(RecoveryState.PendingRestore);
                system.SetPowerScheme(Journal.AppliedPowerScheme);
                report.Add("High performance power plan enabled.");
            }
            catch (Exception error)
            {
                SetPowerRecovery(journaled ? RecoveryState.PendingRestore : RecoveryState.Skipped, error.Message);
                report.Add((journaled ? "Power plan apply could not be confirmed: " : "Power plan unchanged: ") + error.Message);
            }
        }
        public List<string> Restore() { return RestoreChanges(null, null); }

        public List<string> RestoreChanges(string selectedId, Action<string, bool> progress)
        {
            RecoveryBlock blocker;
            return RestoreChanges(selectedId, progress, out blocker);
        }

        internal List<string> RestoreChanges(string selectedId, Action<string, bool> progress, out RecoveryBlock blocker)
        {
            var result = RecoveryBlock.None;
            blocker = result;
            if (!Active) return new List<string>();
            var messages = WithRecoveryGate(() => RestoreChangesCore(selectedId, progress, out result), () =>
            {
                result = RecoveryBlock.AnotherRestore;
                store.Log("Restore waited for another recovery and did not run. " + RecoveryBusyMessage);
                return new List<string> { RecoveryBusyMessage };
            });
            blocker = result;
            return messages;
        }
        private List<string> RestoreChangesCore(string selectedId, Action<string, bool> progress, out RecoveryBlock blocker)
        {
            var report = new List<string>();
            blocker = RecoveryBlock.None;
            if (!Active) return report;
            if (recoverySession == null) BeginRecoverySummary(false);
            if (!recoverySession.EndedUtc.HasValue && !recoverySession.Interrupted) recoverySession.EndedUtc = DateTime.UtcNow;
            if (!ReleaseDesktopKeyGuard(report))
            {
                blocker = RecoveryBlock.KeyGuardFile;
                foreach (string message in report) store.Log(message);
                return report;
            }
            foreach (var change in Journal.Tweaks.AsEnumerable().Reverse().ToList())
            {
                string id = TweakRecoveryId(change);
                if (selectedId != null && selectedId != id) continue;
                if (progress != null) progress(id, false);
                bool savedAction = false;
                try
                {
                    string skipReason;
                    if (!restoredBeforeSave.TryGetValue(change, out skipReason))
                    {
                        skipReason = RestoreTweak(change);
                        restoredBeforeSave.Add(change, skipReason);
                    }
                    // If saving fails, retry the journal commit without repeating a completed Windows action.
                    savedAction = true;
                    SetRecovery(change, CompletedState(skipReason), skipReason);
                    string previousPlan = Journal.PowerPlanRecoveryOriginal, previousApplied = Journal.PowerPlanRecoveryApplied;
                    Guid originalPlan;
                    if (change.Key == "power-session" && !change.NoChange && Guid.TryParse(change.Original, out originalPlan))
                    {
                        Journal.PowerPlanRecoveryOriginal = originalPlan.ToString();
                        Journal.PowerPlanRecoveryApplied = SessionPlanTarget(change);
                    }
                    try { RemoveRecoveryRecord(Journal.Tweaks, change); }
                    catch { Journal.PowerPlanRecoveryOriginal = previousPlan; Journal.PowerPlanRecoveryApplied = previousApplied; throw; }
                    restoredBeforeSave.Remove(change);
                    if (change.Key == "power-session" && skipReason == null)
                        report.Add(change.WasAlreadyOriginal ? "Session power plan was already back to the original." : "Session power plan restored. The temporary copy was removed.");
                    else report.Add(ReportLabel(change.Key, change.Argument) + (skipReason == null ? ": restore checked." : ": restore skipped. " + skipReason));
                }
                catch (Exception error)
                {
                    SetRecovery(change, RecoveryState.RetryAvailable, error.Message, savedAction ? RecoveryReason.Unknown : RecoveryRow.Failure(error));
                    report.Add("Restore pending for " + ReportLabel(change.Key, change.Argument) + ": " + error.Message);
                }
                finally { if (progress != null) progress(id, true); }
            }
            foreach (var change in Journal.Processes.ToList())
            {
                string id = RecoveryRow.IdFor("game-priority", change.Name, change.Pid, change.StartTicks);
                if (selectedId != null && selectedId != id) continue;
                if (progress != null) progress(id, false);
                bool checkedPriority = false;
                try
                {
                    string skipReason = null;
                    RecoveryReason? reason = null;
                    if (!system.IsSameProcess(change))
                    {
                        reason = RecoveryReason.TargetGone;
                        skipReason = "The original game process is no longer available.";
                    }
                    else
                    {
                        int current = system.GetPriority(change.Pid);
                        if (current == change.Applied)
                        {
                            bool processChanged;
                            if (!TryChangeGamePriority(change, change.Applied, change.Original, out processChanged))
                            {
                                reason = processChanged ? RecoveryReason.TargetGone : RecoveryReason.Changed;
                                skipReason = processChanged ? GameDetector.ProcessChanged : "The game priority changed during restore. The current priority was kept.";
                            }
                        }
                        else if (current != change.Original)
                        {
                            reason = RecoveryReason.Changed;
                            skipReason = "The game priority changed after boost. The current priority was kept.";
                        }
                        else reason = RecoveryReason.AlreadyOriginal;
                    }
                    checkedPriority = true;
                    SetPriorityRecovery(change, CompletedState(skipReason), skipReason, reason);
                    RemoveRecoveryRecord(Journal.Processes, change);
                    if (skipReason != null) report.Add(change.Name + ": priority restore skipped. " + skipReason);
                }
                catch (Exception error)
                {
                    SetPriorityRecovery(change, RecoveryState.RetryAvailable, error.Message, checkedPriority ? RecoveryReason.Unknown : RecoveryRow.Failure(error));
                    report.Add("Restore pending for " + change.Name + ": " + error.Message);
                }
                finally { if (progress != null) progress(id, true); }
            }
            string powerId = RecoveryRow.IdFor("active-power-plan", null, 0, 0);
            if (!String.IsNullOrEmpty(Journal.OriginalPowerScheme) && (selectedId == null || selectedId == powerId))
            {
                if (progress != null) progress(powerId, false);
                RestoreLegacyPower(report);
                if (progress != null) progress(powerId, true);
            }
            FinishIfNothingPending(report);
            foreach (string message in report) store.Log(message);
            return report;
        }
        private static BoostJournal ReadJournal(string saved)
        {
            // Accept old records that predate Generation and the Recovery page.
            try
            {
                var serializer = new JavaScriptSerializer();
                var fields = serializer.DeserializeObject(saved) as Dictionary<string, object>;
                if (fields != null && fields.ContainsKey("Processes"))
                {
                    var journal = serializer.Deserialize<BoostJournal>(saved);
                    if (journal != null
                        && (fields.ContainsKey("Tweaks") || (!String.IsNullOrEmpty(journal.OriginalPowerScheme) && !String.IsNullOrEmpty(journal.AppliedPowerScheme)))
                        && (String.IsNullOrEmpty(journal.OriginalPowerScheme) || !String.IsNullOrEmpty(journal.AppliedPowerScheme))
                        && (journal.Processes == null || journal.Processes.All(item => item != null))
                        && (journal.Tweaks == null || journal.Tweaks.All(item => item != null && !String.IsNullOrWhiteSpace(item.Key))))
                        return journal;
                }
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            throw new InvalidDataException("The recovery journal is unreadable or incomplete. The original file was kept.");
        }

        // Only the complete leading fields of our legacy-plan record can be salvaged after truncation.
        // A missing record or an unknown active plan gives us no basis to change Windows.
        private static readonly Regex LegacyPlanHeader = new Regex(
            @"\A\s*\{\s*""Generation""\s*:\s*""[a-fA-F0-9]{32}""\s*,\s*""OriginalPowerScheme""\s*:\s*""([a-fA-F0-9-]{36})""\s*,\s*""AppliedPowerScheme""\s*:\s*""([a-fA-F0-9-]{36})""\s*,\s*""Processes""\s*:\s*\[",
            RegexOptions.CultureInvariant);

        private string RestorePlanFromDamagedJournal(string saved)
        {
            var header = LegacyPlanHeader.Match(saved.Substring(0, Math.Min(saved.Length, 1024)));
            Guid original, applied;
            string message;
            string recordedOriginal = null;
            if (!header.Success || !Guid.TryParseExact(header.Groups[1].Value, "D", out original) || original == Guid.Empty
                || !Guid.TryParseExact(header.Groups[2].Value, "D", out applied) || applied != new Guid(WindowsSystem.PerformanceScheme)
                || original == applied)
                message = "The previous power plan could not be recovered from the damaged record.";
            else
            {
                try
                {
                    recordedOriginal = original.ToString();
                    string active = system.GetPowerScheme();
                    if (String.Equals(active, original.ToString(), StringComparison.OrdinalIgnoreCase))
                        message = "Your original power plan is already active.";
                    else if (String.Equals(active, applied.ToString(), StringComparison.OrdinalIgnoreCase))
                    {
                        system.SetPowerScheme(original.ToString());
                        message = "Your original power plan was restored from the damaged recovery record.";
                    }
                    else message = "The active power plan was kept because it differs from the one applied by the boost.";
                }
                catch (Exception error) { message = "The original power plan could not be restored. Check Windows Settings. " + error.Message; }
            }
            return message + " " + ReadPowerPlanIssue(recordedOriginal, header.Success ? WindowsSystem.PerformanceScheme : null, describeActive: true);
        }

        // Returns text only when the active plan is one the app itself left behind (or cannot be read).
        // A different plan the user picked during the boost is their choice, not a recovery problem.
        private string ReadPowerPlanIssue(string original, string applied = null, bool describeActive = false)
        {
            var names = system as IPowerSchemeNames;
            if (!describeActive && original == null && names == null) return null;
            try
            {
                string active = system.GetPowerScheme();
                string name = names == null ? null : names.GetPowerSchemeName(active);
                string label = name ?? WindowsSystem.PowerName(active);
                if (name == null && label == "Custom plan") label = active;
                string description = "Active power plan: " + label + ".";
                if (String.Equals(name, GamingPowerTweaks.SessionPlanName, StringComparison.OrdinalIgnoreCase))
                {
                    if (IsAcceptedPlan(active)) return describeActive ? description + " You chose to keep this plan." : null;
                    return original == null
                        ? description + " The app couldn't tell which plan you had. Choose yours in Power Options."
                        : description + " The temporary session plan is still active. Check Power Options.";
                }
                if (original != null && !String.Equals(active, original, StringComparison.OrdinalIgnoreCase))
                {
                    if (applied != null && String.Equals(active, applied, StringComparison.OrdinalIgnoreCase))
                        return description + " This differs from the recorded original. The plan the boost switched to is still active. Check Power Options.";
                    return describeActive ? description + " A different plan was selected after the boost, so your active plan was kept." : null;
                }
                return describeActive ? description : null;
            }
            catch (Exception error)
            {
                store.Log("Recovery could not read the active power plan: " + error.Message);
                return "The active power plan could not be verified. Check Power Options.";
            }
        }

        private RecoveryRecordBlockedException BlockRecoveryRecord(string message)
        {
            blockedRecoveryRecord = message + " New boosts wait until you set aside this record in Recovery.";
            store.Log(blockedRecoveryRecord);
            return new RecoveryRecordBlockedException(blockedRecoveryRecord);
        }

        private static bool HasPendingChanges(BoostJournal record)
        {
            return (record.Processes != null && record.Processes.Count != 0) ||
                (record.Tweaks != null && record.Tweaks.Count != 0) || !String.IsNullOrEmpty(record.OriginalPowerScheme);
        }

        public const string AcceptedPlanFile = "power-plan-accepted.json";

        // True when the temporary LAWMURF session plan is the active Windows plan, so Set aside
        // must ask whether to switch to Balanced or keep it (the original plan is unknown).
        public bool SessionPlanActive()
        {
            try
            {
                Guid? active = ActiveSessionPlan();
                return active.HasValue && !IsAcceptedPlan(active.Value.ToString());
            }
            catch (Exception error) { store.Log("Recovery could not read the active power plan: " + error.Message); return false; }
        }

        private Guid? ActiveSessionPlan()
        {
            var names = system as IPowerSchemeNames;
            if (names == null) return null;
            string active = system.GetPowerScheme();
            Guid id;
            if (!Guid.TryParse(active, out id) || id == Guid.Empty || WindowsSystem.PowerName(id.ToString()) != "Custom plan") return null;
            return IsNamedSessionPlan(names, id) ? id : (Guid?)null;
        }

        private static bool IsNamedSessionPlan(IPowerSchemeNames names, Guid id)
        { return String.Equals(names.GetPowerSchemeName(id.ToString()), GamingPowerTweaks.SessionPlanName, StringComparison.OrdinalIgnoreCase); }

        private bool IsAcceptedPlan(string active)
        {
            try
            {
                Guid accepted, candidate;
                return Guid.TryParse(store.Read<string>(AcceptedPlanFile, () => null), out accepted) &&
                    Guid.TryParse(active, out candidate) && accepted == candidate;
            }
            catch (Exception error) { store.Log("The saved power plan choice could not be read: " + error.Message); return false; }
        }

        private void ClearMissingAcceptedPowerPlan()
        {
            if (powerPlans == null || !store.Exists(AcceptedPlanFile)) return;
            try
            {
                Guid accepted;
                if (!Guid.TryParse(store.Read<string>(AcceptedPlanFile, () => null), out accepted))
                    store.Delete(AcceptedPlanFile);
                else if (!powerPlans.Exists(accepted))
                {
                    store.Delete(AcceptedPlanFile);
                    GamingPowerTweaks.ForgetCreatedPlan(store, accepted);
                }
            }
            catch (Exception error) { store.Log("The saved power plan choice could not be checked: " + error.Message); }
        }

        public string SetAsideDamagedJournal() { return SetAsideDamagedJournal(SessionPlanChoice.None); }

        // Set by Switch to Balanced when the leftover session plan's origin couldn't be verified, so the
        // window can ask the user before deleting it. Cleared at the start of every set aside.
        public Guid? UnverifiedSessionPlan { get; private set; }

        public string SetAsideDamagedJournal(SessionPlanChoice choice)
        {
            return WithRecoveryGate(() =>
            {
                UnverifiedSessionPlan = null;
                if (Active) throw new InvalidOperationException("Finish the current boost first.");
                if (!store.Exists("boost-journal.json")) return "There is no recovery record to set aside.";
                string path = store.FilePath("boost-journal.json");
                string saved = File.ReadAllText(path);
                BoostJournal record = null;
                try { record = ReadJournal(saved); } catch (InvalidDataException) { }
                if (record != null && (!record.PowerPlanNeedsAttention || HasPendingChanges(record)))
                    throw new InvalidOperationException("The recovery record is readable now. Use Try again to restore it.");
                // Resolve the session plan first: if switching fails, nothing is moved and the user can retry.
                ClearMissingAcceptedPowerPlan();
                string resolution = ResolveSessionPlan(choice, saved, record);
                string plan = record == null ? RestorePlanFromDamagedJournal(saved) : ReadPowerPlanIssue(record.PowerPlanRecoveryOriginal, record.PowerPlanRecoveryApplied, describeActive: true);
                if (resolution != null) plan = resolution + " " + plan;
                string name = "boost-journal.damaged-" + Guid.NewGuid().ToString("N") + ".json";
                File.Move(path, store.FilePath(name));
                blockedRecoveryRecord = null;
                store.Log("Recovery record set aside as " + name + ". " + plan);
                return plan + " The record was kept. Check Activity for other changes from that boost.";
            }, () => { throw new TimeoutException(RecoveryBusyMessage); });
        }

        private string ResolveSessionPlan(SessionPlanChoice choice, string saved, BoostJournal record)
        {
            if (choice == SessionPlanChoice.None) return null;
            Guid? active = ActiveSessionPlan();
            if (!active.HasValue) return null;
            if (choice == SessionPlanChoice.SwitchToBalanced)
            {
                if (!IsCreatedSessionPlan(active.Value, saved, record))
                {
                    ActivateBalanced();
                    UnverifiedSessionPlan = active.Value;
                    return "Switched to the Balanced power plan, as you chose. The plan named \"" + GamingPowerTweaks.SessionPlanName + "\" (" + active.Value
                        + ") was kept because its origin could not be verified.";
                }
                SwitchToBalancedAndRemoveSessionPlan(active.Value);
                return "Switched to the Balanced power plan, as you chose. The temporary session plan was removed.";
            }
            store.Write(AcceptedPlanFile, active.Value.ToString());
            return "You chose to keep the current power plan, so later boosts will restore to it without asking again.";
        }

        // Older journals may be truncated after the session plan snapshots. Validate the
        // complete prefix through Applied as top-level JSON before relying on that GUID.
        private const string JsonString = @"""(?:[^""\\]|\\.)*""";
        private static readonly Regex SessionPlanPrefix = new Regex(
            @",""Tweaks"":\[\{""Key"":""power-session"",""Argument"":" + JsonString +
            @",""Original"":" + JsonString + @",""Applied"":" + JsonString + @"(?=,|\})",
            RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

        private bool IsCreatedSessionPlan(Guid plan, string saved, BoostJournal record)
        {
            try
            {
                Guid created;
                if (Guid.TryParse(store.Read<string>(GamingPowerTweaks.CreatedPlanFile(plan), () => null), out created) && created == plan) return true;
            }
            catch (InvalidDataException error) { store.Log("Could not read the temporary plan receipt: " + error.Message); }
            Guid original, target;
            if (record != null)
            {
                return Guid.TryParse(record.PowerPlanRecoveryOriginal, out original) && original != Guid.Empty && original != plan &&
                    Guid.TryParse(record.PowerPlanRecoveryApplied, out target) && target == plan;
            }
            try
            {
                var prefix = SessionPlanPrefix.Match(saved);
                if (!prefix.Success) return false;
                var partial = ReadJournal(saved.Substring(0, prefix.Index + prefix.Length) + "}]}");
                if (partial.Tweaks == null || partial.Tweaks.Count != 1) return false;
                var change = partial.Tweaks[0];
                Guid generation;
                return Guid.TryParseExact(partial.Generation, "N", out generation) &&
                    change.Key == "power-session" && change.Argument == change.Applied &&
                    Guid.TryParse(change.Original, out original) && original != Guid.Empty && original != plan &&
                    Guid.TryParse(SessionPlanTarget(change), out target) && target == plan;
            }
            catch (InvalidDataException) { return false; }
            catch (RegexMatchTimeoutException) { return false; }
        }

        // Deletes a leftover session plan the app couldn't prove it created. Called only after the user
        // confirms, and only for an inactive custom plan that still has the session plan's name.
        public string DeleteUnverifiedSessionPlan(Guid plan)
        {
            return WithRecoveryGate(() =>
            {
                if (Active) throw new InvalidOperationException("Finish the current boost first.");
                if (powerPlans == null) throw new InvalidOperationException("The power plan cannot be removed here. Delete it in Power Options.");
                if (WindowsSystem.PowerName(plan.ToString()) != "Custom plan") throw new InvalidOperationException("Only a custom power plan can be removed.");
                if (!powerPlans.Exists(plan))
                {
                    if (UnverifiedSessionPlan == plan) UnverifiedSessionPlan = null;
                    return "The power plan was already removed.";
                }
                Guid active;
                if (Guid.TryParse(system.GetPowerScheme(), out active) && active == plan)
                    throw new InvalidOperationException("That power plan is active now, so it was kept. Switch to another plan first.");
                var names = system as IPowerSchemeNames;
                if (names == null || !IsNamedSessionPlan(names, plan))
                    throw new InvalidOperationException("That power plan was renamed, so it was kept.");
                Guid accepted;
                if (Guid.TryParse(store.Read<string>(AcceptedPlanFile, () => null), out accepted) && accepted == plan)
                    store.Delete(AcceptedPlanFile);
                powerPlans.Delete(plan);
                GamingPowerTweaks.ForgetCreatedPlan(store, plan);
                if (UnverifiedSessionPlan == plan) UnverifiedSessionPlan = null;
                string message = "Deleted the power plan named \"" + GamingPowerTweaks.SessionPlanName + "\" (" + plan + "), as you chose.";
                store.Log(message);
                return message;
            }, () => { throw new TimeoutException(RecoveryBusyMessage); });
        }

        private void ActivateBalanced()
        {
            system.SetPowerScheme(WindowsSystem.BalancedScheme);
            if (!String.Equals(system.GetPowerScheme(), WindowsSystem.BalancedScheme, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Balanced could not be verified as the active power plan.");
        }

        private void SwitchToBalancedAndRemoveSessionPlan(Guid sessionPlan)
        {
            if (powerPlans == null) throw new InvalidOperationException("The temporary power plan cannot be removed.");
            try
            {
                ActivateBalanced();
                // Retire a matching choice before deleting the plan it refers to.
                Guid accepted;
                if (Guid.TryParse(store.Read<string>(AcceptedPlanFile, () => null), out accepted) && accepted == sessionPlan)
                    store.Delete(AcceptedPlanFile);
                if (powerPlans.Exists(sessionPlan))
                {
                    if (!IsNamedSessionPlan((IPowerSchemeNames)system, sessionPlan))
                        throw new IOException("The temporary power plan name changed. Check Power Options before trying again.");
                    powerPlans.Delete(sessionPlan);
                }
                GamingPowerTweaks.ForgetCreatedPlan(store, sessionPlan);
            }
            catch
            {
                // Keep the damaged record retryable if Windows switched plans but couldn't remove the copy.
                try
                {
                    if (String.Equals(system.GetPowerScheme(), WindowsSystem.BalancedScheme, StringComparison.OrdinalIgnoreCase) &&
                        powerPlans.Exists(sessionPlan) && IsNamedSessionPlan((IPowerSchemeNames)system, sessionPlan))
                        system.SetPowerScheme(sessionPlan.ToString());
                }
                catch (Exception error) { store.Log("The temporary power plan could not be reactivated: " + error.Message); }
                throw;
            }
        }

        private void FinishIfNothingPending(List<string> report)
        {
            ClearMissingAcceptedPowerPlan();
            bool summarySaved = SaveRecoverySummary();
            if (!HasPendingChanges(Journal))
            {
                // Re-checked every time: once the user picks a normal plan (or keeps one in Set aside),
                // an earlier attention flag no longer blocks completion.
                string planIssue = ReadPowerPlanIssue(Journal.PowerPlanRecoveryOriginal, Journal.PowerPlanRecoveryApplied);
                if (planIssue != null)
                {
                    if (!Journal.PowerPlanNeedsAttention)
                    {
                        Journal.PowerPlanNeedsAttention = true;
                        try { WriteRecoveryCheckpoint(); }
                        catch { Journal.PowerPlanNeedsAttention = false; throw; }
                    }
                    foreach (string message in report) store.Log(message);
                    Journal = null;
                    throw BlockRecoveryRecord(planIssue);
                }
                // If the summary write failed, the now-empty journal still carries its committed display rows.
                if (summarySaved) TryDeleteCompletedJournal();
                Journal = null;
                report.Add(summarySaved ? "Recovery checks finished. Nothing is left to restore."
                    : "Recovery checks finished, but the summary couldn't be saved, so Recovery may show older details.");
            }
        }

        // Only for a settings change Windows refused to restore even as Administrator.
        // The Windows setting is left exactly as it is; only the app's record of it is retired.
        public bool StopTracking(string id) { return TryStopTracking(id) == StopTrackingResult.Stopped; }
        public StopTrackingResult TryStopTracking(string id)
        {
            if (!Active || String.IsNullOrEmpty(id)) return StopTrackingResult.NotAllowed;
            if (!isElevated()) return StopTrackingResult.NotAdministrator;
            return WithRecoveryGate(() => StopTrackingCore(id) ? StopTrackingResult.Stopped : StopTrackingResult.NotAllowed, () =>
            {
                store.Log("Stop tracking waited for another recovery and did not run. " + RecoveryBusyMessage);
                return StopTrackingResult.RecoveryBusy;
            });
        }
        private bool StopTrackingCore(string id)
        {
            if (!Active) return false;
            var entry = recoveryItems.FirstOrDefault(pair => pair.Value.Id == id);
            var item = entry.Value;
            if (item == null || !RecoveryRow.IsSettingKey(item.Key) || item.State != RecoveryState.RetryAvailable
                || item.ReasonCode != RecoveryReason.AccessDenied) return false;
            if (recoverySession == null) BeginRecoverySummary(false);
            string name = RecoveryRow.NameFor(item.Key, item.Target);
            try
            {
                var tweak = Journal.Tweaks.FirstOrDefault(change => TweakRecoveryId(change) == id);
                var priority = Journal.Processes.FirstOrDefault(change => RecoveryRow.IdFor("game-priority", change.Name, change.Pid, change.StartTicks) == id);
                if (tweak != null)
                {
                    SetRecovery(tweak.Key, tweak.Argument, tweak.Pid, tweak.StartTicks, RecoveryState.Restored, null, RecoveryReason.NoLongerTracked,
                        tweak.Original, tweak.ApplyCompleted && !tweak.NoChange ? tweak.Applied : null);
                    RemoveRecoveryRecord(Journal.Tweaks, tweak);
                    restoredBeforeSave.Remove(tweak);
                }
                else if (priority != null)
                {
                    SetPriorityRecovery(priority, RecoveryState.Restored, null, RecoveryReason.NoLongerTracked);
                    RemoveRecoveryRecord(Journal.Processes, priority);
                }
                else if (id == RecoveryRow.IdFor("active-power-plan", null, 0, 0) && !String.IsNullOrEmpty(Journal.OriginalPowerScheme))
                {
                    string original = Journal.OriginalPowerScheme;
                    SetPowerRecovery(RecoveryState.Restored, null, RecoveryReason.NoLongerTracked, original);
                    CommitLegacyPowerRecovery(original);
                }
                else { recoveryItems[entry.Key] = item; return false; }
            }
            catch { recoveryItems[entry.Key] = item; throw; }
            var report = new List<string> { "Stopped tracking \"" + name + "\". Windows refused to change it back, even as Administrator, so it was left as it is now." };
            FinishIfNothingPending(report);
            foreach (string message in report) store.Log(message);
            return true;
        }
        private void RestoreLegacyPower(List<string> report)
        {
            string original = Journal.OriginalPowerScheme;
            bool powerChecked = false;
            try
            {
                string active = system.GetPowerScheme();
                string skipReason = null;
                bool alreadyOriginal = String.Equals(active, original, StringComparison.OrdinalIgnoreCase);
                if (!alreadyOriginal && String.Equals(active, Journal.AppliedPowerScheme, StringComparison.OrdinalIgnoreCase))
                    system.SetPowerScheme(original);
                else if (!alreadyOriginal)
                    skipReason = "A different power plan was selected after boost. The active plan was kept.";
                powerChecked = true;
                RecoveryReason? reason = alreadyOriginal ? RecoveryReason.AlreadyOriginal : skipReason != null ? RecoveryReason.Changed : (RecoveryReason?)null;
                SetPowerRecovery(CompletedState(skipReason), skipReason, reason, before: original);
                CommitLegacyPowerRecovery(original);
                report.Add(skipReason ?? (alreadyOriginal ? "The original power plan was already active." : "The original power plan was restored."));
            }
            catch (Exception error)
            {
                SetPowerRecovery(RecoveryState.RetryAvailable, error.Message, powerChecked ? RecoveryReason.Unknown : RecoveryRow.Failure(error));
                report.Add("Power plan restore pending: " + error.Message);
            }
        }
        private void CommitLegacyPowerRecovery(string original)
        {
            string applied = Journal.AppliedPowerScheme;
            string previousPlan = Journal.PowerPlanRecoveryOriginal, previousApplied = Journal.PowerPlanRecoveryApplied;
            Journal.PowerPlanRecoveryOriginal = original;
            Journal.PowerPlanRecoveryApplied = applied;
            Journal.OriginalPowerScheme = null;
            Journal.AppliedPowerScheme = null;
            try { WriteRecoveryCheckpoint(); }
            catch
            {
                Journal.OriginalPowerScheme = original;
                Journal.AppliedPowerScheme = applied;
                Journal.PowerPlanRecoveryOriginal = previousPlan;
                Journal.PowerPlanRecoveryApplied = previousApplied;
                throw;
            }
        }
        private static string SessionPlanTarget(TweakChange change)
        {
            try
            {
                var request = new JavaScriptSerializer().Deserialize<PlanRequest>(change.Applied);
                Guid target;
                return request != null && Guid.TryParse(request.Target, out target) ? target.ToString() : null;
            }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        private string RestoreTweak(TweakChange change)
        {
            change.WasAlreadyOriginal = false;
            change.RestoreSkipCode = RecoveryReason.Unknown;
            var platform = PlatformFor(change.Key);
            var withResult = platform as ITweakRecoveryResult;
            if (withResult != null) return withResult.RestoreAndGetSkipReason(change);
            platform.Restore(change);
            return change.NoChange ? "No change was applied." : null;
        }
        private void AddRecoveryRecord<T>(List<T> records, T record)
        {
            records.Add(record);
            try { store.Write("boost-journal.json", Journal); }
            catch { records.RemoveAt(records.Count - 1); throw; }
        }
        private void RemoveRecoveryRecord<T>(List<T> records, T record)
        {
            int index = records.IndexOf(record);
            records.RemoveAt(index);
            try { WriteRecoveryCheckpoint(); }
            catch { records.Insert(index, record); throw; }
        }
        private static RecoveryState CompletedState(string skipReason)
        { return skipReason == null ? RecoveryState.Restored : RecoveryState.Skipped; }
    }
}
