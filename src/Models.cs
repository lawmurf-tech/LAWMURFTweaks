using System;
using System.Collections.Generic;

namespace LawmurfTweaks
{
    public sealed class PerformancePreferences
    {
        public string PresentMonPath { get; set; }
        public string Scenario { get; set; }
        public string LastSummary { get; set; }
        public PerformancePreferences() { Scenario = "Default settings"; }
        public void Normalize()
        {
            PresentMonPath = null; // Previous builds used a user-selected recorder. Current builds always use the included recorder.
            Scenario = String.IsNullOrWhiteSpace(Scenario) ? "Default settings" : Scenario.Trim();
            if (Scenario.Length > 100) Scenario = Scenario.Substring(0, 100);
        }
    }

    public sealed class Preferences
    {
        public bool AutoBoost { get; set; }
        public bool HighPerformance { get; set; }
        public bool PrioritiseGame { get; set; }
        public bool PreventEfficiencyThrottling { get; set; }
        public bool NormalGameMemoryPriority { get; set; }
        public bool HonorGameTimerResolution { get; set; }
        public List<string> BackgroundApps { get; set; }
        public List<string> BackgroundResourceApps { get; set; }
        public bool LowerBackgroundCpuPriority { get; set; }
        public bool LowerBackgroundMemoryPriority { get; set; }
        public bool BackgroundEcoQos { get; set; }
        public bool UnparkCores { get; set; }
        public bool DisableCpuIdle { get; set; }
        public bool SuspendApps { get; set; }
        public bool TrackBackgroundApps { get; set; }
        public bool BackgroundOnly { get; set; }
        public string BoostMode { get; set; }
        public bool TrimWorkingSets { get; set; }
        public bool PressureAwareRamTrim { get; set; }
        public bool SuspendExplorer { get; set; }
        public bool GameDesktop { get; set; }
        public bool BlockWindowsKey { get; set; }
        public bool DisableStickyKeys { get; set; }
        public bool DisableFilterShortcut { get; set; }
        public bool DisableToggleShortcut { get; set; }
        public bool DisableMouseAcceleration { get; set; }
        public bool ClearClipboard { get; set; }
        public bool PauseUpdates { get; set; }
        public List<string> Services { get; set; }
        public List<string> WindowsSettings { get; set; }
        public List<string> GamingPowerTweaks { get; set; }
        public Preferences() { HighPerformance = true; BlockWindowsKey = true; PrioritiseGame = false; BackgroundApps = new List<string>(); BackgroundResourceApps = new List<string>(); Services = new List<string>(); WindowsSettings = new List<string>(); GamingPowerTweaks = new List<string>(); }
        public void Normalize() { if (BackgroundApps == null) BackgroundApps = new List<string>(); if (BackgroundResourceApps == null) BackgroundResourceApps = new List<string>(); if (Services == null) Services = new List<string>(); if (WindowsSettings == null) WindowsSettings = new List<string>(); if (GamingPowerTweaks == null) GamingPowerTweaks = new List<string>(); }
        public bool HasPowerTweaks { get { return UnparkCores || DisableCpuIdle || (GamingPowerTweaks != null && GamingPowerTweaks.Count > 0); } }
        public bool HasBackgroundResourceTweaks { get { return LowerBackgroundCpuPriority || LowerBackgroundMemoryPriority || BackgroundEcoQos; } }
    }
    public sealed class Game
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Platform { get; set; }
        public string Executable { get; set; }
        public string LaunchUri { get; set; }
        public bool Favourite { get; set; }
        public string BoostModeOverride { get; set; }
        public double PlaySeconds { get; set; }
        public DateTime? LastPlayed { get; set; }
        public string ProcessName { get { return String.IsNullOrEmpty(Executable) ? "" : System.IO.Path.GetFileNameWithoutExtension(Executable); } }
    }
    public sealed class AppDesktopPreferences
    {
        public bool ShowPopups { get; set; }
        public bool RunInBackground { get; set; }
        public bool StartWithWindows { get; set; }
        public bool StartMinimized { get; set; }
        public AppDesktopPreferences() { RunInBackground = true; ShowPopups = true; }
        public void Normalize() { if (!RunInBackground) StartMinimized = false; }
    }
    public sealed class ModeCustomization
    {
        public List<string> EnabledIds { get; set; }
        public List<string> DisabledIds { get; set; }
        public List<string> BackgroundApps { get; set; }
        public ModeCustomization() { EnabledIds = new List<string>(); DisabledIds = new List<string>(); BackgroundApps = new List<string>(); }
        public void Normalize()
        {
            if (EnabledIds == null) EnabledIds = new List<string>();
            if (DisabledIds == null) DisabledIds = new List<string>();
            if (BackgroundApps == null) BackgroundApps = new List<string>();
        }
        public void Set(string id, bool enabled)
        {
            Normalize();
            EnabledIds.RemoveAll(v => String.Equals(v, id, StringComparison.Ordinal));
            DisabledIds.RemoveAll(v => String.Equals(v, id, StringComparison.Ordinal));
            (enabled ? EnabledIds : DisabledIds).Add(id);
        }
        public ModeCustomization Clone()
        {
            Normalize();
            return new ModeCustomization { EnabledIds = new List<string>(EnabledIds), DisabledIds = new List<string>(DisabledIds), BackgroundApps = new List<string>(BackgroundApps) };
        }
    }
    public sealed class AppData
    {
        public bool SetupCompleted { get; set; }
        public bool ModesConfigured { get; set; }
        public string BoostMode { get; set; }
        public AppDesktopPreferences Desktop { get; set; }
        public PerformancePreferences Performance { get; set; }
        public List<string> KeepApps { get; set; }
        public Dictionary<string, ModeCustomization> ModeCustomizations { get; set; }
        public bool AutomaticGameProfiles { get; set; }
        // The selection the user last answered "Not now" for on the Administrator banner; it shows again when that changes.
        public string AdministratorPromptDismissed { get; set; }
        public Preferences Preferences { get; set; }
        public List<Game> Games { get; set; }
        public List<Session> Sessions { get; set; }
        public AppData() { BoostMode = BoostModes.Performance; Desktop = new AppDesktopPreferences(); Performance = new PerformancePreferences(); KeepApps = new List<string>(); ModeCustomizations = new Dictionary<string, ModeCustomization>(); AutomaticGameProfiles = true; Preferences = new Preferences(); Games = new List<Game>(); Sessions = new List<Session>(); }
        public void NormalizeModes()
        {
            if (ModeCustomizations == null) ModeCustomizations = new Dictionary<string, ModeCustomization>();
            foreach (string key in new List<string>(ModeCustomizations.Keys))
                if (!BoostModes.All.Exists(mode => mode.Id == key)) ModeCustomizations.Remove(key);
            foreach (var mode in BoostModes.All)
            {
                ModeCustomization customization;
                if (!ModeCustomizations.TryGetValue(mode.Id, out customization) || customization == null) ModeCustomizations[mode.Id] = new ModeCustomization();
                else customization.Normalize();
            }
        }
    }
    public sealed class Session
    {
        public DateTime StartedUtc { get; set; }
        public double Seconds { get; set; }
        public string Game { get; set; }
        public bool Boosted { get; set; }
        public double AverageCpu { get; set; }
        public double PeakMemoryMb { get; set; }
    }
    public sealed class PriorityChange
    {
        public int Pid { get; set; }
        public long StartTicks { get; set; }
        public string Name { get; set; }
        public string Executable { get; set; }
        public int Original { get; set; }
        public int Applied { get; set; }
    }
    public enum RecoveryState
    {
        PendingRestore,
        Restored,
        Skipped,
        RetryAvailable
    }
    public sealed class RecoveryItem
    {
        public string Key { get; private set; }
        public string Target { get; private set; }
        public int ProcessId { get; private set; }
        public long ProcessStartTicks { get; private set; }
        public RecoveryState State { get; private set; }
        public string Reason { get; private set; }
        public RecoveryReason ReasonCode { get; private set; }
        internal string Before { get; private set; }
        internal string Applied { get; private set; }
        internal bool OlderRecord { get; private set; }
        public string Id { get { return RecoveryRow.IdFor(Key, Target, ProcessId, ProcessStartTicks); } }

        internal RecoveryItem(string key, string target, int processId, long processStartTicks, RecoveryState state, string reason, RecoveryReason reasonCode, string before, string applied, bool olderRecord)
        {
            Key = key;
            Target = target;
            ProcessId = processId;
            ProcessStartTicks = processStartTicks;
            State = state;
            Reason = reason;
            ReasonCode = reasonCode;
            Before = before;
            Applied = applied;
            OlderRecord = olderRecord;
        }
    }
    public sealed class BoostJournal
    {
        public string Generation { get; set; }
        public string OriginalPowerScheme { get; set; }
        public string AppliedPowerScheme { get; set; }
        public List<PriorityChange> Processes { get; set; }
        public DateTime StartedUtc { get; set; }
        public List<TweakChange> Tweaks { get; set; }
        public Preferences Options { get; set; }
        public string GameName { get; set; }
        public bool HasRecoveryDetails { get; set; }
        // Completed display rows can be committed in the same write that retires a restore record.
        public RecoverySummary RecoveryCheckpoint { get; set; }
        public string PowerPlanRecoveryOriginal { get; set; }
        // The plan this boost switched to, so a later plan the user picked is told apart from one the app left behind.
        public string PowerPlanRecoveryApplied { get; set; }
        public bool PowerPlanNeedsAttention { get; set; }
        public BoostJournal() { Processes = new List<PriorityChange>(); Tweaks = new List<TweakChange>(); }
    }
    public sealed class TweakChange
    {
        public string Key { get; set; }
        public string Argument { get; set; }
        public string Original { get; set; }
        public string Applied { get; set; }
        public bool Existed { get; set; }
        public int ValueKind { get; set; }
        public int Pid { get; set; }
        public string ProcessImage { get; set; }
        public long StartTicks { get; set; }
        public long WindowHandle { get; set; }
        public bool ApplyCompleted { get; set; }
        internal bool WasAlreadyOriginal { get; set; }
        internal RecoveryReason RestoreSkipCode { get; set; }
        internal string SkipRestore(RecoveryReason reason, string detail)
        {
            RestoreSkipCode = reason;
            return detail;
        }
        public bool NoChange { get; set; }
        public List<string> Details { get; set; }
    }
    public sealed class PlanRequest
    {
        public string Target { get; set; }
        public bool HighPerformance { get; set; }
        public bool UnparkCores { get; set; }
        public bool DisableCpuIdle { get; set; }
        public List<string> PowerControls { get; set; }
    }
    public sealed class Sample
    {
        public DateTime TimeUtc { get; set; }
        public double Cpu { get; set; }
        public bool CpuValid { get; set; }
        public bool RamValid { get; set; }
        public double MemoryPercent { get; set; }
        public double UsedMemoryMb { get; set; }
        public double TotalMemoryMb { get; set; }
        public double DiskPercent { get; set; }
        public double DiskFreeGb { get; set; }
        public double DiskTotalGb { get; set; }
        public double DownloadKb { get; set; }
        public double UploadKb { get; set; }
    }
    public sealed class AppProcess
    {
        public string Name { get; set; }
        public int Count { get; set; }
        public double MemoryMb { get; set; }
    }
    public sealed class CleanRoot
    {
        public string Name { get; set; }
        public string Path { get; set; }
        public int AgeHours { get; set; }
    }
    public sealed class CleanFile
    {
        public string Path { get; set; }
        public string Category { get; set; }
        public long Bytes { get; set; }
        public DateTime LastWriteUtc { get; set; }
    }
    public sealed class CleanResult
    {
        public int Removed { get; set; }
        public int Skipped { get; set; }
        public long Bytes { get; set; }
    }
    public sealed class ProfileBackup
    {
        public string OriginalPath { get; set; }
        public string BackupPath { get; set; }
        public string AppliedHash { get; set; }
        public string Preset { get; set; }
        public DateTime CreatedUtc { get; set; }
        public bool Restored { get; set; }
    }
}
