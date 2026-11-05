using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace LawmurfTweaks
{
    public sealed partial class AppWindow
    {
        private string EffectiveModeId()
        { return DecideAutomatic(activeGame).ModeId ?? data.BoostMode; }

        private bool CanEditMode { get { return !busy && !boost.Active && !closing && !exiting && !exitRequested; } }
        private void ShowModeCustomization() { CreateModeCustomizationDialog(EffectiveModeId()).ShowDialog(); }
        private void CommitAutomaticSelection(bool enabled)
        {
            bool previous = data.AutomaticGameProfiles;
            try { data.AutomaticGameProfiles = enabled; Save(); }
            catch { data.AutomaticGameProfiles = previous; throw; }
            selection.ClearSuppression();
        }
        private void CommitRecommendedSelection()
        {
            if (!CanEditMode) throw new InvalidOperationException("Restore the current boost before changing manual settings.");
            bool previousAutomatic = data.AutomaticGameProfiles;
            var previousPreferences = data.Preferences;
            try { data.AutomaticGameProfiles = false; data.Preferences = TweakCatalog.ApplyRecommended(previousPreferences); Save(); }
            catch { data.AutomaticGameProfiles = previousAutomatic; data.Preferences = previousPreferences; throw; }
        }
        private void CommitModeCustomizations(Dictionary<string, ModeCustomization> updated)
        {
            if (!CanEditMode) throw new InvalidOperationException("Restore the current boost before saving mode choices.");
            if (updated == null) throw new ArgumentNullException("updated");
            var previous = data.ModeCustomizations;
            try
            {
                data.ModeCustomizations = updated.ToDictionary(pair => pair.Key, pair => pair.Value == null ? new ModeCustomization() : pair.Value.Clone());
                data.NormalizeModes(); Save();
            }
            catch { data.ModeCustomizations = previous; throw; }
        }

        private void CommitTweakChoice(string id, bool enabled)
        {
            if (!CanEditMode) throw new InvalidOperationException("Restore the current boost before changing tweaks.");
            var option = TweakCatalog.Options.FirstOrDefault(item => item.Id == id);
            if (option == null) throw new InvalidOperationException("Unknown tweak choice.");
            if (data.AutomaticGameProfiles)
            {
                data.NormalizeModes();
                string modeId = EffectiveModeId();
                var updated = data.ModeCustomizations.ToDictionary(pair => pair.Key, pair => pair.Value.Clone());
                updated[modeId].Set(id, enabled);
                CommitModeCustomizations(updated);
                profileDecision = DecideAutomatic(activeGame);
            }
            else
            {
                var previous = data.Preferences;
                var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
                var updated = serializer.Deserialize<Preferences>(serializer.Serialize(previous));
                option.Write(updated, enabled);
                try { data.Preferences = updated; Save(); }
                catch { data.Preferences = previous; throw; }
            }
        }

        private Window CreateModeCustomizationDialog(string requestedMode)
        {
            var dialog = NewDialog("Customise automatic modes", 940, 700); dialog.Tag = "mode-customization";
            data.NormalizeModes();
            string modeId = BoostModes.Normalize(requestedMode);
            var drafts = data.ModeCustomizations.ToDictionary(pair => pair.Key, pair => pair.Value.Clone());
            var previewGame = new Game { Name = activeGame == null ? "General game preview" : activeGame.Name, Executable = activeGame == null ? null : activeGame.Executable };
            string query = "", categoryName = "Game";
            var grid = new Grid { Margin = new Thickness(22) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition());
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var count = T("", 11, Muted);
            count.MaxWidth = 640; count.TextWrapping = TextWrapping.NoWrap; count.TextTrimming = TextTrimming.CharacterEllipsis;
            var note = T("Every tab is available in every automatic mode. Selected controls run on game detection. Explicit checks override the game's baseline; Keep apps running takes precedence. Restore before editing; saved choices apply on the next boost.", 11, Muted);
            var search = new TextBox { MaxLength = 100, Width = 280, Padding = new Thickness(8), Background = Brush("#111111"), Foreground = Text, BorderBrush = Brush("#555555"), Tag = "mode-tweak-search", ToolTip = "Search the selected tab by name, details or executable; choose All to search every control" };
            System.Windows.Automation.AutomationProperties.SetName(search, "Search mode controls");
            var list = new StackPanel();
            var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Tag = "mode-tweaks-scroll" };
            Grid.SetRow(scroll, 1); grid.Children.Add(scroll);
            Action render = null;
            TabControl categoryTabs = null;
            render = () => {
                var decision = AutomaticPolicy.Build(previewGame, modeId, null, drafts);
                var definitions = AutomaticPolicy.Filter(query, categoryName, decision.Options);
                list.Children.Clear();
                UpdateTweakTabCounts(categoryTabs, decision.Options);
                count.Text = BoostModes.Get(modeId).Name + " · " + decision.EnabledIds.Count + " selected · " + definitions.Count + " shown · " + previewGame.Name;
                foreach (var definition in definitions)
                {
                    var captured = definition;
                    string detail = definition.Description;
                    if (definition.PerformanceReason != definition.Description) detail += "\nGame relevance: " + definition.PerformanceReason;
                    var windowsSetting = WindowsSettingsCatalog.Options.FirstOrDefault(setting => setting.Id == definition.Id);
                    string availability = windowsSetting == null ? "" : WindowsSettingsTweaks.GetAvailability(windowsSetting);
                    if (windowsSetting != null) detail += "\n" + availability;
                    if (!String.IsNullOrEmpty(definition.SourceUrl)) detail += "\nSource: " + definition.SourceUrl;
                    if (!String.IsNullOrEmpty(definition.ServiceName)) detail += "\n" + WindowsTweaks.GetServiceAvailability(definition.ServiceName) + " · Administrator access required.";
                    var check = new CheckBox { Content = T(definition.Title, 12, Text, true), IsChecked = definition.Read(decision.Options), IsEnabled = CanEditMode,
                        Tag = "mode-" + definition.Id, Margin = new Thickness(0, 2, 0, 3), ToolTip = detail };
                    System.Windows.Automation.AutomationProperties.SetName(check, definition.Title + " in " + BoostModes.Get(modeId).Name);
                    check.Click += (s, e) => {
                        if (!CanEditMode) { note.Text = "Restore the current boost before changing mode choices."; render(); return; }
                        bool enabled = check.IsChecked == true;
                        if (enabled && captured.Irreversible && !Confirm("Clearing the clipboard discards its current contents at every boost using this mode. This cannot be undone. Enable it?", "Clear clipboard")) { check.IsChecked = false; return; }
                        drafts[modeId].Set(captured.Id, enabled); render();
                    };
                    var description = T(detail, 10, Muted); description.Margin = new Thickness(23, 0, 0, 0);
                    list.Children.Add(new Border { Child = Stack(check, description), Padding = new Thickness(10), Margin = new Thickness(0, 0, 4, 6), Background = Brush("#111111"), BorderBrush = Brush("#333333"), BorderThickness = new Thickness(1), ToolTip = detail });
                }
                if (definitions.Count == 0) list.Children.Add(T("No matching controls.", 12, Muted));
            };
            var picker = ModePicker(modeId, true, id => { modeId = id; render(); }); picker.Tag = "customize-boost-mode";
            search.TextChanged += (s, e) => { query = search.Text; render(); };
            categoryTabs = CreateTweakTabs(categoryName, "mode-tweak-tabs", category => { categoryName = category; render(); });
            grid.Children.Add(Stack(T("Customise automatic modes", 23, Text, true), Gap(8), note, Gap(12), Row(picker, Inset(count, 12)), Gap(12), search, Gap(10), categoryTabs, Gap(6)));
            var reset = SmallButton("Reset this mode", () => { if (!CanEditMode) return; drafts[modeId] = new ModeCustomization(); render(); }); reset.Tag = "mode-reset"; reset.IsEnabled = CanEditMode;
            var save = SmallButton("Save mode choices", () => {
                if (!CanEditMode) { note.Text = "Restore the current boost before saving mode choices."; return; }
                try { CommitModeCustomizations(drafts); }
                catch (Exception error) { Error(error); return; }
                profileDecision = DecideAutomatic(activeGame); Navigate(page);
                SetStatus("Automatic mode choices saved. Every mode keeps its own overrides. Choices apply on the next boost."); dialog.Close();
            }); save.Tag = "mode-customization-save"; save.IsEnabled = CanEditMode;
            var footer = Stack(T("Controls target game scheduling, power, memory, input, recording or background contention. Power controls use a temporary AC session plan; capture/Game Mode preferences may need the game to restart. Recorded settings restore after the session; gains depend on the workload.", 10, Muted), Gap(10), Row(reset, Inset(save, 12), Inset(SmallButton("Cancel", () => dialog.Close()), 8)));
            Grid.SetRow(footer, 2); grid.Children.Add(footer);
            render(); dialog.Content = grid; return dialog;
        }
    }
}
