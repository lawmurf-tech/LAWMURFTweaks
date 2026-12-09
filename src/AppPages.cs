using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;

namespace LawmurfTweaks
{
    public sealed partial class AppWindow
    {
        private Window gamesDialog;
        private int gamesDialogPage;
        private string tweakSearch = "", tweakCategory = "Game";
        private ComboBox ModePicker(string selected, bool enabled, Action<string> change)
        {
            var picker = new ComboBox { Width = 196, VerticalAlignment = VerticalAlignment.Center, IsEnabled = enabled, Tag = "boost-mode", ItemsSource = BoostModes.All, SelectedItem = BoostModes.Get(selected), ToolTip = BoostModes.Get(selected).Description };
            System.Windows.Automation.AutomationProperties.SetName(picker, "Boost mode");
            picker.SelectionChanged += (s, e) => { var mode = picker.SelectedItem as BoostModeDefinition; if (mode != null) { picker.ToolTip = mode.Description; change(mode.Id); } };
            return picker;
        }
        private void CompactHeading(string title, string subtitle)
        { host.Children.Add(Stack(T(title, 23, null, true), Gap(3), T(subtitle, 10, Muted), Gap(8))); }

        private void BoosterPage()
        {
            var recoveryBanner = RecoveryBanner();
            if (recoveryBanner != null) { host.Children.Add(recoveryBanner); host.Children.Add(Gap(10)); }
            var administratorBanner = recoveryBanner == null ? AdministratorBanner() : null;
            if (administratorBanner != null) { host.Children.Add(administratorBanner); host.Children.Add(Gap(10)); }
            CompactHeading("Game booster", "RAM & PC optimisation · " + TweakCatalog.Options.Count + " controls · hover a setting for details.");
            var automatic = new CheckBox { Content = T("Choose tweaks automatically", 12, Text, true), IsChecked = data.AutomaticGameProfiles, IsEnabled = !busy, Tag = "automatic-mode", Margin = new Thickness(0) };
            OnToggle(automatic, () => SetAutomaticMode(automatic.IsChecked == true));
            var restore = B(busy ? "Working…" : "Restore", RequestRestore); restore.IsEnabled = !busy && boost.Active; restore.Padding = new Thickness(15, 8, 15, 8);
            var action = B(boost.Active ? "Boost active" : data.AutomaticGameProfiles ? "Boost detected game" : "Boost now", () => BeginBoost(false), true);
            action.IsEnabled = !recoveryReadBlocksBoost && !busy && !boost.Active && (!data.AutomaticGameProfiles || activeGame != null); action.Padding = new Thickness(15, 8, 15, 8);
            var modePicker = ModePicker(data.BoostMode, data.AutomaticGameProfiles && !busy, SetBoostMode);
            host.Children.Add(Columns(new[] { 1.0, 1.0 }, Row(automatic, Inset(modePicker, 10)), Row(action, Inset(restore, 8)))); host.Children.Add(Gap(9));

            string gameName = CurrentGameLabel();
            string profileName = data.AutomaticGameProfiles ? sessions.RestorePending ? "Restore pending" : selection.IsSuppressed ? "Automatic boost paused" : profileDecision == null ? "Automatic selection" : profileDecision.Name : "Manual selection";
            string reason = data.AutomaticGameProfiles ? sessions.RestorePending ? "The previous profile still needs restoration. No replacement profile will start until recovery completes." : selection.IsSuppressed ? "This game is paused from automatic boosting. Press Boost detected game to resume." : profileDecision == null ? "Start a recognised game. The app will choose its profile and restore your settings when you finish." : profileDecision.Reason : "Your checked options will be used. Turn on automatic selection to let the game decide.";
            var reasonText = T(reason, 10, Muted); reasonText.MaxHeight = 29; reasonText.TextTrimming = TextTrimming.CharacterEllipsis; reasonText.ToolTip = reason;
            var gameLabel = Label("currentGame", gameName, 17, null, true); gameLabel.TextWrapping = TextWrapping.NoWrap; gameLabel.TextTrimming = TextTrimming.CharacterEllipsis; gameLabel.ToolTip = gameName;
            host.Children.Add(Card(Stack(Columns(new[] { 1.5, 1.0 }, gameLabel, T(profileName, 12, Accent, true)), Gap(7), reasonText), 12)); host.Children.Add(Gap(8));
            host.Children.Add(Label("sessionImpact", SessionImpact(), 10, Muted)); host.Children.Add(Gap(7));
            var modeOptions = SmallButton("Customise modes", ShowModeCustomization); modeOptions.Tag = "customize-mode"; modeOptions.IsEnabled = !busy;
            host.Children.Add(Columns(new[] { 1.0, 1.0 }, Row(T(data.AutomaticGameProfiles ? "Automatic mode tweaks" : "Choose your settings", 12, null, true), Inset(modeOptions, 12)), Label("selectedTweaks", SelectionSummary(), 10, Muted)));
            host.Children.Add(Gap(5));
            string editingMode = EffectiveModeId();
            string editingNote = data.AutomaticGameProfiles
                ? "Editing " + BoostModes.Get(editingMode).Name + (activeGame == null ? "" : " for " + activeGame.Name + (editingMode != data.BoostMode ? " (game override)" : "")) + ". These selections run automatically when a game is detected; edits apply to the next boost."
                : "Manual selections apply when you boost. Each automatic mode keeps its own selections.";
            host.Children.Add(T(editingNote, 10, Muted)); host.Children.Add(Gap(7));
            var search = new TextBox { Text = tweakSearch, MaxLength = 100, Width = 260, Padding = new Thickness(8), Foreground = Text, Background = Brush("#111111"), BorderBrush = Brush("#555555"), Tag = "tweak-search", ToolTip = "Search this tab by tweak name, details or executable name; use All to search every tweak" };
            System.Windows.Automation.AutomationProperties.SetName(search, "Search tweaks");
            var searchHost = new Grid { Width = 260 }; searchHost.Children.Add(search);
            var hint = T("Search tweaks…", 11, Muted); hint.Margin = new Thickness(10, 0, 0, 0); hint.VerticalAlignment = VerticalAlignment.Center; hint.IsHitTestVisible = false; hint.Visibility = String.IsNullOrEmpty(tweakSearch) ? Visibility.Visible : Visibility.Collapsed; searchHost.Children.Add(hint);
            var shown = T("", 10, Muted); shown.VerticalAlignment = VerticalAlignment.Center;
            var keep = SmallButton("Keep apps running", ShowKeepApps); keep.Tag = "keep-apps";
            host.Children.Add(Row(searchHost, Inset(shown, 12, 12), keep)); host.Children.Add(Gap(8));
            var allTweaks = new UniformGrid { Columns = 4, Tag = "all-tweaks" };
            Action filter = null;
            var categoryTabs = CreateTweakTabs(tweakCategory, "tweak-tabs", category => { tweakCategory = category; filter(); });
            host.Children.Add(categoryTabs);
            filter = () => {
                var preferences = EditablePreferences();
                var definitions = AutomaticPolicy.Filter(tweakSearch, tweakCategory, preferences); allTweaks.Children.Clear();
                allTweaks.Rows = Math.Max(1, (definitions.Count + 3) / 4); allTweaks.Height = allTweaks.Rows * 30;
                foreach (var definition in definitions) allTweaks.Children.Add(TweakControl(definition, filter));
                UpdateTweakTabCounts(categoryTabs, preferences);
                shown.Text = definitions.Count + " shown";
                Set("selectedTweaks", SelectionSummary());
            };
            search.TextChanged += (s, e) => { tweakSearch = search.Text; hint.Visibility = String.IsNullOrEmpty(tweakSearch) ? Visibility.Visible : Visibility.Collapsed; filter(); };
            filter();
            host.Children.Add(allTweaks); host.Children.Add(Gap(8));

            var recommended = B("Manual recommended", Recommended); recommended.IsEnabled = !busy && !boost.Active; recommended.Padding = new Thickness(11, 8, 11, 8);
            var games = B("Games", ShowGames); games.Padding = new Thickness(11, 8, 11, 8);
            var apps = B("Other apps", ShowOtherApps); apps.Padding = new Thickness(11, 8, 11, 8);
            var activity = B("Activity", ShowActivity); activity.Padding = new Thickness(11, 8, 11, 8);
            var competitive = B("Competitive setup", ShowCompetitiveSetup); competitive.Padding = new Thickness(11, 8, 11, 8); competitive.Tag = "competitive-setup";
            var buttons = Row(games, Inset(apps, 7), Inset(activity, 7), Inset(competitive, 7), Inset(recommended, 7));
            if (!WindowsTweaks.IsAdministrator)
            {
                var admin = B("Administrator", RestartElevated); admin.Padding = new Thickness(11, 8, 11, 8); admin.IsEnabled = !busy; buttons.Children.Add(Inset(admin, 7));
            }
            host.Children.Add(buttons); host.Children.Add(Gap(9));
            var performance = SmallButton("Performance & FPS", ShowPerformance); performance.Tag = "performance";
            var performanceLabel = Label("performanceStatus", performanceStatus, 10, Muted); performanceLabel.TextWrapping = TextWrapping.NoWrap;
            performanceLabel.TextTrimming = TextTrimming.CharacterEllipsis; performanceLabel.MaxWidth = 640; performanceLabel.VerticalAlignment = VerticalAlignment.Center;
            host.Children.Add(Row(performance, Inset(performanceLabel, 12))); host.Children.Add(Gap(9));
            host.Children.Add(Label("detected", "Detecting games automatically…", 10, Muted));
            host.Children.Add(Gap(4)); host.Children.Add(T("Ctrl + Alt + F11  Boost     ·     Ctrl + Alt + F12  Restore     ·     Profile choices are rules, not measured FPS gains.", 9, Muted));
        }

