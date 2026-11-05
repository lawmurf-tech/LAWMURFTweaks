using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using LawmurfTweaks;

// Exercises the v2 catalogue and automatic-profile contract without changing
// the test machine's registry, power plan, processes or services.
public static class Version200Checks
{
    public static void Run(Action<bool, string> Check, Func<string, Storage> Store)
    {
        Catalogue(Check);
        ModeOverrides(Check, Store);
        RegistryOwnership(Check, Store);
        ModeEditor(Check, Store);
    }

    private static Game ExampleGame()
    { return new Game { Name = "Fortnite", Executable = @"C:\Games\FortniteClient-Win64-Shipping.exe" }; }

    private static void Catalogue(Action<bool, string> Check)
    {
        var settings = WindowsSettingsCatalog.Options;
        Check(settings.Count > 0 && settings.All(s => s.Category == "Game" || s.Category == "Recording"), "active Windows preferences are limited to game scheduling and background gameplay capture");
        Check(settings.Select(s => s.Path + "\\" + s.ValueName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == settings.Count,
            "new Windows preference count reflects distinct registry controls rather than alternate names for one value");
        Check(TweakCatalog.Options.Select(o => o.Id).Distinct(StringComparer.Ordinal).Count() == TweakCatalog.Options.Count,
            "the focused gaming catalogue has no duplicate control identifiers");
        Check(settings.All(s => s.Id.StartsWith("windows-", StringComparison.Ordinal) && !String.IsNullOrWhiteSpace(s.Title) && !String.IsNullOrWhiteSpace(s.Description)),
            "every new preference has a stable identifier and a user-readable explanation");
        Check(settings.All(s => Uri.IsWellFormedUriString(s.SourceUrl, UriKind.Absolute) && s.SourceUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)),
            "every new preference links its researched source");
        Check(settings.All(s => TweakCatalog.Options.Count(t => t.Id == s.Id) == 1), "every Windows preference is reachable from the common tweak catalogue exactly once");
        Check(!TweakCatalog.Options.Any(t => new[] { "Desktop", "Explorer", "Privacy", "Search", "Notifications" }.Contains(t.Category)), "general desktop and privacy preferences are absent from the active gaming catalogue");

        var previous = new JavaScriptSerializer().Deserialize<Preferences>("{\"HighPerformance\":false,\"WindowsSettings\":null}");
        previous.Normalize();
        Check(previous.WindowsSettings != null && previous.WindowsSettings.Count == 0, "old and explicit-null settings migrate to an empty Windows-preference selection");
        foreach (var definition in settings)
        {
            var selected = new Preferences { HighPerformance = false, BlockWindowsKey = false };
            var option = TweakCatalog.Options.Single(t => t.Id == definition.Id);
            option.Write(selected, true); option.Write(selected, true);
            Check(option.Read(selected) && selected.WindowsSettings.Count(id => id == definition.Id) == 1, "selecting a Windows preference is idempotent: " + definition.Id);
            option.Write(selected, false);
            Check(!option.Read(selected) && !selected.WindowsSettings.Contains(definition.Id), "clearing a Windows preference removes its saved selection: " + definition.Id);
        }
    }

