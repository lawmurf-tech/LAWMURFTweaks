using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace LawmurfTweaks
{
    public sealed class Storage
    {
        public string DirectoryPath { get; private set; }
        private readonly object gate = new object();
        public Storage(string directory) { DirectoryPath = Path.GetFullPath(directory); Directory.CreateDirectory(DirectoryPath); }
        public string FilePath(string name) { return Path.Combine(DirectoryPath, name); }
        public bool Exists(string name) { return File.Exists(FilePath(name)); }
        public static string Hash(byte[] bytes) { using (var sha = System.Security.Cryptography.SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", ""); }
        public T Read<T>(string name, Func<T> fallback)
        {
            lock (gate)
            {
                if (!Exists(name)) return fallback();
                try { return new JavaScriptSerializer().Deserialize<T>(File.ReadAllText(FilePath(name), Encoding.UTF8)); }
                catch (Exception e) { throw new InvalidDataException("Cannot read " + name + ". The original file has been preserved. " + e.Message, e); }
            }
        }
        public void Write<T>(string name, T value)
        {
            lock (gate)
            {
                string target = FilePath(name), temp = target + ".tmp";
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                { writer.Write(new JavaScriptSerializer().Serialize(value)); writer.Flush(); stream.Flush(true); }
                if (File.Exists(target)) File.Replace(temp, target, null); else File.Move(temp, target);
            }
        }
        public void Delete(string name) { lock (gate) { if (Exists(name)) File.Delete(FilePath(name)); } }
        public void Log(string message)
        {
            lock (gate)
            {
                try
                {
                    string path = FilePath("activity.log");
                    if (File.Exists(path) && new FileInfo(path).Length > 1024 * 1024) File.WriteAllText(path, "");
                    File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (System.Security.SecurityException) { }
            }
        }
        public string[] RecentActivity()
        {
            try { return Exists("activity.log") ? File.ReadAllLines(FilePath("activity.log")).Reverse().Take(100).ToArray() : new string[0]; }
            catch (IOException) { return new string[0]; }
        }
    }
}
