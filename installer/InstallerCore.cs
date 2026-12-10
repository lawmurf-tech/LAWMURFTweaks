using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace Lawmurf.Setup
{
    public sealed class PayloadFile { public string Name { get; set; } public long Length { get; set; } public string Sha256 { get; set; } }
    public sealed class PayloadManifest
    {
        public string ProductId { get; set; }
        public string Version { get; set; }
        public List<PayloadFile> Files { get; set; }
    }
    public sealed class InstallReceipt
    {
        public string ProductId { get; set; }
        public string Version { get; set; }
        public string Directory { get; set; }
        public bool StartMenu { get; set; }
        public bool Desktop { get; set; }
        public List<PayloadFile> Files { get; set; }
    }
    public sealed class InstallChoices { public bool StartMenu = true; public bool Desktop; }
    public interface IInstallIntegration
    {
        object Capture(string root);
        void Register(string root, string version, InstallChoices choices, long bytes);
        void Remove(string root);
        void Restore(string root, object state);
        void EnsureAppClosed(string root);
        // Asks the installed app to put back per-user settings it keeps outside a boost (graphics preferences). Never blocks removal.
        string RevertAppSettings(string root);
    }
    public static class InstallIdentity
    {
        public const string ProductId = "LawmurfTweaks.PerUser";
        public const string Version = "2.2.0";
        public const string AppFile = "LawmurfTweaks.exe";
        public const string UninstallerFile = "LawmurfTweaks.Uninstall.exe";
        public const string ReceiptFile = "install-receipt.json";
        public const string MarkerFile = "installed.json";
        public const string MaintenanceMutex = @"Local\LawmurfTweaks.SetupMaintenance";
        public static readonly string[] PayloadNames = { AppFile, "LawmurfTweaks.exe.config", "README.md", "FEATURES-2.0.0.md", "PresentMon.exe", "PresentMon-LICENSE.txt", "THIRD-PARTY-NOTICES.txt", "LICENSE" };
        public static readonly string[] LegacyReceiptNames = { AppFile, "LawmurfTweaks.exe.config", "README.md", UninstallerFile, MarkerFile };
        public static readonly string[] PreviousReceiptNames = { AppFile, "LawmurfTweaks.exe.config", "README.md", "PresentMon.exe", "PresentMon-LICENSE.txt", "THIRD-PARTY-NOTICES.txt", UninstallerFile, MarkerFile };
        // Receipts written by 2.0.0 to 2.1.1, before LICENSE was bundled.
        public static readonly string[] Receipt200Names = { AppFile, "LawmurfTweaks.exe.config", "README.md", "FEATURES-2.0.0.md", "PresentMon.exe", "PresentMon-LICENSE.txt", "THIRD-PARTY-NOTICES.txt", UninstallerFile, MarkerFile };
        public static readonly string[] OwnedNames = PayloadNames.Concat(new[] { UninstallerFile, ReceiptFile, MarkerFile }).ToArray();
        public static string InstalledDirectory { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "LawmurfTweaks"); } }
        public static string UserDataDirectory { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LawmurfTweaks", "Data"); } }
    }
    public static class InstallSafety
    {
        public static string Full(string path)
        {
            if (String.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path)) throw new InvalidDataException("An absolute installation path is required.");
            return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        public static void NoReparse(string path)
        {
            string current = Path.GetFullPath(path);
            while (!String.IsNullOrEmpty(current))
            {
                if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Setup cannot use symbolic links or junctions: " + current);
                var parent = Directory.GetParent(current); if (parent == null) break; current = parent.FullName;
            }
        }
        public static string Root(string root, string allowedParent)
        {
            root = Full(root); allowedParent = Full(allowedParent);
            if (!String.Equals(root, Path.Combine(allowedParent, "LawmurfTweaks"), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Setup can change only its dedicated LawmurfTweaks installation directory.");
            NoReparse(root); return root;
        }
        public static string Owned(string root, string name)
        {
            if (!InstallIdentity.OwnedNames.Contains(name, StringComparer.Ordinal)) throw new InvalidDataException("Unrecognised installation file.");
            string target = Path.GetFullPath(Path.Combine(root, name));
            if (!String.Equals(Path.GetDirectoryName(target), root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Installation file escaped its directory.");
            NoReparse(target); return target;
        }
        public static string Hash(byte[] bytes) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", ""); }
        public static void Write(string path, byte[] bytes)
        {
            NoReparse(path);
            string temporary = path + ".setup-" + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
                NoReparse(path);
                // Replace the directory entry rather than truncate an existing inode.
                // An existing hard link must not modify content through its other names.
                if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) { NoReparse(temporary); File.Delete(temporary); } }
        }
    }
    public sealed class VerifiedPayload
    {
        public PayloadManifest Manifest { get; private set; }
        public Dictionary<string, byte[]> Files { get; private set; }
        public long Bytes { get { return Files.Values.Sum(b => (long)b.Length); } }
        public VerifiedPayload(byte[] zipBytes, string manifestJson)
        {
            Manifest = new JavaScriptSerializer().Deserialize<PayloadManifest>(manifestJson);
            if (Manifest == null || Manifest.ProductId != InstallIdentity.ProductId || Manifest.Version != InstallIdentity.Version || Manifest.Files == null || Manifest.Files.Count != InstallIdentity.PayloadNames.Length)
                throw new InvalidDataException("The setup payload has an invalid product or version manifest.");
            if (!Manifest.Files.Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(InstallIdentity.PayloadNames.OrderBy(n => n, StringComparer.Ordinal)))
                throw new InvalidDataException("The setup payload has unexpected file names.");
            Files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            using (var memory = new MemoryStream(zipBytes, false)) using (var zip = new ZipArchive(memory, ZipArchiveMode.Read))
            {
                if (zip.Entries.Count != Manifest.Files.Count) throw new InvalidDataException("The setup archive has unexpected entries.");
                foreach (var entry in zip.Entries)
                {
                    var expected = Manifest.Files.SingleOrDefault(f => f.Name == entry.FullName);
                    if (expected == null || Files.ContainsKey(entry.FullName) || expected.Length < 0 || expected.Length > 50 * 1024 * 1024 || entry.Length != expected.Length)
                        throw new InvalidDataException("The setup archive contains an invalid file.");
                    byte[] bytes;
                    using (var source = entry.Open()) using (var output = new MemoryStream())
                    {
                        var buffer = new byte[8192]; int count;
                        while ((count = source.Read(buffer, 0, buffer.Length)) != 0)
                        {
                            if (output.Length + count > expected.Length) throw new InvalidDataException("Payload expands beyond its verified size.");
                            output.Write(buffer, 0, count);
                        }
                        bytes = output.ToArray();
                    }
                    if (bytes.LongLength != expected.Length || !String.Equals(InstallSafety.Hash(bytes), expected.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Payload verification failed: " + entry.FullName);
                    Files.Add(entry.FullName, bytes);
                }
            }
        }
        public void Extract(string directory)
        {
            directory = InstallSafety.Full(directory); InstallSafety.NoReparse(directory);
            if (File.Exists(directory) || (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())) throw new IOException("Payload extraction requires an empty directory.");
            Directory.CreateDirectory(directory);
            foreach (var file in Files) InstallSafety.Write(Path.Combine(directory, file.Key), file.Value);
        }
    }
    internal static class UninstallWorkerCleanup
    {
        private const string Prefix = "LawmurfTweaks-Uninstall-";

        internal static ProcessStartInfo AfterExit(string helper, string tempRoot, int workerPid, long workerTicks)
        {
            helper = InstallSafety.Full(helper);
            string directory = Path.GetDirectoryName(helper);
            string name = Path.GetFileName(directory);
            Guid id;
            if (!String.Equals(Path.GetDirectoryName(directory), InstallSafety.Full(tempRoot), StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(helper) != InstallIdentity.UninstallerFile
                || !name.StartsWith(Prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(name.Substring(Prefix.Length), "N", out id))
                throw new IOException("The uninstall helper is outside its temporary directory.");
            InstallSafety.NoReparse(helper);
            string powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            string script = @"
$ErrorActionPreference = 'Stop'
$worker = Get-Process -Id ([int]$env:LAWMURF_INSTALLER_PID) -ErrorAction SilentlyContinue
if ($null -ne $worker) {
    try {
        if ($worker.StartTime.ToUniversalTime().Ticks -eq [long]$env:LAWMURF_INSTALLER_TICKS) {
            $worker.WaitForExit()
        }
    } catch { if (-not $worker.HasExited) { throw } }
}
$helper = $env:LAWMURF_INSTALLER_WORKER
$folder = [IO.Path]::GetDirectoryName($helper)
# A just-closed worker can stay locked briefly (for example while antivirus scans it),
# so retry for about 20 seconds with backoff before giving up.
$delay = 250
for ($attempt = 0; $attempt -lt 12; $attempt++) {
    try {
        for ($path = $helper; $path; $path = [IO.Path]::GetDirectoryName($path)) {
            if (([IO.File]::Exists($path) -or [IO.Directory]::Exists($path)) -and
                ([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint)) { exit 1 }
        }
        [IO.File]::Delete($helper)
        if ([IO.Directory]::Exists($folder) -and [IO.Directory]::GetFileSystemEntries($folder).Length -eq 0) {
            [IO.Directory]::Delete($folder, $false)
        }
        exit 0
    } catch [IO.IOException], [UnauthorizedAccessException] {
        Start-Sleep -Milliseconds $delay
        $delay = [Math]::Min($delay * 2, 2000)
    }
}
exit 1";
            var info = new ProcessStartInfo(powershell, "-NoLogo -NoProfile -NonInteractive -EncodedCommand "
                + Convert.ToBase64String(Encoding.Unicode.GetBytes(script)))
                { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory };
            info.EnvironmentVariables["LAWMURF_INSTALLER_WORKER"] = helper;
            info.EnvironmentVariables["LAWMURF_INSTALLER_PID"] = workerPid.ToString(System.Globalization.CultureInfo.InvariantCulture);
            info.EnvironmentVariables["LAWMURF_INSTALLER_TICKS"] = workerTicks.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return info;
        }

        internal static void Start(string helper)
        {
            TryStart(() =>
            {
                using (var worker = Process.GetCurrentProcess())
                    return Process.Start(AfterExit(helper, Path.GetTempPath(), worker.Id, worker.StartTime.ToUniversalTime().Ticks));
            }, message => AppendLog(InstallIdentity.UserDataDirectory, message));
        }

        // Logs to the kept data folder, never into the temporary folder: a log there would stop the folder being removed.
        internal static void AppendLog(string dataDirectory, string message)
        {
            if (!Directory.Exists(dataDirectory)) return;
            string log = Path.Combine(dataDirectory, "uninstall-cleanup.log");
            InstallSafety.NoReparse(log);
            File.AppendAllText(log, DateTime.UtcNow.ToString("u") + " " + message + Environment.NewLine);
        }

        // Removes uninstall helper folders an earlier uninstall could not delete. A folder is removed only when its name is
        // exactly the helper pattern, it is old enough not to belong to an uninstall that is starting now, nothing in it is a
        // link or junction, and it holds only the helper (and the cleanup.log that 2.1.x wrote there). Returns the number removed.
        internal static int SweepStale(string tempRoot, TimeSpan minimumAge)
        {
            int removed = 0;
            string root;
            try { root = InstallSafety.Full(tempRoot); InstallSafety.NoReparse(root); }
            catch (Exception) { return 0; }
            IEnumerable<string> folders;
            try { folders = Directory.EnumerateDirectories(root, Prefix + "*").ToList(); }
            catch (Exception) { return 0; }
            foreach (string folder in folders)
            {
                try
                {
                    string name = Path.GetFileName(folder); Guid id;
                    if (!name.StartsWith(Prefix, StringComparison.Ordinal) || name.Length != Prefix.Length + 32 || !Guid.TryParseExact(name.Substring(Prefix.Length), "N", out id)) continue;
                    if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) continue;
                    if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(folder) < minimumAge) continue;
                    var entries = Directory.GetFileSystemEntries(folder);
                    if (entries.Any(entry => Directory.Exists(entry) || (File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0)) continue;
                    if (!entries.All(entry => Path.GetFileName(entry) == InstallIdentity.UninstallerFile || Path.GetFileName(entry) == "cleanup.log")) continue;
                    foreach (string entry in entries) File.Delete(entry);
                    Directory.Delete(folder, false); removed++;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return removed;
        }

        internal static void TryStart(Func<Process> launch, Action<string> log)
        {
            try
            {
                using (var cleaner = launch())
                    if (cleaner == null) throw new IOException("The cleanup process did not start.");
            }
            catch (Exception failure)
            {
                try { log("Temporary uninstaller cleanup could not start. " + failure.Message); }
                catch (Exception) { /* Cleanup and its log are optional during removal. */ }
            }
        }

        internal static void RemoveUnlaunched(string directory)
        {
            try
            {
                string helper = Path.Combine(directory, InstallIdentity.UninstallerFile);
                InstallSafety.NoReparse(helper);
                File.Delete(helper);
                if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory, false);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public sealed class InstallEngine
    {
        private readonly string root, parent;
        private readonly IInstallIntegration integration;
        public InstallEngine(string installRoot, string allowedParent, IInstallIntegration platform)
        { root = InstallSafety.Root(installRoot, allowedParent); parent = InstallSafety.Full(allowedParent); integration = platform; }
        public InstallReceipt ReadReceipt()
        {
            string file = InstallSafety.Owned(root, InstallIdentity.ReceiptFile);
            if (!File.Exists(file)) return null;
            var receipt = new JavaScriptSerializer().Deserialize<InstallReceipt>(File.ReadAllText(file, Encoding.UTF8));
            if (receipt == null || receipt.ProductId != InstallIdentity.ProductId || !String.Equals(InstallSafety.Full(receipt.Directory), root, StringComparison.OrdinalIgnoreCase) || receipt.Files == null
                || (!receipt.Files.Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(InstallIdentity.OwnedNames.Where(n => n != InstallIdentity.ReceiptFile).OrderBy(n => n, StringComparer.Ordinal))
                && !receipt.Files.Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(InstallIdentity.Receipt200Names.OrderBy(n => n, StringComparer.Ordinal))
                && !receipt.Files.Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(InstallIdentity.PreviousReceiptNames.OrderBy(n => n, StringComparer.Ordinal))
                && !receipt.Files.Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(InstallIdentity.LegacyReceiptNames.OrderBy(n => n, StringComparer.Ordinal))))
                throw new InvalidDataException("The installation receipt is invalid. No files were changed.");
            Version version; if (!System.Version.TryParse(receipt.Version, out version)) throw new InvalidDataException("Invalid installation version.");
            return receipt;
        }
        public void Install(VerifiedPayload payload, byte[] setupExecutable, InstallChoices choices, Action<string> report)
        {
            InstallSafety.Root(root, parent);
            var previous = ReadReceipt();
            if (previous == null && Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any()) throw new IOException("The installation folder contains files that do not belong to this installer. Keep them safe and use an empty installation folder.");
            if (previous != null && new Version(previous.Version) > new Version(payload.Manifest.Version)) throw new IOException("A newer version is installed. This setup will not downgrade it.");
            if (previous != null) foreach (string name in InstallIdentity.PayloadNames.Where(n => !previous.Files.Any(f => f.Name == n)))
                if (File.Exists(InstallSafety.Owned(root, name)) || Directory.Exists(InstallSafety.Owned(root, name))) throw new IOException("A newly bundled file already exists outside the previous installation receipt: " + name + ". Keep it safe before updating.");
            report("Waiting for the app to restore settings and exit…"); integration.EnsureAppClosed(root);
            InstallSafety.Root(root, parent);
            object external = integration.Capture(root);
            var before = CaptureFiles();
            string staging = Path.Combine(parent, ".LawmurfTweaks-stage-" + Guid.NewGuid().ToString("N"));
            InstallSafety.NoReparse(staging); Directory.CreateDirectory(staging);
            bool committed = false, rollbackComplete = false;
            try
            {
                report("Verifying and staging application files…");
                var files = new Dictionary<string, byte[]>(payload.Files, StringComparer.Ordinal);
                files[InstallIdentity.UninstallerFile] = setupExecutable;
                files[InstallIdentity.MarkerFile] = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(new { ProductId = InstallIdentity.ProductId, Version = payload.Manifest.Version }));
                var receipt = new InstallReceipt { ProductId = InstallIdentity.ProductId, Version = payload.Manifest.Version, Directory = root, StartMenu = choices.StartMenu, Desktop = choices.Desktop,
                    Files = files.Select(f => new PayloadFile { Name = f.Key, Length = f.Value.LongLength, Sha256 = InstallSafety.Hash(f.Value) }).ToList() };
                files[InstallIdentity.ReceiptFile] = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(receipt));
                foreach (var file in files) InstallSafety.Write(Path.Combine(staging, file.Key), file.Value);
                // A disk-backed copy also survives a failed rollback caused by a new file lock.
                foreach (var original in before.Where(p => p.Value != null)) InstallSafety.Write(Path.Combine(staging, original.Key + ".rollback"), original.Value);
                Directory.CreateDirectory(root);
                report("Installing LAWMURF Tweaks " + payload.Manifest.Version + "…");
                foreach (var file in files.Where(f => f.Key != InstallIdentity.ReceiptFile)) InstallSafety.Write(InstallSafety.Owned(root, file.Key), file.Value);
                integration.Register(root, payload.Manifest.Version, choices, payload.Bytes + setupExecutable.LongLength);
                InstallSafety.Write(InstallSafety.Owned(root, InstallIdentity.ReceiptFile), files[InstallIdentity.ReceiptFile]);
                committed = true; report("Installation complete. Your app data is preserved.");
            }
            catch (Exception error)
            {
                var failures = new List<string>();
                try { RestoreFiles(before); } catch (Exception rollback) { failures.Add(rollback.Message); }
                try { integration.Restore(root, external); } catch (Exception rollback) { failures.Add(rollback.Message); }
                rollbackComplete = failures.Count == 0;
                if (!rollbackComplete) throw new IOException(error.Message + "\nRollback needs attention. Original files remain in " + staging + ". " + String.Join(" ", failures), error);
                throw new IOException(error.Message + "\nThe previous installation was restored.", error);
            }
            finally { if (committed || rollbackComplete) CleanupStaging(staging); }
        }
        public void Uninstall(Action<string> report)
        {
            InstallSafety.Root(root, parent); var receipt = ReadReceipt();
            if (receipt == null) throw new IOException("No recognised installation was found. Nothing was removed.");
            report("Waiting for the app to restore settings and exit…"); integration.EnsureAppClosed(root);
            report("Putting back per-game graphics preferences…");
            string reverted = null;
            try { reverted = integration.RevertAppSettings(root); } catch (Exception error) { reverted = "Graphics preferences weren't put back: " + error.Message; }
            InstallSafety.Root(root, parent); object external = integration.Capture(root); var before = CaptureFiles();
            try
            {
                if (!String.IsNullOrEmpty(reverted)) report(reverted);
                report("Removing application files and shortcuts…"); integration.Remove(root);
                foreach (string name in receipt.Files.Select(f => f.Name)) File.Delete(InstallSafety.Owned(root, name));
                File.Delete(InstallSafety.Owned(root, InstallIdentity.ReceiptFile));
                if (!Directory.EnumerateFileSystemEntries(root).Any()) Directory.Delete(root, false);
                report("LAWMURF Tweaks was removed. Settings, tracked games and recovery data were kept.");
            }
            catch (Exception error)
            {
                var failures = new List<string>();
                try { RestoreFiles(before); } catch (Exception rollback) { failures.Add(rollback.Message); }
                try { integration.Restore(root, external); } catch (Exception rollback) { failures.Add(rollback.Message); }
                throw new IOException(error.Message + (failures.Count == 0 ? "\nThe installation was restored." : "\nRestoration needs attention: " + String.Join(" ", failures)), error);
            }
        }
        private Dictionary<string, byte[]> CaptureFiles()
        {
            var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (string name in InstallIdentity.OwnedNames) { string path = InstallSafety.Owned(root, name); if (Directory.Exists(path)) throw new IOException("An installation file is a directory: " + name); result[name] = File.Exists(path) ? File.ReadAllBytes(path) : null; }
            return result;
        }
        private void RestoreFiles(Dictionary<string, byte[]> files)
        {
            InstallSafety.Root(root, parent); Directory.CreateDirectory(root);
            foreach (var file in files) { string target = InstallSafety.Owned(root, file.Key); if (file.Value == null) File.Delete(target); else InstallSafety.Write(target, file.Value); }
            if (!Directory.EnumerateFileSystemEntries(root).Any()) Directory.Delete(root, false);
        }
        private static void CleanupStaging(string staging)
        {
            try
            {
                InstallSafety.NoReparse(staging);
                foreach (string name in InstallIdentity.OwnedNames)
                {
                    foreach (string suffix in new[] { "", ".rollback" }) { string file = Path.Combine(staging, name + suffix); InstallSafety.NoReparse(file); File.Delete(file); }
                }
                if (!Directory.EnumerateFileSystemEntries(staging).Any()) Directory.Delete(staging, false);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
