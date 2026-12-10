using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace Lawmurf.Setup
{
    public sealed class WindowsIntegration : IInstallIntegration
    {
        private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\LawmurfTweaks";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private sealed class ValueSnapshot { public object Value; public RegistryValueKind Kind; }
        private sealed class Snapshot
        {
            public bool KeyExisted;
            public Dictionary<string, ValueSnapshot> Values = new Dictionary<string, ValueSnapshot>();
            public Dictionary<string, byte[]> Links = new Dictionary<string, byte[]>();
            public ValueSnapshot Startup;
        }
        public static void CheckSystem()
        {
            if (!Environment.Is64BitOperatingSystem || Environment.OSVersion.Platform != PlatformID.Win32NT || Environment.OSVersion.Version.Major < 10)
                throw new NotSupportedException("LAWMURF Tweaks requires 64-bit Windows 10 or Windows 11.");
            using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
                if (key == null || Convert.ToInt32(key.GetValue("Release", 0)) < 528040) throw new NotSupportedException("Install Microsoft .NET Framework 4.8, then run setup again.");
        }
        public object Capture(string root)
        {
            var state = new Snapshot();
            using (var key = Registry.CurrentUser.OpenSubKey(UninstallKey))
            {
                if (key != null)
                {
                    if (!SamePath(Convert.ToString(key.GetValue("InstallLocation", "")), root) || Convert.ToString(key.GetValue("InstallerProductId", "")) != InstallIdentity.ProductId)
                        throw new IOException("Another app owns this uninstall registration. Setup made no changes.");
                    if (key.SubKeyCount != 0) throw new IOException("Unexpected uninstall registration subkeys. Setup made no changes.");
                    state.KeyExisted = true;
                    foreach (string name in key.GetValueNames()) state.Values[name] = new ValueSnapshot { Value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames), Kind = key.GetValueKind(name) };
                }
            }
            foreach (string path in ShortcutPaths())
            {
                InstallSafety.NoReparse(path);
                if (File.Exists(path) && !SamePath(ShortcutTarget(path), Path.Combine(root, InstallIdentity.AppFile))) throw new IOException("A different shortcut already uses the name LAWMURF Tweaks. Rename that shortcut before installing.");
                state.Links[path] = File.Exists(path) ? File.ReadAllBytes(path) : null;
            }
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
            {
                if (key != null && key.GetValueNames().Contains("LawmurfTweaks")) state.Startup = new ValueSnapshot { Value = key.GetValue("LawmurfTweaks", null, RegistryValueOptions.DoNotExpandEnvironmentNames), Kind = key.GetValueKind("LawmurfTweaks") };
            }
            return state;
        }
        public void Register(string root, string version, InstallChoices choices, long bytes)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                key.SetValue("InstallerProductId", InstallIdentity.ProductId); key.SetValue("InstallLocation", root);
                key.SetValue("DisplayName", "LAWMURF Tweaks"); key.SetValue("DisplayVersion", version); key.SetValue("Publisher", "LAWMURF");
                key.SetValue("DisplayIcon", Path.Combine(root, InstallIdentity.AppFile));
                key.SetValue("UninstallString", Quote(Path.Combine(root, InstallIdentity.UninstallerFile)) + " --uninstall");
                key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd")); key.SetValue("EstimatedSize", checked((int)Math.Max(1, (bytes + 1023) / 1024)), RegistryValueKind.DWord);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord); key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
            string[] links = ShortcutPaths();
            SetShortcut(links[0], root, choices.StartMenu); SetShortcut(links[1], root, choices.Desktop);
        }
        public void Remove(string root)
        {
            EnsureNoPendingRecovery();
            using (var key = Registry.CurrentUser.OpenSubKey(UninstallKey))
                if (key == null || Convert.ToString(key.GetValue("InstallerProductId", "")) != InstallIdentity.ProductId || !SamePath(Convert.ToString(key.GetValue("InstallLocation", "")), root) || key.SubKeyCount != 0)
                    throw new IOException("The uninstall registration changed. No registration was removed.");
            foreach (string path in ShortcutPaths())
            {
                InstallSafety.NoReparse(path);
                if (File.Exists(path) && SamePath(ShortcutTarget(path), Path.Combine(root, InstallIdentity.AppFile))) File.Delete(path);
            }
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true))
                if (key != null && CommandTargets(Convert.ToString(key.GetValue("LawmurfTweaks", "")), Path.Combine(root, InstallIdentity.AppFile))) key.DeleteValue("LawmurfTweaks", false);
            Registry.CurrentUser.DeleteSubKey(UninstallKey, false);
        }
        public void Restore(string root, object value)
        {
            var state = (Snapshot)value;
            if (state.KeyExisted)
            {
                using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey))
                {
                    foreach (string current in key.GetValueNames()) if (!state.Values.ContainsKey(current)) key.DeleteValue(current, false);
                    foreach (var previous in state.Values) key.SetValue(previous.Key, previous.Value.Value, previous.Value.Kind);
                }
            }
            else
            {
                using (var key = Registry.CurrentUser.OpenSubKey(UninstallKey))
                    if (key != null && (Convert.ToString(key.GetValue("InstallerProductId", "")) != InstallIdentity.ProductId || key.SubKeyCount != 0)) throw new IOException("Cannot restore a registration now owned by another app.");
                Registry.CurrentUser.DeleteSubKey(UninstallKey, false);
            }
            foreach (var link in state.Links)
            {
                InstallSafety.NoReparse(link.Key);
                if (link.Value == null) { if (File.Exists(link.Key) && SamePath(ShortcutTarget(link.Key), Path.Combine(root, InstallIdentity.AppFile))) File.Delete(link.Key); }
                else InstallSafety.Write(link.Key, link.Value);
            }
            if (state.Startup != null)
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    object current = key.GetValue("LawmurfTweaks");
                    if (current == null || CommandTargets(Convert.ToString(current), Path.Combine(root, InstallIdentity.AppFile))) key.SetValue("LawmurfTweaks", state.Startup.Value, state.Startup.Kind);
                }
            }
        }
        public string RevertAppSettings(string root)
        {
            string app = Path.Combine(root, InstallIdentity.AppFile);
            if (!File.Exists(app)) return null;
            var start = new ProcessStartInfo(app, "--revert-gpu-preferences --installed") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = root };
            using (var request = Process.Start(start))
            {
                if (request == null || !request.WaitForExit(15000)) return "Some per-game graphics preferences may not have been put back. Check Settings > System > Display > Graphics.";
                return request.ExitCode == 0 ? null : "Some per-game graphics preferences weren't put back. Check Settings > System > Display > Graphics; details are in the app's activity log.";
            }
        }
        public void EnsureAppClosed(string root)
        {
            string app = Path.Combine(root, InstallIdentity.AppFile);
            if (!File.Exists(app)) return;
            var before = FindProcesses(app);
            if (before.Count == 0) { EnsureNoPendingRecovery(); return; }
            foreach (var process in before) process.Dispose();
            var start = new ProcessStartInfo(app, "--shutdown --installed") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = root };
            using (var request = Process.Start(start))
            {
                if (request == null || !request.WaitForExit(5000) || request.ExitCode != 0) throw new IOException(AdministratorExitAdvice);
            }
            var deadline = DateTime.UtcNow.AddSeconds(20);
            do
            {
                var remaining = FindProcesses(app); bool clear = remaining.Count == 0; foreach (var process in remaining) process.Dispose();
                if (clear) { EnsureNoPendingRecovery(); return; }
                Thread.Sleep(200);
            } while (DateTime.UtcNow < deadline);
            throw new IOException("The app is still running or has pending restoration. Open it from the tray, restore and exit, then retry. Setup did not replace or remove its files.");
        }
        private static void EnsureNoPendingRecovery()
        {
            if (File.Exists(Path.Combine(InstallIdentity.UserDataDirectory, "boost-journal.json")))
                throw new IOException("A booster recovery record is still pending. Open LAWMURF Tweaks, restore its recorded changes and exit, then retry setup. Your recovery record has been kept.");
        }
        public const string AdministratorExitAdvice = "LAWMURF Tweaks didn't close when setup asked. If you restarted it as Administrator, open it and choose Exit app (or right-click its tray icon and exit), then retry. Setup hasn't changed anything.";
        private static List<Process> FindProcesses(string path)
        {
            var found = new List<Process>();
            foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)))
            {
                string image;
                try { image = ProcessImagePath(process); }
                catch (InvalidOperationException) { process.Dispose(); continue; }
                catch (System.ComponentModel.Win32Exception) { process.Dispose(); throw new IOException(AdministratorExitAdvice); }
                if (image != null && SamePath(image, path)) { found.Add(process); continue; }
                process.Dispose();
            }
            return found;
        }
        // Reads a process's program path with the limited query right, which standard-access setup still
        // has for the same user's app when it runs as Administrator (reading its modules is refused).
        public static string ProcessImagePath(Process process)
        {
            IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, process.Id);
            if (handle == IntPtr.Zero)
            {
                int error = Marshal.GetLastWin32Error();
                if (error == 87) throw new InvalidOperationException("The process has exited.");
                throw new System.ComponentModel.Win32Exception(error);
            }
            try
            {
                var buffer = new StringBuilder(32768); int size = buffer.Capacity;
                if (!QueryFullProcessImageName(handle, 0, buffer, ref size)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                return buffer.ToString(0, size);
            }
            finally { CloseHandle(handle); }
        }
        private const uint ProcessQueryLimitedInformation = 0x1000;
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr handle);
        public static bool CommandTargets(string command, string executable)
        {
            if (String.IsNullOrWhiteSpace(command)) return false;
            command = command.Trim(); string target;
            if (command[0] == '"') { int end = command.IndexOf('"', 1); if (end < 0) return false; target = command.Substring(1, end - 1); }
            else { int end = command.IndexOf(' '); target = end < 0 ? command : command.Substring(0, end); }
            return SamePath(target, executable);
        }
        public static string Quote(string value) { return "\"" + value.Replace("\"", "") + "\""; }
        private static bool SamePath(string first, string second)
        { try { return String.Equals(InstallSafety.Full(first), InstallSafety.Full(second), StringComparison.OrdinalIgnoreCase); } catch (Exception e) { if (e is ArgumentException || e is InvalidDataException || e is NotSupportedException) return false; throw; } }
        private static string[] ShortcutPaths()
        { return new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "LAWMURF Tweaks.lnk"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "LAWMURF Tweaks.lnk") }; }
        private static void SetShortcut(string path, string root, bool enabled)
        {
            InstallSafety.NoReparse(path); string app = Path.Combine(root, InstallIdentity.AppFile);
            if (!enabled) { if (File.Exists(path) && SamePath(ShortcutTarget(path), app)) File.Delete(path); return; }
            if (File.Exists(path) && !SamePath(ShortcutTarget(path), app)) throw new IOException("A shortcut with this name belongs to another program.");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            object instance = new ShellLink();
            try
            {
                var link = (IShellLinkW)instance; link.SetPath(app); link.SetArguments("--installed"); link.SetWorkingDirectory(root); link.SetDescription("LAWMURF Tweaks — game booster"); link.SetIconLocation(app, 0);
                ((IPersistFile)instance).Save(path, true);
            }
            finally { Marshal.FinalReleaseComObject(instance); }
        }
        private static string ShortcutTarget(string path)
        {
            object instance = new ShellLink();
            try { ((IPersistFile)instance).Load(path, 0); var value = new StringBuilder(32768); ((IShellLinkW)instance).GetPath(value, value.Capacity, IntPtr.Zero, 0); return value.ToString(); }
            finally { Marshal.FinalReleaseComObject(instance); }
        }
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] private class ShellLink { }
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int max, IntPtr data, uint flags);
            void GetIDList(out IntPtr id); void SetIDList(IntPtr id);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int max); void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int max); void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string path);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int max); void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetHotkey(out short key); void SetHotkey(short key); void GetShowCmd(out int command); void SetShowCmd(int command);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int max, out int index); void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved); void Resolve(IntPtr window, uint flags); void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
        }
    }
}
