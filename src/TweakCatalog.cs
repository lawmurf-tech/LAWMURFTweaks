using System;
using System.Collections.Generic;
using System.Linq;

namespace LawmurfTweaks
{
    public sealed class TweakDefinition
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public string Category { get; set; }
        public string PerformanceReason { get; set; }
        public string SourceUrl { get; set; }
        public bool Recommended { get; set; }
        public bool Irreversible { get; set; }
        public string ServiceName { get; set; }
        public string ProcessName { get; set; }
        public string[] ProcessNames { get; set; }
        internal Func<Preferences, bool> GetValue;
        internal Action<Preferences, bool> SetValue;
        public bool Read(Preferences preferences) { preferences.Normalize(); return GetValue(preferences); }
        public void Write(Preferences preferences, bool value) { preferences.Normalize(); SetValue(preferences, value); }
    }
    public static class TweakCatalog
    {
        public static readonly List<TweakDefinition> Options = Create();
        private static readonly Lazy<HashSet<string>> KnownProcessNames = new Lazy<HashSet<string>>(() => new HashSet<string>(Options.Where(t => t.ProcessNames != null).SelectMany(t => t.ProcessNames), StringComparer.OrdinalIgnoreCase));
        // Selected controls that only work when the app runs as Administrator (Windows services and update pausing).
        public static List<TweakDefinition> AdministratorOptions(Preferences selected)
        {
            if (selected == null) return new List<TweakDefinition>();
            return Options.Where(o => (!String.IsNullOrEmpty(o.ServiceName) || o.Id == "updates") && o.Read(selected)).ToList();
        }
        public static Preferences ApplyRecommended(Preferences previous)
        {
            var result = new Preferences { AutoBoost = previous.AutoBoost };
            foreach (var option in Options) option.Write(result, option.Recommended);
            return result;
        }
        public static bool IsKnownApp(string processName)
        { return !String.IsNullOrEmpty(processName) && KnownProcessNames.Value.Contains(processName); }
        private static List<TweakDefinition> Create()
        {
            var list = new List<TweakDefinition>();
            list.Add(Game("power", "Gaming power plan", "Uses High performance while boosted and keeps an active High or Ultimate Performance plan. With session power controls, it instead requests 100% minimum and maximum CPU performance on AC in a copy of your plan. Uses more power. The original plan is restored after the boost.", p => p.HighPerformance, (p, v) => p.HighPerformance = v, true));
            list.Add(Game("windows-key", "Disable Windows key", "Block both Windows keys while a tracked game is in the foreground. Restores with the boost; Ctrl+Alt+F12 still works.", p => p.BlockWindowsKey, (p, v) => p.BlockWindowsKey = v, true));
            list.Add(Game("cpu-core", "Enable CPU Core", "Keep cores unparked on AC power in a temporary session plan. Game process priority is controlled separately. Uses more power; restores your original plan.", p => p.UnparkCores, (p, v) => p.UnparkCores = v));
            list.Add(Game("game-priority", "Prioritise game CPU", "Set tracked game processes to Above normal CPU scheduling priority, independently of core unparking. Higher existing priorities are preserved. Restores the original priority for the same process.", p => p.PrioritiseGame, (p, v) => p.PrioritiseGame = v));
            list.Add(Game("game-qos", "Prevent game efficiency throttling", "Request Windows HighQoS for tracked game processes during the session. Keeps other power-throttling flags intact and restores the saved state. Foreground games often already use HighQoS; no FPS gain is promised. Unsupported or protected processes are skipped.", p => p.PreventEfficiencyThrottling, (p, v) => p.PreventEfficiencyThrottling = v));
            list.Add(Game("game-memory", "Restore normal game memory priority", "Raise a tracked game's below-normal memory-page priority to Windows Normal (5). This lets Windows prefer its pages over low-priority background pages under memory pressure. Existing normal priority is unchanged; no memory is reserved. Restores for the same process instance.", p => p.NormalGameMemoryPriority, (p, v) => p.NormalGameMemoryPriority = v));
            list.Add(Game("game-timer", "Honour game timer requests", "On Windows 11, stop ignoring timer-resolution requests already made by the tracked game. Does not request a new resolution or change a system-wide timer. Useful only if Windows had suppressed the game's own request; more wake-ups can use more power. Restores the owned flag.", p => p.HonorGameTimerResolution, (p, v) => p.HonorGameTimerResolution = v));
            list.Add(Game("cpu-idle", "Disable CPU Sleep Mode", "Disable CPU idle states in a copied session plan on AC power. Higher heat/power use; CPU readings may appear near 100%.", p => p.DisableCpuIdle, (p, v) => p.DisableCpuIdle = v));
            list.Add(Game("updates", "Pause automatic updates", "Temporarily stop idle Windows Update. Administrator required; detected servicing and pending restarts are skipped.", p => p.PauseUpdates, (p, v) => p.PauseUpdates = v));
            list.Add(Game("ram", "Clean background-app RAM", "Trim eligible selected apps once and report measured working-set reduction. Automatic modes require at least 80% RAM use and successfully paused apps. Pages reload later; this can cause stutter.", p => p.TrimWorkingSets, (p, v) => p.TrimWorkingSets = v));
            list.Add(Game("sticky", "Block Sticky Keys shortcut", "Prevent the five-Shift activation prompt while a tracked game is focused. Enabled accessibility features are preserved. Restores on focus loss or session end.", p => p.DisableStickyKeys, (p, v) => p.DisableStickyKeys = v, true));
            list.Add(Game("filter", "Block Filter Keys shortcut", "Prevent the held-right-Shift activation prompt while a tracked game is focused. Does not turn off Filter Keys if you use it. Restores on focus loss or session end.", p => p.DisableFilterShortcut, (p, v) => p.DisableFilterShortcut = v, true));
            list.Add(Game("toggle", "Block Toggle Keys shortcut", "Prevent the held-Num-Lock activation prompt while a tracked game is focused. Does not turn off Toggle Keys if you use it. Restores on focus loss or session end.", p => p.DisableToggleShortcut, (p, v) => p.DisableToggleShortcut = v, true));
            list.Add(Game("mouse-acceleration", "Disable pointer acceleration", "Optional aiming preference, not an FPS boost. Temporarily disable Windows mouse acceleration while a tracked game is focused; keep pointer speed unchanged. Games using raw input bypass this setting. Restores afterwards.", p => p.DisableMouseAcceleration, (p, v) => p.DisableMouseAcceleration = v));
            list.Add(Game("background-cpu", "Lower background CPU priority", "Keep eligible work/browser apps running at Below normal CPU priority while they are unfocused. Existing lower priorities stay lower. Foreground/game/protected apps are excluded; original values restore on focus or session end. Manual selection uses the reviewed work/browser target list.", p => p.LowerBackgroundCpuPriority, (p, v) => { p.LowerBackgroundCpuPriority = v; EnsureResourceTargets(p, v); }));
            list.Add(Game("background-memory", "Lower background memory priority", "Give unused pages of eligible unfocused work/browser apps low memory priority so Windows can prefer game pages under pressure. Does not empty working sets or allocate RAM. Original priority restores on focus or session end.", p => p.LowerBackgroundMemoryPriority, (p, v) => { p.LowerBackgroundMemoryPriority = v; EnsureResourceTargets(p, v); }));
            list.Add(Game("background-eco", "Background app EcoQoS", "Request energy-efficient scheduling for eligible unfocused work/browser apps. They remain running but background work can take longer. Windows 11 uses EcoQoS; support depends on Windows. Preserves unrelated flags and restores on focus or session end.", p => p.BackgroundEcoQos, (p, v) => { p.BackgroundEcoQos = v; EnsureResourceTargets(p, v); }));

            AddApp(list, "chrome", "Google Chrome", "Browser tabs, audio and background work pause.");
            AddApp(list, "msedge", "Microsoft Edge", "Browser tabs, audio and background work pause; shared WebView processes are excluded.");
            AddApp(list, "firefox", "Mozilla Firefox", "Browser tabs, audio and background work pause.");
            AddApp(list, "brave", "Brave", "Browser tabs, audio and background work pause.");
            AddApp(list, "opera", "Opera / Opera GX", "Browser tabs, audio and background work pause.");
            AddApp(list, "Spotify", "Spotify", "Music and playback controls pause. Leave unchecked if listening while gaming.");
            AddApp(list, "Discord", "Discord", "Voice, video, messages and screen sharing pause. Leave unchecked if using Discord in-game.");
            AddApp(list, "ms-teams", "Microsoft Teams", "Calls, meetings and messages pause. Applies to the current ms-teams client.");
            AddApp(list, "Zoom", "Zoom", "Calls, meetings and screen sharing pause.");
            AddApp(list, "slack", "Slack", "Messages, notifications and huddles pause.");
            AddApp(list, "WhatsApp", "WhatsApp", "Messages, voice and video calls pause.");
            AddApp(list, "OneDrive", "OneDrive", "File syncing pauses until restore. Do not select while relying on an active upload.");
            AddApp(list, "Dropbox", "Dropbox", "File syncing pauses until restore. Do not select while relying on an active upload.");
            AddApp(list, "Creative Cloud", "Adobe Creative Cloud", "The desktop client pauses; separately named Adobe update/helper processes may continue.");
            AddApp(list, "PhoneExperienceHost", "Phone Link", "Phone messages, notifications, screen mirroring and calls pause.");
            AddApp(list, "Notion", "Notion", "Editing and syncing pause. Unsaved work stays in the suspended app until restore.");
            AddApp(list, "Code", "Visual Studio Code", "Editing, integrated terminals and extensions pause. Save your work first; leave unchecked while using the editor.");
            AddApp(list, "Cursor", "Cursor", "Editing and editor assistants pause. Separately named build processes may continue.");
            AddApp(list, "devenv", "Visual Studio", "The IDE pauses. Separately named build and debug processes may continue.");
            AddApp(list, "WINWORD", "Microsoft Word", "Document editing and AutoSave pause. Work remains in the suspended process until restore.");
            AddApp(list, "EXCEL", "Microsoft Excel", "Spreadsheet editing, calculations and AutoSave pause.");
            AddApp(list, "POWERPNT", "Microsoft PowerPoint", "Editing and slide shows pause. Leave unchecked during a presentation.");
            AddApp(list, "Acrobat", "Adobe Acrobat / Reader", "PDF viewing, editing and printing pause. Reader and Acrobat executable variants are one action.", "AcroRd32");
            AddApp(list, "Photoshop", "Adobe Photoshop", "Editing, image operations and AutoSave pause. Save work before gaming.");
            AddApp(list, "Illustrator", "Adobe Illustrator", "Artwork editing and background document operations pause.");
            AddApp(list, "Lightroom", "Adobe Lightroom", "Editing, imports, previews and synchronisation pause.");
            AddApp(list, "Figma", "Figma", "The desktop editor and its syncing pause. Browser sessions are not affected by this target.");
            AddApp(list, "Postman", "Postman", "API requests and desktop work pause. Leave unchecked for ongoing requests or tests.");
            AddApp(list, "Obsidian", "Obsidian", "Note editing, plugins and synchronisation pause.");
            AddApp(list, "Telegram", "Telegram", "Messages, calls and downloads pause. Selected only by modes that pause this app, or by manual choice.");
            AddApp(list, "Signal", "Signal", "Messages, voice and video calls pause. Selected only by modes that pause this app, or by manual choice.");
            AddApp(list, "Rainmeter", "Rainmeter", "Desktop skins and their updates pause until restore.");
            AddApp(list, "OUTLOOK", "Outlook (classic)", "Mail syncing, reminders and calendar updates pause. Applies to classic Outlook; the new Outlook app is not targeted. Selected only by modes that pause this app, or by manual choice.");
            AddApp(list, "thunderbird", "Thunderbird", "Mail syncing, notifications and calendar updates pause until restore. Selected only by modes that pause this app, or by manual choice.");
            AddApp(list, "GoogleDriveFS", "Google Drive", "Syncing and streamed Drive files pause. Leave unchecked if your game or active work uses Drive files. Selected only by modes that pause this app, or by manual choice.");
            AddApp(list, "nextcloud", "Nextcloud", "File syncing and desktop notifications pause. Active uploads and downloads wait until restore. Selected only by modes that pause this app, or by manual choice.");
            AddApp(list, "qbittorrent", "qBittorrent", "Downloads and seeding pause; network connections may time out and reconnect after restore. Selected only by modes that pause this app, or by manual choice.");
            AddApp(list, "vivaldi", "Vivaldi", "Browser tabs, audio, downloads and background tasks pause until restore.");
            AddApp(list, "waterfox", "Waterfox", "Browser tabs, audio and background tasks pause until restore.");
            AddApp(list, "notepad++", "Notepad++", "Editing, file monitoring and plugins pause. Unsaved buffers stay in the suspended process.");
            AddApp(list, "sublime_text", "Sublime Text", "Editing, indexing and plugins pause. Separately named plugin/build helpers may continue.");
            AddApp(list, "idea64", "IntelliJ IDEA", "The IDE and its in-process indexing pause. Separate build, terminal and Java processes are not targeted.");
            AddApp(list, "pycharm64", "PyCharm", "The IDE and its in-process indexing pause. Separate Python, terminal and build processes are not targeted.");
            AddApp(list, "webstorm64", "WebStorm", "The IDE and its in-process indexing pause. Separate Node, terminal and build processes are not targeted.");
            AddApp(list, "rider64", "JetBrains Rider", "The IDE pauses. Separately named Rider backend, compiler and debugger processes are not targeted.");
            AddApp(list, "studio64", "Android Studio", "The IDE pauses. Android emulators, Gradle, Java and device connections are not targeted.");
            AddApp(list, "GitHubDesktop", "GitHub Desktop", "Repository viewing, refreshes and desktop UI pause. Separately named Git operations may continue.");
            AddApp(list, "Everything", "Everything search", "The current-session search app and its indexing pause. Separate service/session processes are excluded; search resumes after restore.");
            AddApp(list, "MEGAsync", "MEGA Desktop", "Cloud syncing, uploads and downloads pause. Leave excluded if your game uses synced files.");
            var impacts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
                { "WSearch", "File and email indexing pause; searches may be slower or incomplete." },
                { "PcaSvc", "Compatibility monitoring and warnings pause. Leave unchecked for older games that need compatibility assistance." },
                { "DiagTrack", "Connected User Experiences background collection pauses." },
                { "Spooler", "Printing is unavailable until restore. Leave unchecked if printing." },
                { "MapsBroker", "Downloaded offline maps are unavailable until restore." },
                { "Fax", "Fax sending and receiving are unavailable until restore." }
            };
            foreach (var service in WindowsTweaks.AllowedServices.Where(service => service.Key == "WSearch" || service.Key == "DiagTrack"))
            {
                string name = service.Key;
                list.Add(new TweakDefinition { Id = "service-" + name, Title = "Pause " + service.Value, Category = "Services", ServiceName = name,
                    Description = impacts[name] + " Reduces competing background work only while this service is active; no benefit is assumed for an idle service. Administrator required; only stops if installed, running and unused by dependent services.",
                    PerformanceReason = name == "WSearch" ? "Pause active file/email indexing that can compete with game CPU and storage reads; idle indexing has little effect." : "Pause active diagnostic collection that can compete for CPU and storage bandwidth; idle collection has little effect.",
                    SourceUrl = "https://learn.microsoft.com/en-us/windows/iot/iot-enterprise/optimize/services",
                    GetValue = p => p.Services.Contains(name, StringComparer.OrdinalIgnoreCase),
                    SetValue = (p, value) => { p.Services.RemoveAll(n => String.Equals(n, name, StringComparison.OrdinalIgnoreCase)); if (value) p.Services.Add(name); } });
            }
            foreach (var setting in WindowsSettingsCatalog.Options)
            {
                string id = setting.Id;
                list.Add(new TweakDefinition { Id = id, Title = setting.Title, Description = setting.Description, Category = setting.Category, PerformanceReason = setting.Description, SourceUrl = setting.SourceUrl,
                    GetValue = p => p.WindowsSettings.Contains(id, StringComparer.Ordinal),
                    SetValue = (p, value) => { p.WindowsSettings.RemoveAll(n => String.Equals(n, id, StringComparison.Ordinal)); if (value) p.WindowsSettings.Add(id); } });
            }
            foreach (var control in GamingPowerCatalog.Options)
            {
                string id = control.Id;
                list.Add(new TweakDefinition { Id = id, Title = control.Title, Description = control.Description, Category = control.Category,
                    PerformanceReason = control.Description, SourceUrl = control.SourceUrl,
                    GetValue = p => p.GamingPowerTweaks.Contains(id, StringComparer.Ordinal),
                    SetValue = (p, value) => { p.GamingPowerTweaks.RemoveAll(n => String.Equals(n, id, StringComparison.Ordinal)); if (value) p.GamingPowerTweaks.Add(id); } });
            }
            return list;
        }
        private static TweakDefinition Game(string id, string title, string note, Func<Preferences, bool> read, Action<Preferences, bool> write, bool recommended = false)
        {
            string category = new[] { "power", "cpu-core", "cpu-idle", "background-cpu", "background-eco" }.Contains(id) ? "CPU & Power"
                : new[] { "windows-key", "sticky", "filter", "toggle", "mouse-acceleration" }.Contains(id) ? "Input"
                : new[] { "ram", "background-memory", "game-memory" }.Contains(id) ? "Memory" : "Game";
            return new TweakDefinition { Id = id, Title = title, Description = note, Category = category,
                PerformanceReason = PerformanceReason(id), SourceUrl = PerformanceSource(id), GetValue = read, SetValue = write, Recommended = recommended };
        }
        private static string PerformanceReason(string id)
        {
            switch (id)
            {
                case "power": return "Use an available performance-oriented power plan to reduce power-saving limits during CPU-bound gameplay; thermal limits still apply.";
                case "cpu-core": return "Avoid core-parking wake-up transitions during game CPU bursts on AC power; consumes more power and can increase heat.";
                case "cpu-idle": return "Avoid processor idle-state exit latency during gameplay; extra heat or thermal throttling can make performance worse.";
                case "game-priority": return "Give the game a scheduling preference over normal-priority background threads when CPU time is contested.";
                case "game-qos": return "Avoid energy-efficiency execution throttling for the game, without raising it above Windows security protections.";
                case "game-memory": return "Restore normal page-retention priority for game memory that was lowered, reducing its eviction preference under memory pressure.";
                case "game-timer": return "Let the game use its own existing timer-resolution request when Windows had ignored it; this does not force a timer value.";
                case "ram": return "Reclaim eligible inactive background working-set pages under memory pressure; reports measured net reduction, with reload/stutter trade-offs.";
                case "background-memory": return "Prefer reclaiming eligible background pages over normal-priority game pages under memory pressure.";
                case "background-cpu": return "Reduce CPU scheduling competition from eligible unfocused work and browser processes while they keep running.";
                case "background-eco": return "Request efficient execution for competing background tasks; the game and foreground application are excluded.";
                case "updates": return "Pause an idle update service to avoid new download or servicing work competing with game CPU, storage and network activity.";
                case "mouse-acceleration": return "Provide a consistent pointer response for games using Windows pointer input; raw-input games bypass it and FPS is unchanged.";
                default: return "Prevent Windows or accessibility shortcut prompts from interrupting focused gameplay; enabled accessibility features are preserved. This is gameplay continuity, not an FPS claim.";
            }
        }
        private static string PerformanceSource(string id)
        {
            if (id == "game-memory" || id == "background-memory") return "https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/ns-processthreadsapi-memory_priority_information";
            if (id == "game-qos" || id == "game-timer" || id == "background-eco") return "https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-setprocessinformation";
            if (id == "game-priority" || id == "background-cpu") return "https://learn.microsoft.com/en-us/windows/win32/procthread/scheduling-priorities";
            if (id == "power" || id == "cpu-core" || id == "cpu-idle") return "https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/processor-power-management-settings";
            if (id == "mouse-acceleration") return "https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-systemparametersinfow";
            if (id == "ram") return "https://learn.microsoft.com/en-us/windows/win32/api/psapi/nf-psapi-emptyworkingset";
            if (id == "updates") return "https://learn.microsoft.com/en-us/windows/iot/iot-enterprise/optimize/services";
            return "https://learn.microsoft.com/en-us/windows/win32/dxtecharts/disabling-shortcut-keys-in-games";
        }
        private static void EnsureResourceTargets(Preferences preferences, bool enabled)
        {
            if (!enabled || preferences.BackgroundResourceApps.Count != 0) return;
            preferences.BackgroundResourceApps.AddRange(BoostModes.ResourceTargets(BoostModes.Performance).SelectMany(o => o.ProcessNames).Distinct(StringComparer.OrdinalIgnoreCase));
        }
        private static void AddApp(List<TweakDefinition> list, string name, string title, string note, params string[] aliases)
        {
            var names = new[] { name }.Concat(aliases).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            list.Add(new TweakDefinition { Id = "app-" + name.ToLowerInvariant(), Title = "Pause " + title, Category = "Apps", ProcessName = name, ProcessNames = names,
                PerformanceReason = "Pause active optional background CPU, rendering, memory, storage or network work that could compete with gameplay. An idle app may have little effect; foreground/game/protected families stay available.",
                SourceUrl = "https://learn.microsoft.com/en-us/windows/win32/procthread/scheduling-priorities",
                Description = note + " Reduces contention only when this app has competing work; no FPS gain is assumed for idle apps. Exact accessible process names only; foreground/game/protected families are preserved. Automatic modes also track later-started targets. Restored afterwards.",
                GetValue = p => p.SuspendApps && names.Any(n => p.BackgroundApps.Contains(n, StringComparer.OrdinalIgnoreCase)),
                SetValue = (p, value) => { p.BackgroundApps.RemoveAll(n => names.Contains(n, StringComparer.OrdinalIgnoreCase)); if (value) { p.SuspendApps = true; p.BackgroundApps.AddRange(names); } else if (p.BackgroundApps.Count == 0) p.SuspendApps = false; } });
        }
    }
}
