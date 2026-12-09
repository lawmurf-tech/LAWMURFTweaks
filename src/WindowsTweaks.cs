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
    public interface ITweakRecoveryResult
    {
        // Null means the original state is in place. A skip reason means no restore was performed.
        string RestoreAndGetSkipReason(TweakChange change);
    }
    public interface IGameInputTweaks
    {
        void SetFocus(TweakChange change, bool foregroundGame);
    }
    public sealed class WindowsTweaks : ITweakPlatform, IGameInputTweaks, ITweakRecoveryResult
    {
        private readonly Func<bool> foregroundGame;
        private readonly WindowsSettingsTweaks windowsSettings = new WindowsSettingsTweaks();
        private readonly GamingPowerTweaks gamingPower;
        private readonly GamingProcessPolicies gamePolicies = new GamingProcessPolicies();
        public WindowsTweaks(Func<bool> foregroundGame = null, Storage store = null)
        { this.foregroundGame = foregroundGame; gamingPower = new GamingPowerTweaks(store: store); }
        public static readonly Dictionary<string, string> AllowedServices = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "WSearch", "Windows Search indexing" }, { "PcaSvc", "Program Compatibility Assistant" }, { "DiagTrack", "Connected User Experiences" },
            { "Spooler", "Print Spooler (printing unavailable)" }, { "MapsBroker", "Downloaded Maps Manager" }, { "Fax", "Fax service" },
            { "DoSvc", "Delivery Optimization" }, { "BITS", "Background Intelligent Transfer (BITS)" }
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
        [DllImport("ntdll.dll")] private static extern uint RtlNtStatusToDosError(int status);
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
            if (WindowsSettingsTweaks.IsKey(key)) return windowsSettings.Prepare(key, pid, argument);
            if (GamingProcessPolicies.IsKey(key)) return gamePolicies.Prepare(key, pid, argument);
            if (key == "power-session") return gamingPower.Prepare(key, pid, argument);
            if (!new[] { "power-session", "sticky", "filter", "toggle", "mouse-acceleration", "game-qos", "service", "explorer", "suspend", "trim" }.Contains(key)) throw new InvalidOperationException("Unknown booster tweak.");
            if (key == "game-qos") return GameProcessTweaks.Prepare(pid);
            var c = new TweakChange { Key = key, Pid = pid, Argument = argument };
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
                if (!ServiceTargets.CanPause(argument)) throw new InvalidOperationException("This service is outside the booster allowlist.");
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
            if (WindowsSettingsTweaks.IsKey(c.Key)) { windowsSettings.Apply(c); return; }
            if (GamingProcessPolicies.IsKey(c.Key)) { gamePolicies.Apply(c); return; }
            if (c.Key == "power-session") { gamingPower.Apply(c); return; }
            if (c.Key == "game-qos") { GameProcessTweaks.Apply(c); return; }
            if (IsAccessibilityTweak(c.Key) || c.Key == "mouse-acceleration") { SetFocus(c, foregroundGame == null || foregroundGame()); return; }
            if (c.Key == "service")
            {
                bool requested = false;
                try
                {
                    if (!ServiceTargets.CanPause(c.Argument)) throw new InvalidOperationException("Service is outside the booster allowlist.");
                    if (c.Argument == "wuauserv" && UpdateBusy()) throw new InvalidOperationException("Windows servicing started; update service left running.");
                    using (var service = new ServiceController(c.Argument))
                    {
                        service.Refresh();
                        if (service.Status != ServiceControllerStatus.Running || !service.CanStop || HasActiveDependants(service)) { c.NoChange = true; return; }
                        requested = StopOnlyThisService(c.Argument);
                        if (!requested) { c.NoChange = true; return; }
                        // Windows accepted the stop. A slow service (Windows Search can take longer) is still
                        // paused for this game, and restore starts it again whatever state it reached.
                        try { service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(4)); }
                        catch (System.ServiceProcess.TimeoutException) { }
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
        public void Restore(TweakChange change) { RestoreAndGetSkipReason(change); }
        public string RestoreAndGetSkipReason(TweakChange c)
        {
            if (WindowsSettingsTweaks.IsKey(c.Key)) return windowsSettings.RestoreAndGetSkipReason(c);
            if (GamingProcessPolicies.IsKey(c.Key)) return gamePolicies.RestoreAndGetSkipReason(c);
            if (c.Key == "power-session") return gamingPower.RestoreAndGetSkipReason(c);
            if (c.NoChange) return "No change was applied.";
            if (c.Key == "game-qos") return GameProcessTweaks.RestoreAndGetSkipReason(c);
            if (IsAccessibilityTweak(c.Key) || c.Key == "mouse-acceleration") return UpdateFocus(c, false);
            if (c.Key == "service")
            {
                if (!ServiceTargets.CanRestore(c.Argument)) throw new InvalidOperationException("Service is outside the recovery allowlist.");
                using (var service = new ServiceController(c.Argument))
                    return RestoreService(new WindowsServiceControl(service), c);
            }
            if (c.Key == "trim") return "Working-set trimming has no setting to restore.";
            if (!SameProcess(c)) return c.SkipRestore(RecoveryReason.TargetGone, "The original process is no longer available.");
            if (c.Key != "suspend" && c.Key != "explorer") return "No restoration action is defined for this record.";
            using (var process = Process.GetProcessById(c.Pid))
            {
                if (!c.ApplyCompleted && !HasSuspendedThreads(process)) return "No suspended threads were found in the original process.";
                int status = NtResumeProcess(process.Handle);
                if (status < 0 && HasSuspendedThreads(process)) throw new Win32Exception((int)RtlNtStatusToDosError(status), "Windows refused process resume (NTSTATUS " + status.ToString("X8") + ").");
                return null;
            }
        }
        public void SetFocus(TweakChange change, bool foregroundGame) { UpdateFocus(change, foregroundGame); }
        private string UpdateFocus(TweakChange c, bool foregroundGame)
        {
            if (c == null) throw new ArgumentNullException("c");
            if (c.NoChange) return "No Windows input change was applied.";
            const string changed = "The Windows input setting changed after boost. The current value was kept.";
            if (IsAccessibilityTweak(c.Key))
            {
                uint[] original = Deserialize<uint[]>(c.Original), applied = Deserialize<uint[]>(c.Applied);
                ValidateAccessibilityState(c.Key, original); ValidateAccessibilityState(c.Key, applied);
                uint[] state = ReadAccessibility(c.Key);
                                if (!state.SequenceEqual(foregroundGame ? original : applied))
                {
                    if (!state.SequenceEqual(original)) return c.SkipRestore(RecoveryReason.Changed, changed);
                    c.WasAlreadyOriginal = true;
                    return null;
                }
                uint[] target;
                if (foregroundGame)
                {
                    target = InputTweakRules.AccessibilityShortcutValues(state);
                    if (target == null) return null;
                    if (!target.SequenceEqual(applied)) throw new InvalidDataException("Invalid accessibility tweak journal.");
                }
                else target = original;
                if (!state.SequenceEqual(target)) WriteAccessibility(c.Key, target);
                return null;
            }
            if (c.Key == "mouse-acceleration")
            {
                int[] original = Deserialize<int[]>(c.Original), applied = Deserialize<int[]>(c.Applied);
                ValidateMouseState(original); ValidateMouseState(applied);
                int[] state = ReadMouse();
                                if (!state.SequenceEqual(foregroundGame ? original : applied))
                {
                    if (!state.SequenceEqual(original)) return c.SkipRestore(RecoveryReason.Changed, changed);
                    c.WasAlreadyOriginal = true;
                    return null;
                }
                int[] target = original;
                if (foregroundGame)
                {
                    target = InputTweakRules.MouseAccelerationValues(state);
                    if (target == null) return null;
                    if (!target.SequenceEqual(applied)) throw new InvalidDataException("Invalid mouse tweak journal.");
                }
                if (!state.SequenceEqual(target)) WriteMouse(target);
            }
            return null;
        }
        // Separated from ServiceController so every Windows service state can be checked with a fake.
        internal static string RestoreService(IServiceControl service, TweakChange c)
        {
            var wait = TimeSpan.FromSeconds(4);
            var status = service.Status;
            if (status == ServiceControllerStatus.StopPending || status == ServiceControllerStatus.StartPending
                || status == ServiceControllerStatus.ContinuePending || status == ServiceControllerStatus.PausePending)
            {
                // Windows is still moving this service. Wait briefly for it to settle, then decide.
                var settled = status == ServiceControllerStatus.StopPending ? ServiceControllerStatus.Stopped : ServiceControllerStatus.Running;
                try { service.WaitForStatus(settled, wait); }
                catch (System.ServiceProcess.TimeoutException) { }
                status = service.Status;
            }
            if (status == ServiceControllerStatus.Running) { c.WasAlreadyOriginal = true; return null; }
            if (status == ServiceControllerStatus.Stopped)
            {
                service.Start();
                // Windows accepted the start; a slow service that is still starting is on its way back.
                try { service.WaitForStatus(ServiceControllerStatus.Running, wait); }
                catch (System.ServiceProcess.TimeoutException) { if (service.Status != ServiceControllerStatus.StartPending) throw; }
                return null;
            }
            // Still starting, pausing or paused: 2.0.0 left these alone, but they are not a user's
            // deliberate change after the boost, so keep the record and offer Retry as "busy".
            throw new System.TimeoutException("Windows is still changing this service (" + status + ").");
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
        { return NativeGamingPowerPlatform.PlanExists(expected); }
    }

    internal interface IServiceControl
    {
        ServiceControllerStatus Status { get; }
        void WaitForStatus(ServiceControllerStatus status, TimeSpan timeout);
        void Start();
    }
    internal sealed class WindowsServiceControl : IServiceControl
    {
        private readonly ServiceController service;
        public WindowsServiceControl(ServiceController service) { this.service = service; }
        public ServiceControllerStatus Status { get { service.Refresh(); return service.Status; } }
        public void WaitForStatus(ServiceControllerStatus status, TimeSpan timeout) { service.WaitForStatus(status, timeout); }
        public void Start() { service.Start(); }
    }
}
