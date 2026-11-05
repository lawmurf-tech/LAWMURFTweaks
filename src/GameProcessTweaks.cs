using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

namespace LawmurfTweaks
{
    public static class GameProcessTweakRules
    {
        public static uint[] HighQosValues(uint[] state)
        {
            Validate(state);
            if ((state[1] & 1u) != 0 && (state[2] & 1u) == 0) return null;
            var applied = (uint[])state.Clone();
            applied[1] |= 1u;
            applied[2] &= ~1u;
            return applied;
        }
        public static uint[] RestoreHighQosValues(uint[] current, uint[] original, uint[] applied)
        {
            Validate(current); Validate(original); Validate(applied);
            var expected = HighQosValues(original);
            if (expected == null || !expected.SequenceEqual(applied)) throw new InvalidDataException("Invalid game efficiency policy snapshots.");
            if ((current[1] & 1u) != (applied[1] & 1u) || (current[2] & 1u) != (applied[2] & 1u)) return null;
            var restored = (uint[])current.Clone();
            restored[1] = (current[1] & ~1u) | (original[1] & 1u);
            restored[2] = (current[2] & ~1u) | (original[2] & 1u);
            return restored;
        }
        internal static void Validate(uint[] state)
        {
            if (state == null) throw new ArgumentNullException("state");
            if (state.Length != 3 || state[0] != 1u) throw new ArgumentException("Invalid process power-throttling state.", "state");
        }
    }

    // Uses documented per-process Windows policy, without changing global power
    // throttling, timer resolution, affinity, security or anti-cheat settings.
    public static class GameProcessTweaks
    {
        private const uint QueryLimitedInformation = 0x1000, SetInformation = 0x0200;
        private const int ProcessPowerThrottling = 4;
        [StructLayout(LayoutKind.Sequential)] private struct PowerState
        { public uint Version, ControlMask, StateMask; }
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ProcessIdToSessionId(uint pid, out uint session);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetProcessTimes(IntPtr handle, out long created, out long exited, out long kernel, out long user);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetProcessInformation(IntPtr handle, int informationClass, ref PowerState information, uint size);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessInformation(IntPtr handle, int informationClass, ref PowerState information, uint size);

