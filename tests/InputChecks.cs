using System;
using System.Collections.Generic;
using System.Linq;
using LawmurfTweaks;

public static class InputChecks
{
    public static void Run(Action<bool, string> Check, Func<string, Storage> Store)
    {
        ShortcutRules(Check); MouseRules(Check); FocusRouting(Check, Store);
    }

    private static void ShortcutRules(Action<bool, string> Check)
    {
        var sticky = new uint[] { 8, 0x800000FEu };
        var original = (uint[])sticky.Clone();
        var guarded = InputTweakRules.AccessibilityShortcutValues(sticky);
        Check(guarded != null && guarded[1] == 0x800000F2u && guarded[0] == 8, "shortcut guard removes activation/prompt flags while preserving feedback and unknown flags");
        Check(sticky.SequenceEqual(original) && !Object.ReferenceEquals(sticky, guarded), "shortcut planning does not mutate the captured accessibility baseline");
        guarded[1] = 0;
        Check(sticky.SequenceEqual(original), "editing a planned shortcut state cannot alter the original snapshot");
        foreach (uint flag in new uint[] { 4, 8, 12 })
        {
            var state = new uint[] { 8, flag };
            Check(InputTweakRules.AccessibilityShortcutValues(state).SequenceEqual(new uint[] { 8, 0 }), "shortcut guard handles each activation/prompt combination: " + flag);
        }
        var filter = new uint[] { 24, 0x4000006Cu, 731, 112, 991, 305 };
        guarded = InputTweakRules.AccessibilityShortcutValues(filter);
        Check(guarded.SequenceEqual(new uint[] { 24, 0x40000060u, 731, 112, 991, 305 }) && filter[1] == 0x4000006Cu, "Filter Keys guard preserves all four timing values and unrelated flags");
        foreach (uint[] state in new[] { new uint[] { 8, 13 }, new uint[] { 8, 0x800000FFu }, new uint[] { 24, 13, 10, 20, 30, 40 } })
            Check(InputTweakRules.AccessibilityShortcutValues(state) == null, "an already enabled accessibility feature is preserved without a scheduled change");
        foreach (uint flags in new uint[] { 0, 2, 0x800000F0u })
            Check(InputTweakRules.AccessibilityShortcutValues(new uint[] { 8, flags }) == null, "an already guarded shortcut needs no change: " + flags);
        Check(Throws<ArgumentNullException>(() => InputTweakRules.AccessibilityShortcutValues(null)), "missing accessibility snapshots are rejected");
        foreach (uint[] state in new[] { new uint[0], new uint[] { 8 }, new uint[] { 24, 12 }, new uint[] { 8, 12, 1 }, new uint[] { 8, 12, 1, 2, 3, 4 } })
            Check(Throws<ArgumentException>(() => InputTweakRules.AccessibilityShortcutValues(state)), "malformed native accessibility structures are rejected before planning");
    }

    private static void MouseRules(Action<bool, string> Check)
    {
        foreach (int acceleration in new[] { 1, 2 })
        {
            var mouse = new[] { 6, 10, acceleration }; var original = (int[])mouse.Clone();
            var planned = InputTweakRules.MouseAccelerationValues(mouse);
            Check(planned.SequenceEqual(new[] { 6, 10, 0 }) && mouse.SequenceEqual(original), "pointer acceleration planning preserves both thresholds and its captured original: mode " + acceleration);
            Check(!Object.ReferenceEquals(planned, mouse), "pointer acceleration returns an independent planned state: mode " + acceleration);
        }
        Check(InputTweakRules.MouseAccelerationValues(new[] { 3, 17, 0 }) == null, "already disabled pointer acceleration schedules no native change");
        Check(Throws<ArgumentNullException>(() => InputTweakRules.MouseAccelerationValues(null)), "missing mouse snapshots are rejected");
        foreach (int[] state in new[] { new int[0], new int[2], new int[4] })
            Check(Throws<ArgumentException>(() => InputTweakRules.MouseAccelerationValues(state)), "invalid mouse snapshot lengths are rejected");
    }