    private static void ModeOverrides(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var game = ExampleGame();
        foreach (var mode in BoostModes.All)
        {
            var custom = new ModeCustomization();
            foreach (var setting in WindowsSettingsCatalog.Options) custom.Set(setting.Id, true);
            foreach (var control in GamingPowerCatalog.Options) custom.Set(control.Id, true);
            custom.Set("game-memory", true); custom.Set("game-timer", true);
            foreach (string id in new[] { "cpu-idle", "mouse-acceleration", "updates", "clipboard", "explorer", "game-desktop" }) custom.Set(id, true);
            var profiles = new Dictionary<string, ModeCustomization> { { mode.Id, custom } };
            var decision = AutomaticPolicy.Build(game, mode.Id, new string[0], profiles);
            Check(WindowsSettingsCatalog.Options.All(s => decision.Options.WindowsSettings.Contains(s.Id)), "the entire new Windows catalogue can be selected in automatic mode: " + mode.Name);
            Check(GamingPowerCatalog.Options.All(s => decision.Options.GamingPowerTweaks.Contains(s.Id))
                && decision.Options.NormalGameMemoryPriority && decision.Options.HonorGameTimerResolution,
                "all new copied-plan controls and both game process policies participate in automatic mode: " + mode.Name);
            Check(decision.Options.DisableCpuIdle && decision.Options.DisableMouseAcceleration && decision.Options.PauseUpdates
                && !decision.Options.ClearClipboard && !decision.Options.SuspendExplorer && !decision.Options.GameDesktop,
                "gaming controls remain configurable while retired clipboard, shell and desktop requests are ignored in automatic mode: " + mode.Name);
            Check(AutomaticPolicy.Build(null, mode.Id, new string[0], profiles).EnabledIds.Count == 0, "customized modes never select actions while no game is running: " + mode.Name);

            foreach (var option in TweakCatalog.Options) custom.Set(option.Id, false);
            var cleared = AutomaticPolicy.Build(game, mode.Id, new string[0], profiles);
            Check(cleared.EnabledIds.Count == 0 && cleared.Options.WindowsSettings.Count == 0, "each automatic mode permits every built-in control to be explicitly switched off: " + mode.Name);
        }

        var baseline = AutomaticPolicy.Build(game, BoostModes.Performance, new string[0]);
        var overrideProfile = new ModeCustomization(); overrideProfile.Set("power", false); overrideProfile.Set("mouse-acceleration", true);
        var saved = new AppData(); saved.ModeCustomizations[BoostModes.Performance] = overrideProfile;
        var overridden = AutomaticPolicy.Build(game, BoostModes.Performance, new string[0], saved.ModeCustomizations);
        Check(!overridden.Options.HighPerformance && overridden.Options.DisableMouseAcceleration && overridden.Signature != baseline.Signature,
            "enabled and disabled overrides affect the selected controls and session identity");
        var untouched = AutomaticPolicy.Build(game, BoostModes.Open, new string[0], saved.ModeCustomizations);
        Check(untouched.Signature == AutomaticPolicy.Build(game, BoostModes.Open, new string[0]).Signature,
            "customizing Performance leaves Open's default policy and session identity unchanged");
        Check(saved.Preferences.HighPerformance && !saved.Preferences.DisableMouseAcceleration && saved.Preferences.WindowsSettings.Count == 0,
            "automatic-mode edits preserve independent manual preferences");
        var gameOverride = ExampleGame(); gameOverride.BoostModeOverride = BoostModes.Open;
        var openOnly = new ModeCustomization(); openOnly.Set("mouse-acceleration", true);
        var effectiveModes = new Dictionary<string, ModeCustomization> { { BoostModes.Performance, new ModeCustomization() }, { BoostModes.Open, openOnly } };
        var effective = AutomaticPolicy.Build(gameOverride, BoostModes.Performance, new string[0], effectiveModes);
        Check(effective.ModeId == BoostModes.Open && effective.Options.DisableMouseAcceleration,
            "a game's explicit mode selects that mode's own saved control overrides");

        var store = Store("v200-mode-roundtrip"); store.Write("settings.json", saved);
        var loaded = store.Read<AppData>("settings.json", () => null); loaded.NormalizeModes();
        var reopened = AutomaticPolicy.Build(game, BoostModes.Performance, new string[0], loaded.ModeCustomizations);
        Check(reopened.Signature == overridden.Signature && !reopened.Options.HighPerformance && reopened.Options.DisableMouseAcceleration,
            "mode overrides survive a settings-file round trip");
        var legacy = new JavaScriptSerializer().Deserialize<AppData>("{\"SetupCompleted\":true,\"ModeCustomizations\":null,\"Preferences\":{\"BackgroundApps\":[\"chrome\"]}}");
        legacy.NormalizeModes();
        Check(legacy.ModeCustomizations != null && legacy.Preferences.BackgroundApps.SequenceEqual(new[] { "chrome" }),
            "legacy settings with a null mode map migrate while preserving manual app selections");

        var malformed = new ModeCustomization { EnabledIds = new List<string> { "power", "unknown-future-feature", "power" }, DisabledIds = new List<string> { "power" } };
        var malformedMap = new Dictionary<string, ModeCustomization> { { BoostModes.Performance, malformed } };
        var recovered = AutomaticPolicy.Build(game, BoostModes.Performance, new string[0], malformedMap);
        Check(!recovered.Options.HighPerformance && !recovered.EnabledIds.Contains("unknown-future-feature") && recovered.EnabledIds.Distinct().Count() == recovered.EnabledIds.Count,
            "malformed duplicate, unknown and conflicting overrides cannot force unwanted controls on");

        var exclude = new ModeCustomization(); exclude.Set("app-acrobat", true);
        var exclusions = new Dictionary<string, ModeCustomization> { { BoostModes.Performance, exclude } };
        var excluded = AutomaticPolicy.Build(game, BoostModes.Performance, new[] { "AcroRd32" }, exclusions);
        Check(!excluded.Options.BackgroundApps.Contains("Acrobat", StringComparer.OrdinalIgnoreCase) && !excluded.Options.BackgroundApps.Contains("AcroRd32", StringComparer.OrdinalIgnoreCase)
            && !excluded.Options.BackgroundResourceApps.Contains("Acrobat", StringComparer.OrdinalIgnoreCase) && !excluded.Options.BackgroundResourceApps.Contains("AcroRd32", StringComparer.OrdinalIgnoreCase),
            "keep-running exceptions win over explicit mode overrides for every alias and soft-resource target");

        var firstId = WindowsSettingsCatalog.Options.First().Id;
        var independent = new ModeCustomization(); independent.Set(firstId, true);
        var independentMap = new Dictionary<string, ModeCustomization> { { BoostModes.Open, independent } };
        var first = AutomaticPolicy.Build(game, BoostModes.Open, new string[0], independentMap);
        first.Options.WindowsSettings.Clear();
        Check(AutomaticPolicy.Build(game, BoostModes.Open, new string[0], independentMap).Options.WindowsSettings.Contains(firstId),
            "built policies own their settings lists and cannot mutate the saved mode template");

        var customApps = new ModeCustomization { BackgroundApps = new List<string> { "MyEditor", "Steam", @"C:\fake.exe", "looks-like-path.exe", "myeditor" } };
        var customMap = new Dictionary<string, ModeCustomization> { { BoostModes.Open, customApps } };
        var customDecision = AutomaticPolicy.Build(game, BoostModes.Open, new string[0], customMap);
        Check(customDecision.Options.BackgroundApps.Count(n => String.Equals(n, "MyEditor", StringComparison.OrdinalIgnoreCase)) == 1
            && !customDecision.Options.BackgroundApps.Contains("Steam", StringComparer.OrdinalIgnoreCase)
            && !customDecision.Options.BackgroundApps.Contains(@"C:\fake.exe") && !customDecision.Options.BackgroundApps.Contains("looks-like-path.exe"),
            "custom mode app targets deduplicate names and reject protected processes and path-like input");
        Check(!AutomaticPolicy.Build(game, BoostModes.Open, new[] { "MYEDITOR" }, customMap).Options.BackgroundApps.Contains("MyEditor", StringComparer.OrdinalIgnoreCase),
            "keep-running exceptions also override a mode's custom app targets");
    }

