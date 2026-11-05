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
        public static GameProfileDecision Build(Game game, string defaultMode, IEnumerable<string> keepApps, IDictionary<string, ModeCustomization> customizations = null)
        {
            string mode = ModeFor(game, defaultMode);
            var decision = GameProfiles.DecideForMode(game, mode);
            if (game == null) return decision;
            ModeCustomization customization;
            if (customizations != null && customizations.TryGetValue(mode, out customization) && customization != null)
            {
                // A saved explicit choice takes precedence over the title/mode baseline.
                // Unknown IDs remain harmless when loading older or newer settings.
                var enabled = new HashSet<string>(customization.EnabledIds ?? new List<string>(), StringComparer.Ordinal);
                var disabled = new HashSet<string>(customization.DisabledIds ?? new List<string>(), StringComparer.Ordinal);
                foreach (var option in TweakCatalog.Options)
                    if (enabled.Contains(option.Id)) option.Write(decision.Options, true);
                foreach (var option in TweakCatalog.Options)
                    if (disabled.Contains(option.Id)) option.Write(decision.Options, false);
                foreach (string name in customization.BackgroundApps ?? new List<string>())
                    if (IsCustomAppName(name) && !WindowsSystem.IsProtectedName(name) && !decision.Options.BackgroundApps.Contains(name, StringComparer.OrdinalIgnoreCase))
                    { decision.Options.BackgroundApps.Add(name); decision.Options.SuspendApps = true; }
            }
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
            decision.Signature += "|custom=" + String.Join(",", decision.EnabledIds) + "|apps=" + String.Join(",", decision.Options.BackgroundApps.Select(n => n.ToUpperInvariant()).Distinct().OrderBy(n => n, StringComparer.Ordinal));
            decision.Signature += "|keep=" + String.Join(",", protectedNames.Select(n => n.ToUpperInvariant()).OrderBy(n => n, StringComparer.Ordinal));
            if (groups > 0) decision.Reason = groups + " app group(s) kept running by your exceptions. " + decision.Reason;
            return decision;
        }
        private static bool IsCustomAppName(string name)
        { return !String.IsNullOrWhiteSpace(name) && name.IndexOfAny(new[] { '\\', '/', ':', '\0' }) < 0 && !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase); }
        public static List<TweakDefinition> Filter(string query, string category, Preferences selected)
        {
            string text = (query ?? "").Trim();
            return TweakCatalog.Options.Where(t => (String.IsNullOrEmpty(category) || category == "All" || (category == "Selected" ? t.Read(selected) : t.Category == category))
                && (text.Length == 0 || t.Title.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0 || t.Description.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0 || (t.ProcessNames != null && t.ProcessNames.Any(n => n.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0)))).ToList();
        }
    }
}
