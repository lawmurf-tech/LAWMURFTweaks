using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;

namespace LawmurfTweaks
{
    public sealed class GamingPowerDefinition
    {
        public string Id { get; internal set; }
        public string Title { get; internal set; }
        public string Description { get; internal set; }
        public string SourceUrl { get; internal set; }
        public string Category { get { return "CPU & Power"; } }
        public Guid Group { get; internal set; }
        public Guid Setting { get; internal set; }
        public uint Value { get; internal set; }
    }

    public static class GamingPowerCatalog
    {
        public static readonly Guid ProcessorGroup = new Guid("54533251-82be-4824-96c1-47b60b740d00");
        private const string ProcessorDocs = "https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-perf-state-engine-";
        public static readonly List<GamingPowerDefinition> Options = new List<GamingPowerDefinition> {
            Cpu("power-min-cpu", "Keep CPU performance floor at 100% (AC)", "Request a 100% minimum processor performance state to avoid OS-requested low performance states between bursts of game work. Can substantially increase heat and power; thermal limits still apply.", "893dee8e-2bef-41e0-89c6-b55d0929964c", 100, ProcessorDocs + "minperformance"),
            Cpu("power-max-cpu", "Allow full CPU performance (AC)", "Remove a reduced maximum processor percentage by requesting 100%. Helps only when the previous plan capped it; it does not bypass firmware, cooling or hardware limits.", "bc5038f7-23e0-4960-96da-33abaf5935ec", 100, ProcessorDocs + "maxperformance"),
            Cpu("power-boost", "Allow aggressive CPU boost (AC)", "Request boost mode 2. Supported non-autonomous CPPC platforms can request maximum boost sooner; autonomous platforms may treat it as ordinary boost enabled. Can increase heat and reduce sustained performance if cooling is limited.", "be337238-0d82-4146-a960-4f3749d470c7", 2, ProcessorDocs + "perfboostmode"),
            Cpu("power-epp", "Prefer CPU performance over energy saving (AC)", "Request energy-performance preference 0 for autonomous CPPC processors. This favours performance for game CPU work; unsupported firmware can ignore it. Uses more energy and does not overclock.", "36687f9e-e3a5-4dbf-b1dc-15eb381c6863", 0, ProcessorDocs + "perfenergypreference"),
            Cpu("power-latency-performance", "Raise CPU response to latency hints (AC)", "Request 100% processor performance in response to Windows latency-sensitivity hints, such as input-related events. This is a request to the performance-state engine, not a raw-input latency guarantee; can increase heat and power.", "619b7505-003b-4e82-b7a6-4dd29c300971", 100, ProcessorDocs + "perflatencyhint"),
            Cpu("power-max-frequency", "Lift a Windows CPU frequency ceiling (AC)", "Raise an optional Windows MHz ceiling to its documented 64000 MHz limit so ordinary CPUs are not constrained by a lower plan cap. Actual clocks remain limited by the CPU, firmware, temperature and power budget; this does not request an overclock.", "75b0ae3f-bce0-45a7-8c89-c9611c25e100", 64000, ProcessorDocs + "maxfrequency"),
            Item("power-pcie", "Keep PCIe links out of ASPM saving (AC)", "Request no PCI Express link-state power saving to avoid idle-link wake transitions on supported GPU/storage paths. Often already configured by a performance plan; uses more power and must be compared on the actual PC.", "501a4d13-42af-4429-9fd1-a8218c268e20", "ee12f906-d277-404b-b6da-e5fa1a576df5", 0, "https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/pci-express-settings-link-state-power-management"),
            Item("power-disk", "Keep game storage spun up (AC)", "Disable the plan's idle disk spin-down timeout to avoid a later asset-read spin-up on supported rotating drives. Does not speed active reads or SSDs; this policy is not used on Modern Standby clients. Uses more power.", "0012ee47-9041-4b5d-9b77-535fba8b1442", "6738e2c4-e8a5-4a42-b16a-e040e769756e", 0, "https://learn.microsoft.com/en-us/windows-hardware/drivers/storage/ipm-hard-disk-drive-idle-timeout"),
            Item("power-wifi", "Prefer Wi-Fi maximum performance (AC)", "Request the wireless adapter's maximum-performance power policy for supported adapters used by online games. Does not change Wi-Fi channels, DNS or bandwidth, and cannot fix congestion; some modern drivers ignore this legacy plan setting.", "19cbb8fa-5279-450e-9fac-8a3d5fedd0c1", "12bbebe6-58d6-4636-95bb-3217ef867c1a", 0, "https://www.intel.com/content/www/us/en/support/articles/000046272/wireless/legacy-intel-wireless-products.html")
        };
        public static GamingPowerDefinition Find(string id)
        { return Options.FirstOrDefault(option => String.Equals(option.Id, id, StringComparison.Ordinal)); }
        private static GamingPowerDefinition Cpu(string id, string title, string detail, string setting, uint value, string source)
        { return Item(id, title, detail, ProcessorGroup.ToString(), setting, value, source); }
        private static GamingPowerDefinition Item(string id, string title, string detail, string group, string setting, uint value, string source)
        {
            return new GamingPowerDefinition { Id = id, Title = title, Description = detail + " Only AC values are changed in the copied session plan; your current plan's battery values and your original plan are preserved. Unsupported or already-configured settings are reported separately. No FPS gain is promised.", SourceUrl = source,
                Group = new Guid(group), Setting = new Guid(setting), Value = value };
        }
    }

