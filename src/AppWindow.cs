using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace LawmurfTweaks
{
    public sealed partial class AppWindow
    {
        public Window Window { get; private set; }
        private readonly Storage store;
        private readonly AppData data;
        private readonly BoostService boost;
        private GpuPreferences gpuPreferences;
        private bool? gpuChoicePreview; // hidden renders only
        private GpuPreferences Gpu { get { return gpuPreferences ?? (gpuPreferences = new GpuPreferences(store, inspectionOnly ? new MemoryGpuPreferenceRegistry() : null)); } }
        private readonly GameProfileSession sessions;
        private readonly GameSelectionState selection = new GameSelectionState();
        private readonly Telemetry telemetry = new Telemetry();
        private readonly List<Sample> history = new List<Sample>();
        private readonly Dictionary<string, TextBlock> labels = new Dictionary<string, TextBlock>();
        private readonly List<TelemetryChart> charts = new List<TelemetryChart>();
        private readonly Dictionary<string, Button> nav = new Dictionary<string, Button>();
        private bool closeLogged;
        private readonly DispatcherTimer timer;
        private readonly Stopwatch recoveryRetryClock = Stopwatch.StartNew();
        private readonly bool inspectionOnly, backgroundRequested, openWindow;
        private TrayHost tray;
        private bool loadedOnce, exitRequested, externalExit, exiting, monitoringStarted, setupElevationRequested;
        private Action restartAction;
        private bool allowPendingRecoveryRestart;
        private readonly StackPanel host;
        private readonly TextBlock status, power, clock;
        private Sample latest;
        private RigInfo rig;
        private InputGuard input;
        private Game activeGame;
        private GameProfileDecision profileDecision = GameProfiles.Decide(null);
        private bool detecting, focusUpdating, focusQueued, resourceFocusQueued;
        private volatile bool keyGuardRequested;
        private string page = "Booster";
        private bool busy, rigLoading, hadGame, restoreQueued, closing;
        private int watchdogPid;
        private long watchdogStartTicks;
        private string watchdogMarker;
        private int ticks;
        private string selectedGameId;
        private volatile List<int> gamePids = new List<int>();
        private List<GameProcessSnapshot> gameProcesses = new List<GameProcessSnapshot>();
        private static readonly Brush Accent = Brush("#FFFFFF"), Muted = Brush("#AAAAAA"), Text = Brush("#FFFFFF");
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        public AppWindow(Storage storage, bool inspectionOnly = false) : this(storage, inspectionOnly, false) { }
        public AppWindow(Storage storage, bool inspectionOnly, bool backgroundRequested)
            : this(storage, inspectionOnly, backgroundRequested, false) { }

        public AppWindow(Storage storage, bool inspectionOnly, bool backgroundRequested, bool openWindow)
        {
            this.inspectionOnly = inspectionOnly; this.backgroundRequested = backgroundRequested; this.openWindow = openWindow;
            store = storage; data = store.Read("settings.json", () => new AppData());
            if (data == null || data.Preferences == null || data.Games == null) throw new InvalidDataException("The settings file is incomplete; the original file has been preserved.");
            if (data.Desktop == null) data.Desktop = new AppDesktopPreferences(); data.Desktop.Normalize();
            if (data.Performance == null) data.Performance = new PerformancePreferences(); data.Performance.Normalize();
            if (data.KeepApps == null) data.KeepApps = new List<string>();
            try { performanceHistory = new PerformanceHistory(store); }
            catch (Exception error) { store.Log("FPS history unavailable; original file preserved: " + error.Message); }
            if (!String.IsNullOrWhiteSpace(data.Performance.LastSummary)) performanceStatus = data.Performance.LastSummary.Split('\n').Skip(1).FirstOrDefault() ?? performanceStatus;
            data.BoostMode = BoostModes.Normalize(data.BoostMode);
            data.NormalizeModes();
            data.Preferences = PerformanceScope.ForSession(data.Preferences);
            boost = new BoostService(store, new WindowsSystem(), new WindowsTweaks(() => GameDetector.IsGameForeground(gamePids), store));
            var recovered = ReadRecoveryAtStartup();
            if (!inspectionOnly) AppRuntime.CleanupStaleWatchdogMarkers(store, AppRuntime.ProcessIdentityMayBeAlive);
            sessions = new GameProfileSession(boost, recovering: true);
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Shell.xaml")) Window = (Window)XamlReader.Load(stream);
            using (var iconStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Lawmurf.ico"))
                if (iconStream != null) Window.Icon = System.Windows.Media.Imaging.BitmapFrame.Create(iconStream, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            host = (StackPanel)Window.FindName("PageHost"); status = (TextBlock)Window.FindName("StatusLabel"); power = (TextBlock)Window.FindName("PowerLabel"); clock = (TextBlock)Window.FindName("TimeLabel");
            var navigation = (StackPanel)Window.FindName("Navigation");
            foreach (string name in new[] { "Booster", "My rig", "Recovery" })
            {
                string item = name; var button = new Button { Content = name == "Recovery" ? (object)RecoveryNavigation() : (name == "Booster" ? "ϟ     " : "▣     ") + name, Style = (Style)Window.Resources["Nav"] };
                button.Click += (s, e) => Navigate(item); nav[name] = button; navigation.Children.Add(button);
                // Its content is a panel (label and badge), so it has no name of its own until one is set.
                if (name == "Recovery") System.Windows.Automation.AutomationProperties.SetName(button, RecoveryNavigationName(0, false));
            }
            ((Button)Window.FindName("DataFolderButton")).Click += (s, e) => Open(store.DirectoryPath);
            WireDesktopButton("SettingsButton", ShowAppSettings);
            WireDesktopButton("HideToTrayButton", HideToTray);
            WireDesktopButton("ExitButton", ExitApplication);
            WireDesktopButton("RecordingButton", ToggleRecording);
            Window.SourceInitialized += (s, e) => {
                IntPtr hwnd = new WindowInteropHelper(Window).Handle;
                try { int dark = 1; DwmSetWindowAttribute(hwnd, 20, ref dark, 4); int square = 1; DwmSetWindowAttribute(hwnd, 33, ref square, 4); } catch { }
                if (inspectionOnly) return;
                input = new InputGuard(hwnd); input.BoostRequested += () => { if (!boost.Active) BeginBoost(false); };
                input.RestoreRequested += () => RequestRestore();
                input.ForegroundChanged += () => { resourceFocusQueued = true; RefreshInputFocus(); };
                if (!input.RestoreShortcutAvailable) SetStatus("Ctrl+Alt+F12 is already in use. Explorer suspension is disabled until the restore shortcut is available.");
            };
            Window.Closing += OnClosing;
            if (!inspectionOnly) Window.Loaded += (s, e) => OnLoaded();
            latest = telemetry.Read(); history.Add(latest); Navigate("Booster");
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) }; timer.Tick += (s, e) => Tick();
            if (!inspectionOnly) store.Log(data.SetupCompleted && data.ModesConfigured ? "Booster opened." : "Booster opened. Waiting for setup before monitoring starts.");
            RefreshPower(); UpdateMetrics(); SetStatus(recoveryError != null || RecoveryAttention() > 0 ? RecoveryStatusLine() : recovered.Count > 0 ? String.Join(" ", recovered) : data.AutomaticGameProfiles ? "Automatic profiles on. Waiting for a recognised or tracked game." : "Manual mode. Choose your settings, then Boost now.");
            RefreshTray();
        }
        private void WireDesktopButton(string name, Action action)
        { var button = Window.FindName(name) as Button; if (button != null) button.Click += (s, e) => { try { action(); } catch (Exception error) { Error(error); } }; }
        private void OnLoaded()
        {
            if (loadedOnce || closing) return; loadedOnce = true;
            if ((!data.SetupCompleted || !data.ModesConfigured) && !ShowFirstRunSetup()) { ExitApplication(); return; }
            if (setupElevationRequested) return;
            try { ApplyDesktopSettings(); }
            catch (Exception error) { Error(error); }
            if (exitRequested || closing) return;
            StartMonitoring();
            if (AppRuntime.ShouldStartHidden(backgroundRequested, data, openWindow) && !boost.Active && recoveryError == null && page != "Recovery") HideToTray();
        }
        private void StartMonitoring()
        {
            if (inspectionOnly || closing || exiting || exitRequested || !data.SetupCompleted || !data.ModesConfigured) return;
            timer.Start();
            if (!monitoringStarted) { monitoringStarted = true; DiscoverOnStart(); }
            CheckGames();
        }
        private void RequestSetupElevation()
        {
            if (inspectionOnly || WindowsTweaks.IsAdministrator || closing) return;
            setupElevationRequested = true;
            Window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => {
                if (closing) return;
                try { RestartElevated(); }
                catch (Exception error) { ResumeAfterSetupElevation(); ReportElevationFailure(error); }
            }));
        }
        private void ResumeAfterSetupElevation()
        {
            if (!setupElevationRequested) return;
            setupElevationRequested = false;
            StartMonitoring();
        }
        private void ReportElevationFailure(Exception error)
        {
            var native = error as System.ComponentModel.Win32Exception;
            if (native != null && native.NativeErrorCode == 1223)
            { store.Log("Administrator request declined; continuing with standard access."); SetStatus("Continuing with standard access. Administrator-only controls may be skipped."); }
            else Error(error);
        }
        private void ApplyDesktopSettings()
        {
            data.Desktop.Normalize();
            if (!data.Desktop.ShowPopups) notifications.Close();
            if (inspectionOnly) return;
            AppRuntime.ConfigureStartup(data.Desktop, Assembly.GetExecutingAssembly().Location, store.DirectoryPath);
            if (data.SetupCompleted && data.Desktop.RunInBackground)
            {
                if (tray == null)
                {
                    try { tray = new TrayHost(Window.Dispatcher, ShowWindow, () => BeginBoost(false), RequestRestore, () => { ShowWindow(); ShowAppSettings(); }, ExitApplication, ToggleRecording, OpenRecovery); }
                    catch (Exception error) { store.Log("Notification-area icon unavailable: " + error.Message); SetStatus("Tray icon could not start. The app will stay in its window."); }
                }
            }
            else if (tray != null) { tray.Dispose(); tray = null; if (!Window.IsVisible) ShowWindow(); }
            RefreshTray();
        }
        public void ShowWindow()
        {
            if (closing || Window.Dispatcher.HasShutdownStarted) return;
            if (!Window.Dispatcher.CheckAccess()) { Window.Dispatcher.BeginInvoke(new Action(ShowWindow)); return; }
            Window.Show(); Window.ShowInTaskbar = true;
            if (Window.WindowState == WindowState.Minimized) Window.WindowState = WindowState.Normal;
            Window.Activate(); Window.Topmost = true; Window.Topmost = false;
            RefreshPower(); UpdateMetrics();
        }
        private void HideToTray()
        {
            if (inspectionOnly || closing || !data.SetupCompleted || !data.Desktop.RunInBackground || tray == null)
            { SetStatus("Enable background mode in Settings to keep the app in the notification area."); return; }
            Window.Hide(); RefreshTray();
        }
        private void RefreshTray()
        {
            int count = RecoveryAttention();
            RefreshRecoveryBadge(count);
            if (tray != null) tray.Update(boost.Active || recoveryReadBlocksBoost, busy || exiting || exitRequested || performanceFinishing || recordingStarting,
                activeGame != null, data.AutomaticGameProfiles, sessions.RestorePending, performanceInstance != null, performanceHistory != null,
                count, recoveryRun != null, recoveryError != null);
            var label = Window.FindName("BackgroundLabel") as TextBlock;
            if (label != null) label.Text = !data.SetupCompleted ? "Setup required" : tray != null && data.Desktop.RunInBackground ? "Tray ready" : "Window mode";
            var hide = Window.FindName("HideToTrayButton") as Button;
            if (hide != null) hide.IsEnabled = data.SetupCompleted && data.Desktop.RunInBackground && (inspectionOnly || tray != null);
        }
        private static Brush Brush(string value) { return (Brush)new BrushConverter().ConvertFromString(value); }
        private static TextBlock T(string text, double size = 13, Brush color = null, bool bold = false)
        { return new TextBlock { Text = text, FontSize = size, Foreground = color ?? Text, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal }; }
        private static StackPanel Stack(params UIElement[] items) { var panel = new StackPanel(); foreach (var item in items) panel.Children.Add(item); return panel; }
        private static StackPanel Row(params UIElement[] items) { var panel = Stack(items); panel.Orientation = Orientation.Horizontal; return panel; }
        private static FrameworkElement Gap(double height) { return new Border { Height = height }; }
        private static Border Card(UIElement child, double padding = 21)
        { return new Border { Background = Brush("#111111"), BorderBrush = Brush("#333333"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(0), Padding = new Thickness(padding), Child = child }; }
        private static Border Inset(UIElement child, double left = 0, double right = 0) { return new Border { Margin = new Thickness(left, 0, right, 0), Child = child }; }
        private static Grid Columns(double[] widths, params UIElement[] items)
        {
            var grid = new Grid(); foreach (double width in widths) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width, GridUnitType.Star) });
            for (int i = 0; i < items.Length; i++) { Grid.SetColumn(items[i], i); grid.Children.Add(items[i]); } return grid;
        }
        private Button B(string title, Action action, bool primary = false)
        {
            var button = new Button { Content = title, HorizontalAlignment = HorizontalAlignment.Left };
            if (primary) { button.Background = Accent; button.BorderBrush = Accent; button.Foreground = Brush("#000000"); }
            button.Click += (s, e) => { try { action(); } catch (Exception error) { Error(error); } }; return button;
        }
        private TextBlock Label(string key, string text, double size = 13, Brush color = null, bool bold = false)
        { var label = T(text, size, color, bold); labels[key] = label; return label; }
        private static Border Chip(string text)
        { return new Border { HorizontalAlignment = HorizontalAlignment.Left, Background = Brush("#111111"), CornerRadius = new CornerRadius(0), Padding = new Thickness(8, 5, 8, 5), Child = T(text, 9, Accent, true) }; }
        private void Heading(string title, string subtitle)
        { host.Children.Add(Stack(T(title, 28, null, true), Gap(8), T(subtitle, 12, Muted), Gap(23))); }
        private void Navigate(string destination)
        {
            page = destination; labels.Clear(); charts.Clear(); host.Children.Clear();
            RefreshPower();
            foreach (var item in nav) { item.Value.Background = item.Key == page ? Brush("#222222") : Brushes.Transparent; item.Value.Foreground = item.Key == page ? Accent : Muted; }
            ((TextBlock)Window.FindName("Breadcrumb")).Text = "LAWMURF  /  " + page.ToUpperInvariant();
            if (page == "My rig") RigPage(); else if (page == "Recovery") RecoveryPage(); else BoosterPage(); UpdateMetrics(); RefreshRecoveryBadge(RecoveryAttention());
        }
        private UIElement Option(string title, string description, bool value, Action<bool> change, bool irreversible = false)
        {
            var check = new CheckBox { IsChecked = value, Content = T(title, 12, Text, true), IsEnabled = !boost.Active && !busy };
            check.Click += (s, e) => {
                if (irreversible && check.IsChecked == true && !Confirm("Clearing the clipboard discards its current contents at each boost. The contents cannot be restored after a crash. Clipboard history and cloud clipboard are not cleared.\n\nEnable this Cortex option?", "Clear clipboard")) check.IsChecked = false;
                change(check.IsChecked == true); Save();
            };
            var note = T(description, 11, Muted); note.Margin = new Thickness(20, 0, 0, 13); return Stack(check, note);
        }
        private async void BeginBoost(bool launch)
        {
            if (inspectionOnly || recoveryReadBlocksBoost || busy || boost.Active || closing || exiting || exitRequested || !data.SetupCompleted || !data.ModesConfigured) return;
            var target = data.Games.FirstOrDefault(g => g.Id == selectedGameId);
            if (launch && target == null) { SetStatus("Select a game executable in Game detection first."); return; }
            if (target != null && GameLibrary.IsProtectedExecutable(target.Executable)) { SetStatus(GameLibrary.ProtectedGameRefusal(target.Executable) + " Remove it from Games."); return; }
            if (data.AutomaticGameProfiles)
            {
                if (launch)
                {
                    try
                    {
                        var launchOptions = DecideAutomatic(target).Options;
                        if (launchOptions.GameDesktop)
                        {
                            if (gamePids.Count > 0) { SetStatus("Close the running game before launching it on Game Desktop."); return; }
                            StartDesktopHost(target);
                        }
                        else GameLibrary.Launch(target);
                        SetStatus("Launching " + target.Name + (launchOptions.GameDesktop ? " on Game Desktop" : "") + ". Its customised automatic profile will apply when gameplay is detected.");
                    }
                    catch (Exception error) { Error(error); }
                    return;
                }
                if (selection.Current == null) { SetStatus("Waiting for a recognised or tracked game."); return; }
                selection.ResumeCurrent(); await ApplyAutomatic(selection.Current); return;
            }
            var options = PerformanceScope.ForSession(data.Preferences);
            if (options.SuspendExplorer && (input == null || !input.RestoreShortcutAvailable)) { SetStatus("Explorer suspension needs the Ctrl+Alt+F12 restore shortcut."); return; }
            if (launch && options.GameDesktop && gamePids.Count > 0) { SetStatus("Close the running game before launching it on Game Desktop."); return; }
            busy = true; selection.Invalidate(); Navigate(page); SetStatus("Applying manual booster options…");
            BoostStarting(options);
            try
            {
                if (launch && !options.GameDesktop) GameLibrary.Launch(target);
                var targets = gameProcesses;
                var result = await Task.Run(() => sessions.StartManual(options, targets, StartWatchdog, launch && target != null ? target.Name : activeGame == null ? null : activeGame.Name));
                keyGuardRequested = result.Started;
                if (result.Started) { ClearRecoveryReadError(); BoostStarted(); }
                if (result.Started) ClearClipboardIfRequested(options);
                UpdateKeyGuard(); if (result.Started && launch && options.GameDesktop) StartDesktopHost(target);
                SetStatus(String.Join(" ", result.Messages));
            }
            catch (RecoveryRecordBlockedException error)
            { SetRecoveryError(error, "boost-journal.json"); SetStatus(RecoveryStatusLine()); }
            catch (Exception error) { Error(error); restoreQueued = true; }
            finally { busy = false; RefreshInputFocus(); RefreshPower(); Navigate(page); if (exitRequested) ExitApplication(); else if (restoreQueued) { restoreQueued = false; RequestRestore(); } }
        }
        private string blockedBoostNotice;
        private async Task ApplyAutomatic(RunningGame game)
        {
            if (inspectionOnly || recoveryReadBlocksBoost || busy || closing || exiting || exitRequested || !data.SetupCompleted || !data.ModesConfigured || game == null) return;
            var decision = DecideAutomatic(game.Game);
            if (decision.Options.SuspendExplorer && (input == null || !input.RestoreShortcutAvailable))
            {
                selection.SuppressCurrent();
                if (boost.Active) await RestoreSession();
                SetStatus("Automatic profile paused: Explorer suspension needs the Ctrl+Alt+F12 restore shortcut. Disable that control in Customise modes or make the shortcut available.");
                store.Log("Automatic profile paused because the Explorer restoration shortcut is unavailable."); Navigate(page); return;
            }
            bool cleanup = false;
            busy = true; selection.Invalidate(); keyGuardRequested = false; UpdateKeyGuard(); Navigate(page);
            if (boost.Active) MarkRecordingState(true);
            BoostStarting(decision.Options);
            try
            {
                var result = await Task.Run(() => sessions.Apply(game.InstanceKey, decision, game.Processes, StartWatchdog, game.Game.Name));
                profileDecision = result.RestorePending && sessions.AppliedProfile != null ? sessions.AppliedProfile : decision;
                keyGuardRequested = !result.RestorePending && boost.Active;
                if (result.Started)
                {
                    ClearRecoveryReadError(); BoostStarted(); ClearClipboardIfRequested(decision.Options);
                    if (decision.Options.GameDesktop) store.Log("Game Desktop is a launch preference. Use Games → Boost & launch selected to start on the separate desktop; an already running game stays on its current desktop.");
                    store.Log("Automatic profile: " + game.Game.Name + " → " + decision.Name + ". " + decision.Reason);
                    string applied = game.Game.Name + " · " + decision.Name + " profile selected.";
                    if (result.RestoreEditsKept > 0)
                    {
                        string kept = RecoveryCopy.KeptMessage(result.RestoreEditsKept);
                        SetStatus(applied + " " + kept);
                        Notify("Settings kept from the previous boost", kept);
                    }
                    else SetStatus(applied + " Applied/skipped results are in Activity.");
                }
                else if (result.RestorePending) { selection.SuppressCurrent(); SetStatus(RecoveryStatusLine()); NotifyUnfinishedRecovery(RecoveryAttention()); }
                UpdateKeyGuard();
            }
            catch (RecoveryRecordBlockedException error)
            {
                selection.SuppressCurrent(); keyGuardRequested = false;
                SetRecoveryError(error, "boost-journal.json"); SetStatus(RecoveryStatusLine());
            }
            catch (Exception error)
            {
                selection.SuppressCurrent(); keyGuardRequested = false; store.Log("Automatic profile failed: " + error.Message); SetStatus("Automatic profile paused: " + error.Message);
                Notify("Boost could not finish", error.Message);
                cleanup = boost.Active;
            }
            finally { busy = false; RefreshInputFocus(); RefreshPower(); Navigate(page); if (exitRequested) ExitApplication(); else if (restoreQueued) { restoreQueued = false; RequestRestore(); } }
            if (cleanup && !busy) await RestoreSession();
        }
        private void ClearClipboardIfRequested(Preferences options)
        {
            if (options == null || !options.ClearClipboard) return;
            try { Clipboard.Clear(); store.Log("Clear clipboard: contents discarded."); }
            catch (Exception error) { store.Log("Clear clipboard skipped: " + error.Message); }
        }
        private async void RequestRestore()
        {
            if (inspectionOnly || closing || exiting) return;
            selection.SuppressCurrent();
            if (busy) { restoreQueued = true; SetStatus("Restore queued; the current booster operation will finish first."); return; }
            if (recoveryError != null) { SelectRecoveryPage(); if (!recoveryCanSetAside) RetryRecoveryRecord(); return; }
            await RestoreSession();
        }
        private async Task RestoreSession(string selectedId = null)
        {
            if (inspectionOnly || busy || !boost.Active) return;
            busy = true; selection.Invalidate(); keyGuardRequested = false; UpdateKeyGuard(); stopTrackingConfirmId = null;
            MarkRecordingState(true);
            var run = BeginRecoveryRun(selectedId);
            recoveryRun = run;
            Navigate(page);
            SetStatus("Restoring " + RecoveryCopy.Changes(run.Total) + "…");
            bool finished = false;
            string blocker = null;
            try
            {
                var result = await Task.Run(() => sessions.RestoreChanges(selectedId, ReportRecoveryProgress(run)));
                MarkRecordingState(false);
                finished = true;
                blocker = RecoveryCopy.Blocker(result.RestoreBlock); // already written to Activity by the service
            }
            catch (RecoveryRecordBlockedException error)
            {
                MarkRecordingState(false);
                SetRecoveryError(error, "boost-journal.json"); SetStatus(RecoveryStatusLine());
            }
            catch (Exception error)
            {
                store.Log("Restore could not finish: " + error);
                SetStatus("Restore couldn't finish. Use Restore now to try again, or open Activity for details.");
            }
            finally
            {
                if (!boost.Active) AppRuntime.DeleteCompletedWatchdogMarker(store, watchdogMarker);
                recoveryRun = null; busy = false; restoredExpanded = null;
                RefreshPower(); Navigate(page); FocusRecoverySummary();
                if (finished && blocker != null) SetStatus(blocker);
                else if (finished) ReportRecoveryFinished(run, selectedId);
                CompleteRestoreQueue();
            }
        }
        private Preferences DisplayedPreferences()
        {
            var journal = boost.Journal;
            if (journal != null && journal.Options != null) return journal.Options;
            if (data.AutomaticGameProfiles && selection.IsSuppressed) return GameProfiles.ForNoGame();
            return data.AutomaticGameProfiles ? profileDecision.Options : data.Preferences;
        }
        private async void SetAutomaticMode(bool enabled)
        {
            if (busy || closing) { Navigate(page); return; }
            try { CommitAutomaticSelection(enabled); }
            catch (Exception error) { Navigate(page); Error(error); return; }
            if (boost.Active) await RestoreSession();
            if (closing) return;
            profileDecision = DecideAutomatic(activeGame); Navigate(page);
            SetStatus(enabled ? "Automatic game profiles enabled. Waiting for the next game check." : "Manual mode enabled. Your saved manual selections are available.");
            if (enabled) CheckGames();
        }
        private async void SetBoostMode(string mode)
        {
            if (busy || closing || exiting || exitRequested || !data.AutomaticGameProfiles) { Navigate(page); return; }
            mode = BoostModes.Normalize(mode); if (mode == data.BoostMode) return;
            string previous = data.BoostMode;
            try { data.BoostMode = mode; Save(); }
            catch (Exception error) { data.BoostMode = previous; Navigate(page); Error(error); return; }
            var currentRule = activeGame == null ? null : data.Games.FirstOrDefault(g => String.Equals(g.Executable, activeGame.Executable, StringComparison.OrdinalIgnoreCase));
            if (currentRule != null && BoostModes.All.Any(m => m.Id == currentRule.BoostModeOverride))
            { profileDecision = DecideAutomatic(activeGame); Navigate(page); SetStatus("Default mode saved. " + currentRule.Name + " uses its own " + BoostModes.Get(currentRule.BoostModeOverride).Name + " mode."); return; }
            if (boost.Active) await RestoreSession();
            if (closing || exiting || exitRequested) return;
            profileDecision = DecideAutomatic(activeGame); Navigate(page);
            if (boost.Active) { SetStatus("Mode saved. Previous session restoration is still pending; the new mode has not started."); return; }
            SetStatus(BoostModes.Get(mode).Name + " selected. " + BoostModes.Get(mode).Description);
            if (!inspectionOnly) CheckGames();
        }
        private void UpdateKeyGuard()
        {
            if (input == null) return;
            input.GamePids.Clear(); foreach (int pid in gamePids) input.GamePids.Add(pid);
            var journal = boost.Journal;
            input.BlockWindowsKey = keyGuardRequested && journal != null && journal.Options != null && journal.Options.BlockWindowsKey && input.EnableKeyGuard();
            RefreshInputFocus();
        }
        private async void RefreshInputFocus()
        {
            if (closing) return;
            focusQueued = true;
            if (focusUpdating || busy || !boost.Active) return;
            focusUpdating = true;
            try
            {
                while (focusQueued && !closing && !busy && boost.Active)
                {
                    focusQueued = false;
                    bool reconcile = resourceFocusQueued; resourceFocusQueued = false;
                    var trackedPids = gamePids.ToArray();
                    await Task.Run(() => { sessions.SetGameForeground(() => keyGuardRequested && GameDetector.IsGameForeground(trackedPids)); if (reconcile) sessions.ReconcileResources(trackedPids); });
                }
            }
            catch (Exception error) { store.Log("Input focus update: " + error.Message); }
            finally { focusUpdating = false; }
        }
        private void StartWatchdog()
        {
            int ownerPid; long ownerStart;
            using (var owner = Process.GetCurrentProcess()) { ownerPid = owner.Id; ownerStart = owner.StartTime.ToUniversalTime().Ticks; }
            if (boost.Journal == null || String.IsNullOrWhiteSpace(boost.Journal.Generation)) throw new InvalidOperationException("The boost recovery record is unavailable.");
            watchdogMarker = "watchdog-" + ownerPid + "-" + ownerStart + ".json";
            store.Write(watchdogMarker, boost.Journal.Generation);
            if (watchdogPid != 0)
            {
                try { using (var previous = Process.GetProcessById(watchdogPid)) if (!previous.HasExited && previous.StartTime.ToUniversalTime().Ticks == watchdogStartTicks) return; }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
            }
            using (var current = Process.GetCurrentProcess())
            {
                var info = new ProcessStartInfo(current.MainModule.FileName, "--watchdog " + current.Id + " " + current.StartTime.ToUniversalTime().Ticks + " --data-dir " + AppRuntime.QuoteArgument(store.DirectoryPath)) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory };
                using (var helper = Process.Start(info))
                {
                    if (helper == null) throw new InvalidOperationException("Recovery helper could not start. Boost cancelled.");
                    watchdogPid = helper.Id; watchdogStartTicks = helper.StartTime.ToUniversalTime().Ticks;
                }
            }
        }
        private void StartDesktopHost(Game target)
        {
            if (target == null || String.IsNullOrEmpty(target.Executable) || !File.Exists(target.Executable)) throw new FileNotFoundException("Choose the game's actual executable before using Game Desktop.");
            if (GameDesktopHost.IsLive(store)) throw new InvalidOperationException("A Game Desktop session is already running. Close its game/control window first.");
            using (var current = Process.GetCurrentProcess())
            {
                var info = new ProcessStartInfo(current.MainModule.FileName, "--game-desktop " + AppRuntime.QuoteArgument(target.Executable) + " --data-dir " + AppRuntime.QuoteArgument(store.DirectoryPath)) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(target.Executable) };
                using (var helper = Process.Start(info)) if (helper == null) throw new InvalidOperationException("Game Desktop helper could not start.");
            }
            store.Log("Game Desktop launch requested: " + target.Name + ". Some launchers/anti-cheat games require the normal desktop.");
        }
        private async void Tick()
        {
            try
            {
                ticks++;
                bool visible = Window.IsVisible && Window.WindowState != WindowState.Minimized;
                if (visible || ticks % 5 == 0) { latest = telemetry.Read(); history.Add(latest); if (history.Count > 90) history.RemoveAt(0); }
                if (!busy && !detecting && !focusUpdating) MarkRecordingState(false);
                RefreshInputFocus();
                if (!busy && !detecting && !closing && !exitRequested && !exiting && recoveryError == null &&
                    sessions.ShouldRetryGameQosRestore(recoveryRetryClock.Elapsed))
                {
                    await RestoreSession();
                    return;
                }
                if (ticks % 2 == 0 && !busy && !exitRequested && !exiting) CheckGames();
                if (store.Exists("desktop-restore.request")) { store.Delete("desktop-restore.request"); RequestRestore(); }
                if (store.Exists("desktop-boost.request")) { store.Delete("desktop-boost.request"); BeginBoost(false); }
                if (visible && !busy) RefreshPower();
                if (visible) { UpdateMetrics(); foreach (var chart in charts) chart.InvalidateVisual(); }
                RefreshTray();
            }
            catch (Exception error) { store.Log("Monitor: " + error.Message); SetStatus(error.Message); }
        }
        private async void CheckGames()
        {
            if (inspectionOnly || detecting || busy || closing || exiting || exitRequested || !data.SetupCompleted || !data.ModesConfigured) return;
            detecting = true; int version = selection.Version;
            var tracked = data.Games.Select(g => new Game { Id = g.Id, Name = g.Name, Executable = g.Executable, Platform = g.Platform, LaunchUri = g.LaunchUri, BoostModeOverride = g.BoostModeOverride }).ToList();
            try
            {
                var snapshot = await Task.Run(() => GameDetector.Capture(tracked));
                if (closing || busy || exiting || exitRequested || !selection.Accepts(version)) return;
                string previous = selection.Current == null ? null : selection.Current.InstanceKey;
                LogProtectedGamesOnce(snapshot);
                selection.Observe(snapshot); gameProcesses = snapshot.AllProcesses; gamePids = snapshot.AllPids; activeGame = selection.Current == null ? null : selection.Current.Game;
                UpdateKeyGuard();
                if (snapshot.Games.Count == 0 && !selection.ConfirmedExit) { UpdateMetrics(); return; }
                if (performanceInstance != null && !snapshot.Games.Any(g => g.InstanceKey == performanceInstance)) await FinishPerformance(true);
                else if (selection.ConfirmedExit && previous != null && previous == lastRecordingInstance && !String.IsNullOrEmpty(data.Performance.LastSummary)) Notify("Game finished · last recording", data.Performance.LastSummary, true);
                if (closing || busy || exiting || exitRequested) return;
                if (selection.Current != null)
                {
                    hadGame = true;
                    if (recoveryReadBlocksBoost)
                    {
                        if (!selection.IsSuppressed && (data.AutomaticGameProfiles || data.Preferences.AutoBoost))
                            ShowBlockedBoostNotice(selection.Current);
                    }
                    else if (sessions.HasPendingGameQosRestore)
                    {
                        // The monitor retries the previous restore before starting a new boost.
                        RefreshGameDetectionView(previous != selection.Current.InstanceKey);
                        return;
                    }
                    else if (data.AutomaticGameProfiles)
                    {
                        if (!selection.IsSuppressed)
                        {
                            var next = DecideAutomatic(activeGame);
                            bool changed = !boost.Active || sessions.RestorePending || sessions.AppliedInstance != selection.Current.InstanceKey || sessions.AppliedProfile == null || sessions.AppliedProfile.Signature != next.Signature;
                            if (changed) await ApplyAutomatic(selection.Current);
                            else
                            {
                                var targets = selection.Current.Processes;
                                await Task.Run(() => sessions.Include(targets));
                            }
                        }
                        else if (boost.Active && sessions.AppliedInstance != selection.Current.InstanceKey) await RestoreSession();
                    }
                    else if (!boost.Active && data.Preferences.AutoBoost && !selection.IsSuppressed) BeginBoost(false);
                    else if (boost.Active) await Task.Run(() => sessions.Include(snapshot.AllProcesses));
                }
                else if (selection.ConfirmedExit)
                {
                    if (hadGame && boost.Active && !sessions.HasPendingGameQosRestore) await RestoreSession();
                    hadGame = false; blockedBoostNotice = null; profileDecision = DecideAutomatic(null);
                }
                if (data.AutomaticGameProfiles && !boost.Active) profileDecision = DecideAutomatic(activeGame);
                RefreshGameDetectionView(previous != (selection.Current == null ? null : selection.Current.InstanceKey));
            }
            catch (Exception error) { store.Log("Game detection: " + error.Message); SetStatus("Game detection: " + error.Message); }
            finally { detecting = false; }
        }
        private void RefreshGameDetectionView(bool gameChanged)
        {
            // Recovery already refreshes when a restore or boost changes its data.
            // A game-detection update alone must keep its rows, focus and scroll position.
            if (gameChanged && page != "Recovery") Navigate(page);
            else UpdateMetrics();
        }
        private void ShowBlockedBoostNotice(RunningGame game)
        {
            if (blockedBoostNotice == game.InstanceKey) return;
            blockedBoostNotice = game.InstanceKey;
            string message = "No boost for " + game.Game.Name + ". The recovery record needs attention. Open Recovery for details.";
            store.Log(message); SetStatus(message);
            Notify("Boost skipped", message, click: OpenRecovery);
        }
        private readonly HashSet<string> protectedGamesLogged = new HashSet<string>(StringComparer.Ordinal);
        // One Activity line per protected process instance, not one per detection tick.
        private void LogProtectedGamesOnce(GameDetectionSnapshot snapshot)
        {
            foreach (string notice in GameLibrary.NewProtectedSkipNotices(snapshot, protectedGamesLogged)) store.Log(notice);
        }
        private async void DiscoverOnStart()
        {
            try
            {
                var found = await Task.Run(() => GameLibrary.Discover()); if (closing) return;
                foreach (var game in found) if (!GameLibrary.IsProtectedExecutable(game.Executable) && !data.Games.Any(g => g.Id == game.Id || (!String.IsNullOrEmpty(game.Executable) && String.Equals(g.Executable, game.Executable, StringComparison.OrdinalIgnoreCase)))) data.Games.Add(game);
                Save(); RefreshGamesDialog(); CheckGames();
            }
            catch (Exception error) { store.Log("Startup game discovery unavailable: " + error.Message); }
        }
        private string CurrentGameLabel()
        { return activeGame != null ? activeGame.Name : boost.Active && !sessions.RestorePending ? "Boost active · no game detected" : "Waiting for a game"; }
        private void UpdateMetrics()
        {
            if (latest == null) return;
            Set("cpu", latest.Cpu.ToString("0") + "%"); Set("ram", (latest.UsedMemoryMb / 1024).ToString("0.0") + " / " + (latest.TotalMemoryMb / 1024).ToString("0.0") + " GB");
            Set("currentGame", CurrentGameLabel());
            Set("performanceStatus", performanceStatus);
            Set("sessionImpact", SessionImpact());
            Set("detected", selection.IsSuppressed ? "Automatic boost paused for this game. Press Boost to resume." : gamePids.Count == 0 ? "Recognises " + GameProfiles.SupportedGameCount + " game titles plus your imported games." : gamePids.Count + " game process(es) detected · checks every 4 seconds");
            clock.Text = DateTime.Now.ToString("HH:mm:ss") + "  ·  2s refresh";
            RefreshRecordingControls();
        }
        private void Set(string key, string value) { TextBlock label; if (labels.TryGetValue(key, out label)) label.Text = value; }
        private void RefreshPower()
        {
            try
            {
                power.Text = AppRuntime.ActivePowerLabel(new WindowsSystem());
            }
            catch { power.Text = "Power plan unavailable"; }
            power.ToolTip = power.Text;
        }
        private void SetStatus(string value) { status.Text = value.Length > 130 ? value.Substring(0, 127) + "…" : value; status.ToolTip = value; RefreshTray(); }
        private void Save() { store.Write("settings.json", data); selection.Invalidate(); }
        private void Open(string path) { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        private void Error(Exception error) { store.Log("Action failed: " + error.Message); SetStatus(error.Message); if (!inspectionOnly && !Window.IsVisible) ShowWindow(); MessageBox.Show(Window, error.Message, "Action could not be completed", MessageBoxButton.OK, MessageBoxImage.Warning); }
        private bool Confirm(string text, string title) { return MessageBox.Show(Window, text, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes; }
        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (closing) return;
            if (inspectionOnly) { closing = true; selection.Close(); timer.Stop(); return; }
            e.Cancel = true;
            if (AppRuntime.ShouldHideOnClose(data.SetupCompleted, data.Desktop.RunInBackground, tray != null, exitRequested)) { HideToTray(); return; }
            ExitApplication();
        }
        private void RequestRestart(Action launch, bool allowPendingRecovery = false)
        {
            if (launch == null) throw new ArgumentNullException("launch");
            restartAction = launch; allowPendingRecoveryRestart = allowPendingRecovery; ExitApplication();
        }
        public void RequestExternalExit() { externalExit = true; ExitApplication(); }
        private async void ExitApplication()
        {
            if (closing || exiting) return;
            exitRequested = true; selection.SuppressCurrent(); keyGuardRequested = false; UpdateKeyGuard();
            if (busy) { SetStatus("Exit queued. The current operation will finish, then the session will restore."); return; }
            exiting = true; busy = true; Navigate(page); SetStatus("Restoring the session before exit…");
            try
            {
                if (externalExit)
                {
                    try { await FinishPerformance(false); }
                    catch (Exception error) { store.Log("Setup asked the app to close; recording cleanup stopped: " + error.Message); }
                    try { if (boost.Active) await Task.Run(() => sessions.Restore()); }
                    catch (Exception error) { store.Log("Setup asked the app to close; restore stopped: " + error.Message); }
                }
                else
                {
                    await FinishPerformance(false);
                    if (boost.Active) await Task.Run(() => sessions.Restore());
                }
                if (AppRuntime.ExitMustPause(externalExit, boost.Active, restartAction != null && allowPendingRecoveryRestart))
                {
                    restartAction = null; allowPendingRecoveryRestart = false; exitRequested = false; exiting = false; busy = false; ShowWindow(); Navigate(page);
                    SetStatus("Exit paused: some session settings still need restoration. Use Restore or Administrator, then exit again."); return;
                }
                if (restartAction != null) { Action launch = restartAction; restartAction = null; launch(); }
                allowPendingRecoveryRestart = false;
                try { Save(); } catch (Exception error) { store.Log("Settings could not be saved on exit: " + error.Message); }
                CloseResources(); Window.Close(); if (Application.Current != null) Application.Current.Shutdown();
            }
            catch (Exception error)
            {
                if (!AppRuntime.ShowWindowOnExitProblem(externalExit))
                {
                    store.Log("Setup asked the app to close; closing despite: " + error.Message);
                    try { CloseResources(); } catch (Exception closeError) { store.Log("Close after setup request: " + closeError.Message); }
                    closing = true; Window.Close(); if (Application.Current != null) Application.Current.Shutdown(); return;
                }
                restartAction = null; allowPendingRecoveryRestart = false; exitRequested = false; exiting = false; busy = false; ShowWindow(); Navigate(page);
                ResumeAfterSetupElevation();
                var blocked = error as RecoveryRecordBlockedException;
                if (blocked == null) ReportElevationFailure(error);
                else { SetRecoveryError(blocked, "boost-journal.json"); SetStatus(RecoveryStatusLine()); Navigate(page); }
            }
        }
        private void CloseResources()
        {
            closing = true; selection.Close(); timer.Stop();
            notifications.Dispose();
            if (recordingResources != null) { recordingResources.Dispose(); recordingResources = null; }
            if (fpsCapture != null) { var capture = fpsCapture; fpsCapture = null; Task.Run(() => capture.Dispose()); }
            if (input != null) { input.Dispose(); input = null; }
            if (tray != null) { tray.Dispose(); tray = null; }
            // Shutdown can reach here twice (a session end during Exit, or the retry after a failed close), so log once.
            if (closeLogged) return;
            closeLogged = true;
            store.Log(AppRuntime.CloseRecoveryMessage(boost.Active || store.Exists("boost-journal.json")));
        }
        public void HandleSessionEnding(object sender, SessionEndingCancelEventArgs e)
        {
            if (inspectionOnly || closing) return;
            exitRequested = true; keyGuardRequested = false; selection.Invalidate(); UpdateKeyGuard();
            try
            {
                if (boost.Active)
                {
                    var restore = Task.Run(() => sessions.Restore());
                    if (!restore.Wait(TimeSpan.FromSeconds(4))) store.Log("Windows session is ending; remaining recovery stays in the journal.");
                }
                Save();
            }
            catch (Exception error) { store.Log("Session-end recovery: " + error.Message); }
            CloseResources();
        }
    }
}
