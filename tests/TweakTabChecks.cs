using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LawmurfTweaks;

// Uses the actual production UI with an inspection-only controller. Editing
// changes isolated JSON fixtures; no boost or native mutation is performed.
public static class TweakTabChecks
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static string PreferenceSnapshot(JavaScriptSerializer serializer, object preferences)
    {
        // Reflection may enumerate the same properties in different orders in the two assemblies.
        var values = serializer.Deserialize<Dictionary<string, object>>(serializer.Serialize(preferences));
        return serializer.Serialize(new SortedDictionary<string, object>(values, StringComparer.Ordinal));
    }

    public static void Run(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var assembly = Assembly.LoadFile(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "dist", "LawmurfTweaks.exe")));
        var type = assembly.GetType("LawmurfTweaks.AppWindow");
        var store = Store("tabs-ui");
        var fixture = new AppData { SetupCompleted = true, ModesConfigured = true, AutomaticGameProfiles = true,
            Preferences = new Preferences { HighPerformance = false, BlockWindowsKey = false, BackgroundApps = new List<string> { "manual-editor" } } };
        store.Write("settings.json", fixture);
        var storage = Activator.CreateInstance(assembly.GetType("LawmurfTweaks.Storage"), new object[] { store.DirectoryPath });
        var controller = Activator.CreateInstance(type, new object[] { storage, true });
        var window = (Window)type.GetProperty("Window").GetValue(controller, null);
        var host = (FrameworkElement)window.FindName("PageHost");
        var data = type.GetField("data", Private).GetValue(controller);
        var serializer = new JavaScriptSerializer();
        string manualBefore = PreferenceSnapshot(serializer, data.GetType().GetProperty("Preferences").GetValue(data, null));
        var categories = TweakCatalog.Options.Select(t => t.Category).Distinct().ToList();
        try
        {
            var tabs = Find<TabControl>(host, "tweak-tabs");
            Check(Convert.ToString(((TabItem)tabs.SelectedItem).Tag) == "Game", "the first tab is Game while all other tweak categories are visible");
            Check(categories.All(name => tabs.Items.Cast<TabItem>().Any(t => Convert.ToString(t.Tag) == name)), "every tweak category has an actual visible tab");
            Check(!Descendants(host).OfType<ComboBox>().Any(c => Convert.ToString(c.Tag) == "tweak-category"), "category tabs replace the old category dropdown");
            Render(window, Path.Combine(store.DirectoryPath, "tabs-game-1080.png"), 1080, 709);
            Check(tabs.Items.Cast<TabItem>().All(t => t.ActualWidth > 0 && Fits(t, host) && !String.IsNullOrWhiteSpace(AutomationProperties.GetName(t))),
                "all category tab headers fit the minimum supported width and have accessible names");
            var covered = new List<string>();
            foreach (string category in categories)
            {
                SelectTab(Find<TabControl>(host, "tweak-tabs"), category);
                var ids = VisibleIds(host);
                Check(ids.OrderBy(s => s).SequenceEqual(TweakCatalog.Options.Where(t => t.Category == category).Select(t => t.Id).OrderBy(s => s)),
                    "switching to a category shows exactly its own controls: " + category);
                covered.AddRange(ids);
            }
            Check(covered.Count == TweakCatalog.Options.Count && covered.Distinct().Count() == covered.Count,
                "category tabs partition the complete catalogue without missing or duplicating tweaks");
            var idle = type.GetMethod("DecideAutomatic", Private).Invoke(controller, new object[] { null });
            Check(!((IEnumerable<string>)idle.GetType().GetProperty("EnabledIds").GetValue(idle, null)).Any() && !store.Exists("boost-journal.json"),
                "previewing and navigating automatic-mode tabs starts no session while no game is running");

            foreach (var mode in BoostModes.All)
            {
                var modePicker = Find<ComboBox>(host, "boost-mode");
                modePicker.SelectedItem = assembly.GetType("LawmurfTweaks.BoostModes").GetMethod("Get").Invoke(null, new object[] { mode.Id });
                SelectTab(Find<TabControl>(host, "tweak-tabs"), "All");
                var modeChoices = Descendants(Find<UniformGrid>(host, "all-tweaks")).OfType<CheckBox>().ToList();
                Check(modeChoices.Count == TweakCatalog.Options.Count && modeChoices.All(c => c.IsEnabled && c.IsHitTestVisible),
                    "every gaming control can be configured directly in automatic " + mode.Name + ", including unavailable targets requested for later use");
                foreach (string category in categories)
                {
                    SelectTab(Find<TabControl>(host, "tweak-tabs"), category);
                    var definition = TweakCatalog.Options.First(t => t.Category == category);
                    var check = Find<CheckBox>(host, definition.Id);
                    bool next = check.IsChecked != true;
                    Check(check.IsEnabled && check.IsHitTestVisible && check.Focusable, "a control is directly editable inside automatic " + mode.Name + ": " + category);
                    check.IsChecked = next; check.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                    var saved = store.Read<AppData>("settings.json", () => null);
                    var expected = AutomaticPolicy.Build(new Game { Name = "General game preview" }, mode.Id, saved.KeepApps, saved.ModeCustomizations);
                    var customization = saved.ModeCustomizations[mode.Id];
                    Check(definition.Read(expected.Options) == next && (next ? customization.EnabledIds : customization.DisabledIds).Contains(definition.Id),
                        "direct tab changes persist into the actual automatic policy for " + mode.Name + ": " + definition.Id);
                    Check(PreferenceSnapshot(serializer, saved.Preferences) == manualBefore, "automatic tab editing preserves the independent manual profile: " + mode.Name + " / " + category);
                }
                SelectTab(Find<TabControl>(host, "tweak-tabs"), "CPU & Power");
                Render(window, Path.Combine(store.DirectoryPath, "tabs-" + mode.Id + "-power-1080.png"), 1080, 709);
            }

            // An explicit game mode, rather than the default picker, owns edits
            // while that game is detected.
            var localGame = new Game { Id = "tabs-game", Name = "Tab test game", Executable = @"C:\Games\TabTest.exe", BoostModeOverride = BoostModes.Open };
            object game = serializer.Deserialize(serializer.Serialize(localGame), assembly.GetType("LawmurfTweaks.Game"));
            ((IList)data.GetType().GetProperty("Games").GetValue(data, null)).Add(game);
            data.GetType().GetProperty("BoostMode").SetValue(data, BoostModes.Performance, null);
            type.GetField("activeGame", Private).SetValue(controller, game);
            type.GetMethod("Navigate", Private).Invoke(controller, new object[] { "Booster" });
            var beforeOverride = store.Read<AppData>("settings.json", () => null);
            string performanceBefore = serializer.Serialize(beforeOverride.ModeCustomizations[BoostModes.Performance]);
            SelectTab(Find<TabControl>(host, "tweak-tabs"), TweakCatalog.Options.Single(t => t.Id == "mouse-acceleration").Category);
            var pointer = Find<CheckBox>(host, "mouse-acceleration"); pointer.IsChecked = true; pointer.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            var afterOverride = store.Read<AppData>("settings.json", () => null);
            var automatic = AutomaticPolicy.Build(localGame, afterOverride.BoostMode, afterOverride.KeepApps, afterOverride.ModeCustomizations);
            Check(automatic.ModeId == BoostModes.Open && automatic.Options.DisableMouseAcceleration
                && serializer.Serialize(afterOverride.ModeCustomizations[BoostModes.Performance]) == performanceBefore,
                "direct edits follow the detected game's explicit mode and leave the default mode's settings unchanged");

            // A stale checkbox cannot write choices after boosting starts.
            var stale = Find<CheckBox>(host, "mouse-acceleration");
            var boost = type.GetField("boost", Private).GetValue(controller);
            var setter = boost.GetType().GetProperty("Journal").GetSetMethod(true);
            var journal = serializer.Deserialize(serializer.Serialize(new BoostJournal { Options = new Preferences() }), assembly.GetType("LawmurfTweaks.BoostJournal"));
            setter.Invoke(boost, new[] { journal });
            string settingsBefore = File.ReadAllText(store.FilePath("settings.json"));
            stale.IsChecked = false; stale.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Check(File.ReadAllText(store.FilePath("settings.json")) == settingsBefore, "a checkbox retained from an idle tab cannot change automatic choices during an active session");
            type.GetMethod("Navigate", Private).Invoke(controller, new object[] { "Booster" });
            Check(Find<CheckBox>(host, "mouse-acceleration").IsEnabled == false, "active automatic tweak controls remain read-only until restore finishes");
            setter.Invoke(boost, new object[] { null });

            data.GetType().GetProperty("AutomaticGameProfiles").SetValue(data, false, null);
            type.GetMethod("Navigate", Private).Invoke(controller, new object[] { "Booster" });
            string firstSetting = WindowsSettingsCatalog.Options.First().Id;
            SelectTab(Find<TabControl>(host, "tweak-tabs"), TweakCatalog.Options.Single(t => t.Id == firstSetting).Category);
            var manualCheck = Find<CheckBox>(host, firstSetting);
            string mapsBefore = serializer.Serialize(data.GetType().GetProperty("ModeCustomizations").GetValue(data, null));
            manualCheck.IsChecked = true; manualCheck.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            var manualAfter = store.Read<AppData>("settings.json", () => null);
            Check(manualAfter.Preferences.WindowsSettings.Contains(firstSetting) && serializer.Serialize(manualAfter.ModeCustomizations) == mapsBefore,
                "manual tab edits save manual preferences without rewriting any automatic mode");
            Check(!window.IsVisible && !store.Exists("boost-journal.json"), "tab workflow tests never show a live window or apply a host boost");
        }
        finally { window.Close(); }

        var blocked = Store("tabs-rollback");
        storage = Activator.CreateInstance(assembly.GetType("LawmurfTweaks.Storage"), new object[] { blocked.DirectoryPath });
        controller = Activator.CreateInstance(type, new object[] { storage, true });
        window = (Window)type.GetProperty("Window").GetValue(controller, null);
        data = type.GetField("data", Private).GetValue(controller);
        try
        {
            string before = serializer.Serialize(data.GetType().GetProperty("ModeCustomizations").GetValue(data, null));
            Directory.CreateDirectory(blocked.FilePath("settings.json"));
            bool failed = false;
            try { type.GetMethod("CommitTweakChoice", Private).Invoke(controller, new object[] { WindowsSettingsCatalog.Options.First().Id, true }); }
            catch (TargetInvocationException error) { failed = error.InnerException is IOException || error.InnerException is UnauthorizedAccessException; }
            Check(failed && serializer.Serialize(data.GetType().GetProperty("ModeCustomizations").GetValue(data, null)) == before,
                "a failed direct automatic tab save rolls back the in-memory mode and leaves no unsaved selection active");
            failed = false;
            try { type.GetMethod("CommitAutomaticSelection", Private).Invoke(controller, new object[] { false }); }
            catch (TargetInvocationException error) { failed = error.InnerException is IOException || error.InnerException is UnauthorizedAccessException; }
            Check(failed && (bool)data.GetType().GetProperty("AutomaticGameProfiles").GetValue(data, null),
                "an automatic/manual switch cannot change monitoring policy when its settings save fails");
            var preferencesBefore = data.GetType().GetProperty("Preferences").GetValue(data, null);
            failed = false;
            try { type.GetMethod("CommitRecommendedSelection", Private).Invoke(controller, null); }
            catch (TargetInvocationException error) { failed = error.InnerException is IOException || error.InnerException is UnauthorizedAccessException; }
            Check(failed && (bool)data.GetType().GetProperty("AutomaticGameProfiles").GetValue(data, null)
                && Object.ReferenceEquals(preferencesBefore, data.GetType().GetProperty("Preferences").GetValue(data, null)),
                "a failed recommended-profile save preserves both automatic selection and the original manual preferences");
        }
        finally { window.Close(); }
    }
    private static List<string> VisibleIds(DependencyObject host)
    { return Descendants(Find<UniformGrid>(host, "all-tweaks")).OfType<CheckBox>().Select(c => Convert.ToString(c.Tag)).ToList(); }
    private static void SelectTab(TabControl tabs, string category)
    { tabs.SelectedItem = tabs.Items.Cast<TabItem>().Single(t => Convert.ToString(t.Tag) == category); }
    private static T Find<T>(DependencyObject host, string tag) where T : FrameworkElement
    { return Descendants(host).OfType<T>().Single(t => Convert.ToString(t.Tag) == tag); }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject node)
    { yield return node; foreach (object child in LogicalTreeHelper.GetChildren(node)) { var item = child as DependencyObject; if (item != null) foreach (var next in Descendants(item)) yield return next; } }
    private static bool Fits(FrameworkElement child, FrameworkElement container)
    { Point end = child.TranslatePoint(new Point(child.ActualWidth, child.ActualHeight), container); return end.X <= container.ActualWidth + 1 && end.Y <= container.ActualHeight + 1; }
    private static void Render(Window window, string path, int width, int height)
    {
        var content = (FrameworkElement)window.Content; content.Measure(new Size(width, height)); content.Arrange(new Rect(0, 0, width, height)); content.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(content); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
        using (var output = File.Create(path)) png.Save(output);
    }
}
