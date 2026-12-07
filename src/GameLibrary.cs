using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace LawmurfTweaks
{
    public static class GameLibrary
    {
        public static string VdfValue(string text, string key)
        {
            var m = Regex.Match(text, "\"" + Regex.Escape(key) + "\"\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.Replace("\\\\", "\\") : "";
        }
        public static List<Game> Discover()
        {
            var found = new List<Game>();
            var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
            try { var p = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string; if (!String.IsNullOrEmpty(p)) roots.Add(p.Replace('/', '\\')); } catch { }
            foreach (string root in roots.ToList())
            {
                string folders = Path.Combine(root, "steamapps", "libraryfolders.vdf");
                try
                {
                    if (File.Exists(folders)) foreach (Match m in Regex.Matches(File.ReadAllText(folders), "\"path\"\\s*\"([^\"]+)\"")) roots.Add(m.Groups[1].Value.Replace("\\\\", "\\"));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            foreach (string root in roots)
            {
                string apps = Path.Combine(root, "steamapps");
                try
                {
                    if (!Directory.Exists(apps)) continue;
                    foreach (string file in Directory.GetFiles(apps, "appmanifest_*.acf"))
                    {
                        string text = File.ReadAllText(file), id = VdfValue(text, "appid"), name = VdfValue(text, "name"), dir = VdfValue(text, "installdir");
                        int number;
                        if (!Int32.TryParse(id, out number) || number <= 0 || String.IsNullOrWhiteSpace(name) || String.IsNullOrWhiteSpace(dir)) continue;
                        string baseDir = Path.GetFullPath(Path.Combine(apps, "common")) + Path.DirectorySeparatorChar;
                        string install = Path.GetFullPath(Path.Combine(baseDir, dir));
                        if (!install.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(install)) continue;
                        found.Add(new Game { Id = "steam-" + id, Name = name, Platform = "Steam", LaunchUri = "steam://rungameid/" + number, Executable = FindExe(install) });
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            string epic = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
            try
            {
                if (Directory.Exists(epic)) foreach (string file in Directory.GetFiles(epic, "*.item"))
                {
                    try
                    {
                        var item = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(file));
                        string name = Get(item, "DisplayName"), dir = Get(item, "InstallLocation"), exe = Get(item, "LaunchExecutable"), id = Get(item, "AppName");
                        if (String.IsNullOrEmpty(name) || String.IsNullOrEmpty(dir) || String.IsNullOrEmpty(id)) continue;
                        string full = Path.GetFullPath(Path.Combine(dir, exe));
                        if (!full.StartsWith(Path.GetFullPath(dir).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) continue;
                        string tracking = full;
                        if (Path.GetFileNameWithoutExtension(full).IndexOf("launcher", StringComparison.OrdinalIgnoreCase) >= 0) tracking = FindExe(dir) ?? full;
                        found.Add(new Game { Id = "epic-" + id, Name = name, Platform = "Epic Games", Executable = File.Exists(tracking) ? tracking : null,
                            LaunchUri = "com.epicgames.launcher://apps/" + Uri.EscapeDataString(id) + "?action=launch&silent=true" });
                    }
                    catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException)) throw; }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return found.GroupBy(g => g.Id).Select(g => g.First()).OrderBy(g => g.Name).ToList();
        }
        private static string Get(Dictionary<string, object> d, string key) { object o; return d.TryGetValue(key, out o) ? Convert.ToString(o) : ""; }
        private static string FindExe(string root)
        {
            var files = new List<FileInfo>(); var stack = new Stack<Tuple<string, int>>(); stack.Push(Tuple.Create(root, 0));
            while (stack.Count > 0 && files.Count < 500)
            {
                var next = stack.Pop();
                try
                {
                    if ((File.GetAttributes(next.Item1) & FileAttributes.ReparsePoint) != 0) continue;
                    foreach (string file in Directory.GetFiles(next.Item1, "*.exe"))
                    {
                        string lower = file.ToLowerInvariant();
                        if (!new[] { "unins", "redist", "crash", "setup", "install", "anticheat", "vc_redist", "unitycrash", "launcher", "report" }.Any(lower.Contains)) files.Add(new FileInfo(file));
                    }
                    if (next.Item2 < 3) foreach (string sub in Directory.GetDirectories(next.Item1)) stack.Push(Tuple.Create(sub, next.Item2 + 1));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return files.OrderByDescending(f => f.Length).Select(f => f.FullName).FirstOrDefault();
        }
        // Same rule X1 uses for priority: protected names (cmd, explorer, launchers…) and anything in the Windows folder.
        public static bool IsProtectedExecutable(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) return false;
            try { return WindowsSystem.IsProtectedGameProcess(Path.GetFileNameWithoutExtension(path), path); }
            catch (ArgumentException) { return true; }
            catch (NotSupportedException) { return true; }
        }
        public static string ProtectedGameRefusal(string path)
        {
            return IsProtectedExecutable(path)
                ? Path.GetFileName(path) + " is a Windows or system program, so it can't be added as a game. Choose the game's own .exe instead."
                : null;
        }
        public static string ProtectedSkipNotice(RunningGame game, GameProcessSnapshot process)
        {
            return "Skipped " + Path.GetFileName(game.Game.Executable) + " (process " + process.Pid + "): it is a protected Windows or system program saved as a game, so no boost session was started. Remove it from Games.";
        }
        // One notice per protected process instance (pid + start time), not one per detection tick.
        public static List<string> NewProtectedSkipNotices(GameDetectionSnapshot snapshot, ISet<string> logged)
        {
            var notices = new List<string>();
            foreach (var skipped in snapshot.SkippedProtected)
                foreach (var process in skipped.Processes)
                    if (logged.Add(process.Pid + "@" + process.StartTicks)) notices.Add(ProtectedSkipNotice(skipped, process));
            return notices;
        }
        public static List<int> RunningPids(IEnumerable<Game> games)
        {
            var pids = new HashSet<int>();
            foreach (var game in games.Where(g => !String.IsNullOrEmpty(g.Executable)))
            {
                foreach (var p in Process.GetProcessesByName(game.ProcessName)) using (p)
                {
                    try { if (String.Equals(Path.GetFullPath(p.MainModule.FileName), Path.GetFullPath(game.Executable), StringComparison.OrdinalIgnoreCase)) pids.Add(p.Id); }
                    catch { }
                }
            }
            return pids.ToList();
        }
        public static bool IsRunning(Game game) { return RunningPids(new[] { game }).Count > 0; }
        public static void Launch(Game game)
        {
            if (!String.IsNullOrEmpty(game.LaunchUri) && (game.LaunchUri.StartsWith("steam://rungameid/", StringComparison.Ordinal) || game.LaunchUri.StartsWith("com.epicgames.launcher://apps/", StringComparison.Ordinal)))
                Process.Start(new ProcessStartInfo(game.LaunchUri) { UseShellExecute = true });
            else
            {
                if (String.IsNullOrEmpty(game.Executable) || !File.Exists(game.Executable) || !String.Equals(Path.GetExtension(game.Executable), ".exe", StringComparison.OrdinalIgnoreCase)) throw new FileNotFoundException("Choose this game's executable again.");
                Process.Start(new ProcessStartInfo(game.Executable) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(game.Executable) });
            }
        }
    }
}
