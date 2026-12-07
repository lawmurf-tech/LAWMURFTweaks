using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace LawmurfTweaks
{
    public sealed class RecordedTweakState
    {
        public DateTime TimeUtc { get; set; }
        public bool TweaksOn { get; set; }
        public bool Transition { get; set; }
        public string Mode { get; set; }
        public List<string> SelectedControls { get; set; }
        public List<string> AppliedActions { get; set; }
    }
    public sealed class ResourceSummary
    {
        public int CpuSamples { get; set; }
        public int RamSamples { get; set; }
        public int GpuSamples { get; set; }
        public double CpuSeconds { get; set; }
        public double RamSeconds { get; set; }
        public double GpuSeconds { get; set; }
        public double AverageCpuPercent { get; set; }
        public double AverageRamMb { get; set; }
        public double AverageGpuPercent { get; set; }
        public string MachineKey { get; set; }
        public string GpuSource { get; set; }
    }
    public sealed class ResourceAccumulator
    {
        private double cpuSum, ramSum, gpuSum;
        private readonly ResourceSummary result = new ResourceSummary();
        public void Add(double seconds, double? cpu, double? ramMb, double? gpu)
        {
            if (!Finite(seconds) || seconds <= 0) return;
            if (Valid(cpu, 100)) { result.CpuSamples++; result.CpuSeconds += seconds; cpuSum += cpu.Value * seconds; }
            if (Valid(ramMb, Double.MaxValue)) { result.RamSamples++; result.RamSeconds += seconds; ramSum += ramMb.Value * seconds; }
            if (Valid(gpu, 100)) { result.GpuSamples++; result.GpuSeconds += seconds; gpuSum += gpu.Value * seconds; }
        }
        public ResourceSummary Result(string machineKey = null, string gpuSource = null)
        {
            return new ResourceSummary { CpuSamples = result.CpuSamples, RamSamples = result.RamSamples, GpuSamples = result.GpuSamples,
                CpuSeconds = result.CpuSeconds, RamSeconds = result.RamSeconds, GpuSeconds = result.GpuSeconds,
                AverageCpuPercent = result.CpuSeconds > 0 ? cpuSum / result.CpuSeconds : 0,
                AverageRamMb = result.RamSeconds > 0 ? ramSum / result.RamSeconds : 0,
                AverageGpuPercent = result.GpuSeconds > 0 ? gpuSum / result.GpuSeconds : 0, MachineKey = machineKey, GpuSource = gpuSource };
        }
        private static bool Finite(double value) { return !Double.IsNaN(value) && !Double.IsInfinity(value); }
        private static bool Valid(double? value, double max) { return value.HasValue && Finite(value.Value) && value.Value >= 0 && value.Value <= max; }
    }
    public sealed class GpuCounterValue
    { public string Instance { get; set; } public double Percent { get; set; } }
    public sealed class WindowsGpuUsage : IDisposable
    {
        [StructLayout(LayoutKind.Explicit, Size = 16)] private struct CounterValue
        { [FieldOffset(0)] public uint Status; [FieldOffset(8)] public double Value; }
        [StructLayout(LayoutKind.Sequential)] private struct CounterItem
        { public IntPtr Name; public CounterValue Value; }
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQuery(string source, UIntPtr user, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounter(IntPtr query, string path, UIntPtr user, out IntPtr counter);
        [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint size, out uint count, IntPtr buffer);
        [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(IntPtr query);
        private IntPtr query, counter;
        private string sourceKey;
        private bool adaptersChanged;
        public string SourceKey { get { return adaptersChanged ? null : sourceKey; } }
        public WindowsGpuUsage()
        {
            if (PdhOpenQuery(null, UIntPtr.Zero, out query) != 0) { query = IntPtr.Zero; return; }
            if (PdhAddEnglishCounter(query, @"\GPU Engine(*)\Utilization Percentage", UIntPtr.Zero, out counter) != 0) { Dispose(); return; }
            PdhCollectQueryData(query);
        }
        public double? Read()
        {
            if (query == IntPtr.Zero || PdhCollectQueryData(query) != 0) return null;
            uint bytes = 0, count;
            uint status = PdhGetFormattedCounterArray(counter, 0x200, ref bytes, out count, IntPtr.Zero);
            if (status != 0x800007D2 || bytes == 0 || bytes > 8 * 1024 * 1024) return null;
            IntPtr buffer = Marshal.AllocHGlobal((int)bytes);
            try
            {
                if (PdhGetFormattedCounterArray(counter, 0x200, ref bytes, out count, buffer) != 0) return null;
                int stride = Marshal.SizeOf(typeof(CounterItem));
                if ((ulong)count * (uint)stride > bytes) return null;
                var values = new List<GpuCounterValue>();
                for (int i = 0; i < count; i++)
                {
                    var item = (CounterItem)Marshal.PtrToStructure(IntPtr.Add(buffer, i * stride), typeof(CounterItem));
                    if (item.Value.Status <= 1) values.Add(new GpuCounterValue { Instance = Marshal.PtrToStringUni(item.Name), Percent = item.Value.Value });
                }
                var adapters = values.Where(v => !String.IsNullOrEmpty(v.Instance)).Select(v => {
                    int start = v.Instance.IndexOf("luid_", StringComparison.OrdinalIgnoreCase), end = v.Instance.IndexOf("_eng_", StringComparison.OrdinalIgnoreCase);
                    return start >= 0 && end > start ? v.Instance.Substring(start, end - start) : null;
                }).Where(v => v != null).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(v => v, StringComparer.OrdinalIgnoreCase).ToArray();
                if (adapters.Length > 0)
                {
                    string currentKey = "Windows GPU Engine / busiest physical engine|" + String.Join(";", adapters);
                    if (sourceKey == null) sourceKey = currentKey; else if (!String.Equals(sourceKey, currentKey, StringComparison.OrdinalIgnoreCase)) adaptersChanged = true;
                }
                return Aggregate(values);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        public static double? Aggregate(IEnumerable<GpuCounterValue> values)
        {
            var engines = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var value in values)
            {
                int start = value.Instance == null ? -1 : value.Instance.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
                if (start < 0 || Double.IsNaN(value.Percent) || Double.IsInfinity(value.Percent) || value.Percent < 0) continue;
                string engine = value.Instance.Substring(start); double total;
                engines.TryGetValue(engine, out total); engines[engine] = total + value.Percent;
            }
            return engines.Count == 0 ? (double?)null : Math.Min(100, engines.Values.Max());
        }
        public void Dispose() { if (query != IntPtr.Zero) { PdhCloseQuery(query); query = IntPtr.Zero; } }
    }
    public sealed class RecordingResources : IDisposable
    {
        private readonly object gate = new object();
        private readonly Telemetry telemetry = new Telemetry();
        private readonly WindowsGpuUsage gpu = new WindowsGpuUsage();
        private readonly ResourceAccumulator accumulator = new ResourceAccumulator();
        private readonly Stopwatch elapsed = Stopwatch.StartNew();
        private readonly Timer timer;
        private IntPtr targetHandle;
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(IntPtr process, out long created, out long exited, out long kernel, out long user);
        [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        private double lastSeconds;
        private bool stopped;
        private readonly string machineKey;
        public double DurationSeconds
        {
            get
            {
                lock (gate)
                {
                    if (!stopped && TargetExited()) Stop();
                    return elapsed.Elapsed.TotalSeconds;
                }
            }
        }
        public DateTime? EndedUtc { get; private set; }
        public RecordingResources(int pid = 0, long startTicks = 0)
        {
            try
            {
                var hardware = telemetry.Read();
                machineKey = Environment.MachineName + "|" + Environment.ProcessorCount + "|" + (Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? "") + "|" + Math.Round(hardware.TotalMemoryMb).ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (pid > 0)
                {
                    // Query/synchronise rights only: recording does not need permission to modify the game.
                    targetHandle = OpenProcess(0x00100000 | 0x1000, false, pid);
                    long created, exited, kernel, user;
                    if (targetHandle == IntPtr.Zero || !GetProcessTimes(targetHandle, out created, out exited, out kernel, out user)
                        || DateTime.FromFileTimeUtc(created).Ticks != startTicks || WaitForSingleObject(targetHandle, 0) != 258)
                        throw new InvalidOperationException("The game ended or its recording identity could not be verified.");
                }
                timer = new Timer(s => Sample(), null, 1000, 1000);
            }
            catch { if (targetHandle != IntPtr.Zero) CloseHandle(targetHandle); gpu.Dispose(); throw; }
        }
        private void Sample()
        {
            lock (gate)
            {
                if (stopped) return;
                try
                {
                    if (TargetExited()) { Stop(); return; }
                    double now = elapsed.Elapsed.TotalSeconds, duration = now - lastSeconds; lastSeconds = now;
                    var reading = telemetry.Read();
                    accumulator.Add(duration, reading.CpuValid ? (double?)reading.Cpu : null, reading.RamValid ? (double?)reading.UsedMemoryMb : null, gpu.Read());
                }
                catch (Exception error) { if (!(error is InvalidOperationException || error is System.ComponentModel.Win32Exception || error is System.Security.SecurityException)) throw; }
            }
        }
        private bool TargetExited()
        { return targetHandle != IntPtr.Zero && WaitForSingleObject(targetHandle, 0) != 258; }

        public ResourceSummary Complete()
        {
            lock (gate)
            {
                Stop();
                return accumulator.Result(machineKey, gpu.SourceKey);
            }
        }
        private void Stop()
        {
            if (stopped) return;
            stopped = true; elapsed.Stop(); EndedUtc = DateTime.UtcNow; timer.Dispose(); gpu.Dispose();
            if (targetHandle != IntPtr.Zero) { CloseHandle(targetHandle); targetHandle = IntPtr.Zero; }
        }
        public void Dispose() { Complete(); }
    }
}
