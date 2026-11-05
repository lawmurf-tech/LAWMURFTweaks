using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LawmurfTweaks;

public static class Quality195Checks
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    public static void Run(Action<bool, string> Check, Func<string, Storage> Store, string root)
    { Policies(Check); Interface(Check, Store, root); }
    private static void Policies(Action<bool, string> Check)
    {
        var game = new Game { Id = "quality-fortnite", Name = "Fortnite", Executable = @"C:\Games\FortniteClient-Win64-Shipping.exe" };
        Check(AutomaticPolicy.ModeFor(game, "open") == "open" && AutomaticPolicy.ModeFor(null, "invalid") == "performance", "an absent per-game override follows the default while invalid defaults fall back to Performance");
        game.BoostModeOverride = "open";
        Check(AutomaticPolicy.ModeFor(game, "ultimate") == "open" && AutomaticPolicy.Build(game, "ultimate", null).ModeId == "open", "a valid per-game mode overrides the global mode in the actual automatic policy");
        game.BoostModeOverride = "invalid";
        Check(AutomaticPolicy.ModeFor(game, "ultimate") == "ultimate", "an invalid saved game mode falls back to the reviewed default"); game.BoostModeOverride = null;
        var kept = AutomaticPolicy.Build(game, "ultimate", new[] { "aCrOrD32" });
        Check(!kept.Options.BackgroundApps.Any(n => n.Equals("Acrobat", StringComparison.OrdinalIgnoreCase) || n.Equals("AcroRd32", StringComparison.OrdinalIgnoreCase))
            && !kept.Options.BackgroundResourceApps.Any(n => n.Equals("Acrobat", StringComparison.OrdinalIgnoreCase) || n.Equals("AcroRd32", StringComparison.OrdinalIgnoreCase)), "keeping an alias protects its entire app family from both pause and resource policies, regardless of casing");
        Check(!kept.EnabledIds.Contains("app-acrobat") && kept.Reason.Contains("kept running"), "automatic selections and their explanation reflect the saved family exception");
        var ordered = AutomaticPolicy.Build(game, "ultimate", new[] { "chrome", "AcroRd32" });
        var reordered = AutomaticPolicy.Build(game, "ultimate", new[] { "ACRORD32", "CHROME", "chrome" });
        Check(ordered.Signature == reordered.Signature && ordered.EnabledIds.SequenceEqual(reordered.EnabledIds), "equivalent keep-app rules retain a stable policy signature across order, duplicates and casing");
        var all = AutomaticPolicy.Build(game, "ultimate", TweakCatalog.Options.Where(t => t.Category == "Apps").Select(t => t.ProcessName));
        Check(!all.Options.SuspendApps && !all.Options.TrimWorkingSets && !all.Options.HasBackgroundResourceTweaks && all.Options.BackgroundApps.Count == 0 && all.Options.BackgroundResourceApps.Count == 0,
            "keeping every optional app disables empty pause, trim and soft-resource policies");
        Check(all.Options.HighPerformance && all.Options.PrioritiseGame && all.Options.PreventEfficiencyThrottling && !all.EnabledIds.Any(id => id.StartsWith("app-", StringComparison.Ordinal)), "keep-all exceptions preserve game scheduling controls while removing app actions");
        Check(AutomaticPolicy.Build(null, "ultimate", new[] { "chrome" }).EnabledIds.Count == 0, "waiting for a game never starts an automatic app or resource policy");
        ordered.Options.BackgroundApps.Clear(); ordered.Options.BackgroundResourceApps.Clear();
        var fresh = AutomaticPolicy.Build(game, "ultimate", new string[0]);
        Check(fresh.Options.BackgroundApps.Count >= 49 && fresh.Options.BackgroundResourceApps.Count >= 49, "policy instances own independent target lists rather than mutating shared mode definitions");
        var selected = new Preferences { HighPerformance = false, BlockWindowsKey = false };
        TweakCatalog.Options.Single(t => t.Id == "background-cpu").Write(selected, true);
        string before = new JavaScriptSerializer().Serialize(selected);
        Check(AutomaticPolicy.Filter("  STUDIO64  ", "Apps", selected).Single().ProcessName == "studio64", "search matches executable names case-insensitively and trims surrounding spaces");
        Check(AutomaticPolicy.Filter(null, "Game", selected).Count == TweakCatalog.Options.Count(o => o.Category == "Game") && AutomaticPolicy.Filter("", "Apps", selected).Count == 49 && AutomaticPolicy.Filter("", "Services", selected).Count == 2, "category filters expose the focused gaming controls and reviewed contention targets");
        Check(AutomaticPolicy.Filter("", "Selected", selected).Select(t => t.Id).SequenceEqual(new[] { "background-cpu" }), "Selected filtering reflects saved control choices without treating soft app targets as suspension selections");
        Check(AutomaticPolicy.Filter("no-such-tweak-195", "All", selected).Count == 0 && AutomaticPolicy.Filter("", "Unknown", selected).Count == 0, "unmatched searches and categories return an empty result set");
        Check(AutomaticPolicy.Filter(null, "All", selected).Count == TweakCatalog.Options.Count && new JavaScriptSerializer().Serialize(selected) == before, "searching the full catalog does not alter saved manual selections");
    }
    private static void Interface(Action<bool, string> Check, Func<string, Storage> Store, string root)
    {
        var assembly = Assembly.LoadFile(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "dist", "LawmurfTweaks.exe")));
        var type = assembly.GetType("LawmurfTweaks.AppWindow"); var serializer = new JavaScriptSerializer(); var store = Store("quality195-ui");
        var dataFixture = new AppData { SetupCompleted = true, ModesConfigured = true, AutomaticGameProfiles = true,
            Preferences = new Preferences { HighPerformance = false, BlockWindowsKey = false, BackgroundApps = new List<string> { "custom-editor" } },
            Games = new List<Game> { new Game { Id = "q195-fortnite", Name = "Fortnite", Executable = @"C:\Games\FortniteClient-Win64-Shipping.exe" } } };
        store.Write("settings.json", dataFixture);
        var archive = new PerformanceHistory(store);
        var baseline = Recording(false, false, "Usual recording"); var boosted = Recording(true, false, "Boosted recording"); var mixed = Recording(false, true, "Mixed recording");
        archive.Complete(baseline); archive.Complete(boosted); archive.Complete(mixed);
        var productionStore = Activator.CreateInstance(assembly.GetType("LawmurfTweaks.Storage"), new object[] { store.DirectoryPath });
        var controller = Activator.CreateInstance(type, new object[] { productionStore, true }); var window = (Window)Property(controller, "Window");
        Window keepDialog = null, gamesDialog = null, recordingsDialog = null;
        try
        {
            var data = Field(type, controller, "data"); var games = (IList)Property(data, "Games"); object game = games[0];
            var host = (DependencyObject)window.FindName("PageHost"); var search = Find<TextBox>(host, "tweak-search"); var category = Find<TabControl>(host, "tweak-tabs");
            SelectTab(category, "Apps");
            search.Text = "STUDIO64";
            Check(TweakIds(host).SequenceEqual(new[] { "app-studio64" }), "the production search field filters the actual selection grid by executable name");
            search.Text = ""; SelectTab(category, "Services");
            Check(TweakIds(host).Count == 2 && TweakIds(host).All(id => id.StartsWith("service-", StringComparison.Ordinal)), "the production service tab contains only the reviewed running contention services");
            SelectTab(category, "Selected");
            Check(TweakIds(host).Count > 0, "the Selected tab previews saved automatic-mode controls before the game starts");
            SelectTab(category, "All"); search.Text = "background";
            Render(window, Path.Combine(root, "quality195-filtered-booster.png"), 1080, 709);
            Check(TweakIds(host).Contains("background-cpu") && TweakIds(host).Contains("background-memory") && TweakIds(host).Contains("background-eco"), "the filtered booster keeps all three new background controls discoverable");
            search.Text = "";

            keepDialog = (Window)type.GetMethod("CreateKeepAppsDialog", Private).Invoke(controller, null);
            Render(keepDialog, Path.Combine(root, "quality195-keep-apps.png"), 800, 650);
            var keepChecks = Descendants((DependencyObject)keepDialog.Content).OfType<CheckBox>().ToList();
            Check(keepChecks.Count == 49 && keepChecks.All(c => c.ActualHeight >= 28), "the app-exception dialog exposes every app family with a larger selection target");
            var keepDone = Find<Button>((DependencyObject)keepDialog.Content, "keep-apps-done");
            Check(Fits(keepDone, (FrameworkElement)keepDialog.Content), "the app-exception Done action remains visible while its app list scrolls");
            Find<TextBox>((DependencyObject)keepDialog.Content, "keep-apps-search").Text = "AcroRd32";
            var acrobat = Find<CheckBox>((DependencyObject)keepDialog.Content, "keep-app-acrobat"); acrobat.IsChecked = true; acrobat.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var saved = store.Read<AppData>("settings.json", () => null);
            Check(saved.KeepApps.SequenceEqual(new[] { "Acrobat" }) && saved.Preferences.BackgroundApps.SequenceEqual(new[] { "custom-editor" }), "choosing an automatic family exception persists it without altering saved manual app choices");
            var boost = Field(type, controller, "boost"); var journalProperty = boost.GetType().GetProperty("Journal").GetSetMethod(true);
            journalProperty.Invoke(boost, new[] { serializer.Deserialize(serializer.Serialize(new BoostJournal { Options = new Preferences() }), assembly.GetType("LawmurfTweaks.BoostJournal")) });
            acrobat.IsChecked = false; acrobat.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(acrobat.IsChecked == true && store.Read<AppData>("settings.json", () => null).KeepApps.Contains("Acrobat"), "a stale exception control cannot change app policy after a boost becomes active");
            keepDialog.Close(); keepDialog = (Window)type.GetMethod("CreateKeepAppsDialog", Private).Invoke(controller, null);
            Check(Descendants((DependencyObject)keepDialog.Content).OfType<CheckBox>().All(c => !c.IsEnabled), "app exceptions are read-only while a boost is active");
            keepDialog.Close(); keepDialog = null; journalProperty.Invoke(boost, new object[] { null });

            type.GetField("activeGame", Private).SetValue(controller, game);
            var picker = (ComboBox)type.GetMethod("GameModeOverridePicker", Private).Invoke(controller, new[] { game }); picker.SelectedIndex = 1;
            saved = store.Read<AppData>("settings.json", () => null);
            var decision = type.GetMethod("DecideAutomatic", Private).Invoke(controller, new[] { game });
            Check(saved.Games[0].BoostModeOverride == "open" && (string)Property(decision, "ModeId") == "open", "the per-game mode picker persists an Open override and feeds the effective automatic policy");
            type.GetMethod("SetBoostMode", Private).Invoke(controller, new object[] { "ultimate" });
            saved = store.Read<AppData>("settings.json", () => null); decision = type.GetMethod("DecideAutomatic", Private).Invoke(controller, new[] { game });
            Check(saved.BoostMode == "ultimate" && saved.Games[0].BoostModeOverride == "open" && (string)Property(decision, "ModeId") == "open", "changing the default mode preserves a tracked game's explicit override");
            journalProperty.Invoke(boost, new[] { serializer.Deserialize(serializer.Serialize(new BoostJournal { Options = new Preferences() }), assembly.GetType("LawmurfTweaks.BoostJournal")) });
            picker.SelectedIndex = 2;
            Check((string)Property(game, "BoostModeOverride") == "open", "a stale game-mode picker cannot change its rule during an active boost"); journalProperty.Invoke(boost, new object[] { null });
            for (int i = 1; i < 5; i++) games.Add(serializer.Deserialize(serializer.Serialize(new Game { Id = "q195-extra-" + i, Name = "Additional game " + i, Executable = @"C:\Games\extra" + i + ".exe" }), assembly.GetType("LawmurfTweaks.Game")));
            gamesDialog = (Window)type.GetMethod("NewDialog", Private).Invoke(controller, new object[] { "Games fixture", 900.0, 650.0 });
            type.GetField("gamesDialog", Private).SetValue(controller, gamesDialog); type.GetMethod("RefreshGamesDialog", Private).Invoke(controller, null);
            Render(gamesDialog, Path.Combine(root, "quality195-games.png"), 900, 650);
            var gamePickers = Descendants((DependencyObject)gamesDialog.Content).OfType<ComboBox>().Where(c => Convert.ToString(c.Tag).StartsWith("game-mode-", StringComparison.Ordinal)).ToList();
            Check(gamePickers.Count == 5 && gamePickers.All(c => Fits(c, (FrameworkElement)gamesDialog.Content)), "five game-specific mode pickers fit in the production Games layout");
            string originalPath = (string)Property(game, "Executable"), originalSettings = File.ReadAllText(store.FilePath("settings.json")); int originalGameCount = games.Count;
            journalProperty.Invoke(boost, new[] { serializer.Deserialize(serializer.Serialize(new BoostJournal { Options = new Preferences() }), assembly.GetType("LawmurfTweaks.BoostJournal")) });
            Find<Button>((DependencyObject)gamesDialog.Content, "game-set-exe-" + (string)Property(game, "Id")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check((string)Property(game, "Executable") == originalPath && File.ReadAllText(store.FilePath("settings.json")) == originalSettings && !gamesDialog.IsVisible,
                "a stale Set executable action returns before a file picker or path change once boosting begins");
            Find<Button>((DependencyObject)gamesDialog.Content, "game-remove-" + (string)Property(game, "Id")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(games.Count == originalGameCount && games.Contains(game) && File.ReadAllText(store.FilePath("settings.json")) == originalSettings,
                "a stale Remove game action preserves the game list and saved settings once boosting begins");
            journalProperty.Invoke(boost, new object[] { null });
            gamesDialog.Close(); gamesDialog = null; type.GetField("gamesDialog", Private).SetValue(controller, null);

            recordingsDialog = (Window)type.GetMethod("CreatePerformanceDialog", Private).Invoke(controller, null);
            var pin = Find<Button>((DependencyObject)recordingsDialog.Content, "recording-baseline-" + baseline.RecordingId);
            Check(pin.IsEnabled && !Find<Button>((DependencyObject)recordingsDialog.Content, "recording-baseline-" + boosted.RecordingId).IsEnabled && !Find<Button>((DependencyObject)recordingsDialog.Content, "recording-baseline-" + mixed.RecordingId).IsEnabled, "baseline controls allow completed tweaks-off recordings and reject boosted or mixed rows");
            Check(Find<Button>((DependencyObject)recordingsDialog.Content, "recordings-export").IsEnabled, "the recording archive offers a local CSV export action");
            pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(store.Read<Dictionary<string, string>>("fps-baselines.json", () => null)[baseline.GameKey] == baseline.RecordingId && Convert.ToString(Find<Button>((DependencyObject)recordingsDialog.Content, "recording-baseline-" + baseline.RecordingId).Content) == "Unpin baseline", "the production pin action persists the selected baseline and updates its visible state");
            Render(recordingsDialog, Path.Combine(root, "quality195-recordings.png"), 800, 650);
            var recordingContent = (FrameworkElement)recordingsDialog.Content;
            Check(Descendants(recordingContent).OfType<Control>().Where(c => c.ActualWidth > 0).All(c => c.TranslatePoint(new Point(c.ActualWidth, 0), recordingContent).X <= recordingContent.ActualWidth + 1), "recording rows and baseline actions fit the supported dialog width");
            Find<Button>((DependencyObject)recordingsDialog.Content, "recording-baseline-" + baseline.RecordingId).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(store.Read<Dictionary<string, string>>("fps-baselines.json", () => null).Count == 0, "the production unpin action restores automatic baseline selection");
            type.GetField("performanceInstance", Private).SetValue(controller, "fixture-recording");
            Find<Button>((DependencyObject)recordingsDialog.Content, "recording-baseline-" + baseline.RecordingId).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(store.Read<Dictionary<string, string>>("fps-baselines.json", () => null).Count == 0, "a stale baseline control cannot replace the comparison source during recording");
            recordingsDialog.Close(); recordingsDialog = (Window)type.GetMethod("CreatePerformanceDialog", Private).Invoke(controller, null);
            Check(!Find<Button>((DependencyObject)recordingsDialog.Content, "recordings-export").IsEnabled && !Find<Button>((DependencyObject)recordingsDialog.Content, "recording-baseline-" + baseline.RecordingId).IsEnabled, "recording export and baseline changes are disabled while a recording is active");
            type.GetField("performanceInstance", Private).SetValue(controller, null);
            Check(!window.IsVisible && Field(type, controller, "fpsCapture") == null, "quality-of-life checks never show an app window or launch a native FPS recording");
        }
        finally
        {
            if (keepDialog != null) keepDialog.Close(); if (gamesDialog != null) gamesDialog.Close(); if (recordingsDialog != null) recordingsDialog.Close();
            type.GetField("gamesDialog", Private).SetValue(controller, null); type.GetField("performanceInstance", Private).SetValue(controller, null); window.Close();
        }
    }
    private static PerformanceRun Recording(bool boosted, bool mixed, string name)
    {
        return new PerformanceRun { RecordingId = Guid.NewGuid().ToString("N"), GameKey = @"C:\Games\FortniteClient-Win64-Shipping.exe|Default settings", GameName = name,
            StartedUtc = DateTime.UtcNow.AddSeconds(-12), EndedUtc = DateTime.UtcNow, RecordingSeconds = 12, StopReason = "Stopped", Boosted = boosted, MixedBoost = mixed,
            FrameCount = 600, DurationSeconds = 12, AverageFps = 50, TweakStates = new List<RecordedTweakState>() };
    }
    private static object Field(Type type, object target, string name) { return type.GetField(name, Private).GetValue(target); }
    private static object Property(object target, string name) { return target.GetType().GetProperty(name).GetValue(target, null); }
    private static T Find<T>(DependencyObject root, string tag) where T : FrameworkElement { return Descendants(root).OfType<T>().Single(c => Convert.ToString(c.Tag) == tag); }
    private static void SelectTab(TabControl tabs, string name) { tabs.SelectedItem = tabs.Items.Cast<TabItem>().Single(t => Convert.ToString(t.Tag) == name); }
    private static List<string> TweakIds(DependencyObject host) { var grid = Find<UniformGrid>(host, "all-tweaks"); return Descendants(grid).OfType<CheckBox>().Select(c => Convert.ToString(c.Tag)).ToList(); }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    { yield return root; foreach (object child in LogicalTreeHelper.GetChildren(root)) { var node = child as DependencyObject; if (node != null) foreach (var descendant in Descendants(node)) yield return descendant; } }
    private static bool Fits(FrameworkElement child, FrameworkElement container)
    { Point start = child.TranslatePoint(new Point(0, 0), container), end = child.TranslatePoint(new Point(child.ActualWidth, child.ActualHeight), container); return start.X >= -1 && start.Y >= -1 && end.X <= container.ActualWidth + 1 && end.Y <= container.ActualHeight + 1; }
    private static void Render(Window window, string path, int width, int height)
    { var content = (FrameworkElement)window.Content; content.Measure(new Size(width, height)); content.Arrange(new Rect(0, 0, width, height)); content.UpdateLayout(); var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(content); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using (var output = File.Create(path)) encoder.Save(output); }
}
