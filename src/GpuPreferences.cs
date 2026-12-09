using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using Microsoft.Win32;

namespace LawmurfTweaks
{
    // Windows' per-app graphics preference (Settings > System > Display > Graphics), stored per user as
    // HKCU\Software\Microsoft\DirectX\UserGpuPreferences\<full exe path> = "GpuPreference=2;...".
    // Windows reads it when the game starts, so this is a persistent per-game choice rather than a boost
    // change: it is set when the user ticks the box and put back when they untick it, stop tracking the
    // game, or uninstall the app.
    public interface IGpuPreferenceRegistry
    {
        string Read(string executable);
        void Write(string executable, string value);
        void Delete(string executable);
    }

    internal sealed class CurrentUserGpuPreferenceRegistry : IGpuPreferenceRegistry
    {
        private const string KeyPath = @"Software\Microsoft\DirectX\UserGpuPreferences";
        public string Read(string executable)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(KeyPath))
                return key == null ? null : key.GetValue(executable, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
        }
        public void Write(string executable, string value)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(KeyPath))
                key.SetValue(executable, value, RegistryValueKind.String);
        }
        public void Delete(string executable)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(KeyPath, true))
                if (key != null) key.DeleteValue(executable, false);
        }
    }

    // Used by hidden renders and tests, so they never write the real per-user graphics preferences.
    public sealed class MemoryGpuPreferenceRegistry : IGpuPreferenceRegistry
    {
        public readonly Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public string Read(string executable) { string value; return Values.TryGetValue(executable, out value) ? value : null; }
        public void Write(string executable, string value) { Values[executable] = value; }
        public void Delete(string executable) { Values.Remove(executable); }
    }

    public sealed class GpuPreferenceRecord
    {
        public string Executable { get; set; }
        public bool Existed { get; set; }
        public string Original { get; set; }
    }

    public sealed class GpuPreferences
    {
        public const string FileName = "gpu-preferences.json";
        public const string Token = "GpuPreference";
        public const string HighPerformance = "2";
        private readonly Storage store;
        private readonly IGpuPreferenceRegistry registry;
        public GpuPreferences(Storage store, IGpuPreferenceRegistry registry = null)
        { this.store = store; this.registry = registry ?? new CurrentUserGpuPreferenceRegistry(); }

        public List<GpuPreferenceRecord> Records()
        { return store.Read<List<GpuPreferenceRecord>>(FileName, () => new List<GpuPreferenceRecord>()) ?? new List<GpuPreferenceRecord>(); }

        private GpuPreferenceRecord Find(List<GpuPreferenceRecord> records, string executable)
        { return records.FirstOrDefault(r => String.Equals(r.Executable, executable, StringComparison.OrdinalIgnoreCase)); }

        // Ticked only while this app's record exists and Windows still has High performance for the game.
        public bool IsEnabled(string executable)
        {
            if (!ValidExecutable(executable) || Find(Records(), executable) == null) return false;
            try { return TokenValue(registry.Read(executable)) == HighPerformance; }
            catch (Exception) { return false; }
        }

        public void Enable(string executable)
        {
            if (!ValidExecutable(executable)) throw new ArgumentException("Choose the game's .exe first.");
            var records = Records();
            string current = registry.Read(executable);
            if (Find(records, executable) == null)
            {
                // Keep the original before changing Windows, so it can always be put back.
                records.Add(new GpuPreferenceRecord { Executable = executable, Existed = current != null, Original = current });
                store.Write(FileName, records);
            }
            registry.Write(executable, WithToken(current, HighPerformance));
        }

        // Puts back the value from before the box was ticked. If the user has since chosen another GPU for
        // the game in Windows Settings, that choice is kept. Returns a sentence for Activity.
        public string Disable(string executable)
        {
            var records = Records();
            var record = Find(records, executable);
            if (record == null) return null;
            string current = registry.Read(executable);
            string message;
            if (TokenValue(current) != HighPerformance)
                message = "kept the graphics preference you changed in Windows Settings";
            else
            {
                string restored = WithToken(current, TokenValue(record.Original));
                if (restored.Length == 0 && !record.Existed) registry.Delete(executable);
                else registry.Write(executable, restored);
                message = "put back its previous graphics preference";
            }
            records.Remove(record);
            store.Write(FileName, records);
            return Path.GetFileName(executable) + ": " + message + ".";
        }

        // For uninstall: put back every preference the app set. Each game is handled on its own.
        public List<string> DisableAll()
        {
            var results = new List<string>();
            foreach (var record in Records())
            {
                try { string message = Disable(record.Executable); if (message != null) results.Add(message); }
                catch (Exception error) { results.Add(Path.GetFileName(record.Executable) + ": graphics preference not put back. " + error.Message); }
            }
            return results;
        }

        public static bool ValidExecutable(string executable)
        {
            return !String.IsNullOrWhiteSpace(executable) && Path.IsPathRooted(executable) && executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                && executable.IndexOfAny(Path.GetInvalidPathChars()) < 0;
        }

        internal static string TokenValue(string data)
        {
            foreach (var pair in Parse(data)) if (String.Equals(pair.Key, Token, StringComparison.OrdinalIgnoreCase)) return pair.Value;
            return null;
        }

        // Sets (or, for null, removes) the GpuPreference token and keeps every other token, such as SwapEffectUpgradeEnable.
        internal static string WithToken(string data, string value)
        {
            var pairs = Parse(data).Where(p => !String.Equals(p.Key, Token, StringComparison.OrdinalIgnoreCase)).ToList();
            if (value != null) pairs.Insert(0, new KeyValuePair<string, string>(Token, value));
            return String.Concat(pairs.Select(p => p.Key + "=" + p.Value + ";"));
        }

        private static List<KeyValuePair<string, string>> Parse(string data)
        {
            var pairs = new List<KeyValuePair<string, string>>();
            if (String.IsNullOrEmpty(data)) return pairs;
            foreach (string part in data.Split(';'))
            {
                string item = part.Trim(); if (item.Length == 0) continue;
                int equals = item.IndexOf('=');
                pairs.Add(equals < 0 ? new KeyValuePair<string, string>(item, "") : new KeyValuePair<string, string>(item.Substring(0, equals).Trim(), item.Substring(equals + 1).Trim()));
            }
            return pairs;
        }
    }

    public static class GraphicsAdapters
    {
        private static int? cached;
        // Replaceable for tests and hidden renders.
        internal static Func<int> CountReader = ReadCount;
        // The preference only matters with more than one real graphics adapter (for example a laptop's integrated and dedicated GPUs).
        public static bool HasChoice { get { if (!cached.HasValue) { try { cached = CountReader(); } catch (Exception) { cached = 0; } } return cached.Value > 1; } }
        internal static void Reset() { cached = null; }
        private static int ReadCount()
        {
            int count = 0;
            using (var search = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
            using (var results = search.Get())
                foreach (ManagementObject adapter in results)
                    using (adapter)
                    {
                        string name = adapter["Name"] as string ?? "";
                        if (name.IndexOf("Basic Display", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Remote Display", StringComparison.OrdinalIgnoreCase) >= 0
                            || name.IndexOf("Indirect Display", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        count++;
                    }
            return count;
        }
    }
}
