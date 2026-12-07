using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace LawmurfTweaks
{
    public sealed class GameProcessSnapshot
    {
        public int Pid { get; set; }
        public long StartTicks { get; set; }
        public string Executable { get; set; }
    }
    public sealed class RunningGame
    {
        public Game Game { get; set; }
        public List<GameProcessSnapshot> Processes { get; set; }
        public bool Foreground { get; set; }
        public List<int> Pids { get { return Processes.Select(p => p.Pid).ToList(); } }
        public string InstanceKey
        {
            get
            {
                var first = Processes.OrderBy(p => p.StartTicks).ThenBy(p => p.Pid).First();
                return Path.GetFullPath(Game.Executable).ToUpperInvariant() + "|" + first.Pid + "@" + first.StartTicks;
            }
        }
    }
    public sealed class GameDetectionSnapshot
    {
        public List<RunningGame> Games { get; set; }
        // Saved games whose executable is a protected Windows or system program. They never start a session.
        public List<RunningGame> SkippedProtected { get; set; }
        public GameDetectionSnapshot() { Games = new List<RunningGame>(); SkippedProtected = new List<RunningGame>(); }
        public List<GameProcessSnapshot> AllProcesses { get { return Games.SelectMany(game => game.Processes).ToList(); } }
        public List<int> AllPids { get { return AllProcesses.Select(process => process.Pid).Distinct().ToList(); } }
    }
    public static class GameDetector
    {
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref uint size);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetProcessTimes(IntPtr process, out long created, out long exited, out long kernel, out long user);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        internal const string ProcessChanged = "skipped (game process changed)";

        internal static bool MatchesProcess(long expectedTicks, string expectedPath, long ticks, string path)
        {
            return expectedTicks > 0 && ticks == expectedTicks &&
                (expectedPath == null || (!String.IsNullOrWhiteSpace(path) && SamePath(expectedPath, path)));
        }

        internal static string ReadImagePath(IntPtr handle)
        {
            var path = new StringBuilder(32768); uint size = (uint)path.Capacity;
            if (!QueryFullProcessImageName(handle, 0, path, ref size))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "The game process could not be identified.");
            return path.ToString();
        }

        public static bool IsGameForeground(IEnumerable<int> pids)
        {
            uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid);
            return pid != 0 && pids.Contains((int)pid);
        }
        public static GameDetectionSnapshot Capture(IEnumerable<Game> configured)
        {
            var games = configured.Where(g => !String.IsNullOrEmpty(g.Executable)).ToList();
            var names = new HashSet<string>(GameProfiles.ExecutableNames, StringComparer.OrdinalIgnoreCase);
            foreach (var game in games) names.Add(game.ProcessName);
            uint foreground; GetWindowThreadProcessId(GetForegroundWindow(), out foreground);
            var processes = new List<GameProcessSnapshot>(); int session;
            using (var self = Process.GetCurrentProcess()) session = self.SessionId;
            foreach (var process in Process.GetProcesses()) using (process)
            {
                try
                {
                    if (!names.Contains(process.ProcessName) || process.SessionId != session) continue;
                    IntPtr handle = OpenProcess(0x1000, false, process.Id); if (handle == IntPtr.Zero) continue;
                    try
                    {
                        var path = new StringBuilder(32768); uint size = (uint)path.Capacity; long created, exited, kernel, user;
                        if (!QueryFullProcessImageName(handle, 0, path, ref size) || !GetProcessTimes(handle, out created, out exited, out kernel, out user)) continue;
                        processes.Add(new GameProcessSnapshot { Pid = process.Id, StartTicks = DateTime.FromFileTimeUtc(created).Ticks, Executable = path.ToString() });
                    }
                    finally { CloseHandle(handle); }
                }
                catch (Exception e) { if (!(e is InvalidOperationException || e is ArgumentException || e is System.ComponentModel.Win32Exception || e is NotSupportedException)) throw; }
            }
            return Match(processes, games, (int)foreground);
        }
        public static GameDetectionSnapshot Match(IEnumerable<GameProcessSnapshot> processes, IEnumerable<Game> configured, int foregroundPid)
        {
            var result = new GameDetectionSnapshot(); var tracked = configured.Where(g => !String.IsNullOrWhiteSpace(g.Executable)).ToList();
            foreach (var process in processes)
            {
                if (String.IsNullOrWhiteSpace(process.Executable) || process.Pid <= 0 || process.StartTicks <= 0) continue;
                string path;
                try { path = Path.GetFullPath(process.Executable); } catch (ArgumentException) { continue; } catch (NotSupportedException) { continue; }
                var game = tracked.FirstOrDefault(g => SamePath(g.Executable, path)) ?? GameProfiles.RecogniseExecutable(path);
                if (game == null) continue;
                // A saved cmd.exe (or any protected program) would match every unrelated copy, so skip the whole session.
                var bucket = GameLibrary.IsProtectedExecutable(path) ? result.SkippedProtected : result.Games;
                var entry = bucket.FirstOrDefault(g => SamePath(g.Game.Executable, path));
                if (entry == null) { entry = new RunningGame { Game = game, Processes = new List<GameProcessSnapshot>() }; bucket.Add(entry); }
                if (!entry.Processes.Any(p => p.Pid == process.Pid)) entry.Processes.Add(process);
                if (process.Pid == foregroundPid) entry.Foreground = true;
            }
            result.Games = result.Games.OrderBy(g => g.Game.Executable, StringComparer.OrdinalIgnoreCase).ToList(); return result;
        }
        private static bool SamePath(string left, string right)
        { try { return String.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase); } catch { return false; } }
    }
    public sealed class GameSelectionState
    {
        private int version, misses;
        private bool closed;
        private readonly HashSet<string> suppressed = new HashSet<string>(StringComparer.Ordinal);
        public RunningGame Current { get; private set; }
        public int Version { get { return version; } }
        public bool ConfirmedExit { get { return misses >= 2; } }
        public bool IsSuppressed { get { return Current != null && suppressed.Contains(Current.InstanceKey); } }
        public void Invalidate() { version++; }
        public bool Accepts(int token) { return !closed && token == version; }
        public void Close() { closed = true; Invalidate(); }
        public void SuppressCurrent() { if (Current != null) suppressed.Add(Current.InstanceKey); Invalidate(); }
        public void ResumeCurrent() { if (Current != null) suppressed.Remove(Current.InstanceKey); Invalidate(); }
        public void ClearSuppression() { suppressed.Clear(); Invalidate(); }
        public void Observe(GameDetectionSnapshot snapshot)
        {
            if (closed) return;
            if (snapshot.Games.Count == 0)
            {
                misses++; if (misses >= 2) { Current = null; suppressed.Clear(); } return;
            }
            misses = 0;
            Current = snapshot.Games.FirstOrDefault(g => g.Foreground)
                ?? (Current == null ? null : snapshot.Games.FirstOrDefault(g => g.InstanceKey == Current.InstanceKey))
                ?? snapshot.Games.First();
        }
    }
}
