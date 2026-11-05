using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LawmurfTweaks;

public static class RamPopupChecks
{
    public static void Run(Action<bool, string> Check, string root)
    {
        var result = Measured(500, 100);
        var notice = BoostRamNotification.From(result, "Example game", "Performance");
        Check(result.BeforeMb == 500 && result.AfterMb == 100 && result.ReductionMb == 400,
            "RAM popup baseline, result and reduction share the same measured working-set totals");
        Check(notice.Metric == Mb(400) && notice.Detail.Contains(Mb(500).Replace(" MB", "") + " → " + Mb(100))
            && notice.Detail.Contains("1 app process measured") && notice.Title.Contains("Example game") && notice.Detail.Contains("Performance mode"),
            "the boost result prominently reports measured MB, before/after, app count, game and automatic mode");
        Check(notice.MetricCaption == "Observed app RAM reduction" && notice.Detail.Contains("Measured at boost start") && notice.Detail.Contains("Pages can reload"),
            "RAM popup describes an observed boost-start app measurement without claiming continuing system or FPS savings");

        result.Record(Change(100, 300)); result.Complete();
        Check(result.BeforeMb == 600 && result.AfterMb == 400 && result.ReductionMb == 200
            && BoostRamNotification.From(result).Metric == Mb(200),
            "concurrent growth in one app offsets another app's reduction in both the activity metric and popup");
        result.Record(Change(100, 500)); result.Complete();
        notice = BoostRamNotification.From(result);
        Check(result.BeforeMb == 700 && result.AfterMb == 900 && result.ReductionMb == 0
            && notice.Metric == Mb(0) && notice.MetricCaption == "No measurable RAM reduction",
            "a measured increase is shown honestly as no net RAM reduction rather than positive-only savings");

        var unchanged = BoostRamNotification.From(Measured(100, 100));
        Check(unchanged.Metric == Mb(0) && unchanged.MetricCaption == "No measurable RAM reduction",
            "valid zero reduction remains a measured zero rather than an unavailable result");
        var unavailable = new RamOptimizationResult { Requested = true };
        unavailable.Record(new TweakChange { ApplyCompleted = true, Original = "100", Applied = "Measurement unavailable" }); unavailable.Complete();
        notice = BoostRamNotification.From(unavailable);
        Check(notice.Metric == "Unavailable" && notice.MetricCaption == "RAM measurement unavailable" && !notice.Detail.Contains(Mb(0)),
            "a trim whose after value could not be read never displays a fabricated zero or saving");

        var off = new RamOptimizationResult(); off.Complete();
        notice = BoostRamNotification.From(off);
        Check(notice.Metric == "Not measured" && notice.MetricCaption == "RAM trimming is off" && notice.Detail.Contains("Clean background-app RAM"),
            "boost popups explain RAM trimming being off without reporting a memory saving");
        var skipped = new RamOptimizationResult { Requested = true, Automatic = true, Message = "RAM optimisation checked: below 80% physical memory use; app working sets kept." };
        notice = BoostRamNotification.From(skipped);
        Check(notice.Metric == "Not measured" && notice.MetricCaption == "RAM optimisation skipped" && notice.Detail.Contains("below 80%"),
            "a pressure-aware skip is distinguished from a measured zero and explains the threshold");
        var noApps = new RamOptimizationResult { Requested = true }; noApps.Complete();
        Check(BoostRamNotification.From(noApps).Detail.Contains("no eligible selected background apps"),
            "an empty eligible target set produces an explanatory result instead of a saving");

        var partial = Measured(500, 100);
        partial.Record(new TweakChange { ApplyCompleted = true, Original = "100", Applied = "Measurement unavailable" }); partial.SkippedProcesses = 2;
        notice = BoostRamNotification.From(partial);
        Check(notice.Metric == Mb(400) && notice.Detail.Contains("1 of 2 trimmed app processes measured") && notice.Detail.Contains("2 skipped"),
            "partial measurements and skipped apps are disclosed beside the observed reduction");
        foreach (string bad in new[] { "-1", "invalid", "9223372036854775808" })
        {
            var invalid = new RamOptimizationResult { Requested = true };
            invalid.Record(new TweakChange { ApplyCompleted = true, Original = bad, Applied = "0" });
            Check(invalid.MeasuredProcesses == 0 && invalid.WorkingSetReductionBytes == 0,
                "negative, malformed and out-of-range memory snapshots cannot create a measured saving: " + bad);
        }
        var maximum = new RamOptimizationResult { Requested = true };
        maximum.Record(new TweakChange { ApplyCompleted = true, Original = Int64.MaxValue.ToString(CultureInfo.InvariantCulture), Applied = "0" });
        maximum.Record(new TweakChange { ApplyCompleted = true, Original = "1", Applied = "0" });
        Check(maximum.MeasuredProcesses == 1 && maximum.MeasuredBeforeBytes == Int64.MaxValue && maximum.WorkingSetReductionBytes == Int64.MaxValue,
            "aggregate working-set overflow is rejected without wrapping totals or manufacturing a saving");
        RenderPopup(Check, root, BoostRamNotification.From(Measured(500, 100), "Example game", "Performance"), "boost-ram-popup.png");
        RenderPopup(Check, root, BoostRamNotification.From(partial, "Microsoft Flight Simulator 2024 — Long-haul flight / career session", "Ultimate performance"), "boost-ram-popup-long.png");
    }

