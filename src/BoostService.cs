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
        private readonly HashSet<string> backgroundAttempts = new HashSet<string>();
        private readonly HashSet<int> priorityAttempts = new HashSet<int>();
        private readonly HashSet<int> qosAttempts = new HashSet<int>();
        public BoostJournal Journal { get; private set; }
        public bool Active { get { return Journal != null; } }
        public BoostService(Storage storage, IBoostSystem platform, ITweakPlatform advanced = null, IBackgroundProcessSource backgroundSource = null)
        { store = storage; system = platform; tweaks = advanced ?? new WindowsTweaks(); backgrounds = backgroundSource ?? new WindowsBackgroundProcessSource(); }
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
            backgroundAttempts.Clear();
            prefs.Normalize();
            if (prefs.BlockWindowsKey) store.Delete("desktop-key-guard.off"); else store.Write("desktop-key-guard.off", true);
            Journal = new BoostJournal { Generation = Guid.NewGuid().ToString("N"), StartedUtc = DateTime.UtcNow, Options = new JavaScriptSerializer().Deserialize<Preferences>(new JavaScriptSerializer().Serialize(prefs)) };
            store.Write("boost-journal.json", Journal);
            try { startWatchdog(); }
            catch { store.Delete("boost-journal.json"); Journal = null; throw; }
            if (prefs.HasPowerTweaks)
            {
                var request = new PlanRequest { Target = Guid.NewGuid().ToString(), HighPerformance = prefs.HighPerformance, UnparkCores = prefs.UnparkCores, DisableCpuIdle = prefs.DisableCpuIdle };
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
            if (prefs.PauseUpdates) TryTweak("service", 0, "wuauserv", report);
            foreach (string service in prefs.Services.Distinct(StringComparer.OrdinalIgnoreCase)) TryTweak("service", 0, service, report);
            IncludeBackgroundApps(prefs, gameIds, report);
            if (prefs.SuspendExplorer) TryTweak("explorer", 0, null, report);
            if (prefs.DisableStickyKeys) TryTweak("sticky", 0, null, report);
            if (prefs.DisableFilterShortcut) TryTweak("filter", 0, null, report);
            if (prefs.DisableToggleShortcut) TryTweak("toggle", 0, null, report);
            if (prefs.DisableMouseAcceleration) TryTweak("mouse-acceleration", 0, null, report);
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
            if (Journal.Options != null && Journal.Options.TrackBackgroundApps) IncludeBackgroundApps(Journal.Options, games, report);
            foreach (var message in report) store.Log(message);
        }
        private void IncludeBackgroundApps(Preferences options, IEnumerable<int> games, List<string> report)
        {
            if ((!options.SuspendApps && !options.TrimWorkingSets) || options.BackgroundApps.Count == 0) return;
            try
            {
                var targets = BackgroundAppPolicy.Select(backgrounds.Capture(options.BackgroundApps), options, games);
                foreach (var target in targets)
                {
                    string identity = target.Pid + "@" + target.StartTicks;
                    if (options.TrimWorkingSets && backgroundAttempts.Add("trim:" + identity)) TryTweak("trim", target.Pid, target.Name, report, target.StartTicks);
                    if (options.SuspendApps && backgroundAttempts.Add("suspend:" + identity)) TryTweak("suspend", target.Pid, target.Name, report, target.StartTicks);
                }
            }
            catch (Exception error) { report.Add("Background app scan skipped: " + error.Message); }
        }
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
        private void TryTweak(string key, int pid, string argument, List<string> report, long expectedStartTicks = 0)
        {
            TweakChange change = null;
            try
            {
                change = tweaks.Prepare(key, pid, argument);
                if (change == null) { report.Add(key + ": already configured or not applicable."); return; }
                if (expectedStartTicks != 0 && change.StartTicks != expectedStartTicks) { report.Add(key + ": process identity changed before applying; left unchanged."); return; }
                Journal.Tweaks.Add(change); store.Write("boost-journal.json", Journal);
                tweaks.Apply(change); change.ApplyCompleted = true; store.Write("boost-journal.json", Journal);
                if (change.NoChange) { Journal.Tweaks.Remove(change); store.Write("boost-journal.json", Journal); report.Add(key + ": no action was needed; no restore scheduled."); return; }
                bool focusControl = key == "sticky" || key == "filter" || key == "toggle" || key == "mouse-acceleration";
                report.Add(key + (String.IsNullOrEmpty(argument) || key == "power-session" ? "" : " [" + argument + "]") + (focusControl ? ": session control ready; follows game focus." : ": applied."));
                if (key == "trim") { Journal.Tweaks.Remove(change); store.Write("boost-journal.json", Journal); }
            }
            catch (Exception e)
            {
                if (change != null && change.NoChange) { Journal.Tweaks.Remove(change); store.Write("boost-journal.json", Journal); }
                report.Add(key + (change != null && change.NoChange ? ": skipped without changes. " : ": skipped/partially applied; recovery record retained if needed. ") + e.Message);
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
                try { tweaks.Restore(change); Journal.Tweaks.Remove(change); store.Write("boost-journal.json", Journal); report.Add(change.Key + ": restore checked."); }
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
