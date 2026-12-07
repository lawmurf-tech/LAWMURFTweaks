using System;
using System.Collections.Generic;
using System.Linq;

namespace LawmurfTweaks
{
    public sealed class ProfileTransitionResult
    {
        public bool Started { get; set; }
        public bool RestorePending { get; set; }
        public RecoveryBlock RestoreBlock { get; set; }
        public List<string> Messages { get; set; }
        public int RestoreEditsKept { get; set; }
        public ProfileTransitionResult() { Messages = new List<string>(); }
    }
    public sealed class GameProfileSession
    {
        private readonly BoostService service;
        private readonly object gate = new object();
        private BoostJournal gameQosRetryJournal;
        private TimeSpan nextGameQosRetry, gameQosRetryDelay;
        public string AppliedInstance { get; private set; }
        public GameProfileDecision AppliedProfile { get; private set; }
        public bool RestorePending { get; private set; }
        public GameProfileSession(BoostService boost, bool recovering = false)
        { service = boost; RestorePending = recovering && service.Active; }
        public List<string> Recover()
        {
            lock (gate)
            {
                try { return service.Recover(); }
                finally { RestorePending = service.Active; }
            }
        }
        public ProfileTransitionResult Apply(string instance, GameProfileDecision decision, IEnumerable<int> pids, Action watchdog, string gameName = null)
        { return Apply(instance, decision, pids.Select(pid => new GameProcessSnapshot { Pid = pid }), watchdog, gameName); }
        internal ProfileTransitionResult Apply(string instance, GameProfileDecision decision, IEnumerable<GameProcessSnapshot> games, Action watchdog, string gameName = null)
        {
            lock (gate)
            {
                if (service.Active && decision != null && !RestorePending && AppliedInstance == instance && AppliedProfile != null && AppliedProfile.Signature == decision.Signature)
                { service.IncludeGames(games, service.Journal.Options != null && service.Journal.Options.PrioritiseGame); return new ProfileTransitionResult(); }
                var result = RestoreCore(); if (result.RestorePending) return result;
                if (instance == null || decision == null) return result;
                result.Messages.AddRange(service.Start(decision.Options, games, watchdog, gameName));
                AppliedInstance = instance; AppliedProfile = decision; RestorePending = false; result.Started = true; return result;
            }
        }
        public ProfileTransitionResult StartManual(Preferences options, IEnumerable<int> pids, Action watchdog, string gameName = null)
        { return StartManual(options, pids.Select(pid => new GameProcessSnapshot { Pid = pid }), watchdog, gameName); }
        internal ProfileTransitionResult StartManual(Preferences options, IEnumerable<GameProcessSnapshot> games, Action watchdog, string gameName = null)
        {
            lock (gate)
            {
                var result = RestoreCore(); if (result.RestorePending) return result;
                result.Messages.AddRange(service.Start(options, games, watchdog, gameName)); AppliedInstance = "manual"; AppliedProfile = null; result.Started = true; return result;
            }
        }
        public ProfileTransitionResult Restore() { lock (gate) return RestoreCore(); }
        public bool StopTracking(string id) { return TryStopTracking(id) == StopTrackingResult.Stopped; }
        public StopTrackingResult TryStopTracking(string id)
        {
            lock (gate)
            {
                try { return service.TryStopTracking(id); }
                finally
                {
                    RestorePending = service.Active;
                    if (!service.Active) { AppliedInstance = null; AppliedProfile = null; }
                }
            }
        }
        public ProfileTransitionResult RestoreChanges(string selectedId, Action<string, bool> progress)
        { lock (gate) return RestoreCore(selectedId, progress); }
        internal bool HasPendingGameQosRestore
        {
            get
            {
                return RestorePending && service.RecoveryItems.Any(item => item.Key == "game-qos" &&
                    (item.State == RecoveryState.PendingRestore || item.State == RecoveryState.RetryAvailable));
            }
        }
        // The app's existing monitor calls this with monotonic elapsed time.
        // A transient process-query failure gets a quick retry, then backs off.
        internal bool ShouldRetryGameQosRestore(TimeSpan elapsed)
        {
            var journal = HasPendingGameQosRestore ? service.Journal : null;
            if (journal == null) { gameQosRetryJournal = null; return false; }
            if (journal != gameQosRetryJournal)
            {
                gameQosRetryJournal = journal;
                gameQosRetryDelay = TimeSpan.FromSeconds(2);
                nextGameQosRetry = elapsed + gameQosRetryDelay;
                return false;
            }
            if (elapsed < nextGameQosRetry) return false;
            gameQosRetryDelay = TimeSpan.FromSeconds(Math.Min(30, gameQosRetryDelay.TotalSeconds * 2));
            nextGameQosRetry = elapsed + gameQosRetryDelay;
            return true;
        }
        public void Include(IEnumerable<int> pids)
        { Include(pids.Select(pid => new GameProcessSnapshot { Pid = pid })); }
        internal void Include(IEnumerable<GameProcessSnapshot> games) { lock (gate) if (service.Active && !RestorePending) service.IncludeGames(games, service.Journal.Options != null && service.Journal.Options.PrioritiseGame); }
        public void ReconcileResources(IEnumerable<int> pids) { lock (gate) if (service.Active && !RestorePending) service.ReconcileResources(pids); }
        public T ReadJournal<T>(Func<BoostJournal, T> read)
        { if (read == null) throw new ArgumentNullException("read"); lock (gate) return read(service.Journal); }
        public void SetGameForeground(bool foreground) { SetGameForeground(() => foreground); }
        public void SetGameForeground(Func<bool> foreground)
        {
            if (foreground == null) throw new ArgumentNullException("foreground");
            lock (gate) service.SetGameForeground(!RestorePending && foreground());
        }
        private ProfileTransitionResult RestoreCore(string selectedId = null, Action<string, bool> progress = null)
        {
            var result = new ProfileTransitionResult();
            try
            {
                if (service.Active)
                {
                    var before = service.RecoverySnapshot();
                    int previousKept = RecoveryCopy.EditsKept(before);
                    RecoveryBlock blocker;
                    result.Messages.AddRange(service.RestoreChanges(selectedId, progress, out blocker));
                    result.RestoreBlock = blocker;
                    result.RestoreEditsKept = Math.Max(0, RecoveryCopy.EditsKept(service.RecoverySnapshot()) - previousKept);
                }
            }
            finally
            {
                RestorePending = service.Active;
                if (!service.Active) { AppliedInstance = null; AppliedProfile = null; }
            }
            result.RestorePending = RestorePending;
            return result;
        }
    }
}