    private static RamOptimizationResult Measured(long beforeMb, long afterMb)
    {
        var result = new RamOptimizationResult { Requested = true };
        result.Record(Change(beforeMb, afterMb)); result.Complete(); return result;
    }
    private static TweakChange Change(long beforeMb, long afterMb)
    { return new TweakChange { Key = "trim", ApplyCompleted = true, Original = (beforeMb * 1048576).ToString(CultureInfo.InvariantCulture), Applied = (afterMb * 1048576).ToString(CultureInfo.InvariantCulture) }; }
    private static string Mb(double value) { return value.ToString("0.00", CultureInfo.CurrentCulture) + " MB"; }
    private static void RenderPopup(Action<bool, string> Check, string root, BoostRamNotification notice, string name)
    {
        var assembly = Assembly.LoadFile(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "dist", "LawmurfTweaks.exe")));
        var model = new JavaScriptSerializer().Deserialize(new JavaScriptSerializer().Serialize(notice), assembly.GetType("LawmurfTweaks.BoostRamNotification"));
        var popup = (Window)assembly.GetType("LawmurfTweaks.OnScreenNotifications").GetMethod("CreateRam").Invoke(null, new[] { model });
        try
        {
            Check(!popup.ShowActivated && !popup.ShowInTaskbar && popup.Topmost && popup.WindowStyle == WindowStyle.None,
                "the upgraded RAM popup retains non-activating, tray-compatible window properties");
            var content = (FrameworkElement)popup.Content; content.Measure(new Size(420, Double.PositiveInfinity));
            content.Arrange(new Rect(0, 0, 420, content.DesiredSize.Height)); content.UpdateLayout();
            var metric = Descendants(content).OfType<TextBlock>().Single(t => Convert.ToString(t.Tag) == "ram-popup-metric");
            var caption = Descendants(content).OfType<TextBlock>().Single(t => Convert.ToString(t.Tag) == "ram-popup-caption");
            Check(metric.Text == notice.Metric && metric.FontSize >= 30 && caption.Text == notice.MetricCaption,
                "the production RAM popup renders its measured reduction as the prominent metric");
            Check(content.ActualHeight <= popup.MaxHeight && Descendants(content).OfType<TextBlock>().All(t => Fits(t, content)) && !popup.IsVisible,
                "the measured RAM popup fits its supported width and height without showing a live overlay in tests");
            int height = (int)Math.Ceiling(content.ActualHeight);
            var bitmap = new RenderTargetBitmap(420, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(content);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var output = File.Create(Path.Combine(root, name))) png.Save(output);
        }
        finally { popup.Close(); }
    }
    private static bool Fits(FrameworkElement child, FrameworkElement container)
    {
        Point end = child.TranslatePoint(new Point(child.ActualWidth, child.ActualHeight), container);
        return end.X <= container.ActualWidth + 1 && end.Y <= container.ActualHeight + 1;
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject node)
    {
        yield return node;
        foreach (object child in LogicalTreeHelper.GetChildren(node))
        {
            var element = child as DependencyObject;
            if (element != null) foreach (var next in Descendants(element)) yield return next;
        }
    }
}
