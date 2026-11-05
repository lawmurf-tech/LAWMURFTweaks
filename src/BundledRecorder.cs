using System;
using System.IO;

namespace LawmurfTweaks
{
    public static class BundledRecorder
    {
        public const string Version = "2.6.0";
        public const string Sha256 = "B2A706BC6AD475749E3B7E3409263AA1E6906D45BDCF993F6DBC0F660188F1AF";
        public static string Resolve()
        {
            string path = Path.Combine(Path.GetDirectoryName(typeof(BundledRecorder).Assembly.Location), "PresentMon.exe");
            if (!File.Exists(path)) throw new FileNotFoundException("The included FPS recorder is missing. Repair or reinstall LAWMURF Tweaks.");
            if (!String.Equals(Storage.Hash(File.ReadAllBytes(path)), Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The included FPS recorder failed its integrity check. Repair or reinstall LAWMURF Tweaks.");
            return path;
        }
    }
}
