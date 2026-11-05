using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Web.Script.Serialization;

namespace LawmurfTweaks
{
    public sealed class BoostService
    {
        private readonly Storage store;
        private readonly IBoostSystem system;
        private readonly ITweakPlatform tweaks;
        private readonly IBackgroundProcessSource backgrounds;
        private readonly IRamPressureSource ramPressure;
        private readonly ITweakPlatform resourceTweaks;
        private readonly HashSet<string> resourceAttempts = new HashSet<string>();
        private readonly HashSet<string> resourceRestoreWarnings = new HashSet<string>();
        private readonly HashSet<string> backgroundAttempts = new HashSet<string>();
        private readonly HashSet<int> priorityAttempts = new HashSet<int>();
        private readonly HashSet<int> qosAttempts = new HashSet<int>();
        private readonly HashSet<string> gamingPolicyAttempts = new HashSet<string>();
        public BoostJournal Journal { get; private set; }
        public RamOptimizationResult LastRamOptimization { get; private set; }
        public bool Active { get { return Journal != null; } }
        public BoostService(Storage storage, IBoostSystem platform, ITweakPlatform advanced = null, IBackgroundProcessSource backgroundSource = null, IRamPressureSource memoryPressure = null, ITweakPlatform backgroundResourcePlatform = null)
        { store = storage; system = platform; tweaks = advanced ?? new WindowsTweaks(); backgrounds = backgroundSource ?? new WindowsBackgroundProcessSource(); ramPressure = memoryPressure ?? new WindowsRamPressureSource(); resourceTweaks = backgroundResourcePlatform ?? new BackgroundResourceTweaks(); }
        public List<string> Recover(string expectedGeneration = null)
        {
            string identity = Storage.Hash(System.Text.Encoding.UTF8.GetBytes(store.DirectoryPath.TrimEnd(System.IO.Path.DirectorySeparatorChar).ToUpperInvariant())).Substring(0, 24);
            using (var recoveryGate = new System.Threading.Mutex(false, @"Local\LawmurfTweaks-Recovery-" + identity))
            {
                bool entered = false;
                try
                {
                    try { entered = recoveryGate.WaitOne(TimeSpan.FromSeconds(30)); }
                    catch (System.Threading.AbandonedMutexException) { entered = true; }
                    if (!entered) throw new TimeoutException("Recovery is still running in another LAWMURF Tweaks process. Try opening the app again shortly.");
                    if (store.Exists("boost-journal.json"))
                    {
                        var candidate = store.Read<BoostJournal>("boost-journal.json", () => null);
                        if (candidate == null) throw new InvalidOperationException("The recovery journal is empty.");
                        if (expectedGeneration != null && !String.Equals(candidate.Generation, expectedGeneration, StringComparison.Ordinal))
                            return new List<string>();
                        Journal = candidate;
                        if (Journal.Tweaks == null) Journal.Tweaks = new List<TweakChange>(); return Restore();
                    }
                    return new List<string>();
                }
                finally { if (entered) recoveryGate.ReleaseMutex(); }
            }
        }
        public List<string> Start(Preferences prefs, IEnumerable<int> gamePids, Action startWatchdog)
        {
            var report = new List<string>();
            if (Active) return report;
            priorityAttempts.Clear();
            qosAttempts.Clear();
            gamingPolicyAttempts.Clear();
            backgroundAttempts.Clear();
            resourceAttempts.Clear(); resourceRestoreWarnings.Clear();
            prefs = PerformanceScope.ForSession(prefs);
            LastRamOptimization = new RamOptimizationResult { Requested = prefs.TrimWorkingSets, Automatic = prefs.PressureAwareRamTrim };
            if (prefs.BlockWindowsKey) store.Delete("desktop-key-guard.off"); else store.Write("desktop-key-guard.off", true);
            Journal = new BoostJournal { Generation = Guid.NewGuid().ToString("N"), StartedUtc = DateTime.UtcNow, Options = new JavaScriptSerializer().Deserialize<Preferences>(new JavaScriptSerializer().Serialize(prefs)) };
            store.Write("boost-journal.json", Journal);
            try { startWatchdog(); }
            catch { store.Delete("boost-journal.json"); Journal = null; throw; }
            if (prefs.HasPowerTweaks)
            {
                var request = new PlanRequest { Target = Guid.NewGuid().ToString(), HighPerformance = prefs.HighPerformance, UnparkCores = prefs.UnparkCores, DisableCpuIdle = prefs.DisableCpuIdle, PowerControls = new List<string>(prefs.GamingPowerTweaks) };
                TryTweak("power-session", 0, new JavaScriptSerializer().Serialize(request), report);
            }
            else if (prefs.HighPerformance)
            {
                try
                {
                    string original = system.GetPowerScheme();
                    if (!String.Equals(original, WindowsSystem.PerformanceScheme, StringComparison.OrdinalIgnoreCase))
                    {
                        Journal.OriginalPowerScheme = original; Journal.AppliedPowerScheme = WindowsSystem.PerformanceScheme;
                        store.Write("boost-journal.json", Journal); system.SetPowerScheme(Journal.AppliedPowerScheme);
                        report.Add("High performance power plan enabled.");
                    }
                    else report.Add("High performance power plan was already enabled.");
                }
                catch (Exception e) { report.Add("Power plan unchanged: " + e.Message); }
            }
            var gameIds = new HashSet<int>(gamePids);
            if (prefs.PrioritiseGame) foreach (int pid in gameIds) { priorityAttempts.Add(pid); TryPriority(pid, (int)ProcessPriorityClass.AboveNormal, report); }
            if (prefs.PreventEfficiencyThrottling) foreach (int pid in gameIds) { qosAttempts.Add(pid); TryTweak("game-qos", pid, null, report); }
            IncludeGamingPolicies(gameIds, prefs, report);
            if (prefs.PauseUpdates) TryTweak("service", 0, "wuauserv", report);
            foreach (string service in prefs.Services.Distinct(StringComparer.OrdinalIgnoreCase)) TryTweak("service", 0, service, report);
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
            report.Add("Boost session started. " + Journal.Processes.Count + " priority record(s), " + Journal.Tweaks.Count + " tweak record(s). Review the activity list for applied/skipped results.");
            foreach (string message in report) store.Log(message);
            return report;
        }
        public void IncludeGames(IEnumerable<int> pids, bool prioritise)
        {
            if (!Active) return;
            var report = new List<string>();
            var games = new HashSet<int>(pids);
            foreach (int pid in games)
            {
                if (prioritise && priorityAttempts.Add(pid)) TryPriority(pid, (int)ProcessPriorityClass.AboveNormal, report);
                if (Journal.Options != null && Journal.Options.PreventEfficiencyThrottling && qosAttempts.Add(pid)) TryTweak("game-qos", pid, null, report);
            }
            if (Journal.Options != null) IncludeGamingPolicies(games, Journal.Options, report);
            if (Journal.Options != null && (Journal.Options.TrackBackgroundApps || Journal.Options.HasBackgroundResourceTweaks)) IncludeBackgroundApps(Journal.Options, games, report);
            foreach (var message in report) store.Log(message);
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
                try
                {
                    var tracking = resourceTweaks as IBackgroundResourceRestoration;
                    bool reapply;
                    if (tracking != null) reapply = tracking.RestoreForForeground(change);
                    else { resourceTweaks.Restore(change); reapply = true; }
                    Journal.Tweaks.Remove(change); store.Write("boost-journal.json", Journal);
                    if (reapply) resourceAttempts.Remove(attempt); // Later background use can receive a fresh snapshot.
                    resourceRestoreWarnings.Remove(attempt);
                    report.Add(change.Key + " [" + change.Argument + "]: released for foreground, protected or exited app; later user edits preserved.");
                }
                catch (Exception error) { if (resourceRestoreWarnings.Add(attempt)) report.Add("Background resource restore pending for " + change.Argument + ": " + error.Message); }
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
        private TweakChange TryTweak(string key, int pid, string argument, List<string> report, long expectedStartTicks = 0)
        {
            TweakChange change = null;
            try
            {
                var platform = PlatformFor(key);
                change = platform.Prepare(key, pid, argument);
                if (change == null) { report.Add(key + ": already configured or not applicable."); return null; }
                if (expectedStartTicks != 0 && change.StartTicks != expectedStartTicks) { report.Add(key + ": process identity changed before applying; left unchanged."); return null; }
                Journal.Tweaks.Add(change); store.Write("boost-journal.json", Journal);
                platform.Apply(change); change.ApplyCompleted = true; store.Write("boost-journal.json", Journal);
                if (change.Details != null) report.AddRange(change.Details);
                if (change.NoChange) { Journal.Tweaks.Remove(change); store.Write("boost-journal.json", Journal); report.Add(key + ": no action was needed; no restore scheduled."); return null; }
                bool focusControl = key == "sticky" || key == "filter" || key == "toggle" || key == "mouse-acceleration";
                report.Add(key + (String.IsNullOrEmpty(argument) || key == "power-session" ? "" : " [" + argument + "]") + (focusControl ? ": session control ready; follows game focus." : ": applied."));
                if (key == "trim") { Journal.Tweaks.Remove(change); store.Write("boost-journal.json", Journal); }
                return change;
            }
            catch (Exception e)
            {
                if (change != null && (change.NoChange || key == "trim")) { Journal.Tweaks.Remove(change); store.Write("boost-journal.json", Journal); }
                report.Add(key + (key == "trim" ? ": trim skipped or measurement unavailable; no reversible setting changed. " : change != null && change.NoChange ? ": skipped without changes. " : ": skipped/partially applied; recovery record retained if needed. ") + e.Message);
                return null;
            }
        }
        private void TryPriority(int pid, int value, List<string> report)
        {
            try
            {
                var c = system.Inspect(pid, value);
                if (c.Original == value) return;
                if (c.Original == (int)ProcessPriorityClass.High || c.Original == (int)ProcessPriorityClass.RealTime) return;
                Journal.Processes.Add(c); store.Write("boost-journal.json", Journal); system.SetPriority(pid, value);
                report.Add(c.Name + ": priority adjusted.");
            }
            catch (Exception e) { report.Add("Process " + pid + " unchanged: " + e.Message); }
        }
        public List<string> Restore()
        {
            var report = new List<string>();
            if (!Active) return report;
            store.Write("desktop-key-guard.off", true);
            foreach (var change in Journal.Tweaks.AsEnumerable().Reverse().ToList())
            {
                try { PlatformFor(change.Key).Restore(change); Journal.Tweaks.Remove(change); store.Write("boost-journal.json", Journal); report.Add(change.Key + ": restore checked."); }
                catch (Exception e) { report.Add("Restore pending for " + change.Key + ": " + e.Message); }
            }
            foreach (var c in Journal.Processes.ToList())
            {
                try
                {
                    if (system.IsSameProcess(c) && system.GetPriority(c.Pid) == c.Applied) system.SetPriority(c.Pid, c.Original);
                    Journal.Processes.Remove(c); store.Write("boost-journal.json", Journal);
                }
                catch (Exception e) { report.Add("Restore pending for " + c.Name + ": " + e.Message); }
            }
            if (!String.IsNullOrEmpty(Journal.OriginalPowerScheme))
            {
                try
                {
                    if (String.Equals(system.GetPowerScheme(), Journal.AppliedPowerScheme, StringComparison.OrdinalIgnoreCase)) system.SetPowerScheme(Journal.OriginalPowerScheme);
                    Journal.OriginalPowerScheme = null; store.Write("boost-journal.json", Journal);
                }
                catch (Exception e) { report.Add("Power plan restore pending: " + e.Message); }
            }
            if (Journal.Processes.Count == 0 && Journal.Tweaks.Count == 0 && String.IsNullOrEmpty(Journal.OriginalPowerScheme))
            { store.Delete("boost-journal.json"); Journal = null; report.Add("Recorded session settings restored. No pending recovery."); }
            foreach (string message in report) store.Log(message);
            return report;
        }
    }
}
