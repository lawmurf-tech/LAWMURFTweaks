using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Security;
using System.Web.Script.Serialization;

namespace LawmurfTweaks
{
    public enum RecoveryReason
    {
        Unknown, NotAttempted, Interrupted, AccessDenied, Busy, Changed, TargetGone, NoChange, AlreadyOriginal,
        NoLongerTracked // appended so saved numeric values from earlier builds keep their meaning
    }

    // This display record deliberately contains no Windows snapshots or raw exception text.
    public sealed class RecoveryRow
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Target { get; set; }
        public string Before { get; set; }
        public string Applied { get; set; }
        public RecoveryState State { get; set; }
        public RecoveryReason Reason { get; set; }
        public bool OlderRecord { get; set; }

        public bool Untracked { get { return State == RecoveryState.Restored && Reason == RecoveryReason.NoLongerTracked; } }
        // Only settings a person can change back themselves in Windows Settings may be untracked.
        // Process-tied rows (suspended apps, Explorer, game priority) end when the process exits,
        // and services or the session power plan copy are never left for the person to fix by hand.
        private static readonly HashSet<string> SettingKeys = new HashSet<string>(StringComparer.Ordinal)
        { "windows-setting", "active-power-plan", "sticky", "filter", "toggle", "mouse-acceleration" };
        public static bool IsSettingKey(string key) { return key != null && SettingKeys.Contains(key); }
        internal static string KeyOf(string id)
        {
            int end = id == null ? -1 : id.IndexOf('|');
            return end < 0 ? null : id.Substring(0, end);
        }
        public bool IsSetting() { return IsSettingKey(KeyOf(Id)); }
        public bool CanStopTracking(bool administrator)
        { return administrator && IsSetting() && State == RecoveryState.RetryAvailable && Reason == RecoveryReason.AccessDenied; }
        public bool NeedsRestore { get { return State == RecoveryState.PendingRestore || State == RecoveryState.RetryAvailable; } }
        public RecoveryState Group(bool administrator)
        {
            return CanStopTracking(administrator) ? RecoveryState.Skipped : State;
        }
        public string ChangeText()
        {
            var parts = new List<string>();
            if (!String.IsNullOrEmpty(Target)) parts.Add(Target);
            bool restored = State == RecoveryState.Restored && !Untracked;
            if (!String.IsNullOrEmpty(Before)) parts.Add((restored ? "Back to: " : "Before: ") + Before);
            if (!restored && !String.IsNullOrEmpty(Applied)) parts.Add("Boost set: " + Applied);
            return String.Join(" · ", parts);
        }
        public string ReasonText(bool administrator)
        {
            if (State == RecoveryState.PendingRestore)
                return Reason == RecoveryReason.Interrupted ? "The boost stopped suddenly, so this hasn't been changed back yet." : "Not changed back yet.";
            if (State == RecoveryState.RetryAvailable)
            {
                if (Reason == RecoveryReason.AccessDenied) return !administrator ? "Windows blocked this change."
                    : IsSetting() ? "Windows wouldn't let the app change this back, even as Administrator. Another program or a school/work policy may control it."
                    : "Windows wouldn't let the app change this back, even as Administrator. Another program may be using it.";
                if (Reason == RecoveryReason.Busy) return "Windows was busy with this setting.";
                return "Something went wrong changing this back.";
            }
            if (Untracked) return "No longer tracked. It stays as it is now.";
            if (State == RecoveryState.Restored)
            {
                if (Reason == RecoveryReason.AlreadyOriginal) return "Already back how you had it.";
                if (KeyOf(Id) == "power-session") return "Your original plan is active and the temporary copy was removed.";
                return "Back how you had it.";
            }
            if (Reason == RecoveryReason.Changed)
                return KeyOf(Id) == "power-session" ? "Your current plan was kept and the temporary copy was removed."
                    : "This changed after the boost, so we kept the current setting.";
            if (Reason == RecoveryReason.TargetGone) return String.IsNullOrEmpty(Target)
                ? "This setting isn't on this PC any more." : Target + " was closed, so there was nothing to change back.";
            if (Reason == RecoveryReason.AccessDenied) return KeyOf(Id) != "service" ? "Windows blocked this during the boost. Nothing needed changing back."
                : !administrator ? "Skipped because the app wasn't open as Administrator. Nothing was changed."
                : "Windows didn't let the app pause this service during the boost, so it was left running.";
            return "This didn't need to be changed back.";
        }
        public string HelpText(bool administrator)
        {
            if (State == RecoveryState.PendingRestore) return "Press Restore now to finish.";
            if (Untracked) return IsSetting() ? "You can change it yourself in Windows Settings." : null;
            if (!administrator && State == RecoveryState.Skipped && Reason == RecoveryReason.AccessDenied && KeyOf(Id) == "service")
                return "To include it, open the app as Administrator before your next boost.";
            if (State != RecoveryState.RetryAvailable) return null;
            if (Reason == RecoveryReason.AccessDenied) return !administrator ? "Fix: Open the app as Administrator, then Retry."
                : IsSetting() ? "You can change it yourself in Windows Settings, then use Try again, or stop tracking it."
                : "Fix: Close anything that might be using it, then Retry. If it keeps failing, open Activity for details.";
            if (Reason == RecoveryReason.Busy) return "Fix: Wait a few seconds, then Retry.";
            return "Fix: Retry. If it fails again, open Activity for details.";
        }

