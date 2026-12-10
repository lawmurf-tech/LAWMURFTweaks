using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace LawmurfTweaks
{
    public sealed partial class AppWindow
    {
        private readonly OnScreenNotifications notifications = new OnScreenNotifications();
        private PerformanceHistory performanceHistory;
        private IFrameRecorder fpsCapture;
        private RecordingResources recordingResources;
        private PerformanceRun recording;
        private string performanceInstance, performanceGameName, performanceKey, captureFailure;
        private string lastRecordingInstance;
        private string performanceStatus = "Ready to record · recorder included";
        private Window performanceDialog;
        private bool performanceFinishing;
        private bool recordingStarting;
        private Task performanceCompletion;
        private bool CanConfigurePerformance { get { return !busy && performanceInstance == null && !performanceFinishing && !recordingStarting && !closing && !exiting && !exitRequested; } }
        private string PerformanceKey(Game game)
        { return Path.GetFullPath(game.Executable).ToUpperInvariant() + "|" + data.Performance.Scenario.Trim(); }
        private void Notify(string title, string detail, bool summary = false, Action click = null)
        {
            if (inspectionOnly || closing || exiting || !data.Desktop.ShowPopups) return;
            try { notifications.Show(title, detail, summary, click); }
            catch (Exception error) { store.Log("Desktop popup unavailable: " + error.Message); }
        }
        private void BoostStarting(Preferences options)
        {
            MarkRecordingState(true);
            Notify("Activating boost", options.TrimWorkingSets ? "Checking RAM pressure and optimising eligible background apps…" : "Applying your PC and background-app settings…");
        }
        private void BoostStarted()
        {
            MarkRecordingState(false);
            var ram = boost.LastRamOptimization;
            var options = boost.Journal == null ? null : boost.Journal.Options;
            string modeName = options == null ? null : String.IsNullOrEmpty(options.BoostMode) ? "Manual" : BoostModes.Get(options.BoostMode).Name;
            var notice = BoostRamNotification.From(ram, activeGame == null ? null : activeGame.Name, modeName);
            if (inspectionOnly || closing || exiting || !data.Desktop.ShowPopups) return;
            try { notifications.ShowRam(notice); }
            catch (Exception error) { store.Log("Desktop popup unavailable: " + error.Message); }
        }
        private RecordedTweakState CaptureRecordingState(bool transition)
        {
            return sessions.ReadJournal(journal => {
            var options = journal == null ? null : journal.Options;
            return new RecordedTweakState { TimeUtc = DateTime.UtcNow, TweaksOn = boost.Active, Transition = transition,
                Mode = options == null ? "Off" : String.IsNullOrEmpty(options.BoostMode) ? "Manual" : BoostModes.Get(options.BoostMode).Name,
                SelectedControls = options == null ? new List<string>() : TweakCatalog.Options.Where(t => t.Read(options)).Select(t => t.Id).OrderBy(s => s).ToList(),
                AppliedActions = journal == null ? new List<string>() : journal.Tweaks.Where(t => t.ApplyCompleted && !t.NoChange).Select(t => t.Key + (String.IsNullOrEmpty(t.Argument) || t.Key == "power-session" ? "" : " [" + t.Argument + "]"))
                    .Concat(journal.Processes.Count == 0 ? new string[0] : new[] { "game-priority" })
                    .Concat(String.IsNullOrEmpty(journal.AppliedPowerScheme) ? new string[0] : new[] { "power-plan" }).Distinct().OrderBy(s => s).ToList() };
            });
        }
        private void MarkRecordingState(bool transition)
        {
            if (recording == null || performanceFinishing) return;
            var state = CaptureRecordingState(transition);
            var previous = recording.TweakStates.LastOrDefault();
            bool changed = previous == null || previous.TweaksOn != state.TweaksOn || previous.Transition != state.Transition || previous.Mode != state.Mode
                || !previous.SelectedControls.SequenceEqual(state.SelectedControls) || !previous.AppliedActions.SequenceEqual(state.AppliedActions);
            if (!changed) return;
            if (transition || state.TweaksOn != recording.Boosted) recording.MixedBoost = true;
            if (recording.MixedBoost && fpsCapture != null) { fpsCapture.SetBoosted(true); fpsCapture.SetBoosted(false); }
            if (recording.TweakStates.Count < 128) recording.TweakStates.Add(state);
            try { if (performanceHistory != null) performanceHistory.WriteRecording(recording); }
            catch (Exception error) { store.Log("Recording state could not be saved: " + error.Message); }
        }
        private async void ToggleRecording()
        {
            if (inspectionOnly || busy || performanceFinishing || recordingStarting || closing || exiting || exitRequested) return;
            bool stopping = performanceInstance != null;
            try
            {
                if (stopping) await FinishPerformance(true);
                else if (selection.Current != null) await StartPerformance(selection.Current);
                else SetStatus("Start a recognised or tracked game, then press Start recording.");
            }
            catch (Exception error)
            {
                if (ReportRecordingDeclined(error)) { }
                else if (RecordingErrorStaysQuiet(selection.Current != null, Window.IsActive)) ReportRecordingFailure(error, stopping);
                else Error(error);
            }
            finally { RefreshRecordingControls(); if (exitRequested) ExitApplication(); }
        }
        // A game in front keeps focus: a modal box here would pull it out of full screen.
        internal static bool RecordingErrorStaysQuiet(bool gameRunning, bool appActive) { return gameRunning && !appActive; }
        private void ReportRecordingFailure(Exception error, bool stopping)
        {
            string title = stopping ? "Recording couldn't be saved" : "Recording didn't start";
            string message = title + ": " + error.Message;
            store.Log(message); SetStatus(message);
            Notify(title, error.Message + "\nYour game kept focus. Details are in Activity.");
        }
        private bool ReportRecordingDeclined(Exception error)
        {
            var native = error as System.ComponentModel.Win32Exception;
            if (native == null || native.NativeErrorCode != 1223) return false;
            const string message = "Windows recording permission was declined. No recording started.";
            store.Log(message); SetStatus(message);
            return true;
        }
        private void ReportRecordingStarted(string gameName, bool boosted)
        {
            performanceStatus = "Recording " + gameName + (boosted ? " · tweaks ON" : " · tweaks OFF");
            SetStatus(performanceStatus + ". Press Stop recording when you finish.");
            store.Log(performanceStatus + ".");
        }
        // Recording starts only from the user's Start recording control.
        private async Task StartPerformance(RunningGame game)
        {
            if (inspectionOnly || !CanConfigurePerformance || game == null || performanceHistory == null) return;
            BundledRecorder.Resolve();
            bool initialBoost = boost.Active;
            recordingStarting = true; RefreshRecordingControls();
            try
            {
                var target = game.Processes.OrderBy(p => p.StartTicks).ThenBy(p => p.Pid).First();
                SetStatus("Preparing recording. Windows may request permission for FPS tracing.");
                fpsCapture = await Task.Run(() => ElevatedFrameRecorder.Start(PerformanceKey(game.Game), game.Game.Name, Path.GetFileName(game.Game.Executable), target.Pid, target.StartTicks, initialBoost));
                if (closing || exiting || exitRequested) { var cancelled = fpsCapture; fpsCapture = null; await Task.Run(() => cancelled.Dispose()); return; }
            performanceInstance = game.InstanceKey; performanceGameName = game.Game.Name; performanceKey = PerformanceKey(game.Game);
            recording = new PerformanceRun { RecordingId = Guid.NewGuid().ToString("N"), GameKey = performanceKey, GameName = performanceGameName,
                StartedUtc = DateTime.UtcNow, Boosted = initialBoost, MixedBoost = initialBoost != boost.Active, StopReason = "In progress", TweakStates = new List<RecordedTweakState> { CaptureRecordingState(false) } };
            try
            {
                performanceHistory.WriteRecording(recording);
                recordingResources = new RecordingResources(target.Pid, target.StartTicks);
                fpsCapture.SetBoosted(boost.Active); captureFailure = null;
                ReportRecordingStarted(game.Game.Name, boost.Active);
                Notify("Recording started", game.Game.Name + (boost.Active ? " · tweaks ON" : " · tweaks OFF") + "\nFPS, system RAM, CPU and GPU readings will be saved when you stop.");
                RefreshRecordingControls();
            }
            catch
            {
                if (recordingResources != null) { recordingResources.Dispose(); recordingResources = null; }
                if (fpsCapture != null) { var cancelled = fpsCapture; fpsCapture = null; performanceCompletion = CleanupRecorder(cancelled); }
                performanceInstance = null; recording = null; throw;
            }
            }
            finally { recordingStarting = false; RefreshRecordingControls(); }
        }
        private async Task CleanupRecorder(IFrameRecorder capture)
        {
            performanceFinishing = true;
            try { await Task.Run(() => capture.Dispose()); }
            finally { performanceFinishing = false; RefreshRecordingControls(); }
        }
        private Task FinishPerformance(bool showSummary)
        {
            if (performanceCompletion != null && !performanceCompletion.IsCompleted) return performanceCompletion;
            performanceCompletion = FinishPerformanceCore(showSummary); return performanceCompletion;
        }
        private async Task FinishPerformanceCore(bool showSummary)
        {
            if (performanceInstance == null) return;
            MarkRecordingState(false);
            performanceFinishing = true; RefreshRecordingControls();
            try
            {
                var capture = fpsCapture; string instance = performanceInstance, name = performanceGameName, key = performanceKey, failure = captureFailure;
                var saved = recording; var resources = recordingResources;
                fpsCapture = null; performanceInstance = null; recording = null; recordingResources = null;
                var resourceResult = resources == null ? null : resources.Complete();
                DateTime ended = resources != null && resources.EndedUtc.HasValue ? resources.EndedUtc.Value : DateTime.UtcNow;
                PerformanceRun run = capture == null ? new PerformanceRun { GameKey = key, GameName = name, FailureReason = failure } : await Task.Run(() => capture.Complete());
                run.GameKey = key; run.GameName = name;
                if (saved != null)
                {
                    run.RecordingId = saved.RecordingId; run.StartedUtc = saved.StartedUtc; run.EndedUtc = ended; run.RecordingSeconds = resources == null ? (ended - saved.StartedUtc).TotalSeconds : resources.DurationSeconds;
                    run.Boosted = saved.Boosted; run.MixedBoost |= saved.MixedBoost; run.TweakStates = saved.TweakStates; run.Resources = resourceResult;
                    run.StopReason = exitRequested ? "App exit" : activeGame == null ? "Game closed" : "Stopped";
                }
                PerformanceComparison result;
                try { result = performanceHistory == null ? new PerformanceComparison { Headline = "Recording history unavailable", Detail = "The original history file is preserved in App data." } : performanceHistory.Complete(run); }
                catch (Exception error) { store.Log("Recording history: " + error.Message); result = new PerformanceComparison { Headline = "Recording could not be saved", Detail = error.Message }; }
                performanceStatus = result.Headline; lastRecordingInstance = instance;
                data.Performance.LastSummary = name + "\n" + result.Headline + "\n" + result.Detail;
                try { Save(); } catch (Exception error) { store.Log("Recording summary could not be saved: " + error.Message); }
                store.Log("Recording finished: " + name + ". " + result.Headline + ". " + result.Detail);
                if (showSummary) Notify(name + " · recording saved", result.Headline + "\n\n" + result.Detail, true);
            }
            finally
            {
                performanceFinishing = false;
                if (performanceDialog != null && performanceDialog.IsVisible) performanceDialog.Content = BuildPerformanceContent(performanceDialog);
                RefreshRecordingControls();
            }
        }
        private void RefreshRecordingControls()
        {
            bool active = performanceInstance != null;
            foreach (var button in new[] { Window.FindName("RecordingButton") as Button, recordingDialogButton })
                if (button != null) { button.Content = recordingStarting ? "Preparing recording…" : performanceFinishing ? "Saving recording…" : active ? "Stop recording" : "Start recording"; button.IsEnabled = !busy && !performanceFinishing && !recordingStarting && !closing && !exiting && !exitRequested && (active || activeGame != null) && performanceHistory != null; }
            Set("performanceStatus", performanceStatus); RefreshTray();
            if (recordingScenario != null) recordingScenario.IsEnabled = CanConfigurePerformance;
            if (recordingSaveLabel != null) recordingSaveLabel.IsEnabled = CanConfigurePerformance;
            foreach (var action in recordingHistoryActions) action.Key.IsEnabled = CanConfigurePerformance && action.Value;
        }
        private Button recordingDialogButton;
        private TextBox recordingScenario;
        private Button recordingSaveLabel;
        private readonly Dictionary<Button, bool> recordingHistoryActions = new Dictionary<Button, bool>();
        private void ShowPerformance()
        {
            if (performanceDialog != null) { performanceDialog.Activate(); return; }
            performanceDialog = CreatePerformanceDialog();
            performanceDialog.Closed += (s, e) => { performanceDialog = null; recordingDialogButton = null; recordingScenario = null; recordingSaveLabel = null; recordingHistoryActions.Clear(); Navigate(page); };
            performanceDialog.ShowDialog();
        }
        private Window CreatePerformanceDialog()
        {
            var dialog = NewDialog("Recordings & performance", 800, 650); dialog.Tag = "performance-settings";
            dialog.Content = BuildPerformanceContent(dialog); return dialog;
        }
        private FrameworkElement BuildPerformanceContent(Window dialog)
        {
            recordingHistoryActions.Clear();
            var panel = new StackPanel { Margin = new Thickness(25) };
            panel.Children.Add(T("Recordings & performance", 25, Text, true)); panel.Children.Add(Gap(8));
            panel.Children.Add(T("Start and stop recording in the toolbar or tray. The FPS recorder is included. Each recording saves your tweak state and measured system RAM, CPU and GPU averages.", 12, Muted)); panel.Children.Add(Gap(14));
            panel.Children.Add(T("Windows may ask permission when recording starts. This allows FPS tracing for that recording only; it does not install a service or change account groups.", 11, Muted)); panel.Children.Add(Gap(12));
            recordingDialogButton = SmallButton(performanceInstance == null ? "Start recording" : "Stop recording", ToggleRecording); recordingDialogButton.Tag = "recording-toggle";
            panel.Children.Add(recordingDialogButton); RefreshRecordingControls(); panel.Children.Add(Gap(14));
            panel.Children.Add(T("Comparison label · use the same graphics preset and scene for both recordings", 11, Text, true)); panel.Children.Add(Gap(5));
            var scenario = new TextBox { Text = data.Performance.Scenario, MaxLength = 100, IsEnabled = CanConfigurePerformance, Tag = "fps-scenario", Padding = new Thickness(8), Foreground = Text, Background = Brush("#111111"), BorderBrush = Brush("#555555") };
            recordingScenario = scenario;
            var saveLabel = SmallButton("Save label", () => {
                if (!CanConfigurePerformance) return;
                string previous = data.Performance.Scenario; data.Performance.Scenario = scenario.Text; data.Performance.Normalize();
                try { Save(); } catch { data.Performance.Scenario = previous; throw; }
                scenario.Text = data.Performance.Scenario; SetStatus("Recording comparison label saved.");
            }); saveLabel.IsEnabled = CanConfigurePerformance; saveLabel.Tag = "recording-save-label";
            recordingSaveLabel = saveLabel;
            panel.Children.Add(Columns(new[] { 4.0, 1.0 }, Inset(scenario, 0, 8), saveLabel)); panel.Children.Add(Gap(12));
            panel.Children.Add(T("Record the scene once with tweaks OFF and stop. Enable tweaks, repeat the same scene, and stop again. The popup compares recordings for this game and label. Changing tweaks during a recording is saved and excludes that recording from comparisons.", 11, Muted)); panel.Children.Add(Gap(10));
            panel.Children.Add(T("RAM is used physical memory (MB); CPU and GPU are system usage (%). Differences use recorded averages, displayed to two decimals. Missing counters show unavailable. Lower CPU/GPU usage alone does not establish better performance.", 11, Muted)); panel.Children.Add(Gap(12));
            string last = String.IsNullOrEmpty(data.Performance.LastSummary) ? "No completed recording yet." : data.Performance.LastSummary;
            panel.Children.Add(Card(T(last, 11, Muted), 12)); panel.Children.Add(Gap(14));
            panel.Children.Add(T("Saved recordings", 15, Text, true)); panel.Children.Add(Gap(8));
            if (performanceHistory != null && !String.IsNullOrWhiteSpace(performanceHistory.HistoryWarning)) { panel.Children.Add(Card(T(performanceHistory.HistoryWarning, 11, Muted), 12)); panel.Children.Add(Gap(8)); }
            if (performanceHistory != null) foreach (var run in performanceHistory.RecentRecordings())
            {
                var captured = run;
                string state = run.MixedBoost ? "Mixed tweaks" : run.Boosted ? "Tweaks ON" : "Tweaks OFF";
                bool pinned = performanceHistory.IsPinnedBaseline(run);
                var baseline = SmallButton(pinned ? "Unpin baseline" : "Use as baseline", () => {
                    if (!CanConfigurePerformance) return;
                    if (performanceHistory.IsPinnedBaseline(captured)) performanceHistory.ClearBaseline(captured.GameKey); else performanceHistory.SetBaseline(captured);
                    dialog.Content = BuildPerformanceContent(dialog); SetStatus("Recording baseline choice saved.");
                }); baseline.Tag = "recording-baseline-" + run.RecordingId;
                bool canUseBaseline = pinned || (run.IsValid && !run.Boosted && !run.MixedBoost && run.EndedUtc > run.StartedUtc && run.StopReason != "In progress");
                recordingHistoryActions[baseline] = canUseBaseline; baseline.IsEnabled = CanConfigurePerformance && canUseBaseline;
                var row = Columns(new[] { 3.4, 1.6 }, Stack(OneLine(run.GameName + " · " + state + (pinned ? " · BASELINE" : ""), 12), T(run.StartedUtc.ToLocalTime().ToString("dd MMM HH:mm:ss") + " · " + run.RecordingSeconds.ToString("0.0") + "s · " + (run.IsValid ? run.AverageFps.ToString("0.00") + " FPS" : "FPS unavailable"), 11, Muted)), Row(SmallButton("Details", () => ShowRecordingDetails(captured)), Inset(baseline, 8)));
                panel.Children.Add(Card(row, 10)); panel.Children.Add(Gap(5));
            }
            var export = SmallButton("Export CSV", () => ExportRecordings(dialog)); export.Tag = "recordings-export"; export.IsEnabled = CanConfigurePerformance && performanceHistory != null;
            recordingHistoryActions[export] = performanceHistory != null;
            panel.Children.Add(Gap(12)); panel.Children.Add(Row(SmallButton("All recording files", () => { string path = store.FilePath("Recordings"); Directory.CreateDirectory(path); Open(path); }), Inset(export, 10), Inset(SmallButton("Close", () => dialog.Close()), 10)));
            return new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        }
        private async void ExportRecordings(Window owner)
        {
            if (!CanConfigurePerformance || performanceHistory == null) return;
            var file = new Microsoft.Win32.SaveFileDialog { Title = "Export recordings", Filter = "CSV (*.csv)|*.csv", FileName = "Lawmurf-recordings-" + DateTime.Now.ToString("yyyyMMdd") + ".csv" };
            if (file.ShowDialog(owner) != true || !CanConfigurePerformance) return;
            busy = true; RefreshRecordingControls();
            try
            {
                int count = await Task.Run(() => performanceHistory.ExportCsv(file.FileName));
                SetStatus(count + " recording(s) exported" + (performanceHistory.LastExportSkipped > 0 ? "; " + performanceHistory.LastExportSkipped + " unreadable recording(s) skipped." : "."));
            }
            catch (Exception error) { Error(error); }
            finally { busy = false; RefreshRecordingControls(); if (exitRequested) ExitApplication(); else if (restoreQueued) { restoreQueued = false; RequestRestore(); } }
        }
        private void ShowRecordingDetails(PerformanceRun run)
        {
            try { if (performanceHistory != null) run = performanceHistory.ReadRecording(run); }
            catch (Exception error) { Error(error); return; }
            var dialog = NewDialog("Recording details", 800, 650); var panel = new StackPanel { Margin = new Thickness(25) };
            panel.Children.Add(T(run.GameName, 22, Text, true)); panel.Children.Add(Gap(10));
            panel.Children.Add(T("Recording " + run.RecordingId + "\n" + run.StartedUtc.ToLocalTime().ToString("f") + " · " + run.StopReason + "\n" + run.GameKey, 11, Muted)); panel.Children.Add(Gap(12));
            if (run.Resources != null) panel.Children.Add(T("Recorded system averages: RAM " + (run.Resources.RamSamples > 0 ? run.Resources.AverageRamMb.ToString("0.00") + " MB" : "unavailable") + " · CPU " + (run.Resources.CpuSamples > 0 ? run.Resources.AverageCpuPercent.ToString("0.00") + "%" : "unavailable") + " · GPU " + (run.Resources.GpuSamples > 0 ? run.Resources.AverageGpuPercent.ToString("0.00") + "%" : "unavailable"), 12));
            panel.Children.Add(Gap(15)); panel.Children.Add(T("Saved tweak state", 16, Text, true));
            foreach (var state in run.TweakStates ?? new List<RecordedTweakState>())
            {
                var text = new StringBuilder(state.TimeUtc.ToLocalTime().ToString("HH:mm:ss.fff") + " · " + (state.TweaksOn ? "ON" : "OFF") + " · " + state.Mode + (state.Transition ? " · changing" : ""));
                text.Append("\nSelected controls: " + String.Join(", ", state.SelectedControls ?? new List<string>()));
                text.Append("\nApplied records: " + String.Join(", ", state.AppliedActions ?? new List<string>()));
                panel.Children.Add(Gap(8)); panel.Children.Add(Card(T(text.ToString(), 11, Muted), 12));
            }
            panel.Children.Add(Gap(14)); panel.Children.Add(SmallButton("Close", () => dialog.Close()));
            dialog.Content = new ScrollViewer { Content = panel }; dialog.ShowDialog();
        }
    }
}
