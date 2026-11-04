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
        public static bool SameFamily(string first, string second)
        {
            if (String.Equals(first, second, StringComparison.OrdinalIgnoreCase)) return true;
            return TweakCatalog.Options.Any(o => o.ProcessNames != null && o.ProcessNames.Contains(first, StringComparer.OrdinalIgnoreCase) && o.ProcessNames.Contains(second, StringComparer.OrdinalIgnoreCase));
        }
        public static List<BackgroundProcessSnapshot> Select(IEnumerable<BackgroundProcessSnapshot> processes, Preferences options, IEnumerable<int> gamePids)
        {
            var snapshot = processes.ToList(); var games = new HashSet<int>(gamePids);
            var selected = new HashSet<string>(options.BackgroundApps, StringComparer.OrdinalIgnoreCase);
            var kept = snapshot.Where(p => p.Foreground || (options.BackgroundOnly && p.Visible) || games.Contains(p.Pid)).Select(p => p.Name).ToArray();
            return snapshot.Where(p => p.Pid > 0 && p.StartTicks > 0 && p.Manageable && selected.Contains(p.Name)
                && !WindowsSystem.IsProtectedName(p.Name) && !games.Contains(p.Pid)
                && !kept.Any(name => SameFamily(p.Name, name)))
                .GroupBy(p => p.Pid + "@" + p.StartTicks).Select(g => g.First()).ToList();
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
            // One process snapshot per pass, rather than one full enumeration
            // for every selected executable name.
            foreach (var process in Process.GetProcesses()) using (process)
            {
                try
                {
                    string name = process.ProcessName;
                    if (!selected.Contains(name)) continue;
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
