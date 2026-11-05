using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using LawmurfTweaks;

public static class Recording195Checks
{
    public static void Run(Action<bool, string> Check, Func<string, Storage> Store)
    {
        Pins(Check, Store); Persistence(Check, Store); Coverage(Check, Store); Exports(Check, Store); Completion(Check);
    }
    private static void Pins(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var store = Store("r195-pins"); var history = new PerformanceHistory(store);
        var first = Capture(false, 50); history.Complete(first); history.SetBaseline(first);
        var newer = Capture(false, 60); history.Complete(newer);
        Check(history.IsPinnedBaseline(first) && Near(history.BaselineFor(first.GameKey).AverageFps, 50), "a chosen recording baseline is not silently replaced by a newer tweaks-off recording");
        for (int i = 0; i < 12; i++) history.Complete(Capture(true, 70));
        history = new PerformanceHistory(store);
        Check(history.IsPinnedBaseline(first) && history.BaselineFor(first.GameKey).RecordingId == first.RecordingId, "pinned baselines survive recent-index rollover and app restart");
        Check(history.RecentRecordings().Count <= 10 && history.RecentRecordings().Any(r => r.RecordingId == newer.RecordingId), "index rollover keeps the newest unboosted recording as well as a pinned older baseline");
        history.ClearBaseline(first.GameKey);
        Check(!history.IsPinnedBaseline(first) && history.BaselineFor(first.GameKey).RecordingId == newer.RecordingId, "unpinning restores the latest measured usual baseline");
        var invalid = Capture(true, 70); history.Complete(invalid);
        Check(Throws<InvalidDataException>(() => history.SetBaseline(invalid)), "a boosted recording cannot be chosen as a usual-performance baseline");
        invalid = Capture(false, 55); invalid.MixedBoost = true; history.Complete(invalid);
        Check(Throws<InvalidDataException>(() => history.SetBaseline(invalid)), "a mixed-tweak recording cannot be pinned as a baseline");
        invalid = Capture(false, 55); invalid.StopReason = "In progress"; history.WriteRecording(invalid);
        Check(Throws<InvalidDataException>(() => history.SetBaseline(invalid)), "in-progress state files cannot become completed baselines");
        history.SetBaseline(first);
        string archive = store.FilePath(Path.Combine("Recordings", first.RecordingId + ".json"));
        File.WriteAllText(archive, "{unreadable");
        Check(history.BaselineFor(first.GameKey) == null && !String.IsNullOrEmpty(history.HistoryWarning) && File.ReadAllText(archive) == "{unreadable", "a corrupted pinned archive is reported instead of silently trusting a cached aggregate");
    }
    private static void Persistence(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var store = Store("r195-commit"); var history = new PerformanceHistory(store); var original = Capture(false, 40); history.Complete(original);
        string blocked = store.FilePath("fps-history.json.tmp"); Directory.CreateDirectory(blocked);
        var replacement = Capture(false, 80);
        Check(WriteFails(() => history.Complete(replacement)), "an index write failure is surfaced to the app");
        Check(history.BaselineFor(original.GameKey).RecordingId == original.RecordingId && File.Exists(store.FilePath(Path.Combine("Recordings", replacement.RecordingId + ".json"))), "failed index commits preserve the current baseline while retaining the completed recording file");
        Directory.Delete(blocked);
        history = new PerformanceHistory(store);
        Check(history.BaselineFor(original.GameKey).RecordingId == original.RecordingId, "reopening a valid index does not adopt an uncommitted in-memory baseline");
        history.SetBaseline(original); history.Complete(replacement);
        string pinsBlocked = store.FilePath("fps-baselines.json.tmp"); Directory.CreateDirectory(pinsBlocked);
        Check(WriteFails(() => history.SetBaseline(replacement)), "baseline selection persistence errors are surfaced");
        Check(history.IsPinnedBaseline(original) && !history.IsPinnedBaseline(replacement), "a failed pin write does not alter the active chosen baseline"); Directory.Delete(pinsBlocked);
        string damaged = "{original damaged index"; File.WriteAllText(store.FilePath("fps-history.json"), damaged);
        history = new PerformanceHistory(store);
        var backups = Directory.GetFiles(store.DirectoryPath, "fps-history.recovered-*.json");
        Check(history.RecentRecordings().Count >= 2 && backups.Any(p => File.ReadAllText(p) == damaged) && !String.IsNullOrEmpty(history.HistoryWarning), "unreadable recent indexes recover completed archives and preserve the exact damaged original bytes");
        history.Complete(Capture(true, 85));
        Check(new PerformanceHistory(store).RecentRecordings().Count >= 3, "new recordings can commit after a backed-up index recovery");
        store.Delete("fps-history.json"); history = new PerformanceHistory(store);
        Check(history.RecentRecordings().Count >= 3 && history.HistoryWarning.Contains("missing"), "a missing recent index is rebuilt from completed recording files");
        string badPins = "{damaged pins"; File.WriteAllText(store.FilePath("fps-baselines.json"), badPins);
        history = new PerformanceHistory(store);
        Check(Directory.GetFiles(store.DirectoryPath, "fps-baselines.recovered-*.json").Any(p => File.ReadAllText(p) == badPins) && history.BaselineFor(original.GameKey) != null, "damaged pin choices are preserved and measured unboosted recordings remain usable");
    }
    private static void Coverage(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var history = new PerformanceHistory(Store("r195-coverage")); var baseline = Capture(false, 50); history.Complete(baseline);
        var current = Capture(true, 60); current.Resources.CpuSeconds = 5; current.Resources.GpuSeconds = 12;
        var result = history.Compare(current);
        Check(result.RamReductionMb.HasValue && !result.CpuReductionPoints.HasValue && result.GpuReductionPoints.HasValue, "resource savings require80 percent valid coverage independently for each counter");
        current.Resources.GpuSource = "changed-adapter";
        Check(!history.Compare(current).GpuReductionPoints.HasValue, "GPU comparisons reject a different adapter counter identity");
        current.Resources.GpuSource = baseline.Resources.GpuSource; current.Resources.CpuSeconds = 16.5;
        Check(!history.Compare(current).CpuReductionPoints.HasValue, "counter durations extending beyond the recording cannot produce CPU savings");
        current.Resources.AverageGpuPercent = Double.NaN;
        Check(!history.Compare(current).GpuReductionPoints.HasValue && history.Compare(current).Detail.Contains("GPU: unavailable"), "non-finite resource aggregates are unavailable rather than measured reductions");
        current = Capture(true, 60); current.Resources.AverageGpuPercent = 120;
        Check(history.Compare(current).Detail.Contains("GPU: unavailable"), "out-of-range utilisation cannot appear as a valid GPU reading");
    }
    private static void Exports(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var store = Store("r195-export"); var history = new PerformanceHistory(store); var run = Capture(false, 50);
        run.GameName = "\uFEFF=1+1"; run.GameKey = "@game-key"; run.TweakStates[0].SelectedControls = new List<string> { "@control" }; history.Complete(run);
        var incomplete = Capture(false, 45); incomplete.StopReason = "In progress"; history.WriteRecording(incomplete);
        File.WriteAllText(store.FilePath(Path.Combine("Recordings", Guid.NewGuid().ToString("N") + ".json")), "{bad archive");
        string output = store.FilePath("measurements.csv"); File.WriteAllText(output, "previous export");
        int exported = history.ExportCsv(output); string csv = File.ReadAllText(output);
        Check(exported == 1 && history.LastExportSkipped == 1 && csv.Contains("'\uFEFF=1+1") && csv.Contains("'@game-key") && csv.Contains("'@control"), "CSV export keeps completed recordings, skips unreadable archives and escapes formula-like text including BOM-prefixed values");
        Check(csv.Contains("TweaksOn,MixedTweaks") && csv.Contains("RamCoverageSeconds,CpuCoverageSeconds,GpuCoverageSeconds"), "exports retain tweak status and counter coverage alongside numeric measurements");
        Check(Throws<ArgumentException>(() => history.ExportCsv(store.FilePath("fps-history.json"))) && !Directory.GetFiles(store.DirectoryPath, "*.export-*.tmp").Any(), "CSV export cannot overwrite a JSON index or leave temporary output behind");
    }
    private static void Completion(Action<bool, string> Check)
    {
        var native = (PresentMonCapture)Activator.CreateInstance(typeof(PresentMonCapture), BindingFlags.Instance | BindingFlags.NonPublic, null,
            new object[] { "PresentMon-test.exe", "key", "Fixture", "game.exe", 42, false }, null);
        var responses = Enumerable.Range(0, 12).Select(i => Task.Run(() => native.Complete())).ToArray(); Task.WaitAll(responses);
        Check(responses.All(t => t.Result != null && ReferenceEquals(t.Result, responses[0].Result)), "concurrent native recorder completion is idempotent and never returns a half-built result"); native.Dispose();
        using (var pipe = new NamedPipeServerStream("Lawmurf-Test-" + Guid.NewGuid().ToString("N"), PipeDirection.InOut))
        {
            var elevated = (ElevatedFrameRecorder)Activator.CreateInstance(typeof(ElevatedFrameRecorder), BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { pipe, true }, null);
            var completions = Enumerable.Range(0, 12).Select(i => Task.Run(() => elevated.Complete())).ToArray(); Task.WaitAll(completions);
            Check(completions.All(t => t.Result != null && t.Result.Boosted && ReferenceEquals(t.Result, completions[0].Result)), "concurrent helper completion safely retains a single failure result without starting a helper or UAC prompt"); elevated.Dispose();
        }
    }
    private static PerformanceRun Capture(bool boosted, double fps)
    {
        return new PerformanceRun { RecordingId = Guid.NewGuid().ToString("N"), GameName = "Fixture", GameKey = @"C:\Games\fixture.exe|High route", StartedUtc = DateTime.UtcNow.AddSeconds(-15), EndedUtc = DateTime.UtcNow,
            StopReason = "Stopped", RecordingSeconds = 15, DurationSeconds = 15, FrameCount = 750, AverageFps = fps, Boosted = boosted,
            TweakStates = new List<RecordedTweakState> { new RecordedTweakState { TimeUtc = DateTime.UtcNow.AddSeconds(-15), TweaksOn = boosted, Mode = boosted ? "Performance" : "Off", SelectedControls = new List<string>(), AppliedActions = new List<string>() } },
            Resources = new ResourceSummary { CpuSamples = 15, RamSamples = 15, GpuSamples = 15, CpuSeconds = 15, RamSeconds = 15, GpuSeconds = 15,
                AverageCpuPercent = boosted ? 35 : 40, AverageRamMb = boosted ? 7000 : 8000, AverageGpuPercent = boosted ? 85 : 80, MachineKey = "fixture-machine", GpuSource = "fixture-gpu" } };
    }
    private static bool Throws<T>(Action action) where T : Exception { try { action(); return false; } catch (T) { return true; } }
    private static bool WriteFails(Action action) { try { action(); return false; } catch (IOException) { return true; } catch (UnauthorizedAccessException) { return true; } }
    private static bool Near(double value, double expected) { return Math.Abs(value - expected) < 0.000001; }
}
