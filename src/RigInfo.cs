using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using Microsoft.Win32;

namespace LawmurfTweaks
{
    public sealed class RigSection
    {
        public string Title { get; set; }
        public List<string> Lines { get; set; }
        public RigSection(string title) { Title = title; Lines = new List<string>(); }
    }
    public sealed class RigInfo
    {
        public string CpuName { get; set; }
        public string GpuName { get; set; }
        public List<RigSection> Sections { get; private set; }
        public List<string> Notes { get; private set; }
        public RigInfo() { Sections = new List<RigSection>(); Notes = new List<string>(); }
        public string Report()
        {
            var text = new StringBuilder("LAWMURF TWEAKS — MY RIG\r\n" + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "\r\n");
            foreach (var section in Sections) { text.AppendLine("\r\n" + section.Title); foreach (var line in section.Lines) text.AppendLine("  " + line); }
            if (Notes.Count > 0) { text.AppendLine("\r\nDetection notes"); foreach (string note in Notes) text.AppendLine("  " + note); }
            return text.ToString();
        }
        private static string Read(RegistryKey root, string path, string name, string fallback = "Not reported")
        { try { using (var key = root.OpenSubKey(path)) return key == null ? fallback : Convert.ToString(key.GetValue(name, fallback)).Trim(); } catch { return fallback; } }
        private static List<Dictionary<string, object>> Query(string text)
        {
            var result = new List<Dictionary<string, object>>();
            using (var search = new ManagementObjectSearcher("root\\CIMV2", text))
            {
                search.Options.Timeout = TimeSpan.FromSeconds(3);
                using (var rows = search.Get()) foreach (ManagementObject row in rows) using (row)
                { var values = new Dictionary<string, object>(); foreach (var prop in row.Properties) values[prop.Name] = prop.Value; result.Add(values); }
            }
            return result;
        }
        private static string Value(Dictionary<string, object> row, string name)
        { object value; return row.TryGetValue(name, out value) && value != null ? Convert.ToString(value, CultureInfo.InvariantCulture) : "Not reported"; }
        public static RigInfo Scan()
        {
            var rig = new RigInfo(); var sample = new Telemetry().Read();
            rig.CpuName = Read(Registry.LocalMachine, @"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString");
            var cpu = new RigSection("Processor"); cpu.Lines.Add(rig.CpuName); cpu.Lines.Add(Environment.ProcessorCount + " logical processors"); rig.Sections.Add(cpu);
            try
            {
                foreach (var row in Query("SELECT Name,NumberOfCores,NumberOfLogicalProcessors,MaxClockSpeed FROM Win32_Processor"))
                    cpu.Lines.Add(Value(row, "NumberOfCores") + " cores / " + Value(row, "NumberOfLogicalProcessors") + " threads · Rated maximum " + Value(row, "MaxClockSpeed") + " MHz");
            }
            catch { rig.Notes.Add("CPU detail query unavailable; processor name comes from Windows hardware information."); }
            var gpu = new RigSection("Graphics"); var adapters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                if (root != null) foreach (string sub in root.GetSubKeyNames().Where(n => n.Length == 4 && n.All(Char.IsDigit))) using (var key = root.OpenSubKey(sub))
                {
                    if (key == null) continue; string name = Convert.ToString(key.GetValue("DriverDesc", "")); if (String.IsNullOrWhiteSpace(name) || !adapters.Add(name)) continue;
                    if (String.IsNullOrEmpty(rig.GpuName)) rig.GpuName = name; gpu.Lines.Add(name);
                    object memory = key.GetValue("HardwareInformation.qwMemorySize", null);
                    if (memory != null)
                    {
                        try { ulong bytes = memory is byte[] ? BitConverter.ToUInt64((byte[])memory, 0) : Convert.ToUInt64(memory); if (bytes > 0) gpu.Lines.Add((bytes / 1073741824.0).ToString("0.0") + " GB reported adapter memory"); } catch { }
                    }
                    gpu.Lines.Add("Windows driver " + Convert.ToString(key.GetValue("DriverVersion", "Not reported")));
                }
            }
            catch { }
            try
            {
                foreach (var row in Query("SELECT Name,DriverVersion,DriverDate FROM Win32_VideoController"))
                {
                    string name = Value(row, "Name"); if (adapters.Add(name)) { gpu.Lines.Add(name); gpu.Lines.Add("Windows driver " + Value(row, "DriverVersion")); if (String.IsNullOrEmpty(rig.GpuName)) rig.GpuName = name; }
                }
            }
            catch { rig.Notes.Add("Detailed graphics query unavailable. Registry adapters may include disconnected devices."); }
            if (gpu.Lines.Count == 0) gpu.Lines.Add("No adapter details accessible in this Windows session."); rig.Sections.Add(gpu);
            var ram = new RigSection("Memory"); ram.Lines.Add((sample.TotalMemoryMb / 1024).ToString("0.0") + " GB usable physical RAM");
            try
            {
                foreach (var row in Query("SELECT Capacity,ConfiguredClockSpeed,Speed,Manufacturer,PartNumber,DeviceLocator FROM Win32_PhysicalMemory"))
                {
                    double capacity; Double.TryParse(Value(row, "Capacity"), out capacity);
                    string speed = Value(row, "ConfiguredClockSpeed"); if (speed == "0" || speed == "Not reported") speed = Value(row, "Speed");
                    ram.Lines.Add(Value(row, "DeviceLocator") + ": " + (capacity / 1073741824.0).ToString("0") + " GB · configured speed " + speed + " · " + Value(row, "Manufacturer") + " " + Value(row, "PartNumber").Trim());
                }
            }
            catch { rig.Notes.Add("RAM module/clock details unavailable. Usable capacity is read directly from Windows."); }
            rig.Sections.Add(ram);
            var board = new RigSection("Motherboard & firmware");
            board.Lines.Add(Read(Registry.LocalMachine, @"HARDWARE\DESCRIPTION\System\BIOS", "BaseBoardManufacturer") + " " + Read(Registry.LocalMachine, @"HARDWARE\DESCRIPTION\System\BIOS", "BaseBoardProduct"));
            board.Lines.Add("BIOS " + Read(Registry.LocalMachine, @"HARDWARE\DESCRIPTION\System\BIOS", "BIOSVersion"));
            try { foreach (var row in Query("SELECT Manufacturer,Product FROM Win32_BaseBoard")) board.Lines.Add(Value(row, "Manufacturer") + " " + Value(row, "Product")); }
            catch { }
            rig.Sections.Add(board);
            var storage = new RigSection("Storage");
            foreach (var drive in DriveInfo.GetDrives())
            {
                try { if (drive.IsReady && drive.DriveType == DriveType.Fixed) storage.Lines.Add(drive.Name + "  " + (drive.TotalSize / 1073741824.0).ToString("0.0") + " GB total · " + (drive.AvailableFreeSpace / 1073741824.0).ToString("0.0") + " GB free · " + drive.DriveFormat); } catch { }
            }
            try { foreach (var row in Query("SELECT Model,Size,InterfaceType FROM Win32_DiskDrive")) { double size; Double.TryParse(Value(row, "Size"), out size); storage.Lines.Add(Value(row, "Model") + " · " + (size / 1073741824.0).ToString("0.0") + " GB · " + Value(row, "InterfaceType")); } }
            catch { rig.Notes.Add("Physical drive model query unavailable; volume capacities are still shown."); }
            rig.Sections.Add(storage);
            var displays = new RigSection("Displays");
            foreach (var screen in System.Windows.Forms.Screen.AllScreens)
            { int hz = DisplayRefresh.Read(screen.DeviceName); displays.Lines.Add(screen.DeviceName + (screen.Primary ? " (primary)" : "") + " · " + screen.Bounds.Width + " × " + screen.Bounds.Height + (hz > 1 ? " · " + hz + " Hz" : "")); }
            rig.Sections.Add(displays);
            var os = new RigSection("Windows & session");
            const string nt = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
            string build = Read(Registry.LocalMachine, nt, "CurrentBuildNumber"); int buildNumber; Int32.TryParse(build, out buildNumber);
            string product = Read(Registry.LocalMachine, nt, "ProductName"); if (buildNumber >= 22000) product = product.Replace("Windows 10", "Windows 11");
            os.Lines.Add(product + " " + Read(Registry.LocalMachine, nt, "DisplayVersion") + " · Build " + build + "." + Read(Registry.LocalMachine, nt, "UBR"));
            os.Lines.Add((Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit") + " Windows · " + (WindowsTweaks.IsAdministrator ? "Administrator session" : "Standard user session"));
            try { os.Lines.Add("Power plan: " + WindowsSystem.PowerName(new WindowsSystem().GetPowerScheme())); } catch { os.Lines.Add("Power plan not accessible"); }
            rig.Sections.Add(os); return rig;
        }
    }
    internal static class DisplayRefresh
    {
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private struct Mode
        {
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
            public ushort SpecVersion, DriverVersion, Size, Extra; public uint Fields; public int X, Y; public uint Orientation, FixedOutput;
            public short Color, Duplex, Resolution, TTOption, Collate;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 32)] public string Form;
            public ushort LogPixels; public uint BitsPerPel, Width, Height, Flags, Frequency, ICMMethod, ICMIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
        }
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern bool EnumDisplaySettings(string device, int number, ref Mode mode);
        public static int Read(string device) { var mode = new Mode { Size = (ushort)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Mode)) }; return EnumDisplaySettings(device, -1, ref mode) ? (int)mode.Frequency : 0; }
    }
}
