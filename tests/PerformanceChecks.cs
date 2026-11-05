using System;
using System.IO;
using System.Text;
using LawmurfTweaks;

public static class PerformanceChecks
{
    public static void Run(Action<bool, string> Check, Func<string, Storage> Store)
    {
        var run = Parse(Frames(600, 20), "game.exe", 42);
        Check(run.IsValid && Near(run.AverageFps, 50) && Near(run.DurationSeconds, 12) && run.FrameCount == 600, "FPS derives from total presentation intervals rather than averaging reciprocal frame rates");
        var uneven = new StringBuilder(Header);
        for (int i = 0; i < 300; i++) { uneven.AppendLine("game.exe,42,main,10"); uneven.AppendLine("game.exe,42,main,30"); }
        Check(Near(Parse(uneven.ToString(), "game.exe", 42).AverageFps, 50), "uneven frame pacing is duration-weighted without discarding long frames");
        var mixed = new StringBuilder(Frames(600, 20));
        for (int i = 0; i < 500; i++) { mixed.AppendLine("game.exe,42,overlay,5"); mixed.AppendLine("other.exe,43,main,1"); mixed.AppendLine("game.exe,99,main,1"); }
        Check(Near(Parse(mixed.ToString(), "GAME.EXE", 42).AverageFps, 50), "unrelated applications, process IDs and helper swapchains do not inflate game FPS");
        Check(!Parse(Frames(299, 100), "game.exe", 42).IsValid && !Parse(Frames(600, 1), "game.exe", 42).IsValid, "short captures require both 300 valid intervals and ten seconds");
        Check(!Parse("other,header\n1,2", "game.exe", 0).IsValid, "unsupported CSV clearly reports unavailable FPS instead of zero FPS");
        var invalid = new StringBuilder(Frames(600, 20));
        foreach (string interval in new[] { "0", "-1", "NaN", "Infinity", "garbage", "" }) invalid.AppendLine("game.exe,42,main," + interval);
        invalid.AppendLine("\"unterminated,42,main,20");
        Check(Parse(invalid.ToString(), "game.exe", 42).FrameCount == 600, "malformed and non-positive frame intervals cannot pollute a measurement");
        string quoted = Header + Repeat("\"C:\\Games\\my,game.exe\",42,main,20\n", 600);
        Check(Parse(quoted, "my,game.exe", 42).IsValid, "CSV quoted executable names and full paths match the intended game");
        var store = Store("fps-history"); var history = new PerformanceHistory(store);
        run.GameKey = @"C:\Games\game.exe|High preset"; run.GameName = "Example"; run.StartedUtc = DateTime.UtcNow;
        var baselineResult = history.Complete(run);
        Check(baselineResult.HasMeasurement && !baselineResult.HasBaseline && history.BaselineFor(run.GameKey) != null, "a measured unboosted session becomes the saved usual baseline");
        var faster = Parse(Frames(720, 1000.0 / 60), "game.exe", 42); faster.GameKey = run.GameKey; faster.Boosted = true;
        var compared = history.Complete(faster);
        Check(compared.HasBaseline && Near(compared.DifferenceFps, 10) && Near(compared.DifferencePercent, 20), "boosted session reports its measured FPS and percentage difference from the matching baseline");
        Check(compared.Detail.Contains("does not establish") && compared.Detail.Contains("same scene"), "FPS comparison does not attribute all session differences to the booster");
        var slower = Parse(Frames(600, 25), "game.exe", 42); slower.GameKey = run.GameKey; slower.Boosted = true;
        Check(history.Compare(slower).DifferenceFps < 0 && history.Compare(slower).Headline.Contains("-10.0"), "slower sessions retain negative FPS differences");
        faster.GameKey = @"C:\Games\game.exe|Low preset";
        Check(!history.Compare(faster).HasBaseline, "different executable or scenario keys never share FPS baselines");
        faster.GameKey = run.GameKey; faster.MixedBoost = true;
        Check(!history.Complete(faster).HasBaseline && Near(history.BaselineFor(run.GameKey).AverageFps, 50), "mixed boost state sessions neither compare nor overwrite an unboosted baseline");
        Check(!history.Compare(new PerformanceRun { FailureReason = "Capture unavailable" }).HasMeasurement && history.Compare(null).Headline == "FPS not measured", "failed or missing measurements are explicitly unavailable");
        string csv = store.FilePath("baseline.csv"); File.WriteAllText(csv, Frames(600, 25));
        var imported = history.ImportBaseline(csv, run.GameKey, "Example", "game.exe");
        Check(imported.ImportedBaseline && Near(new PerformanceHistory(store).BaselineFor(run.GameKey).AverageFps, 40), "imported usual capture validates and persists its measured aggregate");
        bool bad = false; File.WriteAllText(csv, Frames(5, 10)); try { history.ImportBaseline(csv, run.GameKey, "Example", "game.exe"); } catch (InvalidDataException) { bad = true; }
        Check(bad && Near(history.BaselineFor(run.GameKey).AverageFps, 40), "invalid baseline import preserves the previous valid baseline");
        bad = false; try { PresentMonCapture.Start(store.FilePath("absent.exe"), store, "key", "name", "game.exe", 42, false); } catch (FileNotFoundException) { bad = true; }
        Check(bad, "missing capture executable fails before any process launch");
    }
    private const string Header = "Application,ProcessID,SwapChainAddress,MsBetweenPresents\n";
    private static string Frames(int count, double interval)
    { return Header + Repeat("game.exe,42,main," + interval.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "\n", count); }
    private static string Repeat(string text, int count) { var result = new StringBuilder(); for (int i = 0; i < count; i++) result.Append(text); return result.ToString(); }
    private static PerformanceRun Parse(string csv, string name, int pid) { return PresentMonCsv.Read(new StringReader(csv), name, pid); }
    private static bool Near(double value, double expected) { return Math.Abs(value - expected) < 0.0001; }
}
