using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LawmurfTweaks
{
    public sealed partial class BoostService
    {
        private RecoverySummary recoverySession;
        private RecoveryRow[] carriedRecoveryRows = new RecoveryRow[0];

        public RecoverySummary ReadLastRecovery()
        {
            var summary = store.Read<RecoverySummary>(RecoverySummary.FileName, () => null);
            if (summary != null && !HasValidRows(summary))
                throw new InvalidDataException("The last recovery summary is incomplete.");
            return summary;
        }
        private static bool HasValidRows(RecoverySummary summary)
        {
            return summary.Rows != null && summary.Rows.All(row => row != null && !String.IsNullOrWhiteSpace(row.Id)
                && !String.IsNullOrWhiteSpace(row.Name) && Enum.IsDefined(typeof(RecoveryState), row.State)
                && Enum.IsDefined(typeof(RecoveryReason), row.Reason));
        }
        private void BeginRecoverySummary(bool interrupted)
        {
            var record = Journal;
            var carried = new RecoveryRow[0];
            var mode = record.Options == null ? null : record.Options.BoostMode;
            var summary = new RecoverySummary
            {
                Generation = record.Generation, StartedUtc = record.StartedUtc, Interrupted = interrupted,
                Mode = String.IsNullOrWhiteSpace(mode) ? null : BoostModes.Get(mode).Name, Game = record.GameName
            };
            if (interrupted)
            {
                try
                {
                    var previous = record.RecoveryCheckpoint;
                    if ((previous == null || previous.Generation != record.Generation || !HasValidRows(previous))
                        && !String.IsNullOrEmpty(record.Generation)) previous = ReadLastRecovery();
                    if (previous != null && previous.Generation == record.Generation && HasValidRows(previous))
                    {
                        summary.EndedUtc = previous.EndedUtc;
                        summary.Interrupted = previous.Interrupted || !previous.EndedUtc.HasValue;
                        carried = previous.Rows.Where(row => !row.NeedsRestore).ToArray();
                    }
                }
                catch (InvalidDataException error) { store.Log("Previous recovery summary unavailable: " + error.Message); }
                catch (IOException error) { store.Log("Previous recovery summary unavailable: " + error.Message); }
            }
            carriedRecoveryRows = carried;
            recoverySession = summary;
        }
        public RecoverySummary RecoverySnapshot()
        {
            var current = recoverySession;
            if (current == null) return null;
            var rows = RecoveryItems.Select(ToRecoveryRow).ToList();
            var ids = new HashSet<string>(rows.Select(row => row.Id), StringComparer.Ordinal);
            rows.AddRange(carriedRecoveryRows.Where(row => ids.Add(row.Id)));
            return new RecoverySummary
            {
                Generation = current.Generation, StartedUtc = current.StartedUtc, EndedUtc = current.EndedUtc,
                Interrupted = current.Interrupted, Mode = current.Mode, Game = current.Game, Rows = rows
            };
        }
        private static RecoveryRow ToRecoveryRow(RecoveryItem item)
        {
            string target = item.ProcessId > 0 ? item.Target : null;
            if (!String.IsNullOrEmpty(target) && target.Length > 120) target = target.Substring(0, 120);
            return new RecoveryRow
            {
                Id = item.Id, Name = RecoveryRow.NameFor(item.Key, item.Target), Target = target, State = item.State,
                Reason = item.ReasonCode, Before = item.Before, Applied = item.Applied, OlderRecord = item.OlderRecord
            };
        }
        private void WriteRecoveryCheckpoint()
        {
            var previous = Journal.RecoveryCheckpoint;
            var checkpoint = RecoverySnapshot();
            checkpoint.Rows.RemoveAll(row => row.NeedsRestore);
            Journal.RecoveryCheckpoint = checkpoint;
            try { store.Write("boost-journal.json", Journal); }
            catch { Journal.RecoveryCheckpoint = previous; throw; }
        }
        private bool SaveRecoverySummary()
        {
            try { store.Write(RecoverySummary.FileName, RecoverySnapshot()); return true; }
            catch (IOException error) { store.Log("Recovery summary could not be saved: " + error.Message); }
            catch (UnauthorizedAccessException error) { store.Log("Recovery summary could not be saved: " + error.Message); }
            catch (System.Security.SecurityException error) { store.Log("Recovery summary could not be saved: " + error.Message); }
            catch (InvalidOperationException error) { store.Log("Recovery summary could not be saved: " + error.Message); }
            return false;
        }
        private bool ReleaseDesktopKeyGuard(List<string> report)
        {
            try
            {
                if (!store.Exists("desktop-key-guard.off")) store.Write("desktop-key-guard.off", true);
                return true;
            }
            catch (IOException error) { store.Log("Recovery could not release the key guard: " + error.Message); }
            catch (UnauthorizedAccessException error) { store.Log("Recovery could not release the key guard: " + error.Message); }
            catch (System.Security.SecurityException error) { store.Log("Recovery could not release the key guard: " + error.Message); }
            report.Add(RecoveryCopy.Blocker(RecoveryBlock.KeyGuardFile));
            return false;
        }
        private void TryDeleteCompletedJournal()
        {
            try { store.Delete("boost-journal.json"); }
            catch (IOException error) { store.Log("Completed recovery record could not be removed: " + error.Message); }
            catch (UnauthorizedAccessException error) { store.Log("Completed recovery record could not be removed: " + error.Message); }
            catch (System.Security.SecurityException error) { store.Log("Completed recovery record could not be removed: " + error.Message); }
        }
        private static string TweakRecoveryId(TweakChange change)
        { return RecoveryRow.IdFor(change.Key, change.Key == "power-session" ? null : change.Argument, change.Pid, change.StartTicks); }
        private void SetRecovery(TweakChange change, RecoveryState state, string reason = null, RecoveryReason? code = null)
        {
            if (state == RecoveryState.Restored && change.WasAlreadyOriginal) code = RecoveryReason.AlreadyOriginal;
            else if (state == RecoveryState.Skipped && !code.HasValue && change.RestoreSkipCode != RecoveryReason.Unknown)
                code = change.RestoreSkipCode;
            SetRecovery(change.Key, change.Argument, change.Pid, change.StartTicks, state, reason, code,
                change.Original, change.ApplyCompleted && !change.NoChange ? change.Applied : null);
        }
        // applied is false when the boost left the priority alone, so the row doesn't claim a value the boost never set.
        private void SetPriorityRecovery(PriorityChange change, RecoveryState state, string reason = null, RecoveryReason? code = null, bool applied = true)
        { SetRecovery("game-priority", change.Name, change.Pid, change.StartTicks, state, reason, code, change.Original.ToString(), applied ? change.Applied.ToString() : null); }
        private void SetPowerRecovery(RecoveryState state, string reason = null, RecoveryReason? code = null, string before = null)
        { SetRecovery("active-power-plan", null, 0, 0, state, reason, code, before ?? Journal.OriginalPowerScheme, Journal.AppliedPowerScheme); }
        private void SetRecovery(string key, string target, int pid, long startTicks, RecoveryState state, string reason,
            RecoveryReason? code = null, string before = null, string applied = null)
        {
            if (key == "power-session") target = null;
            recoveryItems[Tuple.Create(key, target, pid, startTicks)] = new RecoveryItem(key, target, pid, startTicks, state, reason,
                code ?? RecoveryRow.DefaultReason(state), RecoveryValue(key, before),
                RecoveryValue(key, applied), Journal != null && !Journal.HasRecoveryDetails);
        }
        // Copies of built-in plans (such as Ultimate Performance) get a new ID, so ask Windows for the plan's
        // own name instead of showing "Custom plan". The name is read once, when the row is recorded.
        private string RecoveryValue(string key, string value)
        {
            string label = RecoveryRow.SafeValue(key, value);
            if (key != "active-power-plan" || label != "Custom plan") return label;
            var names = system as IPowerSchemeNames;
            if (names == null) return label;
            try
            {
                string name = names.GetPowerSchemeName(value);
                return String.IsNullOrWhiteSpace(name) ? label : name.Trim();
            }
            catch (Exception error) { store.Log("Recovery could not read a power plan name: " + error.Message); return label; }
        }
    }
}