using System;
using System.Collections.Generic;
using System.Linq;

namespace LawmurfTweaks
{
    public static class AutomaticPolicy
    {
        public static string ModeFor(Game game, string defaultMode)
        {
            return game != null && BoostModes.All.Any(m => m.Id == game.BoostModeOverride) ? game.BoostModeOverride : BoostModes.Normalize(defaultMode);
        }
        public static GameProfileDecision Build(Game game, string defaultMode, IEnumerable<string> keepApps)
        {
            var decision = GameProfiles.DecideForMode(game, ModeFor(game, defaultMode));
            if (game == null) return decision;
            var keep = new HashSet<string>((keepApps ?? new string[0]).Where(n => !String.IsNullOrWhiteSpace(n)), StringComparer.OrdinalIgnoreCase);
            var protectedNames = new HashSet<string>(keep, StringComparer.OrdinalIgnoreCase);
            int groups = 0;
            foreach (var app in TweakCatalog.Options.Where(t => t.Category == "Apps"))
                if (app.ProcessNames.Any(keep.Contains)) { groups++; foreach (string name in app.ProcessNames) protectedNames.Add(name); }
            decision.Options.BackgroundApps.RemoveAll(protectedNames.Contains);
            decision.Options.BackgroundResourceApps.RemoveAll(protectedNames.Contains);
            if (decision.Options.BackgroundApps.Count == 0)
            {
                decision.Options.SuspendApps = false;
                if (decision.Options.PressureAwareRamTrim) decision.Options.TrimWorkingSets = false;
            }
            if (decision.Options.BackgroundResourceApps.Count == 0)
                decision.Options.LowerBackgroundCpuPriority = decision.Options.LowerBackgroundMemoryPriority = decision.Options.BackgroundEcoQos = false;
            decision.EnabledIds = TweakCatalog.Options.Where(t => t.Read(decision.Options)).Select(t => t.Id).OrderBy(v => v, StringComparer.Ordinal).ToList();
            decision.Signature += "|keep=" + String.Join(",", protectedNames.Select(n => n.ToUpperInvariant()).OrderBy(n => n, StringComparer.Ordinal));
            if (groups > 0) decision.Reason = groups + " app group(s) kept running by your exceptions. " + decision.Reason;
            return decision;
        }
        public static List<TweakDefinition> Filter(string query, string category, Preferences selected)
        {
            string text = (query ?? "").Trim();
            return TweakCatalog.Options.Where(t => (String.IsNullOrEmpty(category) || category == "All" || (category == "Selected" ? t.Read(selected) : t.Category == category))
                && (text.Length == 0 || t.Title.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0 || t.Description.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0 || (t.ProcessNames != null && t.ProcessNames.Any(n => n.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0)))).ToList();
        }
    }
}
