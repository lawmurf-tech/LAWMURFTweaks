using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;

namespace LawmurfTweaks
{
    // Each entry owns one named value under HKCU. No arbitrary registry paths
    // from a profile or a recovery file are ever executed.
    public sealed class WindowsSettingDefinition
    {
        public string Id { get; internal set; }
        public string Title { get; internal set; }
        public string Description { get; internal set; }
        public string Category { get; internal set; }
        public string SourceUrl { get; internal set; }
        public int MinimumBuild { get; internal set; }
        public int MaximumBuild { get; internal set; }
        public string RequiredEdition { get; internal set; }
        public string[] DefaultModes { get; internal set; }
        public string Path { get; internal set; }
        public string ValueName { get; internal set; }
        public WindowsRegistryValue Applied { get; internal set; }
        public string Activation { get; internal set; }
    }

    public static class WindowsSettingsCatalog
    {
        private const string Explorer = @"Software\Microsoft\Windows\CurrentVersion\Explorer";
        private const string Advanced = Explorer + @"\Advanced";
        private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        private const string Cloud = @"Software\Policies\Microsoft\Windows\CloudContent";
        private const string Search = @"Software\Microsoft\Windows\CurrentVersion\SearchSettings";
        private const string DevSource = "https://github.com/microsoft/WindowsDeveloperConfig/blob/main/src/windows-dev-config/README.md";
        private const string FolderSource = "https://learn.microsoft.com/en-us/openspecs/windows_protocols/ms-gppref/3c837e92-016e-4148-86e5-b4f0381a757f";
        private const string Winutil = "https://github.com/ChrisTitusTech/winutil/blob/main/config/tweaks.json";
        private const string Experience = "https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-experience";
        private const string Debloat = "https://github.com/Raphire/Win11Debloat/blob/master/Regfiles/";
        // Retired preference definitions remain addressable only to finish old
        // journals. They are deliberately absent from the selectable catalogue.
        public static readonly List<WindowsSettingDefinition> RecoveryOptions = CreateRecovery();
        public static readonly List<WindowsSettingDefinition> Options = CreateGaming();
        public static WindowsSettingDefinition FindActive(string id)
        { return Options.FirstOrDefault(o => String.Equals(o.Id, id, StringComparison.Ordinal)); }
        public static WindowsSettingDefinition Find(string id)
        { return FindActive(id) ?? RecoveryOptions.FirstOrDefault(o => String.Equals(o.Id, id, StringComparison.Ordinal)); }
        public static void ApplyDefaults(Preferences preferences, string mode)
        {
            preferences.Normalize();
            foreach (var item in Options.Where(o => o.DefaultModes.Contains(mode)))
                if (!preferences.WindowsSettings.Contains(item.Id)) preferences.WindowsSettings.Add(item.Id);
        }
        private static List<WindowsSettingDefinition> CreateGaming()
        {
            var list = new List<WindowsSettingDefinition>();
            const string obs = "https://github.com/obsproject/obs-studio/blob/master/libobs/obs-windows.c";
            const string settings = "https://learn.microsoft.com/en-us/windows/apps/develop/settings/settings-windows-11#gaming-game-bar-game-mode-gaming-shortcuts";
            Add(list, "game-capture", "Disable Windows app capture", "Avoid Windows capture work competing with game rendering and CPU time when capture is enabled. Other capture tools are unchanged; saved recordings remain available.", "Recording", @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, Debloat + "Disable_DVR.reg");
            Add(list, "game-dvr", "Disable user Game DVR", "Turn off the per-user DVR capture preference to avoid competing gameplay encoding and capture work. Has no benefit when DVR is already inactive; organisation policies can take precedence.", "Recording", @"System\GameConfigStore", "GameDVR_Enabled", 0, obs);
            Add(list, "game-mode", "Enable Windows Game Mode", "Ask Windows to prioritise the gaming workload and limit competing background activity. Results depend on the game and existing load; compare with Game Mode off if your title regresses.", "Game", @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1, settings, 22000);
            Add(list, "background-capture", "Disable background replay recording", "Stop Windows background replay recording from continuously competing for game CPU, GPU encoding and memory. Record what happened is unavailable while off; manual recording uses separate capture controls.", "Recording", @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "HistoricalCaptureEnabled", 0, obs);
            const string activation = "The game or capture component may need to restart before using the changed preference. No restart is forced. Original values restore at session end; the same reload can be needed. No FPS improvement is guaranteed.";
            foreach (var option in list)
            {
                int previous = option.Description.IndexOf(" Windows may reload this preference", StringComparison.Ordinal);
                if (previous >= 0) option.Description = option.Description.Substring(0, previous);
                option.Description += " " + activation; option.Activation = activation;
            }
            if (list.Select(option => option.Id).Distinct().Count() != list.Count) throw new InvalidOperationException("Duplicate gaming preference.");
            return list;
        }
        private static List<WindowsSettingDefinition> CreateRecovery()
        {
            var list = new List<WindowsSettingDefinition>();
            // Explorer: explicit preferences, rather than uninstalling components.
            Add(list, "extensions", "Show file extensions", "Display known file suffixes in Explorer.", "Explorer", Advanced, "HideFileExt", 0, DevSource);
            Add(list, "hidden-files", "Show hidden files", "Show ordinary hidden files; protected system-file visibility stays separate.", "Explorer", Advanced, "Hidden", 1, DevSource);
            Add(list, "full-path", "Show full folder paths", "Use the full path in Explorer window titles.", "Explorer", Explorer + @"\CabinetState", "FullPath", 1, DevSource);
            Add(list, "this-pc", "Open Explorer to This PC", "New Explorer windows begin at This PC.", "Explorer", Advanced, "LaunchTo", 1, DevSource);
            Add(list, "recent-files", "Hide recent files in Explorer", "Hide the recent-files section without deleting its stored history.", "Explorer", Explorer, "ShowRecent", 0, DevSource);
            Add(list, "frequent-folders", "Hide frequent folders", "Hide frequently visited folders in Explorer Home.", "Explorer", Explorer, "ShowFrequent", 0, DevSource);
            Add(list, "cloud-files", "Hide cloud files in Explorer Home", "Hide recommended cloud content in Explorer Home; cloud sync itself stays available.", "Explorer", Explorer, "ShowCloudFilesInQuickAccess", 0, DevSource, 22000);
            Add(list, "sync-tips", "Hide Explorer provider tips", "Hide sync-provider promotional notifications in Explorer.", "Explorer", Advanced, "ShowSyncProviderNotifications", 0, DevSource);
            Add(list, "details-pane", "Show Explorer details pane", "Show file details using Explorer's saved details-pane preference.", "Explorer", Explorer + @"\Modules\GlobalSettings\DetailsContainer", "DetailsContainer", new byte[] { 1, 0, 0, 0, 2, 0, 0, 0 }, DevSource, 22000);
            Add(list, "separate-explorer", "Use a separate folder process", "Request separate Explorer folder processes; this can increase memory use.", "Explorer", Advanced, "SeparateProcess", 1, FolderSource);
            Add(list, "folder-size-tips", "Skip folder-size tooltips", "Avoid calculating folder size for folder tooltips.", "Explorer", Advanced, "FolderContentsInfoTip", 0, FolderSource);
            Add(list, "item-tooltips", "Hide file and folder tooltips", "Hide pop-up descriptions for Explorer and desktop items.", "Explorer", Advanced, "ShowInfoTip", 0, FolderSource);
            Add(list, "compression-colours", "Colour compressed file names", "Display compressed and encrypted NTFS files using Explorer's special colours.", "Explorer", Advanced, "ShowCompColor", 1, FolderSource);
            Add(list, "restore-folders", "Do not reopen folders at sign-in", "Disable Explorer's restore-previous-folder-windows preference.", "Explorer", Advanced, "PersistBrowsers", 0, FolderSource);
            Add(list, "protect-system-files", "Hide protected system files", "Keep protected operating-system files hidden in Explorer.", "Explorer", Advanced, "ShowSuperHidden", 0, FolderSource);

            Add(list, "transparency", "Reduce Windows transparency", "Turn off Windows shell transparency effects.", "Desktop", Personalize, "EnableTransparency", 0, Debloat + "Disable_Transparency.reg");
            Add(list, "dark-apps", "Use dark app appearance", "Prefer dark appearance in Windows apps that follow the system app theme.", "Desktop", Personalize, "AppsUseLightTheme", 0, DevSource);
            Add(list, "dark-system", "Use dark Windows appearance", "Prefer dark appearance for Windows shell surfaces.", "Desktop", Personalize, "SystemUsesLightTheme", 0, DevSource);
            Add(list, "left-taskbar", "Align taskbar icons left", "Move Windows 11 taskbar icons to the left.", "Desktop", Advanced, "TaskbarAl", 0, Debloat + "Align_Taskbar_Left.reg", 22000);
            Add(list, "hide-search", "Hide taskbar search", "Hide the taskbar search box; Start-menu search remains available.", "Desktop", @"Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", 0, Debloat + "Hide_Search_Taskbar.reg");
            Add(list, "hide-task-view", "Hide Task View button", "Hide the taskbar button; virtual desktops and keyboard shortcuts stay available.", "Desktop", Advanced, "ShowTaskViewButton", 0, Debloat + "Hide_Taskview_Taskbar.reg");
            Add(list, "taskbar-animations", "Reduce taskbar animations", "Disable the Explorer taskbar-animation preference.", "Desktop", Advanced, "TaskbarAnimations", 0, Winutil);
            Add(list, "aero-peek", "Disable desktop Peek", "Disable the desktop-preview preference used by supported shell versions.", "Desktop", @"Software\Microsoft\Windows\DWM", "EnableAeroPeek", 0, Winutil);
            Add(list, "window-outlines", "Drag window outlines", "Show an outline while dragging instead of continuously drawing the full window.", "Desktop", @"Control Panel\Desktop", "DragFullWindows", "0", Winutil);
            Add(list, "window-animations", "Reduce minimise animations", "Disable the minimise/maximise animation preference.", "Desktop", @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0", Winutil);
            Add(list, "menu-delay", "Shorten menu opening delay", "Set the Windows menu-show preference to 200 milliseconds; this does not change game latency.", "Desktop", @"Control Panel\Desktop", "MenuShowDelay", "200", Winutil);
            Add(list, "selection-effects", "Use a solid selection rectangle", "Disable translucent selection rectangles in Explorer and on the desktop.", "Desktop", Advanced, "ListviewAlphaSelect", 0, Winutil);
            Add(list, "icon-shadows", "Remove desktop label shadows", "Disable the shadow behind desktop icon labels.", "Desktop", Advanced, "ListviewShadow", 0, Winutil);
            Add(list, "last-active-click", "Open the last active taskbar window", "Click a grouped taskbar icon to activate its last used window.", "Desktop", Advanced, "LastActiveClick", 1, Debloat + "Enable_Last_Active_Click.reg");
            Add(list, "taskbar-end-task", "Add taskbar End task", "Expose the optional End task command; using that command can discard unsaved work.", "Desktop", Advanced + @"\TaskbarDeveloperSettings", "TaskbarEndTask", 1, Debloat + "Enable_End_Task.reg", 22631);
            Add(list, "alt-tab-windows", "Show windows only in Alt+Tab", "Exclude individual browser tabs from Alt+Tab on supported Windows versions.", "Desktop", Advanced, "MultiTaskingAltTabFilter", 3, Debloat + "Hide_Tabs_In_Alt_Tab.reg", 19042);
            Add(list, "bluetooth-tray", "Hide Bluetooth tray icon", "Hide the notification-area Bluetooth icon; Bluetooth connections remain enabled.", "Desktop", @"Control Panel\Bluetooth", "Notification Area Icon", 0, DevSource);

            string privacySource = Debloat + "Disable_Telemetry.reg";
            Add(list, "advertising-id", "Disable app advertising ID", "Turn off the per-user advertising identifier preference.", "Privacy", @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, privacySource);
            Add(list, "tailored-offers", "Disable tailored offers", "Turn off diagnostic-data-based content personalisation where this legacy preference is supported; diagnostic collection is unchanged.", "Privacy", @"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, privacySource, 15063);
            Add(list, "online-speech", "Disable online speech recognition", "Turn off consent for cloud speech recognition; online dictation may be unavailable.", "Privacy", @"Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted", 0, privacySource);
            Add(list, "typing-diagnostics", "Disable typing diagnostic sharing", "Turn off the optional inking and typing improvement preference.", "Privacy", @"Software\Microsoft\Input\TIPC", "Enabled", 0, privacySource);
            Add(list, "ink-personalisation", "Restrict handwriting learning", "Restrict implicit handwriting collection for personalisation.", "Privacy", @"Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 1, privacySource);
            Add(list, "text-personalisation", "Restrict typing learning", "Restrict implicit text collection for personalisation.", "Privacy", @"Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 1, privacySource);
            Add(list, "contact-learning", "Disable contact-name learning", "Stop the input-personalisation contact-harvesting preference; existing learned data is retained.", "Privacy", @"Software\Microsoft\InputPersonalization\TrainedDataStore", "HarvestContacts", 0, privacySource);

            Add(list, "search-highlights", "Hide search highlights", "Turn off dynamic highlights in the Windows search surface.", "Search", Search, "IsDynamicSearchBoxEnabled", 0, DevSource, 19044);
            Add(list, "search-history", "Stop device search history", "Turn off saving new device search history; existing history is retained.", "Search", Search, "IsDeviceSearchHistoryEnabled", 0, Debloat + "Disable_Search_History.reg", 19041);
            Add(list, "search-web", "Restrict search-box suggestions", "Apply the user Explorer search-suggestions policy, also used to suppress web search on supported builds. Organisation policy and Windows edition can affect its scope.", "Search", @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1, "https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-admx-windowsexplorer#disablesearchboxsuggestions", 19041, 0, "Pro");
            string cloudSearchSource = "https://github.com/NexusOne23/noid-privacy/blob/main/Docs/PRIVACY-POLICY-PROVENANCE.md";
            Add(list, "personal-cloud-search", "Exclude personal cloud search", "Exclude signed-in Microsoft-account cloud content from Windows search. This is a user preference, not a documented policy contract.", "Search", Search, "IsMSACloudSearchEnabled", 0, cloudSearchSource, 19041);
            Add(list, "work-cloud-search", "Exclude work cloud search", "Exclude work or school cloud content from Windows search. This is a user preference, not a documented policy contract.", "Search", Search, "IsAADCloudSearchEnabled", 0, cloudSearchSource, 19041);
            Add(list, "app-launch-tracking", "Stop Start app-launch tracking", "Disable app-launch tracking used to personalise Start and search.", "Search", Advanced, "Start_TrackProgs", 0, privacySource);
            Add(list, "start-account-notices", "Hide Start account notices", "Turn off Start-menu account notification preferences on supported Windows 11 builds.", "Search", Advanced, "Start_AccountNotifications", 0, DevSource, 22621);
            Add(list, "start-recommendations", "Hide Start recommendations", "Turn off the Start Iris recommendation preference; availability varies with the Windows 11 Start version.", "Search", Advanced, "Start_IrisRecommendations", 0, DevSource, 22621);

            Add(list, "snap-assist", "Disable Snap Assist suggestions", "Stop suggesting other windows after snapping a window.", "Desktop", Advanced, "SnapAssist", 0, Debloat + "Disable_Snap_Assist.reg");
            Add(list, "snap-bar", "Hide top-edge Snap bar", "Hide the Snap layout bar shown when dragging a window to the top of the screen.", "Desktop", Advanced, "EnableSnapBar", 0, Debloat + "Disable_Snap_Layouts.reg", 22621);
            Add(list, "snap-flyout", "Hide maximise-button Snap layouts", "Hide the layout flyout when hovering over a maximise button.", "Desktop", Advanced, "EnableSnapAssistFlyout", 0, Debloat + "Disable_Snap_Layouts.reg", 22000);

            Add(list, "spotlight-all", "Disable Windows Spotlight features", "Request the user policy that disables Windows Spotlight experiences. This also covers the individual Spotlight controls below.", "Notifications", Cloud, "DisableWindowsSpotlightFeatures", 1, Experience + "#allowwindowsspotlight", 14393, 0, "Enterprise");
            Add(list, "spotlight-third-party", "Hide third-party Spotlight suggestions", "Suppress third-party suggestions in supported Spotlight experiences; Microsoft suggestions have separate controls.", "Notifications", Cloud, "DisableThirdPartySuggestions", 1, Experience + "#allowthirdpartysuggestionsinwindowsspotlight", 14393, 0, "Pro");
            Add(list, "spotlight-action-centre", "Hide Spotlight notification suggestions", "Suppress Spotlight app and feature suggestions in notification centre.", "Notifications", Cloud, "DisableWindowsSpotlightOnActionCenter", 1, Experience + "#allowwindowsspotlightonactioncenter", 15063, 0, "Enterprise");
            Add(list, "spotlight-settings", "Hide Settings Spotlight suggestions", "Suppress Spotlight suggestions in the Windows Settings app.", "Notifications", Cloud, "DisableWindowsSpotlightOnSettings", 1, Experience + "#allowwindowsspotlightonsettings", 17134, 0, "Enterprise");
            Add(list, "spotlight-welcome", "Hide Windows welcome suggestions", "Suppress the Spotlight welcome experience after Windows updates or sign-in.", "Notifications", Cloud, "DisableWindowsSpotlightWindowsWelcomeExperience", 1, Experience + "#allowwindowsspotlightwindowswelcomeexperience", 15063, 0, "Enterprise");
            Add(list, "spotlight-desktop", "Disable desktop Spotlight collection", "Disable the Spotlight desktop-collection policy; selected wallpaper availability can change.", "Notifications", Cloud, "DisableSpotlightCollectionOnDesktop", 1, Experience + "#allowspotlightcollection", 22000, 0, "Enterprise");

            Add(list, "game-capture", "Disable Windows app capture", "Turn off the user app-capture preference. Existing recordings are retained; restart the game or capture app if needed.", "Game", @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, Debloat + "Disable_DVR.reg");
            Add(list, "game-dvr", "Disable user Game DVR", "Turn off the per-user Game DVR preference. Administrator policies can override it; restart the game or capture app if needed.", "Game", @"System\GameConfigStore", "GameDVR_Enabled", 0, Debloat + "Disable_DVR.reg");
            Add(list, "keyboard-repeat-delay", "Shorten keyboard repeat delay", "Set the shortest Windows key-repeat delay. This affects held-key typing, not raw game input or FPS.", "Input", @"Control Panel\Keyboard", "KeyboardDelay", "0", Winutil);
            Add(list, "toast-notifications", "Disable app toast notifications", "Turn off the per-user app-toast preference; calls, reminders and other app alerts can be missed.", "Notifications", @"Software\Microsoft\Windows\CurrentVersion\PushNotifications", "ToastEnabled", 0, Debloat + "Disable_Notifications.reg");
            if (list.Count != 60 || list.Select(o => o.Id).Distinct().Count() != list.Count) throw new InvalidOperationException("Invalid Windows feature catalogue.");
            return list;
        }
        private static void Add(List<WindowsSettingDefinition> list, string id, string title, string description, string category, string path, string name, object value, string source, int minimumBuild = 10240, int maximumBuild = 0, string edition = null)
        {
            string activation = "Windows may reload this preference only when the affected app or Explorer restarts, or after sign-out. No restart is forced. Restoring returns the saved preference; the same reload can be needed.";
            list.Add(new WindowsSettingDefinition { Id = "windows-" + id, Title = title, Description = description + " " + activation,
                Category = category, SourceUrl = source, MinimumBuild = minimumBuild, MaximumBuild = maximumBuild, RequiredEdition = edition,
                DefaultModes = new string[0], Path = path, ValueName = name, Applied = WindowsRegistryValue.From(value), Activation = activation });
        }
    }
}
