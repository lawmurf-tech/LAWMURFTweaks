using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Linq;
using System.Windows;

namespace LawmurfTweaks
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            string directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data");
            try
            {
                if (args.Length > 0 && args[0] == "--recording-worker") return ElevatedFrameRecorder.RunWorker(args);
                directory = AppRuntime.ResolveDataDirectory(args);
                if (args.Contains("--shutdown")) return AppInstanceChannel.SignalExisting(directory, true) < 0 ? 2 : 0;
                // Uninstall: put back the per-game graphics preferences the app set. Runs while setup holds the maintenance lock.
                if (args.Contains("--revert-gpu-preferences"))
                {
                    var data = new Storage(directory);
                    var results = new GpuPreferences(data).DisableAll();
                    foreach (string line in results) data.Log("Uninstall: " + line);
                    return results.Any(line => line.Contains("not put back")) ? 3 : 0;
                }
                if (args.Length >= 3 && args[0] == "--watchdog") return Watchdog(Int32.Parse(args[1]), Int64.Parse(args[2]), new Storage(directory));
                if (args.Length >= 2 && args[0] == "--game-desktop") return GameDesktopHost.Run(args[1], new Storage(directory));
                if (AppRuntime.IsMaintenanceActive())
                {
                    if (!args.Contains("--background") && !args.Contains("--startup")) MessageBox.Show("LAWMURF Tweaks is being installed or updated. Open it when setup finishes.", "Setup in progress");
                    return 1;
                }
                if (args.Length >= 3 && args[0] == "--wait-for")
                {
                    try { using (var previous = Process.GetProcessById(Int32.Parse(args[1]))) if (previous.StartTime.ToUniversalTime().Ticks == Int64.Parse(args[2])) previous.WaitForExit(15000); }
                    catch (ArgumentException) { }
                }
                var storage = new Storage(directory);
                bool first;
                using (var mutex = AppInstanceChannel.CreateInstanceMutex(directory, out first))
                {
                    if (!first)
                    {
                        if (AppInstanceChannel.SignalExisting(directory, false) < 0 && !args.Contains("--background") && !args.Contains("--startup")) MessageBox.Show("LAWMURF Tweaks is already running, possibly as Administrator. Open it from the notification area, or choose Exit app in that instance before reopening it.", "LAWMURF Tweaks");
                        return 0;
                    }
                    try
                    {
                        if (AppRuntime.IsMaintenanceActive()) return 1;
                        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                        AppWindow window = null;
                        app.DispatcherUnhandledException += (s, e) => { storage.Log("Error: " + e.Exception); if (window != null) window.ShowWindow(); MessageBox.Show(e.Exception.Message, "Action could not be completed", MessageBoxButton.OK, MessageBoxImage.Warning); e.Handled = true; };
                        window = new AppWindow(storage, false, args.Contains("--background"), args.Contains("--open-window"));
                        if (args.Contains("--recovery")) window.SelectRecoveryPage();
                        app.SessionEnding += window.HandleSessionEnding;
                        using (var channel = new AppInstanceChannel(directory,
                            () => { if (!app.Dispatcher.HasShutdownStarted) app.Dispatcher.BeginInvoke(new Action(window.ShowWindow)); },
                            () => { if (!app.Dispatcher.HasShutdownStarted) app.Dispatcher.BeginInvoke(new Action(window.RequestExternalExit)); }))
                            app.Run(window.Window);
                    }
                    finally { mutex.ReleaseMutex(); }
                }
                return 0;
            }
            catch (Exception e)
            {
                try { File.AppendAllText(Path.Combine(directory, "startup-error.log"), DateTime.Now + " " + e + Environment.NewLine); } catch { }
                MessageBox.Show(e.Message, "LAWMURF Tweaks could not start", MessageBoxButton.OK, MessageBoxImage.Error); return 1;
            }
        }
        private static int Watchdog(int pid, long startTicks, Storage storage)
        {
            string marker = "watchdog-" + pid + "-" + startTicks + ".json";
            string legacyGeneration = null;
            if (!storage.Exists(marker))
            {
                var initial = storage.Read<BoostJournal>("boost-journal.json", () => null);
                if (initial != null) legacyGeneration = initial.Generation;
            }
            try
            {
                using (var owner = Process.GetProcessById(pid))
                { if (owner.StartTime.ToUniversalTime().Ticks == startTicks) owner.WaitForExit(); }
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            string expectedGeneration = storage.Exists(marker) ? storage.Read<string>(marker, () => null) : legacyGeneration;
            if (String.IsNullOrWhiteSpace(expectedGeneration))
            {
                if (!storage.Exists("boost-journal.json")) { storage.Delete(marker); return 0; }
                storage.Log("Recovery helper has no owned session record; startup recovery remains available."); return 1;
            }
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    var service = new BoostService(storage, new WindowsSystem()); service.Recover(expectedGeneration);
                    if (!service.Active) { storage.Delete(marker); return 0; }
                }
                catch (Exception e) { storage.Log("Recovery: " + e.Message); }
                Thread.Sleep(2000);
            }
            return 1;
        }
    }
}
