using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using Lawmurf.Setup;
using System.Windows;
using System.Windows.Controls;

internal static class InstallerTests
{
    private static int checks;
    private static string fixtures;
    private static void Check(bool value, string message) { checks++; if (!value) throw new Exception("FAIL: " + message); }
    private static void Throws<T>(Action action, string message) where T : Exception { try { action(); } catch (T) { checks++; return; } throw new Exception("FAIL: " + message); }
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.SequenceEqual(new[] { "--cleanup-probe" })) { System.Threading.Thread.Sleep(30000); return 0; }
        try
        {
            string fixtureParent = args.Length == 0 ? Path.GetTempPath() : Path.GetFullPath(args[0]);
            fixtures = Path.Combine(fixtureParent, "i-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(fixtures);
            PayloadChecks(); PathChecks(); JunctionChecks(); InstallChecks(); LegacyRecorderUpgradeChecks(); PreviousRecorderReceiptChecks(); LicenceUpgradeChecks(); FailureChecks(); UninstallChecks(); RegistrationRules(); FinishAndCleanupChecks();
            Console.WriteLine(checks + " installer checks passed. Staging-only fixtures: " + fixtures);
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
    private static void FinishAndCleanupChecks()
    {
        var window = new SetupWindow(Payload(), true, Tuple.Create((InstallReceipt)null, (string)null));
        var grid = (Grid)window.Content;
        var controls = grid.Children.OfType<Grid>().Single().Children.OfType<Button>().ToList();
        var cancel = controls.Single(button => Equals(button.Content, "Cancel"));
        Check(cancel.Visibility == Visibility.Visible, "uninstall offers Cancel before removal");
        string cleanupLog = null;
        UninstallWorkerCleanup.TryStart(() => { throw new System.ComponentModel.Win32Exception(5, "fixture launch blocked"); },
            message => cleanupLog = message);
        Check(cleanupLog != null && cleanupLog.Contains("fixture launch blocked"), "a blocked cleaner launch is logged and returns to uninstall");
        UninstallWorkerCleanup.TryStart(() => null, message => { throw new IOException("fixture log unavailable"); });
        window.CompleteOperation();
        Check(cancel.Visibility == Visibility.Collapsed && !cancel.IsEnabled
            && controls.Single(button => Equals(button.Content, "Finish")).IsDefault,
            "completed removal offers only Finish");
        window.Close();
        var launch = SetupWindow.OpenInstalledApp(fixtures);
        Check(launch.FileName == Path.Combine(fixtures, InstallIdentity.AppFile) && launch.Arguments == "--installed --open-window",
            "Finish explicitly opens the installed app window");
        string folder = Path.Combine(fixtures, "LawmurfTweaks-Uninstall-" + Guid.NewGuid().ToString("N"));
        string helper = Path.Combine(folder, InstallIdentity.UninstallerFile);
        Directory.CreateDirectory(folder); File.WriteAllText(helper, "fake worker");
        Throws<IOException>(() => UninstallWorkerCleanup.AfterExit(helper, Path.GetDirectoryName(fixtures), 1, 1),
            "worker cleanup rejects an executable outside its designated directory");
        var executable = typeof(InstallerTests).Assembly.Location;
        using (var worker = Process.Start(new ProcessStartInfo(executable, "--cleanup-probe") { UseShellExecute = false, CreateNoWindow = true }))
        {
            try
            {
                using (var cleaner = Process.Start(UninstallWorkerCleanup.AfterExit(helper, fixtures, worker.Id, worker.StartTime.ToUniversalTime().Ticks)))
                {
                    Check(!cleaner.WaitForExit(600) && File.Exists(helper), "cleanup waits while the fake worker is running");
                    worker.Kill(); worker.WaitForExit(5000);
                    Check(cleaner.WaitForExit(9000) && cleaner.ExitCode == 0 && !Directory.Exists(folder),
                        "cleanup removes the temporary executable and folder after the fake worker exits");
                }
            }
            finally { if (!worker.HasExited) worker.Kill(); }
        }
        Directory.CreateDirectory(folder); File.WriteAllText(helper, "fake worker");
        var unrelated = Path.Combine(folder, "keep.txt"); File.WriteAllText(unrelated, "keep");
        using (var worker = Process.GetCurrentProcess())
        using (var cleaner = Process.Start(UninstallWorkerCleanup.AfterExit(helper, fixtures, worker.Id, worker.StartTime.ToUniversalTime().Ticks - 1)))
            Check(cleaner.WaitForExit(9000) && cleaner.ExitCode == 0 && !File.Exists(helper) && File.Exists(unrelated),
                "cleanup does not wait on a reused PID and preserves unrelated files");
        StaleHelperSweepChecks();
    }
    private static void StaleHelperSweepChecks()
    {
        string temp = Path.Combine(fixtures, "sweep"); Directory.CreateDirectory(temp);
        Func<string, string[], bool, string> make = (name, files, old) =>
        {
            string folder = Path.Combine(temp, name); Directory.CreateDirectory(folder);
            foreach (string file in files) File.WriteAllText(Path.Combine(folder, file), "x");
            if (old) Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow.AddDays(-2));
            return folder;
        };
        string stale = make("LawmurfTweaks-Uninstall-" + Guid.NewGuid().ToString("N"), new[] { InstallIdentity.UninstallerFile, "cleanup.log" }, true);
        string fresh = make("LawmurfTweaks-Uninstall-" + Guid.NewGuid().ToString("N"), new[] { InstallIdentity.UninstallerFile }, false);
        string extra = make("LawmurfTweaks-Uninstall-" + Guid.NewGuid().ToString("N"), new[] { InstallIdentity.UninstallerFile, "keep.txt" }, true);
        string badName = make("LawmurfTweaks-Uninstall-notaguid", new[] { InstallIdentity.UninstallerFile }, true);
        string nested = make("LawmurfTweaks-Uninstall-" + Guid.NewGuid().ToString("N"), new string[0], false);
        Directory.CreateDirectory(Path.Combine(nested, "child")); Directory.SetLastWriteTimeUtc(nested, DateTime.UtcNow.AddDays(-2));
        int removed = UninstallWorkerCleanup.SweepStale(temp, TimeSpan.FromHours(1));
        Check(removed == 1 && !Directory.Exists(stale), "the sweep removes an old helper folder that holds only the helper and its 2.1.x log");
        Check(Directory.Exists(fresh) && File.Exists(Path.Combine(fresh, InstallIdentity.UninstallerFile)), "the sweep keeps a recent helper folder that may belong to an uninstall in progress");
        Check(File.Exists(Path.Combine(extra, "keep.txt")) && File.Exists(Path.Combine(extra, InstallIdentity.UninstallerFile)), "the sweep keeps a helper folder holding anything else");
        Check(Directory.Exists(badName) && Directory.Exists(Path.Combine(nested, "child")), "the sweep keeps folders with other names or subfolders");
        Check(UninstallWorkerCleanup.SweepStale(Path.Combine(temp, "missing"), TimeSpan.Zero) == 0, "the sweep does nothing when the temporary folder is missing");
        string data = Path.Combine(fixtures, "cleanup-data");
        UninstallWorkerCleanup.AppendLog(data, "not written");
        Check(!Directory.Exists(data), "the cleanup log never creates a data folder");
        Directory.CreateDirectory(data); UninstallWorkerCleanup.AppendLog(data, "cleanup note");
        Check(File.ReadAllText(Path.Combine(data, "uninstall-cleanup.log")).Contains("cleanup note"), "a cleanup failure is logged in the kept data folder, not the temporary folder");
    }

    private static VerifiedPayload Payload(string content = "release")
    {
        string json; byte[] zip = Archive(InstallIdentity.PayloadNames.ToDictionary(n => n, n => Encoding.UTF8.GetBytes(n + ":" + content)), out json); return new VerifiedPayload(zip, json);
    }
    private static byte[] Archive(Dictionary<string, byte[]> files, out string manifest)
    {
        var data = new PayloadManifest { ProductId = InstallIdentity.ProductId, Version = InstallIdentity.Version, Files = files.Select(p => new PayloadFile { Name = p.Key, Length = p.Value.Length, Sha256 = InstallSafety.Hash(p.Value) }).ToList() };
        manifest = new JavaScriptSerializer().Serialize(data);
        using (var stream = new MemoryStream())
        {
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true)) foreach (var file in files) { using (var output = zip.CreateEntry(file.Key).Open()) output.Write(file.Value, 0, file.Value.Length); }
            return stream.ToArray();
        }
    }
    private static void PayloadChecks()
    {
        var payload = Payload(); Check(payload.Files.Count == 8 && payload.Files.ContainsKey("FEATURES-2.0.0.md") && payload.Files.ContainsKey("LICENSE") && payload.Bytes > 0, "verified payload includes app, licence, feature inventory, recorder and redistribution notices");
        string target = Path.Combine(fixtures, "extracted"); payload.Extract(target);
        Check(Directory.GetFiles(target).Select(Path.GetFileName).OrderBy(n => n).SequenceEqual(InstallIdentity.PayloadNames.OrderBy(n => n)), "safe extraction writes only the allowlisted payload files");
        Throws<IOException>(() => payload.Extract(target), "extraction refuses a nonempty target");
        foreach (string bad in new[] { "../outside.exe", "Data/settings.json", "LawmurfTweaks.exe/child", "readme.md", "C:\\outside.exe" })
        {
            var files = InstallIdentity.PayloadNames.ToDictionary(n => n, n => new byte[] { 1, 2 }); files.Remove("README.md"); files[bad] = new byte[] { 3 };
            string manifest; byte[] zip = Archive(files, out manifest); Throws<InvalidDataException>(() => new VerifiedPayload(zip, manifest), "payload rejects unexpected/traversal entry: " + bad);
        }
        string original; byte[] valid = Archive(InstallIdentity.PayloadNames.ToDictionary(n => n, n => new byte[] { 1, 2, 3 }), out original);
        var altered = new JavaScriptSerializer().Deserialize<PayloadManifest>(original); altered.Files[0].Sha256 = new string('0', 64);
        Throws<InvalidDataException>(() => new VerifiedPayload(valid, new JavaScriptSerializer().Serialize(altered)), "payload checks actual SHA256 before extraction");
        altered = new JavaScriptSerializer().Deserialize<PayloadManifest>(original); altered.ProductId = "OtherApp";
        Throws<InvalidDataException>(() => new VerifiedPayload(valid, new JavaScriptSerializer().Serialize(altered)), "payload refuses a different product");
        altered = new JavaScriptSerializer().Deserialize<PayloadManifest>(original); altered.Version = "1.5.0";
        Throws<InvalidDataException>(() => new VerifiedPayload(valid, new JavaScriptSerializer().Serialize(altered)), "setup does not accept a mismatched release version");
        altered = new JavaScriptSerializer().Deserialize<PayloadManifest>(original); altered.Files[1].Length++;
        Throws<InvalidDataException>(() => new VerifiedPayload(valid, new JavaScriptSerializer().Serialize(altered)), "payload length must match the manifest");
    }
    private static void PathChecks()
    {
        string parent = Path.Combine(fixtures, "paths"), root = Path.Combine(parent, "LawmurfTweaks");
        Check(InstallSafety.Root(root, parent) == root, "dedicated root is accepted");
        foreach (string wrong in new[] { parent, Path.Combine(parent, "OtherApp"), Path.Combine(parent, "LawmurfTweaks", "Data"), Path.Combine(parent, "LawmurfTweaks-old") })
            Throws<InvalidDataException>(() => InstallSafety.Root(wrong, parent), "changes outside the dedicated installation directory are rejected");
        Throws<InvalidDataException>(() => InstallSafety.Full("relative-path"), "relative install locations are rejected");
        foreach (string wrong in new[] { "..\\README.md", "Data", "settings.json", "C:\\README.md" }) Throws<InvalidDataException>(() => InstallSafety.Owned(root, wrong), "only explicitly owned file names are addressable");
        var platform = new FakeIntegration(); Directory.CreateDirectory(root); File.WriteAllText(Path.Combine(root, "personal.txt"), "keep");
        var engine = new InstallEngine(root, parent, platform);
        Throws<IOException>(() => engine.Install(Payload(), new byte[] { 1 }, new InstallChoices(), m => { }), "an unrecognised nonempty installation directory is never overwritten");
        Check(File.ReadAllText(Path.Combine(root, "personal.txt")) == "keep" && platform.Captures == 0, "unrecognised files are preserved before integration changes");
    }
    private static void InstallChecks()
    {
        var f = new Fixture("install"); var first = Payload("first"); f.Engine.Install(first, new byte[] { 8, 9 }, new InstallChoices { StartMenu = true, Desktop = true }, m => { });
        Check(f.Platform.Registered && f.Platform.Closed == 1, "installation checks graceful app exit before registration");
        Check(InstallIdentity.OwnedNames.All(n => File.Exists(Path.Combine(f.Root, n))), "installation writes payload, owned uninstaller, marker and receipt");
        var receipt = f.Engine.ReadReceipt(); Check(receipt.ProductId == InstallIdentity.ProductId && receipt.Version == InstallIdentity.Version && receipt.StartMenu && receipt.Desktop, "receipt identifies version, owner and shortcut choices");
        foreach (var file in receipt.Files) Check(file.Sha256 == InstallSafety.Hash(File.ReadAllBytes(Path.Combine(f.Root, file.Name))), "receipt records installed file bytes: " + file.Name);
        string data = Path.Combine(f.Root, "Data"); Directory.CreateDirectory(data); File.WriteAllText(Path.Combine(data, "boost-journal.json"), "pending recovery"); File.WriteAllText(Path.Combine(f.Root, "notes.txt"), "personal note");
        string outsideData = Path.Combine(f.Parent, "userdata", "settings.json"); Directory.CreateDirectory(Path.GetDirectoryName(outsideData)); File.WriteAllText(outsideData, "prefs");
        f.Engine.Install(Payload("update"), new byte[] { 9, 10 }, new InstallChoices { StartMenu = false, Desktop = false }, m => { });
        Check(File.ReadAllText(Path.Combine(f.Root, "LawmurfTweaks.exe")).EndsWith(":update"), "an owned installation can be updated");
        Check(File.ReadAllText(Path.Combine(data, "boost-journal.json")) == "pending recovery" && File.ReadAllText(outsideData) == "prefs" && File.ReadAllText(Path.Combine(f.Root, "notes.txt")) == "personal note", "upgrade preserves recovery records and all unowned data");
        Check(!Directory.EnumerateDirectories(f.Parent, ".LawmurfTweaks-stage-*").Any(), "successful commit cleans only its staging files");
        string receiptPath = Path.Combine(f.Root, InstallIdentity.ReceiptFile); var next = f.Engine.ReadReceipt(); next.Version = "99.0.0"; File.WriteAllText(receiptPath, new JavaScriptSerializer().Serialize(next));
        Throws<IOException>(() => f.Engine.Install(Payload(), new byte[] { 1 }, new InstallChoices(), m => { }), "setup refuses to downgrade a newer installed release");
        next.Directory = Path.Combine(f.Parent, "AnotherApp"); File.WriteAllText(receiptPath, new JavaScriptSerializer().Serialize(next));
        Throws<InvalidDataException>(() => f.Engine.Uninstall(m => { }), "tampered receipt paths cannot authorize file removal");
    }
    private static void LegacyRecorderUpgradeChecks()
    {
        var fixture = new Fixture("lru"); fixture.Engine.Install(Payload(), new byte[] { 1 }, new InstallChoices(), m => { });
        var receipt = fixture.Engine.ReadReceipt(); receipt.Version = "1.8.0";
        receipt.Files = receipt.Files.Where(f => InstallIdentity.LegacyReceiptNames.Contains(f.Name)).ToList();
        foreach (string name in InstallIdentity.PayloadNames.Where(n => !InstallIdentity.LegacyReceiptNames.Contains(n))) File.Delete(Path.Combine(fixture.Root, name));
        string receiptFile = Path.Combine(fixture.Root, InstallIdentity.ReceiptFile); File.WriteAllText(receiptFile, new JavaScriptSerializer().Serialize(receipt));
        Check(fixture.Engine.ReadReceipt().Version == "1.8.0", "a pre-recorder receipt remains valid for upgrades");
        File.WriteAllText(Path.Combine(fixture.Root, "PresentMon.exe"), "user file");
        Throws<IOException>(() => fixture.Engine.Install(Payload(), new byte[] { 1 }, new InstallChoices(), m => { }), "an upgrade cannot overwrite a recorder file absent from the old receipt");
        Check(File.ReadAllText(Path.Combine(fixture.Root, "PresentMon.exe")) == "user file", "a conflicting recorder file is preserved");
        File.Delete(Path.Combine(fixture.Root, "PresentMon.exe"));
        fixture.Engine.Install(Payload("with-recorder"), new byte[] { 2 }, new InstallChoices(), m => { });
        Check(fixture.Engine.ReadReceipt().Files.Any(f => f.Name == "PresentMon.exe") && File.ReadAllText(Path.Combine(fixture.Root, "PresentMon.exe")).EndsWith(":with-recorder"), "upgrading an old install adds the bundled recorder and owns its exact file");
        fixture = new Fixture("lrx"); fixture.Engine.Install(Payload(), new byte[] { 1 }, new InstallChoices(), m => { });
        receipt = fixture.Engine.ReadReceipt(); receipt.Files = receipt.Files.Where(f => InstallIdentity.LegacyReceiptNames.Contains(f.Name)).ToList();
        File.WriteAllText(Path.Combine(fixture.Root, InstallIdentity.ReceiptFile), new JavaScriptSerializer().Serialize(receipt));
        File.WriteAllText(Path.Combine(fixture.Root, "PresentMon.exe"), "unowned recorder");
        fixture.Engine.Uninstall(m => { });
        Check(File.ReadAllText(Path.Combine(fixture.Root, "PresentMon.exe")) == "unowned recorder", "uninstalling a legacy receipt removes only the files that receipt owns");
    }
    private static void PreviousRecorderReceiptChecks()
    {
        var fixture = new Fixture("v2u"); fixture.Engine.Install(Payload("old-install"), new byte[] { 1 }, new InstallChoices(), m => { });
        var receipt = fixture.Engine.ReadReceipt(); receipt.Version = "1.9.5";
        receipt.Files = receipt.Files.Where(file => InstallIdentity.PreviousReceiptNames.Contains(file.Name, StringComparer.Ordinal)).ToList();
        string inventory = Path.Combine(fixture.Root, "FEATURES-2.0.0.md"), receiptPath = Path.Combine(fixture.Root, InstallIdentity.ReceiptFile);
        File.Delete(inventory); File.Delete(Path.Combine(fixture.Root, "LICENSE")); File.WriteAllText(receiptPath, new JavaScriptSerializer().Serialize(receipt));
        Check(fixture.Engine.ReadReceipt().Files.Count == 8 && fixture.Engine.ReadReceipt().Version == "1.9.5", "the exact previous recorder-inclusive receipt remains valid for a 2.0 upgrade");
        string data = Path.Combine(fixture.Root, "Data"); Directory.CreateDirectory(data); File.WriteAllText(Path.Combine(data, "settings.json"), "old user settings");
        File.WriteAllText(inventory, "personal inventory notes");
        int captures = fixture.Platform.Captures;
        Throws<IOException>(() => fixture.Engine.Install(Payload("new-install"), new byte[] { 2 }, new InstallChoices(), m => { }), "a previous-version upgrade cannot overwrite an unowned feature inventory");
        Check(File.ReadAllText(inventory) == "personal inventory notes" && fixture.Platform.Captures == captures && fixture.Engine.ReadReceipt().Version == "1.9.5",
            "inventory conflict preserves user bytes, prior receipt and integration before staging");
        File.Delete(inventory);
        fixture.Engine.Install(Payload("new-install"), new byte[] { 2 }, new InstallChoices(), m => { });
        Check(fixture.Engine.ReadReceipt().Version == InstallIdentity.Version && fixture.Engine.ReadReceipt().Files.Any(file => file.Name == "FEATURES-2.0.0.md")
            && File.ReadAllText(inventory).EndsWith(":new-install") && File.ReadAllText(Path.Combine(data, "settings.json")) == "old user settings",
            "a 1.9.5 receipt upgrades to the complete 2.0 payload and preserves settings");

        fixture = new Fixture("v2x"); fixture.Engine.Install(Payload(), new byte[] { 1 }, new InstallChoices(), m => { });
        receipt = fixture.Engine.ReadReceipt(); receipt.Version = "1.9.5";
        receipt.Files = receipt.Files.Where(file => InstallIdentity.PreviousReceiptNames.Contains(file.Name, StringComparer.Ordinal)).ToList();
        File.WriteAllText(Path.Combine(fixture.Root, InstallIdentity.ReceiptFile), new JavaScriptSerializer().Serialize(receipt));
        inventory = Path.Combine(fixture.Root, "FEATURES-2.0.0.md"); File.WriteAllText(inventory, "unowned feature notes");
        fixture.Engine.Uninstall(m => { });
        Check(File.ReadAllText(inventory) == "unowned feature notes" && InstallIdentity.PreviousReceiptNames.All(name => !File.Exists(Path.Combine(fixture.Root, name))),
            "uninstall accepts the previous exact receipt and preserves a feature inventory it never owned");

        fixture = new Fixture("v2t"); fixture.Engine.Install(Payload(), new byte[] { 1 }, new InstallChoices(), m => { });
        receipt = fixture.Engine.ReadReceipt(); receipt.Version = "1.9.5";
        receipt.Files = receipt.Files.Where(file => InstallIdentity.PreviousReceiptNames.Contains(file.Name, StringComparer.Ordinal)).ToList();
        receipt.Files.Add(new PayloadFile { Name = "personal.txt", Length = 1, Sha256 = new string('0', 64) });
        File.WriteAllText(Path.Combine(fixture.Root, InstallIdentity.ReceiptFile), new JavaScriptSerializer().Serialize(receipt));
        Throws<InvalidDataException>(() => fixture.Engine.ReadReceipt(), "previous-version receipt support rejects arbitrary extra file ownership");
        receipt.Files.RemoveAll(file => file.Name == "personal.txt"); receipt.Files.RemoveAt(0);
        File.WriteAllText(Path.Combine(fixture.Root, InstallIdentity.ReceiptFile), new JavaScriptSerializer().Serialize(receipt));
        Throws<InvalidDataException>(() => fixture.Engine.ReadReceipt(), "previous-version receipt support rejects incomplete file-name sets");
    }
    private static void LicenceUpgradeChecks()
    {
        var fixture = new Fixture("lic"); fixture.Engine.Install(Payload("v211"), new byte[] { 1 }, new InstallChoices(), m => { });
        var receipt = fixture.Engine.ReadReceipt(); receipt.Version = "2.1.1";
        receipt.Files = receipt.Files.Where(file => InstallIdentity.Receipt200Names.Contains(file.Name, StringComparer.Ordinal)).ToList();
        string licence = Path.Combine(fixture.Root, "LICENSE"), receiptPath = Path.Combine(fixture.Root, InstallIdentity.ReceiptFile);
        File.Delete(licence); File.WriteAllText(receiptPath, new JavaScriptSerializer().Serialize(receipt));
        Check(fixture.Engine.ReadReceipt().Version == "2.1.1" && fixture.Engine.ReadReceipt().Files.Count == 9, "a 2.0.0-2.1.1 receipt without LICENSE stays valid for upgrades");
        File.WriteAllText(licence, "user licence notes");
        Throws<IOException>(() => fixture.Engine.Install(Payload("v220"), new byte[] { 2 }, new InstallChoices(), m => { }), "an upgrade cannot overwrite a LICENSE file the old receipt never owned");
        Check(File.ReadAllText(licence) == "user licence notes" && fixture.Engine.ReadReceipt().Version == "2.1.1", "a conflicting LICENSE file and the old receipt are preserved");
        File.Delete(licence);
        fixture.Engine.Install(Payload("v220"), new byte[] { 2 }, new InstallChoices(), m => { });
        Check(fixture.Engine.ReadReceipt().Version == InstallIdentity.Version && fixture.Engine.ReadReceipt().Files.Any(file => file.Name == "LICENSE") && File.ReadAllText(licence).EndsWith(":v220"),
            "upgrading a 2.1.1 install adds and owns the bundled LICENSE");
    }
    private static void JunctionChecks()
    {
        string parent = Path.Combine(fixtures, "junction-check"), target = Path.Combine(fixtures, "junction-target"), link = Path.Combine(parent, "LawmurfTweaks");
        Directory.CreateDirectory(parent); Directory.CreateDirectory(target); string personal = Path.Combine(target, "personal.txt"); File.WriteAllText(personal, "preserve target");
        string script = "$ErrorActionPreference = 'Stop'\n$ProgressPreference = 'SilentlyContinue'\ntry { New-Item -ItemType Junction -Path '" + link.Replace("'", "''") + "' -Target '" + target.Replace("'", "''") + "' | Out-Null } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }";
        var info = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script))) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        using (var process = Process.Start(info))
        {
            if (!process.WaitForExit(10000)) throw new IOException("The isolated junction fixture helper did not finish.");
            if (process.ExitCode != 0)
            {
                Console.WriteLine("SKIPPED junction capability fixture: " + process.StandardError.ReadToEnd().Trim()); return;
            }
        }
        try
        {
            Check((File.GetAttributes(link) & FileAttributes.ReparsePoint) != 0, "isolated safety fixture contains a real Windows junction");
            Throws<IOException>(() => InstallSafety.Root(link, parent), "a junction installation root is rejected before any file operation");
            Throws<IOException>(() => new InstallEngine(link, parent, new FakeIntegration()), "the installation engine refuses a junction target");
            Check(File.ReadAllText(personal) == "preserve target", "junction rejection preserves the target's existing data");
        }
        finally
        {
            string fullLink = Path.GetFullPath(link), fixturePrefix = Path.GetFullPath(fixtures) + Path.DirectorySeparatorChar;
            if (!fullLink.StartsWith(fixturePrefix, StringComparison.OrdinalIgnoreCase) || (File.GetAttributes(fullLink) & FileAttributes.ReparsePoint) == 0) throw new IOException("Refusing unsafe junction fixture cleanup.");
            Directory.Delete(fullLink, false);
        }
        Check(File.ReadAllText(personal) == "preserve target" && Directory.Exists(target), "nonrecursive fixture cleanup removes only the junction leaf");
        Console.WriteLine("PASSED junction capability fixture.");
    }
    private static void FailureChecks()
    {
        var f = new Fixture("failed-new"); f.Platform.FailRegister = true;
        Throws<IOException>(() => f.Engine.Install(Payload(), new byte[] { 1 }, new InstallChoices(), m => { }), "registration failure reports an install failure");
        Check(!Directory.Exists(f.Root) && !f.Platform.Registered && f.Platform.Restores == 1, "failed first install rolls back files and integration state");
        Check(!f.Platform.StartMenu && !f.Platform.Desktop && f.Platform.Version == null, "failed first registration leaves no newly created shortcut or release metadata");
        f = new Fixture("update"); f.Engine.Install(Payload("baseline"), new byte[] { 1, 2 }, new InstallChoices { StartMenu = false, Desktop = true }, m => { }); var baseline = InstallIdentity.OwnedNames.ToDictionary(n => n, n => File.ReadAllBytes(Path.Combine(f.Root, n)));
        f.Platform.FailRegister = true;
        Throws<IOException>(() => f.Engine.Install(Payload("new"), new byte[] { 3, 4 }, new InstallChoices(), m => { }), "failed update is reported");
        Check(baseline.All(p => File.ReadAllBytes(Path.Combine(f.Root, p.Key)).SequenceEqual(p.Value)) && f.Platform.Registered, "failed update restores every owned original byte and prior registration");
        Check(!f.Platform.StartMenu && f.Platform.Desktop && f.Platform.Version == InstallIdentity.Version, "failed update restores previous shortcut choices and registration version after partial changes");
        f = new Fixture("refused-shutdown"); f.Platform.FailClose = true;
        Throws<IOException>(() => f.Engine.Install(Payload(), new byte[] { 1 }, new InstallChoices(), m => { }), "refused graceful shutdown blocks installation");
        Check(!Directory.Exists(f.Root) && f.Platform.Captures == 0 && !f.Platform.Registered, "a running app causes no staging, registration or file changes");
    }
    private static void UninstallChecks()
    {
        var f = new Fixture("uninstall"); f.Engine.Install(Payload(), new byte[] { 1 }, new InstallChoices(), m => { });
        Directory.CreateDirectory(Path.Combine(f.Root, "Data")); string journal = Path.Combine(f.Root, "Data", "boost-journal.json"); File.WriteAllText(journal, "keep recovery"); File.WriteAllText(Path.Combine(f.Root, "notes.txt"), "keep note");
        f.Engine.Uninstall(m => { });
        Check(InstallIdentity.OwnedNames.All(n => !File.Exists(Path.Combine(f.Root, n))) && !f.Platform.Registered, "uninstall removes exactly its owned files and app integration");
        Check(f.Platform.Reverts == 1, "uninstall asks the app to put back per-game graphics preferences before removing it");
        Check(File.ReadAllText(journal) == "keep recovery" && File.ReadAllText(Path.Combine(f.Root, "notes.txt")) == "keep note", "uninstall keeps recovery, user files and the nonempty directory");
        Throws<IOException>(() => f.Engine.Uninstall(m => { }), "a second uninstall cannot remove unowned leftovers");
        f = new Fixture("uninstall-clean"); f.Engine.Install(Payload(), new byte[] { 1 }, new InstallChoices(), m => { }); f.Engine.Uninstall(m => { }); Check(!Directory.Exists(f.Root), "an empty installation directory is removed without recursive deletion");
        f = new Fixture("uninstall-revert-fails"); f.Engine.Install(Payload(), new byte[] { 1 }, new InstallChoices(), m => { }); f.Platform.FailRevert = true;
        var messages = new List<string>(); f.Engine.Uninstall(messages.Add);
        Check(!Directory.Exists(f.Root) && messages.Any(m => m.Contains("Graphics preferences weren't put back")), "a failed graphics-preference revert is reported and doesn't block uninstall");
        f = new Fixture("uninstall-failed"); f.Engine.Install(Payload(), new byte[] { 1 }, new InstallChoices { StartMenu = true, Desktop = true }, m => { }); f.Platform.FailRemove = true;
        Throws<IOException>(() => f.Engine.Uninstall(m => { }), "failed integration removal reports an uninstall failure");
        Check(f.Platform.Registered && f.Engine.ReadReceipt() != null && InstallIdentity.OwnedNames.All(n => File.Exists(Path.Combine(f.Root, n))), "failed uninstall restores registration and leaves a valid installation");
        Check(f.Platform.StartMenu && f.Platform.Desktop && f.Platform.Version == InstallIdentity.Version, "failed uninstall restores shortcuts and release metadata after partial integration removal");
        f.Platform.FailRemove = false; f.Platform.FailClose = true;
        Throws<IOException>(() => f.Engine.Uninstall(m => { }), "pending running-app restoration blocks removal");
        Check(f.Engine.ReadReceipt() != null && f.Platform.Registered, "refused shutdown leaves app and registration intact");
    }
    private static void RegistrationRules()
    {
        using (var self = Process.GetCurrentProcess())
            Check(String.Equals(WindowsIntegration.ProcessImagePath(self), self.MainModule.FileName, StringComparison.OrdinalIgnoreCase), "setup reads a process's program path with the limited query it keeps for an app running as Administrator");
        string app = Path.Combine(fixtures, "Programs", "LawmurfTweaks", "LawmurfTweaks.exe");
        Check(WindowsIntegration.CommandTargets("\"" + app + "\" --startup --background", app), "startup removal recognizes the quoted installed app command");
        Check(!WindowsIntegration.CommandTargets("\"" + app + ".other\" --startup", app), "startup removal rejects prefix lookalikes");
        Check(!WindowsIntegration.CommandTargets("\"" + Path.Combine(fixtures, "portable", "LawmurfTweaks.exe") + "\" --startup", app), "uninstall leaves startup entries for a different portable app untouched");
        Check(!WindowsIntegration.CommandTargets("\"unterminated", app) && !WindowsIntegration.CommandTargets("", app), "malformed startup commands are not removed");
    }
    private sealed class Fixture
    {
        public string Parent, Root; public FakeIntegration Platform; public InstallEngine Engine;
        public Fixture(string name) { Parent = Path.Combine(fixtures, name); Root = Path.Combine(Parent, "LawmurfTweaks"); Platform = new FakeIntegration(); Engine = new InstallEngine(Root, Parent, Platform); }
    }
    private sealed class FakeIntegration : IInstallIntegration
    {
        private sealed class State { public bool Registered, StartMenu, Desktop; public string Version; }
        public bool Registered, StartMenu, Desktop, FailRegister, FailRemove, FailClose; public string Version; public int Captures, Restores, Closed;
        public object Capture(string root) { Captures++; return new State { Registered = Registered, StartMenu = StartMenu, Desktop = Desktop, Version = Version }; }
        public void Register(string root, string version, InstallChoices choices, long bytes) { Registered = true; StartMenu = choices.StartMenu; Desktop = choices.Desktop; Version = version; if (FailRegister) throw new IOException("simulated registration failure"); }
        public void Remove(string root) { Registered = StartMenu = Desktop = false; Version = null; if (FailRemove) throw new IOException("simulated removal failure"); }
        public void Restore(string root, object value) { Restores++; var state = (State)value; Registered = state.Registered; StartMenu = state.StartMenu; Desktop = state.Desktop; Version = state.Version; }
        public void EnsureAppClosed(string root) { Closed++; if (FailClose) throw new IOException("simulated pending app restoration"); }
        public int Reverts; public bool FailRevert;
        public string RevertAppSettings(string root) { Reverts++; if (FailRevert) throw new IOException("simulated revert failure"); return null; }
    }
}