        // Shown before a boost, never during one, so the Windows permission prompt can't interrupt a game.
        private UIElement AdministratorBanner()
        {
            bool administrator = administratorPreview ?? (inspectionOnly || WindowsTweaks.IsAdministrator);
            if (administrator || boost.Active || busy || exiting) return null;
            var needed = TweakCatalog.AdministratorOptions(EditablePreferences());
            if (needed.Count == 0) return null;
            string signature = AdministratorPromptSignature(needed);
            if (data.AdministratorPromptDismissed == signature) return null;
            string names = String.Join(", ", needed.Select(o => o.Title));
            var title = T(needed.Count + (needed.Count == 1 ? " selected control needs" : " selected controls need") + " Administrator: " + names + ".", 13, Text, true);
            title.TextWrapping = TextWrapping.Wrap; title.Tag = "administrator-banner-title";
            var detail = T("Without it, they're skipped and nothing is changed. Restart as Administrator now, before you start a game.", 11, Muted); detail.TextWrapping = TextWrapping.Wrap;
            var restart = SmallButton("Restart as Administrator", RestartElevated); restart.Tag = "administrator-restart"; restart.IsEnabled = !busy;
            var later = SmallButton("Not now", () => { data.AdministratorPromptDismissed = signature; Save(); SetStatus("Administrator reminder hidden until this mode's selection changes."); Navigate(page); });
            later.Tag = "administrator-not-now"; later.Margin = new Thickness(8, 0, 0, 0);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 9, 0, 0) };
            actions.Children.Add(restart); actions.Children.Add(later);
            var card = Card(Stack(title, Gap(4), detail, actions), 14);
            card.Tag = "administrator-banner";
            System.Windows.Automation.AutomationProperties.SetName(card, "Administrator needed for " + names);
            return card;
        }
        private string AdministratorPromptSignature(IEnumerable<TweakDefinition> needed)
        { return (data.AutomaticGameProfiles ? EffectiveModeId() : "manual") + "|" + String.Join(",", needed.Select(o => o.Id).OrderBy(id => id, StringComparer.Ordinal)); }
        private string SelectionSummary()
        {
            var preferences = EditablePreferences();
            int custom = preferences.SuspendApps ? preferences.BackgroundApps.Count(n => !TweakCatalog.IsKnownApp(n)) : 0;
            return TweakCatalog.Options.Count(o => o.Read(preferences)) + " selected" + (custom > 0 ? " + " + custom + " custom apps" : "") + " / " + TweakCatalog.Options.Count;
        }
        private UIElement TweakControl(TweakDefinition definition, Action refresh)
        {
            var title = T(definition.Title, 11, Text, false); title.TextWrapping = TextWrapping.NoWrap; title.TextTrimming = TextTrimming.CharacterEllipsis;
            bool automaticChoice = data.AutomaticGameProfiles;
            string modeId = EffectiveModeId();
            string detail = definition.Title + "\n" + definition.Description;
            if (definition.PerformanceReason != definition.Description) detail += "\nGame relevance: " + definition.PerformanceReason;
            if (automaticChoice) detail += "\nRuns automatically with " + BoostModes.Get(modeId).Name + " when selected. Click to save this mode's choice.";
            bool available = true;
            var windowsSetting = WindowsSettingsCatalog.Options.FirstOrDefault(setting => setting.Id == definition.Id);
            if (windowsSetting != null) { string state = WindowsSettingsTweaks.GetAvailability(windowsSetting); detail += "\n" + state; }
            if (!String.IsNullOrEmpty(definition.SourceUrl)) detail += "\nSource: " + definition.SourceUrl;
            if (!String.IsNullOrEmpty(definition.ServiceName)) { string state = ServiceTargets.Availability(definition.ServiceName); available = state == "Available"; if (!available) detail = state + "\n" + detail; }
            bool editable = CanEditMode && (automaticChoice || available);
            var check = new CheckBox { Content = title, IsChecked = definition.Read(EditablePreferences()), Tag = definition.Id, Margin = new Thickness(0), VerticalAlignment = VerticalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
                IsEnabled = editable, IsHitTestVisible = editable, Focusable = editable, ToolTip = detail };
            System.Windows.Automation.AutomationProperties.SetName(check, definition.Title + (automaticChoice ? " in " + BoostModes.Get(modeId).Name : " in manual settings"));
            OnToggle(check, () => {
                if (!CanEditMode || automaticChoice != data.AutomaticGameProfiles || (automaticChoice && modeId != EffectiveModeId()))
                { check.IsChecked = definition.Read(EditablePreferences()); check.IsEnabled = CanEditMode; SetStatus("Restore the current boost before editing. Changes apply to the selected mode only."); return; }
                bool enabled = check.IsChecked == true;
                if (definition.Irreversible && enabled && !Confirm("Clearing the clipboard discards its current contents at each boost using these settings. Enable this option?", "Clear clipboard"))
                { check.IsChecked = definition.Read(EditablePreferences()); return; }
                try
                {
                    CommitTweakChoice(definition.Id, enabled);
                    if (refresh != null) refresh();
                    SetStatus(automaticChoice ? BoostModes.Get(modeId).Name + " choice saved. It runs automatically on the next game boost; Keep apps running exceptions take precedence." : "Manual tweak choice saved.");
                }
                catch (Exception error) { check.IsChecked = definition.Read(EditablePreferences()); Error(error); }
            });
            return new Border { Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 5, 3), Background = Brush("#111111"), BorderBrush = Brush("#333333"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(0), Child = check, ToolTip = detail };
        }
        private void Recommended()
        {
            if (busy || boost.Active) { SetStatus("Restore the current boost before changing manual settings."); return; }
            try { CommitRecommendedSelection(); }
            catch (Exception error) { Navigate(page); Error(error); return; }
            Navigate("Booster");
            SetStatus("Manual recommended settings selected. Enable automatic selection to let each game choose its profile.");
        }

        private Window NewDialog(string title, double width = 780, double height = 530)
        {
            var dialog = new Window { Title = title, Width = width, Height = height, MinWidth = width, MinHeight = height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Brush("#000000"), Foreground = Text, FontFamily = Window.FontFamily, Resources = Window.Resources };
            if (Window.IsLoaded) dialog.Owner = Window;
            dialog.SourceInitialized += (s, e) => {
                try { var handle = new System.Windows.Interop.WindowInteropHelper(dialog).Handle; int square = 1, dark = 1; DwmSetWindowAttribute(handle, 33, ref square, 4); DwmSetWindowAttribute(handle, 20, ref dark, 4); } catch { }
            };
            return dialog;
        }
        private Button SmallButton(string title, Action action)
        { var button = B(title, action); button.Padding = new Thickness(10, 7, 10, 7); return button; }
        private static TextBlock OneLine(string text, double size = 11, System.Windows.Media.Brush colour = null)
        { var label = T(text, size, colour); label.TextWrapping = TextWrapping.NoWrap; label.TextTrimming = TextTrimming.CharacterEllipsis; label.ToolTip = text; return label; }

        private void ShowCompetitiveSetup()
        { CreateCompetitiveSetupDialog().ShowDialog(); }

        private Window CreateCompetitiveSetupDialog()
        {
            var dialog = NewDialog("Competitive setup — guided settings"); dialog.Tag = "competitive-setup-dialog";
            int pageNumber = 0;
            var steps = new[] {
                new { Title = "Windows Game Mode", Detail = "Turn Game Mode on in Windows Gaming settings. Windows can prioritise processes associated with your game.", Note = "Manual Windows setting · Set before launching your game.", Action = "Open Game Mode", Target = "ms-settings:gaming-gamemode", Source = "NVIDIA source", Url = "https://www.nvidia.com/en-us/geforce/guides/system-latency-optimization-guide/", ExtraSource = "", ExtraUrl = "" },
                new { Title = "Background gameplay recording", Detail = "Review Record what happened in Captures. Turn it off if you do not need Windows to keep a background gameplay replay.", Note = "Manual Windows setting · Background replay is unavailable while off.", Action = "Open Captures", Target = "ms-settings:gaming-gamedvr", Source = "Microsoft source", Url = "https://support.xbox.com/en-US/help/games-apps/game-setup-and-play/adjust-capture-settings-windows-10", ExtraSource = "", ExtraUrl = "" },
                new { Title = "Optimizations for windowed games", Detail = "On Windows 11, enable this for compatible DirectX 10 / 11 games running in windowed or borderless mode to reduce frame latency.", Note = "Manual Windows setting · Restart the game after changing it.", Action = "Open Graphics", Target = "ms-settings:display-advancedgraphics-default", Source = "Microsoft source", Url = "https://support.microsoft.com/en-us/windows/hardware/display-graphics/optimizations-for-windowed-games-in-windows-11", ExtraSource = "", ExtraUrl = "" },
                new { Title = "NVIDIA Reflex", Detail = "In a supported game's video settings, choose NVIDIA Reflex Low Latency: On. It can reduce input latency when supported by the game and GPU.", Note = "Manual in-game setting · Follow the official guide; there is no Windows-wide switch.", Action = "Open NVIDIA guide", Target = "https://www.nvidia.com/en-us/geforce/guides/system-latency-optimization-guide/", Source = "", Url = "", ExtraSource = "", ExtraUrl = "" },
                new { Title = "Hardware-accelerated GPU scheduling", Detail = "Optional per-game test: compare On and Off. Epic recommends On for Fortnite; Halo documents cases helped by Off, so it is not universally better.", Note = "Manual Windows setting · Available on supported hardware · Restart Windows if prompted.", Action = "Open Graphics", Target = "ms-settings:display-advancedgraphics-default", Source = "Fortnite source", Url = "https://www.epicgames.com/help/c-34254770/c-38015632/pcfortnite-a25544495", ExtraSource = "Halo caveat", ExtraUrl = "https://support.halowaypoint.com/hc/en-us/articles/4410503691796-Halo-Infinite-Multiplayer-Known-Issues" },
                new { Title = "Do not disturb", Detail = "On Windows 11, review the automatic Do not disturb rule for playing a game. Windows 10 calls this Focus assist. Keep priority calls and alarms available if you need them.", Note = "Manual Windows setting · Reduces interruptions; no FPS gain is claimed.", Action = "Open notification settings", Target = Environment.OSVersion.Version.Build >= 22000 ? "ms-settings:notifications" : "ms-settings:quiethours", Source = "Microsoft source", Url = "https://support.microsoft.com/en-us/windows/experience/notifications-and-do-not-disturb-in-windows", ExtraSource = "", ExtraUrl = "" },
                new { Title = "Steam background downloads", Detail = "In Steam > Settings > Downloads, leave Allow downloads during gameplay off. Review individual game overrides too. This helps keep Steam downloads from competing with your game connection.", Note = "Manual Steam preference · Does not suspend Steam, Steam Input or game authentication.", Action = "Open Steam instructions", Target = "https://help.steampowered.com/en/faqs/view/4F9E-6328-E9B8-47F9", Source = "", Url = "", ExtraSource = "", ExtraUrl = "" }
            };
            Action render = null;
            render = () => {
                int pages = (steps.Length + 1) / 2;
                var panel = Stack(T("Competitive setup", 19, null, true), Gap(5), T("Guided settings to review in Windows or your game. These are manual actions, not applied by Boost or counted as automatic tweaks.", 11, Muted), Gap(12));
                foreach (var step in steps.Skip(pageNumber * 2).Take(2))
                {
                    var captured = step;
                    var actions = Row(SmallButton(step.Action, () => Open(captured.Target)));
                    if (!String.IsNullOrEmpty(step.Url)) actions.Children.Add(Inset(SmallButton(step.Source, () => Open(captured.Url)), 8));
                    if (!String.IsNullOrEmpty(step.ExtraUrl)) actions.Children.Add(Inset(SmallButton(step.ExtraSource, () => Open(captured.ExtraUrl)), 8));
                    var card = Card(Stack(T(step.Title, 13, null, true), Gap(5), T(step.Detail, 11, Text), Gap(5), T(step.Note, 10, Muted), Gap(8), actions), 12);
                    card.Height = 156; card.Tag = "competitive-guide-step"; panel.Children.Add(card); panel.Children.Add(Gap(10));
                }
                var previous = SmallButton("← Previous", () => { pageNumber--; render(); }); previous.IsEnabled = pageNumber > 0; previous.Tag = "competitive-guide-previous";
                var next = SmallButton("Next →", () => { pageNumber++; render(); }); next.IsEnabled = pageNumber + 1 < pages; next.Tag = "competitive-guide-next";
                panel.Children.Add(Gap(4)); panel.Children.Add(Row(previous, Inset(T((pageNumber + 1) + " / " + pages, 11, Muted), 14, 14), next, Inset(SmallButton("Close", () => dialog.Close()), 16)));
                dialog.Content = new Border { Padding = new Thickness(22), Child = panel };
            };
            render(); return dialog;
        }

        private void ShowGames()
        {
            if (gamesDialog != null) { gamesDialog.Activate(); return; }
            gamesDialog = NewDialog("Games — detection and automatic modes", 900, 650); gamesDialog.Closed += (s, e) => gamesDialog = null;
            RefreshGamesDialog(); gamesDialog.ShowDialog();
        }
        private bool CanEditGameLibrary { get { return !busy && !boost.Active && !closing && !exiting && !exitRequested; } }
        private void RefreshGamesDialog()
        {
            if (gamesDialog == null) return;
            var panel = Stack(T("Games", 19, null, true), Gap(5), T("Add or correct gameplay executables. Choose a mode per game, or use the default mode from Booster.", 11, Muted), Gap(12));
            var add = SmallButton("Add .exe", AddGame); var discover = SmallButton("Find installed games", DiscoverGames); add.IsEnabled = discover.IsEnabled = !busy && !boost.Active;
            panel.Children.Add(Row(add, Inset(discover, 8))); panel.Children.Add(Gap(12));
            if (!data.AutomaticGameProfiles)
            {
                var auto = new CheckBox { Content = T("Auto-boost my manual selections", 11), IsChecked = data.Preferences.AutoBoost, IsEnabled = !busy && !boost.Active };
                OnToggle(auto, () => { if (!CanEditGameLibrary) { auto.IsChecked = data.Preferences.AutoBoost; return; } if (data.Preferences.AutoBoost == (auto.IsChecked == true)) return; data.Preferences.AutoBoost = auto.IsChecked == true; Save(); }); panel.Children.Add(auto); panel.Children.Add(Gap(5));
            }
            var ordered = data.Games.OrderBy(g => g.Name).ToList(); int pages = Math.Max(1, (ordered.Count + 4) / 5); gamesDialogPage = Math.Max(0, Math.Min(gamesDialogPage, pages - 1));
            if (ordered.Count == 0) panel.Children.Add(T("No extra executables tracked yet. Automatic recognised-game detection remains available.", 12, Muted));
            foreach (var game in ordered.Skip(gamesDialogPage * 5).Take(5))
            {
                var captured = game;
                var choose = new RadioButton { Content = OneLine(game.Name, 11, Text), GroupName = "BoostTarget", IsChecked = selectedGameId == game.Id, Foreground = Text, IsEnabled = !busy && !boost.Active };
                choose.Checked += (s, e) => { selectedGameId = captured.Id; RefreshGamesDialog(); };
                var set = SmallButton("Set .exe", () => {
                    if (!CanEditGameLibrary) return;
                    var dialog = new OpenFileDialog { Filter = "Executable (*.exe)|*.exe", CheckFileExists = true };
                    if (dialog.ShowDialog(gamesDialog) == true && CanEditGameLibrary && !RefuseProtectedGame(dialog.FileName)) { string previousPath = captured.Executable; captured.Executable = dialog.FileName; try { Save(); } catch { captured.Executable = previousPath; throw; } MoveGpuPreference(previousPath, captured.Executable); RefreshGamesDialog(); }
                }); set.Tag = "game-set-exe-" + game.Id;
                var remove = SmallButton("Remove", () => {
                    if (!CanEditGameLibrary) return;
                    int index = data.Games.IndexOf(captured); if (index < 0) return;
                    data.Games.RemoveAt(index); try { Save(); } catch { data.Games.Insert(index, captured); throw; }
                    ReleaseGpuPreference(captured.Executable); RefreshGamesDialog();
                }); remove.Tag = "game-remove-" + game.Id; set.IsEnabled = remove.IsEnabled = CanEditGameLibrary;
                var details = Stack(choose, Gap(3), OneLine(String.IsNullOrEmpty(game.Executable) ? "Choose a gameplay .exe" : game.Executable, 9, Muted));
                var gpu = GpuPreferenceCheck(captured); if (gpu != null) { details.Children.Add(Gap(4)); details.Children.Add(gpu); }
                panel.Children.Add(Columns(new[] { 3.0, 3.1 }, details, Row(GameModeOverridePicker(captured), Inset(set, 8), Inset(remove, 6)))); panel.Children.Add(Gap(18));
            }
            panel.Children.Add(Gap(6));
            var previous = SmallButton("← Previous", () => { gamesDialogPage--; RefreshGamesDialog(); }); previous.IsEnabled = gamesDialogPage > 0;
            var next = SmallButton("Next →", () => { gamesDialogPage++; RefreshGamesDialog(); }); next.IsEnabled = gamesDialogPage + 1 < pages;
            var launch = SmallButton("Boost & launch selected", () => { gamesDialog.Close(); BeginBoost(true); }); launch.IsEnabled = !busy && !boost.Active && data.Games.Any(g => g.Id == selectedGameId);
            panel.Children.Add(Row(previous, Inset(T((gamesDialogPage + 1) + " / " + pages, 11, Muted), 14, 14), next, Inset(launch, 16), Inset(SmallButton("Close", () => gamesDialog.Close()), 8)));
            gamesDialog.Content = new Border { Padding = new Thickness(22), Child = panel };
        }
        // Per-game graphics preference. Shown only when Windows reports more than one graphics adapter.
        private UIElement GpuPreferenceCheck(Game game)
        {
            bool choice = gpuChoicePreview ?? (!inspectionOnly && GraphicsAdapters.HasChoice);
            if (!choice || !GpuPreferences.ValidExecutable(game.Executable)) return null;
            bool enabled;
            try { enabled = Gpu.IsEnabled(game.Executable); } catch (Exception error) { store.Log("Graphics preference could not be read: " + error.Message); enabled = false; }
            var check = new CheckBox { Content = T("Use the high-performance GPU", 10, Text), IsChecked = enabled, IsEnabled = CanEditGameLibrary, Tag = "game-gpu-" + game.Id,
                ToolTip = "Sets Windows' graphics preference for this game to High performance (Settings > System > Display > Graphics). Windows applies it the next time the game starts. Unticking, removing the game or uninstalling the app puts back the previous choice." };
            System.Windows.Automation.AutomationProperties.SetName(check, "Use the high-performance GPU for " + game.Name);
            OnToggle(check, () => {
                if (!CanEditGameLibrary) { RefreshGamesDialog(); return; }
                try
                {
                    if (check.IsChecked == true) { Gpu.Enable(game.Executable); store.Log(game.Name + ": graphics preference set to High performance."); SetStatus(game.Name + " will use the high-performance GPU from its next start."); }
                    else { string message = Gpu.Disable(game.Executable); if (message != null) store.Log(message); SetStatus(game.Name + ": graphics preference put back. Applies from its next start."); }
                }
                catch (Exception error) { Error(error); }
                RefreshGamesDialog();
            });
            return check;
        }
        private void ReleaseGpuPreference(string executable)
        {
            if (!GpuPreferences.ValidExecutable(executable)) return;
            try { string message = Gpu.Disable(executable); if (message != null) store.Log(message); }
            catch (Exception error) { store.Log("Graphics preference not put back: " + error.Message); SetStatus("The game was removed, but its graphics preference couldn't be put back. Check Settings > System > Display > Graphics."); }
        }
        private void MoveGpuPreference(string previous, string current)
        {
            if (!GpuPreferences.ValidExecutable(previous) || String.Equals(previous, current, StringComparison.OrdinalIgnoreCase)) return;
            bool was;
            try { was = Gpu.IsEnabled(previous); } catch (Exception) { was = false; }
            ReleaseGpuPreference(previous);
            if (was && GpuPreferences.ValidExecutable(current))
            {
                try { Gpu.Enable(current); store.Log("Graphics preference moved to " + current + "."); }
                catch (Exception error) { store.Log("Graphics preference not moved: " + error.Message); }
            }
        }
        private void ShowOtherApps()
        {
            data.NormalizeModes();
            string modeId = EffectiveModeId(); bool automatic = data.AutomaticGameProfiles;
            var dialog = NewDialog("Other apps — " + (automatic ? BoostModes.Get(modeId).Name : "manual selection"), 730, 460); int pageNumber = 0; Action render = null;
            render = () => {
                var apps = WindowsSystem.GetApps().Where(a => !TweakCatalog.IsKnownApp(a.Name)).ToList(); int pages = Math.Max(1, (apps.Count + 6) / 7); pageNumber = Math.Max(0, Math.Min(pageNumber, pages - 1));
                var panel = Stack(T("Other open apps", 19, null, true), Gap(7), T(automatic ? "Additional apps selected here join " + BoostModes.Get(modeId).Name + " only. Keep apps running and foreground protection take precedence. Open also preserves visible app windows. Restore before editing." : "Selected apps pause during boosts and resume on restore. Leave chat, music and downloads running if you use them.", 11, Muted), Gap(13));
                if (apps.Count == 0) panel.Children.Add(T("No additional eligible apps are accessible in this session.", 12, Muted));
                foreach (var app in apps.Skip(pageNumber * 7).Take(7))
                {
                    string name = app.Name;
                    var check = new CheckBox { Content = name + "  ·  " + app.MemoryMb.ToString("0") + " MB", IsChecked = automatic ? data.ModeCustomizations[modeId].BackgroundApps.Contains(name, StringComparer.OrdinalIgnoreCase) : data.Preferences.SuspendApps && data.Preferences.BackgroundApps.Contains(name, StringComparer.OrdinalIgnoreCase), IsEnabled = CanEditMode, Margin = new Thickness(0, 8, 0, 8) };
                    check.Click += (s, e) => {
                        if (!CanEditMode) { render(); return; }
                        if (automatic)
                        {
                            var previousCustomization = data.ModeCustomizations[modeId]; var updated = previousCustomization.Clone();
                            updated.BackgroundApps.RemoveAll(n => String.Equals(n, name, StringComparison.OrdinalIgnoreCase));
                            if (check.IsChecked == true) updated.BackgroundApps.Add(name);
                            try { data.ModeCustomizations[modeId] = updated; Save(); }
                            catch (Exception error) { data.ModeCustomizations[modeId] = previousCustomization; Error(error); render(); return; }
                            profileDecision = DecideAutomatic(activeGame);
                        }
                        else
                        {
                            data.Preferences.BackgroundApps.RemoveAll(n => String.Equals(n, name, StringComparison.OrdinalIgnoreCase));
                            if (check.IsChecked == true) { data.Preferences.BackgroundApps.Add(name); data.Preferences.SuspendApps = true; }
                            Save();
                        }
                        Set("selectedTweaks", SelectionSummary());
                    }; panel.Children.Add(check);
                }
                var previous = SmallButton("← Previous", () => { pageNumber--; render(); }); previous.IsEnabled = pageNumber > 0;
                var next = SmallButton("Next →", () => { pageNumber++; render(); }); next.IsEnabled = pageNumber + 1 < pages;
                panel.Children.Add(Gap(16)); panel.Children.Add(Row(previous, Inset(T((pageNumber + 1) + " / " + pages, 11, Muted), 14, 14), next, Inset(SmallButton("Refresh", render), 12), Inset(SmallButton("Close", () => dialog.Close()), 8)));
                dialog.Content = new Border { Padding = new Thickness(22), Child = panel };
            }; render(); dialog.ShowDialog();
        }
        private void ShowActivity()
        {
            var dialog = NewDialog("Booster activity", 900, 500); int pageNumber = 0; Action render = null;
            render = () => {
                var lines = store.RecentActivity(); int pages = Math.Max(1, (lines.Length + 11) / 12); pageNumber = Math.Max(0, Math.Min(pageNumber, pages - 1));
                var panel = Stack(T("Activity", 19, null, true), Gap(13));
                foreach (string line in lines.Skip(pageNumber * 12).Take(12)) { panel.Children.Add(OneLine(line, 10, Muted)); panel.Children.Add(Gap(9)); }
                var previous = SmallButton("← Newer", () => { pageNumber--; render(); }); previous.IsEnabled = pageNumber > 0;
                var next = SmallButton("Older →", () => { pageNumber++; render(); }); next.IsEnabled = pageNumber + 1 < pages;
                panel.Children.Add(Gap(10)); panel.Children.Add(Row(previous, Inset(T((pageNumber + 1) + " / " + pages, 11, Muted), 14, 14), next, Inset(SmallButton("Refresh", render), 12), Inset(SmallButton("Close", () => dialog.Close()), 8)));
                dialog.Content = new Border { Padding = new Thickness(22), Child = panel };
            }; render(); dialog.ShowDialog();
        }
        private async void DiscoverGames()
        {
            if (busy || boost.Active) return; busy = true; RefreshGamesDialog(); SetStatus("Reading installed Steam and Epic manifests…");
            try
            {
                var found = await Task.Run(() => GameLibrary.Discover()); int added = 0;
                foreach (var game in found) if (!GameLibrary.IsProtectedExecutable(game.Executable) && !data.Games.Any(g => g.Id == game.Id || (!String.IsNullOrEmpty(game.Executable) && String.Equals(g.Executable, game.Executable, StringComparison.OrdinalIgnoreCase)))) { data.Games.Add(game); added++; }
                Save(); SetStatus(added + " extra game(s) added. Confirm their gameplay executables.");
            }
            catch (Exception error) { Error(error); }
            finally { busy = false; RefreshGamesDialog(); if (page == "Booster") Navigate(page); if (exitRequested) ExitApplication(); else if (restoreQueued) { restoreQueued = false; RequestRestore(); } }
        }
        private void AddGame()
        {
            if (busy || boost.Active) return;
            var dialog = new OpenFileDialog { Title = "Choose the actual game executable", Filter = "Executable (*.exe)|*.exe", CheckFileExists = true };
            if (dialog.ShowDialog(gamesDialog ?? Window) != true) return;
            if (!CanEditGameLibrary || RefuseProtectedGame(dialog.FileName)) return;
            if (!data.Games.Any(g => String.Equals(g.Executable, dialog.FileName, StringComparison.OrdinalIgnoreCase))) data.Games.Add(new Game { Id = Guid.NewGuid().ToString("N"), Name = Path.GetFileNameWithoutExtension(dialog.FileName), Executable = dialog.FileName, Platform = "Manual" });
            Save(); RefreshGamesDialog(); Navigate("Booster");
        }
        // M3: protected/system programs (cmd.exe, explorer.exe, launchers, anything in the Windows folder) are never games.
        private bool RefuseProtectedGame(string path)
        {
            string refusal = GameLibrary.ProtectedGameRefusal(path);
            if (refusal == null) return false;
            SetStatus(refusal); store.Log(refusal);
            if (!inspectionOnly) MessageBox.Show(gamesDialog ?? Window, refusal, "Not a game", MessageBoxButton.OK, MessageBoxImage.Information);
            return true;
        }
        private void RestartElevated() { Elevate(false); }
        private void Elevate(bool openRecovery)
        {
            if (inspectionOnly || busy) return; Save();
            using (var current = Process.GetCurrentProcess())
            {
                var info = new ProcessStartInfo(current.MainModule.FileName, "--wait-for " + current.Id + " " + current.StartTime.ToUniversalTime().Ticks + " --data-dir " + AppRuntime.QuoteArgument(store.DirectoryPath) + (openRecovery ? " --recovery" : "") + (openWindow ? " --open-window" : "")) { UseShellExecute = true, Verb = "runas" };
                RequestRestart(() => { using (var next = Process.Start(info)) if (next == null) throw new InvalidOperationException("The administrator session could not start."); }, true);
            }
        }

        private void RigPage()
        {
            CompactHeading("My rig", "Live readings and hardware summaries. No device-specific tweaks are applied.");
            host.Children.Add(Columns(new[] { 1.0, 1.0 }, Row(T("CPU  ", 11, Muted), Label("cpu", "—", 19, Accent, true)), Row(T("RAM  ", 11, Muted), Label("ram", "—", 19, null, true)))); host.Children.Add(Gap(9));
            var chart = new TelemetryChart { Samples = history, Height = 50 }; charts.Add(chart);
            host.Children.Add(Card(Stack(chart, Row(T("● CPU", 9, Accent), Inset(T("● Memory · recent samples", 9, Brush("#BBBBBB")), 14))), 8)); host.Children.Add(Gap(10));
            var scan = SmallButton(rigLoading ? "Scanning…" : rig == null ? "Scan hardware" : "Refresh hardware", ScanRig); scan.IsEnabled = !rigLoading;
            var export = SmallButton("Export full report", () => { if (rig == null) return; var dialog = new SaveFileDialog { Filter = "Text report (*.txt)|*.txt", FileName = "my-rig.txt" }; if (dialog.ShowDialog(Window) == true) File.WriteAllText(dialog.FileName, rig.Report()); }); export.IsEnabled = rig != null;
            host.Children.Add(Row(scan, Inset(export, 8))); host.Children.Add(Gap(10));
            if (rig == null) host.Children.Add(Card(T("Scan to show your CPU, graphics, drivers, memory, motherboard, displays and storage. My rig is informational; no device-specific tweaks are applied.", 12, Muted), 16));
            else
            {
                var summaries = new UniformGrid { Columns = 2, Rows = 4, Height = 264, Tag = "rig-summary" };
                foreach (var section in rig.Sections.Take(8))
                {
                    var panel = Stack(T(section.Title, 10, Accent, true), Gap(4));
                    foreach (string line in section.Lines.Take(2)) panel.Children.Add(OneLine(line, 10));
                    var card = Card(panel, 6); card.Margin = new Thickness(0, 0, 7, 7); card.ToolTip = String.Join(Environment.NewLine, section.Lines); summaries.Children.Add(card);
                }
                host.Children.Add(summaries);
                host.Children.Add(T(rig.Notes.Count > 0 ? "Some details were unavailable. Detection notes and remaining details are in the full report." : "All remaining device details are included in the exported report.", 9, Muted));
            }
        }
        private async void ScanRig()
        {
            if (rigLoading) return; rigLoading = true; if (page == "My rig") Navigate(page);
            try { rig = await Task.Run(() => RigInfo.Scan()); SetStatus("Hardware scan complete. No settings changed."); }
            catch (Exception error) { Error(error); }
            finally { rigLoading = false; if (page == "My rig") Navigate(page); }
        }
    }
}
