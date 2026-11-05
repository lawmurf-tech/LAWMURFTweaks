using System;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;

namespace LawmurfTweaks
{
    public interface IRamPressureSource
    { bool IsHighPressure(); }

    public sealed class WindowsRamPressureSource : IRamPressureSource
    {
        public const int PressureThresholdPercent = 80;
        [StructLayout(LayoutKind.Sequential)] private class MemoryStatus
        {
            public uint Length = (uint)Marshal.SizeOf(typeof(MemoryStatus));
            public uint Load;
            public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
        }
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatus memory);
        public bool IsHighPressure()
        {
            var memory = new MemoryStatus();
            if (!GlobalMemoryStatusEx(memory)) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (memory.TotalPhysical == 0) throw new InvalidOperationException("Physical memory information is unavailable.");
            return (memory.TotalPhysical - memory.AvailablePhysical) / (double)memory.TotalPhysical * 100 >= PressureThresholdPercent;
        }
    }

    public sealed class RamOptimizationResult
    {
        public bool Requested { get; set; }
        public bool Automatic { get; set; }
        public bool PressureHigh { get; set; }
        public int TrimmedProcesses { get; set; }
        public int SkippedProcesses { get; set; }
        public int MeasuredProcesses { get; set; }
        public long WorkingSetReductionBytes { get; set; }
        public double ReductionMb { get { return WorkingSetReductionBytes / 1048576.0; } }
        public string Message { get; set; }

        internal void Record(TweakChange change)
        {
            if (change == null || change.NoChange || !change.ApplyCompleted) { SkippedProcesses++; return; }
            TrimmedProcesses++;
            long before, after;
            if (!Int64.TryParse(change.Original, NumberStyles.Integer, CultureInfo.InvariantCulture, out before)
                || !Int64.TryParse(change.Applied, NumberStyles.Integer, CultureInfo.InvariantCulture, out after) || before < 0 || after < 0) return;
            MeasuredProcesses++;
            WorkingSetReductionBytes += Math.Max(0, before - after);
        }

        internal void Complete()
        {
            if (!Requested) { Message = "RAM trimming is off for this session."; return; }
            if (!String.IsNullOrEmpty(Message)) return;
            if (TrimmedProcesses == 0) { Message = "RAM optimisation checked: no eligible selected background apps were trimmed."; return; }
            Message = "RAM optimisation: " + TrimmedProcesses + " background process(es) trimmed";
            Message += MeasuredProcesses > 0 ? "; " + ReductionMb.ToString("0.00", CultureInfo.CurrentCulture) + " MB observed working-set reduction" : "; memory measurement unavailable";
            if (MeasuredProcesses > 0 && MeasuredProcesses < TrimmedProcesses) Message += " in " + MeasuredProcesses + " measured process(es)";
            Message += ". Pages reload when apps resume; this is not an FPS measurement.";
        }
    }
}
