using System;
using System.Collections.Generic;
using System.Linq;

namespace LawmurfTweaks
{
    public sealed class BoostModeDefinition
    {
        public string Id { get; private set; }
        public string Name { get; private set; }
        public string Description { get; private set; }
        public BoostModeDefinition(string id, string name, string description) { Id = id; Name = name; Description = description; }
        public override string ToString() { return Name; }
    }
    public static class BoostModes
    {
        public const string Ultimate = "ultimate", Performance = "performance", Open = "open";
        public static readonly List<BoostModeDefinition> All = new List<BoostModeDefinition> {
            new BoostModeDefinition(Ultimate, "Ultimate performance", "Maximum optional-app reduction: pause eligible browsers, chat, music, work and sync apps. Windows, drivers, launchers and anti-cheat keep running. Apps resume after the game."),
            new BoostModeDefinition(Performance, "Performance", "Pause optional work, browser and sync apps. Keep Discord, music, calls and graphics tools available. Apps resume after the game."),
            new BoostModeDefinition(Open, "Open", "Keep most apps open. Pause selected sync, download and desktop utilities only when their process family has no visible window. Apps resume after the game.")
        };
        private static readonly HashSet<string> UsefulApps = new HashSet<string>(new[] {
            "Discord", "Spotify", "ms-teams", "Zoom", "slack", "WhatsApp", "PhoneExperienceHost", "Telegram", "Signal"
        }, StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> BackgroundUtilities = new HashSet<string>(new[] {
            "OneDrive", "Dropbox", "GoogleDriveFS", "nextcloud", "qbittorrent", "Creative Cloud", "Rainmeter"
        }, StringComparer.OrdinalIgnoreCase);
        public static string Normalize(string id) { return All.Any(m => m.Id == id) ? id : Performance; }
        public static BoostModeDefinition Get(string id) { string selected = Normalize(id); return All.Single(m => m.Id == selected); }
        public static List<TweakDefinition> PauseTargets(string id)
        {
            id = Normalize(id);
            return TweakCatalog.Options.Where(o => o.Category == "Apps" && !WindowsSystem.IsProtectedName(o.ProcessName)
                && (id == Ultimate || (id == Performance ? !UsefulApps.Contains(o.ProcessName) : BackgroundUtilities.Contains(o.ProcessName)))).ToList();
        }
        public static GameProfileDecision Compose(GameProfileDecision decision, string id)
        {
            id = Normalize(id); var mode = Get(id);
            decision.ModeId = id; decision.ModeName = mode.Name;
            if (decision.Key == "idle") return decision;
            foreach (var target in PauseTargets(id)) target.Write(decision.Options, true);
            decision.Options.TrackBackgroundApps = true;
            decision.Options.BackgroundOnly = id == Open;
            decision.Options.BoostMode = id;
            if (id == Ultimate)
                foreach (string control in new[] { "power", "cpu-core", "game-priority", "game-qos" })
                    TweakCatalog.Options.Single(t => t.Id == control).Write(decision.Options, true);
            decision.EnabledIds = TweakCatalog.Options.Where(o => o.Read(decision.Options)).Select(o => o.Id).OrderBy(v => v, StringComparer.Ordinal).ToList();
            decision.Signature += "|mode=" + id + "|" + String.Join(",", decision.EnabledIds);
            decision.Name += " · " + mode.Name;
            decision.Reason = mode.Description + " " + decision.Reason;
            return decision;
        }
    }
}
