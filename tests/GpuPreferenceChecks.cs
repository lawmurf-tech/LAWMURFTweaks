using System;
using System.Linq;
using LawmurfTweaks;

// Per-game graphics preference through an in-memory registry; the real per-user registry is never written.
public static class GpuPreferenceChecks
{
    public static void Run(Action<bool, string> Check, Func<string, Storage> Store)
    {
        const string game = @"C:\Games\Example\Game.exe", other = @"D:\Games\Other.exe";
        Check(GpuPreferences.WithToken(null, "2") == "GpuPreference=2;" && GpuPreferences.WithToken("SwapEffectUpgradeEnable=1;", "2") == "GpuPreference=2;SwapEffectUpgradeEnable=1;"
            && GpuPreferences.WithToken("GpuPreference=1;SwapEffectUpgradeEnable=1;", null) == "SwapEffectUpgradeEnable=1;", "only the GpuPreference token changes; other graphics tokens are kept");
        Check(GpuPreferences.TokenValue("SwapEffectUpgradeEnable=1;GpuPreference=1;") == "1" && GpuPreferences.TokenValue("") == null, "the current GPU choice is read from any token position");
        Check(GpuPreferences.ValidExecutable(game) && !GpuPreferences.ValidExecutable("Game.exe") && !GpuPreferences.ValidExecutable(@"C:\Games\Game") && !GpuPreferences.ValidExecutable(null),
            "only a full path to an .exe can get a graphics preference");

        var registry = new MemoryGpuPreferenceRegistry(); var store = Store("gpu-preferences"); var gpu = new GpuPreferences(store, registry);
        gpu.Enable(game);
        Check(registry.Read(game) == "GpuPreference=2;" && gpu.IsEnabled(game) && store.Exists(GpuPreferences.FileName), "ticking sets High performance and records that the value didn't exist");
        string message = gpu.Disable(game);
        Check(registry.Read(game) == null && !gpu.IsEnabled(game) && gpu.Records().Count == 0 && message.Contains("put back"), "unticking removes a value the app created");

        registry.Write(other, "SwapEffectUpgradeEnable=1;GpuPreference=1;");
        gpu.Enable(other); gpu.Enable(other);
        Check(registry.Read(other) == "GpuPreference=2;SwapEffectUpgradeEnable=1;" && gpu.Records().Count == 1, "an existing power-saving choice is replaced once and recorded once");
        gpu.Disable(other);
        Check(registry.Read(other) == "GpuPreference=1;SwapEffectUpgradeEnable=1;", "unticking puts back the previous power-saving choice and keeps other tokens");

        gpu.Enable(game); registry.Write(game, "GpuPreference=1;");
        Check(!gpu.IsEnabled(game), "a choice changed in Windows Settings shows as unticked");
        message = gpu.Disable(game);
        Check(registry.Read(game) == "GpuPreference=1;" && message.Contains("kept the graphics preference you changed"), "a choice the user changed in Windows Settings is kept");

        registry.Write(game, ""); gpu.Enable(game); gpu.Disable(game);
        Check(registry.Values.ContainsKey(game) && registry.Read(game) == "", "an empty value that existed before stays as it was");
        Check(gpu.Disable(@"C:\Never\Ticked.exe") == null, "unticking a game the app never changed does nothing");

        registry.Values.Clear(); gpu.Enable(game); gpu.Enable(other);
        var results = gpu.DisableAll();
        Check(results.Count == 2 && registry.Values.Count == 0 && gpu.Records().Count == 0, "uninstall puts back every graphics preference the app set");
        bool thrown = false; try { gpu.Enable("Game.exe"); } catch (ArgumentException) { thrown = true; }
        Check(thrown && registry.Values.Count == 0, "a game without a full .exe path is refused without changes");
    }
}
