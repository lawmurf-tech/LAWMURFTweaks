using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

namespace LawmurfTweaks
{
    public sealed class GamingPolicyProcess
    {
        public int Pid { get; set; }
        public long StartTicks { get; set; }
        public bool Eligible { get; set; }
    }
    public interface IGamingProcessSystem
    {
        GamingPolicyProcess Inspect(int pid);
        uint[] Read(string key, int pid, long startTicks);
        bool CompareAndSet(string key, int pid, long startTicks, uint[] expected, uint[] desired);
    }
    public static class GamingProcessPolicyRules
    {
        public static void Validate(string key, uint[] values)
        {
            if (!GamingProcessPolicies.IsKey(key) || values == null) throw new InvalidDataException("Invalid gaming process policy.");
            if (key == "game-memory")
            { if (values.Length != 1 || values[0] < 1 || values[0] > 5) throw new InvalidDataException("Invalid game memory priority."); }
            else if (values.Length != 3 || values[0] != 1) throw new InvalidDataException("Invalid game timer policy.");
        }
        public static uint[] ApplyValues(string key, uint[] original)
        {
            Validate(key, original);
            if (key == "game-memory") return original[0] < 5 ? new uint[] { 5 } : null;
            const uint timer = 4;
            if ((original[1] & timer) != 0 && (original[2] & timer) == 0) return null;
            var result = (uint[])original.Clone(); result[1] |= timer; result[2] &= ~timer; return result;
        }
        public static uint[] RestoreValues(string key, uint[] current, uint[] original, uint[] applied)
        {
            Validate(key, current); Validate(key, original); Validate(key, applied);
            var expected = ApplyValues(key, original);
            if (expected == null || !expected.SequenceEqual(applied)) throw new InvalidDataException("Invalid gaming process recovery values.");
            if (key == "game-memory") return current.SequenceEqual(applied) ? (uint[])original.Clone() : null;
            const uint timer = 4;
            if ((current[1] & timer) != (applied[1] & timer) || (current[2] & timer) != (applied[2] & timer)) return null;
            var result = (uint[])current.Clone();
            result[1] = (current[1] & ~timer) | (original[1] & timer);
            result[2] = (current[2] & ~timer) | (original[2] & timer);
            return result;
        }
    }
    public sealed class GamingProcessPolicies : ITweakPlatform, ITweakRecoveryResult
    {
        private readonly IGamingProcessSystem system;
        public GamingProcessPolicies(IGamingProcessSystem platform = null) { system = platform ?? new WindowsGamingProcessSystem(); }
        public static bool IsKey(string key) { return key == "game-memory" || key == "game-timer"; }
        public TweakChange Prepare(string key, int pid, string argument)
        {
            if (!IsKey(key)) throw new InvalidOperationException("Unknown gaming process policy.");
            var target = system.Inspect(pid);
            if (target == null || target.Pid != pid || target.StartTicks <= 0 || !target.Eligible) return null;
            var original = system.Read(key, pid, target.StartTicks); if (original == null) return null;
            var applied = GamingProcessPolicyRules.ApplyValues(key, original); if (applied == null) return null;
            var json = new JavaScriptSerializer();
            return new TweakChange { Key = key, Pid = pid, StartTicks = target.StartTicks, Original = json.Serialize(original), Applied = json.Serialize(applied) };
        }
        public void Apply(TweakChange change)
        {
            uint[] original, applied; Snapshots(change, out original, out applied);
            var target = system.Inspect(change.Pid);
            if (target == null || !target.Eligible || target.StartTicks != change.StartTicks) { change.NoChange = true; return; }
            if (!system.CompareAndSet(change.Key, change.Pid, change.StartTicks, original, applied)) change.NoChange = true;
        }
        public void Restore(TweakChange change) { RestoreAndGetSkipReason(change); }
        public string RestoreAndGetSkipReason(TweakChange change)
        {
            if (change != null && change.NoChange) return "No game process policy change was applied.";
            uint[] original, applied; Snapshots(change, out original, out applied);
            var current = system.Read(change.Key, change.Pid, change.StartTicks);
            if (current == null) return change.SkipRestore(RecoveryReason.TargetGone, "The original game process is no longer available.");
            if (current.SequenceEqual(original)) { change.WasAlreadyOriginal = true; return null; }
            var desired = GamingProcessPolicyRules.RestoreValues(change.Key, current, original, applied);
            if (desired == null) return change.SkipRestore(RecoveryReason.Changed, "The game process policy changed after boost. The current value was kept.");
            if (system.CompareAndSet(change.Key, change.Pid, change.StartTicks, current, desired)) return null;

            var after = system.Read(change.Key, change.Pid, change.StartTicks);
            if (after == null) return change.SkipRestore(RecoveryReason.TargetGone, "The original game process is no longer available.");
            var pending = GamingProcessPolicyRules.RestoreValues(change.Key, after, original, applied);
            if (pending != null && !pending.SequenceEqual(after)) throw new IOException("Game process policy restoration is pending.");
            return after.SequenceEqual(original) || pending != null ? null : change.SkipRestore(RecoveryReason.Changed, "The game process policy changed during restore. The current value was kept.");
        }
        private static void Snapshots(TweakChange change, out uint[] original, out uint[] applied)
        {
            if (change == null || !IsKey(change.Key) || change.Pid <= 0 || change.StartTicks <= 0) throw new InvalidDataException("Invalid gaming process recovery record.");
            var json = new JavaScriptSerializer(); original = json.Deserialize<uint[]>(change.Original); applied = json.Deserialize<uint[]>(change.Applied);
            GamingProcessPolicyRules.Validate(change.Key, original); GamingProcessPolicyRules.Validate(change.Key, applied);
            var expected = GamingProcessPolicyRules.ApplyValues(change.Key, original);
            if (expected == null || !expected.SequenceEqual(applied)) throw new InvalidDataException("Gaming process recovery does not match the requested policy.");
        }
    }
    public sealed class WindowsGamingProcessSystem : IGamingProcessSystem
    {
        private const uint Query = 0x1000, Set = 0x0200;
        [StructLayout(LayoutKind.Sequential)] private struct MemoryState { public uint Priority; }
        [StructLayout(LayoutKind.Sequential)] private struct PowerState { public uint Version, ControlMask, StateMask; }
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint rights, bool inherit, int pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetProcessTimes(IntPtr handle, out long created, out long exited, out long kernel, out long user);
        [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "GetProcessInformation")] private static extern bool ReadMemory(IntPtr handle, int info, ref MemoryState value, uint size);
        [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "SetProcessInformation")] private static extern bool WriteMemory(IntPtr handle, int info, ref MemoryState value, uint size);
        [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "GetProcessInformation")] private static extern bool ReadPower(IntPtr handle, int info, ref PowerState value, uint size);
        [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "SetProcessInformation")] private static extern bool WritePower(IntPtr handle, int info, ref PowerState value, uint size);
        public GamingPolicyProcess Inspect(int pid)
        {
            try
            {
                using (var process = Process.GetProcessById(pid))
                using (var owner = Process.GetCurrentProcess())
                    return new GamingPolicyProcess { Pid = pid, StartTicks = process.StartTime.ToUniversalTime().Ticks,
                        Eligible = pid != owner.Id && owner.SessionId != 0 && process.SessionId == owner.SessionId && !WindowsSystem.IsProtectedName(process.ProcessName) };
            }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }
        private IntPtr Open(string key, int pid, long ticks, uint rights)
        {
            if (key == "game-timer" && Environment.OSVersion.Version.Build < 22000) throw new NotSupportedException("Honouring game timer requests requires Windows 11.");
            var target = Inspect(pid); if (target == null || !target.Eligible || target.StartTicks != ticks) return IntPtr.Zero;
            var handle = OpenProcess(rights, false, pid);
            if (handle == IntPtr.Zero)
            {
                int error = Marshal.GetLastWin32Error();
                if (error == 87 || error == 1168) return IntPtr.Zero;
                throw new Win32Exception(error, "The game process policy is protected or inaccessible.");
            }
            try
            {
                long created, exited, kernel, user;
                if (!GetProcessTimes(handle, out created, out exited, out kernel, out user)) throw new Win32Exception(Marshal.GetLastWin32Error());
                if (DateTime.FromFileTimeUtc(created).Ticks == ticks) return handle;
                CloseHandle(handle); return IntPtr.Zero;
            }
            catch { CloseHandle(handle); throw; }
        }
        public uint[] Read(string key, int pid, long startTicks)
        {
            IntPtr handle = Open(key, pid, startTicks, Query); if (handle == IntPtr.Zero) return null;
            try { return ReadHandle(key, handle); }
            finally { CloseHandle(handle); }
        }
        private static uint[] ReadHandle(string key, IntPtr handle)
        {
            uint[] result;
            if (key == "game-memory") { var data = new MemoryState(); Check(ReadMemory(handle, 0, ref data, 4)); result = new[] { data.Priority }; }
            else { var data = new PowerState { Version = 1 }; Check(ReadPower(handle, 4, ref data, 12)); result = new[] { data.Version, data.ControlMask, data.StateMask }; }
            GamingProcessPolicyRules.Validate(key, result); return result;
        }
        public bool CompareAndSet(string key, int pid, long startTicks, uint[] expected, uint[] desired)
        {
            GamingProcessPolicyRules.Validate(key, expected); GamingProcessPolicyRules.Validate(key, desired);
            IntPtr handle = Open(key, pid, startTicks, Query | Set); if (handle == IntPtr.Zero) return false;
            try
            {
                if (!ReadHandle(key, handle).SequenceEqual(expected)) return false;
                if (key == "game-memory") { var data = new MemoryState { Priority = desired[0] }; Check(WriteMemory(handle, 0, ref data, 4)); }
                else { var data = new PowerState { Version = desired[0], ControlMask = desired[1], StateMask = desired[2] }; Check(WritePower(handle, 4, ref data, 12)); }
                if (!ReadHandle(key, handle).SequenceEqual(desired)) throw new IOException("The game policy write could not be verified; recovery retained.");
                return true;
            }
            finally { CloseHandle(handle); }
        }
        private static void Check(bool success)
        {
            if (success) return;
            int error = Marshal.GetLastWin32Error();
            if (error == 87 || error == 50) throw new NotSupportedException("This game or Windows version does not support the requested process policy.");
            throw new Win32Exception(error);
        }
    }
}
