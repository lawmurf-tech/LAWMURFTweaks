using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace LawmurfTweaks
{
    public interface IFrameRecorder : IDisposable
    { void SetBoosted(bool value); PerformanceRun Complete(); }
    public sealed class PresentMonCapture : IFrameRecorder
    {
        private Process process;
        private Task outputReader, errorReader;
        private readonly PresentMonCsv parser;
        private readonly string executable, sessionName, gameKey, gameName;
        private readonly DateTime startedUtc = DateTime.UtcNow;
        private readonly bool boosted;
        private volatile bool mixedBoost, outputFailed;
        private bool complete;
        private readonly object completionGate = new object();
        private string error = "";
        private PerformanceRun completedRun;
        private PresentMonCapture(string exePath, string key, string name, string applicationName, int pid, bool isBoosted)
        { executable = exePath; gameKey = key; gameName = name; boosted = isBoosted; sessionName = "Lawmurf-" + Guid.NewGuid().ToString("N"); parser = new PresentMonCsv(applicationName, pid); }
        public static PresentMonCapture Start(string exePath, Storage storage, string gameKey, string gameName, string applicationName, int pid, bool boosted, long expectedStartTicks = 0)
        {
            if (pid <= 0) throw new ArgumentOutOfRangeException("pid");
            if (String.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath) || !String.Equals(Path.GetExtension(exePath), ".exe", StringComparison.OrdinalIgnoreCase)) throw new FileNotFoundException("Choose an existing PresentMon console executable in FPS settings.", exePath);
            if (!Path.GetFileName(exePath).StartsWith("PresentMon", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Choose the trusted PresentMon console executable (PresentMon*.exe).");
            using (var game = Process.GetProcessById(pid))
            {
                if (game.HasExited || (expectedStartTicks != 0 && game.StartTime.ToUniversalTime().Ticks != expectedStartTicks) || !String.Equals(game.ProcessName, Path.GetFileNameWithoutExtension(applicationName), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The detected game process changed before FPS capture could start.");
            }
            var capture = new PresentMonCapture(Path.GetFullPath(exePath), gameKey, gameName, applicationName, pid, boosted);
            try
            {
                // CSV streams into bounded counters: no large on-disk capture or frame list accumulates.
                var info = Hidden(capture.executable, "--process_id " + pid.ToString(CultureInfo.InvariantCulture) + " --output_stdout --no_console_stats --v1_metrics --no_track_gpu --no_track_input --no_track_display --terminate_on_proc_exit --session_name " + capture.sessionName);
                info.RedirectStandardOutput = true; info.RedirectStandardError = true;
                capture.process = Process.Start(info);
                if (capture.process == null) throw new InvalidOperationException("PresentMon did not start.");
                var recorder = capture.process;
                capture.outputReader = Task.Run(() => { try { string line; while ((line = recorder.StandardOutput.ReadLine()) != null) capture.parser.AddLine(line); } catch (Exception e) { capture.outputFailed = true; capture.error = "PresentMon output unavailable: " + e.GetBaseException().Message; } });
                capture.errorReader = Task.Run(() => { try { var buffer = new char[512]; int count; while ((count = recorder.StandardError.Read(buffer, 0, buffer.Length)) > 0) { if (capture.error.Length < 1024) capture.error += new string(buffer, 0, Math.Min(count, 1024 - capture.error.Length)); } } catch (IOException) { } catch (ObjectDisposedException) { } });
                if (storage != null) storage.Log("FPS capture started for " + gameName + "; application presentation intervals, local aggregate only.");
                return capture;
            }
            catch { capture.Dispose(); throw; }
        }
        public void SetBoosted(bool value) { if (value != boosted) mixedBoost = true; }
        public void ResetMeasurements() { parser.ResetMeasurements(); }
        public void EnsureStarted()
        {
            lock (completionGate)
            {
            if (process != null && process.WaitForExit(500))
            {
                var run = Complete();
                throw new InvalidOperationException(run.FailureReason ?? "The FPS recorder stopped before recording started.");
            }
            }
        }
        public PerformanceRun Complete()
        { lock (completionGate) return CompleteCore(); }
        private PerformanceRun CompleteCore()
        {
            if (complete) return completedRun;
            complete = true;
            bool ended = process == null;
            try
            {
                if (process != null && !(ended = process.WaitForExit(1200)))
                {
                    // Stop only our unique ETW session. Never stop another PresentMon capture.
                    using (var stop = Process.Start(Hidden(executable, "--session_name " + sessionName + " --terminate_existing_session --no_console_stats --no_csv")))
                        if (stop != null && !stop.WaitForExit(1500)) { stop.Kill(); stop.WaitForExit(500); }
                    ended = process.WaitForExit(1500);
                    if (!ended) { process.Kill(); ended = process.WaitForExit(500); }
                }
                bool outputFinished = outputReader == null || outputReader.Wait(1500);
                if (errorReader != null) errorReader.Wait(500);
                completedRun = outputFinished ? parser.Result() : new PerformanceRun { FailureReason = "PresentMon output did not finish; no comparison is available." };
                if (outputFailed) completedRun.FailureReason = "PresentMon output was interrupted; no comparison is available.";
                if (process != null && ended && process.ExitCode != 0) completedRun.FailureReason = "FPS capture unavailable (exit " + process.ExitCode + "). " + (String.IsNullOrWhiteSpace(error) ? "Use the app's Administrator button if Windows tracing access is denied." : error.Trim());
            }
            catch (Exception exception)
            {
                completedRun = new PerformanceRun { FailureReason = "FPS capture unavailable: " + exception.GetBaseException().Message };
            }
            finally
            {
                if (process != null)
                {
                    try { if (!process.HasExited) { process.Kill(); ended = process.WaitForExit(500); } } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
                    process.Dispose(); process = null;
                }
            }
            completedRun.GameKey = gameKey; completedRun.GameName = gameName; completedRun.StartedUtc = startedUtc; completedRun.Boosted = boosted; completedRun.MixedBoost = mixedBoost;
            if (!ended) completedRun.FailureReason = "FPS capture did not finish cleanly; no comparison is available.";
            return completedRun;
        }
        public void Dispose() { Complete(); }
        private static ProcessStartInfo Hidden(string path, string arguments)
        { return new ProcessStartInfo(path, arguments) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Path.GetDirectoryName(path) }; }
    }
}
