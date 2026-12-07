using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace LawmurfTweaks
{
    // Only this recorder worker is elevated. It never applies booster settings.
    public sealed class ElevatedFrameRecorder : IFrameRecorder
    {
        private readonly NamedPipeServerStream pipe;
        private Process worker;
        private StreamReader reader;
        private StreamWriter writer;
        private volatile bool mixed;
        private bool complete;
        private int closed;
        private readonly object completionGate = new object();
        private PerformanceRun result;
        private readonly bool boosted;
        private ElevatedFrameRecorder(NamedPipeServerStream connection, bool isBoosted) { pipe = connection; boosted = isBoosted; }
        public static IFrameRecorder Start(string gameKey, string gameName, string applicationName, int pid, long ticks, bool boosted)
        { return Start(applicationName, pid, ticks, boosted, Process.Start); }
        // The launcher is replaceable so checks can simulate a declined UAC prompt.
        internal static IFrameRecorder Start(string applicationName, int pid, long ticks, bool boosted, Func<ProcessStartInfo, Process> launch)
        {
            string name = "Lawmurf-Record-" + Guid.NewGuid().ToString("N"), token = Guid.NewGuid().ToString("N");
            var security = new PipeSecurity();
            using (var user = WindowsIdentity.GetCurrent()) security.AddAccessRule(new PipeAccessRule(user.User, PipeAccessRights.FullControl, AccessControlType.Allow));
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
            var connection = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096, security);
            var capture = new ElevatedFrameRecorder(connection, boosted);
            Task connected = null;
            try
            {
                string owner;
                using (var current = Process.GetCurrentProcess()) owner = current.Id.ToString(CultureInfo.InvariantCulture) + " " + current.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture);
                string args = "--recording-worker " + AppRuntime.QuoteArgument(name) + " " + token + " " + pid.ToString(CultureInfo.InvariantCulture) + " " + ticks.ToString(CultureInfo.InvariantCulture) + " " + AppRuntime.QuoteArgument(applicationName) + " " + owner;
                capture.worker = launch(new ProcessStartInfo(typeof(ElevatedFrameRecorder).Assembly.Location, args) { UseShellExecute = true, Verb = WindowsTweaks.IsAdministrator ? "" : "runas", WindowStyle = ProcessWindowStyle.Hidden });
                if (capture.worker == null) throw new InvalidOperationException("The Windows recording permission helper did not start.");
                // Create the pipe before launch, but queue the wait only after elevation is accepted.
                connected = connection.WaitForConnectionAsync();
                var timeout = Stopwatch.StartNew();
                while (!connected.Wait(200))
                {
                    bool exited = false;
                    try { exited = capture.worker.HasExited; } catch (System.ComponentModel.Win32Exception) { }
                    if (exited) throw new IOException("The recording permission helper stopped before connecting.");
                    if (timeout.Elapsed.TotalSeconds >= 30) throw new TimeoutException("The recording permission helper did not connect. Try Start recording again.");
                }
                capture.reader = new StreamReader(connection, Encoding.UTF8, false, 4096, true);
                capture.writer = new StreamWriter(connection, new UTF8Encoding(false), 4096, true) { AutoFlush = true };
                var input = capture.reader;
                var readyTask = Task.Run(() => new[] { ReadProtocolLine(input), ReadProtocolLine(input) });
                if (!readyTask.Wait(15000)) throw new TimeoutException("The FPS recorder did not become ready.");
                string[] ready = readyTask.Result;
                if (ready[0] != token) throw new InvalidDataException("Recording helper identity mismatch.");
                if (ready[1] != "READY") throw new InvalidOperationException(ready[1] != null && ready[1].StartsWith("ERROR:", StringComparison.Ordinal) ? ready[1].Substring(6) : "The FPS recorder could not start.");
                return capture;
            }
            catch
            {
                capture.Close(); // Cancels a pending connection; the task owns its completion.
                if (connected != null)
                    connected.ContinueWith(task => { var observed = task.Exception; }, CancellationToken.None,
                        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                throw;
            }
        }
        public void SetBoosted(bool value) { if (value != boosted) mixed = true; }
        public PerformanceRun Complete()
        { lock (completionGate) return CompleteCore(); }
        private PerformanceRun CompleteCore()
        {
            if (complete) return result;
            complete = true;
            try
            {
                try { writer.WriteLine("STOP"); } catch (IOException) { }
                var input = reader;
                var response = Task.Run(() => ReadProtocolLine(input));
                if (!response.Wait(15000) || response.Result == null) throw new IOException("The recording helper did not return a complete measurement.");
                if (!response.Result.StartsWith("RESULT:", StringComparison.Ordinal)) throw new IOException(response.Result.StartsWith("ERROR:", StringComparison.Ordinal) ? response.Result.Substring(6) : "The recording helper returned an unsupported response.");
                result = new JavaScriptSerializer().Deserialize<PerformanceRun>(response.Result.Substring(7));
                if (result == null) throw new InvalidDataException("The recording helper returned an empty result.");
            }
            catch (Exception error) { result = new PerformanceRun { FailureReason = "FPS recording unavailable: " + error.GetBaseException().Message }; }
            finally { Close(); }
            result.Boosted = boosted; result.MixedBoost |= mixed; return result;
        }
        private void Close()
        {
            if (Interlocked.Exchange(ref closed, 1) != 0) return;
            pipe.Dispose(); // EOF asks the worker to stop its own unique recorder session.
            if (reader != null) { try { reader.Dispose(); } catch (IOException) { } }
            if (writer != null) { try { writer.Dispose(); } catch (IOException) { } catch (ObjectDisposedException) { } }
            if (worker != null) { worker.Dispose(); worker = null; }
        }
        public void Dispose() { Complete(); }
        private static string ReadProtocolLine(StreamReader input)
        { try { return input == null ? null : input.ReadLine(); } catch (IOException) { return null; } catch (ObjectDisposedException) { return null; } }
        public static int RunWorker(string[] args)
        {
            if (args == null || args.Length != 8 || args[0] != "--recording-worker" || !ValidPipeName(args[1])) return 2;
            Guid token; int pid, ownerPid; long ticks, ownerTicks;
            if (!Guid.TryParseExact(args[2], "N", out token) || !Int32.TryParse(args[3], out pid) || pid <= 0 || !Int64.TryParse(args[4], out ticks) || ticks <= 0
                || !Int32.TryParse(args[6], out ownerPid) || !Int64.TryParse(args[7], out ownerTicks) || ownerPid <= 0 || ownerTicks <= 0 || Path.GetFileName(args[5]) != args[5]) return 2;
            try
            {
                using (var owner = new ProcessLifetime(ownerPid, ownerTicks))
                using (var client = new NamedPipeClientStream(".", args[1], PipeDirection.InOut, PipeOptions.Asynchronous))
                {
                    client.Connect(15000);
                    using (var output = new StreamWriter(client, new UTF8Encoding(false), 4096, true) { AutoFlush = true })
                    using (var input = new StreamReader(client, Encoding.UTF8, false, 4096, true))
                    {
                        output.WriteLine(args[2]);
                        PresentMonCapture capture = null;
                        try
                        {
                            using (var game = new ProcessLifetime(pid, ticks))
                            {
                            capture = PresentMonCapture.Start(BundledRecorder.Resolve(), null, "", "", args[5], pid, false, ticks);
                            capture.EnsureStarted(); capture.ResetMeasurements(); output.WriteLine("READY");
                            var control = Task.Run(() => { try { return input.ReadLine(); } catch (IOException) { return null; } catch (ObjectDisposedException) { return null; } });
                            while (!control.Wait(250)) { if (owner.HasExited || game.HasExited) break; }
                            var run = capture.Complete();
                            output.WriteLine("RESULT:" + new JavaScriptSerializer().Serialize(run));
                            }
                        }
                        catch (Exception error) { try { output.WriteLine("ERROR:" + error.GetBaseException().Message.Replace('\r', ' ').Replace('\n', ' ')); } catch (IOException) { } }
                        finally { if (capture != null) capture.Dispose(); }
                    }
                }
                return 0;
            }
            catch { return 1; }
        }
        private static bool ValidPipeName(string name)
        { Guid id; return name != null && name.StartsWith("Lawmurf-Record-", StringComparison.Ordinal) && Guid.TryParseExact(name.Substring(15), "N", out id); }
        private sealed class ProcessLifetime : IDisposable
        {
            private IntPtr handle;
            [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
            [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(IntPtr process, out long created, out long exited, out long kernel, out long user);
            [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr process, uint milliseconds);
            [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr process);
            public ProcessLifetime(int pid, long ticks)
            {
                if (pid <= 0 || ticks <= 0) throw new ArgumentOutOfRangeException("pid");
                try
                {
                    handle = OpenProcess(0x00100000u | 0x1000u, false, pid);
                    long created, exited, kernel, user;
                    if (handle == IntPtr.Zero || !GetProcessTimes(handle, out created, out exited, out kernel, out user)
                        || DateTime.FromFileTimeUtc(created).Ticks != ticks || HasExited) throw new InvalidOperationException("The game or recording owner ended before recording could start.");
                }
                catch { Dispose(); throw; }
            }
            public bool HasExited { get { return handle == IntPtr.Zero || WaitForSingleObject(handle, 0) != 258; } }
            public void Dispose() { if (handle != IntPtr.Zero) { CloseHandle(handle); handle = IntPtr.Zero; } }
        }
    }
}
