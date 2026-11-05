using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LawmurfTweaks
{
    public sealed class GameProfileDecision
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public string Reason { get; set; }
        public string Signature { get; set; }
        public string ModeId { get; set; }
        public string ModeName { get; set; }
        public Preferences Options { get; set; }
        public List<string> EnabledIds { get; set; }
    }

    // Deliberately local, deterministic presets. These are preferences for named
    // games, not FPS predictions or claims about a particular machine's hardware.
    public static class GameProfiles
    {
        private sealed class KnownGame
        {
            public string Id, Title, Tier;
            public string[] Executables, Titles;
            public KnownGame(string id, string title, string tier, string[] executables, params string[] titles)
            { Id = id; Title = title; Tier = tier; Executables = executables; Titles = new[] { title }.Concat(titles).ToArray(); }
        }

        private static readonly List<KnownGame> Known = new List<KnownGame> {
            new KnownGame("fortnite", "Fortnite", "competitive", new[] { "FortniteClient-Win64-Shipping" }),
            new KnownGame("valorant", "Valorant", "competitive", new[] { "VALORANT-Win64-Shipping" }),
            new KnownGame("counter-strike-2", "Counter-Strike 2", "competitive", new[] { "cs2" }, "CS2"),
            new KnownGame("apex-legends", "Apex Legends", "competitive", new[] { "r5apex", "r5apex_dx12" }),
            new KnownGame("pubg", "PUBG: BATTLEGROUNDS", "competitive", new[] { "TslGame" }, "PUBG", "PlayerUnknown's Battlegrounds"),
            new KnownGame("overwatch", "Overwatch 2", "competitive", new[] { "Overwatch" }, "Overwatch"),
            new KnownGame("call-of-duty", "Call of Duty", "competitive", new[] { "cod", "ModernWarfare", "BlackOpsColdWar" }, "Call of Duty HQ", "Call of Duty: Warzone", "Warzone"),
            new KnownGame("rainbow-six-siege", "Tom Clancy's Rainbow Six Siege", "competitive", new[] { "RainbowSix", "RainbowSix_Vulkan", "RainbowSix_DX11", "RainbowSix_DX12" }, "Rainbow Six Siege", "Rainbow Six Siege X"),

            new KnownGame("stardew-valley", "Stardew Valley", "light", new[] { "Stardew Valley" }),
            new KnownGame("terraria", "Terraria", "light", new[] { "Terraria" }),
            new KnownGame("balatro", "Balatro", "light", new[] { "Balatro" }),
            new KnownGame("celeste", "Celeste", "light", new[] { "Celeste" }),
            new KnownGame("among-us", "Among Us", "light", new[] { "Among Us" }),

            new KnownGame("cyberpunk-2077", "Cyberpunk 2077", "general", new[] { "Cyberpunk2077" }),
            new KnownGame("elden-ring", "Elden Ring", "general", new[] { "eldenring" }),
            new KnownGame("baldurs-gate-3", "Baldur's Gate 3", "general", new[] { "bg3", "bg3_dx11" }),
            new KnownGame("red-dead-redemption-2", "Red Dead Redemption 2", "general", new[] { "RDR2" }),
            new KnownGame("grand-theft-auto-v", "Grand Theft Auto V", "general", new[] { "GTA5", "GTA5_Enhanced", "GTA5_Legacy" }, "Grand Theft Auto V Enhanced", "Grand Theft Auto V Legacy", "GTA V"),
            new KnownGame("flight-simulator", "Microsoft Flight Simulator", "simulation", new[] { "FlightSimulator" }),
            new KnownGame("flight-simulator-2024", "Microsoft Flight Simulator 2024", "simulation", new[] { "FlightSimulator2024" }),
            new KnownGame("cities-skylines", "Cities: Skylines", "simulation", new[] { "Cities" }),
            new KnownGame("cities-skylines-2", "Cities: Skylines II", "simulation", new[] { "Cities2" }, "Cities Skylines 2"),
            new KnownGame("civilization-vi", "Sid Meier's Civilization VI", "simulation", new[] { "CivilizationVI", "CivilizationVI_DX12" }, "Civilization VI"),
            new KnownGame("assetto-corsa", "Assetto Corsa", "simulation", new[] { "acs", "acs_x86" })
        };

        public static int SupportedGameCount { get { return Known.Count; } }
        public static int SupportedExecutableCount { get { return Known.SelectMany(g => g.Executables).Distinct(StringComparer.OrdinalIgnoreCase).Count(); } }
        public static IEnumerable<string> ExecutableNames { get { return Known.SelectMany(g => g.Executables).Distinct(StringComparer.OrdinalIgnoreCase); } }

        public static Game RecogniseExecutable(string executablePath)
        {
            var known = MatchExecutable(executablePath);
            return known == null ? null : new Game {
                Id = "auto-" + known.Id,
                Name = known.Title,
                Platform = "Detected game",
                Executable = executablePath
            };
        }

        public static GameProfileDecision Decide(Game game)
        {
            if (game == null)
                return Build("idle", "Waiting for a game", "Open a recognised or tracked game to choose its profile.", false, false, false);

            var known = MatchExecutable(game.Executable);
            if (known == null && !String.IsNullOrWhiteSpace(game.Name))
            {
                string title = NormaliseTitle(game.Name);
                known = Known.FirstOrDefault(g => g.Titles.Any(t => NormaliseTitle(t) == title));
            }

            if (known != null && known.Tier == "competitive")
                return Build("competitive", "Competitive", "Title preset: gaming power, shortcut guards, game CPU priority/unparking, HighQoS and active search-indexing and diagnostic collection pauses. Protected processes and unavailable services may be skipped.", true, true, true, "WSearch", "DiagTrack");
            if (known != null && known.Tier == "simulation")
                return Build("simulation", "Simulation / strategy", "Title preset: gaming power, shortcut guards, game CPU priority/unparking, HighQoS and search/diagnostic pauses. Protected processes and unavailable services may be skipped.", true, true, true, "WSearch", "DiagTrack");
            if (known != null && known.Tier == "light")
                return Build("light", "Light touch", "Title preset: keep the current power plan, protect Windows/accessibility shortcuts and pause optional diagnostic collection. Enabled accessibility features are preserved; the service may be skipped.", false, true, false, "DiagTrack");
            return Build("general", "General", "Title preset: gaming power, Windows/accessibility shortcut guards and search/diagnostic pauses. Enabled accessibility features are preserved; services may be skipped.", true, true, false, "WSearch", "DiagTrack");
        }

        public static GameProfileDecision DecideForMode(Game game, string mode)
        { return BoostModes.Compose(Decide(game), mode); }
        public static Preferences ForNoGame()
        { return CreateOptions(false, false, false); }

        private static GameProfileDecision Build(string key, string name, string reason, bool power, bool windowsKey, bool cpuCore, params string[] services)
        {
            var options = CreateOptions(power, windowsKey, cpuCore, services);
            var enabled = TweakCatalog.Options.Where(o => o.Read(options)).Select(o => o.Id).OrderBy(id => id, StringComparer.Ordinal).ToList();
            return new GameProfileDecision {
                Key = key,
                Name = name,
                Reason = reason,
                Options = options,
                EnabledIds = enabled,
                Signature = key + "|" + String.Join(",", enabled) + "|priority=" + (options.PrioritiseGame ? "1" : "0")
            };
        }

        private static Preferences CreateOptions(bool power, bool windowsKey, bool cpuCore, params string[] services)
        {
            var options = new Preferences();
            // Reset through the same catalogue used by the UI, including every
            // optional app/service target, before selecting this profile's set.
            foreach (var option in TweakCatalog.Options) option.Write(options, false);
            options.AutoBoost = true;
            TweakCatalog.Options.Single(o => o.Id == "power").Write(options, power);
            TweakCatalog.Options.Single(o => o.Id == "windows-key").Write(options, windowsKey);
            foreach (string input in new[] { "sticky", "filter", "toggle" })
                TweakCatalog.Options.Single(o => o.Id == input).Write(options, windowsKey);
            TweakCatalog.Options.Single(o => o.Id == "cpu-core").Write(options, cpuCore);
            TweakCatalog.Options.Single(o => o.Id == "game-priority").Write(options, cpuCore);
            TweakCatalog.Options.Single(o => o.Id == "game-qos").Write(options, cpuCore);
            foreach (string service in services)
                TweakCatalog.Options.Single(o => String.Equals(o.ServiceName, service, StringComparison.OrdinalIgnoreCase)).Write(options, true);
            return options;
        }

        private static KnownGame MatchExecutable(string executablePath)
        {
            if (String.IsNullOrWhiteSpace(executablePath)) return null;
            try
            {
                if (!String.Equals(Path.GetExtension(executablePath), ".exe", StringComparison.OrdinalIgnoreCase)) return null;
                string stem = Path.GetFileNameWithoutExtension(executablePath);
                return Known.FirstOrDefault(g => g.Executables.Contains(stem, StringComparer.OrdinalIgnoreCase));
            }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
        }

        private static string NormaliseTitle(string value)
        { return new String(value.Where(Char.IsLetterOrDigit).Select(Char.ToLowerInvariant).ToArray()); }
    }
}
