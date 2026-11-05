using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace LawmurfTweaks
{
    public sealed class BackgroundProcessSnapshot
    {
        public int Pid { get; set; }
        public long StartTicks { get; set; }
        public string Name { get; set; }
        public bool Visible { get; set; }
        public bool Foreground { get; set; }
        public bool Manageable { get; set; }
    }
    public interface IBackgroundProcessSource
    { List<BackgroundProcessSnapshot> Capture(IEnumerable<string> names); }
    public static class BackgroundAppPolicy
    {
        private static readonly Lazy<Dictionary<string, string>> Families = new Lazy<Dictionary<string, string>>(() => {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var option in TweakCatalog.Options.Where(o => o.ProcessNames != null))
                foreach (string alias in option.ProcessNames) result[alias] = option.ProcessName;
            return result;
        });
        public static string FamilyKey(string name)
        {
            if (String.IsNullOrEmpty(name)) return "";
            string family; return Families.Value.TryGetValue(name, out family) ? family : name;
        }
        public static bool SameFamily(string first, string second)
        {
            return String.Equals(FamilyKey(first), FamilyKey(second), StringComparison.OrdinalIgnoreCase);
        }
        public static List<BackgroundProcessSnapshot> Select(IEnumerable<BackgroundProcessSnapshot> processes, Preferences options, IEnumerable<int> gamePids)
        { return SelectCore(processes, options.BackgroundApps, options.BackgroundOnly, gamePids); }
        public static List<BackgroundProcessSnapshot> SelectResources(IEnumerable<BackgroundProcessSnapshot> processes, Preferences options, IEnumerable<int> gamePids)
        { return SelectCore(processes, options.BackgroundResourceApps, false, gamePids); }
        private static List<BackgroundProcessSnapshot> SelectCore(IEnumerable<BackgroundProcessSnapshot> processes, IEnumerable<string> names, bool backgroundOnly, IEnumerable<int> gamePids)
        {
            var snapshot = processes.ToList(); var games = new HashSet<int>(gamePids);
            var selected = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            var kept = new HashSet<string>(snapshot.Where(p => p.Foreground || (backgroundOnly && p.Visible) || games.Contains(p.Pid)).Select(p => FamilyKey(p.Name)), StringComparer.OrdinalIgnoreCase);
            var identities = new HashSet<string>(); var result = new List<BackgroundProcessSnapshot>();
            foreach (var process in snapshot)
            {
                if (process.Pid <= 0 || process.StartTicks <= 0 || !process.Manageable || !selected.Contains(process.Name)
                    || WindowsSystem.IsProtectedName(process.Name) || games.Contains(process.Pid) || kept.Contains(FamilyKey(process.Name))) continue;
                if (identities.Add(process.Pid + "@" + process.StartTicks)) result.Add(process);
            }
            return result;
        }
    }
    public sealed class WindowsBackgroundProcessSource : IBackgroundProcessSource
    {
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        public List<BackgroundProcessSnapshot> Capture(IEnumerable<string> names)
        {
            var selected = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            var result = new List<BackgroundProcessSnapshot>(); if (selected.Count == 0) return result;
            uint foreground; GetWindowThreadProcessId(GetForegroundWindow(), out foreground);
            int session; using (var current = Process.GetCurrentProcess()) session = current.SessionId;
            // One process snapshot per pass, rather than one full enumeration
            // for every selected executable name.
            foreach (var process in Process.GetProcesses()) using (process)
            {
                try
                {
                    string name = process.ProcessName;
                    if (!selected.Contains(name) || process.SessionId != session) continue;
                    var window = process.MainWindowHandle;
                    result.Add(new BackgroundProcessSnapshot { Pid = process.Id, StartTicks = process.StartTime.ToUniversalTime().Ticks,
                        Name = name, Foreground = process.Id == foreground, Visible = window != IntPtr.Zero && IsWindowVisible(window),
                        Manageable = WindowsSystem.CanManage(process, TweakCatalog.IsKnownApp(name)) });
                }
                catch (Exception e)
                { if (!(e is InvalidOperationException || e is ArgumentException || e is System.ComponentModel.Win32Exception || e is NotSupportedException)) throw; }
            }
            return result;
        }
        public static bool IsForegroundFamily(string name)
        {
            uint foreground; GetWindowThreadProcessId(GetForegroundWindow(), out foreground);
            if (foreground == 0) return false;
            try { using (var process = Process.GetProcessById((int)foreground)) return BackgroundAppPolicy.SameFamily(name, process.ProcessName); }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (System.ComponentModel.Win32Exception) { return true; }
        }
    }
}
