using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace DiskInfo
{
    internal sealed class Preferences
    {
        internal static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiskInfoDesktop");
        const int DefaultMinutes = 10;
        public int Minutes = DefaultMinutes;
        public bool Light, ShowSerial;
        public bool Tray = true;
        // Round-trip legacy choices for rollback. They never trigger disk I/O.
        public List<string> Keep = new List<string>();
        public List<string> KeepDisabled = new List<string>();
        public List<string> Paused = new List<string>();
        public static Preferences Load(string path)
        {
            if (!File.Exists(path)) return new Preferences();
            var p = new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(path));
            if (p == null || p.Paused == null || p.Keep == null || p.KeepDisabled == null)
                throw new InvalidDataException("设置文件异常，为保护待机硬盘，已停止自动刷新。");
            if (p.Minutes < 1 || p.Minutes > 60) p.Minutes = DefaultMinutes;
            return p;
        }
        public void Save(string path)
        {
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temp, new JavaScriptSerializer().Serialize(this));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        public static void Enable(List<string> list, string id, bool enable)
        {
            list.RemoveAll(i => i == id);
            if (enable) list.Add(id);
        }
        // Force refresh never bypasses a manual pause, even after a process restart.
        public bool ShouldPoll(Drive disk) => !Paused.Contains(disk.Id);
    }
}