    private static void FocusRouting(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var platform = new FocusTweaks(); var service = new BoostService(Store("input-focus-routing"), new UnusedSystem(), platform);
        var session = new GameProfileSession(service);
        session.SetGameForeground(false);
        Check(platform.Focus.Count == 0, "foreground notifications do nothing without an active boost session");
        var prefs = new Preferences { HighPerformance = false, DisableStickyKeys = true, DisableFilterShortcut = true, DisableToggleShortcut = true, DisableMouseAcceleration = true };
        prefs.Services.Add("DiagTrack");
        session.StartManual(prefs, new int[0], () => { });
        Check(platform.Applied.SequenceEqual(new[] { "service", "sticky", "filter", "toggle", "mouse-acceleration" }), "input selections reach the recorded tweak pipeline after unrelated service work");
        session.SetGameForeground(false);
        Check(platform.Focus.SequenceEqual(new[] { "sticky:False", "filter:False", "toggle:False", "mouse-acceleration:False" }), "focus loss routes all selected input tweaks and excludes service records");
        platform.Focus.Clear(); session.SetGameForeground(true);
        Check(platform.Focus.SequenceEqual(new[] { "sticky:True", "filter:True", "toggle:True", "mouse-acceleration:True" }), "returning to a game routes reapplication for each recorded input tweak");
        platform.Focus.Clear(); platform.FailFocus = "filter"; session.SetGameForeground(false);
        Check(platform.Focus.SequenceEqual(new[] { "sticky:False", "filter:False", "toggle:False", "mouse-acceleration:False" }) && service.Active, "one rejected focus update does not prevent remaining input guards from releasing");
        platform.FailFocus = null; session.Restore(); platform.Focus.Clear(); session.SetGameForeground(true);
        Check(!service.Active && platform.Focus.Count == 0, "restored sessions cannot reapply input tweaks on later foreground events");

        platform = new FocusTweaks(); service = new BoostService(Store("input-focus-pending-restore"), new UnusedSystem(), platform); session = new GameProfileSession(service);
        session.StartManual(prefs, new int[0], () => { });
        bool sampled = false; session.SetGameForeground(() => { sampled = true; return false; });
        Check(sampled && platform.Focus.All(f => f.EndsWith(":False", StringComparison.Ordinal)), "session foreground predicates are evaluated for the current guarded update");
        platform.FailRestore = true; session.Restore(); platform.Focus.Clear(); session.SetGameForeground(true);
        Check(session.RestorePending && platform.Focus.Count == 4 && platform.Focus.All(f => f.EndsWith(":False", StringComparison.Ordinal)), "a pending restore forces input release even when a queued update reports game focus");
        sampled = false; platform.Focus.Clear(); session.SetGameForeground(() => { sampled = true; return true; });
        Check(!sampled && platform.Focus.Count == 4 && platform.Focus.All(f => f.EndsWith(":False", StringComparison.Ordinal)), "pending recovery cannot re-enable input guards through a deferred foreground predicate");
        Check(Throws<ArgumentNullException>(() => session.SetGameForeground((Func<bool>)null)), "missing live foreground predicates are rejected");
        platform.FailRestore = false; session.Restore();

        platform = new FocusTweaks { Unchanged = "toggle" };
        service = new BoostService(Store("input-focus-no-op"), new UnusedSystem(), platform); session = new GameProfileSession(service);
        session.StartManual(prefs, new int[0], () => { }); session.SetGameForeground(false);
        Check(!service.Journal.Tweaks.Any(t => t.Key == "toggle") && !platform.Focus.Any(t => t.StartsWith("toggle:", StringComparison.Ordinal)), "an unchanged input setting has no recovery record and receives no focus writes");
        session.Restore();

        var plain = new PlainTweaks(); service = new BoostService(Store("input-focus-optional-platform"), new UnusedSystem(), plain);
        service.Start(prefs, new int[0], () => { }); service.SetGameForeground(false); service.SetGameForeground(true);
        Check(service.Active && plain.Applied == 5, "platforms without optional focus support retain ordinary boost behaviour"); service.Restore();
    }

    private static bool Throws<T>(Action action) where T : Exception
    { try { action(); return false; } catch (T) { return true; } }

    private sealed class FocusTweaks : ITweakPlatform, IGameInputTweaks
    {
        public readonly List<string> Focus = new List<string>(), Applied = new List<string>();
        public string FailFocus, Unchanged;
        public bool FailRestore;
        public TweakChange Prepare(string key, int pid, string argument)
        { return key == Unchanged ? null : new TweakChange { Key = key, Argument = argument, Original = "baseline", Applied = "selected" }; }
        public void Apply(TweakChange change) { Applied.Add(change.Key); }
        public void Restore(TweakChange change) { if (FailRestore) throw new InvalidOperationException("simulated pending input restore"); }
        public void SetFocus(TweakChange change, bool foreground)
        { Focus.Add(change.Key + ":" + foreground); if (change.Key == FailFocus) throw new InvalidOperationException("simulated input refusal"); }
    }
    private sealed class PlainTweaks : ITweakPlatform
    {
        public int Applied;
        public TweakChange Prepare(string key, int pid, string argument) { return new TweakChange { Key = key, Argument = argument }; }
        public void Apply(TweakChange change) { Applied++; }
        public void Restore(TweakChange change) { }
    }
    private sealed class UnusedSystem : IBoostSystem
    {
        public string GetPowerScheme() { throw new InvalidOperationException("Unexpected native-system request."); }
        public void SetPowerScheme(string scheme) { throw new InvalidOperationException("Unexpected native-system request."); }
        public PriorityChange Inspect(int pid, int target) { throw new InvalidOperationException("Unexpected process request."); }
        public bool IsSameProcess(PriorityChange change) { throw new InvalidOperationException("Unexpected process request."); }
        public int GetPriority(int pid) { throw new InvalidOperationException("Unexpected process request."); }
        public void SetPriority(int pid, int value) { throw new InvalidOperationException("Unexpected process request."); }
    }
}
