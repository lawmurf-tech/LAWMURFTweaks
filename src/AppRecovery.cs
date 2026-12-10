using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace LawmurfTweaks
{
    public sealed partial class AppWindow
    {
        private static readonly Brush RecoveryAmber = Brush("#F5B83D");
        private static readonly RecoveryState[] RecoveryOrder = { RecoveryState.RetryAvailable, RecoveryState.PendingRestore, RecoveryState.Skipped, RecoveryState.Restored };
        private RecoverySummary lastRecovery;
        private string recoveryError;
        private string recoverySetAsideMessage;
        private bool recoveryReadBlocksBoost;
        private bool recoveryCanSetAside;
        private string recoveryErrorFile;
        private DateTime recoveryErrorTime;
        private TextBlock recoveryBadge;
        private Border recoveryBadgeBox;
        private TextBlock recoveryHeadline;
        private Border recoverySummaryCard;
        private RecoveryRun recoveryRun;
        private bool? restoredExpanded;
        private string stopTrackingConfirmId;
        private bool? administratorPreview; // hidden renders only; the live app always asks Windows
        public const string StopTrackingConfirmText = "LAWMURF Tweaks will stop trying to restore this setting. It will stay as it is now. You can change it yourself in Windows Settings.";
        private readonly Dictionary<string, RecoveryRowControls> recoveryControls = new Dictionary<string, RecoveryRowControls>();

        private sealed class RecoveryRun
        {
            public RecoverySummary Summary;
            public int Total, Done;
            public string Current;
            public bool Administrator;
            public string Headline { get { return "Restoring… " + Done + " of " + Total + " done"; } }
        }
        private sealed class RecoveryRowControls
        {
            public TextBlock Reason, Help, Older;
            public FrameworkElement Progress;
            public Button Retry, StopConfirm;
            public RecoveryRow Row;
        }

        private RecoverySummary CurrentRecovery() { return boost.RecoverySnapshot() ?? lastRecovery; }
        private int RecoveryAttention()
        {
            if (recoveryRun != null) return recoveryRun.Summary.Rows.Count(row => row.NeedsRestore);
            if (!sessions.RestorePending) return 0;
            var summary = CurrentRecovery();
            return summary == null ? 0 : summary.Rows.Count(row => row.NeedsRestore);
        }
        private void SetRecoveryError(Exception error, string file, bool missingRecord = false)
        {
            recoveryReadBlocksBoost = file == "boost-journal.json";
            recoveryCanSetAside = recoveryReadBlocksBoost && (error is RecoveryRecordBlockedException || error is System.IO.InvalidDataException);
            recoveryError = error is RecoveryRecordBlockedException ? error.Message
                : missingRecord ? "The recovery record is missing. The saved summary can't confirm which changes were restored."
                : error is System.IO.InvalidDataException ? "The file is unreadable or incomplete."
                : error is UnauthorizedAccessException ? "Windows denied access to the file."
                : error is System.IO.IOException ? "Windows could not open the file. It may be in use."
                : error is TimeoutException ? "Another recovery check is still running." : "Recovery could not read or save its record.";
            recoveryErrorFile = file;
            recoveryErrorTime = DateTime.Now;
            store.Log("Recovery error (" + file + "): " + recoveryError);
        }
        private List<string> ReadRecoveryAtStartup()
        {
            var report = new List<string>();
            if (!inspectionOnly)
            {
                try { report = boost.Recover(); }
                catch (Exception error) { SetRecoveryError(error, "boost-journal.json"); return report; }
            }
            if (boost.RecoverySnapshot() == null)
            {
                try { lastRecovery = ReadCompletedRecovery(); }
                catch (System.IO.FileNotFoundException error) { SetRecoveryError(error, RecoverySummary.FileName, missingRecord: true); }
                catch (Exception error) { SetRecoveryError(error, RecoverySummary.FileName); }
            }
            return report;
        }
        private RecoverySummary ReadCompletedRecovery()
        {
            var summary = boost.ReadLastRecovery();
            if (summary != null && summary.Rows.Any(row => row.NeedsRestore))
                throw new System.IO.FileNotFoundException("The last recovery summary still has outstanding changes, but the recovery record is missing.");
            return summary;
        }
        private async void RetryRecoveryRecord()
        {
            if (inspectionOnly || busy || closing || exiting) return;
            ClearRecoveryReadError();
            if (boost.Active) { await RestoreSession(); return; }
            busy = true;
            Navigate(page);
            try
            {
                var messages = await System.Threading.Tasks.Task.Run(() => sessions.Recover());
                if (boost.RecoverySnapshot() == null)
                    lastRecovery = await System.Threading.Tasks.Task.Run(() => ReadCompletedRecovery());
                SetStatus(RecoveryAttention() > 0 ? RecoveryStatusLine() : messages.Count == 0 ? "Recovery checked." : String.Join(" ", messages));
            }
            catch (System.IO.FileNotFoundException error)
            {
                SetRecoveryError(error, RecoverySummary.FileName, missingRecord: true);
                SetStatus(RecoveryStatusLine());
            }
            catch (Exception error)
            {
                SetRecoveryError(error, store.Exists("boost-journal.json") ? "boost-journal.json" : RecoverySummary.FileName);
                SetStatus(RecoveryStatusLine());
            }
            finally { busy = false; Navigate(page); FocusRecoverySummary(); CompleteRestoreQueue(); }
        }
        private void SetAsideDamagedRecord()
        {
            if (inspectionOnly || busy || closing || exiting) return;
            var choice = SessionPlanChoice.None;
            try { if (boost.SessionPlanActive()) { choice = AskSessionPlanChoice(); if (choice == SessionPlanChoice.None) return; } }
            catch (Exception error) { Error(error); return; }
            try
            {
                string message = boost.SetAsideDamagedJournal(choice);
                Guid? leftover = boost.UnverifiedSessionPlan;
                if (leftover.HasValue && !inspectionOnly && Confirm("A power plan named \u201c" + GamingPowerTweaks.SessionPlanName + "\u201d is still in Power Options (" + leftover.Value
                    + ").\n\nThe app couldn't confirm that it made this plan, so it may be one you made yourself. Delete it?", "Delete leftover power plan?"))
                {
                    try { message += " " + boost.DeleteUnverifiedSessionPlan(leftover.Value); }
                    catch (Exception error) { message += " The plan wasn't deleted: " + error.Message; store.Log("Leftover power plan not deleted: " + error.Message); }
                }
                ClearRecoveryReadError();
                recoverySetAsideMessage = message;
                AppRuntime.CleanupStaleWatchdogMarkers(store, AppRuntime.ProcessIdentityMayBeAlive);
                SetStatus(message);
            }
            catch (Exception error) { Error(error); }
            RefreshPower(); Navigate(page);
        }
        private SessionPlanChoice AskSessionPlanChoice()
        {
            var dialog = NewDialog("Power plan after set aside", 520, 250); dialog.Tag = "session-plan-choice-dialog";
            var choice = SessionPlanChoice.None;
            var panel = new StackPanel { Margin = new Thickness(18) };
            var text = T("The temporary LAWMURF gaming session plan is still active, and the damaged record doesn't say which plan you had before. Choose the plan to use from now on.", 13);
            text.TextWrapping = TextWrapping.Wrap; panel.Children.Add(text);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) };
            var balanced = SmallButton("Switch to Balanced", () => { choice = SessionPlanChoice.SwitchToBalanced; dialog.Close(); }); balanced.Tag = "switch-to-balanced";
            var keep = SmallButton("Keep the current plan", () => { choice = SessionPlanChoice.KeepCurrent; dialog.Close(); }); keep.Tag = "keep-current-plan"; keep.Margin = new Thickness(8, 0, 0, 0);
            var cancel = SmallButton("Cancel", () => dialog.Close()); cancel.Tag = "cancel-plan-choice"; cancel.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(balanced); row.Children.Add(keep); row.Children.Add(cancel); panel.Children.Add(row);
            dialog.Content = panel; dialog.ShowDialog();
            return choice;
        }
        private void ClearRecoveryReadError()
        {
            recoveryError = null;
            recoverySetAsideMessage = null;
            recoveryReadBlocksBoost = false;
            recoveryCanSetAside = false;
        }
        private async void RequestRecoveryRow(string id)
        {
            if (inspectionOnly || busy || recoveryRun != null || closing || exiting) return;
            selection.SuppressCurrent();
            await RestoreSession(id);
        }
        private RecoveryRun BeginRecoveryRun(string selectedId)
        {
            var summary = CurrentRecovery() ?? new RecoverySummary();
            return new RecoveryRun
            {
                Summary = summary, Total = summary.Rows.Count(row => row.NeedsRestore && (selectedId == null || row.Id == selectedId)),
                Administrator = !inspectionOnly && WindowsTweaks.IsAdministrator
            };
        }
        private Action<string, bool> ReportRecoveryProgress(RecoveryRun running)
        {
            return (id, done) => Window.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
            {
                if (recoveryRun != running) return;
                string previous = running.Current;
                running.Current = done ? null : id;
                if (done) running.Done = Math.Min(running.Total, running.Done + 1);
                if (page == "Recovery") UpdateRecoveryRunVisuals(previous);
            }));
        }
        private void UpdateRecoveryRunVisuals(string previous)
        {
            if (recoveryRun == null || recoveryHeadline == null) return;
            recoveryHeadline.Text = recoveryRun.Headline;
            AutomationProperties.SetName(recoverySummaryCard, recoveryRun.Headline + ". Changing your settings back. This usually takes a few seconds.");
            UpdateRecoveryLine(previous);
            if (recoveryRun.Current != previous) UpdateRecoveryLine(recoveryRun.Current);
        }
        private void UpdateRecoveryLine(string id)
        {
            RecoveryRowControls controls;
            if (id == null || !recoveryControls.TryGetValue(id, out controls)) return;
            bool active = recoveryRun.Current == id;
            controls.Reason.Text = active ? "Restoring now…" : controls.Row.ReasonText(recoveryRun.Administrator);
            SetRecoveryHelp(controls.Help, active ? null : controls.Row.HelpText(recoveryRun.Administrator));
            SetOlderRecordNote(controls.Older, !active && controls.Row.OlderRecord);
            controls.Progress.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            if (controls.Retry != null) controls.Retry.Content = active ? "Retrying…" : "Retry";
        }
        private void AskStopTracking(string id)
        {
            if (busy || recoveryRun != null) return;
            stopTrackingConfirmId = id;
            Navigate(page);
            var target = Window.Dispatcher;
            target.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                var confirm = recoveryControls.ContainsKey(id) ? recoveryControls[id].StopConfirm : null;
                if (confirm != null && Window.IsVisible) Keyboard.Focus(confirm);
            }));
        }
        private void CancelStopTracking()
        {
            stopTrackingConfirmId = null;
            Navigate(page);
        }
        private async void ConfirmStopTracking(string id, string name)
        {
            stopTrackingConfirmId = null;
            if (inspectionOnly || busy || recoveryRun != null || closing || exiting) { Navigate(page); return; }
            if (!WindowsTweaks.IsAdministrator)
            {
                // The button is only shown as Administrator; check again in case that changed since it was drawn.
                SetStatus("Stop tracking needs the app open as Administrator.");
                Navigate(page);
                return;
            }
            busy = true;
            selection.SuppressCurrent();
            Navigate(page);
            try
            {
                var outcome = await System.Threading.Tasks.Task.Run(() => sessions.TryStopTracking(id));
                SetStatus(outcome == StopTrackingResult.Stopped
                    ? "Stopped tracking " + name + ". It stays as it is now." + (sessions.RestorePending ? "" : " New boosts can start.")
                    : outcome == StopTrackingResult.RecoveryBusy ? BoostService.RecoveryBusyMessage
                    : outcome == StopTrackingResult.NotAdministrator ? "Stop tracking needs the app open as Administrator."
                    : "This change can't be untracked. Open Recovery for details.");
            }
            catch (RecoveryRecordBlockedException error)
            { SetRecoveryError(error, "boost-journal.json"); SetStatus(RecoveryStatusLine()); }
            catch (Exception error)
            {
                store.Log("Stop tracking could not finish: " + error);
                SetStatus("Couldn't stop tracking this change. Try again, or open Activity for details.");
            }
            finally { busy = false; RefreshPower(); Navigate(page); FocusRecoverySummary(); CompleteRestoreQueue(); }
        }
        private void FocusRecoverySummary()
        {
            if (page != "Recovery" || recoveryHeadline == null || !Window.IsVisible) return;
            var headline = recoveryHeadline;
            Window.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            { if (page == "Recovery" && recoveryHeadline == headline && Window.IsVisible) Keyboard.Focus(headline); }));
        }
        private void CompleteRestoreQueue()
        {
            if (exitRequested) ExitApplication();
            else if (restoreQueued) { restoreQueued = false; RequestRestore(); }
        }
        private void ReportRecoveryFinished(RecoveryRun run, string selectedId)
        {
            var after = CurrentRecovery() ?? new RecoverySummary();
            int left = after.Rows.Count(row => row.NeedsRestore);
            var targets = new HashSet<string>(run.Summary.Rows.Where(row => row.NeedsRestore && (selectedId == null || row.Id == selectedId)).Select(row => row.Id));
            int restored = after.Rows.Count(row => targets.Contains(row.Id) && row.State == RecoveryState.Restored && !row.Untracked);
            int kept = after.Rows.Count(row => targets.Contains(row.Id) && row.State == RecoveryState.Skipped && row.Reason == RecoveryReason.Changed);
            if (left > 0)
            {
                int admin = after.Rows.Count(row => row.State == RecoveryState.RetryAvailable && row.Reason == RecoveryReason.AccessDenied);
                int untrackable = after.Rows.Count(row => row.CanStopTracking(run.Administrator));
                string still = admin > 0 && !run.Administrator
                    ? RecoveryCopy.Changes(admin) + (admin == 1 ? " still needs" : " still need") + " Administrator"
                    : RecoveryCopy.Changes(left) + " still couldn't be changed";
                SetStatus("Restored " + restored + " of " + run.Total + ". " + still + (untrackable > 0 && untrackable == left ? " — see Skipped." : " — see Recovery.")
                    + (kept > 0 ? " " + RecoveryCopy.KeptMessage(kept) : ""));
                if (selectedId == null) NotifyUnfinishedRecovery(left);
            }
            else
            {
                var notice = RecoveryCopy.Finished(after);
                SetStatus(notice[0]);
                if (selectedId == null) Notify(notice[1], notice[2]);
            }
        }
        private void NotifyUnfinishedRecovery(int left)
        {
            if (left > 0) Notify(RecoveryCopy.Changes(left) + " didn't restore",
                "Your PC is mostly back to normal. Click to open Recovery and finish.", click: OpenRecovery);
        }
        private string RecoveryStatusLine()
        {
            if (recoveryCanSetAside) return recoveryError + " Open Recovery for details.";
            if (recoveryError != null) return recoveryError.StartsWith("The recovery record is missing.", StringComparison.Ordinal)
                ? "Recovery record missing. Open Activity for details." : "Can't read the recovery record. Try again, or open Activity.";
            int left = RecoveryAttention();
            return left > 0 ? RecoveryCopy.Needs(left) + " restoring. Open Recovery for details." : "Recovery checked.";
        }
        public void SelectRecoveryPage() { Navigate("Recovery"); }
        private void OpenRecovery()
        {
            SelectRecoveryPage();
            if (!inspectionOnly) ShowWindow();
        }
        // The badge, its screen reader name and the page must agree: a record that can't be read needs
        // attention even though no change can be counted, so it shows "!" instead of a hidden or "0" badge.
        private void RefreshRecoveryBadge(int count)
        {
            if (recoveryBadge == null) return;
            bool unreadable = recoveryError != null;
            recoveryBadge.Text = unreadable ? "!" : count > 0 ? count.ToString() : "";
            recoveryBadgeBox.Visibility = unreadable || count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Button button;
            if (nav.TryGetValue("Recovery", out button)) AutomationProperties.SetName(button, RecoveryNavigationName(count, unreadable));
        }
        internal static string RecoveryNavigationName(int count, bool unreadable)
        {
            return unreadable ? "Recovery, needs attention" : count > 0 ? "Recovery, " + RecoveryCopy.Changes(count) + " not restored" : "Recovery";
        }
        private UIElement RecoveryNavigation()
        {
            var label = T("↺     Recovery", 12, null, true);
            label.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
            recoveryBadge = T("", 10, Brushes.Black, true);
            recoveryBadgeBox = new Border { Child = recoveryBadge, Background = RecoveryAmber, Margin = new Thickness(10, 0, 0, 0),
                Padding = new Thickness(5, 1, 5, 1), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, Tag = "recovery-badge" };
            return Row(label, recoveryBadgeBox);
        }
        private UIElement RecoveryBanner()
        {
            int left = RecoveryAttention();
            if (left == 0 && !recoveryReadBlocksBoost) return null;
            string title = recoveryError == null ? RecoveryCopy.Changes(left) + " from your last boost still " + (left == 1 ? "needs" : "need") + " restoring."
                : recoveryCanSetAside ? "Recovery needs your attention." : "Can't read the recovery record.";
            var open = RecoveryButton("Open Recovery", SelectRecoveryPage);
            var restore = RecoveryButton("Restore now", RequestRestore, true);
            var card = Card(RecoveryHeader(RecoveryMarker(RecoveryState.RetryAvailable, 30), Stack(RecoveryText(title, 14, Text, true),
                RecoveryText("New boosts wait until this is done.", 11, Muted)), new[] { open, restore }), 14);
            card.Tag = "recovery-banner";
            return card;
        }
        private void RecoveryPage()
        {
            CompactHeading("Recovery", "What your last boost changed in Windows, and whether each one is back how you had it.");
            bool administrator = recoveryRun != null ? recoveryRun.Administrator : administratorPreview ?? (!inspectionOnly && WindowsTweaks.IsAdministrator);
            host.Children.Add(BuildRecoveryPanel(recoveryRun == null ? CurrentRecovery() : recoveryRun.Summary, administrator));
        }
        private FrameworkElement BuildRecoveryPanel(RecoverySummary summary, bool administrator)
        {
            recoveryControls.Clear();
            var panel = Stack();
            var rows = summary == null ? new List<RecoveryRow>() : summary.Rows;
            bool activeBoost = boost.Active && !sessions.RestorePending && recoveryRun == null;
            int left = rows.Count(row => row.NeedsRestore);
            int needsAdmin = rows.Count(row => row.State == RecoveryState.RetryAvailable && row.Reason == RecoveryReason.AccessDenied);
            int untrackable = rows.Count(row => row.CanStopTracking(administrator));
            int skipped = rows.Count(row => row.Group(administrator) == RecoveryState.Skipped);
            int restored = rows.Count(row => row.State == RecoveryState.Restored && !row.Untracked);
            int untracked = rows.Count(row => row.Untracked);
            int kept = RecoveryCopy.EditsKept(summary);
            string headline, detail, hint = null;
            var actions = new List<Button>();
            RecoveryState marker;
            if (recoveryRun != null)
            {
                headline = recoveryRun.Headline;
                detail = "Changing your settings back. This usually takes a few seconds.";
                marker = RecoveryState.PendingRestore;
                actions.Add(RecoveryButton("Restoring…", RequestRestore, true));
            }
            else if (recoveryError != null)
            {
                headline = recoveryError.StartsWith("The recovery record is missing.", StringComparison.Ordinal)
                    ? "Recovery record missing" : "Can't read the recovery record";
                detail = headline == "Recovery record missing"
                    ? "The last summary is incomplete. The app can't confirm which changes were restored."
                    : "The file that tracks what your last boost changed couldn't be opened, so the app can't tell what has been changed back yet.";
                if (recoveryCanSetAside)
                {
                    headline = "Recovery needs your attention";
                    detail = recoveryError;
                }
                hint = recoveryCanSetAside ? "Set aside keeps the record for diagnosis and lets new boosts run. Check the active plan and review Activity first."
                    : "Press Try again. If it still fails, close and reopen LAWMURF Tweaks, then open Activity to see what the last boost changed.";
                marker = RecoveryState.Skipped;
                actions.Add(RecoveryButton("Open Activity", ShowActivity));
                if (recoveryCanSetAside) actions.Add(RecoveryButton("Set aside", SetAsideDamagedRecord, true));
                else actions.Add(RecoveryButton("Try again", RetryRecoveryRecord, true));
            }
            else if (recoverySetAsideMessage != null)
            {
                headline = "Recovery record set aside";
                detail = recoverySetAsideMessage;
                marker = RecoveryState.Skipped;
                actions.Add(RecoveryButton("Open Activity", ShowActivity));
            }
            else if (activeBoost)
            {
                headline = "Boost active";
                detail = "When you finish the boost, Recovery shows which Windows changes were restored.";
                marker = RecoveryState.PendingRestore;
                actions.Add(RecoveryButton("Restore now", RequestRestore, true));
            }
            else if (left > 0)
            {
                bool blockedAsAdmin = administrator && needsAdmin > 0;
                headline = RecoveryCopy.Needs(left) + " restoring";
                detail = blockedAsAdmin
                    ? "Windows blocked " + RecoveryCopy.Changes(needsAdmin) + " even as Administrator. "
                        + (untrackable == needsAdmin ? "See Skipped below to change it yourself or stop tracking it."
                        : untrackable == 0 ? "See Try again below." : "See Skipped and Try again below.") + " New boosts wait until this is done."
                    : "Your PC is mostly back to normal. " + (needsAdmin > 0
                        ? (needsAdmin == 1 ? "One needs Administrator first" : RecoveryCopy.Changes(needsAdmin) + " need Administrator first") + " — see Try again below."
                        : "Press Restore now to finish.") + " New boosts wait until this is done.";
                marker = RecoveryState.RetryAvailable;
                if (needsAdmin > 0 && !administrator) actions.Add(RecoveryButton("Open as Administrator", () => Elevate(true)));
                actions.Add(RecoveryButton(blockedAsAdmin && untrackable == left ? "Try again" : "Restore now (" + left + ")", RequestRestore, true));
            }
            else if (summary != null && untracked > 0)
            {
                // Honest wording: an untracked setting was not changed back, so don't claim the PC is back to normal.
                headline = "Nothing left to restore";
                detail = RecoveryCopy.Changes(restored) + (restored == 1 ? " was" : " were") + " restored. "
                    + untracked + (untracked == 1 ? " is" : " are") + " no longer tracked and stay" + (untracked == 1 ? "s" : "") + " as it is now"
                    + (skipped > 0 ? ". " + skipped + (skipped == 1 ? " was" : " were") + " skipped on purpose." : ".")
                    + " New boosts can start.";
                marker = RecoveryState.Restored;
            }
            else if (summary != null)
            {
                headline = skipped == 0 ? "Your PC is back to normal" : "Nothing left to restore";
                if (skipped > 0)
                    detail = restored + " restored, " + skipped + " skipped." + (kept > 0 ? " " + RecoveryCopy.KeptMessage(kept) : "");
                else detail = restored == 0 ? "There were no Windows changes to restore from your last boost."
                    : (restored == 1 ? "The change from your last boost was restored." : "All " + restored + " changes from your last boost were restored.");
                marker = RecoveryState.Restored;
            }
            else
            {
                headline = "Nothing to restore";
                detail = "You haven't boosted yet on this PC. After a boost, this page shows every Windows change it made and whether it has been changed back.";
                marker = RecoveryState.Skipped;
                actions.Add(RecoveryButton("Go to Booster", () => Navigate("Booster")));
            }

            recoveryHeadline = RecoveryText(headline, 19, Text, true);
            recoveryHeadline.Focusable = true; KeyboardNavigation.SetIsTabStop(recoveryHeadline, false);
            recoveryHeadline.Tag = "recovery-headline";
            var lines = Stack(recoveryHeadline, Gap(3), RecoveryText(detail, 11, Text));
            if (hint != null) { lines.Children.Add(Gap(4)); lines.Children.Add(RecoveryText(hint, 10, Muted)); }
            FrameworkElement header;
            if (summary == null && recoveryError == null && recoveryRun == null)
            {
                var empty = Stack(RecoveryMarker(marker, 30), Gap(10), lines, Gap(10), actions[0]);
                empty.HorizontalAlignment = HorizontalAlignment.Center; empty.MaxWidth = 490;
                foreach (FrameworkElement child in empty.Children) child.HorizontalAlignment = HorizontalAlignment.Center;
                foreach (var text in lines.Children.OfType<TextBlock>()) text.TextAlignment = TextAlignment.Center;
                header = empty;
            }
            else header = RecoveryHeader(RecoveryMarker(marker, 30, recoveryError != null ? "?" : null), lines, actions);
            var summaryStack = Stack(header);
            recoverySummaryCard = Card(summaryStack, 16);
            recoverySummaryCard.Tag = "recovery-summary";
            AutomationProperties.SetLiveSetting(recoverySummaryCard, AutomationLiveSetting.Polite);
            AutomationProperties.SetName(recoverySummaryCard, headline + ". " + detail);
            panel.Children.Add(recoverySummaryCard);
            if (recoveryError != null)
            {
                panel.Children.Add(Gap(10));
                panel.Children.Add(RecoveryText("Error detail (for help): " + recoveryError + " · " + recoveryErrorFile + " · " + recoveryErrorTime.ToString("HH:mm"), 10, Muted));
                return panel;
            }
            if (summary == null || activeBoost) return panel;
            if (rows.Count > 0)
            {
                summaryStack.Children.Add(Gap(13));
                summaryStack.Children.Add(RecoveryBar(rows, administrator));
            }
            summaryStack.Children.Add(new Border { Background = Brush("#333333"), Height = 1, Margin = new Thickness(0, 10, 0, 8) });
            summaryStack.Children.Add(RecoveryText(summary.DescribeSession(DateTime.Now), 10, Muted));
            foreach (var state in RecoveryOrder)
            {
                var group = rows.Where(row => row.Group(administrator) == state).ToList();
                if (group.Count == 0) continue;
                panel.Children.Add(Gap(10));
                panel.Children.Add(RecoveryGroup(state, group, administrator, group.Count != rows.Count));
            }
            panel.Children.Add(Gap(10));
            panel.Children.Add(RecoveryText("Ctrl + Alt + F12  Restore  ·  Restore keeps settings that changed after your boost.", 9, Muted));
            if (recoveryRun != null) UpdateRecoveryRunVisuals(null);
            return panel;
        }
        private FrameworkElement RecoveryGroup(RecoveryState state, List<RecoveryRow> rows, bool administrator, bool mixed)
        {
            var list = Stack();
            for (int i = 0; i < rows.Count; i++) list.Children.Add(RecoveryLine(rows[i], administrator, i != 0));
            var head = new WrapPanel();
            head.Children.Add(RecoveryText(RecoveryGroupName(state) + " · " + rows.Count, 13, Text, true));
            string note = state == RecoveryState.RetryAvailable ? "These didn't change back. Do what it says under each one, then Retry."
                : state == RecoveryState.PendingRestore ? "Not changed back yet. Press Restore now."
                : state == RecoveryState.Skipped ? (rows.Any(row => row.NeedsRestore) ? "These were left as they are. See the reason on each row." : "Left as they are on purpose. You don't need to do anything.")
                : rows.Any(row => row.Untracked) ? "Back how you had them before the boost, or no longer tracked."
                : "Back how you had them before the boost.";
            var sub = RecoveryText(note, 10, Muted);
            sub.Margin = new Thickness(8, 3, 0, 0); head.Children.Add(sub);
            var headDock = new DockPanel();
            if (state == RecoveryState.Restored && mixed)
            {
                list.Visibility = restoredExpanded == true ? Visibility.Visible : Visibility.Collapsed;
                Button toggle = null;
                toggle = RecoveryButton(restoredExpanded == true ? "Hide" : "Show " + rows.Count, () =>
                {
                    restoredExpanded = list.Visibility != Visibility.Visible;
                    list.Visibility = restoredExpanded == true ? Visibility.Visible : Visibility.Collapsed;
                    toggle.Content = restoredExpanded == true ? "Hide" : "Show " + rows.Count;
                });
                toggle.Tag = "recovery-show-restored";
                toggle.Padding = new Thickness(8, 3, 8, 3);
                DockPanel.SetDock(toggle, Dock.Right); headDock.Children.Add(toggle);
            }
            headDock.Children.Add(head);
            var card = Card(Stack(new Border { Child = headDock, Padding = new Thickness(16, 10, 16, 8) }, list), 0);
            card.Tag = "recovery-group-" + state;
            return card;
        }
        private static string RecoveryGroupName(RecoveryState state)
        {
            switch (state)
            {
                case RecoveryState.RetryAvailable: return "Try again";
                case RecoveryState.PendingRestore: return "Waiting to restore";
                case RecoveryState.Skipped: return "Skipped";
                default: return "Restored";
            }
        }
        private FrameworkElement RecoveryLine(RecoveryRow row, bool administrator, bool divided)
        {
            var state = row.Group(administrator);
            var marker = RecoveryMarker(state, 22, row.Untracked ? "–" : null);
            var name = Stack(RecoveryText(row.Name, 12, Text, true));
            var change = row.ChangeText();
            if (!String.IsNullOrEmpty(change)) name.Children.Add(RecoveryText(change, 10, Muted));
            var reason = RecoveryText(row.ReasonText(administrator), 11, Text);
            var help = RecoveryText("", 10, Muted);
            SetRecoveryHelp(help, row.HelpText(administrator));
            var older = RecoveryText("", 10, Muted);
            SetOlderRecordNote(older, row.OlderRecord);
            var line = new Border { Height = 2, Background = new LinearGradientBrush(new GradientStopCollection
            {
                new GradientStop(Colors.White, 0), new GradientStop(Colors.White, 0.4), new GradientStop(Color.FromRgb(51,51,51), 0.4), new GradientStop(Color.FromRgb(51,51,51), 1)
            }, 0), Margin = new Thickness(0, 5, 0, 0), Visibility = Visibility.Collapsed };
            var why = Stack(reason, help, older, line);
            Button retry = null;
            FrameworkElement action;
            if (state == RecoveryState.RetryAvailable)
            {
                retry = RecoveryButton("Retry", () => RequestRecoveryRow(row.Id));
                retry.Tag = "recovery-retry";
                AutomationProperties.SetName(retry, "Retry " + row.Name);
                action = retry;
            }
            else if (row.CanStopTracking(administrator))
            {
                var stop = RecoveryButton("Stop tracking", () => AskStopTracking(row.Id));
                stop.Tag = "recovery-stop-tracking";
                stop.Padding = new Thickness(8, 5, 8, 5);
                AutomationProperties.SetName(stop, "Stop tracking " + row.Name);
                action = stop;
            }
            else
            {
                string text = state == RecoveryState.PendingRestore ? "WAITING" : state == RecoveryState.Skipped ? "SKIPPED" : row.Untracked ? "NOT TRACKED" : "RESTORED";
                var chip = Chip(text); chip.BorderBrush = Brush("#444444"); chip.BorderThickness = new Thickness(1);
                action = chip;
            }
            FrameworkElement cells = RecoveryRowGrid(marker, name, why, action);
            Button confirmStop = null;
            if (stopTrackingConfirmId == row.Id && row.CanStopTracking(administrator))
            {
                confirmStop = RecoveryButton("Stop tracking", () => ConfirmStopTracking(row.Id, row.Name), true);
                confirmStop.Tag = "recovery-stop-confirm";
                AutomationProperties.SetName(confirmStop, "Confirm stop tracking " + row.Name);
                var cancel = RecoveryButton("Cancel", CancelStopTracking);
                cancel.Tag = "recovery-stop-cancel";
                var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
                cancel.Margin = new Thickness(0, 0, 8, 0);
                buttons.Children.Add(cancel); buttons.Children.Add(confirmStop);
                var question = RecoveryText("Stop tracking " + row.Name + "?", 12, Text, true);
                var box = new Border { Background = Brush("#1A1A1A"), BorderBrush = Brush("#555555"), BorderThickness = new Thickness(1),
                    Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(34, 10, 0, 2), Tag = "recovery-stop-dialog",
                    Child = Stack(question, Gap(4), RecoveryText(StopTrackingConfirmText, 11, Text), buttons) };
                AutomationProperties.SetName(box, "Stop tracking " + row.Name + "? " + StopTrackingConfirmText);
                AutomationProperties.SetLiveSetting(box, AutomationLiveSetting.Assertive);
                box.KeyDown += (s, e) => { if (e.Key == Key.Escape) { e.Handled = true; CancelStopTracking(); } };
                cells = Stack(cells, box);
            }
            var item = new Border { Child = cells, BorderBrush = Brush("#1D1D1D"), BorderThickness = new Thickness(0, divided ? 1 : 0, 0, 0),
                Padding = new Thickness(16, 9, 16, 9), Tag = row.Id };
            AutomationProperties.SetName(item, row.Name + ", " + RecoveryGroupName(state) + ", " + row.ReasonText(administrator));
            recoveryControls[row.Id] = new RecoveryRowControls { Reason = reason, Help = help, Older = older, Progress = line, Retry = retry, StopConfirm = confirmStop, Row = row };
            return item;
        }
        private static Grid RecoveryRowGrid(FrameworkElement marker, FrameworkElement name, FrameworkElement why, FrameworkElement action)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.Children.Add(marker); grid.Children.Add(name); grid.Children.Add(why); grid.Children.Add(action);
            name.Margin = new Thickness(0, 0, 12, 0); why.Margin = new Thickness(0, 0, 10, 0);
            Grid.SetColumn(name, 1); Grid.SetColumn(why, 2); Grid.SetColumn(action, 3);
            action.HorizontalAlignment = HorizontalAlignment.Right; action.VerticalAlignment = VerticalAlignment.Top;
            grid.SizeChanged += (s, e) =>
            {
                bool narrow = e.NewSize.Width < 555;
                grid.ColumnDefinitions[2].Width = narrow ? new GridLength(0) : new GridLength(1.6, GridUnitType.Star);
                grid.ColumnDefinitions[3].Width = narrow ? new GridLength(0) : new GridLength(96);
                Grid.SetColumn(why, narrow ? 1 : 2); Grid.SetRow(why, narrow ? 1 : 0);
                Grid.SetColumn(action, narrow ? 1 : 3); Grid.SetRow(action, narrow ? 2 : 0);
                action.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                action.Margin = narrow ? new Thickness(0, 6, 0, 0) : new Thickness(0);
            };
            return grid;
        }
        private static Grid RecoveryHeader(FrameworkElement marker, FrameworkElement labels, IEnumerable<Button> buttons)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            foreach (var button in buttons) { button.Margin = new Thickness(7, 0, 0, 4); actions.Children.Add(button); }
            Grid.SetColumn(labels, 1); Grid.SetColumn(actions, 2);
            grid.Children.Add(marker); grid.Children.Add(labels); grid.Children.Add(actions);
            grid.SizeChanged += (s, e) =>
            {
                bool narrow = e.NewSize.Width < 635 - (actions.Children.Count < 2 ? 150 : 0);
                Grid.SetColumn(actions, narrow ? 1 : 2); Grid.SetRow(actions, narrow ? 1 : 0);
                actions.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                actions.Margin = narrow ? new Thickness(0, 8, 0, 0) : new Thickness(7, 0, 0, 0);
            };
            return grid;
        }
        private static FrameworkElement RecoveryBar(List<RecoveryRow> rows, bool administrator)
        {
            var bar = new Grid { Height = 8, Background = Brush("#333333"), Tag = "recovery-bar" };
            var legend = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
            var states = new[] { RecoveryState.Restored, RecoveryState.Skipped, RecoveryState.PendingRestore, RecoveryState.RetryAvailable };
            int untracked = rows.Count(row => row.Untracked);
            var labels = new[] { untracked > 0 ? "restored or untracked" : "restored", "skipped", "waiting", "need retry" };
            var phrases = new List<string>();
            for (int i = 0; i < states.Length; i++)
            {
                var state = states[i];
                int count = rows.Count(row => row.Group(administrator) == state);
                var brush = state == RecoveryState.Restored ? Brushes.White : state == RecoveryState.Skipped ? Brush("#555555")
                    : state == RecoveryState.RetryAvailable ? RecoveryAmber : RecoveryStripes();
                string label = count + " " + (count == 1 && i == 3 ? "needs retry" : labels[i]);
                phrases.Add(label);
                if (count == 0) continue;
                int column = bar.ColumnDefinitions.Count;
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(count, GridUnitType.Star) });
                var segment = new Border { Background = brush, Margin = new Thickness(0, 0, 1, 0) };
                Grid.SetColumn(segment, column); bar.Children.Add(segment);
                var square = new Border { Width = 8, Height = 8, Margin = new Thickness(0, 0, 5, 0), Background = brush };
                var item = Row(square, T(label, 10, Text)); item.Margin = new Thickness(0, 0, 13, 0); legend.Children.Add(item);
            }
            AutomationProperties.SetName(bar, String.Join(", ", phrases) + ", out of " + rows.Count);
            return Stack(bar, legend);
        }
        private static Brush RecoveryStripes()
        {
            var group = new DrawingGroup();
            group.Children.Add(new GeometryDrawing(Brushes.Black, null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
            group.Children.Add(new GeometryDrawing(null, new Pen(Brushes.White, 1.6),
                Geometry.Parse("M-4,8 L4,0 M0,8 L8,0 M4,8 L12,0")));
            return new DrawingBrush(group) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, 8, 8),
                ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 8, 8), TileMode = TileMode.Tile };
        }
        private static Border RecoveryMarker(RecoveryState state, double size, string glyph = null)
        {
            bool waiting = state == RecoveryState.PendingRestore;
            bool skipped = state == RecoveryState.Skipped;
            var marker = new Border { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Background = state == RecoveryState.RetryAvailable ? RecoveryAmber : state == RecoveryState.Restored ? Brushes.White : Brushes.Transparent,
                CornerRadius = waiting ? new CornerRadius(size / 2) : new CornerRadius(0),
                BorderBrush = waiting ? Brushes.White : Brush("#777777"), BorderThickness = new Thickness(waiting ? 2 : skipped ? 1 : 0) };
            if (!waiting)
            {
                var label = T(glyph ?? (skipped ? "–" : state == RecoveryState.Restored ? "✓" : "!"), size > 22 ? 17 : 12, skipped ? Text : Brushes.Black, true);
                label.HorizontalAlignment = HorizontalAlignment.Center; label.VerticalAlignment = VerticalAlignment.Center;
                marker.Child = label;
            }
            return marker;
        }
        private static TextBlock RecoveryText(string text, double size, Brush colour, bool bold = false)
        { var block = T(text, size, colour, bold); block.TextWrapping = TextWrapping.Wrap; return block; }
        private Button RecoveryButton(string text, Action action, bool primary = false)
        {
            var button = primary ? B(text, action, true) : SmallButton(text, action);
            button.IsEnabled = !busy && recoveryRun == null;
            button.Padding = new Thickness(11, 7, 11, 7);
            return button;
        }
        public const string OlderRecordText = "Some details weren’t recorded for this change.";
        // Like the help line, a hidden note keeps no text, so screen readers can't read it out.
        private static void SetOlderRecordNote(TextBlock target, bool show)
        {
            target.Text = show ? OlderRecordText : "";
            target.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }
        private static void SetRecoveryHelp(TextBlock target, string help)
        {
            target.Inlines.Clear();
            target.Visibility = String.IsNullOrEmpty(help) ? Visibility.Collapsed : Visibility.Visible;
            if (String.IsNullOrEmpty(help)) return;
            if (help.StartsWith("Fix:", StringComparison.Ordinal))
            {
                target.Inlines.Add(new System.Windows.Documents.Run("Fix:") { Foreground = Brushes.White, FontWeight = FontWeights.SemiBold });
                target.Inlines.Add(help.Substring(4));
            }
            else target.Inlines.Add(help);
        }
    }
}