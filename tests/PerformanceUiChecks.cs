using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LawmurfTweaks;

public static class PerformanceUiChecks
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    public static void Run(Action<bool, string> Check, string root)
    {
        var assembly = Assembly.LoadFile(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "dist", "LawmurfTweaks.exe")));
        var type = assembly.GetType("LawmurfTweaks.AppWindow"); string path = Path.Combine(root, "performance-ui"); Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "settings.json"), "{\"AutomaticGameProfiles\":false,\"Preferences\":{\"HighPerformance\":false},\"Desktop\":{\"RunInBackground\":true},\"Performance\":{\"PresentMonPath\":\"C:\\\\old\\\\recorder.exe\"},\"Games\":[{\"Id\":\"test\",\"Name\":\"Example Game\",\"Executable\":\"C:\\\\Games\\\\Game.exe\"}],\"Sessions\":[]}");
        var storage = Activator.CreateInstance(assembly.GetType("LawmurfTweaks.Storage"), new object[] { path });
        var controller = Activator.CreateInstance(type, new object[] { storage, true }); var window = (Window)type.GetProperty("Window").GetValue(controller, null);
        var data = Field(type, controller, "data"); var prefs = Property(data, "Performance"); Window dialog = null, popup = null;
        try
        {
            Check((string)Property(prefs, "Scenario") == "Default settings" && Property(prefs, "PresentMonPath") == null, "legacy manual recorder configuration migrates to the included recorder and default comparison label");
            Check(!(bool)Property(data, "AutomaticGameProfiles") && !(bool)Property(Property(data, "Preferences"), "HighPerformance") && (bool)Property(Property(data, "Desktop"), "ShowPopups"), "recording migration preserves existing manual choices and popup preferences");
            var status = (TextBlock)window.FindName("StatusLabel");
            type.GetMethod("ReportRecordingStarted", Private).Invoke(controller, new object[] { "Example Game", true });
            Check(status.Text.Contains("Recording Example Game") && File.ReadAllText(Path.Combine(path, "activity.log")).Contains("Recording Example Game"),
                "recording start replaces the preparing status and writes to Activity");
            Check((bool)type.GetMethod("ReportRecordingDeclined", Private).Invoke(controller, new object[] { new System.ComponentModel.Win32Exception(1223) })
                && status.Text.Contains("permission was declined") && File.ReadAllText(Path.Combine(path, "activity.log")).Contains("permission was declined"),
                "declined recording permission updates status and Activity without opening a prompt");
            var quiet = type.GetMethod("RecordingErrorStaysQuiet", BindingFlags.Static | BindingFlags.NonPublic);
            Check((bool)quiet.Invoke(null, new object[] { true, false }) && !(bool)quiet.Invoke(null, new object[] { true, true }) && !(bool)quiet.Invoke(null, new object[] { false, false }),
                "a recording error stays out of the way only while a game runs and the app isn't the active window");
            type.GetMethod("ReportRecordingFailure", Private).Invoke(controller, new object[] { new InvalidOperationException("The game or recording owner ended before recording could start."), false });
            Check(status.Text.Contains("Recording didn't start: The game or recording owner ended") && File.ReadAllText(Path.Combine(path, "activity.log")).Contains("Recording didn't start: The game or recording owner ended"),
                "a recording failure during a game goes to status and Activity without a modal box");
            type.GetMethod("ReportRecordingFailure", Private).Invoke(controller, new object[] { new IOException("Disk full."), true });
            Check(status.Text.Contains("Recording couldn't be saved: Disk full."), "a failure while stopping says the recording couldn't be saved");
            var toolbar = (Button)window.FindName("RecordingButton");
            Check(toolbar != null && (string)toolbar.Content == "Start recording" && !toolbar.IsEnabled && Field(type, controller, "performanceInstance") == null, "the toolbar exposes manual recording without starting a capture when the app opens");
            dialog = (Window)type.GetMethod("CreatePerformanceDialog", Private).Invoke(controller, null); var scenario = Find<TextBox>(dialog, "fps-scenario");
            Check(!Descendants((DependencyObject)dialog.Content).OfType<Button>().Any(b => Convert.ToString(b.Content).Contains("Choose PresentMon") || Convert.ToString(b.Content).Contains("downloads")), "recording controls need no manual recorder selection or dependency download step");
            scenario.Text = "  High preset / benchmark route  "; Find<Button>(dialog, "recording-save-label").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check((string)Property(prefs, "Scenario") == "High preset / benchmark route" && scenario.Text == "High preset / benchmark route", "Save label persists a normalised comparison context");
            var game = ((System.Collections.IEnumerable)Property(data, "Games")).Cast<object>().Single(); var keyMethod = type.GetMethod("PerformanceKey", Private);
            string key = (string)keyMethod.Invoke(controller, new[] { game }); Set(prefs, "Scenario", "Low preset");
            Check((string)keyMethod.Invoke(controller, new[] { game }) != key, "recordings of different graphics or scene labels cannot share a baseline"); Set(prefs, "Scenario", "High preset / benchmark route");
            Render(dialog, Path.Combine(root, "performance-settings-800.png"), 800, 650);
            var scroll = (ScrollViewer)dialog.Content;
            Check(scroll.VerticalScrollBarVisibility == ScrollBarVisibility.Auto && Descendants((DependencyObject)dialog.Content).OfType<Control>().Where(c => c.ActualWidth > 0).All(c => c.TranslatePoint(new Point(c.ActualWidth, 0), scroll).X <= scroll.ActualWidth + 1), "manual recording controls and explanation fit the supported dialog width");
            type.GetField("performanceFinishing", Private).SetValue(controller, true); scenario.Text = "Changing while saving"; Find<Button>(dialog, "recording-save-label").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check((string)Property(prefs, "Scenario") == "High preset / benchmark route", "a stale dialog cannot change recording context while a recording is saving");
            type.GetField("performanceFinishing", Private).SetValue(controller, false); dialog.Close(); dialog = null;

            var sample = new PerformanceRun { RecordingId = Guid.NewGuid().ToString("N"), StartedUtc = DateTime.UtcNow.AddSeconds(-12), GameKey = key, GameName = "Example Game", Boosted = false,
                TweakStates = new List<RecordedTweakState> { new RecordedTweakState { TimeUtc = DateTime.UtcNow.AddSeconds(-12), TweaksOn = false, Mode = "Off", SelectedControls = new List<string>(), AppliedActions = new List<string>() } } };
            var serializer = new JavaScriptSerializer();
            type.GetField("recording", Private).SetValue(controller, serializer.Deserialize(serializer.Serialize(sample), assembly.GetType("LawmurfTweaks.PerformanceRun")));
            type.GetField("performanceInstance", Private).SetValue(controller, "fixture-instance"); type.GetField("performanceGameName", Private).SetValue(controller, "Example Game");
            type.GetField("performanceKey", Private).SetValue(controller, key); type.GetField("captureFailure", Private).SetValue(controller, "Recorder unavailable for this fixture.");
            var boost = Field(type, controller, "boost"); var journal = new BoostJournal { Options = new Preferences { HighPerformance = true, BlockWindowsKey = false }, Tweaks = new List<TweakChange> { new TweakChange { Key = "service", Argument = "WSearch", ApplyCompleted = true } } };
            boost.GetType().GetProperty("Journal").GetSetMethod(true).Invoke(boost, new[] { serializer.Deserialize(serializer.Serialize(journal), assembly.GetType("LawmurfTweaks.BoostJournal")) });
            type.GetMethod("MarkRecordingState", Private).Invoke(controller, new object[] { true }); type.GetMethod("MarkRecordingState", Private).Invoke(controller, new object[] { false });
            var saved = new Storage(path).Read<PerformanceRun>(Path.Combine("Recordings", sample.RecordingId + ".json"), () => null);
            Check(saved.MixedBoost && saved.TweakStates.Any(s => !s.TweaksOn) && saved.TweakStates.Any(s => s.TweaksOn && s.SelectedControls.Contains("power") && s.AppliedActions.Contains("service [WSearch]")), "production recording state captures tweaks OFF/ON transitions, selected controls and applied records without native mutations");
            dialog = (Window)type.GetMethod("CreatePerformanceDialog", Private).Invoke(controller, null);
            Check((string)Find<Button>(dialog, "recording-toggle").Content == "Stop recording" && !Find<TextBox>(dialog, "fps-scenario").IsEnabled, "an active recording offers Stop recording and locks its comparison label"); dialog.Close(); dialog = null;
            ((Task)type.GetMethod("FinishPerformance", Private).Invoke(controller, new object[] { true })).GetAwaiter().GetResult();
            saved = new Storage(path).Read<PerformanceRun>(Path.Combine("Recordings", sample.RecordingId + ".json"), () => null);
            Check(saved != null && saved.MixedBoost && saved.EndedUtc > saved.StartedUtc && saved.RecordingSeconds >= 12 && saved.FailureReason.Contains("fixture"), "stopping a recording saves metadata and tweak history even when FPS could not be measured");
            string summary = (string)Property(prefs, "LastSummary");
            Check(summary.Contains("FPS not measured") && summary.Contains("Tweaks changed") && Field(type, controller, "performanceInstance") == null, "recording completion preserves an honest mixed-state summary and releases ownership");
            Check(!window.IsVisible && Field(type, controller, "fpsCapture") == null, "inspection-only recording tests show no windows and launch no native FPS recorder");
            dialog = (Window)type.GetMethod("CreatePerformanceDialog", Private).Invoke(controller, null);
            Check(TextOf((DependencyObject)dialog.Content).Contains("Example Game · Mixed tweaks") && TextOf((DependencyObject)dialog.Content).Contains("Saved recordings"), "completed recordings remain visible with their tweak state in the app");
            Render(dialog, Path.Combine(root, "performance-summary-800.png"), 800, 650); dialog.Close(); dialog = null;
            string bundled = (string)assembly.GetType("LawmurfTweaks.BundledRecorder").GetMethod("Resolve").Invoke(null, null);
            Check(File.Exists(bundled) && Storage.Hash(File.ReadAllBytes(bundled)) == BundledRecorder.Sha256, "the built app resolves its hash-pinned bundled recorder without a user path");
            string popupText = "120.00 average FPS · +10.00 FPS vs baseline\n\nTweaks ON · 60.0s recording\nSystem averages · baseline → recording\nRAM: 8192.00 → 7900.00 MB (292.00 MB lower)\nCPU: 45.00 → 40.00 % (5.00 pp lower)\nGPU: 90.00 → 92.00 % (2.00 pp higher)\nObserved differences between comparable recordings.";
            popup = (Window)assembly.GetType("LawmurfTweaks.OnScreenNotifications").GetMethod("Create").Invoke(null, new object[] { "Example Game · recording saved", popupText });
            Check(!popup.ShowActivated && !popup.ShowInTaskbar && popup.Topmost && popup.WindowStyle == WindowStyle.None, "recording popups are configured to avoid activating or adding taskbar entries");
            Render(popup, Path.Combine(root, "performance-popup.png"), 420, 400);
            Check(TextOf((DependencyObject)popup.Content).Contains("292.00 MB lower") && TextOf((DependencyObject)popup.Content).Contains("2.00 pp higher") && !popup.IsVisible, "the production popup renders measured RAM, CPU and GPU differences without showing during tests");
        }
        finally { if (dialog != null) dialog.Close(); if (popup != null) popup.Close(); window.Close(); }
    }
    private static object Field(Type type, object target, string name) { return type.GetField(name, Private).GetValue(target); }
    private static object Property(object target, string name) { return target.GetType().GetProperty(name).GetValue(target, null); }
    private static void Set(object target, string name, object value) { target.GetType().GetProperty(name).SetValue(target, value, null); }
    private static T Find<T>(Window dialog, string tag) where T : FrameworkElement { return Descendants((DependencyObject)dialog.Content).OfType<T>().Single(c => Convert.ToString(c.Tag) == tag); }
    private static string TextOf(DependencyObject target) { return String.Join("\n", Descendants(target).OfType<TextBlock>().Select(t => t.Text)); }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject node) { yield return node; foreach (object child in LogicalTreeHelper.GetChildren(node)) { var next = child as DependencyObject; if (next != null) foreach (var item in Descendants(next)) yield return item; } }
    private static void Render(Window window, string path, int width, int height) { var content = (FrameworkElement)window.Content; content.Measure(new Size(width, height)); content.Arrange(new Rect(0, 0, width, height)); content.UpdateLayout(); var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(content); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap)); using (var output = File.Create(path)) png.Save(output); }
}
