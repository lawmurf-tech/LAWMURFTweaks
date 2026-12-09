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
            new BoostModeDefinition(Ultimate, "Ultimate performance", "Reduce the widest reviewed set of background apps, including chat/music. Request game power, core, priority and QoS controls. Eligible apps that stay running receive lower CPU/memory priority and EcoQoS; foreground apps stay protected. At 80% RAM use, trim successfully paused apps once. With Administrator, also pause Windows Search, diagnostics, Windows Update, Delivery Optimization, BITS and app updaters until the game ends."),
            new BoostModeDefinition(Performance, "Performance", "Reduce optional browser, work, search and sync activity. Request game priority and HighQoS for every title; keep communication, music and graphics tools available. Eligible apps that stay running receive lower CPU/memory priority and EcoQoS. At 80% RAM use, trim successfully paused apps once. With Administrator, also pause Windows Search indexing and diagnostics until the game ends."),
            new BoostModeDefinition(Open, "Open", "Keep visible apps running. Unfocused work/browser apps receive lower CPU/memory priority and EcoQoS, restored when focused. Pause selected sync, download and search utilities only when their family has no visible window. Communication and music stay available.")
        };
        private static readonly HashSet<string> UsefulApps = new HashSet<string>(new[] {
            "Discord", "Spotify", "ms-teams", "Zoom", "slack", "WhatsApp", "PhoneExperienceHost", "Telegram", "Signal"
        }, StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> BackgroundUtilities = new HashSet<string>(new[] {
            "OneDrive", "Dropbox", "GoogleDriveFS", "nextcloud", "qbittorrent", "Creative Cloud", "Rainmeter", "Everything", "MEGAsync", "iCloudDrive"
        }, StringComparer.OrdinalIgnoreCase);
        public static string Normalize(string id) { return All.Any(m => m.Id == id) ? id : Performance; }
        public static BoostModeDefinition Get(string id) { string selected = Normalize(id); return All.Single(m => m.Id == selected); }
        public static List<TweakDefinition> PauseTargets(string id)
        {
            id = Normalize(id);
            return TweakCatalog.Options.Where(o => o.Category == "Apps" && !WindowsSystem.IsProtectedName(o.ProcessName)
                && (id == Ultimate || (id == Performance ? !UsefulApps.Contains(o.ProcessName) : BackgroundUtilities.Contains(o.ProcessName)))).ToList();
        }
        public static List<TweakDefinition> ResourceTargets(string id)
        {
            // Separate target lists allow soft controls to fall back when an app
            // cannot be paused. BoostService omits identities it actually paused.
            return PauseTargets(Normalize(id) == Open ? Performance : id);
        }
        // Windows services each mode pauses by default (Administrator required). Ultimate also pauses Windows Update.
        public static IList<string> ServicesFor(string id)
        {
            id = Normalize(id);
            if (id == Open) return new string[0];
            var services = new List<string> { "WSearch", "DiagTrack" };
            if (id == Ultimate) services.AddRange(new[] { "DoSvc", "BITS", "updater-edge", "updater-google", "updater-mozilla", "updater-adobe" });
            return services;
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
            decision.Options.LowerBackgroundCpuPriority = true;
            decision.Options.LowerBackgroundMemoryPriority = true;
            decision.Options.BackgroundEcoQos = true;
            decision.Options.BackgroundResourceApps = ResourceTargets(id).SelectMany(t => t.ProcessNames).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            decision.Options.TrimWorkingSets = id != Open;
            decision.Options.PressureAwareRamTrim = id != Open;
            WindowsSettingsCatalog.ApplyDefaults(decision.Options, id);
            if (id != Open)
                foreach (string control in new[] { "game-priority", "game-qos" })
                    TweakCatalog.Options.Single(t => t.Id == control).Write(decision.Options, true);
            if (id == Ultimate)
                foreach (string control in new[] { "power", "cpu-core" })
                    TweakCatalog.Options.Single(t => t.Id == control).Write(decision.Options, true);
            // Services follow the mode, not the game's tier: Open keeps the tier's choice.
            foreach (string service in ServicesFor(id))
                TweakCatalog.Options.Single(t => t.Id == "service-" + service).Write(decision.Options, true);
            if (id == Ultimate) decision.Options.PauseUpdates = true;
            decision.EnabledIds = TweakCatalog.Options.Where(o => o.Read(decision.Options)).Select(o => o.Id).OrderBy(v => v, StringComparer.Ordinal).ToList();
            decision.Signature += "|mode=" + id + "|" + String.Join(",", decision.EnabledIds);
            decision.Name += " · " + mode.Name;
            decision.Reason = mode.Description + " " + decision.Reason;
            return decision;
        }
    }
}