    // Exposes only copied-plan operations. Tests inject a memory implementation;
    // they never need to change the test machine's active plan or settings.
    public interface IGamingPowerPlatform
    {
        string GetActiveScheme();
        bool Exists(Guid scheme);
        void Duplicate(Guid source, Guid target);
        void Rename(Guid scheme);
        uint? ReadAc(Guid scheme, Guid group, Guid setting);
        void WriteAc(Guid scheme, Guid group, Guid setting, uint value);
        void Activate(Guid scheme);
        void Delete(Guid scheme);
    }

    public sealed class GamingPowerTweaks : ITweakPlatform, ITweakRecoveryResult
    {
        internal const string SessionPlanName = "LAWMURF gaming session";
        internal static readonly Guid CpuMinimum = new Guid("893dee8e-2bef-41e0-89c6-b55d0929964c");
        internal static readonly Guid CpuMaximum = new Guid("bc5038f7-23e0-4960-96da-33abaf5935ec");
        private readonly IGamingPowerPlatform platform;
        private readonly Storage store;
        public GamingPowerTweaks(IGamingPowerPlatform platform = null, Storage store = null)
        { this.platform = platform ?? new NativeGamingPowerPlatform(); this.store = store; }

        internal static string CreatedPlanFile(Guid scheme) { return "session-power-plan-" + scheme.ToString("N") + ".json"; }
        internal static void ForgetCreatedPlan(Storage store, Guid scheme)
        {
            if (store == null) return;
            try { store.Delete(CreatedPlanFile(scheme)); }
            catch (IOException error) { store.Log("Could not clear the temporary plan receipt: " + error.Message); }
            catch (UnauthorizedAccessException error) { store.Log("Could not clear the temporary plan receipt: " + error.Message); }
        }

