using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LawmurfTweaks;

public static class RamChecks
{
    public static void Run(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var source = new Inventory();
        source.Items.AddRange(new[] { P(101, "chrome"), P(102, "Discord", true), P(103, "NvContainer"), P(104, "Acrobat"), P(105, "AcroRd32") });
        var store = Store("ram-auto-high"); var platform = new Platform(store, source); var pressure = new Pressure { High = true };
        var service = new BoostService(store, new NoSystem(), platform, source, pressure);
        var options = Options(); options.BackgroundApps.AddRange(new[] { "Discord", "NvContainer", "Acrobat", "AcroRd32" });
        var report = service.Start(options, new[] { 104 }, () => { });
        Check(platform.Calls.SequenceEqual(new[] { "suspend:101", "trim:101" }), "pressure-aware RAM pass trims only successfully paused eligible apps, preserving foreground, protected and game families");
        Check(platform.Journaled && service.Journal.Tweaks.Count == 1 && service.Journal.Tweaks[0].Key == "suspend", "RAM action is journaled before mutation and leaves only reversible app suspension for restoration");
        var result = service.LastRamOptimization;
        Check(result.Requested && result.Automatic && result.PressureHigh && result.TrimmedProcesses == 1 && result.MeasuredProcesses == 1 && result.WorkingSetReductionBytes == 400L * 1048576 && result.ReductionMb == 400, "RAM result reports measured process working-set reduction separately from FPS and system-free memory");
        Check(report.Any(line => line.Contains("400.00 MB observed working-set reduction")) && report.Any(line => line.Contains("not an FPS measurement")), "RAM activity report labels observed memory reduction and explains paging on resume");
        source.Items.Add(P(106, "OneDrive")); options.BackgroundApps.Add("OneDrive"); service.Journal.Options.BackgroundApps.Add("OneDrive");
        service.IncludeGames(new[] { 104 }, false); service.IncludeGames(new[] { 104 }, false);
        Check(platform.Calls.Count(c => c.StartsWith("trim:")) == 1 && platform.Calls.Count(c => c == "suspend:106") == 1 && pressure.Reads == 1, "later automatic detection can pause new apps without repeating memory scans or RAM trimming");
        service.Restore(); Check(!service.Active && platform.Restores == 2, "restoring a RAM-optimised session resumes its paused apps without attempting to undo paging");

        source = new Inventory(); source.Items.Add(P(101, "chrome")); store = Store("ram-low-pressure"); platform = new Platform(store, source); pressure = new Pressure();
        service = new BoostService(store, new NoSystem(), platform, source, pressure); service.Start(Options(), new int[0], () => { });
        Check(platform.Calls.SequenceEqual(new[] { "suspend:101" }) && !service.LastRamOptimization.PressureHigh && service.LastRamOptimization.Message.Contains("below 80%"), "automatic sessions preserve working sets when physical memory is below the pressure threshold"); service.Restore();

        store = Store("ram-pressure-failed"); platform = new Platform(store, source); pressure = new Pressure { Fail = true };
        service = new BoostService(store, new NoSystem(), platform, source, pressure); service.Start(Options(), new int[0], () => { });
        Check(platform.Calls.SequenceEqual(new[] { "suspend:101" }) && service.LastRamOptimization.Message.Contains("could not be read"), "unavailable memory information skips automatic trimming while allowing reversible background pauses"); service.Restore();

        store = Store("ram-suspend-denied"); platform = new Platform(store, source) { DenySuspension = true }; pressure = new Pressure { High = true };
        service = new BoostService(store, new NoSystem(), platform, source, pressure); service.Start(Options(), new int[0], () => { });
        Check(!platform.Calls.Any(c => c.StartsWith("trim:")) && service.LastRamOptimization.TrimmedProcesses == 0 && service.LastRamOptimization.SkippedProcesses == 1, "automatic RAM trimming skips an app whose suspension failed"); service.Restore();

        store = Store("ram-identity-race"); platform = new Platform(store, source) { ChangedIdentity = true }; pressure = new Pressure { High = true };
        service = new BoostService(store, new NoSystem(), platform, source, pressure); service.Start(Options(), new int[0], () => { });
        Check(platform.Calls.Count == 0 && service.Journal.Tweaks.Count == 0 && service.LastRamOptimization.TrimmedProcesses == 0, "reused process identities cannot receive either automatic suspension or RAM trim"); service.Restore();

        store = Store("ram-manual"); platform = new Platform(store, source); pressure = new Pressure { Fail = true };
        service = new BoostService(store, new NoSystem(), platform, source, pressure); options = Options(); options.SuspendApps = false; options.PressureAwareRamTrim = false;
        service.Start(options, new int[0], () => { });
        Check(platform.Calls.SequenceEqual(new[] { "trim:101" }) && pressure.Reads == 0 && !service.LastRamOptimization.Automatic && service.LastRamOptimization.ReductionMb == 400, "explicit manual RAM selection remains a measured one-shot trim independent of automatic pressure checks"); service.Restore();

        store = Store("ram-measurement-unavailable"); platform = new Platform(store, source) { MeasurementUnavailable = true };
        service = new BoostService(store, new NoSystem(), platform, source, pressure); service.Start(options, new int[0], () => { });
        Check(service.LastRamOptimization.TrimmedProcesses == 1 && service.LastRamOptimization.MeasuredProcesses == 0 && service.LastRamOptimization.ReductionMb == 0 && service.LastRamOptimization.Message.Contains("measurement unavailable"), "successful trim with unavailable measurement never invents a RAM saving"); service.Restore();

        store = Store("ram-no-observed-reduction"); platform = new Platform(store, source) { AfterBytes = 600L * 1048576 };
        service = new BoostService(store, new NoSystem(), platform, source, pressure); service.Start(options, new int[0], () => { });
        Check(service.LastRamOptimization.TrimmedProcesses == 1 && service.LastRamOptimization.MeasuredProcesses == 1 && service.LastRamOptimization.ReductionMb == 0, "concurrent app allocations cannot create a negative or invented observed memory reduction"); service.Restore();

        store = Store("ram-native-skip"); platform = new Platform(store, source) { TrimNoChange = true };
        service = new BoostService(store, new NoSystem(), platform, source, pressure); service.Start(options, new int[0], () => { });
        Check(service.LastRamOptimization.TrimmedProcesses == 0 && service.LastRamOptimization.SkippedProcesses == 1 && service.Journal.Tweaks.Count == 0, "a target made ineligible immediately before trim is skipped without a successful trim claim or recovery record"); service.Restore();

        store = Store("ram-trim-denied"); platform = new Platform(store, source) { TrimFails = true };
        service = new BoostService(store, new NoSystem(), platform, source, pressure); service.Start(options, new int[0], () => { });
        Check(service.LastRamOptimization.TrimmedProcesses == 0 && service.Journal.Tweaks.Count == 0, "failed irreversible RAM trims do not leave redundant restoration records"); service.Restore();
    }
    private static BackgroundProcessSnapshot P(int pid, string name, bool foreground = false)
    { return new BackgroundProcessSnapshot { Pid = pid, StartTicks = 1000 + pid, Name = name, Foreground = foreground, Manageable = true }; }
    private static Preferences Options()
    { return new Preferences { HighPerformance = false, TrimWorkingSets = true, PressureAwareRamTrim = true, SuspendApps = true, TrackBackgroundApps = true, BackgroundApps = new List<string> { "chrome" } }; }
    private sealed class Inventory : IBackgroundProcessSource
    { public readonly List<BackgroundProcessSnapshot> Items = new List<BackgroundProcessSnapshot>(); public List<BackgroundProcessSnapshot> Capture(IEnumerable<string> names) { return Items.ToList(); } }
    private sealed class Pressure : IRamPressureSource
    { public bool High, Fail; public int Reads; public bool IsHighPressure() { Reads++; if (Fail) throw new IOException("fixture unavailable"); return High; } }
    private sealed class Platform : ITweakPlatform
    {
        private readonly Storage store; private readonly Inventory source;
        public readonly List<string> Calls = new List<string>(); public bool Journaled = true, DenySuspension, ChangedIdentity, MeasurementUnavailable, TrimNoChange, TrimFails; public int Restores; public long AfterBytes = 100L * 1048576;
        public Platform(Storage storage, Inventory inventory) { store = storage; source = inventory; }
        public TweakChange Prepare(string key, int pid, string argument)
        {
            if (key == "suspend" && DenySuspension) return null;
            return new TweakChange { Key = key, Pid = pid, StartTicks = source.Items.Single(p => p.Pid == pid).StartTicks + (ChangedIdentity ? 1 : 0), Original = key == "trim" ? (500L * 1048576).ToString() : "Running", Applied = "Pending" };
        }
        public void Apply(TweakChange c)
        {
            Journaled &= store.Read<BoostJournal>("boost-journal.json", () => null).Tweaks.Any(t => t.Key == c.Key && t.Pid == c.Pid && t.StartTicks == c.StartTicks);
            Calls.Add(c.Key + ":" + c.Pid);
            if (c.Key == "trim")
            {
                if (TrimFails) throw new UnauthorizedAccessException("fixture trim access denied");
                c.NoChange = TrimNoChange; c.Applied = MeasurementUnavailable ? "Measurement unavailable" : AfterBytes.ToString();
            }
        }
        public void Restore(TweakChange c) { if (c.Key != "suspend") throw new Exception("Unexpected restoration of one-shot trim"); Restores++; }
    }
    private sealed class NoSystem : IBoostSystem
    { public string GetPowerScheme() { throw new Exception("Unexpected OS access"); } public void SetPowerScheme(string value) { throw new Exception("Unexpected OS access"); } public PriorityChange Inspect(int pid, int priority) { throw new Exception("Unexpected OS access"); } public bool IsSameProcess(PriorityChange c) { throw new Exception("Unexpected OS access"); } public int GetPriority(int pid) { throw new Exception("Unexpected OS access"); } public void SetPriority(int pid, int priority) { throw new Exception("Unexpected OS access"); } }
}
