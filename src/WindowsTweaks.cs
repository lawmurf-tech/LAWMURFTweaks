using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace LawmurfTweaks
{
    public interface ITweakPlatform
    {
        TweakChange Prepare(string key, int pid, string argument);
        void Apply(TweakChange change);
        void Restore(TweakChange change);
    }
    public interface IGameInputTweaks
    {
        void SetFocus(TweakChange change, bool foregroundGame);
    }
    public sealed class WindowsTweaks : ITweakPlatform, IGameInputTweaks
    {
        private readonly Func<bool> foregroundGame;
        public WindowsTweaks(Func<bool> foregroundGame = null) { this.foregroundGame = foregroundGame; }
        public static readonly Dictionary<string, string> AllowedServices = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "WSearch", "Windows Search indexing" }, { "PcaSvc", "Program Compatibility Assistant" }, { "DiagTrack", "Connected User Experiences" },
            { "Spooler", "Print Spooler (printing unavailable)" }, { "MapsBroker", "Downloaded Maps Manager" }, { "Fax", "Fax service" }
        };
        private static readonly object AvailabilityGate = new object();
        private static HashSet<string> installedServices;
        private static DateTime availabilityChecked;
        private static bool availabilityFailed;
        public static string GetServiceAvailability(string name)
        {
            lock (AvailabilityGate)
            {
                if (installedServices == null || (DateTime.UtcNow - availabilityChecked).TotalSeconds > 30)
                {
                    installedServices = new HashSet<string>(StringComparer.OrdinalIgnoreCase); availabilityFailed = false;
                    try { foreach (var service in ServiceController.GetServices()) using (service) installedServices.Add(service.ServiceName); }
                    catch { availabilityFailed = true; }
                    availabilityChecked = DateTime.UtcNow;
                }
                return availabilityFailed ? "Unavailable" : installedServices.Contains(name) ? "Available" : "Not installed";
            }
        }
        [StructLayout(LayoutKind.Sequential)] private struct ServiceStatus
        { public uint Type, State, Accepted, ExitCode, SpecificExitCode, Checkpoint, WaitHint; }
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr OpenSCManager(string machine, string database, uint access);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr OpenService(IntPtr manager, string name, uint access);
        [DllImport("advapi32.dll", SetLastError = true)] private static extern bool ControlService(IntPtr service, uint command, out ServiceStatus status);
        [DllImport("advapi32.dll")] private static extern bool CloseServiceHandle(IntPtr service);
        [DllImport("psapi.dll", SetLastError = true)] private static extern bool EmptyWorkingSet(IntPtr process);
        [DllImport("ntdll.dll")] private static extern int NtSuspendProcess(IntPtr process);
        [DllImport("ntdll.dll")] private static extern int NtResumeProcess(IntPtr process);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool SystemParametersInfo(uint action, uint param, IntPtr value, uint flags);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
        [DllImport("powrprof.dll")] private static extern uint PowerDuplicateScheme(IntPtr root, ref Guid source, ref IntPtr target);
        [DllImport("powrprof.dll")] private static extern uint PowerDeleteScheme(IntPtr root, ref Guid scheme);
        [DllImport("powrprof.dll")] private static extern uint PowerWriteACValueIndex(IntPtr root, ref Guid scheme, ref Guid group, ref Guid setting, uint value);
        [DllImport("powrprof.dll")] private static extern uint PowerWriteFriendlyName(IntPtr root, ref Guid scheme, IntPtr subgroup, IntPtr setting, byte[] buffer, uint length);
        [DllImport("powrprof.dll")] private static extern uint PowerEnumerate(IntPtr root, IntPtr scheme, IntPtr subgroup, uint access, uint index, byte[] buffer, ref uint size);

        private static string Serialize<T>(T value) { return new JavaScriptSerializer().Serialize(value); }
        private static T Deserialize<T>(string value) { return new JavaScriptSerializer().Deserialize<T>(value); }
        private static void Check(bool ok) { if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error()); }
        private static void Check(uint result) { if (result != 0) throw new Win32Exception((int)result); }
        public static bool IsAdministrator
        { get { using (var id = System.Security.Principal.WindowsIdentity.GetCurrent()) return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator); } }
        public TweakChange Prepare(string key, int pid, string argument)
        {
            if (!new[] { "power-session", "sticky", "filter", "toggle", "mouse-acceleration", "game-qos", "service", "explorer", "suspend", "trim" }.Contains(key)) throw new InvalidOperationException("Unknown booster tweak.");
            if (key == "game-qos") return GameProcessTweaks.Prepare(pid);
            var c = new TweakChange { Key = key, Pid = pid, Argument = argument };
            if (key == "power-session") { c.Original = new WindowsSystem().GetPowerScheme(); c.Applied = argument; return c; }
            if (IsAccessibilityTweak(key))
            {
                uint[] state = ReadAccessibility(key), applied = InputTweakRules.AccessibilityShortcutValues(state);
                if (applied == null) return null;
                c.Original = Serialize(state); c.Applied = Serialize(applied); return c;
            }
            if (key == "mouse-acceleration")
            {
                int[] state = ReadMouse(), applied = InputTweakRules.MouseAccelerationValues(state);
                if (applied == null) return null;
                c.Original = Serialize(state); c.Applied = Serialize(applied); return c;
            }
            if (key == "service")
            {
                if (!AllowedServices.ContainsKey(argument) && argument != "wuauserv") throw new InvalidOperationException("This service is outside the booster allowlist.");
                if (!IsAdministrator) throw new UnauthorizedAccessException("Administrator required for service controls.");
                using (var service = new ServiceController(argument))
                {
                    if (service.Status != ServiceControllerStatus.Running) return null;
                    if (!service.CanStop || HasActiveDependants(service)) throw new InvalidOperationException("Service is busy or has running dependants; left running.");
                    if (argument == "wuauserv" && UpdateBusy()) throw new InvalidOperationException("Windows servicing or a pending restart was detected; Windows Update left running.");
                    c.Original = "Running"; c.Applied = "Stopped"; return c;
                }
            }
            if (key == "explorer")
            {
                uint shellPid; GetWindowThreadProcessId(GetShellWindow(), out shellPid); if (shellPid == 0) return null; c.Pid = (int)shellPid;
                using (var process = Process.GetProcessById(c.Pid))
                {
                    string expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                    if (!String.Equals(process.MainModule.FileName, expected, StringComparison.OrdinalIgnoreCase) || process.SessionId != Process.GetCurrentProcess().SessionId) throw new InvalidOperationException("The desktop shell could not be verified.");
                }
            }
            using (var process = Process.GetProcessById(c.Pid))
            {
                c.StartTicks = process.StartTime.ToUniversalTime().Ticks;
                if (process.Id == Process.GetCurrentProcess().Id || process.SessionId != Process.GetCurrentProcess().SessionId) throw new InvalidOperationException("Process is outside the current interactive session.");
                if (key != "explorer" && !WindowsSystem.CanManage(process, TweakCatalog.IsKnownApp(process.ProcessName))) throw new InvalidOperationException("Protected or inaccessible app; left unchanged.");
                if (key == "suspend" || key == "explorer")
                {
                    if (key == "suspend" && WindowsBackgroundProcessSource.IsForegroundFamily(process.ProcessName)) return null;
                    if (IsSuspended(process)) return null; c.Original = "Running"; c.Applied = "Suspended"; return c;
                }
                if (key == "trim")
                {
                    if (WindowsBackgroundProcessSource.IsForegroundFamily(process.ProcessName)) return null;
                    c.Original = process.WorkingSet64.ToString(System.Globalization.CultureInfo.InvariantCulture); c.Applied = "Measurement pending"; return c;
                }
            }
            throw new InvalidOperationException("Unknown booster tweak: " + key);
        }
        public void Apply(TweakChange c)
        {
            if (c.Key == "game-qos") { GameProcessTweaks.Apply(c); return; }
            if (c.Key == "power-session") { CreateSessionPlan(c); return; }
            if (IsAccessibilityTweak(c.Key) || c.Key == "mouse-acceleration") { SetFocus(c, foregroundGame == null || foregroundGame()); return; }
            if (c.Key == "service")
            {
                bool requested = false;
                try
                {
                    if (!AllowedServices.ContainsKey(c.Argument) && c.Argument != "wuauserv") throw new InvalidOperationException("Service is outside the booster allowlist.");
                    if (c.Argument == "wuauserv" && UpdateBusy()) throw new InvalidOperationException("Windows servicing started; update service left running.");
                    using (var service = new ServiceController(c.Argument))
                    {
                        service.Refresh();
                        if (service.Status != ServiceControllerStatus.Running || !service.CanStop || HasActiveDependants(service)) { c.NoChange = true; return; }
                        requested = StopOnlyThisService(c.Argument);
                        if (!requested) { c.NoChange = true; return; }
                        service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(4));
                    }
                }
                finally { if (!requested) c.NoChange = true; }
                return;
            }
            if (!SameProcess(c)) { c.NoChange = true; return; }
            using (var process = Process.GetProcessById(c.Pid))
            {
                if (process.StartTime.ToUniversalTime().Ticks != c.StartTicks || process.SessionId != Process.GetCurrentProcess().SessionId) { c.NoChange = true; return; }
                switch (c.Key)
                {
                    case "suspend":
                        if (WindowsBackgroundProcessSource.IsForegroundFamily(process.ProcessName)) { c.NoChange = true; return; }
                        int suspendStatus = NtSuspendProcess(process.Handle); if (suspendStatus < 0) throw new Win32Exception("Windows refused process suspension (NTSTATUS " + suspendStatus.ToString("X8") + ")."); break;
                    case "explorer": int status = NtSuspendProcess(process.Handle); if (status < 0) throw new Win32Exception("Windows refused process suspension (NTSTATUS " + status.ToString("X8") + ")."); break;
                    case "trim":
                        if (!WindowsSystem.CanManage(process, TweakCatalog.IsKnownApp(process.ProcessName)) || WindowsBackgroundProcessSource.IsForegroundFamily(process.ProcessName)) { c.NoChange = true; return; }
                        process.Refresh(); c.Original = process.WorkingSet64.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        Check(EmptyWorkingSet(process.Handle));
                        try { process.Refresh(); c.Applied = process.WorkingSet64.ToString(System.Globalization.CultureInfo.InvariantCulture); }
                        catch (Exception error)
                        {
                            if (!(error is InvalidOperationException || error is ArgumentException || error is Win32Exception)) throw;
                            c.Applied = "Measurement unavailable";
                        }
                        break;
                    default: throw new InvalidOperationException("Unknown process tweak.");
                }
            }
        }
        public void Restore(TweakChange c)
        {
            if (c.NoChange) return;
            if (c.Key == "game-qos") { GameProcessTweaks.Restore(c); return; }
            if (c.Key == "power-session")
            {
                var request = Deserialize<PlanRequest>(c.Applied); Guid target = Guid.Parse(request.Target);
                if (String.Equals(target.ToString(), c.Original, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Invalid session plan journal.");
                var system = new WindowsSystem(); if (String.Equals(system.GetPowerScheme(), target.ToString(), StringComparison.OrdinalIgnoreCase)) system.SetPowerScheme(c.Original);
                if (PlanExists(target)) Check(PowerDeleteScheme(IntPtr.Zero, ref target)); return;
            }
            if (IsAccessibilityTweak(c.Key) || c.Key == "mouse-acceleration") { SetFocus(c, false); return; }
            if (c.Key == "service")
            {
                if (!AllowedServices.ContainsKey(c.Argument) && c.Argument != "wuauserv" && c.Argument != "SysMain") throw new InvalidOperationException("Service is outside the recovery allowlist.");
                using (var service = new ServiceController(c.Argument))
                {
                    if (service.Status == ServiceControllerStatus.StopPending) service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(4));
                    if (service.Status == ServiceControllerStatus.Stopped) { service.Start(); service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(4)); }
                } return;
            }
            if (c.Key == "trim" || !SameProcess(c)) return;
            using (var process = Process.GetProcessById(c.Pid))
            {
                switch (c.Key)
                {
                    case "suspend": case "explorer":
                        if (c.ApplyCompleted || HasSuspendedThreads(process))
                        { int status = NtResumeProcess(process.Handle); if (status < 0 && HasSuspendedThreads(process)) throw new Win32Exception("Windows refused process resume (NTSTATUS " + status.ToString("X8") + ")."); } break;
                }
            }
        }
        public void SetFocus(TweakChange c, bool foregroundGame)
        {
            if (c == null) throw new ArgumentNullException("c");
            if (c.NoChange) return;
            if (IsAccessibilityTweak(c.Key))
            {
                uint[] original = Deserialize<uint[]>(c.Original), applied = Deserialize<uint[]>(c.Applied);
                ValidateAccessibilityState(c.Key, original); ValidateAccessibilityState(c.Key, applied);
                uint[] state = ReadAccessibility(c.Key);
                if (!state.SequenceEqual(foregroundGame ? original : applied)) return;
                uint[] target;
                if (foregroundGame)
                {
                    target = InputTweakRules.AccessibilityShortcutValues(state);
                    if (target == null) return;
                    if (!target.SequenceEqual(applied)) throw new InvalidDataException("Invalid accessibility tweak journal.");
                }
                else target = original;
                if (!state.SequenceEqual(target)) WriteAccessibility(c.Key, target);
                return;
            }
            if (c.Key == "mouse-acceleration")
            {
                int[] original = Deserialize<int[]>(c.Original), applied = Deserialize<int[]>(c.Applied);
                ValidateMouseState(original); ValidateMouseState(applied);
                int[] state = ReadMouse();
                if (!state.SequenceEqual(foregroundGame ? original : applied)) return;
                int[] target;
                if (foregroundGame)
                {
                    target = InputTweakRules.MouseAccelerationValues(state);
                    if (target == null) return;
                    if (!target.SequenceEqual(applied)) throw new InvalidDataException("Invalid mouse tweak journal.");
                }
                else target = original;
                if (!state.SequenceEqual(target)) WriteMouse(target);
            }
        }
        private static bool IsAccessibilityTweak(string key)
        { return key == "sticky" || key == "filter" || key == "toggle"; }
        private static bool HasActiveDependants(ServiceController service)
        {
            bool active = false;
            foreach (var dependant in service.DependentServices) using (dependant) if (dependant.Status != ServiceControllerStatus.Stopped) active = true;
            return active;
        }
        private static bool StopOnlyThisService(string name)
        {
            IntPtr manager = OpenSCManager(null, null, 1);
            if (manager == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                IntPtr service = OpenService(manager, name, 0x24);
                if (service == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                try
                {
                    ServiceStatus status;
                    if (ControlService(service, 1, out status)) return true;
                    int error = Marshal.GetLastWin32Error();
                    if (error == 1062) return false;
                    throw new Win32Exception(error);
                }
                finally { CloseServiceHandle(service); }
            }
            finally { CloseServiceHandle(manager); }
        }
        public static bool SameProcess(TweakChange c)
        { try { using (var p = Process.GetProcessById(c.Pid)) return !p.HasExited && p.StartTime.ToUniversalTime().Ticks == c.StartTicks; } catch (ArgumentException) { return false; } catch (InvalidOperationException) { return false; } }
        private static bool IsSuspended(Process process)
        {
            bool found = false;
            foreach (ProcessThread thread in process.Threads) using (thread)
            { if (thread.ThreadState == System.Diagnostics.ThreadState.Terminated) continue; found = true; if (thread.ThreadState != System.Diagnostics.ThreadState.Wait || thread.WaitReason != ThreadWaitReason.Suspended) return false; }
            return found;
        }
        private static bool HasSuspendedThreads(Process process)
        {
            foreach (ProcessThread thread in process.Threads) using (thread)
                if (thread.ThreadState == System.Diagnostics.ThreadState.Wait && thread.WaitReason == ThreadWaitReason.Suspended) return true;
            return false;
        }
        private static bool UpdateBusy()
        {
            foreach (string name in new[] { "TiWorker", "TrustedInstaller", "MoUsoCoreWorker", "SetupHost" })
            { var list = Process.GetProcessesByName(name); bool active = list.Length > 0; foreach (var p in list) p.Dispose(); if (active) return true; }
            using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired")) return key != null;
        }
        private static uint[] ReadAccessibility(string key)
        {
            int count = key == "filter" ? 6 : 2; IntPtr p = Marshal.AllocHGlobal(count * 4);
            try
            {
                for (int i = 0; i < count; i++) Marshal.WriteInt32(p, i * 4, 0); Marshal.WriteInt32(p, count * 4);
                uint action = key == "sticky" ? 0x3Au : key == "filter" ? 0x32u : 0x34u;
                Check(SystemParametersInfo(action, (uint)(count * 4), p, 0));
                var state = new uint[count]; for (int i = 0; i < count; i++) state[i] = unchecked((uint)Marshal.ReadInt32(p, i * 4)); return state;
            }
            finally { Marshal.FreeHGlobal(p); }
        }
        private static void WriteAccessibility(string key, uint[] state)
        {
            ValidateAccessibilityState(key, state); int count = key == "filter" ? 6 : 2;
            IntPtr p = Marshal.AllocHGlobal(count * 4);
            try
            { for (int i = 0; i < count; i++) Marshal.WriteInt32(p, i * 4, unchecked((int)state[i])); uint action = key == "sticky" ? 0x3Bu : key == "filter" ? 0x33u : 0x35u; Check(SystemParametersInfo(action, (uint)(count * 4), p, 0)); }
            finally { Marshal.FreeHGlobal(p); }
        }
        private static void ValidateAccessibilityState(string key, uint[] state)
        {
            int count = key == "filter" ? 6 : 2;
            if (state == null || state.Length != count || state[0] != count * 4) throw new InvalidDataException("Invalid accessibility state.");
        }
        private static int[] ReadMouse()
        {
            IntPtr p = Marshal.AllocHGlobal(12);
            try
            {
                for (int i = 0; i < 3; i++) Marshal.WriteInt32(p, i * 4, 0);
                Check(SystemParametersInfo(0x0003, 0, p, 0));
                var state = new int[3]; for (int i = 0; i < 3; i++) state[i] = Marshal.ReadInt32(p, i * 4); return state;
            }
            finally { Marshal.FreeHGlobal(p); }
        }
        private static void WriteMouse(int[] state)
        {
            ValidateMouseState(state);
            IntPtr p = Marshal.AllocHGlobal(12);
            try
            {
                for (int i = 0; i < 3; i++) Marshal.WriteInt32(p, i * 4, state[i]);
                Check(SystemParametersInfo(0x0004, 0, p, 0));
            }
            finally { Marshal.FreeHGlobal(p); }
        }
        private static void ValidateMouseState(int[] state)
        { if (state == null || state.Length != 3) throw new InvalidDataException("Invalid mouse state."); }
        public static bool PlanExists(Guid expected)
        {
            for (uint i = 0; i < 1000; i++)
            {
                uint size = 16; var bytes = new byte[16]; uint result = PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16, i, bytes, ref size);
                if (result == 259) return false; Check(result); if (new Guid(bytes) == expected) return true;
            } throw new InvalidOperationException("Power scheme enumeration limit exceeded.");
        }
        private static void CreateSessionPlan(TweakChange c)
        {
            var request = Deserialize<PlanRequest>(c.Applied); Guid target = Guid.Parse(request.Target), source = Guid.Parse(c.Original);
            if (request.HighPerformance && PlanExists(Guid.Parse(WindowsSystem.PerformanceScheme))) source = Guid.Parse(WindowsSystem.PerformanceScheme);
            if (target == source || PlanExists(target)) throw new InvalidOperationException("The session plan ID already exists.");
            IntPtr destination = Marshal.AllocHGlobal(16), initial = destination; Marshal.StructureToPtr(target, destination, false);
            try { Check(PowerDuplicateScheme(IntPtr.Zero, ref source, ref destination)); }
            finally { Marshal.FreeHGlobal(initial); }
            byte[] name = Encoding.Unicode.GetBytes("LAWMURF boost session\0"); Check(PowerWriteFriendlyName(IntPtr.Zero, ref target, IntPtr.Zero, IntPtr.Zero, name, (uint)name.Length));
            Guid cpu = new Guid("54533251-82be-4824-96c1-47b60b740d00");
            if (request.UnparkCores) WritePower(target, cpu, "0cc5b647-c1df-4637-891a-dec35c318583", 100);
            if (request.DisableCpuIdle) WritePower(target, cpu, "5d76a2ca-e8c0-402f-a133-2158492d58ad", 1);
            new WindowsSystem().SetPowerScheme(target.ToString());
        }
        private static void WritePower(Guid scheme, Guid group, string settingString, uint value)
        { Guid setting = new Guid(settingString); Check(PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref group, ref setting, value)); }
    }
}
