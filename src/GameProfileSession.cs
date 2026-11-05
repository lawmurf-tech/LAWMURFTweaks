using System;
using System.Collections.Generic;

namespace LawmurfTweaks
{
    public sealed class ProfileTransitionResult
    {
        public bool Started { get; set; }
        public bool RestorePending { get; set; }
        public List<string> Messages { get; set; }
        public ProfileTransitionResult() { Messages = new List<string>(); }
    }
    public sealed class GameProfileSession
    {
        private readonly BoostService service;
        private readonly object gate = new object();
        public string AppliedInstance { get; private set; }
        public GameProfileDecision AppliedProfile { get; private set; }
        public bool RestorePending { get; private set; }
        public GameProfileSession(BoostService boost) { service = boost; }
        public ProfileTransitionResult Apply(string instance, GameProfileDecision decision, IEnumerable<int> pids, Action watchdog)
        {
            lock (gate)
            {
                if (service.Active && decision != null && !RestorePending && AppliedInstance == instance && AppliedProfile != null && AppliedProfile.Signature == decision.Signature)
                { service.IncludeGames(pids, service.Journal.Options != null && service.Journal.Options.PrioritiseGame); return new ProfileTransitionResult(); }
                var result = RestoreCore(); if (result.RestorePending) return result;
                if (instance == null || decision == null) return result;
                result.Messages.AddRange(service.Start(decision.Options, pids, watchdog));
                AppliedInstance = instance; AppliedProfile = decision; RestorePending = false; result.Started = true; return result;
            }
        }
        public ProfileTransitionResult StartManual(Preferences options, IEnumerable<int> pids, Action watchdog)
        {
            lock (gate)
            {
                var result = RestoreCore(); if (result.RestorePending) return result;
                result.Messages.AddRange(service.Start(options, pids, watchdog)); AppliedInstance = "manual"; AppliedProfile = null; result.Started = true; return result;
            }
        }
        public ProfileTransitionResult Restore() { lock (gate) return RestoreCore(); }
        public void Include(IEnumerable<int> pids) { lock (gate) if (service.Active && !RestorePending) service.IncludeGames(pids, service.Journal.Options != null && service.Journal.Options.PrioritiseGame); }
        public void ReconcileResources(IEnumerable<int> pids) { lock (gate) if (service.Active && !RestorePending) service.ReconcileResources(pids); }
        public T ReadJournal<T>(Func<BoostJournal, T> read)
        { if (read == null) throw new ArgumentNullException("read"); lock (gate) return read(service.Journal); }
        public void SetGameForeground(bool foreground) { SetGameForeground(() => foreground); }
        public void SetGameForeground(Func<bool> foreground)
        {
            if (foreground == null) throw new ArgumentNullException("foreground");
            lock (gate) service.SetGameForeground(!RestorePending && foreground());
        }
        private ProfileTransitionResult RestoreCore()
        {
            var result = new ProfileTransitionResult(); if (service.Active) result.Messages.AddRange(service.Restore());
            RestorePending = service.Active; result.RestorePending = RestorePending;
            if (!service.Active) { AppliedInstance = null; AppliedProfile = null; }
            return result;
        }
    }
}
