using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LawmurfTweaks;

public static class ReleaseChecks
{
    public static void Run(Action<bool, string> Check, string artifactRoot)
    {
        VersionChecks(Check); ModelChecks(Check); RecoveryConcurrencyChecks(Check, artifactRoot); RecoveryGenerationChecks(Check, artifactRoot); DialogChecks(Check, artifactRoot);
    }
    // build.ps1 and build-installer.ps1 check the app's file version against VERSION; these places are set by hand.
    private static void VersionChecks(Action<bool, string> Check)
    {
        string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
        string version = File.ReadAllText(Path.Combine(root, "VERSION")).Trim();
        Func<string, string> read = relative => File.ReadAllText(Path.Combine(root, relative));
        Check(read(@"src\Shell.xaml").Contains("Text=\"v" + version + "\""), "the window's version label matches VERSION");
        Check(read(@"src\AssemblyInfo.cs").Contains("AssemblyFileVersion(\"" + version + ".0\")") && read(@"src\AssemblyInfo.cs").Contains("AssemblyVersion(\"" + version + ".0\")"), "the app's assembly versions match VERSION");
        Check(read(@"installer\InstallerCore.cs").Contains("public const string Version = \"" + version + "\";"), "the installer's product version matches VERSION");
        Check(read(@"installer\SetupProgram.cs").Contains("AssemblyFileVersion(\"" + version + ".0\")") && read(@"installer\SetupProgram.cs").Contains("AssemblyVersion(\"" + version + ".0\")"), "setup's assembly versions match VERSION");
    }
    private static void ModelChecks(Action<bool, string> Check)
    {
        var desktop = new AppDesktopPreferences();
        Check(desktop.RunInBackground && !desktop.StartWithWindows && !desktop.StartMinimized, "desktop defaults retain background support without opting into startup or a hidden launch");
        desktop.RunInBackground = false; desktop.StartWithWindows = true; desktop.StartMinimized = true; desktop.Normalize();
        Check(!desktop.StartMinimized && desktop.StartWithWindows, "disabling background mode prevents a hidden launch while retaining the separate startup preference");
        desktop.RunInBackground = true; desktop.StartMinimized = true; desktop.Normalize();
        Check(desktop.StartMinimized, "background mode allows the explicitly selected hidden-launch preference");
        var serializer = new JavaScriptSerializer(); var fresh = new AppData();
        Check(!fresh.SetupCompleted && fresh.Desktop != null && !fresh.Desktop.StartWithWindows, "new settings require setup completion before desktop startup can be enabled");
        var migrated = serializer.Deserialize<AppData>("{\"AutomaticGameProfiles\":false,\"Preferences\":{\"HighPerformance\":false,\"BlockWindowsKey\":true},\"Games\":[{\"Id\":\"kept\",\"Name\":\"Existing game\",\"Executable\":\"C:/Games/Example.exe\"}],\"Sessions\":[]}");
        Check(!migrated.SetupCompleted && migrated.Desktop != null && migrated.Desktop.RunInBackground && !migrated.Desktop.StartWithWindows, "previous-version settings receive first-run desktop defaults without automatic startup registration");
        Check(!migrated.AutomaticGameProfiles && !migrated.Preferences.HighPerformance && migrated.Games.Single().Id == "kept", "desktop migration preserves an existing manual profile and tracked game");
        fresh.SetupCompleted = true; fresh.Desktop.StartWithWindows = true; fresh.Desktop.StartMinimized = true;
        var saved = serializer.Deserialize<AppData>(serializer.Serialize(fresh));
        Check(saved.SetupCompleted && saved.Desktop.RunInBackground && saved.Desktop.StartWithWindows && saved.Desktop.StartMinimized, "completed setup and all desktop preferences round-trip together");
    }
    private static void DialogChecks(Action<bool, string> Check, string artifactRoot)
    {
        // Inspection mode makes Finish/Save local-file operations only. No
        // windows, tray icons, startup writes or native boost actions run here.
        string exe = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "dist", "LawmurfTweaks.exe"));
        var assembly = Assembly.LoadFile(exe); RuntimeChecks(Check, artifactRoot, assembly); IndependentPriorityChecks(Check, artifactRoot, assembly); var type = assembly.GetType("LawmurfTweaks.AppWindow");
        string dataPath = Path.Combine(artifactRoot, "release-dialog-data"); Directory.CreateDirectory(dataPath);
        var storage = Activator.CreateInstance(assembly.GetType("LawmurfTweaks.Storage"), new object[] { dataPath });
        var controller = Activator.CreateInstance(type, new object[] { storage, true });
        var main = (Window)type.GetProperty("Window").GetValue(controller, null);
        var serializer = new JavaScriptSerializer(); var dataField = type.GetField("data", BindingFlags.Instance | BindingFlags.NonPublic);
        string baseline = SettingsSnapshot(serializer, dataField.GetValue(controller));
        try
        {
            Check(main.FindName("SettingsButton") is Button && main.FindName("HideToTrayButton") is Button && main.FindName("ExitButton") is Button, "window exposes settings, background and explicit exit controls");
            Check(type.GetField("input", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(controller) == null
                && type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic).Where(f => f.FieldType.Name == "TrayHost").All(f => f.GetValue(controller) == null), "inspection mode creates no global input or tray integrations");
            var setup = (Window)type.GetMethod("CreateFirstRunDialog", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(controller, null);
            try
            {
                CheckDialog(Check, setup, Path.Combine(artifactRoot, "release-first-run-1.png"), "first-run boosting choice");
                Check(Find<RadioButton>(setup, "setup-automatic").IsChecked == true && Find<RadioButton>(setup, "setup-manual").IsChecked == false, "first-run accurately shows automatic as the initial profile choice");
                Check(!Find<Button>(setup, "setup-back").IsEnabled && Find<Button>(setup, "setup-next").IsDefault, "first-run begins with a keyboard default Continue action");
                Find<RadioButton>(setup, "setup-manual").IsChecked = true; Click(setup, "setup-next");
                CheckDialog(Check, setup, Path.Combine(artifactRoot, "release-first-run-2.png"), "first-run competitive settings");
                Check(Find<Button>(setup, "setup-competitive").IsEnabled && TextOf((DependencyObject)setup.Content).Contains("Boost applies only selected catalogue controls"), "first-run separates the settings guide from the explicitly selected automatic catalogue controls");
                Click(setup, "setup-next");
                CheckDialog(Check, setup, Path.Combine(artifactRoot, "release-first-run-3.png"), "first-run administrator choice");
                var administrator = Find<CheckBox>(setup, "setup-administrator");
                bool requestAdministrator = administrator.IsEnabled;
                Check(administrator.IsChecked == false && administrator.IsEnabled == !WindowsTweaks.IsAdministrator && !String.IsNullOrWhiteSpace(AutomationProperties.GetName(administrator)), "administrator access is an explicit named choice, defaults off and is unavailable when already elevated");
                if (requestAdministrator) Select(setup, "setup-administrator", true);
                Check(SettingsSnapshot(serializer, dataField.GetValue(controller)) == baseline && !ExitOrRestartRequested(type, controller), "staging administrator access neither commits settings nor requests a restart");
                Click(setup, "setup-next");
                CheckDialog(Check, setup, Path.Combine(artifactRoot, "release-first-run-4.png"), "first-run background preferences");
                Check(Find<CheckBox>(setup, "desktop-background").IsChecked == true && Find<CheckBox>(setup, "desktop-startup").IsChecked == false && Find<CheckBox>(setup, "desktop-minimized").IsChecked == false, "first-run desktop controls display the conservative startup defaults");
                Check(Descendants((DependencyObject)setup.Content).OfType<CheckBox>().All(c => !String.IsNullOrWhiteSpace(AutomationProperties.GetName(c))), "first-run desktop choices have explicit accessible names");
                Select(setup, "desktop-startup", true); Select(setup, "desktop-minimized", true); Select(setup, "desktop-background", false);
                Check(!Find<CheckBox>(setup, "desktop-minimized").IsEnabled && Find<CheckBox>(setup, "desktop-minimized").IsChecked == false && Find<CheckBox>(setup, "desktop-startup").IsChecked == true, "first-run prevents a hidden launch without background mode and retains the separate startup choice");
                Select(setup, "desktop-background", true); Select(setup, "desktop-minimized", true); Click(setup, "setup-back");
                Check(Find<CheckBox>(setup, "setup-administrator").IsChecked == requestAdministrator, "returning to administrator access retains only its staged selection");
                Click(setup, "setup-back");
                Check(Find<Button>(setup, "setup-competitive").IsEnabled, "competitive guidance remains reachable when moving back through setup");
                Click(setup, "setup-back");
                Check(Find<RadioButton>(setup, "setup-manual").IsChecked == true, "returning through setup preserves the staged manual-mode selection");
                Click(setup, "setup-next"); Click(setup, "setup-next"); Click(setup, "setup-next");
                Check(Find<CheckBox>(setup, "desktop-background").IsChecked == true && Find<CheckBox>(setup, "desktop-startup").IsChecked == true && Find<CheckBox>(setup, "desktop-minimized").IsChecked == true, "setup Back and Continue retain all staged desktop choices");
                Click(setup, "setup-next"); CheckDialog(Check, setup, Path.Combine(artifactRoot, "release-first-run-5.png"), "first-run review");
                string summary = TextOf((DependencyObject)setup.Content);
                Check(summary.Contains("Manual control") && summary.Contains("Start with Windows") && summary.Contains("Start hidden") && summary.Contains("COMPETITIVE SETTINGS") && summary.Contains("ACCESS"), "setup review reflects the actual staged profile, competitive guidance, access and desktop preferences");
                Check(Find<Button>(setup, "setup-finish").IsDefault && Find<Button>(setup, "setup-back").IsEnabled, "setup exposes an explicit Finish action and allows returning before commit");
                Check(SettingsSnapshot(serializer, dataField.GetValue(controller)) == baseline, "editing setup pages does not commit application settings before Finish");
                Click(setup, "setup-cancel");
                Check(SettingsSnapshot(serializer, dataField.GetValue(controller)) == baseline, "cancelling first-run discards staged choices and leaves setup incomplete");
                Check(!ExitOrRestartRequested(type, controller), "cancelling an administrator selection never queues elevation or application exit");
            }
            finally { setup.Close(); }
            var settings = (Window)type.GetMethod("CreateSettingsDialog", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(controller, null);
            try
            {
                CheckDialog(Check, settings, Path.Combine(artifactRoot, "release-settings-1.png"), "desktop settings preferences");
                Check(Find<Button>(settings, "settings-save").IsDefault && Find<Button>(settings, "settings-cancel").IsCancel, "settings provides keyboard default Save and Escape cancellation");
                Select(settings, "desktop-startup", true); Select(settings, "desktop-background", false);
                Check(!Find<CheckBox>(settings, "desktop-minimized").IsEnabled && Find<CheckBox>(settings, "desktop-minimized").IsChecked == false, "settings prevents a hidden launch after disabling background mode");
                Click(settings, "settings-next"); CheckDialog(Check, settings, Path.Combine(artifactRoot, "release-settings-2.png"), "desktop settings information");
                Check(Find<Button>(settings, "settings-setup").IsEnabled && Find<Button>(settings, "settings-diagnostics").IsEnabled, "settings information includes setup review and local diagnostics actions");
                Check(TextOf((DependencyObject)settings.Content).Contains("No account needed") && TextOf((DependencyObject)settings.Content).Contains("nothing is sent automatically"), "settings describes local operation and deliberate diagnostics export");
                Click(settings, "settings-back");
                Check(Find<CheckBox>(settings, "desktop-background").IsChecked == false && Find<CheckBox>(settings, "desktop-startup").IsChecked == true, "settings page navigation preserves staged preferences");
                Click(settings, "settings-cancel");
                Check(SettingsSnapshot(serializer, dataField.GetValue(controller)) == baseline, "cancelling settings preserves the saved desktop preferences and setup status");
            }
            finally { settings.Close(); }
            CommitChecks(Check, type, controller, dataField, dataPath, baseline, serializer);
        }
        finally { main.Close(); }
    }
    private static void CommitChecks(Action<bool, string> Check, Type type, object controller, FieldInfo dataField, string dataPath, string baseline, JavaScriptSerializer serializer)
    {
        // A directory at Storage's temp-file path forces a real local save
        // failure without changing production storage code or touching Windows.
        string blockedWrite = Path.Combine(dataPath, "settings.json.tmp"); Directory.CreateDirectory(blockedWrite);
        var desktopType = type.Assembly.GetType("LawmurfTweaks.AppDesktopPreferences");
        var draft = Activator.CreateInstance(desktopType); desktopType.GetProperty("StartWithWindows").SetValue(draft, true, null);
        bool rejected = false;
        try { type.GetMethod("CommitExperience", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(controller, new object[] { draft, (bool?)true }); }
        catch (TargetInvocationException error) { rejected = error.InnerException is IOException || error.InnerException is UnauthorizedAccessException; }
        finally { Directory.Delete(blockedWrite); }
        Check(rejected && SettingsSnapshot(serializer, dataField.GetValue(controller)) == baseline, "failed setup persistence rolls back the completion flag, boost mode and desktop preferences");
        var setup = (Window)type.GetMethod("CreateFirstRunDialog", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(controller, null);
        try
        {
            Find<RadioButton>(setup, "setup-manual").IsChecked = true; Click(setup, "setup-next"); Click(setup, "setup-next");
            if (Find<CheckBox>(setup, "setup-administrator").IsEnabled) Select(setup, "setup-administrator", true);
            Click(setup, "setup-next");
            Select(setup, "desktop-startup", true); Select(setup, "desktop-minimized", true); Click(setup, "setup-next"); Click(setup, "setup-finish");
            string json = File.ReadAllText(Path.Combine(dataPath, "settings.json")); var saved = serializer.Deserialize<AppData>(json);
            Check(saved.SetupCompleted && !saved.AutomaticGameProfiles && saved.Desktop.RunInBackground && saved.Desktop.StartWithWindows && saved.Desktop.StartMinimized, "Finish commits the reviewed first-run choices to the isolated data file");
            Check(TweakCatalog.Options.Count(o => o.Read(saved.Preferences)) == 5, "new manual setup persists the recommended five-control starting selection");
            Check((bool)dataField.GetValue(controller).GetType().GetProperty("SetupCompleted").GetValue(dataField.GetValue(controller), null), "setup completion becomes available only after a successful Finish commit");
            Check(!ExitOrRestartRequested(type, controller), "inspection-only Finish persists choices without requesting real elevation or restarting the app");
        }
        finally { setup.Close(); }
        var settings = (Window)type.GetMethod("CreateSettingsDialog", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(controller, null);
        try
        {
            Select(settings, "desktop-background", false); Select(settings, "desktop-startup", false); Click(settings, "settings-save");
            var saved = serializer.Deserialize<AppData>(File.ReadAllText(Path.Combine(dataPath, "settings.json")));
            Check(saved.SetupCompleted && !saved.AutomaticGameProfiles && !saved.Desktop.RunInBackground && !saved.Desktop.StartWithWindows && !saved.Desktop.StartMinimized, "Save updates normalized desktop settings while preserving completed setup and the manual boost choice");
        }
        finally { settings.Close(); }
    }
    private static void RuntimeChecks(Action<bool, string> Check, string artifactRoot, Assembly assembly)
    {
        var runtime = assembly.GetType("LawmurfTweaks.AppRuntime");
        Func<string, object[], object> invoke = (name, args) => runtime.GetMethod(name, BindingFlags.Public | BindingFlags.Static).Invoke(null, args);
        var dataType = assembly.GetType("LawmurfTweaks.AppData"); var data = Activator.CreateInstance(dataType);
        var desktopType = assembly.GetType("LawmurfTweaks.AppDesktopPreferences"); var desktop = dataType.GetProperty("Desktop").GetValue(data, null);
        Check(!(bool)invoke("CanStartHidden", new object[] { true, data }), "a background argument cannot hide an unfinished setup");
        dataType.GetProperty("SetupCompleted").SetValue(data, true, null);
        Check(!(bool)invoke("CanStartHidden", new object[] { true, data }), "an upgrade awaiting mode review cannot launch hidden");
        dataType.GetProperty("ModesConfigured").SetValue(data, true, null);
        Check((bool)invoke("CanStartHidden", new object[] { true, data }) && !(bool)invoke("CanStartHidden", new object[] { false, data }), "a completed setup honors an explicit background-launch request");
        desktopType.GetProperty("RunInBackground").SetValue(desktop, false, null);
        Check(!(bool)invoke("CanStartHidden", new object[] { true, data }) && !(bool)invoke("CanStartHidden", new object[] { true, null }), "background-disabled or missing settings cannot produce a hidden launch");
        Check((bool)invoke("ShouldHideOnClose", new object[] { true, true, true, false }), "close-to-tray requires completed setup, background mode and an available tray icon");
        foreach (var values in new[] { new object[] { false, true, true, false }, new object[] { true, false, true, false }, new object[] { true, true, false, false }, new object[] { true, true, true, true } })
            Check(!(bool)invoke("ShouldHideOnClose", values), "explicit exit or unavailable background prerequisites prevent close-to-tray");

        string appDirectory = Path.Combine(artifactRoot, "runtime-paths"); Directory.CreateDirectory(appDirectory);
        string manualData = Path.Combine(artifactRoot, "explicit data"), expectedInstalled = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LawmurfTweaks", "Data");
        Check((string)invoke("ResolveDataDirectory", new object[] { new string[0], appDirectory }) == Path.Combine(appDirectory, "Data"), "portable copies resolve their own adjacent data folder");
        Check((string)invoke("ResolveDataDirectory", new object[] { new[] { "--installed" }, appDirectory }) == expectedInstalled, "installed launches resolve per-user app data independently of program files");
        File.WriteAllText(Path.Combine(appDirectory, "installed.json"), "{}");
        Check((string)invoke("ResolveDataDirectory", new object[] { new string[0], appDirectory }) == expectedInstalled, "the installation marker selects the installed-data default");
        Check((string)invoke("ResolveDataDirectory", new object[] { new[] { "--installed", "--data-dir", manualData }, appDirectory }) == Path.GetFullPath(manualData), "an explicit data folder overrides installed markers and flags");
        Check(InvokeThrows<ArgumentException>(() => invoke("ResolveDataDirectory", new object[] { new[] { "--data-dir" }, appDirectory })), "missing explicit data-folder arguments are rejected");

        string executable = Path.Combine(appDirectory, "path with spaces", "LawmurfTweaks.exe");
        desktopType.GetProperty("RunInBackground").SetValue(desktop, true, null); desktopType.GetProperty("StartMinimized").SetValue(desktop, true, null);
        string command = (string)invoke("StartupCommand", new[] { (object)executable, manualData, desktop });
        Check(command.StartsWith("\"" + Path.GetFullPath(executable) + "\" --startup --data-dir \"" + Path.GetFullPath(manualData) + "\"", StringComparison.Ordinal) && command.EndsWith(" --background", StringComparison.Ordinal), "Windows startup quotes program/data paths and retains the explicit hidden-launch option");
        Check((bool)invoke("OwnsStartupCommand", new object[] { command, executable, manualData }), "startup ownership recognizes its exact executable and data identity");
        Check(!(bool)invoke("OwnsStartupCommand", new object[] { command, Path.Combine(appDirectory, "another.exe"), manualData })
            && !(bool)invoke("OwnsStartupCommand", new object[] { command, executable, manualData + "-other" })
            && !(bool)invoke("OwnsStartupCommand", new object[] { command + " --extra", executable, manualData }), "startup ownership excludes other copies, data folders and extra commands");
        desktopType.GetProperty("RunInBackground").SetValue(desktop, false, null);
        Check(!((string)invoke("StartupCommand", new[] { (object)executable, manualData, desktop })).Contains(" --background"), "a startup command cannot request a hidden launch while background mode is disabled");
        Check((string)invoke("QuoteArgument", new object[] { "a\"b" }) == "\"a\\\"b\"" && (string)invoke("QuoteArgument", new object[] { @"C:\Games\" }) == "\"C:\\Games\\\\\"", "command quoting preserves embedded quotes and trailing path separators");
        Check(InvokeThrows<ArgumentException>(() => invoke("QuoteArgument", new object[] { "bad\nargument" })), "startup command arguments reject embedded line breaks");
    }
    private static string SettingsSnapshot(JavaScriptSerializer serializer, object value)
    {
        return serializer.Serialize(OrderJsonProperties(serializer.DeserializeObject(serializer.Serialize(value))));
    }
    private static object OrderJsonProperties(object value)
    {
        var properties = value as IDictionary<string, object>;
        if (properties != null)
        {
            var sorted = new SortedDictionary<string, object>(StringComparer.Ordinal);
            foreach (var property in properties) sorted.Add(property.Key, OrderJsonProperties(property.Value));
            return sorted;
        }
        var items = value as object[];
        return items == null ? value : items.Select(OrderJsonProperties).ToArray();
    }
    private static bool ExitOrRestartRequested(Type type, object controller)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        return (bool)type.GetField("exitRequested", flags).GetValue(controller)
            || (bool)type.GetField("exiting", flags).GetValue(controller)
            || type.GetField("restartAction", flags).GetValue(controller) != null;
    }
    private static void IndependentPriorityChecks(Action<bool, string> Check, string artifactRoot, Assembly assembly)
    {
        string path = Path.Combine(artifactRoot, "saved-independent-priority"); Directory.CreateDirectory(path);
        var saved = new AppData { SetupCompleted = true, AutomaticGameProfiles = false };
        saved.Preferences.HighPerformance = false; saved.Preferences.BlockWindowsKey = false;
        saved.Preferences.PrioritiseGame = true; saved.Preferences.UnparkCores = false;
        File.WriteAllText(Path.Combine(path, "settings.json"), new JavaScriptSerializer().Serialize(saved));
        var storage = Activator.CreateInstance(assembly.GetType("LawmurfTweaks.Storage"), new object[] { path });
        var type = assembly.GetType("LawmurfTweaks.AppWindow"); var controller = Activator.CreateInstance(type, new object[] { storage, true });
        var window = (Window)type.GetProperty("Window").GetValue(controller, null);
        try
        {
            var state = type.GetField("data", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(controller);
            var preferences = state.GetType().GetProperty("Preferences").GetValue(state, null);
            Check((bool)preferences.GetType().GetProperty("PrioritiseGame").GetValue(preferences, null)
                && !(bool)preferences.GetType().GetProperty("UnparkCores").GetValue(preferences, null), "opening the production window preserves a saved priority choice independently of CPU unparking");
            var host = (StackPanel)window.FindName("PageHost");
            var tabs = Descendants(host).OfType<TabControl>().Single(t => Convert.ToString(t.Tag) == "tweak-tabs");
            tabs.SelectedItem = tabs.Items.Cast<TabItem>().Single(t => Convert.ToString(t.Tag) == "All");
            Check(Descendants(host).OfType<CheckBox>().Single(c => Convert.ToString(c.Tag) == "game-priority").IsChecked == true
                && Descendants(host).OfType<CheckBox>().Single(c => Convert.ToString(c.Tag) == "cpu-core").IsChecked == false, "manual production checkboxes reflect independent saved game priority and CPU-core selections");
        }
        finally { window.Close(); }
    }
    private static bool InvokeThrows<T>(Action action) where T : Exception
    { try { action(); return false; } catch (TargetInvocationException error) { return error.InnerException is T; } }
    private static void RecoveryConcurrencyChecks(Action<bool, string> Check, string artifactRoot)
    {
        string path = Path.Combine(artifactRoot, "serialized-recovery"); var store = new Storage(path);
        var journal = new BoostJournal();
        journal.Tweaks.Add(new TweakChange { Key = "sticky", Original = "baseline", Applied = "guarded", ApplyCompleted = true });
        store.Write("boost-journal.json", journal);
        using (var entered = new ManualResetEvent(false))
        using (var release = new ManualResetEvent(false))
        using (var secondAttempt = new ManualResetEvent(false))
        using (var secondFinished = new ManualResetEvent(false))
        {
            var firstPlatform = new RecoveryTweaks(entered, release); var secondPlatform = new RecoveryTweaks(null, null);
            var first = new BoostService(store, new UnusedRecoverySystem(), firstPlatform);
            var second = new BoostService(new Storage(path), new UnusedRecoverySystem(), secondPlatform);
            var errors = new Exception[2];
            var firstThread = new Thread(() => { try { first.Recover(); } catch (Exception error) { errors[0] = error; } }) { IsBackground = true };
            var secondThread = new Thread(() => { secondAttempt.Set(); try { second.Recover(); } catch (Exception error) { errors[1] = error; } finally { secondFinished.Set(); } }) { IsBackground = true };
            bool secondStarted = false;
            try
            {
                firstThread.Start(); Check(entered.WaitOne(3000), "the first recovery enters the fake restore while holding the per-data recovery gate");
                secondThread.Start(); secondStarted = true; Check(secondAttempt.WaitOne(1000), "the competing recovery is scheduled against the same journal");
                Check(!secondFinished.WaitOne(250) && secondPlatform.Restores == 0, "a competing recovery cannot restore the same journal while the first recovery is blocked");
                release.Set();
                Check(firstThread.Join(5000) && secondThread.Join(5000), "both recovery callers finish after the first restore is released");
                Check(errors.All(error => error == null), "serialized recovery completes without concurrent journal errors");
                Check(firstPlatform.Restores == 1 && secondPlatform.Restores == 0 && !first.Active && !second.Active && !store.Exists("boost-journal.json"), "the first caller restores once and the second observes the completed journal without repeating the change");
            }
            finally { release.Set(); firstThread.Join(5000); if (secondStarted) secondThread.Join(5000); }
        }
    }
    private sealed class RecoveryTweaks : ITweakPlatform
    {
        private readonly ManualResetEvent entered, release;
        private int restores;
        public int Restores { get { return Interlocked.CompareExchange(ref restores, 0, 0); } }
        public RecoveryTweaks(ManualResetEvent enteredEvent, ManualResetEvent releaseEvent) { entered = enteredEvent; release = releaseEvent; }
        public TweakChange Prepare(string key, int pid, string argument) { throw new InvalidOperationException("Recovery must not prepare a new native setting."); }
        public void Apply(TweakChange change) { throw new InvalidOperationException("Recovery must not apply a new native setting."); }
        public void Restore(TweakChange change)
        {
            Interlocked.Increment(ref restores);
            if (entered != null) entered.Set();
            if (release != null && !release.WaitOne(5000)) throw new TimeoutException("The test did not release its fake restoration.");
        }
    }
    private static void RecoveryGenerationChecks(Action<bool, string> Check, string artifactRoot)
    {
        var store = new Storage(Path.Combine(artifactRoot, "watchdog-generation"));
        string generation = Guid.NewGuid().ToString("N");
        var journal = new BoostJournal { StartedUtc = DateTime.UtcNow, Generation = generation };
        journal.Tweaks.Add(new TweakChange { Key = "sticky", Original = "baseline", Applied = "guarded", ApplyCompleted = true });
        store.Write("boost-journal.json", journal); string before = File.ReadAllText(store.FilePath("boost-journal.json"));
        var platform = new RecoveryTweaks(null, null); var service = new BoostService(store, new UnusedRecoverySystem(), platform);
        service.Recover(Guid.NewGuid().ToString("N"));
        Check(platform.Restores == 0 && !service.Active && File.ReadAllText(store.FilePath("boost-journal.json")) == before, "an old watchdog generation leaves the replacement session journal and settings untouched");
        service.Recover(generation);
        Check(platform.Restores == 1 && !service.Active && !store.Exists("boost-journal.json"), "the matching watchdog generation restores exactly its own boost session");
        journal.Generation = null; store.Write("boost-journal.json", journal); service.Recover();
        Check(platform.Restores == 2 && !store.Exists("boost-journal.json"), "ordinary startup recovery still accepts legacy journals without a generation identifier");
    }
    private sealed class UnusedRecoverySystem : IBoostSystem
    {
        public string GetPowerScheme() { throw new InvalidOperationException("Unexpected system request during isolated recovery."); }
        public void SetPowerScheme(string value) { throw new InvalidOperationException("Unexpected system request during isolated recovery."); }
        public PriorityChange Inspect(int pid, int priority) { throw new InvalidOperationException("Unexpected process request during isolated recovery."); }
        public bool IsSameProcess(PriorityChange change) { throw new InvalidOperationException("Unexpected process request during isolated recovery."); }
        public int GetPriority(int pid) { throw new InvalidOperationException("Unexpected process request during isolated recovery."); }
        public void SetPriority(int pid, int priority) { throw new InvalidOperationException("Unexpected process request during isolated recovery."); }
    }
    private static T Find<T>(Window dialog, string tag) where T : FrameworkElement
    { return Descendants((DependencyObject)dialog.Content).OfType<T>().Single(c => Convert.ToString(c.Tag) == tag); }
    private static void Click(Window dialog, string tag)
    { Find<Button>(dialog, tag).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
    private static void Select(Window dialog, string tag, bool selected)
    {
        var check = Find<CheckBox>(dialog, tag); check.IsChecked = selected; check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    private static void CheckDialog(Action<bool, string> Check, Window dialog, string path, string description)
    {
        Render(dialog, path, 800, 539); var content = (FrameworkElement)dialog.Content;
        Check(!Descendants(content).OfType<ScrollViewer>().Any() && !Descendants(content).OfType<Expander>().Any(), description + " stays available without scrolling or collapsed controls");
        var controls = Descendants(content).OfType<Control>().Where(c => c is Button || c is CheckBox || c is RadioButton).ToList();
        Check(controls.All(c => FitsWithin(c, content)), description + " keeps every action and choice inside its window");
        Check(controls.Where(c => c.IsEnabled).All(c => c.Focusable && c.IsTabStop), description + " keeps enabled controls available to keyboard navigation");
        var body = Descendants(content).OfType<StackPanel>().Single(p => Convert.ToString(p.Tag) == "setup-body" || Convert.ToString(p.Tag) == "settings-body");
        Check(body.Children.OfType<FrameworkElement>().All(child => FitsWithin(child, body)), description + " fits explanatory content above the footer");
        Check(Descendants(content).OfType<Border>().All(b => b.CornerRadius.Equals(new CornerRadius(0))), description + " retains square panels");
    }
    private static string TextOf(DependencyObject element)
    { return String.Join("\n", Descendants(element).OfType<TextBlock>().Select(t => t.Text)); }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject element)
    {
        yield return element;
        foreach (object child in LogicalTreeHelper.GetChildren(element))
        {
            var dependency = child as DependencyObject;
            if (dependency != null) foreach (var item in Descendants(dependency)) yield return item;
        }
    }
    private static bool FitsWithin(FrameworkElement child, FrameworkElement container)
    {
        Point a = child.TranslatePoint(new Point(0, 0), container), b = child.TranslatePoint(new Point(child.ActualWidth, child.ActualHeight), container);
        return a.X >= -1 && a.Y >= -1 && b.X <= container.ActualWidth + 1 && b.Y <= container.ActualHeight + 1;
    }
    private static void Render(Window window, string path, int width, int height)
    {
        var content = (FrameworkElement)window.Content;
        content.Measure(new Size(width, height)); content.Arrange(new Rect(0, 0, width, height)); content.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(content);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(path)) encoder.Save(file);
    }
}