        internal static string IdFor(string key, string target, int pid, long start)
        {
            target = target ?? "";
            return String.Join("|", key ?? "", target.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), target, pid.ToString(System.Globalization.CultureInfo.InvariantCulture),
                start.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        internal static RecoveryReason Failure(Exception error)
        {
            for (Exception current = error; current != null; current = current.InnerException)
            {
                var native = current as Win32Exception;
                int code = native == null ? current.HResult & 0xffff : native.NativeErrorCode;
                if (current is UnauthorizedAccessException || current is SecurityException || code == 5 || code == 1314)
                    return RecoveryReason.AccessDenied;
                if (current is TimeoutException || current is System.ServiceProcess.TimeoutException ||
                    code == 32 || code == 33 || code == 170 || code == 1460) return RecoveryReason.Busy;
            }
            return RecoveryReason.Unknown;
        }
        internal static RecoveryReason DefaultReason(RecoveryState state)
        {
            if (state == RecoveryState.PendingRestore) return RecoveryReason.NotAttempted;
            return state == RecoveryState.Skipped ? RecoveryReason.NoChange : RecoveryReason.Unknown;
        }

        internal static string NameFor(string key, string argument)
        {
            if (key == "windows-setting")
            {
                var setting = WindowsSettingsCatalog.Find(argument);
                return setting == null ? "Windows preference" : setting.Title;
            }
            if (key == "service")
            {
                if (String.Equals(argument, "wuauserv", StringComparison.OrdinalIgnoreCase)) return "Pause automatic updates";
                string service;
                return argument != null && WindowsTweaks.AllowedServices.TryGetValue(argument, out service) ? service : "Windows service";
            }
            if (key == "active-power-plan") return "Gaming power plan";
            if (key == "power-session") return "Session power plan";
            if (key == "suspend") return "Pause background app";
            if (key == "explorer") return "Pause desktop shell";
            if (key == "trim") return "Clean background-app RAM";
            var definition = TweakCatalog.Options.FirstOrDefault(t => t.Id == key);
            return definition == null ? "Windows change" : definition.Title;
        }

        internal static string SafeValue(string key, string value)
        {
            if (String.IsNullOrEmpty(value)) return null;
            if (key == "active-power-plan") return WindowsSystem.PowerName(value);
            int number;
            if (key == "game-priority" && Int32.TryParse(value, out number) && Enum.IsDefined(typeof(ProcessPriorityClass), number))
            {
                switch ((ProcessPriorityClass)number)
                {
                    case ProcessPriorityClass.AboveNormal: return "Above normal";
                    case ProcessPriorityClass.BelowNormal: return "Below normal";
                    case ProcessPriorityClass.RealTime: return "Real time";
                    default: return ((ProcessPriorityClass)number).ToString();
                }
            }
            if (key == "service" || key == "suspend" || key == "explorer")
                return value == "Stopped" || value == "Suspended" ? "Paused" : value == "Running" ? "Running" : null;
            try
            {
                var json = new JavaScriptSerializer();
                if (key == "windows-setting")
                {
                    var saved = json.Deserialize<WindowsRegistryValue>(value);
                    if (saved != null && !saved.Exists) return "Windows default";
                    if (saved != null && saved.Kind == 4 && (saved.Data == "0" || saved.Data == "1")) return saved.Data == "0" ? "Off" : "On";
                }
                if (key == "mouse-acceleration")
                {
                    var settings = json.Deserialize<int[]>(value);
                    if (settings != null && settings.Length == 3) return settings[2] == 0 ? "Off" : "On";
                }
                if (key == "background-memory" || key == "game-memory")
                {
                    var settings = json.Deserialize<uint[]>(value);
                    if (settings != null && settings.Length == 1 && settings[0] >= 1 && settings[0] <= 5)
                        return new[] { "Very low", "Low", "Medium", "Below normal", "Normal" }[settings[0] - 1];
                }
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return null;
        }
    }

    public sealed class RecoverySummary
    {
        public const string FileName = "last-recovery.json";
        public string Generation { get; set; }
        public DateTime StartedUtc { get; set; }
        public DateTime? EndedUtc { get; set; }
        public bool Interrupted { get; set; }
        public string Mode { get; set; }
        public string Game { get; set; }
        public List<RecoveryRow> Rows { get; set; }

        public RecoverySummary() { Rows = new List<RecoveryRow>(); }

        public string DescribeSession(DateTime localNow)
        {
            if (StartedUtc == default(DateTime)) return "Last boost · " + RecoveryCopy.Changes(Rows.Count) + " recorded";
            var start = StartedUtc.ToLocalTime();
            var date = start.Date == localNow.Date ? "today " : start.Date == localNow.Date.AddDays(-1) ? "yesterday " : start.ToString("dd MMM yyyy ");
            var end = Interrupted ? " – stopped suddenly" : !EndedUtc.HasValue ? "" : " – " + EndedUtc.Value.ToLocalTime().ToString("HH:mm");
            var mode = String.IsNullOrWhiteSpace(Mode) ? "Manual" : Mode + " mode";
            // A manual boost without a game used to read "Manual · Manual"; leave the game out instead.
            var game = String.IsNullOrWhiteSpace(Game) ? "" : Game + " · ";
            return "Last boost: " + mode + " · " + game + date + start.ToString("HH:mm") + end + " · " + RecoveryCopy.Changes(Rows.Count) + " recorded";
        }
    }

    public enum RecoveryBlock { None, AnotherRestore, KeyGuardFile }

    public static class RecoveryCopy
    {
        public static string Changes(int count) { return count + (count == 1 ? " change" : " changes"); }
        public static string Needs(int count) { return Changes(count) + (count == 1 ? " still needs" : " still need"); }
        // Status line, notification title and notification body after a whole restore with nothing left.
        // "Back to normal" only when every change really went back; skipped or untracked rows stay as they are.
        public static string[] Finished(RecoverySummary summary)
        {
            int restored = summary.Rows.Count(row => row.State == RecoveryState.Restored && !row.Untracked);
            int skipped = summary.Rows.Count(row => row.State == RecoveryState.Skipped);
            int untracked = summary.Rows.Count(row => row.Untracked);
            int kept = EditsKept(summary);
            var counts = new List<string> { restored + " restored" };
            if (skipped > 0) counts.Add(skipped + " skipped");
            if (untracked > 0) counts.Add(untracked + " no longer tracked");
            string status = String.Join(", ", counts) + ".";
            string detail = kept > 0 ? KeptMessage(kept) : "Nothing left to restore.";
            return new[] { status + " " + detail, "Restore finished", status + " " + detail };
        }
        public static int EditsKept(RecoverySummary summary)
        { return summary == null ? 0 : summary.Rows.Count(row => row.State == RecoveryState.Skipped && row.Reason == RecoveryReason.Changed); }
        public static string KeptMessage(int count)
        { return count == 1 ? "A setting changed during the boost was kept." : count + " settings changed during the boost were kept."; }
        // A service result that means Restore never started, which must be shown instead of a progress report.
        public static string Blocker(RecoveryBlock blocker)
        {
            switch (blocker)
            {
                case RecoveryBlock.AnotherRestore: return BoostService.RecoveryBusyMessage;
                case RecoveryBlock.KeyGuardFile: return "Restore couldn't start. Windows may still be using a recovery file. Close apps using it, then use Restore now.";
                default: return null;
            }
        }
        public static string TrayMenu(int count) { return "⚠ " + Changes(count) + " not restored · Open Recovery"; }
        public static string TrayTooltip(int left, bool running, bool busy, bool active, bool hasGame, bool pending, bool readError = false)
        {
            string state = readError ? "can't read recovery record" : running ? "restoring…" : left > 0 ? Changes(left) + " not restored"
                : pending ? "restore pending" : busy ? "working" : active ? "boost active" : hasGame ? "game detected" : "waiting for a game";
            return "LAWMURF Tweaks — " + state;
        }
    }
}