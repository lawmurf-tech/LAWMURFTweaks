using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LawmurfTweaks;

public static class RecordingChecks
{
    public static void Run(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var totals = new ResourceAccumulator(); totals.Add(1, 10, 8000, 50); totals.Add(3, 30, 4000, 70); var resources = totals.Result();
        Check(Near(resources.AverageCpuPercent, 25) && Near(resources.AverageRamMb, 5000) && Near(resources.AverageGpuPercent, 65), "resource averages use interval weights instead of averaging uneven samples equally");
        totals.Add(1, null, null, null); totals.Add(1, Double.NaN, -1, Double.PositiveInfinity); resources = totals.Result();
        Check(resources.CpuSamples == 2 && resources.RamSamples == 2 && resources.GpuSamples == 2 && Near(resources.CpuSeconds, 4), "missing and invalid resource counters never become zero readings");
        totals.Add(1, 0, 0, 0); Check(totals.Result().GpuSamples == 3, "a measured idle GPU zero remains a valid sample");
        double? gpu = WindowsGpuUsage.Aggregate(new[] {
            new GpuCounterValue { Instance = "pid_1_luid_abc_phys_0_eng_0_engtype_3D", Percent = 40 },
            new GpuCounterValue { Instance = "pid_2_luid_abc_phys_0_eng_0_engtype_3D", Percent = 50 },
            new GpuCounterValue { Instance = "pid_3_luid_abc_phys_0_eng_1_engtype_Copy", Percent = 70 },
            new GpuCounterValue { Instance = "pid_4_luid_def_phys_0_eng_0_engtype_3D", Percent = 80 } });
        Check(gpu.HasValue && Near(gpu.Value, 90), "GPU usage sums processes sharing one physical engine and selects the busiest engine, without adding independent engines");
        Check(!WindowsGpuUsage.Aggregate(new GpuCounterValue[0]).HasValue, "unsupported GPU counters remain unavailable instead of claiming zero GPU usage");
        var store = Store("recording-history"); var history = new PerformanceHistory(store);
        var baseline = Run(false, 50, 8000, 40, 80); baseline.TweakStates = States(false); history.Complete(baseline);
        var boosted = Run(true, 60, 7200.125, 35.25, 85.5); boosted.TweakStates = States(true);
        var result = history.Complete(boosted);
        Check(result.HasBaseline && Near(result.DifferenceFps, 10) && Near(result.RamReductionMb.Value, 799.875) && Near(result.CpuReductionPoints.Value, 4.75) && Near(result.GpuReductionPoints.Value, -5.5), "FPS and RAM/CPU/GPU comparisons retain their measured numeric differences including increased GPU use");
        Check(result.Detail.Contains("8000.00 → 7200.13 MB") && result.Detail.Contains("4.75 pp lower") && result.Detail.Contains("5.50 pp higher") && result.Detail.Contains("Tweaks ON"), "the popup detail shows baseline, recording averages, two-decimal differences and the saved tweak state");
        var saved = store.Read<PerformanceRun>(Path.Combine("Recordings", boosted.RecordingId + ".json"), () => null);
        Check(saved != null && saved.Boosted && saved.TweakStates.Single().SelectedControls.Contains("power") && Near(saved.Resources.AverageRamMb, 7200.125), "every recording file persists tweak choices and full precision resource aggregates");
        var index = new PerformanceHistory(store); var recent = index.RecentRecordings().First();
        Check(recent.TweakStates == null && index.ReadRecording(recent).TweakStates.Count == 1, "bounded history remains compact while recording details load the full saved state");
        boosted = Run(true, 60, 7000, 30, 70); boosted.MixedBoost = true; boosted.TweakStates = States(true);
        result = history.Complete(boosted);
        Check(!result.HasBaseline && !result.RamReductionMb.HasValue && !result.CpuReductionPoints.HasValue && !result.GpuReductionPoints.HasValue && Near(history.BaselineFor(boosted.GameKey).AverageFps, 50), "changing tweaks excludes all savings comparisons without overwriting the usual baseline");
        boosted = Run(true, 60, 7000, 30, 70); boosted.Resources.GpuSamples = 0; boosted.Resources.GpuSeconds = 0;
        result = history.Compare(boosted);
        Check(result.CpuReductionPoints.HasValue && result.RamReductionMb.HasValue && !result.GpuReductionPoints.HasValue && result.Detail.Contains("GPU: unavailable"), "missing GPU readings preserve independently measured CPU/RAM comparisons");
        boosted.Resources.MachineKey = "another-pc";
        Check(!history.Compare(boosted).RamReductionMb.HasValue, "resource savings cannot compare captures from different PCs");
        boosted = Run(true, 60, 7000, 30, 70); boosted.RecordingSeconds = 2;
        Check(!history.Compare(boosted).CpuReductionPoints.HasValue, "short recordings cannot claim resource savings even if malformed fixture counters look complete");
        boosted = Run(true, 0, 7000, 30, 70); boosted.FrameCount = 0; boosted.FailureReason = "Tracing unavailable";
        result = history.Complete(boosted);
        Check(!result.HasMeasurement && result.RamReductionMb.HasValue && File.Exists(store.FilePath(Path.Combine("Recordings", boosted.RecordingId + ".json"))), "FPS-unavailable recordings still save resource readings, tweak state and valid resource comparisons");
        var unfinished = Run(false, 50, 8000, 40, 80); unfinished.StopReason = "In progress";
        history.WriteRecording(unfinished);
        Check(history.RecentRecordings().All(r => r.RecordingId != unfinished.RecordingId), "an in-progress recovery file cannot become a completed baseline");
        bool refused = false; unfinished.RecordingId = "..\\outside"; try { history.WriteRecording(unfinished); } catch (InvalidDataException) { refused = true; }
        Check(refused, "recording file paths accept only generated GUID identities");
        var ids = new List<string>();
        for (int i = 0; i < 12; i++) { var r = Run(true, 60, 7000, 30, 70); ids.Add(r.RecordingId); history.Complete(r); }
        Check(ids.All(id => File.Exists(store.FilePath(Path.Combine("Recordings", id + ".json")))) && history.RecentRecordings().Count <= 10, "all recording files remain saved when the per-game recent index rolls over");
        Check(new PerformancePreferences().PresentMonPath == null, "recording setup no longer needs a user-selected recorder path");
        Check(ElevatedFrameRecorder.RunWorker(new string[0]) == 2 && ElevatedFrameRecorder.RunWorker(new[] { "--recording-worker", "untrusted", "bad", "0", "0", "game.exe", "0", "0" }) == 2, "recording workers reject invalid pipe identities and target arguments before requesting tracing or opening IPC");
        int declined = 0;
        for (int i = 0; i < 50; i++)
        {
            try { ElevatedFrameRecorder.Start("game.exe", 42, 1000, false, launch => { throw new System.ComponentModel.Win32Exception(1223); }); }
            catch (System.ComponentModel.Win32Exception error) { if (error.NativeErrorCode == 1223) declined++; else throw; }
        }
        GC.Collect(); GC.WaitForPendingFinalizers(); System.Threading.Thread.Sleep(250);
        Check(declined == 50, "50 simulated UAC declines return cleanly after pipe callbacks and finalizers");
        bool earlyExitReported = false;
        try
        {
            using (ElevatedFrameRecorder.Start("game.exe", 42, 1000, false, launch =>
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(typeof(RecordingChecks).Assembly.Location, "--recorder-exit-probe")
                { UseShellExecute = false, CreateNoWindow = true }))) { }
        }
        catch (IOException error)
        {
            earlyExitReported = error.Message.Contains("stopped before connecting");
        }
        Check(earlyExitReported, "an accepted recording helper that exits before connecting fails cleanly with an explanation");

