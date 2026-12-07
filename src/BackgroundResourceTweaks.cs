using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

namespace LawmurfTweaks
{
    public sealed class BackgroundResourceProcess
    {
        public int Pid { get; set; }
        public long StartTicks { get; set; }
        public string Name { get; set; }
        public bool Eligible { get; set; }
        public bool Foreground { get; set; }
        public bool Suspended { get; set; }
    }
    public interface IBackgroundResourceSystem
    {
        BackgroundResourceProcess Inspect(int pid);
        uint[] Read(string key, int pid, long startTicks);
        bool CompareAndSet(string key, int pid, long startTicks, uint[] expected, uint[] desired, bool requireBackground);
    }
    public static class BackgroundResourceRules
    {
        public static uint[] ApplyValues(string key, uint[] original)
        {
            Validate(key, original);
            if (key == "background-cpu")
                return original[0] == 0x20u || original[0] == 0x8000u ? new[] { 0x4000u } : null;
            if (key == "background-memory") return original[0] > 2u ? new[] { 2u } : null;
            if ((original[1] & 1u) != 0 && (original[2] & 1u) != 0) return null;
            var result = (uint[])original.Clone(); result[1] |= 1u; result[2] |= 1u; return result;
        }
        public static uint[] RestoreValues(string key, uint[] current, uint[] original, uint[] applied)
        {
            Validate(key, current); Validate(key, original); Validate(key, applied);
            var expected = ApplyValues(key, original);
            if (expected == null || !expected.SequenceEqual(applied)) throw new InvalidDataException("Invalid background resource snapshots.");
            if (key != "background-eco") return current.SequenceEqual(applied) ? (uint[])original.Clone() : null;
            // Restore only the execution-speed bit we own, preserving later edits
            // to unrelated power-throttling flags such as timer resolution.
            if ((current[1] & 1u) != (applied[1] & 1u) || (current[2] & 1u) != (applied[2] & 1u)) return null;
            var result = (uint[])current.Clone();
            result[1] = (current[1] & ~1u) | (original[1] & 1u);
            result[2] = (current[2] & ~1u) | (original[2] & 1u);
            return result;
        }
        public static void Validate(string key, uint[] state)
        {
            if (!BackgroundResourceTweaks.IsKey(key) || state == null) throw new InvalidDataException("Invalid background resource control.");
            if (key == "background-eco")
            { if (state.Length != 3 || state[0] != 1u) throw new InvalidDataException("Invalid background EcoQoS state."); }
            else if (key == "background-memory")
            { if (state.Length != 1 || state[0] < 1 || state[0] > 5) throw new InvalidDataException("Invalid background memory priority."); }
            else if (state.Length != 1 || !new[] { 0x20u, 0x40u, 0x80u, 0x100u, 0x4000u, 0x8000u }.Contains(state[0]))
                throw new InvalidDataException("Invalid background CPU priority.");
        }
    }
    public interface IBackgroundResourceRestoration
    { bool RestoreForForeground(TweakChange change, out string skipReason); }
    public sealed class BackgroundResourceTweaks : ITweakPlatform, IBackgroundResourceRestoration, ITweakRecoveryResult
    {
        private readonly IBackgroundResourceSystem system;
        public BackgroundResourceTweaks(IBackgroundResourceSystem platform = null) { system = platform ?? new WindowsBackgroundResourceSystem(); }
        public static bool IsKey(string key) { return key == "background-cpu" || key == "background-memory" || key == "background-eco"; }
        public TweakChange Prepare(string key, int pid, string argument)
        {
            if (!IsKey(key)) throw new InvalidOperationException("Unknown background resource control.");
            var process = system.Inspect(pid);
            if (process == null || process.Pid != pid || process.StartTicks <= 0 || !process.Eligible || process.Foreground || process.Suspended || !String.Equals(process.Name, argument, StringComparison.OrdinalIgnoreCase)) return null;
            var original = system.Read(key, pid, process.StartTicks); if (original == null) return null;
            var applied = BackgroundResourceRules.ApplyValues(key, original); if (applied == null) return null;
            var serializer = new JavaScriptSerializer();
            return new TweakChange { Key = key, Pid = pid, StartTicks = process.StartTicks, Argument = process.Name, Original = serializer.Serialize(original), Applied = serializer.Serialize(applied) };
        }
        public void Apply(TweakChange change)
        {
            uint[] original, applied; Snapshots(change, out original, out applied);
            var process = system.Inspect(change.Pid);
            if (process == null || process.StartTicks != change.StartTicks || !process.Eligible || process.Foreground || process.Suspended || !String.Equals(process.Name, change.Argument, StringComparison.OrdinalIgnoreCase)) { change.NoChange = true; return; }
            if (!system.CompareAndSet(change.Key, change.Pid, change.StartTicks, original, applied, true)) change.NoChange = true;
        }
        public void Restore(TweakChange change) { RestoreAndGetSkipReason(change); }
        public string RestoreAndGetSkipReason(TweakChange change)
        {
            string skipReason;
            RestoreForForeground(change, out skipReason);
            return skipReason;
        }
        public bool RestoreForForeground(TweakChange change, out string skipReason)
        {
            skipReason = null;
            if (change != null && change.NoChange)
            { skipReason = "No background app policy change was applied."; return false; }
            uint[] original, applied; Snapshots(change, out original, out applied);
            var current = system.Read(change.Key, change.Pid, change.StartTicks);
            if (current == null) { skipReason = change.SkipRestore(RecoveryReason.TargetGone, "The original background app process is no longer available."); return false; }
            var desired = BackgroundResourceRules.RestoreValues(change.Key, current, original, applied);
            if (desired == null)
            {
                if (!current.SequenceEqual(original)) skipReason = change.SkipRestore(RecoveryReason.Changed, "The background app policy changed after boost. The current value was kept.");
                return false;
            }
            if (system.CompareAndSet(change.Key, change.Pid, change.StartTicks, current, desired, false)) return true;
            // A concurrent unrelated flag edit must not abandon a setting that
            // we still own. Keep its journal record so the next pass can merge.
            var after = system.Read(change.Key, change.Pid, change.StartTicks);
            if (after == null) { skipReason = change.SkipRestore(RecoveryReason.TargetGone, "The original background app process is no longer available."); return false; }
            var pending = BackgroundResourceRules.RestoreValues(change.Key, after, original, applied);
            if (pending != null && !pending.SequenceEqual(after)) throw new IOException("Background resource restoration is pending.");
            if (pending == null && !after.SequenceEqual(original)) skipReason = change.SkipRestore(RecoveryReason.Changed, "The background app policy changed during restore. The current value was kept.");
            return false;
        }
        private static void Snapshots(TweakChange change, out uint[] original, out uint[] applied)
        {
            if (change == null || !IsKey(change.Key) || change.Pid <= 0 || change.StartTicks <= 0 || String.IsNullOrWhiteSpace(change.Argument)) throw new InvalidDataException("Invalid background resource recovery record.");
            var serializer = new JavaScriptSerializer(); original = serializer.Deserialize<uint[]>(change.Original); applied = serializer.Deserialize<uint[]>(change.Applied);
            BackgroundResourceRules.Validate(change.Key, original); BackgroundResourceRules.Validate(change.Key, applied);
            var expected = BackgroundResourceRules.ApplyValues(change.Key, original);
            if (expected == null || !expected.SequenceEqual(applied)) throw new InvalidDataException("Invalid background resource recovery snapshots.");
        }
    }
    public sealed class WindowsBackgroundResourceSystem : IBackgroundResourceSystem
    {
        private const uint Query = 0x1000, Set = 0x0200;
        [StructLayout(LayoutKind.Sequential)] private struct MemoryState { public uint Priority; }
        [StructLayout(LayoutKind.Sequential)] private struct PowerState { public uint Version, ControlMask, StateMask; }
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetProcessTimes(IntPtr handle, out long created, out long exited, out long kernel, out long user);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern uint GetPriorityClass(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetPriorityClass(IntPtr handle, uint priority);
        [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "GetProcessInformation")] private static extern bool ReadMemory(IntPtr handle, int info, ref MemoryState data, uint size);
        [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "SetProcessInformation")] private static extern bool WriteMemory(IntPtr handle, int info, ref MemoryState data, uint size);
        [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "GetProcessInformation")] private static extern bool ReadPower(IntPtr handle, int info, ref PowerState data, uint size);
        [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "SetProcessInformation")] private static extern bool WritePower(IntPtr handle, int info, ref PowerState data, uint size);
        public BackgroundResourceProcess Inspect(int pid)
        {
            try
            {
                using (var process = Process.GetProcessById(pid))
                {
                    if (!TargetSession(process)) return null;
                    return new BackgroundResourceProcess { Pid = pid, StartTicks = process.StartTime.ToUniversalTime().Ticks, Name = process.ProcessName,
                        Eligible = TweakCatalog.IsKnownApp(process.ProcessName) && WindowsSystem.CanManage(process, true),
                        Foreground = WindowsBackgroundProcessSource.IsForegroundFamily(process.ProcessName), Suspended = IsSuspended(process) };
                }
            }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }
        public uint[] Read(string key, int pid, long startTicks)
        {
            IntPtr handle = OpenVerified(pid, startTicks, Query, false); if (handle == IntPtr.Zero) return null;
            try { return ReadState(handle, key); } finally { CloseHandle(handle); }
        }
        public bool CompareAndSet(string key, int pid, long startTicks, uint[] expected, uint[] desired, bool requireBackground)
        {
            BackgroundResourceRules.Validate(key, expected); BackgroundResourceRules.Validate(key, desired);
            IntPtr handle = OpenVerified(pid, startTicks, Query | Set, requireBackground); if (handle == IntPtr.Zero) return false;
            try
            {
                if (!ReadState(handle, key).SequenceEqual(expected)) return false;
                if (requireBackground)
                {
                    using (var process = Process.GetProcessById(pid))
                        if (process.StartTime.ToUniversalTime().Ticks != startTicks || WindowsBackgroundProcessSource.IsForegroundFamily(process.ProcessName) || IsSuspended(process)) return false;
                }
                if (key == "background-cpu") Check(SetPriorityClass(handle, desired[0]));
                else if (key == "background-memory") { var state = new MemoryState { Priority = desired[0] }; Check(WriteMemory(handle, 0, ref state, 4)); }
                else { var state = new PowerState { Version = desired[0], ControlMask = desired[1], StateMask = desired[2] }; Check(WritePower(handle, 4, ref state, 12)); }
                return true;
            }
            finally { CloseHandle(handle); }
        }
        private static IntPtr OpenVerified(int pid, long startTicks, uint rights, bool background)
        {
            try
            {
                using (var process = Process.GetProcessById(pid))
                {
                    if (!TargetSession(process) || process.StartTime.ToUniversalTime().Ticks != startTicks || !TweakCatalog.IsKnownApp(process.ProcessName)) return IntPtr.Zero;
                    string image = process.MainModule.FileName;
                    if (image.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return IntPtr.Zero;
                    if (background && (!WindowsSystem.CanManage(process, true) || WindowsBackgroundProcessSource.IsForegroundFamily(process.ProcessName) || IsSuspended(process))) return IntPtr.Zero;
                }
            }
            catch (ArgumentException) { return IntPtr.Zero; }
            catch (InvalidOperationException) { return IntPtr.Zero; }
            IntPtr handle = OpenProcess(rights, false, pid);
            if (handle == IntPtr.Zero) { int error = Marshal.GetLastWin32Error(); if (error == 87 || error == 1168) return IntPtr.Zero; throw new Win32Exception(error, "Background app policy access was denied."); }
            try
            {
                long created, exited, kernel, user;
                if (!GetProcessTimes(handle, out created, out exited, out kernel, out user)) throw new Win32Exception(Marshal.GetLastWin32Error());
                if (DateTime.FromFileTimeUtc(created).Ticks != startTicks) { CloseHandle(handle); return IntPtr.Zero; }
                return handle;
            }
            catch { CloseHandle(handle); throw; }
        }
        private static bool TargetSession(Process process)
        {
            using (var current = Process.GetCurrentProcess())
                return process.Id != current.Id && current.SessionId != 0 && process.SessionId == current.SessionId && !WindowsSystem.IsProtectedName(process.ProcessName);
        }
        private static bool IsSuspended(Process process)
        {
            bool found = false;
            foreach (ProcessThread thread in process.Threads) using (thread)
            { if (thread.ThreadState == System.Diagnostics.ThreadState.Terminated) continue; found = true; if (thread.ThreadState != System.Diagnostics.ThreadState.Wait || thread.WaitReason != ThreadWaitReason.Suspended) return false; }
            return found;
        }
        private static uint[] ReadState(IntPtr handle, string key)
        {
            uint[] result;
            if (key == "background-cpu") { uint priority = GetPriorityClass(handle); if (priority == 0) throw new Win32Exception(Marshal.GetLastWin32Error()); result = new[] { priority }; }
            else if (key == "background-memory") { var state = new MemoryState(); Check(ReadMemory(handle, 0, ref state, 4)); result = new[] { state.Priority }; }
            else { var state = new PowerState { Version = 1u }; Check(ReadPower(handle, 4, ref state, 12)); result = new[] { state.Version, state.ControlMask, state.StateMask }; }
            BackgroundResourceRules.Validate(key, result); return result;
        }
        private static void Check(bool success)
        {
            if (success) return;
            int error = Marshal.GetLastWin32Error();
            if (error == 87 || error == 50) throw new NotSupportedException("This Windows process does not support the selected background resource policy.");
            throw new Win32Exception(error, "Windows refused the background resource policy.");
        }
    }
}
