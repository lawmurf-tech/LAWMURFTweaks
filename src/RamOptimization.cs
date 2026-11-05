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
        public long MeasuredBeforeBytes { get; set; }
        public long MeasuredAfterBytes { get; set; }
        public long WorkingSetReductionBytes { get; set; }
        public double ReductionMb { get { return WorkingSetReductionBytes / 1048576.0; } }
        public double BeforeMb { get { return MeasuredBeforeBytes / 1048576.0; } }
        public double AfterMb { get { return MeasuredAfterBytes / 1048576.0; } }
        public string Message { get; set; }

        internal void Record(TweakChange change)
        {
            if (change == null || change.NoChange || !change.ApplyCompleted) { SkippedProcesses++; return; }
            TrimmedProcesses++;
            long before, after;
            if (!Int64.TryParse(change.Original, NumberStyles.Integer, CultureInfo.InvariantCulture, out before)
                || !Int64.TryParse(change.Applied, NumberStyles.Integer, CultureInfo.InvariantCulture, out after) || before < 0 || after < 0
                || before > Int64.MaxValue - MeasuredBeforeBytes || after > Int64.MaxValue - MeasuredAfterBytes) return;
            MeasuredProcesses++;
            MeasuredBeforeBytes += before; MeasuredAfterBytes += after;
            // Concurrent allocations in one measured app offset reductions in
            // another. Do not present only the decreases as net RAM reclaimed.
            WorkingSetReductionBytes = Math.Max(0, MeasuredBeforeBytes - MeasuredAfterBytes);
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

    public sealed class BoostRamNotification
    {
        public string Title { get; set; }
        public string Metric { get; set; }
        public string MetricCaption { get; set; }
        public string Detail { get; set; }

        public static BoostRamNotification From(RamOptimizationResult result, string gameName = null, string modeName = null)
        {
            var notice = new BoostRamNotification { Title = String.IsNullOrWhiteSpace(gameName) ? "Boost active" : gameName + " · boost active" };
            string context = String.IsNullOrWhiteSpace(modeName) ? "" : modeName + " mode\n";
            if (result == null || !result.Requested)
            {
                notice.Metric = "Not measured";
                notice.MetricCaption = "RAM trimming is off";
                notice.Detail = context + "Your boost is running. Enable Clean background-app RAM in this mode to request a measured RAM check.";
                return notice;
            }
            if (result.MeasuredProcesses > 0)
            {
                notice.Metric = result.ReductionMb.ToString("0.00", CultureInfo.CurrentCulture) + " MB";
                notice.MetricCaption = result.WorkingSetReductionBytes > 0 ? "Observed app RAM reduction" : "No measurable RAM reduction";
                string measured = result.MeasuredProcesses == result.TrimmedProcesses
                    ? result.MeasuredProcesses + (result.MeasuredProcesses == 1 ? " app process measured" : " app processes measured")
                    : result.MeasuredProcesses + " of " + result.TrimmedProcesses + " trimmed app processes measured";
                notice.Detail = context + "Measured app working sets: " + result.BeforeMb.ToString("0.00", CultureInfo.CurrentCulture) + " → " + result.AfterMb.ToString("0.00", CultureInfo.CurrentCulture) + " MB\n"
                    + measured + (result.SkippedProcesses > 0 ? " · " + result.SkippedProcesses + " skipped" : "") + "\nMeasured at boost start. Pages can reload while you play.";
                return notice;
            }
            notice.Metric = result.TrimmedProcesses > 0 ? "Unavailable" : "Not measured";
            notice.MetricCaption = result.TrimmedProcesses > 0 ? "RAM measurement unavailable" : "RAM optimisation skipped";
            notice.Detail = context + (String.IsNullOrWhiteSpace(result.Message) ? "No eligible selected background apps produced a RAM measurement." : result.Message);
            return notice;
        }
    }
}
