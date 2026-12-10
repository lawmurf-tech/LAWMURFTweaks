using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace LawmurfTweaks
{
    // One selectable service control. A single Windows service is selected by its own name. An updater
    // group is selected by its key and matches only services with the vendor's exact names, or a vendor
    // prefix followed by a version number, whose program sits in that vendor's Program Files folder.
    public sealed class ServiceTarget
    {
        public string Key { get; internal set; }
        public string Title { get; internal set; }
        public string DisplayName { get; internal set; }
        public string Impact { get; internal set; }
        public string Reason { get; internal set; }
        public string SourceUrl { get; internal set; }
        internal string[] Names = new string[0];
        internal string[] Prefixes = new string[0];
        internal string[] Folders; // relative to Program Files or Program Files (x86); null for single Windows services
        public bool IsGroup { get { return Folders != null; } }
    }

    public static class ServiceTargets
    {
        private const string WindowsServicesSource = "https://learn.microsoft.com/en-us/windows/iot/iot-enterprise/optimize/services";
        private static readonly Regex VersionSuffix = new Regex(@"^[0-9]+(\.[0-9]+)*$", RegexOptions.CultureInvariant);

        public static readonly List<ServiceTarget> All = new List<ServiceTarget> {
            Single("WSearch", "File and email indexing pause; searches may be slower or incomplete.",
                "Pause active file/email indexing that can compete with game CPU and storage reads; idle indexing has little effect.", WindowsServicesSource),
            Single("DiagTrack", "Connected User Experiences background collection pauses.",
                "Pause active diagnostic collection that can compete for CPU and storage bandwidth; idle collection has little effect.", WindowsServicesSource),
            Single("DoSvc", "Windows and Store update downloads, and uploads to other PCs, pause until restore.",
                "Delivery Optimization can download updates and upload them to other PCs in the background, using network bandwidth and disk during play. Nothing changes when it's idle.",
                "https://learn.microsoft.com/en-us/windows/deployment/do/waas-delivery-optimization"),
            Single("BITS", "Background downloads that apps queue with Windows pause and continue after restore.",
                "Background Intelligent Transfer runs queued downloads for Windows and apps, which can share network bandwidth and disk with the game. Queued jobs continue after restore.",
                "https://learn.microsoft.com/en-us/windows/win32/bits/background-intelligent-transfer-service-portal"),
            Group("updater-edge", "Pause Microsoft Edge updater", "Microsoft Edge updater",
                "Edge (and WebView2) update checks and downloads pause until restore.",
                "Edge's updater can download and install updates in the background, using network bandwidth, disk and CPU during play. It usually runs only briefly; if it isn't running, nothing changes.",
                "https://learn.microsoft.com/en-us/deployedge/microsoft-edge-update-policies",
                new[] { "edgeupdate", "edgeupdatem" }, new string[0], new[] { @"Microsoft\EdgeUpdate" }),
            Group("updater-google", "Pause Google updater", "Google updater",
                "Chrome and other Google app update checks and downloads pause until restore.",
                "Google's updater can download and install Chrome updates in the background, using network bandwidth, disk and CPU during play. It usually runs only briefly; if it isn't running, nothing changes.",
                "https://support.google.com/chrome/a/answer/6350036",
                new[] { "gupdate", "gupdatem" }, new[] { "GoogleUpdaterService", "GoogleUpdaterInternalService" }, new[] { @"Google\GoogleUpdater", @"Google\Update" }),
            Group("updater-mozilla", "Pause Mozilla Maintenance Service", "Mozilla Maintenance Service",
                "Firefox and Thunderbird background updates wait until restore.",
                "Mozilla's maintenance service installs Firefox and Thunderbird updates in the background, using disk and CPU. It usually runs only briefly; if it isn't running, nothing changes.",
                "https://support.mozilla.org/kb/what-mozilla-maintenance-service",
                new[] { "MozillaMaintenance" }, new string[0], new[] { "Mozilla Maintenance Service" }),
            Group("updater-adobe", "Pause Adobe Acrobat updater", "Adobe Acrobat updater",
                "Acrobat and Reader update checks and downloads pause until restore.",
                "Adobe's updater can download and install Acrobat or Reader updates in the background, using network bandwidth, disk and CPU. It usually runs only briefly; if it isn't running, nothing changes.",
                "https://www.adobe.com/devnet-docs/acrobatetk/tools/AdminGuide/updates.html",
                new[] { "AdobeARMservice" }, new string[0], new[] { @"Common Files\Adobe\ARM" })
        };

        // Replaceable so tests never depend on the services installed on the test PC.
        internal static Func<IEnumerable<string>> InstalledServices = ReadInstalledServices;
        internal static Func<string, string> ImagePath = ReadImagePath;
        internal static Func<IEnumerable<string>> ProgramFilesRoots = DefaultProgramFilesRoots;

        private static ServiceTarget Single(string name, string impact, string reason, string source)
        {
            string display = WindowsTweaks.AllowedServices[name];
            return new ServiceTarget { Key = name, Title = "Pause " + display, DisplayName = display, Impact = impact, Reason = reason, SourceUrl = source, Names = new[] { name } };
        }
        private static ServiceTarget Group(string key, string title, string display, string impact, string reason, string source, string[] names, string[] prefixes, string[] folders)
        { return new ServiceTarget { Key = key, Title = title, DisplayName = display, Impact = impact, Reason = reason, SourceUrl = source, Names = names, Prefixes = prefixes, Folders = folders }; }

        public static ServiceTarget Find(string key)
        { return All.FirstOrDefault(t => String.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase)); }

        // The updater group a real service name belongs to, by name only.
        public static ServiceTarget GroupFor(string serviceName)
        {
            if (String.IsNullOrEmpty(serviceName)) return null;
            return All.FirstOrDefault(t => t.IsGroup && NameMatches(t, serviceName));
        }

        internal static bool NameMatches(ServiceTarget target, string serviceName)
        {
            if (target.Names.Contains(serviceName, StringComparer.OrdinalIgnoreCase)) return true;
            foreach (string prefix in target.Prefixes)
                if (serviceName.Length > prefix.Length && serviceName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && VersionSuffix.IsMatch(serviceName.Substring(prefix.Length))) return true;
            return false;
        }

        // True when the service's program is inside one of the vendor's folders. A missing, unreadable or
        // unusual image path is treated as not matching, so the service is left alone.
        internal static bool ProgramInVendorFolder(ServiceTarget target, string serviceName)
        {
            string program;
            try { program = ProgramFromImagePath(ImagePath(serviceName)); }
            catch (Exception) { return false; }
            if (program == null) return false;
            foreach (string root in ProgramFilesRoots())
                foreach (string folder in target.Folders)
                {
                    string expected;
                    try { expected = Path.GetFullPath(Path.Combine(root, folder)).TrimEnd('\\') + "\\"; }
                    catch (Exception) { continue; }
                    if (program.StartsWith(expected, StringComparison.OrdinalIgnoreCase)) return true;
                }
            return false;
        }

        internal static string ProgramFromImagePath(string imagePath)
        {
            if (String.IsNullOrWhiteSpace(imagePath)) return null;
            string value = Environment.ExpandEnvironmentVariables(imagePath.Trim());
            string program;
            if (value.StartsWith("\"", StringComparison.Ordinal))
            {
                int end = value.IndexOf('"', 1);
                if (end <= 1) return null;
                program = value.Substring(1, end - 1);
            }
            else
            {
                int exe = value.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                if (exe < 0) return null;
                program = value.Substring(0, exe + 4);
            }
            if (!Path.IsPathRooted(program) || !program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
            return Path.GetFullPath(program);
        }

        // The real service names to pause for one selected control.
        public static IList<string> Resolve(string key)
        {
            var target = Find(key);
            if (target == null || !target.IsGroup) return new List<string> { key };
            IEnumerable<string> installed;
            try { installed = InstalledServices().ToList(); }
            catch (Exception) { return new List<string>(); }
            return installed.Where(name => NameMatches(target, name) && ProgramInVendorFolder(target, name))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // Whether a real service name may be stopped by a boost.
        public static bool CanPause(string serviceName)
        {
            if (String.IsNullOrEmpty(serviceName)) return false;
            if (String.Equals(serviceName, "wuauserv", StringComparison.OrdinalIgnoreCase) || All.Any(t => !t.IsGroup && String.Equals(t.Key, serviceName, StringComparison.OrdinalIgnoreCase))) return true;
            var group = GroupFor(serviceName);
            return group != null && ProgramInVendorFolder(group, serviceName);
        }

        // Whether a recorded service may be started again. Recovery only starts a service the boost stopped,
        // so a name match is enough here (the vendor may have updated its program since).
        public static bool CanRestore(string serviceName)
        {
            if (String.IsNullOrEmpty(serviceName)) return false;
            return WindowsTweaks.AllowedServices.ContainsKey(serviceName) || String.Equals(serviceName, "wuauserv", StringComparison.OrdinalIgnoreCase)
                || String.Equals(serviceName, "SysMain", StringComparison.OrdinalIgnoreCase) || GroupFor(serviceName) != null;
        }

        public static string DisplayName(string serviceName)
        {
            string name;
            if (serviceName != null && WindowsTweaks.AllowedServices.TryGetValue(serviceName, out name)) return name;
            var group = GroupFor(serviceName);
            return group != null ? group.DisplayName : null;
        }

        public static string Availability(string key)
        {
            var target = Find(key);
            if (target == null || !target.IsGroup) return WindowsTweaks.GetServiceAvailability(key);
            IEnumerable<string> installed;
            try { installed = InstalledServices().ToList(); }
            catch (Exception) { return "Unavailable"; }
            return installed.Any(name => NameMatches(target, name)) ? "Available" : "Not installed";
        }

        private static IEnumerable<string> ReadInstalledServices()
        {
            var names = new List<string>();
            foreach (var service in ServiceController.GetServices()) using (service) names.Add(service.ServiceName);
            return names;
        }

        private static string ReadImagePath(string serviceName)
        {
            if (serviceName.IndexOfAny(new[] { '\\', '/' }) >= 0) return null;
            using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + serviceName))
                return key == null ? null : key.GetValue("ImagePath", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
        }

        private static IEnumerable<string> DefaultProgramFilesRoots()
        {
            var roots = new List<string>();
            foreach (var folder in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
            {
                string path = Environment.GetFolderPath(folder);
                if (!String.IsNullOrEmpty(path) && !roots.Contains(path, StringComparer.OrdinalIgnoreCase)) roots.Add(path);
            }
            // A 64-bit app sees the 64-bit Program Files above; also include it explicitly for 32-bit test runs.
            string native = Environment.GetEnvironmentVariable("ProgramW6432");
            if (!String.IsNullOrEmpty(native) && !roots.Contains(native, StringComparer.OrdinalIgnoreCase)) roots.Add(native);
            return roots;
        }
    }
}
