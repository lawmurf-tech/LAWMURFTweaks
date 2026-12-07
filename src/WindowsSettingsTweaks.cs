using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace LawmurfTweaks
{
    public sealed class WindowsRegistryValue
    {
        public bool Exists { get; set; }
        public int Kind { get; set; }
        // JSON retains signed DWORD/QWORD bits, binary bytes, unexpanded strings
        // and multi-string boundaries without culture-dependent conversion.
        public string Data { get; set; }
        public static WindowsRegistryValue From(object value)
        {
            int kind = value is byte[] ? (int)RegistryValueKind.Binary : value is string[] ? (int)RegistryValueKind.MultiString : value is string ? (int)RegistryValueKind.String : value is long ? (int)RegistryValueKind.QWord : (int)RegistryValueKind.DWord;
            return new WindowsRegistryValue { Exists = true, Kind = kind, Data = new JavaScriptSerializer().Serialize(value) };
        }
        public static bool Same(WindowsRegistryValue a, WindowsRegistryValue b)
        { return a != null && b != null && a.Exists == b.Exists && (!a.Exists || (a.Kind == b.Kind && String.Equals(a.Data, b.Data, StringComparison.Ordinal))); }
        public object Decode()
        {
            if (!Exists) return null;
            if (Data == null || Data.Length > 1024 * 1024) throw new InvalidDataException("Invalid registry value snapshot.");
            var json = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 };
            object result;
            switch ((RegistryValueKind)Kind)
            {
                case RegistryValueKind.String: case RegistryValueKind.ExpandString: result = json.Deserialize<string>(Data); break;
                case RegistryValueKind.DWord: result = json.Deserialize<int>(Data); break;
                case RegistryValueKind.QWord: result = json.Deserialize<long>(Data); break;
                case RegistryValueKind.Binary: case RegistryValueKind.None: result = json.Deserialize<byte[]>(Data); break;
                case RegistryValueKind.MultiString: result = json.Deserialize<string[]>(Data); break;
                default: throw new InvalidDataException("Unsupported registry value type; left unchanged.");
            }
            if (result == null || !String.Equals(json.Serialize(result), Data, StringComparison.Ordinal)) throw new InvalidDataException("Invalid or noncanonical registry value snapshot.");
            return result;
        }
    }
    public interface IWindowsSettingsRegistry
    {
        WindowsRegistryValue Read(string path, string name);
        void Write(string path, string name, WindowsRegistryValue value);
        void Delete(string path, string name);
    }
    public sealed class CurrentUserWindowsSettingsRegistry : IWindowsSettingsRegistry
    {
        public WindowsRegistryValue Read(string path, string name)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(path, false))
            {
                if (key == null || !key.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase)) return new WindowsRegistryValue();
                var value = WindowsRegistryValue.From(key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames));
                value.Kind = (int)key.GetValueKind(name); value.Decode(); return value;
            }
        }
        public void Write(string path, string name, WindowsRegistryValue value)
        {
            object decoded = value.Decode();
            if (!value.Exists) throw new InvalidDataException("Missing registry value cannot be written.");
            using (var key = Registry.CurrentUser.CreateSubKey(path))
            {
                if (key == null) throw new UnauthorizedAccessException("The user preference is protected.");
                key.SetValue(name, decoded, (RegistryValueKind)value.Kind); key.Flush();
            }
        }
        public void Delete(string path, string name)
        {
            // Delete only the owned value. Never remove keys or unrelated data.
            using (var key = Registry.CurrentUser.OpenSubKey(path, true)) if (key != null) { key.DeleteValue(name, false); key.Flush(); }
        }
    }
    public sealed class WindowsSettingsTweaks : ITweakPlatform, ITweakRecoveryResult
    {
        public const string Key = "windows-setting";
        private readonly IWindowsSettingsRegistry registry;
        private readonly Func<int> build;
        private readonly Func<string> edition;
        private readonly bool notifyWindows;
        public WindowsSettingsTweaks(IWindowsSettingsRegistry registry = null, Func<int> build = null, Func<string> edition = null)
        { this.registry = registry ?? new CurrentUserWindowsSettingsRegistry(); this.build = build ?? (() => Environment.OSVersion.Version.Build); this.edition = edition ?? ReadEdition; notifyWindows = registry == null; }
        public static bool IsKey(string key) { return key == Key; }
        public static bool IsSupported(WindowsSettingDefinition definition)
        { return IsSupported(definition, Environment.OSVersion.Version.Build, ReadEdition()); }
        public static bool IsSupported(WindowsSettingDefinition definition, int build, string edition)
        {
            if (definition == null || build < definition.MinimumBuild || (definition.MaximumBuild != 0 && build > definition.MaximumBuild)) return false;
            if (String.IsNullOrEmpty(definition.RequiredEdition)) return true;
            string value = edition ?? "";
            bool enterprise = value.IndexOf("Enterprise", StringComparison.OrdinalIgnoreCase) >= 0 || value.IndexOf("Education", StringComparison.OrdinalIgnoreCase) >= 0;
            return enterprise || (definition.RequiredEdition == "Pro" && value.StartsWith("Professional", StringComparison.OrdinalIgnoreCase));
        }
        public static string GetAvailability(WindowsSettingDefinition definition)
        {
            if (definition == null) return "Unavailable";
            int build = Environment.OSVersion.Version.Build;
            if (build < definition.MinimumBuild || (definition.MaximumBuild != 0 && build > definition.MaximumBuild)) return "Different Windows version required";
            if (!IsSupported(definition)) return definition.RequiredEdition == "Enterprise" ? "Enterprise or Education required" : "Pro, Enterprise or Education required";
            return "Available";
        }
        private static string ReadEdition()
        {
            try { using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", false)) return key == null ? "" : key.GetValue("EditionID", "") as string ?? ""; }
            catch { return ""; }
        }
        private static WindowsSettingDefinition Definition(string key, string id)
        {
            var definition = WindowsSettingsCatalog.Find(id);
            if (!IsKey(key) || definition == null) throw new InvalidOperationException("Windows preference is outside the reviewed catalogue.");
            return definition;
        }
        private static string Serialize(WindowsRegistryValue value) { return new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 }.Serialize(value); }
        private static WindowsRegistryValue Deserialize(string value)
        {
            try
            {
                var snapshot = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 }.Deserialize<WindowsRegistryValue>(value);
                if (snapshot == null) throw new InvalidDataException("Empty Windows preference snapshot.");
                if (snapshot.Exists) snapshot.Decode();
                else if (snapshot.Data != null || snapshot.Kind != 0) throw new InvalidDataException("Invalid absent-value snapshot.");
                return snapshot;
            }
            catch (InvalidDataException) { throw; }
            catch (Exception error) { throw new InvalidDataException("Invalid Windows preference journal.", error); }
        }
        public TweakChange Prepare(string key, int pid, string argument)
        {
            var definition = Definition(key, argument);
            if (WindowsSettingsCatalog.FindActive(argument) == null) return null;
            if (!IsSupported(definition, build(), edition())) return null;
            var original = registry.Read(definition.Path, definition.ValueName);
            if (original == null) throw new InvalidDataException("Registry snapshot is missing.");
            if (original.Exists) original.Decode();
            if (WindowsRegistryValue.Same(original, definition.Applied)) return null;
            return new TweakChange { Key = Key, Argument = definition.Id, Original = Serialize(original), Applied = Serialize(definition.Applied), Existed = original.Exists, ValueKind = original.Kind };
        }
        public void Apply(TweakChange change)
        {
            if (change == null) throw new ArgumentNullException("change");
            var definition = Definition(change.Key, change.Argument);
            if (WindowsSettingsCatalog.FindActive(change.Argument) == null) { change.NoChange = true; return; }
            var original = Deserialize(change.Original); var applied = Deserialize(change.Applied);
            Validate(change, definition, original, applied);
            if (!IsSupported(definition, build(), edition()) || !WindowsRegistryValue.Same(registry.Read(definition.Path, definition.ValueName), original)) { change.NoChange = true; return; }
            registry.Write(definition.Path, definition.ValueName, applied);
            if (!WindowsRegistryValue.Same(registry.Read(definition.Path, definition.ValueName), applied)) throw new IOException("Windows preference write could not be verified; recovery retained.");
            Notify();
        }
        public void Restore(TweakChange change) { RestoreAndGetSkipReason(change); }
        public string RestoreAndGetSkipReason(TweakChange change)
        {
            if (change == null) throw new ArgumentNullException("change");
            var definition = Definition(change.Key, change.Argument);
            var original = Deserialize(change.Original); var applied = Deserialize(change.Applied);
            Validate(change, definition, original, applied);
            if (change.NoChange) return "No Windows preference change was applied.";
            // Recovery intentionally ignores OS/edition eligibility: a previously
            // owned setting must still restore after an OS edition/build change.
            var current = registry.Read(definition.Path, definition.ValueName);
            if (WindowsRegistryValue.Same(current, original)) { change.WasAlreadyOriginal = true; return null; }
            if (!WindowsRegistryValue.Same(current, applied)) return change.SkipRestore(RecoveryReason.Changed, "The Windows preference changed after boost. The current value was kept.");
            if (original.Exists) registry.Write(definition.Path, definition.ValueName, original);
            else registry.Delete(definition.Path, definition.ValueName);
            if (!WindowsRegistryValue.Same(registry.Read(definition.Path, definition.ValueName), original)) throw new IOException("Windows preference restoration is pending.");
            Notify();
            return null;
        }
        private static void Validate(TweakChange change, WindowsSettingDefinition definition, WindowsRegistryValue original, WindowsRegistryValue applied)
        {
            if (!WindowsRegistryValue.Same(applied, definition.Applied) || change.Existed != original.Exists || change.ValueKind != original.Kind)
                throw new InvalidDataException("Windows preference journal does not match the reviewed change.");
        }
        [DllImport("user32.dll", SetLastError = true)] private static extern bool SendNotifyMessage(IntPtr window, uint message, UIntPtr wParam, IntPtr lParam);
        private void Notify()
        {
            if (!notifyWindows) return;
            // Asynchronous broadcasts contain no transient string pointer, and
            // never wait for hung apps. These are refresh hints, not a promise
            // that Explorer/apps will reload a particular registry preference.
            SendNotifyMessage(new IntPtr(0xffff), 0x001a, UIntPtr.Zero, IntPtr.Zero);
            SendNotifyMessage(new IntPtr(0xffff), 0x031a, UIntPtr.Zero, IntPtr.Zero);
        }
    }
}
