using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LawmurfTweaks;

public static class ModeChecks
{
    public static void Run(Action<bool, string> Check, Func<string, Storage> Store, string root)
    { Policies(Check); BackgroundSelection(Check); Lifecycle(Check, Store); Interface(Check, root); }
    private static void Policies(Action<bool, string> Check)
    {
        Check(BoostModes.All.Select(m => m.Id).SequenceEqual(new[] { "ultimate", "performance", "open" }), "the three requested boost modes have stable identifiers");
        Check(new AppData().BoostMode == BoostModes.Performance && BoostModes.Normalize("unknown") == BoostModes.Performance && BoostModes.Normalize(null) == BoostModes.Performance, "new or unrecognised mode settings use Performance");
        var old = new JavaScriptSerializer().Deserialize<AppData>("{\"Preferences\":{},\"Games\":[]}");
        Check(old.BoostMode == BoostModes.Performance && !old.ModesConfigured && !new AppData().ModesConfigured, "new and previous-version settings require a mode review before automatic app pauses");
        var upgraded = new JavaScriptSerializer().Deserialize<AppData>("{\"SetupCompleted\":true,\"AutomaticGameProfiles\":false,\"Preferences\":{\"BackgroundApps\":[\"chrome\"]},\"Games\":[]}");
        Check(upgraded.SetupCompleted && !upgraded.ModesConfigured && !upgraded.AutomaticGameProfiles && upgraded.Preferences.BackgroundApps.Single() == "chrome", "a completed legacy setup still needs the new review and preserves saved manual choices");
        var ultimate = BoostModes.PauseTargets("ultimate"); var performance = BoostModes.PauseTargets("performance"); var open = BoostModes.PauseTargets("open");
        Check(ultimate.Count == 52 && performance.Count == 43 && open.Count == 10, "mode policies choose 52, 43 and 10 independent app groups");
        foreach (string name in new[] { "Widgets", "WidgetService", "wallpaper32", "wallpaper64", "iCloudDrive", "iCloudServices" })
            Check(performance.Any(t => t.ProcessNames.Contains(name, StringComparer.OrdinalIgnoreCase)) && !WindowsSystem.IsProtectedName(name), "Performance and Ultimate can pause the 2.2.0 app group for " + name);
        Check(open.Any(t => t.ProcessName == "iCloudDrive") && !open.Any(t => t.ProcessName == "wallpaper32" || t.ProcessName == "Widgets"), "Open adds only windowless iCloud syncing");
        Check(open.All(t => performance.Any(p => p.Id == t.Id)) && performance.All(t => ultimate.Any(p => p.Id == t.Id)), "less intrusive modes use strict subsets of the optional app targets");
        foreach (string name in new[] { "Discord", "Spotify", "Zoom", "ms-teams", "slack", "WhatsApp", "Telegram", "Signal" })
            Check(!performance.Any(t => t.ProcessNames.Contains(name, StringComparer.OrdinalIgnoreCase)) && ultimate.Any(t => t.ProcessNames.Contains(name, StringComparer.OrdinalIgnoreCase)), "Performance preserves a useful app that Ultimate can pause: " + name);
        foreach (string name in new[] { "NvContainer", "NVIDIA App", "NVIDIA Share", "NVIDIA Overlay", "RadeonSoftware", "audiodg", "Steam", "steamwebhelper", "EasyAntiCheat", "obs64" })
            Check(WindowsSystem.IsProtectedName(name) && !ultimate.Any(t => t.ProcessNames.Contains(name, StringComparer.OrdinalIgnoreCase)), "all modes preserve drivers, launchers, recording and system components: " + name);
        var game = new Game { Name = "Fortnite", Executable = @"C:\Games\FortniteClient-Win64-Shipping.exe" };
        var decisions = BoostModes.All.Select(m => GameProfiles.DecideForMode(game, m.Id)).ToList();
        Check(decisions.Select(d => d.Signature).Distinct().Count() == 3 && decisions[0].EnabledIds.Count > decisions[1].EnabledIds.Count && decisions[1].EnabledIds.Count > decisions[2].EnabledIds.Count, "the same competitive title produces distinct mode signatures and selected action sets");
        Check(decisions.Take(2).All(d => d.Options.TrimWorkingSets && d.Options.PressureAwareRamTrim) && !decisions[2].Options.TrimWorkingSets && !decisions[2].Options.PressureAwareRamTrim, "Performance and Ultimate request pressure-aware RAM optimisation while Open keeps app working sets");
        Check(decisions.All(d => d.Options.PrioritiseGame && d.Options.PreventEfficiencyThrottling && d.Options.TrackBackgroundApps && !d.Options.DisableCpuIdle && !d.Options.SuspendExplorer && !d.Options.ClearClipboard), "competitive modes retain game priority/QoS without intrusive idle, shell or clipboard changes");
        Check(decisions[0].Options.PauseUpdates && !decisions[1].Options.PauseUpdates && !decisions[2].Options.PauseUpdates, "only Ultimate pauses Windows Update by default");
        Check(decisions[2].Options.BackgroundOnly && !decisions[0].Options.BackgroundOnly && !decisions[1].Options.BackgroundOnly, "Open mode limits pauses to windowless app families");
        Check(decisions.All(d => d.Options.LowerBackgroundCpuPriority && d.Options.LowerBackgroundMemoryPriority && d.Options.BackgroundEcoQos && d.Options.BackgroundResourceApps.Count > 0), "every automatic mode has reviewed soft CPU, memory and QoS targets as well as its own pause policy");
        Check(BoostModes.ResourceTargets("open").Count == 43 && BoostModes.ResourceTargets("performance").Count == 43 && BoostModes.ResourceTargets("ultimate").Count == 52, "Open softly manages the larger work/browser set while keeping visible apps running");
        foreach (string name in new[] { "Discord", "Spotify", "Zoom", "ms-teams", "slack", "WhatsApp", "PhoneExperienceHost", "Telegram", "Signal" })
            Check(!decisions[1].Options.BackgroundResourceApps.Contains(name, StringComparer.OrdinalIgnoreCase) && !decisions[2].Options.BackgroundResourceApps.Contains(name, StringComparer.OrdinalIgnoreCase), "Performance and Open preserve communication/music from soft controls too: " + name);
        foreach (string name in new[] { "vivaldi", "waterfox", "notepad++", "sublime_text", "idea64", "pycharm64", "webstorm64", "rider64", "studio64", "GitHubDesktop", "Everything", "MEGAsync" })
            Check(TweakCatalog.IsKnownApp(name) && performance.Count(t => t.ProcessNames.Contains(name, StringComparer.OrdinalIgnoreCase)) == 1, "new optional app has one exact reviewed target: " + name);
        Check(open.Any(t => t.ProcessName == "Everything") && open.Any(t => t.ProcessName == "MEGAsync"), "Open can pause reviewed windowless search and cloud-sync apps");
        var manual = new Preferences { HighPerformance = false, BlockWindowsKey = false };
        TweakCatalog.Options.Single(t => t.Id == "background-cpu").Write(manual, true);
        Check(manual.BackgroundResourceApps.Count > 0 && !manual.BackgroundResourceApps.Contains("Discord", StringComparer.OrdinalIgnoreCase) && !manual.SuspendApps && manual.HasBackgroundResourceTweaks, "manual soft controls receive useful work/browser targets without enabling suspension or changing communication apps");
        foreach (string mode in new[] { "performance", "ultimate" })
        {
            var general = GameProfiles.DecideForMode(new Game { Name = "Custom game", Executable = @"C:\Games\CustomGame.exe" }, mode);
            var lightGame = GameProfiles.DecideForMode(new Game { Name = "Terraria", Executable = @"C:\Games\Terraria.exe" }, mode);
            Check(general.Options.PrioritiseGame && general.Options.PreventEfficiencyThrottling && lightGame.Options.PrioritiseGame && lightGame.Options.PreventEfficiencyThrottling, "stronger modes request reversible game CPU priority and HighQoS across every game tier: " + mode);
        }
        Check(!GameProfiles.DecideForMode(new Game { Name = "Terraria", Executable = @"C:\Games\Terraria.exe" }, "open").Options.HighPerformance, "Open keeps the light title's original power preference while reducing background contention");
        var light = GameProfiles.DecideForMode(new Game { Name = "Terraria", Executable = @"C:\Games\Terraria.exe" }, "ultimate");
        Check(light.Options.HighPerformance && light.Options.UnparkCores && light.Options.PrioritiseGame && light.Options.PreventEfficiencyThrottling, "Ultimate requests its strongest reversible CPU controls for a light title too");
        foreach (string id in new[] { "ultimate", "performance", "open" }) Check(GameProfiles.DecideForMode(null, id).EnabledIds.Count == 0, "no mode pauses apps or changes settings while waiting for a game: " + id);
        decisions[0].Options.BackgroundApps.Clear();
        decisions[0].Options.BackgroundResourceApps.Clear();
        Check(GameProfiles.DecideForMode(game, "ultimate").Options.BackgroundApps.Count >= 49 && GameProfiles.DecideForMode(game, "ultimate").Options.BackgroundResourceApps.Count >= 49 && new AppData().Preferences.BackgroundApps.Count == 0 && new AppData().Preferences.BackgroundResourceApps.Count == 0, "mode construction returns independent pause/resource settings and leaves saved manual selections alone");
    }
    private static BackgroundProcessSnapshot P(int pid, string name, long ticks, bool visible = false, bool foreground = false)
    { return new BackgroundProcessSnapshot { Pid = pid, Name = name, StartTicks = ticks, Visible = visible, Foreground = foreground, Manageable = true }; }
    private static void BackgroundSelection(Action<bool, string> Check)
    {
        var options = new Preferences { SuspendApps = true, BackgroundApps = new List<string> { "chrome", "Discord", "Acrobat", "AcroRd32", "NvContainer" } };
        var items = new[] { P(1, "chrome", 100, true), P(2, "chrome", 200), P(3, "Discord", 300, false, true), P(4, "NvContainer", 400), P(5, "Acrobat", 500), P(6, "AcroRd32", 600, true), P(7, "unknown", 700) };
        Check(BackgroundAppPolicy.Select(items, options, new int[0]).Select(p => p.Pid).SequenceEqual(new[] { 1, 2, 5, 6 }), "only selected manageable apps can be paused; foreground and protected names stay available");
        options.BackgroundOnly = true;
        Check(BackgroundAppPolicy.Select(items, options, new int[0]).Count == 0, "Open protects every child and executable alias of a visible app family");
        options.BackgroundOnly = false;
        Check(!BackgroundAppPolicy.Select(items, options, new[] { 1 }).Any(p => p.Name == "chrome"), "all processes in a tracked game family are excluded from app pauses");
        Check(!BackgroundAppPolicy.Select(new[] { P(5, "Acrobat", 500), P(6, "AcroRd32", 600, false, true) }, options, new int[0]).Any(), "foreground protection spans the Acrobat/Reader alias family");
        var inaccessible = P(9, "chrome", 900); inaccessible.Manageable = false;
        Check(BackgroundAppPolicy.Select(new[] { inaccessible, P(0, "chrome", 1), P(10, "chrome", 0) }, options, new int[0]).Count == 0, "inaccessible and incomplete process identities are skipped");
        options.BackgroundOnly = true; options.BackgroundResourceApps = new List<string> { "chrome", "Acrobat", "AcroRd32", "unknown", "NvContainer" };
        Check(BackgroundAppPolicy.SelectResources(items, options, new int[0]).Select(p => p.Pid).SequenceEqual(new[] { 1, 2, 5, 6, 7 }), "soft controls retain visible unfocused apps as targets while excluding protected and foreground families");
        Check(!BackgroundAppPolicy.SelectResources(new[] { P(5, "Acrobat", 500), P(6, "AcroRd32", 600, false, true) }, options, new int[0]).Any(), "resource foreground protection covers every alias in the same cached family");
        Check(BackgroundAppPolicy.SameFamily("acrobat", "ACRORD32") && BackgroundAppPolicy.SameFamily("CustomEditor", "customeditor") && !BackgroundAppPolicy.SameFamily("CustomEditor", "OtherEditor"), "cached family lookup retains alias and unknown custom-name semantics");
        Check(BackgroundAppPolicy.SelectResources(new[] { P(1, "chrome", 100), P(1, "chrome", 100), P(2, "chrome", 200) }, options, new[] { 2 }).Count == 0, "resource policies deduplicate identities and exclude a tracked game's entire app family");
    }
    private static Preferences Options()
    { return new Preferences { HighPerformance = false, SuspendApps = true, TrackBackgroundApps = true, BackgroundApps = new List<string> { "chrome" } }; }
    private static void Lifecycle(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var source = new Inventory(); source.Items.Add(P(101, "chrome", 1001));
        var store = Store("mode-background-session"); var platform = new Platform(store, source); var service = new BoostService(store, new NoSystem(), platform, source);
        var options = Options(); service.Start(options, new[] { 42 }, () => { });
        Check(platform.Applies == 1 && platform.Journaled && service.Journal.Tweaks.Single().StartTicks == 1001, "background apps are identity-checked and journaled before a pause");
        options.BackgroundApps.Clear(); source.Items.Add(P(102, "chrome", 1002)); service.IncludeGames(new[] { 42 }, false); service.IncludeGames(new[] { 42 }, false);
        Check(platform.Applies == 2 && platform.Prepares == 2 && service.Journal.Options.BackgroundApps.Contains("chrome"), "later optional app processes are paused once using the saved session policy");
        source.Items[0].StartTicks = 9001; service.IncludeGames(new[] { 42 }, false);
        Check(platform.Applies == 3 && service.Journal.Tweaks.Count == 3, "a reused PID with a new creation time receives its own recovery identity");
        platform.FailRestore = true; service.Restore(); Check(service.Active && store.Exists("boost-journal.json"), "failed app restoration retains the mode session journal");
        platform.FailRestore = false; service.Restore();
        Check(!service.Active && platform.LiveRestores == 2 && !store.Exists("boost-journal.json"), "mode exit restores current process instances and skips an exited or reused identity");
        source = new Inventory(); source.Items.Add(P(101, "chrome", 1001)); store = Store("mode-one-pass-manual"); platform = new Platform(store, source); service = new BoostService(store, new NoSystem(), platform, source);
        options = Options(); options.TrackBackgroundApps = false; service.Start(options, new int[0], () => { }); source.Items.Add(P(102, "chrome", 1002)); service.IncludeGames(new int[0], false);
        Check(source.Captures == 1 && platform.Applies == 1, "legacy manual selections retain their one-shot app pause behaviour"); service.Restore();
        source = new Inventory(); source.Items.Add(P(101, "chrome", 1001)); store = Store("mode-pid-race"); platform = new Platform(store, source) { ChangedIdentity = true }; service = new BoostService(store, new NoSystem(), platform, source);
        service.Start(Options(), new int[0], () => { });
        Check(platform.Applies == 0 && service.Journal.Tweaks.Count == 0, "a process that changes identity between enumeration and preparation is never paused"); service.Restore();
        source = new Inventory(); store = Store("mode-no-selected-apps"); platform = new Platform(store, source); service = new BoostService(store, new NoSystem(), platform, source);
        service.Start(new Preferences { HighPerformance = false }, new int[0], () => { }); service.IncludeGames(new int[0], false);
        Check(source.Captures == 0, "sessions without selected app work perform no background enumeration"); service.Restore();
        source = new Inventory(); source.Items.Add(P(101, "chrome", 1001)); store = Store("mode-transition"); platform = new Platform(store, source); service = new BoostService(store, new NoSystem(), platform, source); var session = new GameProfileSession(service);
        var first = new GameProfileDecision { Signature = "ultimate", Options = Options() }; var second = new GameProfileDecision { Signature = "open", Options = new Preferences { HighPerformance = false } };
        session.Apply("game", first, new[] { 42 }, () => { }); platform.FailRestore = true; var blocked = session.Apply("game", second, new[] { 42 }, () => { });
        Check(blocked.RestorePending && !blocked.Started && session.AppliedProfile.Signature == "ultimate", "changing modes cannot replace a session whose apps still need restoration");
        platform.FailRestore = false; var changed = session.Apply("game", second, new[] { 42 }, () => { });
        Check(changed.Started && platform.LiveRestores == 1 && session.AppliedProfile.Signature == "open", "successful mode changes restore the previous paused apps before starting the replacement"); session.Restore();
    }
    private static void Interface(Action<bool, string> Check, string root)
    {
        var assembly = Assembly.LoadFile(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "dist", "LawmurfTweaks.exe")));
        var storage = Activator.CreateInstance(assembly.GetType("LawmurfTweaks.Storage"), new object[] { Path.Combine(root, "mode-ui") }); var type = assembly.GetType("LawmurfTweaks.AppWindow");
        var controller = Activator.CreateInstance(type, new object[] { storage, true }); var window = (Window)type.GetProperty("Window").GetValue(controller, null);
        var data = type.GetField("data", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(controller); var dataType = data.GetType();
        var game = Activator.CreateInstance(assembly.GetType("LawmurfTweaks.Game")); game.GetType().GetProperty("Name").SetValue(game, "Fortnite", null); game.GetType().GetProperty("Executable").SetValue(game, @"C:\Games\FortniteClient-Win64-Shipping.exe", null);
        type.GetField("activeGame", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(controller, game);
        var navigate = type.GetMethod("Navigate", BindingFlags.Instance | BindingFlags.NonPublic); var factory = assembly.GetType("LawmurfTweaks.GameProfiles").GetMethod("DecideForMode");
        foreach (var mode in BoostModes.All)
        {
            dataType.GetProperty("BoostMode").SetValue(data, mode.Id, null); var decision = factory.Invoke(null, new[] { game, (object)mode.Id }); type.GetField("profileDecision", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(controller, decision); navigate.Invoke(controller, new object[] { "Booster" });
            Render(window, Path.Combine(root, "mode-" + mode.Id + "-1080.png"), 1080, 709);
            var host = (FrameworkElement)window.FindName("PageHost"); var picker = Descendants(host).OfType<ComboBox>().Single(c => Convert.ToString(c.Tag) == "boost-mode");
            Check(picker.Items.Count == 3 && (string)picker.SelectedItem.GetType().GetProperty("Id").GetValue(picker.SelectedItem, null) == mode.Id, "the main window exposes and selects the requested mode: " + mode.Name);
            var tabs = Descendants(host).OfType<TabControl>().Single(t => Convert.ToString(t.Tag) == "tweak-tabs");
            tabs.SelectedItem = tabs.Items.Cast<TabItem>().Single(t => Convert.ToString(t.Tag) == "All");
            Render(window, Path.Combine(root, "mode-" + mode.Id + "-all-1080.png"), 1080, 709);
            var scroll = (ScrollViewer)window.FindName("PageScroll");
            var checkboxes = Descendants(host).OfType<CheckBox>().ToList();
            Check(Fits(picker, scroll) && checkboxes.All(c => Fits(c, host) && c.ActualHeight >= 20), "the mode selector fits the viewport and every selection has a larger reachable target: " + mode.Name);
            Check(checkboxes.Count(c => Convert.ToString(c.Tag) != "automatic-mode") == TweakCatalog.Options.Count && scroll.ExtentHeight + 1 >= host.ActualHeight, "all catalogue actions remain reachable through the booster scroll extent: " + mode.Name);
            int expected = ((IEnumerable<string>)decision.GetType().GetProperty("EnabledIds").GetValue(decision, null)).Count();
            Check(Descendants(host).OfType<CheckBox>().Count(c => c.IsChecked == true && Convert.ToString(c.Tag) != "automatic-mode") == expected, "actual production checkboxes reflect the mode policy: " + mode.Name);
        }
        var setup = (Window)type.GetMethod("CreateFirstRunDialog", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(controller, null); var combo = Descendants((DependencyObject)setup.Content).OfType<ComboBox>().Single();
        combo.SelectedItem = assembly.GetType("LawmurfTweaks.BoostModes").GetMethod("Get").Invoke(null, new object[] { "ultimate" });
        for (int i = 0; i < 4; i++) Descendants((DependencyObject)setup.Content).OfType<Button>().Single(b => Convert.ToString(b.Tag) == "setup-next").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Descendants((DependencyObject)setup.Content).OfType<Button>().Single(b => Convert.ToString(b.Tag) == "setup-finish").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var saved = new JavaScriptSerializer().Deserialize<AppData>(File.ReadAllText(Path.Combine(root, "mode-ui", "settings.json")));
        Check((string)dataType.GetProperty("BoostMode").GetValue(data, null) == "ultimate" && saved.BoostMode == "ultimate" && saved.ModesConfigured, "first-run Finish saves the reviewed boost mode and completes its review without native integration in inspection mode");
        navigate.Invoke(controller, new object[] { "Booster" });
        var livePicker = Descendants((DependencyObject)window.FindName("PageHost")).OfType<ComboBox>().Single(c => Convert.ToString(c.Tag) == "boost-mode");
        livePicker.SelectedItem = assembly.GetType("LawmurfTweaks.BoostModes").GetMethod("Get").Invoke(null, new object[] { "open" });
        saved = new JavaScriptSerializer().Deserialize<AppData>(File.ReadAllText(Path.Combine(root, "mode-ui", "settings.json")));
        Check(saved.BoostMode == "open" && saved.ModesConfigured && saved.Preferences.BackgroundApps.Count == 0, "changing the production mode picker persists the mode while keeping saved manual app choices independent");
        setup.Close(); window.Close();
        string rollbackPath = Path.Combine(root, "mode-setup-rollback");
        storage = Activator.CreateInstance(assembly.GetType("LawmurfTweaks.Storage"), new object[] { rollbackPath });
        controller = Activator.CreateInstance(type, new object[] { storage, true });
        window = (Window)type.GetProperty("Window").GetValue(controller, null);
        data = type.GetField("data", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(controller);
        Directory.CreateDirectory(Path.Combine(rollbackPath, "settings.json"));
        bool failed = false;
        try { type.GetMethod("CommitSetup", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(controller, new[] { dataType.GetProperty("Desktop").GetValue(data, null), (object)true, "ultimate" }); }
        catch (TargetInvocationException) { failed = true; }
        Check(failed && !(bool)dataType.GetProperty("ModesConfigured").GetValue(data, null) && !(bool)dataType.GetProperty("SetupCompleted").GetValue(data, null) && (string)dataType.GetProperty("BoostMode").GetValue(data, null) == "performance", "failed setup persistence rolls back the mode and keeps automatic monitoring gated");
        window.Close();
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject node)
    { yield return node; foreach (object child in LogicalTreeHelper.GetChildren(node)) { var element = child as DependencyObject; if (element != null) foreach (var next in Descendants(element)) yield return next; } }
    private static bool Fits(FrameworkElement child, FrameworkElement container)
    { Point end = child.TranslatePoint(new Point(child.ActualWidth, child.ActualHeight), container); return end.X <= container.ActualWidth + 1 && end.Y <= container.ActualHeight + 1; }
    private static void Render(Window window, string path, int width, int height)
    { var element = (FrameworkElement)window.Content; element.Measure(new Size(width, height)); element.Arrange(new Rect(0, 0, width, height)); element.UpdateLayout(); var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(element); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap)); using (var output = File.Create(path)) png.Save(output); }
    private sealed class Inventory : IBackgroundProcessSource
    { public readonly List<BackgroundProcessSnapshot> Items = new List<BackgroundProcessSnapshot>(); public int Captures; public List<BackgroundProcessSnapshot> Capture(IEnumerable<string> names) { Captures++; return Items.ToList(); } }
    private sealed class Platform : ITweakPlatform
    {
        private readonly Storage store; private readonly Inventory inventory; public int Prepares, Applies, LiveRestores; public bool Journaled = true, FailRestore, ChangedIdentity;
        public Platform(Storage value, Inventory source) { store = value; inventory = source; }
        public TweakChange Prepare(string key, int pid, string argument) { Prepares++; var item = inventory.Items.Single(p => p.Pid == pid); return new TweakChange { Key = key, Pid = pid, StartTicks = item.StartTicks + (ChangedIdentity ? 1 : 0), Original = "running", Applied = "paused" }; }
        public void Apply(TweakChange change) { Applies++; var journal = store.Read<BoostJournal>("boost-journal.json", () => null); Journaled &= journal.Tweaks.Any(t => t.Pid == change.Pid && t.StartTicks == change.StartTicks); }
        public void Restore(TweakChange change) { if (FailRestore) throw new IOException("simulated mode recovery failure"); if (inventory.Items.Any(p => p.Pid == change.Pid && p.StartTicks == change.StartTicks)) LiveRestores++; }
    }
    private sealed class NoSystem : IBoostSystem
    { public string GetPowerScheme() { throw new Exception("Unexpected OS access"); } public void SetPowerScheme(string value) { throw new Exception("Unexpected OS access"); } public PriorityChange Inspect(int pid, int priority) { throw new Exception("Unexpected OS access"); } public bool IsSameProcess(PriorityChange c) { throw new Exception("Unexpected OS access"); } public int GetPriority(int pid) { throw new Exception("Unexpected OS access"); } public void SetPriority(int pid, int priority) { throw new Exception("Unexpected OS access"); } }
}