        public static TweakChange Prepare(int pid)
        {
            if (!IsTarget(pid, false)) throw new InvalidOperationException("Game process is outside the current interactive session.");
            IntPtr handle = Open(pid, QueryLimitedInformation, false);
            try
            {
                long started = StartTicks(handle);
                var original = Read(handle); var applied = GameProcessTweakRules.HighQosValues(original);
                if (applied == null) return null;
                var serializer = new JavaScriptSerializer();
                return new TweakChange { Key = "game-qos", Pid = pid, StartTicks = started, Original = serializer.Serialize(original), Applied = serializer.Serialize(applied) };
            }
            finally { CloseHandle(handle); }
        }
        public static void Apply(TweakChange change)
        {
            uint[] original, applied; Snapshots(change, out original, out applied);
            bool writeAttempted = false;
            try
            {
                if (!IsTarget(change.Pid, true)) { change.NoChange = true; return; }
                IntPtr handle = Open(change.Pid, QueryLimitedInformation | SetInformation, true);
                if (handle == IntPtr.Zero) { change.NoChange = true; return; }
                try
                {
                    if (StartTicks(handle) != change.StartTicks || !Read(handle).SequenceEqual(original)) { change.NoChange = true; return; }
                    writeAttempted = true; Write(handle, applied);
                }
                finally { CloseHandle(handle); }
            }
            finally { if (!writeAttempted) change.NoChange = true; }
        }
        public static void Restore(TweakChange change)
        {
            if (change != null && change.NoChange) return;
            uint[] original, applied; Snapshots(change, out original, out applied);
            if (!IsTarget(change.Pid, true)) return;
            // Check with query-only access first. If the game or user changed the
            // policy, restoration should not require write access to that process.
            IntPtr query = Open(change.Pid, QueryLimitedInformation, true);
            if (query == IntPtr.Zero) return;
            try { if (StartTicks(query) != change.StartTicks || GameProcessTweakRules.RestoreHighQosValues(Read(query), original, applied) == null) return; }
            finally { CloseHandle(query); }
            IntPtr handle = Open(change.Pid, QueryLimitedInformation | SetInformation, true);
            if (handle == IntPtr.Zero) return;
            try
            {
                if (StartTicks(handle) != change.StartTicks) return;
                var desired = GameProcessTweakRules.RestoreHighQosValues(Read(handle), original, applied);
                if (desired != null) Write(handle, desired);
            }
            finally { CloseHandle(handle); }
        }
        private static void Snapshots(TweakChange change, out uint[] original, out uint[] applied)
        {
            if (change == null) throw new ArgumentNullException("change");
            if (change.Key != "game-qos" || change.Pid <= 0 || change.StartTicks <= 0) throw new InvalidDataException("Invalid game efficiency recovery record.");
            var serializer = new JavaScriptSerializer();
            original = serializer.Deserialize<uint[]>(change.Original); applied = serializer.Deserialize<uint[]>(change.Applied);
            GameProcessTweakRules.Validate(original); GameProcessTweakRules.Validate(applied);
            var expected = GameProcessTweakRules.HighQosValues(original);
            if (expected == null || !expected.SequenceEqual(applied)) throw new InvalidDataException("Invalid game efficiency policy snapshots.");
        }
        private static bool IsTarget(int pid, bool allowExited)
        {
            if (pid <= 0 || (uint)pid == GetCurrentProcessId()) return false;
            uint targetSession, currentSession;
            if (!ProcessIdToSessionId(GetCurrentProcessId(), out currentSession)) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!ProcessIdToSessionId((uint)pid, out targetSession))
            {
                int error = Marshal.GetLastWin32Error();
                if (allowExited && IsGone(error)) return false;
                throw new Win32Exception(error, "The game process could not be verified.");
            }
            return currentSession != 0 && targetSession == currentSession;
        }
        private static IntPtr Open(int pid, uint rights, bool allowExited)
        {
            IntPtr handle = OpenProcess(rights, false, pid);
            if (handle != IntPtr.Zero) return handle;
            int error = Marshal.GetLastWin32Error();
            if (allowExited && IsGone(error)) return IntPtr.Zero;
            throw new Win32Exception(error, "Windows did not grant access to the game efficiency policy.");
        }
        private static bool IsGone(int error) { return error == 87 || error == 1168; }
        private static long StartTicks(IntPtr handle)
        {
            long created, exited, kernel, user;
            if (!GetProcessTimes(handle, out created, out exited, out kernel, out user)) throw new Win32Exception(Marshal.GetLastWin32Error());
            return DateTime.FromFileTimeUtc(created).Ticks;
        }
        private static uint[] Read(IntPtr handle)
        {
            var state = new PowerState { Version = 1u };
            if (!GetProcessInformation(handle, ProcessPowerThrottling, ref state, 12u))
            {
                int error = Marshal.GetLastWin32Error();
                if (error == 87 || error == 50) throw new NotSupportedException("This Windows version or game does not support the efficiency policy control.");
                throw new Win32Exception(error, "The game efficiency policy could not be read.");
            }
            var values = new[] { state.Version, state.ControlMask, state.StateMask }; GameProcessTweakRules.Validate(values); return values;
        }
        private static void Write(IntPtr handle, uint[] values)
        {
            GameProcessTweakRules.Validate(values);
            var state = new PowerState { Version = values[0], ControlMask = values[1], StateMask = values[2] };
            if (!SetProcessInformation(handle, ProcessPowerThrottling, ref state, 12u)) throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows refused the game efficiency policy change.");
        }
    }
}