        private void DeleteCopy(Guid scheme)
        { platform.Delete(scheme); ForgetCreatedPlan(store, scheme); }
        public TweakChange Prepare(string key, int pid, string argument)
        {
            if (key != "power-session") throw new InvalidOperationException("Unknown session power action.");
            var request = ReadRequest(argument);
            Guid target = new Guid(request.Target), original = new Guid(platform.GetActiveScheme());
            if (target == original || target == new Guid(WindowsSystem.PerformanceScheme) || platform.Exists(target)) throw new InvalidOperationException("The session power plan ID is not unique.");
            return new TweakChange { Key = key, Original = original.ToString(), Applied = argument, Argument = argument, Details = new List<string>() };
        }
        public void Apply(TweakChange change)
        {
            var request = Validate(change);
            Guid target = new Guid(request.Target), original = new Guid(change.Original);
            change.Details = new List<string>();
            if (!String.Equals(platform.GetActiveScheme(), original.ToString(), StringComparison.OrdinalIgnoreCase) || platform.Exists(target))
            { change.NoChange = true; change.Details.Add("Session power controls skipped: the active plan or target changed before apply."); return; }
            // Record the generated GUID before the copy exists, so a copy is never left without a record of
            // whose it is. If the record can't be written, nothing is created.
            if (store != null) store.Write(CreatedPlanFile(target), target.ToString());
            // Start with the user's plan, including its battery (DC) settings.
            try { platform.Duplicate(original, target); }
            catch { if (!platform.Exists(target)) ForgetCreatedPlan(store, target); throw; }
            platform.Rename(target);
            int changed = 0;
            if (request.HighPerformance)
            {
                if (WindowsSystem.IsHighPerformancePlan(original.ToString(), platform as IPowerSchemeNames)) change.Details.Add("High performance: your plan is already a high-performance plan; unchanged.");
                else
                {
                    changed += ApplyOne(target, GamingPowerCatalog.ProcessorGroup, CpuMinimum, 100, "High performance CPU floor (AC)", change.Details) ? 1 : 0;
                    changed += ApplyOne(target, GamingPowerCatalog.ProcessorGroup, CpuMaximum, 100, "High performance CPU maximum (AC)", change.Details) ? 1 : 0;
                }
            }
            if (request.UnparkCores) changed += ApplyOne(target, GamingPowerCatalog.ProcessorGroup, new Guid("0cc5b647-c1df-4637-891a-dec35c318583"), 100, "CPU core unparking", change.Details) ? 1 : 0;
            if (request.DisableCpuIdle) changed += ApplyOne(target, GamingPowerCatalog.ProcessorGroup, new Guid("5d76a2ca-e8c0-402f-a133-2158492d58ad"), 1, "CPU idle-state control", change.Details) ? 1 : 0;
            foreach (string id in (request.PowerControls ?? new List<string>()).Distinct(StringComparer.Ordinal))
            {
                var definition = GamingPowerCatalog.Find(id);
                if (definition == null) { change.Details.Add("Unknown session power control skipped: " + id); continue; }
                changed += ApplyOne(target, definition.Group, definition.Setting, definition.Value, definition.Title, change.Details) ? 1 : 0;
            }
            if (changed == 0)
            {
                DeleteCopy(target); change.NoChange = true;
                change.Details.Add("No supported session power values needed changing; the current power plan stayed active."); return;
            }
            // Re-check before activating the copy so an intervening user choice
            // is not silently replaced after preparing individual settings.
            if (!String.Equals(platform.GetActiveScheme(), original.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                DeleteCopy(target); change.NoChange = true;
                change.Details.Add("Session power controls skipped: another power plan was selected during apply."); return;
            }
            platform.Activate(target);
        }
        private bool ApplyOne(Guid target, Guid group, Guid setting, uint value, string name, List<string> details)
        {
            uint? original;
            try { original = platform.ReadAc(target, group, setting); }
            catch (Exception error) { details.Add(name + ": unavailable; " + error.Message); return false; }
            if (!original.HasValue) { details.Add(name + ": unsupported by this Windows power plan; skipped."); return false; }
            if (original.Value == value) { details.Add(name + ": already configured; unchanged."); return false; }
            try
            {
                platform.WriteAc(target, group, setting, value);
                if (platform.ReadAc(target, group, setting) != value) throw new IOException("The copied plan value could not be verified.");
                details.Add(name + ": AC session value applied; actual hardware response can vary."); return true;
            }
            catch (Exception error)
            {
                // A failure can occur after a write. The copy is not activated
                // until this read/write has either succeeded or been reverted.
                uint? current = platform.ReadAc(target, group, setting);
                if (current != original)
                {
                    platform.WriteAc(target, group, setting, original.Value);
                    if (platform.ReadAc(target, group, setting) != original) throw new IOException(name + ": copied-plan rollback is pending.", error);
                }
                details.Add(name + ": skipped; " + error.Message); return false;
            }
        }
        public void Restore(TweakChange change) { RestoreAndGetSkipReason(change); }
        public string RestoreAndGetSkipReason(TweakChange change)
        {
            var request = Validate(change);
            if (change.NoChange) return "No session power plan change was applied.";
            Guid target = new Guid(request.Target), original = new Guid(change.Original);
            string active = platform.GetActiveScheme();
            bool restoredPlan = String.Equals(active, target.ToString(), StringComparison.OrdinalIgnoreCase);
            if (restoredPlan)
            {
                platform.Activate(original);
                active = original.ToString();
            }
            bool sessionCopyExisted = platform.Exists(target);
            if (sessionCopyExisted) DeleteCopy(target);
            else ForgetCreatedPlan(store, target);
            // A plan the user picked after the boost stays active; only "back how you had it" when it really is.
            if (String.Equals(active, original.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                change.WasAlreadyOriginal = !restoredPlan && !sessionCopyExisted;
                return null;
            }
            return change.SkipRestore(RecoveryReason.Changed, sessionCopyExisted
                ? "A different power plan was selected after boost. The session copy was removed and the active plan was kept."
                : "A different power plan is active and the session copy is gone. The active plan was kept.");
        }
        private static PlanRequest Validate(TweakChange change)
        {
            if (change == null || change.Key != "power-session") throw new InvalidDataException("Invalid session power journal.");
            var request = ReadRequest(change.Applied);
            Guid original;
            if (!Guid.TryParse(change.Original, out original) || original == Guid.Empty || original == new Guid(request.Target) || new Guid(request.Target) == new Guid(WindowsSystem.PerformanceScheme))
                throw new InvalidDataException("Invalid session power plan identity.");
            return request;
        }
        private static PlanRequest ReadRequest(string value)
        {
            try
            {
                var request = new JavaScriptSerializer().Deserialize<PlanRequest>(value); Guid target;
                if (request == null || !Guid.TryParse(request.Target, out target) || target == Guid.Empty) throw new InvalidDataException("Invalid session power request.");
                if (request.PowerControls != null && request.PowerControls.Count > 1000) throw new InvalidDataException("Invalid session power control count.");
                return request;
            }
            catch (InvalidDataException) { throw; }
            catch (Exception error) { throw new InvalidDataException("Invalid session power request.", error); }
        }
    }

    public sealed class NativeGamingPowerPlatform : IGamingPowerPlatform, IPowerSchemeNames
    {
        [DllImport("powrprof.dll")] private static extern uint PowerDuplicateScheme(IntPtr root, ref Guid source, ref IntPtr target);
        [DllImport("powrprof.dll")] private static extern uint PowerDeleteScheme(IntPtr root, ref Guid scheme);
        [DllImport("powrprof.dll")] private static extern uint PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid group, ref Guid setting, out uint value);
        [DllImport("powrprof.dll")] private static extern uint PowerWriteACValueIndex(IntPtr root, ref Guid scheme, ref Guid group, ref Guid setting, uint value);
        [DllImport("powrprof.dll")] private static extern uint PowerWriteFriendlyName(IntPtr root, ref Guid scheme, IntPtr subgroup, IntPtr setting, byte[] buffer, uint length);
        [DllImport("powrprof.dll")] private static extern uint PowerEnumerate(IntPtr root, IntPtr scheme, IntPtr subgroup, uint access, uint index, byte[] buffer, ref uint size);
        private static void Check(uint result) { if (result != 0) throw new Win32Exception((int)result); }
        public string GetActiveScheme() { return new WindowsSystem().GetPowerScheme(); }
        public string GetPowerSchemeName(string guid) { return new WindowsSystem().GetPowerSchemeName(guid); }
        public bool Exists(Guid scheme) { return PlanExists(scheme); }
        public static bool PlanExists(Guid expected)
        {
            for (uint i = 0; i < 1000; i++)
            {
                uint size = 16; var bytes = new byte[16]; uint result = PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16, i, bytes, ref size);
                if (result == 259) return false; Check(result); if (new Guid(bytes) == expected) return true;
            }
            throw new InvalidOperationException("Power scheme enumeration limit exceeded.");
        }
        public void Duplicate(Guid source, Guid target)
        {
            IntPtr destination = Marshal.AllocHGlobal(16), initial = destination; Marshal.StructureToPtr(target, destination, false);
            try { Check(PowerDuplicateScheme(IntPtr.Zero, ref source, ref destination)); }
            finally { Marshal.FreeHGlobal(initial); }
        }
        public void Rename(Guid scheme)
        { byte[] name = Encoding.Unicode.GetBytes(GamingPowerTweaks.SessionPlanName + "\0"); Check(PowerWriteFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, name, (uint)name.Length)); }
        public uint? ReadAc(Guid scheme, Guid group, Guid setting)
        {
            uint value, result = PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref group, ref setting, out value);
            if (result == 2 || result == 3 || result == 50 || result == 87) return null;
            Check(result); return value;
        }
        public void WriteAc(Guid scheme, Guid group, Guid setting, uint value)
        { Check(PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref group, ref setting, value)); }
        public void Activate(Guid scheme) { new WindowsSystem().SetPowerScheme(scheme.ToString()); }
        public void Delete(Guid scheme) { Check(PowerDeleteScheme(IntPtr.Zero, ref scheme)); }
    }
}
