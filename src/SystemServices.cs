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
    public interface IPowerSchemeNames
    {
        string GetPowerSchemeName(string guid);
    }

    public sealed class WindowsSystem : IBoostSystem, IPowerSchemeNames
    {
        public const string PerformanceScheme = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        public const string UltimateScheme = "e9a42b02-d5df-448d-aa00-03f14749eb61";
        public const string BalancedScheme = "381b4222-f694-41f0-9685-ff5bb260df2e";
        public static bool IsHighPerformancePlan(string guid, IPowerSchemeNames names)
        {
            if (String.Equals(guid, PerformanceScheme, StringComparison.OrdinalIgnoreCase) ||
                String.Equals(guid, UltimateScheme, StringComparison.OrdinalIgnoreCase)) return true;
            string name = names == null ? null : names.GetPowerSchemeName(guid);
            return String.Equals(name, "Ultimate Performance", StringComparison.OrdinalIgnoreCase)
                || String.Equals(name, "High performance", StringComparison.OrdinalIgnoreCase);
        }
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
        [DllImport("powrprof.dll", ExactSpelling = true)] private static extern uint PowerReadFriendlyName(IntPtr root, ref Guid scheme, IntPtr subgroup, IntPtr setting, byte[] buffer, ref uint size);
        public string GetPowerSchemeName(string guid)
        {
            Guid scheme;
            if (!Guid.TryParse(guid, out scheme)) return null;
            uint size = 0;
            uint status = PowerReadFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, null, ref size);
            if ((status != 0 && status != 234 && status != 122) || size == 0 || size > 4096) return null;
            var buffer = new byte[size];
            if (PowerReadFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, buffer, ref size) != 0) return null;
            return System.Text.Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0');
        }
        public static string PowerName(string guid)
        {
            switch ((guid ?? "").ToLowerInvariant())
            {
                case PerformanceScheme: return "High performance";
                case UltimateScheme: return "Ultimate Performance";
                case BalancedScheme: return "Balanced";
                case "a1841308-3541-4fab-bc81-f71556f20b4a": return "Power saver";
                default: return "Custom plan";
            }
        }
        public static void KeepSystemAwake(bool active)
        { if (SetThreadExecutionState(active ? 0x80000001u : 0x80000000u) == 0) throw new Win32Exception(); }
        public PriorityChange Inspect(int pid, int target)
        { return Inspect(new GameProcessSnapshot { Pid = pid }, target); }

        internal PriorityChange Inspect(GameProcessSnapshot game, int target)
        {
            int pid = game.Pid;
            if (!GameProcessTweaks.IsTarget(pid, true)) throw new InvalidOperationException(GameDetector.ProcessChanged);
            using (var handle = OpenProcess(0x1000, false, pid))
            {
                if (handle.IsInvalid)
                {
                    int error = Marshal.GetLastWin32Error();
                    if (GameProcessTweaks.IsGone(error)) throw new InvalidOperationException(GameDetector.ProcessChanged);
                    throw new Win32Exception(error);
                }
                string path = GameDetector.ReadImagePath(handle.DangerousGetHandle());
                long ticks = ProcessStartTicks(handle);
                if (game.StartTicks > 0 && !GameDetector.MatchesProcess(game.StartTicks, game.Executable, ticks, path))
                    throw new InvalidOperationException(GameDetector.ProcessChanged);
                string name = Path.GetFileNameWithoutExtension(path);
                RequireGameProcess(name, path);
                return new PriorityChange { Pid = pid, Name = name, Executable = path, StartTicks = ticks,
                    Original = ReadPriority(handle), Applied = target };
            }
        }
        public bool IsSameProcess(PriorityChange c)
        {
            try { using (Process p = Process.GetProcessById(c.Pid)) return !p.HasExited && p.StartTime.ToUniversalTime().Ticks == c.StartTicks; }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
        }
        public int GetPriority(int pid) { using (Process p = Process.GetProcessById(pid)) return (int)p.PriorityClass; }
        public void SetPriority(int pid, int value) { using (Process p = Process.GetProcessById(pid)) p.PriorityClass = (ProcessPriorityClass)value; }

        [DllImport("kernel32.dll", SetLastError = true)] private static extern Microsoft.Win32.SafeHandles.SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetProcessTimes(Microsoft.Win32.SafeHandles.SafeProcessHandle handle, out long created, out long exited, out long kernel, out long user);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern uint GetPriorityClass(Microsoft.Win32.SafeHandles.SafeProcessHandle handle);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetPriorityClass(Microsoft.Win32.SafeHandles.SafeProcessHandle handle, uint priority);

        private static long ProcessStartTicks(Microsoft.Win32.SafeHandles.SafeProcessHandle handle)
        {
            long created, exited, kernel, user;
            if (!GetProcessTimes(handle, out created, out exited, out kernel, out user)) throw new Win32Exception();
            return DateTime.FromFileTimeUtc(created).Ticks;
        }

        private static int ReadPriority(Microsoft.Win32.SafeHandles.SafeProcessHandle handle)
        {
            uint priority = GetPriorityClass(handle);
            if (priority == 0) throw new Win32Exception();
            return (int)priority;
        }

        internal bool TryChangeGamePriority(PriorityChange change, int expected, int value, out bool processChanged)
        {
            processChanged = false;
            // Keep one handle from identity validation through the write. A reused PID
            // could otherwise refer to an unrelated executable between those operations.
            using (var handle = OpenProcess(0x1000 | 0x0200, false, change.Pid))
            {
                if (handle.IsInvalid)
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == 87 || error == 1168) { processChanged = true; return false; }
                    throw new Win32Exception(error);
                }
                string path = change.Executable == null ? null : GameDetector.ReadImagePath(handle.DangerousGetHandle());
                processChanged = !GameDetector.MatchesProcess(change.StartTicks, change.Executable, ProcessStartTicks(handle), path);
                if (processChanged || ReadPriority(handle) != expected) return false;
                if (!SetPriorityClass(handle, (uint)value)) throw new Win32Exception();
                return true;
            }
        }
        private static readonly HashSet<string> Protected = new HashSet<string>(new[] {
            "system", "idle", "registry", "smss", "csrss", "wininit", "services", "lsass", "svchost", "winlogon", "dwm", "explorer", "sihost", "taskhostw", "fontdrvhost", "audiodg", "spoolsv", "searchindexer", "searchhost", "startmenuexperiencehost", "shellexperiencehost", "securityhealthservice", "securityhealthsystray", "msmpeng", "nissrv", "mssense", "antimalwareservice", "memory compression", "conhost", "ctfmon", "runtimebroker", "applicationframehost", "dllhost", "wudfhost", "wmiprvse", "wmiapsrv", "codex", "chatgpt", "lawmurftweaks", "powershell", "pwsh", "cmd", "windowsterminal", "msbuild", "csc", "steam", "steamwebhelper", "steamservice", "epicgameslauncher", "epicwebhelper", "riotclientservices", "battle.net", "agent", "easyanticheat", "easyanticheat_eos", "beservice", "vgc", "vanguard", "nvcontainer", "nvdisplay.container", "nvidia app", "nvidia share", "nvidia overlay", "nvsphelper64", "nvbackend", "nvcplui", "radeonsoftware", "amdrsserv", "atiesrxx", "atieclxx", "obs64", "obs32", "gamebar", "gamebarftserver" }, StringComparer.OrdinalIgnoreCase);
        public static bool IsProtectedName(string name) { return String.IsNullOrEmpty(name) || Protected.Contains(name); }
        public const string ProtectedGameMessage = "Protected Windows or system program; left unchanged.";
        // Games are matched by executable path, so a tracked cmd.exe or other Windows
        // program would otherwise match every copy started by unrelated apps.
        public static bool IsProtectedGameProcess(string name, string path)
        {
            if (IsProtectedName(name)) return true;
            if (String.IsNullOrEmpty(path)) return false;
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
            return Path.GetFullPath(path).StartsWith(windows, StringComparison.OrdinalIgnoreCase);
        }
        internal static void RequireGameProcess(string name, string path)
        {
            if (String.IsNullOrWhiteSpace(path)) throw new InvalidOperationException("The game executable path could not be verified.");
            if (IsProtectedGameProcess(name, path)) throw new InvalidOperationException(ProtectedGameMessage);
        }
        public static bool CanManage(Process p)
        { return CanManage(p, false); }
        public static bool CanManage(Process p, bool allowWindowless)
        {
            try
            {
                if (p.Id == Process.GetCurrentProcess().Id || p.SessionId != Process.GetCurrentProcess().SessionId || (!allowWindowless && p.MainWindowHandle == IntPtr.Zero) || Protected.Contains(p.ProcessName)) return false;
                if (IsProtectedGameProcess(p.ProcessName, p.MainModule.FileName)) return false;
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
