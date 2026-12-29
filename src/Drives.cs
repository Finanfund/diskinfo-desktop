using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace DiskInfo
{
    public static class Drives
    {
        const string Storage = @"root\Microsoft\Windows\Storage";
        const string Cim = @"root\cimv2";

        sealed class Row : Dictionary<string, object>
        {
            public Row() : base(StringComparer.OrdinalIgnoreCase) { }
            public string Text(string name) { return Convert.ToString(this[name], CultureInfo.InvariantCulture).Trim('\0', ' '); }
            public long Number(string name) { return this[name] == null ? -1 : Convert.ToInt64(this[name]); }
            public bool Off(params string[] flags) { return flags.All(name => Equals(this[name], false)); }
        }

        static List<Row> Query(string scope, string query)
        {
            var rows = new List<Row>();
            using (var search = new ManagementObjectSearcher(scope, query))
            using (var results = search.Get())
            {
                foreach (ManagementObject item in results)
                using (item)
                {
                    var row = new Row();
                    foreach (PropertyData field in item.Properties) row[field.Name] = field.Value;
                    rows.Add(row);
                }
            }
            return rows;
        }

        static List<Row> Optional(string scope, string query)
        {
            try { return Query(scope, query); }
            catch (ManagementException) { return new List<Row>(); }
            catch (UnauthorizedAccessException) { return new List<Row>(); }
            catch (COMException) { return new List<Row>(); }
        }

        static string Bus(long type)
        {
            switch (type)
            {
                case 1: return "SCSI";
                case 3: return "ATA";
                case 7: return "USB";
                case 8: return "RAID";
                case 9: return "iSCSI";
                case 10: return "SAS";
                case 11: return "SATA";
                case 12: return "SD";
                case 14: case 15: return "Virtual";
                case 16: return "Storage Spaces";
                case 17: return "NVMe";
                default: return "未知";
            }
        }

        static string Identity(Row disk)
        {
            // USB enclosures can reuse both their serial and their UniqueId across disk swaps.
            return string.Join("|", disk.Text("SerialNumber"), disk.Text("UniqueId"),
                disk.Text("Guid"), disk.Text("Signature"), disk.Text("Size")).ToUpperInvariant();
        }

        static string Letter(Row partition)
        {
            var s = partition.Text("DriveLetter").ToUpperInvariant();
            return s.Length == 1 && s[0] >= 'A' && s[0] <= 'Z' ? s + ":" : "";
        }

        static bool DataVolumesOnly(Drive drive, List<Row> partitions)
        {
            foreach (var part in partitions)
            {
                if (!part.Off("IsSystem", "IsBoot", "IsOffline")) return false;
                var type = part.Text("GptType").ToLowerInvariant();
                var paths = part["AccessPaths"] as string[] ?? new string[0];
                // A Microsoft Reserved partition has no mounted filesystem.
                if (type == "{e3c9e316-0b5c-4db8-817d-f92df00215ae}" && paths.Length == 0 && Letter(part) == "") continue;
                if (type != "{ebd0a0a2-b9e5-4433-87c0-68b6b72699c7}" && part.Number("MbrType") != 7) return false;
                var letter = Letter(part);
                if (letter == "" || !part.Off("IsHidden", "IsReadOnly", "IsShadowCopy")) return false;
                var volumes = Optional(Cim, "SELECT DriveType,DeviceID,SystemVolume,BootVolume,PageFilePresent FROM Win32_Volume WHERE DriveLetter='" + letter + "'");
                if (volumes.Count != 1 || volumes[0].Number("DriveType") != 3 ||
                    !paths.Contains(volumes[0].Text("DeviceID"), StringComparer.OrdinalIgnoreCase)) return false;
                if (!volumes[0].Off("SystemVolume", "BootVolume", "PageFilePresent"))
                {
                    drive.IsSystem = true;
                    return false;
                }
            }
            return drive.Letters.Length != 0;
        }

        public static List<Drive> Enumerate()
        {
            var disks = Optional(Storage, "SELECT * FROM MSFT_Disk");
            if (disks.Count == 0)
            {
                // A missing Storage provider should still allow a read-only inventory.
                return Query(Cim, "SELECT * FROM Win32_DiskDrive").Select(d => new Drive {
                    Index = (int)d.Number("Index"), Model = d.Text("Model"), Bus = d.Text("InterfaceType"),
                    Serial = d.Text("SerialNumber"), Firmware = d.Text("FirmwareRevision"), Size = d.Number("Size"),
                    Id = d.Text("PNPDeviceID"), Media = "未知"
                }).OrderBy(d => d.Index).ToList();
            }
            var physical = Optional(Storage, "SELECT * FROM MSFT_PhysicalDisk");
            var parts = Optional(Storage, "SELECT * FROM MSFT_Partition");
            var drives = new List<Drive>();
            foreach (var d in disks)
            {
                if (d.Number("Number") < 0 || d.Number("Number") > int.MaxValue) continue;
                var match = physical.Where(p => p.Text("DeviceId") == d.Text("Number") &&
                    p.Text("UniqueId") == d.Text("UniqueId") && p.Text("SerialNumber") == d.Text("SerialNumber") &&
                    p.Number("Size") == d.Number("Size") && p.Number("BusType") == d.Number("BusType")).ToList();
                var media = match.Count == 1 ? match[0].Number("MediaType") : -1;
                var volumes = parts.Where(p => p.Number("DiskNumber") == d.Number("Number")).ToList();
                var drive = new Drive {
                    Index = (int)d.Number("Number"), Id = Identity(d), Model = d.Text("FriendlyName"),
                    Serial = d.Text("SerialNumber"), Firmware = d.Text("FirmwareVersion"), Size = d.Number("Size"),
                    Bus = Bus(d.Number("BusType")), IsHdd = media == 3,
                    Media = media == 3 ? "HDD" : media == 4 ? "SSD" : media == 5 ? "SCM" : "未知",
                    Letters = string.Join(" ", volumes.Select(Letter).Where(s => s != "").OrderBy(s => s)),
                    IsSystem = !d.Off("IsSystem", "IsBoot", "BootFromDisk") || volumes.Any(p => !p.Off("IsSystem", "IsBoot"))
                };
                Guid guid;
                bool identified = (Guid.TryParse(d.Text("Guid"), out guid) && guid != Guid.Empty) || d.Number("Signature") > 0;
                // USB bridges sometimes report MediaType=0 even when SAT exposes
                // the actual spindle speed. Verify volume safety independently.
                drive.VerifiedDataDisk = match.Count == 1 && (media == 3 || media == 0) &&
                    !drive.IsSystem && identified && drive.Size > 0 &&
                    drive.Serial != "" && d.Text("UniqueId") != "" && disks.Count(x => Identity(x) == drive.Id) == 1 &&
                    (drive.Bus == "USB" || drive.Bus == "SATA" || drive.Bus == "ATA") &&
                    d.Off("IsOffline", "IsReadOnly", "IsClustered", "IsHighlyAvailable", "IsScaleOut") &&
                    d.Number("HealthStatus") == 0 && match[0].Number("HealthStatus") == 0 &&
                    volumes.Count == d.Number("NumberOfPartitions") && DataVolumesOnly(drive, volumes);
                drive.CanControl = drive.IsHdd && drive.VerifiedDataDisk;
                drives.Add(drive);
            }
            return drives.OrderBy(d => d.Index).ToList();
        }

        internal sealed class Activity
        {
            public string Name;
            public long Read, Written, Reads, Writes, Queue, Timestamp;
        }

        internal static int DiskNumber(string name)
        {
            int number;
            return int.TryParse((name ?? "").Split(' ')[0], NumberStyles.None, CultureInfo.InvariantCulture, out number) ? number : -1;
        }

        // Raw "Persec" fields are cumulative counters. Do not open disks or query volumes on this path.
        static Dictionary<int, Activity> Snapshot()
        {
            var rows = Query(Cim, "SELECT Name,DiskReadBytesPersec,DiskWriteBytesPersec,DiskReadsPersec,DiskWritesPersec,CurrentDiskQueueLength,Timestamp_Sys100NS FROM Win32_PerfRawData_PerfDisk_PhysicalDisk");
            var result = new Dictionary<int, Activity>();
            foreach (var r in rows)
            {
                var name = r.Text("Name");
                var index = DiskNumber(name);
                if (index < 0) continue;
                result.Add(index, new Activity { Name = name, Read = r.Number("DiskReadBytesPersec"),
                    Written = r.Number("DiskWriteBytesPersec"), Reads = r.Number("DiskReadsPersec"),
                    Writes = r.Number("DiskWritesPersec"), Queue = r.Number("CurrentDiskQueueLength"),
                    Timestamp = r.Number("Timestamp_Sys100NS") });
            }
            return result;
        }

        public static Dictionary<int, Counters> Traffic()
        {
            return Snapshot().Where(p => p.Value.Read >= 0 && p.Value.Written >= 0)
                .ToDictionary(p => p.Key, p => new Counters { ReadBytes = p.Value.Read, WriteBytes = p.Value.Written });
        }

        internal static bool Idle(Activity a, Activity b)
        {
            return a != null && b != null && a.Name == b.Name && a.Queue == 0 && b.Queue == 0 &&
                a.Timestamp > 0 && b.Timestamp - a.Timestamp >= 2 * TimeSpan.TicksPerSecond &&
                a.Read >= 0 && a.Written >= 0 && a.Reads >= 0 && a.Writes >= 0 &&
                a.Read == b.Read && a.Written == b.Written && a.Reads == b.Reads && a.Writes == b.Writes;
        }

        internal static bool Allowed(Drive d)
        {
            return d != null && d.Index >= 0 && d.CanControl && d.IsHdd && !d.IsSystem &&
                !string.IsNullOrWhiteSpace(d.Id) && !string.IsNullOrWhiteSpace(d.Serial) &&
                (d.Bus == "USB" || d.Bus == "SATA" || d.Bus == "ATA");
        }

        static bool AtaPath(Drive d, SmartData info)
        {
            return info.DeviceType == "sat" || info.DeviceType == "sat,12" || info.DeviceType == "sat,16" ||
                ((d.Bus == "ATA" || d.Bus == "SATA") && info.DeviceType == "ata");
        }

        static bool PositiveRpm(SmartData info) => info.Rpm >= 0x401 && info.Rpm < 0xffff;
        static bool Rotating(SmartData info) => PositiveRpm(info) || (info.Rpm == null && info.MechanicalCounters);

        internal static void ApplyMedia(Drive d, SmartData info)
        {
            if (d.Bus == "NVMe" || d.Media == "SCM" || !AtaPath(d,info)) return;
            if (info.Rpm == 0)
            {
                d.Media = "SSD"; d.IsHdd = d.CanControl = false;
            }
            else if (d.Media == "未知" && Rotating(info))
            {
                d.Media = "HDD"; d.IsHdd = true; d.CanControl = d.VerifiedDataDisk;
            }
        }

        internal static void RestorePausedMedia(Drive d)
        {
            // The pause was saved only after an explicit HDD standby request.
            // Restore the read-only wake control without probing a sleeping disk.
            if (d.Media == "未知" && d.VerifiedDataDisk)
            {
                d.Media = "HDD"; d.IsHdd = d.CanControl = true;
            }
        }

        internal static bool SameAta(Drive d, SmartData old, SmartData now)
        {
            return Allowed(d) && old != null && now != null && !string.IsNullOrWhiteSpace(old.Serial) &&
                !string.IsNullOrWhiteSpace(old.Model) && now.Model == old.Model && now.Serial == old.Serial &&
                PositiveRpm(old) && now.Rpm == old.Rpm && now.DeviceType == old.DeviceType && AtaPath(d,now);
        }

        public static string Standby(Drive drive, SmartData last)
        {
            if (!SameAta(drive, last, last)) return "仅支持已确认序列号和转速的非系统 ATA 机械硬盘。";
            Activity before, after;
            if (!Snapshot().TryGetValue(drive.Index, out before) || before.Queue != 0)
                return "磁盘忙或缺少 I/O 计数，已取消待机。";
            Thread.Sleep(2200);
            if (!Snapshot().TryGetValue(drive.Index, out after) || !Idle(before, after))
                return "检测到读写或计数异常，已取消待机。";
            // Recheck Windows and ATA identities near dispatch, after the idle observation window.
            var target = Enumerate().SingleOrDefault(d => d.Index == drive.Index);
            if (target == null || !target.VerifiedDataDisk || target.Id != drive.Id ||
                target.Letters != drive.Letters || target.Bus != drive.Bus)
                return "磁盘身份或卷状态已变更，请重新检测。";
            var current = Smart.Read(target);
            ApplyMedia(target,current);
            if (!SameAta(target, last, current)) return "无法确认硬盘序列号、型号或转速，已取消待机。";
            if (!Present(target) || !Snapshot().TryGetValue(target.Index, out after) || !Idle(before, after))
                return "检测到读写、设备变化或计数异常，已取消待机。";
            return Smart.StandbyCommand(target, current.DeviceType);
        }

        static bool Present(Drive drive)
        {
            var rows = Query(Storage, "SELECT * FROM MSFT_Disk WHERE Number=" + drive.Index);
            return rows.Count == 1 && Identity(rows[0]) == drive.Id &&
                rows[0].Off("IsBoot", "IsSystem", "BootFromDisk", "IsOffline", "IsReadOnly", "IsClustered");
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
            uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool ReadFile(SafeFileHandle handle, IntPtr buffer, int count, out int read, IntPtr overlapped);

        // A data read is reserved for an explicit resume after a manual stop.
        internal static string WakeManually(Drive drive)
        {
            if (!Allowed(drive) || !Present(drive)) return "无法确认目标为可控的非系统机械硬盘。";
            // GENERIC_READ, share read/write, OPEN_EXISTING, FILE_FLAG_NO_BUFFERING.
            using (var file = CreateFile(@"\\.\PhysicalDrive" + drive.Index, 0x80000000, 3, IntPtr.Zero, 3, 0x20000000, IntPtr.Zero))
            {
                if (file.IsInvalid) return "无法只读打开硬盘，请检查管理员权限。" + new Win32Exception(Marshal.GetLastWin32Error()).Message;
                if (!Present(drive)) return "设备已变更，已取消读取。";
                const int size = 4096;
                var memory = Marshal.AllocHGlobal(size * 2);
                try
                {
                    var aligned = new IntPtr((memory.ToInt64() + size - 1) & ~(size - 1L));
                    int read;
                    if (!ReadFile(file, aligned, size, out read, IntPtr.Zero))
                        return "硬盘读取失败。" + new Win32Exception(Marshal.GetLastWin32Error()).Message;
                    return read == size ? null : "硬盘读取不完整。";
                }
                finally { Marshal.FreeHGlobal(memory); }
            }
        }
    }
}