        System.IO.Pipes.NamedPipeClientStream client = null;
        try
        {
            using (var recorder = ElevatedFrameRecorder.Start("game.exe", 42, 1000, false, launch =>
            {
                var arguments = launch.Arguments.Split(' ');
                client = new System.IO.Pipes.NamedPipeClientStream(".", arguments[1].Trim('"'), System.IO.Pipes.PipeDirection.InOut);
                client.Connect(2000);
                using (var writer = new StreamWriter(client, new System.Text.UTF8Encoding(false), 1024, true))
                {
                    writer.WriteLine(arguments[2]);
                    writer.WriteLine("READY");
                    writer.WriteLine("RESULT:" + new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new PerformanceRun { FrameCount = 42 }));
                }
                return System.Diagnostics.Process.GetCurrentProcess();
            }))
                Check(recorder.Complete().FrameCount == 42, "an already-connected fake recorder can complete its handshake and measurement");
        }
        finally { if (client != null) client.Dispose(); }
        var parser = new PresentMonCsv("game.exe", 42); parser.AddLine("Application,ProcessID,SwapChainAddress,MsBetweenPresents");
        for (int i = 0; i < 600; i++) parser.AddLine("game.exe,42,main,20"); parser.ResetMeasurements();
        for (int i = 0; i < 600; i++) parser.AddLine("game.exe,42,main,25");
        Check(parser.Result().FrameCount == 600 && Near(parser.Result().AverageFps, 40), "recording startup discards warm-up frames while preserving the parsed CSV header");
        using (var native = new WindowsGpuUsage()) { var value = native.Read(); Check(!value.HasValue || (value >= 0 && value <= 100), "read-only native GPU counter sampling returns a bounded measurement or unavailable"); }
        using (var self = System.Diagnostics.Process.GetCurrentProcess())
        using (var probe = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(self.MainModule.FileName, "--preset-probe") { UseShellExecute = false, CreateNoWindow = true }))
        {
            try
            {
                using (var lifetime = new RecordingResources(probe.Id, probe.StartTime.ToUniversalTime().Ticks))
                {
                    probe.Kill();
                    Check(probe.WaitForExit(2000), "the isolated recording probe exits before the game detector updates");
                    double duration = lifetime.DurationSeconds;
                    var summary = lifetime.Complete();
                    Check(summary.CpuSamples == 0 && summary.RamSamples == 0 && lifetime.EndedUtc.HasValue && Near(lifetime.DurationSeconds, duration), "game-process exit freezes resource duration and excludes desktop idle samples before delayed game detection confirms exit");
                }
            }
            finally { if (!probe.HasExited) { probe.Kill(); probe.WaitForExit(2000); } }
        }
    }
    private static PerformanceRun Run(bool boost, double fps, double ram, double cpu, double gpu)
    {
        return new PerformanceRun { RecordingId = Guid.NewGuid().ToString("N"), GameKey = @"C:\Games\game.exe|High route", GameName = "Example", Boosted = boost,
            StartedUtc = DateTime.UtcNow.AddSeconds(-12), EndedUtc = DateTime.UtcNow, RecordingSeconds = 12, DurationSeconds = 12, FrameCount = 600, AverageFps = fps, StopReason = "Stopped",
            Resources = new ResourceSummary { CpuSamples = 12, RamSamples = 12, GpuSamples = 12, CpuSeconds = 12, RamSeconds = 12, GpuSeconds = 12,
                AverageRamMb = ram, AverageCpuPercent = cpu, AverageGpuPercent = gpu, MachineKey = "fixture-pc", GpuSource = "fixture-gpu" } };
    }
    private static List<RecordedTweakState> States(bool on)
    { return new List<RecordedTweakState> { new RecordedTweakState { TimeUtc = DateTime.UtcNow, TweaksOn = on, Mode = on ? "Manual" : "Off", SelectedControls = on ? new List<string> { "power" } : new List<string>(), AppliedActions = on ? new List<string> { "power-plan" } : new List<string>() } }; }
    private static bool Near(double value, double expected) { return Math.Abs(value - expected) < 0.000001; }
}
