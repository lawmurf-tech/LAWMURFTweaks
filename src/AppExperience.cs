using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

namespace LawmurfTweaks
{
    public sealed partial class AppWindow
    {
        private Window settingsDialog;
        private static AppDesktopPreferences CopyDesktop(AppDesktopPreferences value)
        {
            value = value ?? new AppDesktopPreferences();
            return new AppDesktopPreferences { RunInBackground = value.RunInBackground, StartWithWindows = value.StartWithWindows, StartMinimized = value.StartMinimized, ShowPopups = value.ShowPopups };
        }
        private void CommitExperience(AppDesktopPreferences desktop, bool? automatic)
        {
            var previousDesktop = data.Desktop; var previousPreferences = data.Preferences;
            bool previousSetup = data.SetupCompleted, previousAutomatic = data.AutomaticGameProfiles;
            try
            {
                data.Desktop = CopyDesktop(desktop); data.Desktop.Normalize();
                if (automatic.HasValue)
                {
                    data.AutomaticGameProfiles = automatic.Value;
                    if (!automatic.Value && !store.Exists("settings.json")) data.Preferences = TweakCatalog.ApplyRecommended(data.Preferences);
                    data.SetupCompleted = true;
                }
                ApplyDesktopSettings(); Save();
            }
            catch
            {
                data.Desktop = previousDesktop; data.Preferences = previousPreferences;
                data.SetupCompleted = previousSetup; data.AutomaticGameProfiles = previousAutomatic;
                try { ApplyDesktopSettings(); } catch (Exception rollback) { store.Log("Desktop preferences could not be fully rolled back: " + rollback.Message); }
                throw;
            }
        }
        // Checked/Unchecked also fire for UI Automation Toggle (screen readers, voice
        // access), unlike Click, so the saved value always matches the tick.
        private static void OnToggle(CheckBox check, Action changed)
        {
            bool handling = false;
            RoutedEventHandler toggle = (sender, args) =>
            {
                if (handling || args.OriginalSource != check) return;
                handling = true;
                try { changed(); }
                finally { handling = false; }
            };
            check.Checked += toggle;
            check.Unchecked += toggle;
        }
        private UIElement PreferenceLine(string title, string note, bool selected, Action<bool> change, string tag, bool enabled = true)
        {
            var check = new CheckBox { Content = T(title, 12, Text, true), IsChecked = selected, Tag = tag, IsEnabled = enabled, Margin = new Thickness(0, 0, 0, 4) };
            AutomationProperties.SetName(check, title);
            OnToggle(check, () => change(check.IsChecked == true));
            var description = T(note, 11, Muted); description.Margin = new Thickness(22, 0, 0, 17);
            return Stack(check, description);
        }
        private bool ShowFirstRunSetup()
        {
            if (data.SetupCompleted && data.ModesConfigured) return true;
            CreateFirstRunDialog().ShowDialog();
            return data.SetupCompleted && data.ModesConfigured;
        }
        private void CommitSetup(AppDesktopPreferences desktop, bool automatic, string mode)
        {
            string previous = data.BoostMode;
            bool previousConfigured = data.ModesConfigured;
            try { data.BoostMode = BoostModes.Normalize(mode); data.ModesConfigured = true; CommitExperience(desktop, automatic); }
            catch { data.BoostMode = previous; data.ModesConfigured = previousConfigured; throw; }
        }
        private Window CreateFirstRunDialog()
        {
            var dialog = NewDialog("Welcome to LAWMURF Tweaks", 800, 570); dialog.Tag = "first-run-setup";
            var desktop = CopyDesktop(data.Desktop);
            bool automatic = data.AutomaticGameProfiles;
            string selectedMode = BoostModes.Normalize(data.BoostMode);
            bool requestAdministrator = false, competitiveGuideOpened = false;
            bool administratorActive = WindowsTweaks.IsAdministrator;
            int step = 0;
            Action render = null;
            render = () => {
                var grid = new Grid { Margin = new Thickness(26) };
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                string[] titles = { "Make room for your game.", "Ready for competitive play.", "Choose your access level.", "Ready in the background.", "Your setup, at a glance." };
                string[] notes = { "Choose how you want to boost. You can change this any time.", "Review the Windows and in-game settings used for competitive play.", "Administrator access enables optional service controls.", "Keep game detection available and decide how the app starts.", "Finish setup to start monitoring for your games." };
                var header = Stack(T("WELCOME  /  " + (step + 1) + " OF 5", 10, Muted, true), Gap(10), T(titles[step], 27, Text, true), Gap(7), T(notes[step], 12, Muted), Gap(18));
                grid.Children.Add(header);
                var body = new StackPanel { Margin = new Thickness(0, 0, 0, 14), Tag = "setup-body" }; Grid.SetRow(body, 1); grid.Children.Add(body);
                if (step == 0)
                {
                    var auto = new RadioButton { Content = Stack(T("Automatic game profiles", 14, Text, true), Gap(5), T("Recognised games choose a baseline. Customise modes makes every control available in each mode. Recorded changes restore when you finish playing.", 11, Muted)), GroupName = "SetupBoostMode", IsChecked = automatic, Tag = "setup-automatic" };
                    ComboBox modePicker = null; TextBlock modeNote = null;
                    auto.Checked += (s, e) => { automatic = true; if (modePicker != null) modePicker.IsEnabled = true; if (modeNote != null) modeNote.Text = BoostModes.Get(selectedMode).Description; };
                    var manual = new RadioButton { Content = Stack(T("Manual control", 14, Text, true), Gap(5), T("Choose your own options and when to boost. Your saved manual selections remain available.", 11, Muted)), GroupName = "SetupBoostMode", IsChecked = !automatic, Tag = "setup-manual" };
                    manual.Checked += (s, e) => { automatic = false; if (modePicker != null) modePicker.IsEnabled = false; if (modeNote != null) modeNote.Text = "Manual mode uses your saved individual selections."; };
                    AutomationProperties.SetName(auto, "Automatic game profiles"); AutomationProperties.SetName(manual, "Manual control");
                    body.Children.Add(Card(auto, 17)); body.Children.Add(Gap(12)); body.Children.Add(Card(manual, 17)); body.Children.Add(Gap(15));
                    modeNote = T(automatic ? BoostModes.Get(selectedMode).Description : "Manual mode uses your saved individual selections.", 11, Muted);
                    modePicker = ModePicker(selectedMode, automatic, id => { selectedMode = id; modeNote.Text = BoostModes.Get(id).Description; });
                    body.Children.Add(Row(T("BOOST MODE", 10, Muted, true), Inset(modePicker, 14))); body.Children.Add(Gap(10)); body.Children.Add(modeNote);
                }
                else if (step == 1)
                {
                    body.Children.Add(Card(Stack(T("Competitive setup", 16, Text, true), Gap(9), T("Game Mode  ·  Background recording  ·  Windowed-game optimisations", 12), Gap(7), T("NVIDIA Reflex  ·  GPU scheduling comparison", 12), Gap(7), T("Do not disturb  ·  Steam background downloads", 12), Gap(12), T("The guide opens supported Windows settings and official instructions. Boost applies only selected catalogue controls; review the remaining game-specific settings yourself.", 11, Muted)), 17));
                    body.Children.Add(Gap(15));
                    var competitive = SmallButton("Review competitive settings", () => {
                        var guide = CreateCompetitiveSetupDialog();
                        if (dialog.IsLoaded) guide.Owner = dialog;
                        guide.ShowDialog(); competitiveGuideOpened = true; render();
                    });
                    competitive.Tag = "setup-competitive"; AutomationProperties.SetName(competitive, "Review competitive settings");
                    body.Children.Add(competitive); body.Children.Add(Gap(13));
                    body.Children.Add(T(competitiveGuideOpened ? "Guide opened. You can return to it from the Booster menu any time." : "You can review the guide now or return to Competitive setup from the Booster menu later.", 11, Muted));
                }
                else if (step == 2)
                {
                    body.Children.Add(Card(Stack(T(administratorActive ? "Administrator access is active" : "Standard access is active", 16, Text, true), Gap(9), T("Optional service pauses, including Windows Search and Connected User Experiences, may require administrator access. Other available controls work with standard access.", 11, Muted)), 17));
                    body.Children.Add(Gap(18));
                    body.Children.Add(PreferenceLine("Request administrator access when setup finishes", administratorActive ? "This app is already running with administrator access." : "Windows will ask for permission after Finish setup. If you decline, the app keeps running with standard access.", requestAdministrator, v => requestAdministrator = v, "setup-administrator", !administratorActive));
                    body.Children.Add(T("Unavailable or protected service actions are skipped and listed in Activity. This choice applies to this setup session; Windows startup does not silently request administrator access.", 11, Muted));
                }
                else if (step == 3)
                {
                    body.Children.Add(PreferenceLine("Keep running when I close the window", "The tray icon keeps game detection and restoration running. Use Exit app to restore and quit.", desktop.RunInBackground, v => { desktop.RunInBackground = v; desktop.Normalize(); render(); }, "desktop-background"));
                    body.Children.Add(PreferenceLine("Start when I sign in", "Optional. Start LAWMURF Tweaks with your Windows account.", desktop.StartWithWindows, v => desktop.StartWithWindows = v, "desktop-startup"));
                    body.Children.Add(PreferenceLine("Start hidden in the tray", "Open the window any time from the tray icon or your app shortcut.", desktop.StartMinimized, v => desktop.StartMinimized = v, "desktop-minimized", desktop.RunInBackground));
                    body.Children.Add(Card(T("Setup always stays visible until you finish. Starting with Windows is off unless you select it.", 11, Muted), 12));
                }
                else
                {
                    string behavior = desktop.RunInBackground ? "Closing the window keeps the app in the tray" : "Closing the window restores changes and exits";
                    var summary = Stack(Columns(new[] { 1.0, 1.0 }, Stack(T("BOOSTING", 10, Muted, true), Gap(5), T(automatic ? "Automatic · " + BoostModes.Get(selectedMode).Name : "Manual control", 14, Text, true)), Stack(T("ACCESS", 10, Muted, true), Gap(5), T(administratorActive ? "Administrator active" : requestAdministrator ? "Request administrator after Finish" : "Standard access", 12))), Gap(14), T("COMPETITIVE SETTINGS", 10, Muted, true), Gap(5), T(competitiveGuideOpened ? "Manual guide opened; settings remain your choice" : "Manual guide available from the Booster menu", 12), Gap(14), T("BACKGROUND", 10, Muted, true), Gap(5), T(behavior, 12), Gap(14), T("STARTUP", 10, Muted, true), Gap(5), T((desktop.StartWithWindows ? "Start with Windows" : "Start with Windows off") + "  ·  " + (desktop.StartMinimized && desktop.RunInBackground ? "Start hidden" : "Open normally"), 12));
                    body.Children.Add(Card(summary, 18)); body.Children.Add(Gap(14));
                    body.Children.Add(T("Your settings stay on this PC. Steam and Epic installs are discovered locally. Optional service controls may need administrator access; you can review their results in Activity.", 11, Muted));
                }
                var back = SmallButton("Back", () => { step--; render(); }); back.Tag = "setup-back"; back.IsEnabled = step > 0;
                var cancel = SmallButton("Cancel", () => dialog.Close()); cancel.Tag = "setup-cancel"; cancel.IsCancel = true;
                var next = B(step == 4 ? "Finish setup" : "Continue", () => {
                    if (step < 4) { step++; render(); return; }
                    CommitSetup(desktop, automatic, selectedMode); Navigate(page); dialog.Close();
                    if (requestAdministrator && !administratorActive && !inspectionOnly) RequestSetupElevation();
                }, true);
                next.Tag = step == 4 ? "setup-finish" : "setup-next"; next.IsDefault = true; next.Padding = new Thickness(19, 9, 19, 9);
                var footer = Columns(new[] { 1.0, 1.0 }, Row(back, Inset(cancel, 8)), new Border { HorizontalAlignment = HorizontalAlignment.Right, Child = next });
                Grid.SetRow(footer, 2); grid.Children.Add(footer); dialog.Content = grid;
            };
            render(); return dialog;
        }
        private void ShowAppSettings()
        {
            if (closing || exiting || exitRequested || busy) { SetStatus("Finish the current operation before opening Settings."); return; }
            if (settingsDialog != null) { settingsDialog.Activate(); return; }
            settingsDialog = CreateSettingsDialog();
            settingsDialog.Closed += (s, e) => settingsDialog = null;
            settingsDialog.ShowDialog();
        }
        private Window CreateSettingsDialog()
        {
            var dialog = NewDialog("LAWMURF Tweaks settings", 800, 570); dialog.Tag = "app-settings";
            var desktop = CopyDesktop(data.Desktop); int tab = 0; Action render = null;
            render = () => {
                var grid = new Grid { Margin = new Thickness(26) };
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                grid.Children.Add(Stack(T("Settings", 26, Text, true), Gap(6), T(tab == 0 ? "Background & startup" : "App information & support", 12, Muted), Gap(24)));
                var body = new StackPanel { Tag = "settings-body" }; Grid.SetRow(body, 1); grid.Children.Add(body);
                if (tab == 0)
                {
                    body.Children.Add(PreferenceLine("Keep running when I close the window", "Game detection stays active in the tray. Exit app restores changes and quits.", desktop.RunInBackground, v => { desktop.RunInBackground = v; desktop.Normalize(); render(); }, "desktop-background"));
                    body.Children.Add(PreferenceLine("Start when I sign in", "Launch with your Windows account. This stays off until you choose it.", desktop.StartWithWindows, v => desktop.StartWithWindows = v, "desktop-startup"));
                    body.Children.Add(PreferenceLine("Start hidden in the tray", "Reopen from the tray icon, Start menu or app shortcut.", desktop.StartMinimized, v => desktop.StartMinimized = v, "desktop-minimized", desktop.RunInBackground));
                    body.Children.Add(PreferenceLine("Show on-screen boost popups", "Activation, RAM results and game summaries. Popups dismiss automatically and keep game focus.", desktop.ShowPopups, v => desktop.ShowPopups = v, "desktop-popups"));
                    body.Children.Add(Card(T("Close window = keep boosting in the tray when background mode is on. Exit app = restore and quit.", 11, Muted), 13));
                }
                else
                {
                    var version = Assembly.GetExecutingAssembly().GetName().Version;
                    body.Children.Add(Card(Stack(T("LAWMURF Tweaks", 18, Text, true), Gap(5), T("Version " + version.ToString(3) + "  ·  Windows 10 / 11  ·  64-bit", 11, Muted), Gap(12), T("Local game detection and settings. No account needed.", 12), Gap(5), T("Independent software, unaffiliated with Razer.", 11, Muted)), 17));
                    body.Children.Add(Gap(14));
                    var review = SmallButton("Review setup", () => { if (busy || boost.Active) { SetStatus("Restore the current boost before reviewing setup."); return; } dialog.Close(); CreateFirstRunDialog().ShowDialog(); }); review.Tag = "settings-setup"; review.IsEnabled = !busy && !boost.Active;
                    var diagnostics = SmallButton("Export diagnostics", ExportDiagnostics); diagnostics.Tag = "settings-diagnostics";
                    body.Children.Add(Row(SmallButton("App data", () => Open(store.DirectoryPath)), Inset(SmallButton("User guide", () => Open(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "README.md"))), 8), Inset(diagnostics, 8), Inset(review, 8)));
                    body.Children.Add(Gap(14)); body.Children.Add(T("SETTINGS & RECOVERY", 10, Muted, true)); body.Children.Add(Gap(5)); body.Children.Add(OneLine(store.DirectoryPath, 10, Muted));
                    body.Children.Add(Gap(12)); body.Children.Add(T("Keep the recovery files until restoration finishes. Diagnostics contain app status and version details; nothing is sent automatically.", 11, Muted));
                }
                var changeTab = SmallButton(tab == 0 ? "App info →" : "← Preferences", () => { tab = tab == 0 ? 1 : 0; render(); }); changeTab.Tag = tab == 0 ? "settings-next" : "settings-back";
                var cancel = SmallButton("Cancel", () => dialog.Close()); cancel.Tag = "settings-cancel"; cancel.IsCancel = true;
                var save = B("Save settings", () => { CommitExperience(desktop, null); SetStatus("Background and startup preferences saved."); dialog.Close(); }, true);
                save.Tag = "settings-save"; save.IsDefault = true; save.Padding = new Thickness(18, 9, 18, 9);
                var footer = Columns(new[] { 1.0, 1.0 }, changeTab, new Border { HorizontalAlignment = HorizontalAlignment.Right, Child = Row(cancel, Inset(save, 8)) });
                Grid.SetRow(footer, 2); grid.Children.Add(footer); dialog.Content = grid;
            };
            render(); return dialog;
        }
        private void ExportDiagnostics()
        {
            var file = new SaveFileDialog { Title = "Export LAWMURF diagnostics", Filter = "Text report (*.txt)|*.txt", FileName = "Lawmurf-diagnostics-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".txt" };
            if (file.ShowDialog(settingsDialog ?? Window) != true) return;
            var text = new StringBuilder();
            text.AppendLine("LAWMURF Tweaks diagnostics"); text.AppendLine("Generated UTC: " + DateTime.UtcNow.ToString("u"));
            text.AppendLine("App version: " + Assembly.GetExecutingAssembly().GetName().Version);
            text.AppendLine("Windows version: " + Environment.OSVersion.Version); text.AppendLine("64-bit OS: " + Environment.Is64BitOperatingSystem);
            text.AppendLine(".NET runtime: " + Environment.Version); text.AppendLine("Administrator: " + WindowsTweaks.IsAdministrator);
            text.AppendLine("Setup completed: " + data.SetupCompleted); text.AppendLine("Automatic profiles: " + data.AutomaticGameProfiles);
            text.AppendLine("Boost mode: " + BoostModes.Get(data.BoostMode).Name);
            text.AppendLine("Background mode: " + data.Desktop.RunInBackground); text.AppendLine("Start with Windows: " + data.Desktop.StartWithWindows);
            text.AppendLine("Start hidden: " + data.Desktop.StartMinimized); text.AppendLine("Boost session active: " + boost.Active);
            text.AppendLine("Recovery pending: " + sessions.RestorePending); text.AppendLine("Tracked games: " + data.Games.Count);
            text.AppendLine("Selected option count: " + TweakCatalog.Options.FindAll(o => o.Read(DisplayedPreferences())).Count);
            File.WriteAllText(file.FileName, text.ToString()); SetStatus("Diagnostics exported. No data was sent.");
        }
    }
}