    private static void RegistryOwnership(Action<bool, string> Check, Func<string, Storage> Store)
    {
        string id = WindowsSettingsCatalog.Options.First().Id;
        var registry = new MemoryRegistry();
        var adapter = new WindowsSettingsTweaks(registry, () => 30000);
        var absent = adapter.Prepare("windows-setting", 0, id);
        Check(absent != null && !absent.Existed && registry.Mutations == 0, "preparing a missing Windows preference captures absence without writing the registry");
        adapter.Apply(absent); adapter.Restore(absent);
        Check(!registry.Current.Exists && registry.Mutations == 2, "a preference created by a session is deleted when its owned value is restored");

        foreach (var original in new[] {
            Value(RegistryValueKind.DWord, "17"), Value(RegistryValueKind.QWord, "9223372036854775806"),
            Value(RegistryValueKind.String, "\"user setting\""), Value(RegistryValueKind.ExpandString, "\"%USERPROFILE%\\\\custom\""),
            Value(RegistryValueKind.MultiString, "[\"first\",\"second\"]"), Value(RegistryValueKind.Binary, "[1,2,255]") })
        {
            registry = new MemoryRegistry { Current = original }; adapter = new WindowsSettingsTweaks(registry, () => 30000);
            var change = adapter.Prepare("windows-setting", 0, id); adapter.Apply(change); adapter.Restore(change);
            Check(Same(registry.Current, original), "restoration preserves original registry type and data: " + (RegistryValueKind)original.Kind);
        }

        registry = new MemoryRegistry(); adapter = new WindowsSettingsTweaks(registry, () => 30000);
        var raced = adapter.Prepare("windows-setting", 0, id); registry.Current = Value(RegistryValueKind.String, "\"edited before apply\"");
        adapter.Apply(raced);
        Check(raced.NoChange && registry.Mutations == 0 && registry.Current.Data == "\"edited before apply\"", "prepare/apply races preserve a user's intervening Windows preference edit");

        registry = new MemoryRegistry(); adapter = new WindowsSettingsTweaks(registry, () => 30000);
        var edited = adapter.Prepare("windows-setting", 0, id); adapter.Apply(edited);
        var later = Value(RegistryValueKind.String, "\"edited after boost\""); registry.Current = later;
        int writes = registry.Mutations; adapter.Restore(edited);
        Check(registry.Mutations == writes && Same(registry.Current, later), "restoration preserves a later Windows preference edit instead of replacing it with the saved baseline");

        registry = new MemoryRegistry(); adapter = new WindowsSettingsTweaks(registry, () => 30000);
        var prepared = adapter.Prepare("windows-setting", 0, id);
        registry.Current = new JavaScriptSerializer().Deserialize<WindowsRegistryValue>(prepared.Applied);
        Check(adapter.Prepare("windows-setting", 0, id) == null, "an already-configured preference creates no redundant recovery entry");
        var tampered = new JavaScriptSerializer().Deserialize<TweakChange>(new JavaScriptSerializer().Serialize(prepared));
        tampered.Applied = new JavaScriptSerializer().Serialize(Value(RegistryValueKind.String, "\"unreviewed value\""));
        bool rejected = false; try { adapter.Restore(tampered); } catch (InvalidDataException) { rejected = true; }
        Check(rejected && registry.Mutations == 0, "recovery rejects a registry journal whose applied value is outside the allowlisted preference");
        rejected = false; try { adapter.Prepare("windows-setting", 0, "windows-unknown-target"); } catch (InvalidOperationException) { rejected = true; }
        Check(rejected && registry.Mutations == 0, "unknown preference identifiers cannot select arbitrary registry targets");

        registry = new MemoryRegistry(); adapter = new WindowsSettingsTweaks(registry, () => 1);
        bool unsupported = false; try { unsupported = adapter.Prepare("windows-setting", 0, id) == null; } catch (NotSupportedException) { unsupported = true; }
        Check(unsupported && registry.Mutations == 0, "unsupported Windows builds skip a preference before mutation");

        var store = Store("v200-registry-journal"); registry = new MemoryRegistry { Store = store, ExpectedId = id };
        adapter = new WindowsSettingsTweaks(registry, () => 30000);
        var service = new BoostService(store, new NoSystem(), adapter);
        var preferences = new Preferences { HighPerformance = false, BlockWindowsKey = false, WindowsSettings = new List<string> { id } };
        service.Start(preferences, new int[0], () => { });
        Check(registry.Journaled && registry.Mutations == 1 && service.Journal.Tweaks.Single().Key == "windows-setting", "the real Windows preference adapter enters the common pre-mutation recovery pipeline");
        var recoveredService = new BoostService(store, new NoSystem(), new WindowsSettingsTweaks(registry, () => 30000)); recoveredService.Recover();
        Check(!recoveredService.Active && !registry.Current.Exists && !store.Exists("boost-journal.json"), "a fresh app instance recovers Windows preferences from a persisted journal without applying a new boost");

        store = Store("v200-registry-pending"); registry = new MemoryRegistry(); adapter = new WindowsSettingsTweaks(registry, () => 30000);
        service = new BoostService(store, new NoSystem(), adapter); service.Start(preferences, new int[0], () => { });
        registry.Fail = true; service.Restore();
        Check(service.Active && store.Exists("boost-journal.json"), "denied registry restoration retains the recovery journal for retry");
        registry.Fail = false; service.Restore();
        Check(!service.Active && !registry.Current.Exists, "a later registry restoration retry completes the retained session");
    }

