using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace LawmurfTweaks
{
    public sealed partial class AppWindow
    {
        private const string NoActiveBoostImpact = "No active boost · selected controls are requests; applied results appear in Activity.";
        private string lastSessionImpact = NoActiveBoostImpact;
        private bool lastSessionImpactActive;
        private string SessionImpact()
        {
            // While busy the journal isn't read, but a cached line must never contradict whether a boost is running.
            if (busy || detecting || focusUpdating)
                return boost.Active == lastSessionImpactActive ? lastSessionImpact
                    : boost.Active ? "Boost active · applied results appear in Activity." : NoActiveBoostImpact;
            lastSessionImpact = sessions.ReadJournal(journal => {
                lastSessionImpactActive = journal != null;
                if (journal == null) return NoActiveBoostImpact;
                var applied = journal.Tweaks.Where(t => t.ApplyCompleted && !t.NoChange).ToList();
                int paused = applied.Where(t => t.Key == "suspend").Select(t => t.Pid + "@" + t.StartTicks).Distinct().Count();
                int managed = applied.Where(t => BackgroundResourceTweaks.IsKey(t.Key)).Select(t => t.Pid + "@" + t.StartTicks).Distinct().Count();
                string result = "Live session · " + paused + " process(es) paused · " + managed + " running process(es) under resource controls";
                int windowsPreferences = applied.Count(t => t.Key == "windows-setting");
                if (windowsPreferences > 0) result += " · " + windowsPreferences + " Windows preference(s)";
                var ram = boost.LastRamOptimization;
                if (ram != null && ram.MeasuredProcesses > 0) result += " · " + ram.ReductionMb.ToString("0.00") + " MB working-set reduction";
                return result;
            });
            return lastSessionImpact;
        }
        private GameProfileDecision DecideAutomatic(Game game)
        {
            if (game != null)
            {
                var configured = data.Games.FirstOrDefault(g => !String.IsNullOrEmpty(g.Executable) && String.Equals(g.Executable, game.Executable, StringComparison.OrdinalIgnoreCase));
                if (configured != null) game = configured;
            }
            return AutomaticPolicy.Build(game, data.BoostMode, data.KeepApps, data.ModeCustomizations);
        }
        private Preferences EditablePreferences()
        {
            if (!data.AutomaticGameProfiles) return data.Preferences;
            if (boost.Active) return DisplayedPreferences();
            // Preview the selected mode before a game starts without creating
            // an automatic session or changing the idle decision.
            return DecideAutomatic(activeGame ?? new Game { Name = "General game preview" }).Options;
        }
        private void ShowKeepApps() { CreateKeepAppsDialog().ShowDialog(); }
        private Window CreateKeepAppsDialog()
        {
            var dialog = NewDialog("Keep apps running", 800, 650); dialog.Tag = "keep-apps";
            dialog.Closed += (s, e) => { profileDecision = DecideAutomatic(activeGame); Navigate(page); };
            var grid = new Grid { Margin = new Thickness(24) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); grid.RowDefinitions.Add(new RowDefinition()); grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var search = new TextBox { MaxLength = 100, Padding = new Thickness(10), Foreground = Text, Background = Brush("#111111"), BorderBrush = Brush("#555555"), Tag = "keep-apps-search" };
            System.Windows.Automation.AutomationProperties.SetName(search, "Search apps to keep running");
            grid.Children.Add(Stack(T("Keep apps running", 24, Text, true), Gap(8), T("Automatic modes leave these apps and their supported helpers alone. Restore an active boost before editing. Manual selections remain your choice.", 12, Muted), Gap(12), T("Search apps", 10, Muted), Gap(4), search, Gap(12)));
            var body = new StackPanel(); var scroll = new ScrollViewer { Content = body }; Grid.SetRow(scroll, 1); grid.Children.Add(scroll);
            Action render = () => {
                body.Children.Clear();
                foreach (var app in TweakCatalog.Options.Where(t => t.Category == "Apps" && (String.IsNullOrWhiteSpace(search.Text) || t.Title.IndexOf(search.Text, StringComparison.OrdinalIgnoreCase) >= 0 || t.ProcessNames.Any(n => n.IndexOf(search.Text, StringComparison.OrdinalIgnoreCase) >= 0))))
                {
                    var captured = app;
                    var check = new CheckBox { Content = T(app.Title.StartsWith("Pause ", StringComparison.Ordinal) ? app.Title.Substring(6) : app.Title, 12), IsChecked = app.ProcessNames.Any(n => data.KeepApps.Contains(n, StringComparer.OrdinalIgnoreCase)), IsEnabled = !busy && !boost.Active, MinHeight = 28, Margin = new Thickness(3), Tag = "keep-" + app.Id };
                    check.Click += (s, e) => {
                        if (busy || boost.Active) { check.IsChecked = captured.ProcessNames.Any(n => data.KeepApps.Contains(n, StringComparer.OrdinalIgnoreCase)); return; }
                        var previous = data.KeepApps.ToList();
                        data.KeepApps.RemoveAll(n => captured.ProcessNames.Contains(n, StringComparer.OrdinalIgnoreCase));
                        if (check.IsChecked == true) data.KeepApps.Add(captured.ProcessName);
                        try { Save(); } catch { data.KeepApps = previous; check.IsChecked = captured.ProcessNames.Any(n => previous.Contains(n, StringComparer.OrdinalIgnoreCase)); throw; }
                        SetStatus("Automatic app exception saved. Applies on the next boost.");
                    };
                    body.Children.Add(check);
                }
                if (body.Children.Count == 0) body.Children.Add(T("No matching apps.", 12, Muted));
            };
            search.TextChanged += (s, e) => render(); render();
            var done = SmallButton("Done", () => dialog.Close()); done.Tag = "keep-apps-done";
            Grid.SetRow(done, 2); done.Margin = new Thickness(0, 12, 0, 0); grid.Children.Add(done); dialog.Content = grid; return dialog;
        }
        private ComboBox GameModeOverridePicker(Game game)
        {
            string[] choices = { "Use default mode", "Open", "Performance", "Ultimate performance" };
            string[] ids = { "", BoostModes.Open, BoostModes.Performance, BoostModes.Ultimate };
            int selected = Array.FindIndex(ids, s => s == (game.BoostModeOverride ?? ""));
            var picker = new ComboBox { ItemsSource = choices, SelectedIndex = Math.Max(0, selected), Width = 180, IsEnabled = !busy && !boost.Active, Tag = "game-mode-" + game.Id };
            System.Windows.Automation.AutomationProperties.SetName(picker, "Automatic mode for " + game.Name);
            picker.SelectionChanged += (s, e) => {
                if (busy || boost.Active || picker.SelectedIndex < 0) return;
                string previous = game.BoostModeOverride; game.BoostModeOverride = ids[picker.SelectedIndex];
                try { Save(); } catch { game.BoostModeOverride = previous; throw; }
                profileDecision = DecideAutomatic(activeGame); SetStatus(game.Name + " mode saved. Applies on the next boost.");
            };
            return picker;
        }
    }
}
