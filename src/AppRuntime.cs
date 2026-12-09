using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace LawmurfTweaks
{
    public static class AppRuntime
    {
        public const string StartupValueName = "LawmurfTweaks";
        public const string MaintenanceMutexName = @"Local\LawmurfTweaks.SetupMaintenance";
        public static string ResolveDataDirectory(string[] args, string applicationDirectory = null)
        {
            args = args ?? new string[0];
            for (int i = 0; i < args.Length; i++)
                if (String.Equals(args[i], "--data-dir", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 >= args.Length || String.IsNullOrWhiteSpace(args[i + 1])) throw new ArgumentException("--data-dir needs a folder path.");
                    return Path.GetFullPath(args[i + 1]);
                }
            string directory = applicationDirectory ?? AppDomain.CurrentDomain.BaseDirectory;
            bool installed = args.Any(a => String.Equals(a, "--installed", StringComparison.OrdinalIgnoreCase)) || File.Exists(Path.Combine(directory, "installed.json"));
            return installed ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LawmurfTweaks", "Data") : Path.Combine(Path.GetFullPath(directory), "Data");
        }
        public static bool CanStartHidden(bool requested, AppData data)
        { return requested && data != null && data.SetupCompleted && data.ModesConfigured && data.Desktop != null && data.Desktop.RunInBackground; }
        public static bool ShouldStartHidden(bool requested, AppData data, bool openWindow)
        { return !openWindow && CanStartHidden(requested || (data != null && data.Desktop != null && data.Desktop.StartMinimized), data); }
        internal static string ActivePowerLabel(IBoostSystem system)
        {
            string guid = system.GetPowerScheme();
            string name = WindowsSystem.PowerName(guid);
            var names = system as IPowerSchemeNames;
            return name == "Custom plan" && names != null ? (names.GetPowerSchemeName(guid) ?? name) : name;
        }
        public static bool ShouldHideOnClose(bool setupCompleted, bool runInBackground, bool trayAvailable, bool exitRequested)
        { return setupCompleted && runInBackground && trayAvailable && !exitRequested; }
        // Setup's --shutdown must always close: a pending recovery record stays on disk for the next start instead of pausing the exit.
        public static bool ExitMustPause(bool externalExit, bool restorePending, bool restartAllowsPending)
        { return restorePending && !externalExit && !restartAllowsPending; }
        // An exit requested by setup never brings the window to the front, whatever state the app is in.
        public static bool ShowWindowOnExitProblem(bool externalExit) { return !externalExit; }
        internal static string CloseRecoveryMessage(bool restorePending)
        {
            return restorePending ? "Booster closed with a recovery record still pending. The record was kept for the next start."
                : "Booster closed. No recovery record is pending.";
        }
        internal static bool ProcessIdentityMayBeAlive(int pid, long startTicks)
        {
            try
            {
                using (var process = Process.GetProcessById(pid))
                    return !process.HasExited && process.StartTime.ToUniversalTime().Ticks == startTicks;
            }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (Win32Exception) { return true; }
        }

        internal static void DeleteCompletedWatchdogMarker(Storage store, string marker)
        {
            if (marker == null || store.Exists("boost-journal.json")) return;
            try { store.Delete(marker); }
            catch (IOException error) { store.Log("Could not clear a completed recovery helper marker. " + error.Message); }
            catch (UnauthorizedAccessException error) { store.Log("Could not clear a completed recovery helper marker. " + error.Message); }
        }

        internal static void CleanupStaleWatchdogMarkers(Storage store, Func<int, long, bool> mayBeAlive)
        {
            if (store.Exists("boost-journal.json")) return;
            try
            {
                foreach (string path in Directory.EnumerateFiles(store.DirectoryPath, "watchdog-*.json", SearchOption.TopDirectoryOnly))
                {
                    string name = Path.GetFileName(path);
                    var identity = Path.GetFileNameWithoutExtension(path).Split('-');
                    int pid; long ticks;
                    if (identity.Length != 3 || identity[0] != "watchdog"
                        || !Int32.TryParse(identity[1], out pid) || pid <= 0 || !Int64.TryParse(identity[2], out ticks) || ticks <= 0
                        || name != "watchdog-" + pid + "-" + ticks + ".json" || mayBeAlive(pid, ticks)) continue;
                    try { store.Delete(name); }
                    catch (IOException error) { store.Log("Could not clear a stale recovery helper marker. " + error.Message); }
                    catch (UnauthorizedAccessException error) { store.Log("Could not clear a stale recovery helper marker. " + error.Message); }
                }
            }
            catch (IOException error) { store.Log("Could not check recovery helper markers. " + error.Message); }
            catch (UnauthorizedAccessException error) { store.Log("Could not check recovery helper markers. " + error.Message); }
        }
        public static string QuoteArgument(string value)
        {
            if (value == null) throw new ArgumentNullException("value");
            if (value.IndexOf('\0') >= 0 || value.IndexOf('\r') >= 0 || value.IndexOf('\n') >= 0) throw new ArgumentException("Invalid command argument.", "value");
            var result = new StringBuilder("\""); int slashes = 0;
            foreach (char character in value)
            {
                if (character == '\\') { slashes++; continue; }
                if (character == '"') { result.Append('\\', slashes * 2 + 1); result.Append(character); slashes = 0; continue; }
                result.Append('\\', slashes); slashes = 0; result.Append(character);
            }
            result.Append('\\', slashes * 2); result.Append('"'); return result.ToString();
        }
        public static string StartupCommand(string executable, string dataDirectory, AppDesktopPreferences preferences)
        {
            if (preferences == null) throw new ArgumentNullException("preferences");
            string command = QuoteArgument(Path.GetFullPath(executable)) + " --startup --data-dir " + QuoteArgument(Path.GetFullPath(dataDirectory));
            if (preferences.StartMinimized && preferences.RunInBackground) command += " --background";
            return command;
        }
        public static void ConfigureStartup(AppDesktopPreferences preferences, string executable, string dataDirectory)
        {
            if (preferences == null) throw new ArgumentNullException("preferences");
            const string keyName = @"Software\Microsoft\Windows\CurrentVersion\Run";
            if (preferences.StartWithWindows)
            {
                using (var key = Registry.CurrentUser.CreateSubKey(keyName))
                {
                    if (key == null) throw new IOException("Windows sign-in startup settings are unavailable.");
                    key.SetValue(StartupValueName, StartupCommand(executable, dataDirectory, preferences), RegistryValueKind.String);
                }
            }
            else
            {
                bool owned;
                using (var key = Registry.CurrentUser.OpenSubKey(keyName, false))
                    owned = key != null && OwnsStartupCommand(key.GetValue(StartupValueName) as string, executable, dataDirectory);
                if (!owned) return;
                using (var key = Registry.CurrentUser.OpenSubKey(keyName, true))
                    if (key != null && OwnsStartupCommand(key.GetValue(StartupValueName) as string, executable, dataDirectory)) key.DeleteValue(StartupValueName, false);
            }
        }
        public static bool OwnsStartupCommand(string command, string executable, string dataDirectory)
        {
            if (String.IsNullOrEmpty(command)) return false;
            var visible = new AppDesktopPreferences { RunInBackground = true, StartMinimized = false };
            var hidden = new AppDesktopPreferences { RunInBackground = true, StartMinimized = true };
            return String.Equals(command, StartupCommand(executable, dataDirectory, visible), StringComparison.OrdinalIgnoreCase)
                || String.Equals(command, StartupCommand(executable, dataDirectory, hidden), StringComparison.OrdinalIgnoreCase);
        }
        public static bool IsMaintenanceActive()
        {
            try
            {
                using (var mutex = Mutex.OpenExisting(MaintenanceMutexName))
                {
                    bool entered;
                    try { entered = mutex.WaitOne(0); } catch (AbandonedMutexException) { entered = true; }
                    if (entered) mutex.ReleaseMutex();
                    return !entered;
                }
            }
            catch (WaitHandleCannotBeOpenedException) { return false; }
            catch (UnauthorizedAccessException) { return true; }
        }
    }

    public sealed class AppInstanceChannel : IDisposable
    {
        private readonly EventWaitHandle activate, shutdown;
        private readonly RegisteredWaitHandle activateWait, shutdownWait;
        private volatile bool disposed;
        public static string InstanceName(string dataDirectory)
        { return @"Local\LawmurfTweaks-" + Storage.Hash(Encoding.UTF8.GetBytes(Path.GetFullPath(dataDirectory).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant())).Substring(0, 24); }
        // An app restarted as Administrator would otherwise create these with a default DACL that only
        // administrators can open, so setup and a second launch (both standard access) could neither
        // reach it nor ask it to exit. Only the signed-in user is granted access, as for a normal start.
        public static Mutex CreateInstanceMutex(string dataDirectory, out bool first)
        {
            var security = new MutexSecurity();
            security.AddAccessRule(new MutexAccessRule(CurrentUser(), MutexRights.Synchronize | MutexRights.Modify, AccessControlType.Allow));
            security.AddAccessRule(new MutexAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), MutexRights.FullControl, AccessControlType.Allow));
            return new Mutex(true, InstanceName(dataDirectory), out first, security);
        }
        internal static EventWaitHandleSecurity SignalSecurity()
        {
            var security = new EventWaitHandleSecurity();
            security.AddAccessRule(new EventWaitHandleAccessRule(CurrentUser(), EventWaitHandleRights.Synchronize | EventWaitHandleRights.Modify, AccessControlType.Allow));
            security.AddAccessRule(new EventWaitHandleAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), EventWaitHandleRights.FullControl, AccessControlType.Allow));
            return security;
        }
        private static SecurityIdentifier CurrentUser() { using (var identity = WindowsIdentity.GetCurrent()) return identity.User; }
        public AppInstanceChannel(string dataDirectory, Action show, Action exit)
        {
            bool created;
            activate = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName(dataDirectory) + "-Activate", out created, SignalSecurity());
            shutdown = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName(dataDirectory) + "-Shutdown", out created, SignalSecurity());
            activateWait = ThreadPool.RegisterWaitForSingleObject(activate, (state, timeout) => { if (!disposed) show(); }, null, Timeout.Infinite, false);
            shutdownWait = ThreadPool.RegisterWaitForSingleObject(shutdown, (state, timeout) => { if (!disposed) exit(); }, null, Timeout.Infinite, false);
        }
        // 0: no running instance, 1: signalled, -1: inaccessible or still starting.
        public static int SignalExisting(string dataDirectory, bool requestShutdown)
        {
            string name = InstanceName(dataDirectory);
            try { using (var mutex = Mutex.OpenExisting(name)) { } }
            catch (WaitHandleCannotBeOpenedException) { return 0; }
            catch (UnauthorizedAccessException) { return -1; }
            for (int attempt = 0; attempt < 40; attempt++)
            {
                try { using (var signal = EventWaitHandle.OpenExisting(name + (requestShutdown ? "-Shutdown" : "-Activate"))) { signal.Set(); return 1; } }
                catch (WaitHandleCannotBeOpenedException) { if (attempt < 39) Thread.Sleep(50); }
                catch (UnauthorizedAccessException) { return -1; }
            }
            return -1;
        }
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            activateWait.Unregister(null); shutdownWait.Unregister(null); activate.Dispose(); shutdown.Dispose();
        }
    }
}