    private static WindowsRegistryValue Value(RegistryValueKind kind, string data)
    { return new WindowsRegistryValue { Exists = true, Kind = (int)kind, Data = data }; }
    private static bool Same(WindowsRegistryValue a, WindowsRegistryValue b)
    { return a.Exists == b.Exists && (!a.Exists || a.Kind == b.Kind && a.Data == b.Data); }

    private static void ModeEditor(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var assembly = Assembly.LoadFile(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "dist", "LawmurfTweaks.exe")));
        var store = Store("v200-mode-editor");
        var storage = Activator.CreateInstance(assembly.GetType("LawmurfTweaks.Storage"), new object[] { store.DirectoryPath });
        var type = assembly.GetType("LawmurfTweaks.AppWindow");
        var controller = Activator.CreateInstance(type, new object[] { storage, true });
        var window = (Window)type.GetProperty("Window").GetValue(controller, null);
        var create = type.GetMethod("CreateModeCustomizationDialog", BindingFlags.Instance | BindingFlags.NonPublic);
        string settingId = WindowsSettingsCatalog.Options.First().Id;
        foreach (var mode in BoostModes.All)
        {
            var dialog = (Window)create.Invoke(controller, new object[] { mode.Id });
            var category = Descendants((DependencyObject)dialog.Content).OfType<TabControl>().Single(t => Convert.ToString(t.Tag) == "mode-tweak-tabs");
            category.SelectedItem = category.Items.Cast<TabItem>().Single(t => Convert.ToString(t.Tag) == "All");
            var choices = Descendants((DependencyObject)dialog.Content).OfType<CheckBox>().Where(c => Convert.ToString(c.Tag).StartsWith("mode-", StringComparison.Ordinal)).ToList();
            Check(choices.Count == TweakCatalog.Options.Count && choices.All(c => c.IsEnabled), "the production editor exposes the full editable catalogue while idle in " + mode.Name);
            Render(dialog, Path.Combine(store.DirectoryPath, "mode-editor-" + mode.Id + ".png"), 940, 700);
            var scroll = Descendants((DependencyObject)dialog.Content).OfType<ScrollViewer>().Single(c => Convert.ToString(c.Tag) == "mode-tweaks-scroll");
            var saveAction = Descendants((DependencyObject)dialog.Content).OfType<Button>().Single(c => Convert.ToString(c.Tag) == "mode-customization-save");
            Check(scroll.ScrollableHeight > 0 && Fits(saveAction, (FrameworkElement)dialog.Content), "the full mode catalogue scrolls while its Save action remains visible: " + mode.Name);
            scroll.ScrollToEnd(); ((FrameworkElement)dialog.Content).UpdateLayout();
            Check(scroll.VerticalOffset > 0, "the production mode editor can reach controls beyond the initial viewport: " + mode.Name);
            var mouse = choices.Single(c => Convert.ToString(c.Tag) == "mode-mouse-acceleration");
            mouse.IsChecked = true; mouse.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            var setting = Descendants((DependencyObject)dialog.Content).OfType<CheckBox>().Single(c => Convert.ToString(c.Tag) == "mode-" + settingId);
            setting.IsChecked = true; setting.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Check(WindowsSettingsCatalog.Options.Select(s => s.Category).Distinct().All(name => category.Items.Cast<TabItem>().Any(t => Convert.ToString(t.Tag) == name)), "the production mode editor filters include every new Windows preference category: " + mode.Name);
            if (mode.Id == BoostModes.Ultimate)
            {
                dialog.Close();
                var data = type.GetField("data", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(controller);
                var map = (System.Collections.IDictionary)data.GetType().GetProperty("ModeCustomizations").GetValue(data, null);
                var savedMode = map[mode.Id];
                Check(!((IEnumerable<string>)savedMode.GetType().GetProperty("EnabledIds").GetValue(savedMode, null)).Contains(settingId), "closing the mode editor discards its draft changes");
            }
            else
            {
                var save = Descendants((DependencyObject)dialog.Content).OfType<Button>().Single(b => Convert.ToString(b.Tag) == "mode-customization-save");
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var persisted = store.Read<AppData>("settings.json", () => null);
                Check(persisted.ModeCustomizations[mode.Id].EnabledIds.Contains(settingId) && persisted.ModeCustomizations[mode.Id].EnabledIds.Contains("mouse-acceleration") && !persisted.Preferences.DisableMouseAcceleration,
                    "saving production mode choices persists Windows and former manual-only controls independently of manual settings: " + mode.Name);
            }
        }
        var resetDialog = (Window)create.Invoke(controller, new object[] { BoostModes.Performance });
        Descendants((DependencyObject)resetDialog.Content).OfType<Button>().Single(b => Convert.ToString(b.Tag) == "mode-reset").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Descendants((DependencyObject)resetDialog.Content).OfType<Button>().Single(b => Convert.ToString(b.Tag) == "mode-customization-save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var afterReset = store.Read<AppData>("settings.json", () => null);
        Check(afterReset.ModeCustomizations[BoostModes.Performance].EnabledIds.Count == 0 && afterReset.ModeCustomizations[BoostModes.Performance].DisabledIds.Count == 0
            && afterReset.ModeCustomizations[BoostModes.Open].EnabledIds.Contains(settingId), "Reset this mode restores its built-in baseline while preserving another mode's choices");

        var guardedDialog = (Window)create.Invoke(controller, new object[] { BoostModes.Ultimate });
        var guardedTabs = Descendants((DependencyObject)guardedDialog.Content).OfType<TabControl>().Single(t => Convert.ToString(t.Tag) == "mode-tweak-tabs");
        guardedTabs.SelectedItem = guardedTabs.Items.Cast<TabItem>().Single(t => Convert.ToString(t.Tag) == "All");
        var guardedSetting = Descendants((DependencyObject)guardedDialog.Content).OfType<CheckBox>().Single(c => Convert.ToString(c.Tag) == "mode-" + settingId);
        var guardedSave = Descendants((DependencyObject)guardedDialog.Content).OfType<Button>().Single(b => Convert.ToString(b.Tag) == "mode-customization-save");
        var boost = type.GetField("boost", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(controller);
        var journalSetter = boost.GetType().GetProperty("Journal").GetSetMethod(true);
        journalSetter.Invoke(boost, new[] { Activator.CreateInstance(assembly.GetType("LawmurfTweaks.BoostJournal")) });
        string beforeGuard = File.ReadAllText(store.FilePath("settings.json"));
        guardedSetting.IsChecked = true; guardedSetting.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        guardedSave.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(File.ReadAllText(store.FilePath("settings.json")) == beforeGuard
            && Descendants((DependencyObject)guardedDialog.Content).OfType<CheckBox>().All(c => !c.IsEnabled),
            "stale mode controls and Save cannot change policy after a boost becomes active");
        journalSetter.Invoke(boost, new object[] { null }); guardedDialog.Close();
        window.Close();

        var rollbackStore = Store("v200-mode-save-rollback");
        storage = Activator.CreateInstance(assembly.GetType("LawmurfTweaks.Storage"), new object[] { rollbackStore.DirectoryPath });
        controller = Activator.CreateInstance(type, new object[] { storage, true }); window = (Window)type.GetProperty("Window").GetValue(controller, null);
        var rollbackData = type.GetField("data", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(controller);
        var maps = rollbackData.GetType().GetProperty("ModeCustomizations"); var originalMap = maps.GetValue(rollbackData, null);
        var changedMap = (System.Collections.IDictionary)Activator.CreateInstance(originalMap.GetType());
        changedMap[BoostModes.Performance] = new JavaScriptSerializer().Deserialize("{\"EnabledIds\":[\"mouse-acceleration\"]}", assembly.GetType("LawmurfTweaks.ModeCustomization"));
        Directory.CreateDirectory(rollbackStore.FilePath("settings.json"));
        bool failed = false;
        try { type.GetMethod("CommitModeCustomizations", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(controller, new object[] { changedMap }); }
        catch (TargetInvocationException) { failed = true; }
        Check(failed && Object.ReferenceEquals(maps.GetValue(rollbackData, null), originalMap), "failed mode persistence rolls back the in-memory policies instead of applying unsaved drafts");
        window.Close();
    }
    private static bool Fits(FrameworkElement child, FrameworkElement container)
    {
        Point end = child.TranslatePoint(new Point(child.ActualWidth, child.ActualHeight), container);
        return child.ActualWidth > 0 && child.ActualHeight > 0 && end.X <= container.ActualWidth + 1 && end.Y <= container.ActualHeight + 1;
    }
    private static void Render(Window window, string path, int width, int height)
    {
        var content = (FrameworkElement)window.Content;
        content.Measure(new Size(width, height)); content.Arrange(new Rect(0, 0, width, height)); content.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(content);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap)); using (var output = File.Create(path)) png.Save(output);
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject node)
    {
        yield return node;
        foreach (object child in LogicalTreeHelper.GetChildren(node))
        {
            var element = child as DependencyObject;
            if (element != null) foreach (var descendant in Descendants(element)) yield return descendant;
        }
    }

    private sealed class MemoryRegistry : IWindowsSettingsRegistry
    {
        public WindowsRegistryValue Current = new WindowsRegistryValue();
        public int Mutations;
        public bool Fail, Journaled = true;
        public Storage Store;
        public string ExpectedId;
        public WindowsRegistryValue Read(string path, string name)
        { return new WindowsRegistryValue { Exists = Current.Exists, Kind = Current.Kind, Data = Current.Data }; }
        public void Write(string path, string name, WindowsRegistryValue value)
        {
            BeforeMutation();
            Current = new WindowsRegistryValue { Exists = value.Exists, Kind = value.Kind, Data = value.Data };
        }
        public void Delete(string path, string name)
        { BeforeMutation(); Current = new WindowsRegistryValue(); }
        private void BeforeMutation()
        {
            if (Fail) throw new UnauthorizedAccessException("simulated preference access denied");
            if (Store != null)
            {
                var journal = Store.Read<BoostJournal>("boost-journal.json", () => null);
                Journaled &= journal != null && journal.Tweaks.Any(t => t.Key == "windows-setting" && t.Argument == ExpectedId && t.Original != null && t.Applied != null);
            }
            Mutations++;
        }
    }
    private sealed class NoSystem : IBoostSystem
    {
        public string GetPowerScheme() { throw new Exception("Unexpected test-machine power access"); }
        public void SetPowerScheme(string value) { throw new Exception("Unexpected test-machine power write"); }
        public PriorityChange Inspect(int pid, int priority) { throw new Exception("Unexpected test-machine process access"); }
        public bool IsSameProcess(PriorityChange value) { throw new Exception("Unexpected test-machine process access"); }
        public int GetPriority(int pid) { throw new Exception("Unexpected test-machine process access"); }
        public void SetPriority(int pid, int priority) { throw new Exception("Unexpected test-machine process write"); }
    }
}
