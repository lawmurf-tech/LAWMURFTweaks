using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace LawmurfTweaks
{
    public sealed class PerformanceRun
    {
        public string GameKey { get; set; }
        public string GameName { get; set; }
        public DateTime StartedUtc { get; set; }
        public bool Boosted { get; set; }
        public bool MixedBoost { get; set; }
        public bool ImportedBaseline { get; set; }
        public long FrameCount { get; set; }
        public double DurationSeconds { get; set; }
        public double AverageFps { get; set; }
        public string FailureReason { get; set; }
        public string RecordingId { get; set; }
        public DateTime EndedUtc { get; set; }
        public double RecordingSeconds { get; set; }
        public string StopReason { get; set; }
        public List<RecordedTweakState> TweakStates { get; set; }
        public ResourceSummary Resources { get; set; }
        public bool IsValid { get { return String.IsNullOrEmpty(FailureReason) && FrameCount >= 300 && DurationSeconds >= 10 && !Double.IsNaN(DurationSeconds) && !Double.IsInfinity(DurationSeconds) && AverageFps > 0 && !Double.IsNaN(AverageFps) && !Double.IsInfinity(AverageFps); } }
    }

    public sealed class PerformanceComparison
    {
        public string Headline { get; set; }
        public string Detail { get; set; }
        public bool HasMeasurement { get; set; }
        public bool HasBaseline { get; set; }
        public double AverageFps { get; set; }
        public double BaselineFps { get; set; }
        public double DifferenceFps { get; set; }
        public double DifferencePercent { get; set; }
        public double? RamReductionMb { get; set; }
        public double? CpuReductionPoints { get; set; }
        public double? GpuReductionPoints { get; set; }
    }

    // Stores compact aggregates only: frame CSVs and individual frame samples are never retained.
    public sealed class PerformanceHistory
    {
        private readonly Storage store;
        private readonly List<PerformanceRun> runs;
        private readonly object gate = new object();
        private Dictionary<string, string> pins;
        private bool indexReadOnly, pinsReadOnly;
        public string HistoryWarning { get; private set; }
        public int LastExportSkipped { get; private set; }
        public PerformanceHistory(Storage storage)
        {
            store = storage;
            try { runs = (store.Read("fps-history.json", () => new List<PerformanceRun>()) ?? new List<PerformanceRun>()).Where(r => r != null).Select(Compact).ToList(); }
            catch (InvalidDataException)
            {
                indexReadOnly = !PreserveDamaged("fps-history.json");
                runs = ArchiveRuns(400).OrderByDescending(r => r.StartedUtc).Take(200).OrderBy(r => r.StartedUtc).Select(Compact).ToList();
                Warn("The recent-recording index was unreadable. Completed recording files were recovered; original index bytes were preserved" + (indexReadOnly ? "; index updates are unavailable." : " in a recovery backup."));
            }
            if (!store.Exists("fps-history.json") && runs.Count == 0)
            {
                runs.AddRange(ArchiveRuns(400).OrderByDescending(r => r.StartedUtc).Take(200).OrderBy(r => r.StartedUtc).Select(Compact));
                if (runs.Count > 0) Warn("The recent-recording index was missing. Completed recording files were recovered from the recording archive.");
            }
            try { pins = new Dictionary<string, string>(store.Read("fps-baselines.json", () => new Dictionary<string, string>()) ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase); }
            catch (InvalidDataException)
            { pinsReadOnly = !PreserveDamaged("fps-baselines.json"); pins = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); Warn("Saved baseline choices were unreadable; original bytes were preserved. Choose a completed tweaks-off recording again."); }
        }
        public PerformanceRun BaselineFor(string gameKey)
        {
            lock (gate)
            {
                string id;
                if (!String.IsNullOrEmpty(gameKey) && pins.TryGetValue(gameKey, out id))
                {
                    Guid parsed;
                    if (!Guid.TryParseExact(id, "N", out parsed)) return null;
                    PerformanceRun found;
                    try { found = store.Read<PerformanceRun>(Path.Combine("Recordings", parsed.ToString("N") + ".json"), () => null); }
                    catch (InvalidDataException) { Warn("The pinned baseline is unreadable. Its original recording file was preserved."); return null; }
                    if (EligibleBaseline(found) && String.Equals(found.RecordingId, id, StringComparison.OrdinalIgnoreCase) && String.Equals(found.GameKey, gameKey, StringComparison.OrdinalIgnoreCase)) return found;
                    Warn("The chosen baseline recording is missing or no longer valid. Choose a completed tweaks-off recording again."); return null;
                }
                return runs.LastOrDefault(r => EligibleBaseline(r) && String.Equals(r.GameKey, gameKey, StringComparison.OrdinalIgnoreCase));
            }
        }
        public List<PerformanceRun> RecentRecordings()
        { lock (gate) return runs.Where(r => !String.IsNullOrEmpty(r.RecordingId)).Reverse().Take(20).ToList(); }
        public bool IsPinnedBaseline(PerformanceRun run)
        { lock (gate) { string id; return run != null && !String.IsNullOrEmpty(run.GameKey) && pins.TryGetValue(run.GameKey, out id) && String.Equals(id, run.RecordingId, StringComparison.OrdinalIgnoreCase); } }
        public void SetBaseline(PerformanceRun run)
        {
            lock (gate)
            {
                if (pinsReadOnly) throw new IOException("Saved baseline choices cannot be updated until the unreadable original file can be backed up.");
                Guid id;
                if (run == null || !Guid.TryParseExact(run.RecordingId, "N", out id) || !File.Exists(store.FilePath(Path.Combine("Recordings", id.ToString("N") + ".json")))) throw new InvalidDataException("Choose a saved, completed tweaks-off recording.");
                var archived = ReadRecording(run);
                if (!EligibleBaseline(archived) || !String.Equals(archived.RecordingId, id.ToString("N"), StringComparison.OrdinalIgnoreCase) || !String.Equals(archived.GameKey, run.GameKey, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("A baseline must be a valid completed FPS recording with tweaks off throughout.");
                var next = new Dictionary<string, string>(pins, StringComparer.OrdinalIgnoreCase); next[archived.GameKey] = archived.RecordingId;
                store.Write("fps-baselines.json", next); pins = next;
            }
        }
        public void ClearBaseline(string gameKey)
        {
            lock (gate)
            {
                if (String.IsNullOrEmpty(gameKey) || !pins.ContainsKey(gameKey)) return;
                if (pinsReadOnly) throw new IOException("Saved baseline choices are read-only until their unreadable original can be backed up.");
                var next = new Dictionary<string, string>(pins, StringComparer.OrdinalIgnoreCase); next.Remove(gameKey);
                store.Write("fps-baselines.json", next); pins = next;
            }
        }
        public void WriteRecording(PerformanceRun run)
        {
            Guid id;
            if (run == null || !Guid.TryParseExact(run.RecordingId, "N", out id)) throw new InvalidDataException("Invalid recording identity.");
            Directory.CreateDirectory(store.FilePath("Recordings"));
            store.Write(Path.Combine("Recordings", id.ToString("N") + ".json"), run);
        }
        public PerformanceRun ReadRecording(PerformanceRun fallback)
        {
            Guid id;
            if (fallback == null || !Guid.TryParseExact(fallback.RecordingId, "N", out id)) return fallback;
            return store.Read(Path.Combine("Recordings", id.ToString("N") + ".json"), () => fallback);
        }
        public PerformanceRun ImportBaseline(string csvPath, string gameKey, string gameName, string applicationName)
        {
            PerformanceRun run;
            using (var reader = new StreamReader(csvPath, Encoding.UTF8, true)) run = PresentMonCsv.Read(reader, applicationName, 0);
            if (!run.IsValid) throw new InvalidDataException(run.FailureReason ?? "The capture needs at least 300 frame intervals over 10 seconds.");
            run.GameKey = gameKey; run.GameName = gameName; run.StartedUtc = DateTime.UtcNow; run.ImportedBaseline = true;
            Save(run);
            return run;
        }
        public PerformanceComparison Complete(PerformanceRun run)
        {
            lock (gate)
            {
                var result = Compare(run);
                if (run != null && (run.IsValid || !String.IsNullOrEmpty(run.RecordingId))) Save(run);
                return result;
            }
        }
        public PerformanceComparison Compare(PerformanceRun run)
        {
            lock (gate)
            {
            var result = CompareFps(run);
            if (run == null || String.IsNullOrEmpty(run.RecordingId)) return result;
            string state = run.MixedBoost ? "Tweaks changed during recording" : run.Boosted ? "Tweaks ON" : "Tweaks OFF";
            result.Detail = state + " · " + run.RecordingSeconds.ToString("0.0") + "s recording\n" + ResourceDetail(run, result) + "\n" + result.Detail;
            return result;
            }
        }
        private PerformanceComparison CompareFps(PerformanceRun run)
        {
            if (run == null || !run.IsValid)
                return new PerformanceComparison { Headline = "FPS not measured", Detail = run == null || String.IsNullOrEmpty(run.FailureReason) ? "Use Start recording while your game runs. The recorder is included with the app." : run.FailureReason };
            var result = new PerformanceComparison { HasMeasurement = true, AverageFps = run.AverageFps, Headline = run.AverageFps.ToString("0.0") + " average FPS" };
            string sample = run.FrameCount.ToString("N0") + " intervals over " + run.DurationSeconds.ToString("0") + " seconds on the main presentation stream.";
            if (run.MixedBoost)
            { result.Detail = sample + " Boost changed during capture; no baseline comparison or baseline update."; return result; }
            if (!run.Boosted)
            { result.Detail = sample + (pins.ContainsKey(run.GameKey ?? "") ? " Your chosen baseline remains pinned; this tweaks-off recording does not replace it." : " Saved as your usual unboosted baseline for this executable."); return result; }
            var baseline = BaselineFor(run.GameKey);
            if (baseline == null)
            { result.Detail = sample + " No usual FPS baseline yet. Record the same scene once with tweaks off, then with tweaks on."; return result; }
            result.HasBaseline = true; result.BaselineFps = baseline.AverageFps;
            result.DifferenceFps = run.AverageFps - baseline.AverageFps;
            result.DifferencePercent = 100 * result.DifferenceFps / baseline.AverageFps;
            result.Headline += " · " + Signed(result.DifferenceFps) + " FPS (" + Signed(result.DifferencePercent) + "%) vs baseline";
            result.Detail = "Usual: " + baseline.AverageFps.ToString("0.0") + " FPS. " + sample + " Compare the same scene and settings; this difference does not establish a boost-caused gain.";
            return result;
        }
        private string ResourceDetail(PerformanceRun run, PerformanceComparison comparison)
        {
            var current = run.Resources;
            if (current == null) return "RAM / CPU / GPU readings unavailable.";
            var baseline = BaselineFor(run.GameKey);
            if (baseline == null && !pins.ContainsKey(run.GameKey ?? "")) baseline = runs.LastOrDefault(r => CompletedArchive(r) && !r.Boosted && !r.MixedBoost && r.Resources != null && String.Equals(r.GameKey, run.GameKey, StringComparison.OrdinalIgnoreCase));
            var before = baseline == null ? null : baseline.Resources;
            bool compare = run.Boosted && !run.MixedBoost && before != null && run.RecordingSeconds >= 10 && baseline.RecordingSeconds >= 10 && !String.IsNullOrEmpty(current.MachineKey) && current.MachineKey == before.MachineKey;
            bool ram = compare && MetricEligible(current.RamSamples, current.RamSeconds, run.RecordingSeconds, current.AverageRamMb, Double.MaxValue) && MetricEligible(before.RamSamples, before.RamSeconds, baseline.RecordingSeconds, before.AverageRamMb, Double.MaxValue);
            bool cpu = compare && MetricEligible(current.CpuSamples, current.CpuSeconds, run.RecordingSeconds, current.AverageCpuPercent, 100) && MetricEligible(before.CpuSamples, before.CpuSeconds, baseline.RecordingSeconds, before.AverageCpuPercent, 100);
            bool gpu = compare && MetricEligible(current.GpuSamples, current.GpuSeconds, run.RecordingSeconds, current.AverageGpuPercent, 100) && MetricEligible(before.GpuSamples, before.GpuSeconds, baseline.RecordingSeconds, before.AverageGpuPercent, 100) && current.GpuSource == before.GpuSource && !String.IsNullOrEmpty(current.GpuSource);
            if (ram) comparison.RamReductionMb = before.AverageRamMb - current.AverageRamMb;
            if (cpu) comparison.CpuReductionPoints = before.AverageCpuPercent - current.AverageCpuPercent;
            if (gpu) comparison.GpuReductionPoints = before.AverageGpuPercent - current.AverageGpuPercent;
            string text = "System averages · baseline → recording\n";
            text += ResourceLine("RAM", current.RamSamples, current.AverageRamMb, ram ? (double?)before.AverageRamMb : null, "MB", "MB") + "\n";
            text += ResourceLine("CPU", current.CpuSamples, current.AverageCpuPercent, cpu ? (double?)before.AverageCpuPercent : null, "%", "pp") + "\n";
            text += ResourceLine("GPU", current.GpuSamples, current.AverageGpuPercent, gpu ? (double?)before.AverageGpuPercent : null, "%", "pp");
            if (!compare) text += "\nSavings need a matching tweaks-off recording on this PC; mixed recordings are excluded.";
            else text += "\nDifferences require at least 80% valid counter coverage. Lower GPU use is not necessarily better performance.";
            return text;
        }
        private static string ResourceLine(string name, int samples, double current, double? before, string unit, string differenceUnit)
        {
            if (samples <= 0 || !Finite(current) || current < 0 || (unit == "%" && current > 100)) return name + ": unavailable · savings unavailable";
            string now = current.ToString("0.00") + " " + unit;
            if (!before.HasValue) return name + ": " + now + " · savings unavailable";
            double difference = before.Value - current;
            return name + ": " + before.Value.ToString("0.00") + " → " + now + " (" + Math.Abs(difference).ToString("0.00") + " " + differenceUnit + (difference >= 0 ? " lower" : " higher") + ")";
        }
        private static string Signed(double value) { return value.ToString("+0.0;-0.0;0.0", CultureInfo.CurrentCulture); }
        private void Save(PerformanceRun run)
        {
            lock (gate)
            {
            if (!String.IsNullOrEmpty(run.RecordingId)) WriteRecording(run);
            if (indexReadOnly) throw new IOException("The recording file was saved, but the unreadable recent index is read-only until its original bytes can be backed up.");
            // A bounded per-game history preserves baselines even after many boosted sessions.
            var next = runs.Where(r => String.IsNullOrEmpty(run.RecordingId) || r.RecordingId != run.RecordingId).ToList(); next.Add(Compact(run));
            var same = next.Where(r => String.Equals(r.GameKey, run.GameKey, StringComparison.OrdinalIgnoreCase)).ToList();
            string pin; pins.TryGetValue(run.GameKey ?? "", out pin);
            var baseline = pin == null ? same.LastOrDefault(EligibleBaseline) : same.LastOrDefault(r => r.RecordingId == pin);
            var newestUnboosted = same.LastOrDefault(EligibleBaseline);
            foreach (var old in same.Where(r => !ReferenceEquals(r, baseline) && !ReferenceEquals(r, newestUnboosted)).Take(Math.Max(0, same.Count - 10)).ToList()) next.Remove(old);
            while (next.Count > 200) next.RemoveAt(0);
            store.Write("fps-history.json", next.Select(Compact).ToList());
            runs.Clear(); runs.AddRange(next);
            }
        }
        private static bool CompletedArchive(PerformanceRun run)
        { return run != null && !String.IsNullOrEmpty(run.RecordingId) && run.EndedUtc > run.StartedUtc && Finite(run.RecordingSeconds) && run.RecordingSeconds > 0 && !String.IsNullOrEmpty(run.StopReason) && !String.Equals(run.StopReason, "In progress", StringComparison.OrdinalIgnoreCase); }
        private static bool EligibleBaseline(PerformanceRun run)
        { return run != null && !String.IsNullOrEmpty(run.GameKey) && run.IsValid && !run.Boosted && !run.MixedBoost && (run.TweakStates == null || !run.TweakStates.Any(s => s != null && (s.TweaksOn || s.Transition))) && (String.IsNullOrEmpty(run.RecordingId) || CompletedArchive(run)); }
        private static bool MetricEligible(int count, double seconds, double duration, double value, double maximum)
        { return count >= 5 && Finite(seconds) && Finite(duration) && duration >= 10 && seconds >= 5 && seconds >= duration * 0.8 && seconds <= duration + 1 && Finite(value) && value >= 0 && value <= maximum; }
        private static bool Finite(double value) { return !Double.IsNaN(value) && !Double.IsInfinity(value); }
        private bool PreserveDamaged(string name)
        {
            if (!store.Exists(name)) return true;
            try { File.Copy(store.FilePath(name), store.FilePath(Path.GetFileNameWithoutExtension(name) + ".recovered-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".json"), false); return true; }
            catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
        }
        private void Warn(string message)
        { if (String.IsNullOrEmpty(HistoryWarning)) HistoryWarning = message; else if (!HistoryWarning.Contains(message)) HistoryWarning += " " + message; }
        private IEnumerable<PerformanceRun> ArchiveRuns(int limit)
        {
            string directory = store.FilePath("Recordings");
            if (!Directory.Exists(directory)) yield break;
            string[] files;
            try { files = Directory.GetFiles(directory, "*.json"); }
            catch (IOException) { yield break; } catch (UnauthorizedAccessException) { yield break; }
            var source = limit > 0 ? files.OrderByDescending(File.GetLastWriteTimeUtc).Take(limit) : files.AsEnumerable();
            foreach (string file in source)
            {
                Guid id; if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out id)) continue;
                PerformanceRun run;
                try { run = store.Read<PerformanceRun>(Path.Combine("Recordings", Path.GetFileName(file)), () => null); }
                catch (InvalidDataException) { LastExportSkipped++; continue; }
                if (CompletedArchive(run) && String.Equals(run.RecordingId, id.ToString("N"), StringComparison.OrdinalIgnoreCase)) yield return run;
            }
        }
        public int ExportCsv(string path)
        {
            lock (gate)
            {
            if (String.IsNullOrWhiteSpace(path) || !String.Equals(Path.GetExtension(path), ".csv", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Choose a CSV output file.", "path");
            string full = Path.GetFullPath(path), temporary = full + ".export-" + Guid.NewGuid().ToString("N") + ".tmp";
            int count = 0; LastExportSkipped = 0;
            try
            {
                using (var output = new StreamWriter(temporary, false, new UTF8Encoding(true)))
                {
                    output.WriteLine("RecordingId,Game,GameKey,StartedUtc,DurationSeconds,TweaksOn,MixedTweaks,AverageFps,RamMb,CpuPercent,GpuPercent,RamCoverageSeconds,CpuCoverageSeconds,GpuCoverageSeconds,StopReason,SelectedControls");
                    foreach (var run in ArchiveRuns(0))
                    {
                        var resources = run.Resources;
                        string controls = String.Join("; ", (run.TweakStates ?? new List<RecordedTweakState>()).Where(s => s != null).SelectMany(s => s.SelectedControls ?? new List<string>()).Distinct());
                        output.WriteLine(String.Join(",", new[] { Csv(run.RecordingId), Csv(run.GameName), Csv(run.GameKey), Csv(run.StartedUtc.ToString("o", CultureInfo.InvariantCulture)), Number(run.RecordingSeconds), run.Boosted ? "true" : "false", run.MixedBoost ? "true" : "false", run.IsValid ? Number(run.AverageFps) : "", resources != null && resources.RamSamples > 0 ? Number(resources.AverageRamMb) : "", resources != null && resources.CpuSamples > 0 ? Number(resources.AverageCpuPercent) : "", resources != null && resources.GpuSamples > 0 ? Number(resources.AverageGpuPercent) : "", resources == null ? "" : Number(resources.RamSeconds), resources == null ? "" : Number(resources.CpuSeconds), resources == null ? "" : Number(resources.GpuSeconds), Csv(run.StopReason), Csv(controls) })); count++;
                    }
                }
                if (File.Exists(full)) File.Replace(temporary, full, null); else File.Move(temporary, full);
                return count;
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
        }
        private static string Number(double value) { return Finite(value) ? value.ToString("R", CultureInfo.InvariantCulture) : ""; }
        private static string Csv(string value)
        {
            value = value ?? ""; string trimmed = new String(value.SkipWhile(c => Char.IsWhiteSpace(c) || c == '\uFEFF' || c == '\u200B').ToArray());
            if (trimmed.Length > 0 && (trimmed[0] == '=' || trimmed[0] == '+' || trimmed[0] == '-' || trimmed[0] == '@' || value[0] == '\t' || value[0] == '\r' || value[0] == '\n')) value = "'" + value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
        private static PerformanceRun Compact(PerformanceRun run)
        {
            return new PerformanceRun { GameKey = run.GameKey, GameName = run.GameName, StartedUtc = run.StartedUtc, Boosted = run.Boosted,
                MixedBoost = run.MixedBoost, ImportedBaseline = run.ImportedBaseline, FrameCount = run.FrameCount, DurationSeconds = run.DurationSeconds,
                AverageFps = run.AverageFps, FailureReason = run.FailureReason, RecordingId = run.RecordingId, EndedUtc = run.EndedUtc,
                RecordingSeconds = run.RecordingSeconds, StopReason = run.StopReason, Resources = run.Resources };
        }
    }

    // PresentMon's MsBetweenPresents measures application presentation cadence, not displayed/generated FPS.
    // Aggregate each swapchain separately so helper/overlay chains cannot inflate the average.
    public sealed class PresentMonCsv
    {
        private sealed class StreamTotal { public long Count; public double Milliseconds; }
        private readonly string application;
        private readonly int pid;
        private readonly object gate = new object();
        private readonly Dictionary<string, StreamTotal> totals = new Dictionary<string, StreamTotal>(StringComparer.OrdinalIgnoreCase);
        private int appIndex = -1, pidIndex = -1, swapIndex = -1, intervalIndex = -1;
        private bool hasHeader;
        public PresentMonCsv(string applicationName, int processId)
        { application = FileName(applicationName); pid = processId; }
        public void AddLine(string line)
        { lock (gate) AddLineCore(line); }
        public void ResetMeasurements() { lock (gate) totals.Clear(); }
        private void AddLineCore(string line)
        {
            if (String.IsNullOrWhiteSpace(line) || line.Length > 65536) return;
            var fields = Split(line);
            if (fields == null) return;
            int header = fields.FindIndex(s => String.Equals(s.Trim().Trim('\uFEFF'), "MsBetweenPresents", StringComparison.OrdinalIgnoreCase));
            if (header >= 0)
            {
                intervalIndex = header;
                appIndex = fields.FindIndex(s => String.Equals(s.Trim().Trim('\uFEFF'), "Application", StringComparison.OrdinalIgnoreCase));
                pidIndex = fields.FindIndex(s => String.Equals(s.Trim(), "ProcessID", StringComparison.OrdinalIgnoreCase));
                swapIndex = fields.FindIndex(s => String.Equals(s.Trim(), "SwapChainAddress", StringComparison.OrdinalIgnoreCase));
                hasHeader = appIndex >= 0 && pidIndex >= 0 && swapIndex >= 0;
                return;
            }
            if (!hasHeader || fields.Count <= Math.Max(Math.Max(appIndex, pidIndex), Math.Max(swapIndex, intervalIndex))) return;
            if (!String.IsNullOrEmpty(application) && !String.Equals(FileName(fields[appIndex]), application, StringComparison.OrdinalIgnoreCase)) return;
            int rowPid;
            if (!Int32.TryParse(fields[pidIndex], NumberStyles.Integer, CultureInfo.InvariantCulture, out rowPid) || rowPid <= 0 || (pid > 0 && rowPid != pid)) return;
            double milliseconds;
            if (!Double.TryParse(fields[intervalIndex], NumberStyles.Float, CultureInfo.InvariantCulture, out milliseconds) || Double.IsNaN(milliseconds) || Double.IsInfinity(milliseconds) || milliseconds <= 0) return;
            string key = rowPid.ToString(CultureInfo.InvariantCulture) + ":" + fields[swapIndex];
            StreamTotal total;
            if (!totals.TryGetValue(key, out total))
            {
                // Bound memory even for malformed input with millions of distinct swapchain names.
                if (totals.Count >= 64) return;
                total = new StreamTotal(); totals.Add(key, total);
            }
            total.Count++; total.Milliseconds += milliseconds;
        }
        public PerformanceRun Result()
        { lock (gate) return ResultCore(); }
        private PerformanceRun ResultCore()
        {
            var total = totals.Values.OrderByDescending(t => t.Count).ThenByDescending(t => t.Milliseconds).FirstOrDefault();
            var run = new PerformanceRun();
            if (!hasHeader) run.FailureReason = "No supported PresentMon CSV header. Use CSV with Application, ProcessID, SwapChainAddress and MsBetweenPresents.";
            else if (total == null) run.FailureReason = "No matching frame intervals were captured for this game. PresentMon access or this graphics API may be unavailable.";
            else
            {
                run.FrameCount = total.Count; run.DurationSeconds = total.Milliseconds / 1000; run.AverageFps = total.Count * 1000 / total.Milliseconds;
                if (run.FrameCount < 300 || run.DurationSeconds < 10) run.FailureReason = "Capture too short: at least 300 frame intervals over 10 seconds are needed for a comparison.";
            }
            return run;
        }
        public static PerformanceRun Read(TextReader reader, string applicationName, int processId)
        { var parser = new PresentMonCsv(applicationName, processId); string line; while ((line = reader.ReadLine()) != null) parser.AddLine(line); return parser.Result(); }
        private static string FileName(string value)
        { if (String.IsNullOrEmpty(value)) return ""; int slash = Math.Max(value.LastIndexOf('\\'), value.LastIndexOf('/')); return value.Substring(slash + 1).Trim(); }
        private static List<string> Split(string line)
        {
            var fields = new List<string>(); var field = new StringBuilder(); bool quoted = false;
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (ch == '"') { if (quoted && i + 1 < line.Length && line[i + 1] == '"') { field.Append('"'); i++; } else quoted = !quoted; }
                else if (ch == ',' && !quoted) { fields.Add(field.ToString()); field.Length = 0; }
                else field.Append(ch);
            }
            if (quoted) return null;
            fields.Add(field.ToString()); return fields;
        }
    }
}
