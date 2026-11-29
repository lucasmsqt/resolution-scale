using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace TelaUtil
{
    public sealed class Profile
    {
        public string Device { get; set; }
        public string MonitorId { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int Hz { get; set; }
        public string CreatedUtc { get; set; }
        public string Vendor { get; set; }
        public override string ToString() { return Width + " × " + Height + " · " + Hz + " Hz"; }
    }
    public sealed class Recovery
    {
        public string Token { get; set; }
        public string Device { get; set; }
        public string MonitorId { get; set; }
        public DevMode Original { get; set; }
        public DevMode Registry { get; set; }
        public long DeadlineUtcTicks { get; set; }
        public LayoutSnapshot Layout { get; set; }
        public bool LayoutTrial { get; set; }
        public uint? NvidiaDisplayId { get; set; }
        public int NvidiaWidth { get; set; }
        public int NvidiaHeight { get; set; }
        public int NvidiaHz { get; set; }
    }
    public static class Storage
    {
        public static readonly string DirectoryPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TelaUtil");
        public static string RecoveryPath { get { return Path.Combine(DirectoryPath, "recovery.json"); } }
        public static string ProfilesPath { get { return Path.Combine(DirectoryPath, "profiles.json"); } }
        public static T Read<T>(string path) { return new JavaScriptSerializer().Deserialize<T>(File.ReadAllText(path)); }
        public static void Write<T>(string path, T value)
        {
            Directory.CreateDirectory(DirectoryPath);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temp, new JavaScriptSerializer().Serialize(value));
            if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
        }
        public static List<Profile> Profiles() { return File.Exists(ProfilesPath) ? Read<List<Profile>>(ProfilesPath) : new List<Profile>(); }
        public static void Log(string message)
        {
            try { Directory.CreateDirectory(DirectoryPath); File.AppendAllText(Path.Combine(DirectoryPath, "log.txt"), DateTime.Now.ToString("s") + " " + message + Environment.NewLine); } catch { }
        }
    }
}
