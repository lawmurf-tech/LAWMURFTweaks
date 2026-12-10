using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LawmurfTweaks;

internal static class RecoveryPanelChecks
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string Journal = "boost-journal.json";
    private const string ActiveSetting = "windows-game-mode";
    private const string OtherSetting = "windows-background-capture";
    private static readonly string SettingId = RecoveryRow.IdFor("windows-setting", OtherSetting, 0, 0);
    private static readonly string ServiceId = RecoveryRow.IdFor("service", "wuauserv", 0, 0);
    private const string StopTrackingConfirmText = "LAWMURF Tweaks will stop trying to restore this setting. It will stay as it is now. You can change it yourself in Windows Settings.";

    public static void Run(Action<bool, string> check, Func<string, Storage> store)
    {
        RetryTargetsOneRecordAndReportsProgress(check, store("recovery-panel-actions"));
        LastSessionSurvivesJournalDeletion(check, store("recovery-panel-persist"));
        OlderRecordRendersWithMissingDetail(check, store("recovery-panel-legacy"));
        RecoveryViewsMatchSavedRows(check, store("recovery-panel-ui"));
        UnreadableRecoveryDisplaysError(check, store("recovery-panel-error"));
        SummaryWriteFailureKeepsCheckpoint(check, store("recovery-final-save"));
        InterruptedRestoreKeepsCommittedRows(check, store("recovery-partial-commit"));
        LockedKeyGuardKeepsRetryAvailable(check, store("recovery-marker-lock"));
        MissingRecoveryRecordDoesNotBlockBoost(check, store("recovery-missing-record"));
        UnreadableActiveRecordStillBlocksBoost(check, store("recovery-invalid-journal"));
        ActiveBoostDoesNotAdvertiseRecovery(check, store("recovery-live-boost"));
        GameDetectionRefreshKeepsRecoveryView(check, store("recovery-detection-refresh"));
        WindowsFailuresHaveSpecificReasons(check);
        TrayTextFitsNotifyIcon(check);
        StopTrackingUnblocksBoost(check, store("recovery-stop-single"));
        StopTrackingLeavesOtherRowsPending(check, store("recovery-stop-mixed"));
        StopTrackingLoadsVersion200Journal(check, store("recovery-stop-legacy"));
        StopTrackingConfirmationAndCounts(check, store("recovery-stop-ui"), store("recovery-stop-ui-single"), store("recovery-stop-ui-mixed"));
        StopTrackingRefusedOutsideSettings(check, store("recovery-stop-row-types"));
        StopTrackingNeedsElevation(check, store("recovery-stop-non-admin"));
        StopTrackingRollsBackWhenJournalWriteFails(check, store("recovery-stop-write-failure"));
        RecoveryGateBlocksConcurrentWriters(check, store("recovery-gate-held"));
        ServiceRestoreTreatsPendingAsBusy(check);
        FinishedWordingMatchesOutcome(check);
        AdministratorBannerBeforeBoost(check, store("administrator-banner"));
        GamesDialogGpuChoice(check, store("games-gpu-choice"));
    }

    private static void GamesDialogGpuChoice(Action<bool, string> check, Storage store)
    {
        var app = new HiddenApp(store);
        string id = app.AddGame("Example", @"C:\Games\Example\Game.exe");
        app.SetGpuChoicePreview(false);
        var dialog = app.OpenGamesDialog();
        check(HiddenApp.FindIn(dialog, "game-gpu-" + id) == null, "the GPU choice is hidden on a PC with one graphics adapter");
        app.SetGpuChoicePreview(true);
        dialog = app.OpenGamesDialog();
        var gpu = HiddenApp.FindIn(dialog, "game-gpu-" + id) as CheckBox;
        check(gpu != null && gpu.IsChecked == false && AutomationProperties.GetName(gpu) == "Use the high-performance GPU for Example", "the Games dialog offers a named high-performance GPU choice per game");
        gpu.IsChecked = true;
        gpu = HiddenApp.FindIn(dialog, "game-gpu-" + id) as CheckBox;
        check(gpu != null && gpu.IsChecked == true && store.Exists("gpu-preferences.json"), "ticking records the original value and stays ticked");
        ((Button)HiddenApp.FindIn(dialog, "game-remove-" + id)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(!store.Read<List<GpuPreferenceRecord>>("gpu-preferences.json", () => null).Any(), "removing the game puts its graphics preference back");
        dialog.Close(); app.Window.Close();
    }

    private static void AdministratorBannerBeforeBoost(Action<bool, string> check, Storage store)
    {
        var app = new HiddenApp(store);
        app.SetAdministratorPreview(false);
        app.Navigate("Booster");
        var title = app.Find("administrator-banner-title") as TextBlock;
        check(app.Find("administrator-banner") != null && title != null && title.Text.Contains("need Administrator") && title.Text.Contains("Windows Search indexing")
            && app.Find("administrator-restart") is Button, "without Administrator, the Booster page names the selected service controls and offers a restart");
        app.Render("administrator-banner");
        ((Button)app.Find("administrator-not-now")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        string dismissed = (string)app.Data.GetType().GetProperty("AdministratorPromptDismissed").GetValue(app.Data, null);
        check(app.Find("administrator-banner") == null && dismissed != null && dismissed.Contains("service-WSearch"), "Not now hides the reminder for this selection");
        app.Data.GetType().GetProperty("AdministratorPromptDismissed").SetValue(app.Data, "performance|older-selection", null);
        app.Navigate("Booster");
        check(app.Find("administrator-banner") != null, "the reminder returns when the selection it was hidden for changes");
        app.SetAdministratorPreview(true);
        app.Navigate("Booster");
        check(app.Find("administrator-banner") == null, "no reminder when the app already runs as Administrator");
        app.SetAdministratorPreview(false);
        app.MarkBoostActive();
        app.Navigate("Booster");
        check(app.Find("administrator-banner") == null, "no reminder during a boost, so the permission prompt never interrupts a game");
        app.Window.Close();
    }

    private static BoostService Service(Storage store, FakeRegistry registry)
    {
        var boost = new BoostService(store, new UnusedWindows(), new WindowsSettingsTweaks(registry, () => 30000, () => "Professional"));
        boost.IsElevated = () => true; // Fake elevation: the tests never depend on how this PC was started.
        return boost;
    }
    private static Preferences Options(params string[] settings)
    { return new Preferences { HighPerformance = false, BlockWindowsKey = false, WindowsSettings = settings.ToList() }; }

    private static void RetryTargetsOneRecordAndReportsProgress(Action<bool, string> check, Storage store)
    {
        var registry = new FakeRegistry();
        var boost = Service(store, registry);
        boost.Start(Options(ActiveSetting, OtherSetting), new int[0], () => { }, "Fixture game");
        registry.Failures["AutoGameModeEnabled"] = new UnauthorizedAccessException("fixture private detail");
        registry.Failures["HistoricalCaptureEnabled"] = new TimeoutException("fixture private reason");
        boost.Restore();
        var saved = boost.ReadLastRecovery();
        var denied = saved.Rows.Single(row => row.Reason == RecoveryReason.AccessDenied);
        var busy = saved.Rows.Single(row => row.Reason == RecoveryReason.Busy);
        check(denied.Group(false) == RecoveryState.RetryAvailable && denied.Group(true) == RecoveryState.Skipped
            && denied.HelpText(false).StartsWith("Fix: Open", StringComparison.Ordinal), "confirmed restore denial has the standard and Administrator groups");
        check(denied.NeedsRestore && File.ReadAllText(store.FilePath(Journal)).Contains(ActiveSetting),
            "Administrator display skips never discard an owned setting");
        check(!File.ReadAllText(store.FilePath(RecoverySummary.FileName)).Contains("fixture private"), "the saved presentation omits raw error details");
        check(busy.ReasonText(false) == "Windows was busy with this setting." && busy.HelpText(false) == "Fix: Wait a few seconds, then Retry.",
            "busy restoration has the designed copy");

        registry.Failures.Remove("AutoGameModeEnabled");
        registry.Calls.Clear();
        var events = new List<string>();
        new GameProfileSession(boost, recovering: true).RestoreChanges(denied.Id, (id, done) => events.Add(id + (done ? " done" : " started")));
        check(events.SequenceEqual(new[] { denied.Id + " started", denied.Id + " done" }), "Retry sends start and finish for one exact record");
        check(registry.Calls.SequenceEqual(new[] { "AutoGameModeEnabled" }) && boost.Journal.Tweaks.Single().Argument == OtherSetting,
            "Retry changes only the selected Windows setting and retains other pending records");
        saved = boost.ReadLastRecovery();
        check(saved.Rows.Single(row => row.Id == denied.Id).State == RecoveryState.Restored
            && saved.Rows.Single(row => row.Id == busy.Id).State == RecoveryState.RetryAvailable,
            "the partial save has the same restored and retry rows as the service");
    }

    private static void LastSessionSurvivesJournalDeletion(Action<bool, string> check, Storage store)
    {
        var registry = new FakeRegistry();
        var boost = Service(store, registry);
        boost.Start(Options(ActiveSetting, OtherSetting), new int[0], () => { }, "Fixture game");
        registry.Failures["AutoGameModeEnabled"] = new UnauthorizedAccessException("first attempt");
        boost.Restore();
        var partial = boost.ReadLastRecovery();
        check(partial.Rows.Count(row => row.State == RecoveryState.Restored) == 1 && store.Exists(Journal),
            "partial recovery saves completed rows before reopening");
        registry.Failures.Clear();
        var reopened = Service(new Storage(store.DirectoryPath), registry);
        reopened.Recover();
        check(!store.Exists(Journal) && !reopened.Active, "completed restore still deletes the Windows recovery record");
        var saved = Service(store, registry).ReadLastRecovery();
        check(saved.Rows.Count == 2 && saved.Rows.All(row => row.State == RecoveryState.Restored),
            "the durable summary preserves both restored rows across restart and record deletion");
        check(saved.Game == "Fixture game" && saved.EndedUtc.HasValue && !saved.Interrupted && saved.Generation == partial.Generation,
            "the saved session identifies the original game and time of the restore");
        check(saved.Rows.All(row => row.ChangeText().Contains("Back to:")), "restored rows show an evidenced baseline");

        var after = Service(store, registry);
        after.Start(Options(OtherSetting), new int[0], () => { }, "A new game");
        var next = after.RecoverySnapshot();
        check(next.Generation != saved.Generation && next.Game == "A new game" && next.Rows.Count == 1
            && next.Rows[0].State == RecoveryState.PendingRestore, "the next boost presents its own rows and identity");
        registry.Delete("", "HistoricalCaptureEnabled");
        after.Restore();
        var originalRow = after.ReadLastRecovery().Rows.Single();
        check(originalRow.State == RecoveryState.Restored && originalRow.ReasonText(false) == "Already back how you had it.",
            "a verified original value has the distinct already-restored explanation");
    }

    private static void OlderRecordRendersWithMissingDetail(Action<bool, string> check, Storage store)
    {
        var registry = new FakeRegistry();
        var adapter = new WindowsSettingsTweaks(registry, () => 30000, () => "Professional");
        var change = adapter.Prepare(WindowsSettingsTweaks.Key, 0, ActiveSetting);
        adapter.Apply(change);
        change.ApplyCompleted = true;
        var old = new JavaScriptSerializer().Serialize(new BoostJournal { StartedUtc = DateTime.UtcNow, Tweaks = new List<TweakChange> { change } });
        old = old.Replace(",\"GameName\":null,\"HasRecoveryDetails\":false", "");
        File.WriteAllText(store.FilePath(Journal), old);
        var boost = Service(store, registry);
        boost.Recover();
        var summary = boost.ReadLastRecovery();
        check(summary.Interrupted && !summary.EndedUtc.HasValue && summary.Rows.Single().OlderRecord && !store.Exists(Journal),
            "an older record keeps its unknown end time and identifies older detail without changing journal recovery");
    }

    private static void RecoveryViewsMatchSavedRows(Action<bool, string> check, Storage store)
    {
        var app = new HiddenApp(store);
        var summary = MixedSummary();
        store.Write(RecoverySummary.FileName, summary);
        summary = store.Read<RecoverySummary>(RecoverySummary.FileName, () => null);
        app.SetSummary(summary);
        app.MarkRecoveryPending(true);
        app.SetStatus("3 changes still need restoring. Open Recovery for details.");
        app.Navigate("Recovery");
        app.Render("recovery-mixed");
        var groupTags = new[] { "RetryAvailable", "PendingRestore", "Skipped", "Restored" }.Select(s => "recovery-group-" + s);
        check(app.Elements().Where(x => groupTags.Contains(x.Tag as string)).Select(x => (string)x.Tag).SequenceEqual(groupTags),
            "saved statuses render in Try again, Waiting, Skipped, Restored order");
        check(app.Headline == "3 changes still need restoring" && app.Text.Contains("Fix: Open the app as Administrator, then Retry.")
                        && app.Text.Contains("Press Restore now to finish."), "mixed headline and row guidance reflect saved reasons");
        check(AutomationProperties.GetName(app.Find("recovery-bar")) == "9 restored, 2 skipped, 1 waiting, 2 need retry, out of 14"
            && AutomationProperties.GetLiveSetting(app.Find("recovery-summary")) == AutomationLiveSetting.Polite,
            "summary bar counts and live-region accessibility match the saved summary");
        check(((TextBlock)((Border)app.FindInWindow("recovery-badge")).Child).Text == "3"
            && RecoveryCopy.TrayTooltip(3, false, false, true, true, true).EndsWith("3 changes not restored", StringComparison.Ordinal)
            && RecoveryCopy.TrayMenu(3) == "⚠ 3 changes not restored · Open Recovery", "sidebar, menu and tooltip use the same count");
        var fold = (Button)app.Find("recovery-show-restored");
        check((string)fold.Content == "Show 9" && !app.Text.Contains("Back to: Balanced"), "restored rows start folded while other groups are open");
        fold.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check((string)fold.Content == "Hide" && app.Text.Contains("Back to: Balanced"), "Show and Hide reveal the restored rows without changing their saved state");
        fold.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        app.Navigate("Booster");
        check(app.Find("recovery-banner") != null && app.Text.Contains("3 changes from your last boost still need restoring."),
            "Booster shows pending-recovery banner using the same saved total");
        app.Render("recovery-booster");
        app.Navigate("Recovery");

        var previousGroup = app.Find("recovery-group-RetryAvailable");
        app.BeginRenderRun(summary, 3, 1, "pointer");
        app.SetStatus("Restoring 3 changes…");
        app.Navigate("Recovery");
        app.Render("recovery-running");
        check(app.Headline == "Restoring… 1 of 3 done" && app.Text.Contains("Restoring now…")
            && app.Elements().OfType<Button>().Where(b => (string)b.Tag == "recovery-retry").All(b => !b.IsEnabled), "running state displays in-place progress and disables every Retry");
        var runningGroup = app.Find("recovery-group-RetryAvailable");
        app.AdvanceRenderRun(2, "memory", "pointer");
        check(app.Headline == "Restoring… 2 of 3 done" && Object.ReferenceEquals(runningGroup, app.Find("recovery-group-RetryAvailable"))
            && !Object.ReferenceEquals(previousGroup, runningGroup), "progress changes text without rebuilding or moving groups mid-run");
        check(app.Find("recovery-headline").Focusable, "summary headline can receive focus after restoration");
        app.ClearRun();

        FrameworkElement elevated = app.BuildPanel(summary, true);
        Render(elevated, Path.Combine(store.DirectoryPath, "recovery-admin-skipped.png"), 880, 800);
        var elevatedText = TextOf(elevated);
        check(elevatedText.Contains("Skipped · 3") && elevatedText.Contains("even as Administrator") && !elevatedText.Contains("Your PC is back to normal"),
            "elevated denials shift to Skipped while the outstanding change remains visible");
        FrameworkElement narrow = app.BuildPanel(summary, false);
        Render(narrow, Path.Combine(store.DirectoryPath, "recovery-narrow-360.png"), 360, 1260);
        check(narrow.ActualWidth == 360 && TextOf(narrow).Contains("3 changes still need restoring")
            && Logical(narrow).OfType<Button>().Where(b => Convert.ToString(b.Tag) == "recovery-retry").All(b => b.ActualWidth > 0 && Fits(b, narrow)),
            "the 360 px panel stacks live actions inside its width");

        var clean = WithRows(summary, summary.Rows.Where(row => row.State == RecoveryState.Restored));
        store.Write(RecoverySummary.FileName, clean);
        var reopened = new HiddenApp(store);
        reopened.Navigate("Recovery");
        reopened.Render("recovery-all-restored");
        check(reopened.Headline == "Your PC is back to normal" && reopened.Text.Contains("All 9 changes from your last boost were restored.")
            && reopened.Text.Contains("Back to: Balanced") && reopened.Find("recovery-show-restored") == null,
            "opening the app reads the saved all-restored view and expands the restored group");
        var skipped = WithRows(summary, summary.Rows.Where(row => row.State == RecoveryState.Skipped));
        reopened.SetSummary(skipped);
        reopened.Navigate("Recovery");
        reopened.Render("recovery-skipped");
        check(reopened.Headline == "Nothing left to restore" && reopened.Text.Contains("0 restored, 2 skipped.")
            && reopened.Find("recovery-group-Skipped") != null, "skipped-only view explains safe skips without adding a restore action");
        RenderLegacyView(check, reopened, summary);

        reopened.SetSummary(null);
        reopened.Navigate("Recovery");
        reopened.Render("recovery-empty");
        check(reopened.Headline == "Nothing to restore" && reopened.Find("recovery-bar") == null
            && reopened.Elements().OfType<Button>().Any(button => Equals(button.Content, "Go to Booster")), "empty view has a Booster action and no summary bar");
        app.Window.Close(); reopened.Window.Close();
    }

    private static void RenderLegacyView(Action<bool, string> check, HiddenApp app, RecoverySummary summary)
    {
        var legacy = WithRows(summary, new[] { Make("legacy", "Windows preference", RecoveryState.PendingRestore, RecoveryReason.Interrupted) });
        legacy.Interrupted = true;
        legacy.Rows[0].OlderRecord = true;
        app.SetSummary(legacy);
        app.Navigate("Recovery");
        app.Render("recovery-legacy");
        check(app.Text.Contains("Some details weren’t recorded for this change.") && app.Text.Contains("stopped suddenly")
            && app.Headline == "1 change still needs restoring", "older interrupted records show the disclosure and the singular headline");
        legacy.Rows[0].OlderRecord = false;
        app.SetSummary(legacy);
        app.MarkRecoveryPending(true);
        app.Navigate("Recovery");
        check(!app.Elements().OfType<TextBlock>().Any(text => text.Text.Contains("weren’t recorded"))
            && AutomationProperties.GetName(app.RecoveryNavButton()) == "Recovery, 1 change not restored",
            "a hidden older-record note keeps no text for screen readers, and the Recovery button keeps its name on its own page");
        app.MarkRecoveryPending(false);
    }

    private static void UnreadableRecoveryDisplaysError(Action<bool, string> check, Storage store)
    {
        File.WriteAllText(store.FilePath(RecoverySummary.FileName), "{unreadable");
        var app = new HiddenApp(store);
        app.Navigate("Recovery");
        app.Render("recovery-error");
        check(app.Headline == "Can't read the recovery record" && app.Text.Contains("Error detail (for help):")
            && app.Find("recovery-bar") == null && !app.Text.Contains("Your PC is back to normal"), "unreadable storage opens the designed error screen");
        var badge = (Border)app.FindInWindow("recovery-badge");
        check(badge.Visibility == Visibility.Visible && ((TextBlock)badge.Child).Text == "!"
            && AutomationProperties.GetName(app.RecoveryNavButton()) == "Recovery, needs attention",
            "an unreadable record shows the sidebar badge and names the Recovery button instead of hiding them");
        check(File.ReadAllText(store.FilePath(RecoverySummary.FileName)) == "{unreadable"
            && app.Elements().OfType<Button>().Any(button => Equals(button.Content, "Try again")), "error screen offers a retry and preserves the unreadable record");
        app.Window.Close();
    }

    private static void SummaryWriteFailureKeepsCheckpoint(Action<bool, string> check, Storage store)
    {
        var registry = new FakeRegistry();
        var boost = Service(store, registry);
        boost.Start(Options(ActiveSetting, OtherSetting), new int[0], () => { });
        registry.Failures["AutoGameModeEnabled"] = new UnauthorizedAccessException("first restore denied");
        boost.Restore();
        registry.Failures.Clear();
        registry.Calls.Clear();

        using (var held = new FileStream(store.FilePath(RecoverySummary.FileName + ".tmp"), FileMode.Create, FileAccess.Write, FileShare.None))
        {
            boost.Restore();
            var saved = store.Read<BoostJournal>(Journal, () => null);
            check(!boost.Active && saved.Tweaks.Count == 0 && saved.RecoveryCheckpoint.Rows.Count == 2,
                "a locked summary leaves the complete checkpoint in an empty journal and does not block boosting");
            check(boost.ReadLastRecovery().Rows.Any(row => row.NeedsRestore),
                "the fixture retains the old partial summary while the new one is locked");
            var reopened = Service(store, registry);
            reopened.Recover();
            check(!reopened.Active && reopened.RecoverySnapshot().Rows.All(row => row.State == RecoveryState.Restored)
                && registry.Calls.SequenceEqual(new[] { "AutoGameModeEnabled" }),
                "startup uses the committed results when summary export still fails without repeating Windows changes");
        }
        Service(store, registry).Recover();
        check(!store.Exists(Journal) && boost.ReadLastRecovery().Rows.All(row => row.State == RecoveryState.Restored),
            "the next successful export replaces the stale summary and deletes the empty journal");
        string log = File.ReadAllText(store.FilePath("activity.log"));
        check(log.Contains("the summary couldn't be saved, so Recovery may show older details") && !log.Contains("will be saved when"),
            "a summary save failure is reported honestly without promising a later save");
    }

    private static void InterruptedRestoreKeepsCommittedRows(Action<bool, string> check, Storage store)
    {
        var registry = new FakeRegistry();
        registry.Write("", "GameDVR_Enabled", WindowsRegistryValue.From(0));
        var boost = Service(store, registry);
        boost.Start(Options(ActiveSetting, OtherSetting, "windows-game-dvr"), new int[0], () => { });
        var initial = store.Read<BoostJournal>(Journal, () => null);
        check(initial.RecoveryCheckpoint.Rows.Count == 1 && initial.RecoveryCheckpoint.Rows[0].State == RecoveryState.Skipped,
            "an already-configured setting is recorded before any restore starts");

        bool interrupted = false;
        try
        {
            boost.RestoreChanges(null, (id, done) => { if (done) throw new InvalidOperationException("fixture interruption"); });
        }
        catch (InvalidOperationException error) { interrupted = error.Message == "fixture interruption"; }
        var stopped = store.Read<BoostJournal>(Journal, () => null);
        check(interrupted && stopped.Tweaks.Count == 1 && stopped.RecoveryCheckpoint.Rows.Count == 2
            && stopped.RecoveryCheckpoint.Rows.Any(row => row.State == RecoveryState.Restored),
            "the first restored result is committed atomically with the remaining journal before an interruption");
        check(!store.Exists(RecoverySummary.FileName), "the interruption occurred before the separate summary export");

        Service(store, registry).Recover();
        var summary = boost.ReadLastRecovery();
        check(summary.Rows.Count(row => row.State == RecoveryState.Restored) == 2
            && summary.Rows.Count(row => row.State == RecoveryState.Skipped) == 1 && !store.Exists(Journal),
            "reopening finishes the pending change and preserves all the earlier results");
    }

    private static void LockedKeyGuardKeepsRetryAvailable(Action<bool, string> check, Storage store)
    {
        var registry = new FakeRegistry();
        var boost = Service(store, registry);
        var options = Options(ActiveSetting);
        options.BlockWindowsKey = true;
        boost.Start(options, new int[0], () => { });
        var session = new GameProfileSession(boost);
        using (var held = new FileStream(store.FilePath("desktop-key-guard.off.tmp"), FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var result = session.Restore();
            check(result.RestorePending && result.Messages.Any(message => message.Contains("Restore couldn't start"))
                && boost.Journal.Tweaks.Count == 1 && registry.Calls.Count == 0,
                "a temporary key-guard file lock reports restore pending and preserves the untouched Windows action");
            check(File.ReadAllText(store.FilePath("activity.log")).Contains("Restore couldn't start")
                && result.RestoreBlock == RecoveryBlock.KeyGuardFile && result.Messages.Contains(RecoveryCopy.Blocker(result.RestoreBlock)),
                "the key-guard refusal is logged before returning and is the message Restore shows");
        }
        check(!session.Restore().RestorePending && !store.Exists(Journal) && registry.Calls.Count == 1,
            "the regular Restore action succeeds after the file lock clears");
    }

    private static void MissingRecoveryRecordDoesNotBlockBoost(Action<bool, string> check, Storage store)
    {
        store.Write("settings.json", new AppData { SetupCompleted = true, ModesConfigured = true, AutomaticGameProfiles = false });
        store.Write(RecoverySummary.FileName, MixedSummary());
        var app = new HiddenApp(store);
        app.Navigate("Recovery");
        check(app.Headline == "Recovery record missing" && !app.Text.Contains("Your PC is back to normal") && app.Find("recovery-bar") == null,
            "an orphaned partial summary does not claim the old restore succeeded");
        app.Navigate("Booster");
        check(app.Find("recovery-banner") == null && app.Elements().OfType<Button>().Any(button => Equals(button.Content, "Boost now") && button.IsEnabled),
            "an orphaned history file does not disable a new manual boost");
        app.Window.Close();
    }

    private static void UnreadableActiveRecordStillBlocksBoost(Action<bool, string> check, Storage store)
    {
        store.Write("settings.json", new AppData { SetupCompleted = true, ModesConfigured = true, AutomaticGameProfiles = false });
        File.WriteAllText(store.FilePath(Journal), "{unfinished");
        var registry = new FakeRegistry();
        Exception failure = null;
        try { Service(store, registry).Recover(); }
        catch (RecoveryRecordBlockedException error) { failure = error; }
        check(failure != null && registry.Calls.Count == 0 && File.ReadAllText(store.FilePath(Journal)) == "{unfinished",
            "an unreadable active journal is preserved and Windows is never changed");
        var app = new HiddenApp(store);
        app.SetJournalReadError(failure);
        app.Navigate("Booster");
        check(app.Find("recovery-banner") != null && app.Elements().OfType<Button>().Any(button => Equals(button.Content, "Boost now") && !button.IsEnabled),
            "a real journal read failure still prevents overwriting pending recovery");
        app.Window.Close();
    }

    private static void ActiveBoostDoesNotAdvertiseRecovery(Action<bool, string> check, Storage store)
    {
        var app = new HiddenApp(store);
        app.SetSummary(MixedSummary());
        app.MarkBoostActive();
        app.Navigate("Recovery");
        check(app.Headline == "Boost active" && app.Find("recovery-bar") == null
            && !app.Elements().OfType<Button>().Any(button => Equals(button.Tag, "recovery-retry"))
            && ((Border)app.FindInWindow("recovery-badge")).Visibility == Visibility.Collapsed,
            "an active boost does not give planned or background changes a recovery count or row Retry");
        app.Navigate("Booster");
        check(app.Find("recovery-banner") == null, "an active boost without pending recovery does not show the recovery banner");
        app.Window.Close();
    }

    private static void GameDetectionRefreshKeepsRecoveryView(Action<bool, string> check, Storage store)
    {
        var app = new HiddenApp(store);
        app.SetSummary(MixedSummary());
        app.MarkRecoveryPending(true);
        app.Navigate("Recovery");
        var summary = app.Find("recovery-summary");
        var retry = app.Find("recovery-retry");
        var fold = (Button)app.Find("recovery-show-restored");
        fold.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        app.RefreshGameDetectionView(true);
        app.RefreshGameDetectionView(false);
        check(Object.ReferenceEquals(summary, app.Find("recovery-summary")) && Object.ReferenceEquals(retry, app.Find("recovery-retry")),
            "game detection keeps the existing Recovery controls in place");
        check(Object.ReferenceEquals(fold, app.Find("recovery-show-restored")) && Equals(fold.Content, "Hide"),
            "game detection keeps the user's expanded Recovery group");
        app.Window.Close();
    }

    private static void WindowsFailuresHaveSpecificReasons(Action<bool, string> check)
    {
        check(RecoveryRow.Failure(new System.ServiceProcess.TimeoutException("service start timed out")) == RecoveryReason.Busy,
            "service timeouts use the busy guidance");
        check(RecoveryRow.Failure(new System.Runtime.InteropServices.COMException("access", unchecked((int)0x80070005))) == RecoveryReason.AccessDenied,
            "Windows permission HRESULTs use the access guidance");
        var service = Make(RecoveryRow.IdFor("service", "SysMain", 0, 0), "Windows service", RecoveryState.Skipped, RecoveryReason.AccessDenied);
        check(service.ReasonText(false).Contains("wasn't open as Administrator") && !service.ReasonText(false).Contains("Windows blocked")
            && service.HelpText(false).Contains("open the app as Administrator before your next boost"),
            "a service skipped without Administrator says so instead of blaming Windows");
        check(!service.ReasonText(true).Contains("wasn't open as Administrator") && service.HelpText(true) == null,
            "once the app runs as Administrator, a skipped service isn't blamed on missing Administrator");
        var setting = Make(SettingId, "Windows preference", RecoveryState.Skipped, RecoveryReason.AccessDenied);
        check(setting.ReasonText(false) == "Windows blocked this during the boost. Nothing needed changing back.",
            "other changes Windows blocked during the boost keep their wording");
    }

    private static void TrayTextFitsNotifyIcon(Action<bool, string> check)
    {
        var texts = new[] { 0, 1, 3, 99, Int32.MaxValue }.SelectMany(count => new[] {
            RecoveryCopy.TrayTooltip(count, false, false, false, false, false),
            RecoveryCopy.TrayTooltip(count, true, true, true, true, true),
            RecoveryCopy.TrayTooltip(count, true, true, true, true, true, readError: true) }).ToArray();
        check(texts.All(text => text.Length <= 63) && texts.Any(text => text.EndsWith("1 change not restored", StringComparison.Ordinal))
            && texts.Any(text => text == "LAWMURF Tweaks — restoring…"), "every tooltip fits NotifyIcon's production limit, even at the largest count");
        check(RecoveryCopy.TrayTooltip(3, true, true, true, true, true, readError: true) == "LAWMURF Tweaks — can't read recovery record",
            "the read-error tooltip replaces stale restoring text");
        // Assign every tooltip to a real (never shown) NotifyIcon so the runtime's own limit is what is tested.
        using (var tray = new System.Windows.Forms.NotifyIcon())
        {
            bool accepted = true;
            foreach (var text in texts)
            {
                try { tray.Text = text; accepted &= tray.Text == text; }
                catch (ArgumentOutOfRangeException) { accepted = false; }
            }
            bool overLimitRejected = false;
            try { tray.Text = new string('x', 64); }
            catch (ArgumentOutOfRangeException) { overLimitRejected = true; }
            check(accepted && overLimitRejected, "a real NotifyIcon accepts every tooltip and rejects 64 characters on this runtime");
        }
    }

    private static RecoverySummary DeniedSingle(Storage store, out GameProfileSession session, out FakeRegistry registry, out RecoveryRow denied)
    {
        registry = new FakeRegistry();
        var boost = Service(store, registry);
        session = new GameProfileSession(boost);
        session.StartManual(Options(ActiveSetting), new int[0], () => { }, "Fixture game");
        registry.Failures["AutoGameModeEnabled"] = new UnauthorizedAccessException("fixture denied");
        session.Restore();
        var summary = boost.RecoverySnapshot();
        denied = summary.Rows.Single();
        return summary;
    }

    private static void StopTrackingUnblocksBoost(Action<bool, string> check, Storage store)
    {
        GameProfileSession session; FakeRegistry registry; RecoveryRow denied;
        DeniedSingle(store, out session, out registry, out denied);
        check(session.RestorePending && denied.State == RecoveryState.RetryAvailable && denied.Reason == RecoveryReason.AccessDenied
            && denied.CanStopTracking(true) && !denied.CanStopTracking(false), "an Administrator-denied row offers Stop tracking only as Administrator");
        var blocked = session.StartManual(Options(ActiveSetting), new int[0], () => { }, "Blocked game");
        check(!blocked.Started && blocked.RestorePending, "a new boost is blocked while the denied change is still tracked");
        int calls = registry.Calls.Count;
        var before = registry.Read("", "AutoGameModeEnabled");
        check(session.StopTracking(denied.Id), "Stop tracking accepts the Administrator-denied row");
        var after = registry.Read("", "AutoGameModeEnabled");
        check(registry.Calls.Count == calls && before.Exists && after.Exists && after.Data == before.Data,
            "Stop tracking makes no Windows change and leaves the setting as it is now");
        check(!session.RestorePending && !store.Exists(Journal), "Stop tracking removes the last record and clears the restore block");
        var saved = Service(store, registry).ReadLastRecovery();
        var row = saved.Rows.Single();
        check(row.Untracked && !row.NeedsRestore && row.ReasonText(true) == "No longer tracked. It stays as it is now."
            && row.HelpText(true) == "You can change it yourself in Windows Settings." && !row.ChangeText().Contains("Back to:"),
            "the saved row reads as no longer tracked and never claims it was put back");
        check(File.ReadAllText(store.FilePath("activity.log")).Contains("Stopped tracking \"" + denied.Name + "\""), "Stop tracking is written to Activity");
        check(!session.StopTracking(denied.Id), "Stop tracking a row twice does nothing");
        var started = session.StartManual(Options(OtherSetting), new int[0], () => { }, "Next game");
        check(started.Started && !started.RestorePending, "new boosts start after Stop tracking");
        session.Restore();
    }

    private static void StopTrackingLeavesOtherRowsPending(Action<bool, string> check, Storage store)
    {
        var registry = new FakeRegistry();
        var boost = Service(store, registry);
        var session = new GameProfileSession(boost);
        session.StartManual(Options(ActiveSetting, OtherSetting), new int[0], () => { }, "Fixture game");
        registry.Failures["AutoGameModeEnabled"] = new UnauthorizedAccessException("fixture denied");
        registry.Failures["HistoricalCaptureEnabled"] = new TimeoutException("fixture busy");
        session.Restore();
        var rows = boost.RecoverySnapshot().Rows;
        var denied = rows.Single(row => row.Reason == RecoveryReason.AccessDenied);
        var busy = rows.Single(row => row.Reason == RecoveryReason.Busy);
        check(!busy.CanStopTracking(true) && !session.StopTracking(busy.Id) && boost.Journal.Tweaks.Count == 2,
            "a busy row cannot be untracked and nothing is removed");
        int calls = registry.Calls.Count;
        check(session.StopTracking(denied.Id), "the denied row is untracked beside a busy row");
        var snapshot = boost.RecoverySnapshot();
        var stillBusy = snapshot.Rows.Single(row => row.Id == busy.Id);
        check(registry.Calls.Count == calls && boost.Journal.Tweaks.Single().Argument == OtherSetting && store.Exists(Journal),
            "the other pending record stays in the recovery journal untouched");
        check(stillBusy.State == RecoveryState.RetryAvailable && stillBusy.Reason == RecoveryReason.Busy && session.RestorePending
            && snapshot.Rows.Single(row => row.Id == denied.Id).Untracked, "the busy row is still pending and new boosts stay blocked");
        int left = snapshot.Rows.Count(row => row.NeedsRestore);
        check(left == 1 && RecoveryCopy.TrayTooltip(left, false, false, true, false, true).EndsWith("1 change not restored"),
            "the summary and tray count drop to the one remaining change");
        var saved = boost.ReadLastRecovery();
        check(saved.Rows.Count(row => row.NeedsRestore) == 1 && saved.Rows.Single(row => row.Id == denied.Id).Untracked,
            "the saved summary matches the service after Stop tracking");
        registry.Failures.Clear();
        check(!session.Restore().RestorePending && !store.Exists(Journal), "the remaining row still restores normally afterwards");
    }

    private static void StopTrackingLoadsVersion200Journal(Action<bool, string> check, Storage store)
    {
        // Literal 2.0.0 shape, written before Stop tracking or the NoLongerTracked reason existed.
        const string journal = @"{""Generation"":""0123456789abcdef0123456789abcdef"",""OriginalPowerScheme"":null,""AppliedPowerScheme"":null,""Processes"":[],""StartedUtc"":""\/Date(1793894400000)\/"",""Tweaks"":[{""Key"":""windows-setting"",""Argument"":""windows-game-mode"",""Original"":""{\""Exists\"":false,\""Kind\"":0,\""Data\"":null}"",""Applied"":""{\""Exists\"":true,\""Kind\"":4,\""Data\"":\""1\""}"",""Existed"":false,""ValueKind"":0,""Pid"":0,""StartTicks"":0,""WindowHandle"":0,""ApplyCompleted"":true,""NoChange"":false,""Details"":null}],""Options"":{""HighPerformance"":false,""WindowsSettings"":[""windows-game-mode""]}}";
        File.WriteAllText(store.FilePath(Journal), journal);
        var registry = new FakeRegistry();
        registry.Write("", "AutoGameModeEnabled", WindowsRegistryValue.From(1));
        registry.Failures["AutoGameModeEnabled"] = new UnauthorizedAccessException("fixture denied");
        var boost = Service(store, registry);
        boost.Recover("0123456789abcdef0123456789abcdef");
        var row = boost.RecoverySnapshot().Rows.Single();
        check(boost.Active && row.State == RecoveryState.RetryAvailable && row.Reason == RecoveryReason.AccessDenied && File.ReadAllText(store.FilePath(Journal)) == journal,
            "a 2.0.0 journal still loads and offers Stop tracking without being rewritten");
        int calls = registry.Calls.Count;
        check(boost.StopTracking(row.Id) && !boost.Active && !store.Exists(Journal) && registry.Calls.Count == calls
            && registry.Read("", "AutoGameModeEnabled").Exists, "Stop tracking clears a 2.0.0 record without changing Windows");
        var saved = Service(store, registry).ReadLastRecovery();
        check(saved.Rows.Single().Untracked && saved.Rows.Single().Id == row.Id, "the 2.0.0 row is saved as no longer tracked");
        var reread = new JavaScriptSerializer().Deserialize<RecoverySummary>(File.ReadAllText(store.FilePath(RecoverySummary.FileName)));
        check(reread.Rows.Single().Reason == RecoveryReason.NoLongerTracked && (int)RecoveryReason.NoLongerTracked == Enum.GetValues(typeof(RecoveryReason)).Length - 1,
            "the new reason is appended so older saved numbers keep their meaning");
    }

    private static void StopTrackingConfirmationAndCounts(Action<bool, string> check, Storage store, Storage singleStore, Storage mixedStore)
    {
        var now = DateTime.UtcNow;
        var summary = new RecoverySummary { Mode = "Ultimate", Game = "Example game", StartedUtc = now.AddHours(-1), EndedUtc = now };
        summary.Rows.Add(Make(SettingId, "Disable background replay recording", RecoveryState.RetryAvailable, RecoveryReason.AccessDenied, "On", "Off"));
        summary.Rows.Add(Make(ServiceId, "Pause automatic updates", RecoveryState.RetryAvailable, RecoveryReason.AccessDenied, "Running", "Paused"));
        summary.Rows.Add(Make("pointer", "Disable pointer acceleration", RecoveryState.RetryAvailable, RecoveryReason.Busy, "On", "Off"));
        summary.Rows.Add(Make("done", "Enable Windows Game Mode", RecoveryState.Restored, RecoveryReason.AlreadyOriginal, "Original setting"));
        var app = new HiddenApp(store);
        app.SetAdministratorPreview(true);
        app.SetSummary(summary);
        app.MarkRecoveryPending(true);
        app.Navigate("Recovery");
        var headline = app.Headline;
        var text = app.Text;
        var stops = app.Elements().OfType<Button>().Where(button => Equals(button.Tag, "recovery-stop-tracking")).ToList();
        check(stops.Count == 1 && AutomationProperties.GetName(stops[0]) == "Stop tracking Disable background replay recording" && app.Find("recovery-stop-dialog") == null,
            "only the settings row blocked as Administrator offers Stop tracking");
        var serviceRetry = app.Elements().OfType<Button>().Where(button => Equals(button.Tag, "recovery-retry")).Select(AutomationProperties.GetName).ToList();
        check(serviceRetry.Contains("Retry Pause automatic updates") && app.Text.Contains("Fix: Close anything that might be using it, then Retry.")
            && app.Text.Split('\n').Count(line => line.Contains("change it yourself in Windows Settings")) == 1,
            "a service blocked as Administrator keeps Retry and never suggests Windows Settings");
        stops[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var dialog = app.Find("recovery-stop-dialog");
        check(dialog != null && TextOf(dialog).Contains(StopTrackingConfirmText) && TextOf(dialog).Contains("Stop tracking Disable background replay recording?")
            && app.Find("recovery-stop-cancel") != null && app.Find("recovery-stop-confirm") != null,
            "Stop tracking asks first with the agreed wording, a Cancel and a confirm button");
        app.Render("recovery-stop-confirm");
        app.Find("recovery-stop-cancel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(app.Find("recovery-stop-dialog") == null && app.Headline == headline && app.Text == text && !store.Exists(Journal)
            && app.Attention() == 3, "Cancel closes the confirmation and changes nothing");
        stops = app.Elements().OfType<Button>().Where(button => Equals(button.Tag, "recovery-stop-tracking")).ToList();
        stops[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        app.Find("recovery-stop-confirm").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(app.Find("recovery-stop-dialog") == null && app.Attention() == 3 && app.Headline == headline,
            "the inspection-only preview never acts on confirm");
        app.SetAdministratorPreview(false);
        app.Navigate("Recovery");
        check(!app.Elements().OfType<Button>().Any(button => Equals(button.Tag, "recovery-stop-tracking")),
            "Stop tracking is hidden without Administrator, where Try again as Administrator is the next step");
        app.Window.Close();

        GameProfileSession session; FakeRegistry registry; RecoveryRow denied;
        DeniedSingle(singleStore, out session, out registry, out denied);
        session.StopTracking(denied.Id);
        var single = Service(singleStore, registry).ReadLastRecovery();
        app = new HiddenApp(store);
        app.SetAdministratorPreview(true);
        app.SetSummary(single);
        app.MarkRecoveryPending(false);
        app.Navigate("Recovery");
        check(app.Headline == "Nothing left to restore" && app.Text.Contains("No longer tracked") && app.Text.Contains("NOT TRACKED")
            && !app.Text.Contains("Your PC is back to normal") && app.Attention() == 0
            && ((Border)app.FindInWindow("recovery-badge")).Visibility == Visibility.Collapsed,
            "after Stop tracking the panel says nothing is left without claiming the setting was put back, and the badge clears");
        app.Render("recovery-stop-done");
        app.Window.Close();

        var mixedRegistry = new FakeRegistry();
        var boost = Service(mixedStore, mixedRegistry);
        var mixed = new GameProfileSession(boost);
        mixed.StartManual(Options(ActiveSetting, OtherSetting), new int[0], () => { }, "Fixture game");
        mixedRegistry.Failures["AutoGameModeEnabled"] = new UnauthorizedAccessException("fixture denied");
        mixedRegistry.Failures["HistoricalCaptureEnabled"] = new TimeoutException("fixture busy");
        mixed.Restore();
        mixed.StopTracking(boost.RecoverySnapshot().Rows.Single(row => row.Reason == RecoveryReason.AccessDenied).Id);
        app = new HiddenApp(store);
        app.SetAdministratorPreview(true);
        app.SetSummary(boost.ReadLastRecovery());
        app.MarkRecoveryPending(true);
        app.Navigate("Recovery");
        var badge = (Border)app.FindInWindow("recovery-badge");
        check(app.Attention() == 1 && badge.Visibility == Visibility.Visible && ((TextBlock)badge.Child).Text == "1"
            && app.Headline == "1 change still needs restoring" && app.Text.Contains("or no longer tracked."),
            "with another change still pending the badge, tray count and headline show one");
        app.Find("recovery-show-restored").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(app.Text.Contains("NOT TRACKED") && app.Text.Contains("No longer tracked"), "the folded Restored group lists the untracked row when opened");
        app.Window.Close();
    }

    private static void StopTrackingRefusedOutsideSettings(Action<bool, string> check, Storage store)
    {
        // Literal 2.0.0 shape with a game priority record, a legacy power plan and non-settings tweaks.
        const string generation = "fedcba9876543210fedcba9876543210";
        const string tweak = @"{{""Key"":""{0}"",""Argument"":{1},""Original"":""orig"",""Applied"":""applied"",""Existed"":false,""ValueKind"":0,""Pid"":{2},""StartTicks"":{3},""WindowHandle"":0,""ApplyCompleted"":true,""NoChange"":false,""Details"":null}}";
        string journal = @"{""Generation"":""" + generation + @""",""OriginalPowerScheme"":""11111111-1111-1111-1111-111111111111"",""AppliedPowerScheme"":""22222222-2222-2222-2222-222222222222"","
            + @"""Processes"":[{""Pid"":4321,""StartTicks"":99,""Name"":""Fixture.exe"",""Original"":32,""Applied"":32768}],""StartedUtc"":""\/Date(1793894400000)\/"",""Tweaks"":["
            + String.Join(",", new[]
            {
                String.Format(tweak, "service", @"""wuauserv""", 0, 0),
                String.Format(tweak, "suspend", @"""Helper.exe""", 777, 55),
                String.Format(tweak, "explorer", "null", 0, 0),
                String.Format(tweak, "power-session", @"""{}""", 0, 0)
            }) + @"],""Options"":{""HighPerformance"":true,""WindowsSettings"":[]}}";
        File.WriteAllText(store.FilePath(Journal), journal);
        var platform = new DeniedPlatform();
        var boost = new BoostService(store, new DeniedWindows(), platform, null, null, platform);
        boost.IsElevated = () => true;
        boost.Recover(generation);
        var rows = boost.RecoverySnapshot().Rows;
        check(boost.Active && rows.Count == 6 && rows.All(row => row.State == RecoveryState.RetryAvailable && row.Reason == RecoveryReason.AccessDenied)
            && boost.Journal.Processes.Count == 1 && boost.Journal.OriginalPowerScheme != null && boost.Journal.Tweaks.Count == 4,
            "a 2.0.0 journal with Processes and OriginalPowerScheme loads and every refused row stays tracked");
        string saved = File.ReadAllText(store.FilePath(Journal));
        foreach (string key in new[] { "game-priority", "service", "suspend", "explorer", "power-session" })
        {
            var row = rows.Single(r => RecoveryRow.KeyOf(r.Id) == key);
            check(!row.CanStopTracking(true) && row.Group(true) == RecoveryState.RetryAvailable
                && (row.HelpText(true) ?? "").IndexOf("Windows Settings", StringComparison.Ordinal) < 0,
                "an Administrator-denied " + key + " row is never offered Stop tracking or the Windows Settings help");
            check(boost.TryStopTracking(row.Id) == StopTrackingResult.NotAllowed && File.ReadAllText(store.FilePath(Journal)) == saved && boost.Active,
                "a direct Stop tracking call on the " + key + " row is refused and changes nothing");
        }
        int restores = platform.Restores;
        var power = rows.Single(r => RecoveryRow.KeyOf(r.Id) == "active-power-plan");
        check(power.CanStopTracking(true) && boost.StopTracking(power.Id) && boost.Journal.OriginalPowerScheme == null
            && boost.Journal.Processes.Count == 1 && boost.Journal.Tweaks.Count == 4 && platform.Restores == restores,
            "the power plan setting row can still be untracked without touching the other records");
    }

    private static void StopTrackingNeedsElevation(Action<bool, string> check, Storage store)
    {
        GameProfileSession session; FakeRegistry registry; RecoveryRow denied; BoostService boost;
        boost = DeniedBoost(store, out session, out registry, out denied);
        boost.IsElevated = () => false;
        string before = File.ReadAllText(store.FilePath(Journal));
        int calls = registry.Calls.Count;
        check(session.TryStopTracking(denied.Id) == StopTrackingResult.NotAdministrator && !session.StopTracking(denied.Id)
            && File.ReadAllText(store.FilePath(Journal)) == before && registry.Calls.Count == calls && session.RestorePending
            && boost.RecoverySnapshot().Rows.Single().Reason == RecoveryReason.AccessDenied,
            "a direct Stop tracking call without Administrator rights returns false and changes nothing");
        boost.IsElevated = null;
        check(boost.IsElevated != null, "clearing the elevation check falls back to the real Windows check");
        boost.IsElevated = () => true;
        check(session.StopTracking(denied.Id) && !session.RestorePending, "the same row can be untracked once elevated");
    }

    private static void StopTrackingRollsBackWhenJournalWriteFails(Action<bool, string> check, Storage store)
    {
        GameProfileSession session; FakeRegistry registry; RecoveryRow denied;
        var boost = DeniedBoost(store, out session, out registry, out denied);
        string before = File.ReadAllText(store.FilePath(Journal));
        bool failed = false;
        using (var held = new FileStream(store.FilePath(Journal + ".tmp"), FileMode.Create, FileAccess.Write, FileShare.None))
        {
            try { failed = !session.StopTracking(denied.Id); }
            catch (IOException) { failed = true; }
        }
        var row = boost.RecoverySnapshot().Rows.Single();
        check(failed && row.State == RecoveryState.RetryAvailable && row.Reason == RecoveryReason.AccessDenied && !row.Untracked
            && boost.Journal.Tweaks.Count == 1 && File.ReadAllText(store.FilePath(Journal)) == before && session.RestorePending,
            "a failed journal write during Stop tracking rolls back and keeps the change tracked");
        check(session.StopTracking(denied.Id) && !store.Exists(Journal), "Stop tracking works once the journal can be written");
    }

    private static void RecoveryGateBlocksConcurrentWriters(Action<bool, string> check, Storage store)
    {
        var registry = new FakeRegistry();
        var boost = Service(store, registry);
        boost.RecoveryGateWait = TimeSpan.FromMilliseconds(200);
        var session = new GameProfileSession(boost);
        session.StartManual(Options(ActiveSetting, OtherSetting), new int[0], () => { }, "Fixture game");
        registry.Failures["AutoGameModeEnabled"] = new UnauthorizedAccessException("fixture denied");
        registry.Failures["HistoricalCaptureEnabled"] = new TimeoutException("fixture busy");
        session.Restore();
        var denied = boost.RecoverySnapshot().Rows.Single(row => row.Reason == RecoveryReason.AccessDenied);
        registry.Failures.Remove("HistoricalCaptureEnabled");
        registry.Calls.Clear();
        byte[] before = File.ReadAllBytes(store.FilePath(Journal));
        var acquired = new System.Threading.ManualResetEvent(false);
        var release = new System.Threading.ManualResetEvent(false);
        // Another thread stands in for the watchdog or a second app; Win32 mutexes are re-entrant per thread.
        var holder = new System.Threading.Thread(() =>
        {
            using (var gate = new System.Threading.Mutex(false, boost.RecoveryGateName))
            { gate.WaitOne(); acquired.Set(); release.WaitOne(); gate.ReleaseMutex(); }
        });
        holder.Start();
        acquired.WaitOne();
        try
        {
            RecoveryBlock blocker;
            var messages = boost.RestoreChanges(null, (id, done) => { }, out blocker);
            check(messages.SequenceEqual(new[] { BoostService.RecoveryBusyMessage }) && registry.Calls.Count == 0
                && File.ReadAllBytes(store.FilePath(Journal)).SequenceEqual(before),
                "Restore waits briefly for another recovery, then writes nothing and says it is already running");
            check(session.TryStopTracking(denied.Id) == StopTrackingResult.RecoveryBusy && File.ReadAllBytes(store.FilePath(Journal)).SequenceEqual(before)
                && boost.Journal.Tweaks.Count == 2, "Stop tracking does not write while another recovery holds the gate");
            check(blocker == RecoveryBlock.AnotherRestore && RecoveryCopy.Blocker(blocker) == BoostService.RecoveryBusyMessage, "Restore shows the already-running message");
        }
        finally { release.Set(); holder.Join(); }
        check(File.ReadAllText(store.FilePath("activity.log")).Contains("waited for another recovery"), "the skipped runs are written to Activity");
        check(session.TryStopTracking(denied.Id) == StopTrackingResult.Stopped, "Stop tracking runs once the gate is free");
        boost.RestoreChanges(null, (id, done) => { });
        check(!boost.Active && !store.Exists(Journal) && registry.Calls.SequenceEqual(new[] { "HistoricalCaptureEnabled" }),
            "Restore runs once the gate is free");
    }

    private static void ServiceRestoreTreatsPendingAsBusy(Action<bool, string> check)
    {
        var change = new TweakChange { Key = "service", Argument = "fixture-service" };
        var settles = new FakeService(System.ServiceProcess.ServiceControllerStatus.StartPending, System.ServiceProcess.ServiceControllerStatus.Running);
        check(WindowsTweaks.RestoreService(settles, change) == null && change.WasAlreadyOriginal && settles.Starts == 0,
            "a service that finishes starting is treated as already back to normal");
        foreach (var stuck in new[] { System.ServiceProcess.ServiceControllerStatus.StartPending, System.ServiceProcess.ServiceControllerStatus.Paused })
        {
            var service = new FakeService(stuck, null);
            Exception error = null;
            try { WindowsTweaks.RestoreService(service, new TweakChange { Key = "service", Argument = "fixture-service" }); }
            catch (Exception caught) { error = caught; }
            check(error != null && RecoveryRow.Failure(error) == RecoveryReason.Busy && service.Starts == 0,
                "a service left " + stuck + " is Busy with Retry, and nothing is started");
        }
        var stopped = new FakeService(System.ServiceProcess.ServiceControllerStatus.Stopped, System.ServiceProcess.ServiceControllerStatus.Running);
        var restart = new TweakChange { Key = "service", Argument = "fixture-service" };
        check(WindowsTweaks.RestoreService(stopped, restart) == null && stopped.Starts == 1 && !restart.WasAlreadyOriginal,
            "a stopped service is started again");
        var slow = new FakeService(System.ServiceProcess.ServiceControllerStatus.Stopped, null);
        check(WindowsTweaks.RestoreService(slow, new TweakChange { Key = "service", Argument = "fixture-service" }) == null && slow.Starts == 1 && slow.Status == System.ServiceProcess.ServiceControllerStatus.StartPending,
            "a stopped service that is still starting after our start request counts as restored");
    }

    private static void FinishedWordingMatchesOutcome(Action<bool, string> check)
    {
        var now = new DateTime(2026, 12, 9, 15, 0, 0, DateTimeKind.Local);
        var manual = new RecoverySummary { StartedUtc = now.AddMinutes(-5).ToUniversalTime(), EndedUtc = now.AddMinutes(-4).ToUniversalTime() };
        manual.Rows.Add(Make("plan", "Gaming power plan", RecoveryState.Skipped, RecoveryReason.NoChange));
        string manualLine = manual.DescribeSession(now);
        check(manualLine.StartsWith("Last boost: Manual · today ", StringComparison.Ordinal) && !manualLine.Contains("Manual · Manual"),
            "a manual boost without a game names Manual once");
        manual.Mode = "Performance"; manual.Game = "Fortnite";
        check(manual.DescribeSession(now).StartsWith("Last boost: Performance mode · Fortnite · today ", StringComparison.Ordinal),
            "an automatic boost names its mode and game");
        var summary = new RecoverySummary();
        summary.Rows.Add(Make("restore", "Restored", RecoveryState.Restored, RecoveryReason.Unknown));
        check(RecoveryCopy.Finished(summary)[0] == "1 restored. Nothing left to restore.", "completed recovery counts restored rows");
        summary.Rows.AddRange(Enumerable.Range(0, 6).Select(i => Make("skip" + i, "Skipped", RecoveryState.Skipped, RecoveryReason.NoChange)));
        summary.Rows.Add(Make("changed", "Current priority kept", RecoveryState.Skipped, RecoveryReason.Changed));
        var notice = RecoveryCopy.Finished(summary);
        check(notice[0] == "1 restored, 7 skipped. A setting changed during the boost was kept." && notice[2] == notice[0],
            "status and notification use session counts and mention the setting changed during boost");
        summary.Rows.Add(Make("untracked", "Stopped tracking", RecoveryState.Restored, RecoveryReason.NoLongerTracked));
        check(RecoveryCopy.Finished(summary)[0].StartsWith("1 restored, 7 skipped, 1 no longer tracked."),
            "completed recovery counts untracked rows separately");
    }

    private static BoostService DeniedBoost(Storage store, out GameProfileSession session, out FakeRegistry registry, out RecoveryRow denied)
    {
        registry = new FakeRegistry();
        var boost = Service(store, registry);
        session = new GameProfileSession(boost);
        session.StartManual(Options(ActiveSetting), new int[0], () => { }, "Fixture game");
        registry.Failures["AutoGameModeEnabled"] = new UnauthorizedAccessException("fixture denied");
        session.Restore();
        denied = boost.RecoverySnapshot().Rows.Single();
        return boost;
    }

    private static RecoverySummary MixedSummary()
    {
        var now = DateTime.UtcNow;
        var summary = new RecoverySummary { Mode = "Ultimate", Game = "Example game", StartedUtc = now.AddHours(-1), EndedUtc = now };
        summary.Rows.Add(Make(SettingId, "Disable background replay recording", RecoveryState.RetryAvailable, RecoveryReason.AccessDenied, "On", "Off"));
        summary.Rows.Add(Make("pointer", "Disable pointer acceleration", RecoveryState.RetryAvailable, RecoveryReason.Busy, "On", "Off"));
        summary.Rows.Add(Make("memory", "Lower background memory priority", RecoveryState.PendingRestore, RecoveryReason.Interrupted, "Normal", "Low", "Spotify"));
        summary.Rows.Add(Make("sticky", "Block Sticky Keys shortcut", RecoveryState.Skipped, RecoveryReason.Changed, "On"));
        summary.Rows.Add(Make("discord", "Lower background CPU priority", RecoveryState.Skipped, RecoveryReason.TargetGone, "Normal", null, "Discord"));
        string[] names = { "Gaming power plan", "Enable Windows Game Mode", "Prioritise game CPU", "Prevent game efficiency throttling",
            "Honour game timer requests", "Lower background CPU priority", "Background app EcoQoS", "Block Toggle Keys shortcut", "Block Filter Keys shortcut" };
        for (int i = 0; i < names.Length; i++)
            summary.Rows.Add(Make("done-" + i, names[i], RecoveryState.Restored, RecoveryReason.AlreadyOriginal, i == 0 ? "Balanced" : "Original setting"));
        return summary;
    }
    private static RecoveryRow Make(string id, string name, RecoveryState state, RecoveryReason reason, string before = null, string applied = null, string target = null)
    { return new RecoveryRow { Id = id, Name = name, State = state, Reason = reason, Before = before, Applied = applied, Target = target }; }
    private static RecoverySummary WithRows(RecoverySummary basis, IEnumerable<RecoveryRow> rows)
    { return new RecoverySummary { StartedUtc = basis.StartedUtc, EndedUtc = basis.EndedUtc, Mode = basis.Mode, Game = basis.Game, Rows = rows.ToList() }; }

    private sealed class HiddenApp
    {
        private readonly string directory;
        private readonly object controller;
        private readonly Type type;
        public Window Window { get; private set; }
        private FrameworkElement Host { get { return (FrameworkElement)Window.FindName("PageHost"); } }
        public string Text { get { return TextOf(Host); } }
        public string Headline { get { return ((TextBlock)Find("recovery-headline")).Text; } }
        public HiddenApp(Storage store)
        {
            directory = store.DirectoryPath;
            var assembly = Assembly.LoadFrom(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "dist", "LawmurfTweaks.exe")));
            type = assembly.GetType("LawmurfTweaks.AppWindow");
            var storage = Activator.CreateInstance(assembly.GetType("LawmurfTweaks.Storage"), new object[] { directory });
            controller = Activator.CreateInstance(type, new object[] { storage, true });
            Window = (Window)type.GetProperty("Window").GetValue(controller, null);
        }
        private void Set(string field, object value) { type.GetField(field, Private).SetValue(controller, value); }
        private object Get(string field) { return type.GetField(field, Private).GetValue(controller); }
        private object ConvertSummary(RecoverySummary value)
        {
            if (value == null) return null;
            var serializer = new JavaScriptSerializer();
            return serializer.Deserialize(serializer.Serialize(value), type.Assembly.GetType("LawmurfTweaks.RecoverySummary"));
        }
        public void SetSummary(RecoverySummary value) { Set("lastRecovery", ConvertSummary(value)); }
        public void SetJournalReadError(Exception error)
        { type.GetMethod("SetRecoveryError", Private).Invoke(controller, new object[] { error, Journal, false }); }
        public void MarkBoostActive()
        {
            var boost = Get("boost");
            var journal = Activator.CreateInstance(type.Assembly.GetType("LawmurfTweaks.BoostJournal"));
            boost.GetType().GetProperty("Journal").GetSetMethod(true).Invoke(boost, new[] { journal });
        }
        public void MarkRecoveryPending(bool value)
        {
            object sessions = Get("sessions");
            sessions.GetType().GetProperty("RestorePending").GetSetMethod(true).Invoke(sessions, new object[] { value });
        }
        public void SetStatus(string message) { type.GetMethod("SetStatus", Private).Invoke(controller, new object[] { message }); }
        public void Navigate(string page) { type.GetMethod("Navigate", Private).Invoke(controller, new object[] { page }); }
        public void RefreshGameDetectionView(bool changed)
        { type.GetMethod("RefreshGameDetectionView", Private).Invoke(controller, new object[] { changed }); }
        public FrameworkElement BuildPanel(RecoverySummary value, bool admin)
        {
            var panel = (FrameworkElement)type.GetMethod("BuildRecoveryPanel", Private).Invoke(controller, new[] { ConvertSummary(value), (object)admin });
            var preview = new Border { Padding = new Thickness(14), Background = Brushes.Black, Child = panel };
            preview.Resources.MergedDictionaries.Add(Window.Resources);
            TextBlock.SetFontFamily(preview, new FontFamily("Segoe UI"));
            return preview;
        }
        public void BeginRenderRun(RecoverySummary summary, int count, int done, string id)
        {
            var runType = type.GetNestedType("RecoveryRun", BindingFlags.NonPublic);
            var run = Activator.CreateInstance(runType, true);
            runType.GetField("Summary").SetValue(run, ConvertSummary(summary)); runType.GetField("Total").SetValue(run, count);
            runType.GetField("Done").SetValue(run, done); runType.GetField("Current").SetValue(run, id);
            Set("recoveryRun", run);
        }
        public void AdvanceRenderRun(int done, string current, string previous)
        {
            var run = Get("recoveryRun");
            run.GetType().GetField("Current").SetValue(run, current);
            run.GetType().GetField("Done").SetValue(run, done);
            type.GetMethod("UpdateRecoveryRunVisuals", Private).Invoke(controller, new object[] { previous });
        }
        public void ClearRun() { Set("recoveryRun", null); }
        public void SetAdministratorPreview(bool? value) { Set("administratorPreview", value); }
        public object Data { get { return Get("data"); } }
        public void SetGpuChoicePreview(bool? value) { Set("gpuChoicePreview", value); }
        public string AddGame(string name, string executable)
        {
            var game = Activator.CreateInstance(type.Assembly.GetType("LawmurfTweaks.Game"));
            string id = Guid.NewGuid().ToString("N");
            game.GetType().GetProperty("Id").SetValue(game, id, null); game.GetType().GetProperty("Name").SetValue(game, name, null); game.GetType().GetProperty("Executable").SetValue(game, executable, null);
            ((System.Collections.IList)Data.GetType().GetProperty("Games").GetValue(Data, null)).Add(game);
            return id;
        }
        public Window OpenGamesDialog()
        {
            var dialog = Get("gamesDialog") as Window ?? new Window();
            Set("gamesDialog", dialog);
            type.GetMethod("RefreshGamesDialog", Private).Invoke(controller, null);
            return dialog;
        }
        public static FrameworkElement FindIn(DependencyObject root, string tag) { return Logical(root).OfType<FrameworkElement>().FirstOrDefault(e => Equals(e.Tag, tag)); }
        public int Attention() { return (int)type.GetMethod("RecoveryAttention", Private).Invoke(controller, null); }
        public Button RecoveryNavButton() { return ((Dictionary<string, Button>)Get("nav"))["Recovery"]; }
        public IEnumerable<FrameworkElement> Elements() { return Logical(Host).OfType<FrameworkElement>(); }
        public FrameworkElement Find(string tag) { return Elements().FirstOrDefault(e => Equals(e.Tag, tag)); }
        public FrameworkElement FindInWindow(string tag) { return Logical(Window).OfType<FrameworkElement>().FirstOrDefault(e => Equals(e.Tag, tag)); }
        public void Render(string name)
        {
            var content = (FrameworkElement)Window.Content;
            RecoveryPanelChecks.Render(content, Path.Combine(directory, name + "-1080.png"), 1080, 740);
            RecoveryPanelChecks.Render(content, Path.Combine(directory, name + "-1160.png"), 1160, 900);
        }
    }

    private static IEnumerable<DependencyObject> Logical(DependencyObject root)
    {
        yield return root;
        foreach (var item in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var child in Logical(item)) yield return child;
    }
    private static string TextOf(DependencyObject element)
    { return String.Join("\n", Logical(element).OfType<TextBlock>().Where(text => IsShown(text, element)).Select(text => new System.Windows.Documents.TextRange(text.ContentStart, text.ContentEnd).Text)); }
    private static bool IsShown(DependencyObject element, DependencyObject stop)
    {
        for (var next = element; next != null && next != stop; next = LogicalTreeHelper.GetParent(next))
        {
            var ui = next as UIElement;
            if (ui != null && ui.Visibility != Visibility.Visible) return false;
        }
        return true;
    }
    private static bool Fits(FrameworkElement child, FrameworkElement root)
    {
        var bounds = child.TransformToAncestor(root).TransformBounds(new Rect(new Point(0, 0), child.RenderSize));
        return bounds.Left >= -1 && bounds.Right <= root.ActualWidth + 1;
    }
    private static void Render(FrameworkElement frame, string path, int width, int height)
    {
        for (int pass = 0; pass < 3; pass++)
        {
            frame.Measure(new Size(width, height));
            frame.Arrange(new Rect(0, 0, width, height));
            frame.UpdateLayout();
        }
        var bmp = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(frame);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
        using (var stream = File.Create(path)) png.Save(stream);
    }

    private sealed class FakeRegistry : IWindowsSettingsRegistry
    {
        private readonly Dictionary<string, WindowsRegistryValue> values = new Dictionary<string, WindowsRegistryValue>();
        public readonly Dictionary<string, Exception> Failures = new Dictionary<string, Exception>();
        public readonly List<string> Calls = new List<string>();
        public WindowsRegistryValue Read(string path, string name)
        { WindowsRegistryValue value; return values.TryGetValue(name, out value) ? value : new WindowsRegistryValue(); }
        public void Write(string path, string name, WindowsRegistryValue value) { values[name] = value; }
        public void Delete(string path, string name)
        {
            Calls.Add(name);
            Exception failure;
            if (Failures.TryGetValue(name, out failure)) throw failure;
            values.Remove(name);
        }
    }
    private sealed class DeniedWindows : IBoostSystem
    {
        public string GetPowerScheme() { throw new UnauthorizedAccessException("fixture power denied"); }
        public void SetPowerScheme(string scheme) { throw new InvalidOperationException("no power change expected"); }
        public PriorityChange Inspect(int pid, int value) { throw new InvalidOperationException(); }
        public bool IsSameProcess(PriorityChange change) { throw new UnauthorizedAccessException("fixture process denied"); }
        public int GetPriority(int pid) { throw new InvalidOperationException(); }
        public void SetPriority(int pid, int value) { throw new InvalidOperationException("no priority change expected"); }
    }
    private sealed class DeniedPlatform : ITweakPlatform
    {
        public int Restores;
        public TweakChange Prepare(string key, int pid, string argument) { throw new InvalidOperationException("no boost expected"); }
        public void Apply(TweakChange change) { throw new InvalidOperationException("no boost expected"); }
        public void Restore(TweakChange change) { Restores++; throw new UnauthorizedAccessException("fixture restore denied"); }
    }
    private sealed class FakeService : IServiceControl
    {
        private System.ServiceProcess.ServiceControllerStatus status;
        private readonly System.ServiceProcess.ServiceControllerStatus? settlesTo;
        public int Starts;
        public FakeService(System.ServiceProcess.ServiceControllerStatus initial, System.ServiceProcess.ServiceControllerStatus? settles) { status = initial; settlesTo = settles; }
        public System.ServiceProcess.ServiceControllerStatus Status { get { return status; } }
        public void WaitForStatus(System.ServiceProcess.ServiceControllerStatus wanted, TimeSpan timeout)
        {
            if (status == wanted) return;
            if (settlesTo == wanted) { status = wanted; return; }
            throw new System.ServiceProcess.TimeoutException("fixture still pending");
        }
        public void Start() { Starts++; status = System.ServiceProcess.ServiceControllerStatus.StartPending; }
    }
    private sealed class UnusedWindows : IBoostSystem
    {
        public string GetPowerScheme() { throw new InvalidOperationException(); }
        public void SetPowerScheme(string scheme) { throw new InvalidOperationException(); }
        public PriorityChange Inspect(int pid, int value) { throw new InvalidOperationException(); }
        public bool IsSameProcess(PriorityChange change) { throw new InvalidOperationException(); }
        public int GetPriority(int pid) { throw new InvalidOperationException(); }
        public void SetPriority(int pid, int value) { throw new InvalidOperationException(); }
    }
}