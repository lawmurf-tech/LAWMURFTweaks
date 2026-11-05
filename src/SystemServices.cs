using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace LawmurfTweaks
{
    public interface IBoostSystem
    {
        string GetPowerScheme();
        void SetPowerScheme(string guid);
        PriorityChange Inspect(int pid, int priority);
        bool IsSameProcess(PriorityChange change);
        int GetPriority(int pid);
        void SetPriority(int pid, int priority);
    }
    public sealed class WindowsSystem : IBoostSystem
    {
        public const string PerformanceScheme = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(IntPtr key, out IntPtr scheme);
        [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(IntPtr key, ref Guid scheme);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
        [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint flags);
        public string GetPowerScheme()
        {
            IntPtr p; uint result = PowerGetActiveScheme(IntPtr.Zero, out p);
            if (result != 0) throw new Win32Exception((int)result);
            try { return ((Guid)Marshal.PtrToStructure(p, typeof(Guid))).ToString(); }
            finally { LocalFree(p); }
        }
        public void SetPowerScheme(string value)
        { Guid guid = Guid.Parse(value); uint result = PowerSetActiveScheme(IntPtr.Zero, ref guid); if (result != 0) throw new Win32Exception((int)result); }
        public static string PowerName(string guid)
        {
            switch ((guid ?? "").ToLowerInvariant())
            {
                case PerformanceScheme: return "High performance";
                case "381b4222-f694-41f0-9685-ff5bb260df2e": return "Balanced";
                case "a1841308-3541-4fab-bc81-f71556f20b4a": return "Power saver";
                default: return "Custom plan";
            }
        }
        public static void KeepSystemAwake(bool active)
        { if (SetThreadExecutionState(active ? 0x80000001u : 0x80000000u) == 0) throw new Win32Exception(); }
        public PriorityChange Inspect(int pid, int target)
        {
            using (Process p = Process.GetProcessById(pid))
                return new PriorityChange { Pid = pid, Name = p.ProcessName, StartTicks = p.StartTime.ToUniversalTime().Ticks, Original = (int)p.PriorityClass, Applied = target };
        }
        public bool IsSameProcess(PriorityChange c)
        {
            try { using (Process p = Process.GetProcessById(c.Pid)) return !p.HasExited && p.StartTime.ToUniversalTime().Ticks == c.StartTicks; }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
        }
        public int GetPriority(int pid) { using (Process p = Process.GetProcessById(pid)) return (int)p.PriorityClass; }
        public void SetPriority(int pid, int value) { using (Process p = Process.GetProcessById(pid)) p.PriorityClass = (ProcessPriorityClass)value; }
        private static readonly HashSet<string> Protected = new HashSet<string>(new[] {
            "system", "idle", "registry", "smss", "csrss", "wininit", "services", "lsass", "svchost", "winlogon", "dwm", "explorer", "sihost", "taskhostw", "fontdrvhost", "audiodg", "spoolsv", "searchindexer", "searchhost", "startmenuexperiencehost", "shellexperiencehost", "securityhealthservice", "securityhealthsystray", "msmpeng", "nissrv", "mssense", "antimalwareservice", "memory compression", "conhost", "ctfmon", "runtimebroker", "applicationframehost", "dllhost", "wudfhost", "wmiprvse", "wmiapsrv", "codex", "chatgpt", "lawmurftweaks", "powershell", "pwsh", "cmd", "windowsterminal", "msbuild", "csc", "steam", "steamwebhelper", "steamservice", "epicgameslauncher", "epicwebhelper", "riotclientservices", "battle.net", "agent", "easyanticheat", "easyanticheat_eos", "beservice", "vgc", "vanguard", "nvcontainer", "nvdisplay.container", "nvidia app", "nvidia share", "nvidia overlay", "nvsphelper64", "nvbackend", "nvcplui", "radeonsoftware", "amdrsserv", "atiesrxx", "atieclxx", "obs64", "obs32", "gamebar", "gamebarftserver" }, StringComparer.OrdinalIgnoreCase);
        public static bool IsProtectedName(string name) { return String.IsNullOrEmpty(name) || Protected.Contains(name); }
        public static bool CanManage(Process p)
        { return CanManage(p, false); }
        public static bool CanManage(Process p, bool allowWindowless)
        {
            try
            {
                if (p.Id == Process.GetCurrentProcess().Id || p.SessionId != Process.GetCurrentProcess().SessionId || (!allowWindowless && p.MainWindowHandle == IntPtr.Zero) || Protected.Contains(p.ProcessName)) return false;
                string path = p.MainModule.FileName;
                string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
                if (path.StartsWith(windows, StringComparison.OrdinalIgnoreCase)) return false;
                int priority = (int)p.PriorityClass;
                return priority != (int)ProcessPriorityClass.RealTime && priority != (int)ProcessPriorityClass.High;
            }
            catch { return false; }
        }
        public static List<AppProcess> GetApps()
        {
            var list = new List<AppProcess>();
            foreach (var p in Process.GetProcesses()) using (p)
            {
                if (!CanManage(p)) continue;
                try { list.Add(new AppProcess { Name = p.ProcessName, Count = 1, MemoryMb = p.WorkingSet64 / 1048576.0 }); } catch { }
            }
            return list.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Select(g => new AppProcess { Name = g.Key, Count = g.Count(), MemoryMb = g.Sum(p => p.MemoryMb) }).OrderByDescending(p => p.MemoryMb).ToList();
        }
    }
    public sealed class Telemetry
    {
        [StructLayout(LayoutKind.Sequential)] private struct FT { public uint Low; public uint High; public ulong Value { get { return ((ulong)High << 32) | Low; } } }
        [StructLayout(LayoutKind.Sequential)] private class MemoryStatus
        {
            public uint Length = (uint)Marshal.SizeOf(typeof(MemoryStatus)); public uint Load;
            public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
        }
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetSystemTimes(out FT idle, out FT kernel, out FT user);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatus memory);
        private ulong lastIdle, lastTotal;
        public Telemetry() { Read(); }
        public Sample Read()
        {
            var s = new Sample { TimeUtc = DateTime.UtcNow };
            FT idle, kernel, user;
            if (GetSystemTimes(out idle, out kernel, out user))
            {
                ulong total = kernel.Value + user.Value;
                if (lastTotal > 0 && total > lastTotal) { s.Cpu = Math.Max(0, Math.Min(100, 100.0 * (1 - (idle.Value - lastIdle) / (double)(total - lastTotal)))); s.CpuValid = true; }
                lastIdle = idle.Value; lastTotal = total;
            }
            var memory = new MemoryStatus();
            if (GlobalMemoryStatusEx(memory))
            {
                s.TotalMemoryMb = memory.TotalPhysical / 1048576.0; s.UsedMemoryMb = (memory.TotalPhysical - memory.AvailablePhysical) / 1048576.0;
                s.MemoryPercent = s.UsedMemoryMb / s.TotalMemoryMb * 100;
                s.RamValid = s.TotalMemoryMb > 0;
            }
            return s;
        }
    }
}
