using System;
using System.IO;
using System.Linq;

namespace DiskInfo
{
    public static class HistoryTests
    {
        private static void Require(bool ok, string name)
        {
            if (!ok) throw new Exception("History: " + name);
        }

        private static Counters C(long r, long w) => new Counters { ReadBytes = r, WriteBytes = w };

        public static void Run()
        {
            string path = Path.Combine(Path.GetTempPath(), "历史-" + Guid.NewGuid().ToString("N") + ".db");
            const string id = "盘' OR 1=1 --";
            var t = new DateTime(2026, 11, 1, 5, 59, 30, DateTimeKind.Utc);
            try
            {
                using (var h = new History(path))
                {
                    Require(h.Query(id, t, t.AddHours(1), 10).Count == 0, "empty");
                    Require(h.Append(id, t, 40, C(10, 12), 60).ReadBytes == null, "baseline");
                    h.Append("other", t, 10, C(0, 0), 60);
                    var a = h.Append(id, t.AddSeconds(30), null, C(310, 12), 30);
                    Require(a.ReadBps == 10 && a.WriteBps == 0, "true zero");
                    h.Append(id, t.AddSeconds(120), 44, C(2110, 912), 90);
                    h.Append(id, t.AddSeconds(180), null, C(2110, 1512), 60);
                    var data = h.Query(id, t.AddSeconds(-1), t.AddSeconds(180), 540, 120);
                    Require(data.Count == 4 && data[1].Temperature == null && data[1].Utc.Kind == DateTimeKind.Utc,
                        "sparse samples and disk isolation");
                    Require(data[2].ReadBps == 17.5 && data[2].WriteBytes == 900, "weighted smoothing");
                    Require(data[3].ReadBps == 12 && data[3].WriteBps == 10, "sliding window");
                    var bucket = h.Query(id, t.AddSeconds(-1), t.AddSeconds(180), 1).Single();
                    Require(bucket.Temperature == 42 && bucket.ReadBytes == 2100 && bucket.WriteBytes == 1500 &&
                        bucket.ReadBps == 2100d / 180, "bucket totals");
                    Require(h.Query(id, t.AddSeconds(60), t.AddSeconds(120), 1).Single().ReadBytes == null, "partial");
                    Require(h.Append(id, t.AddSeconds(240), 45, C(1, 1800), 60).WriteBytes == null, "reset");
                    h.Break(id);
                    Require(h.Append(id, t.AddSeconds(300), null, C(30, 2000), 60).ReadBytes == null, "standby");
                    h.Append(id, t.AddSeconds(360), 45, null, 60);
                    Require(h.Append(id, t.AddSeconds(420), null, C(60, 4000), 60).ReadBytes == null, "missing");
                    Require(h.Append(id, t.AddHours(1), null, C(90, 5000), 60).ReadBytes == null, "gap");
                    h.Append("other", t.AddSeconds(30), null, C(300, 0), 30);
                    h.Break("other");
                    h.Append("other", t.AddSeconds(60), null, C(900, 0), 30);
                    h.Append("other", t.AddSeconds(90), null, C(1200, 0), 30);
                    h.Append("other", t.AddSeconds(120), null, C(1800, 0), 30);
                    var split = h.Query("other", t, t.AddSeconds(180), 2, 300);
                    Require(split[0].ReadBps == 10 && split[1].ReadBps == 20, "gap inside bucket");
                    h.Append("peak",t,28,null,60);
                    h.Append("peak",t.AddMinutes(1),58,null,60);
                    h.Append("peak",t.AddMinutes(2),null,null,60);
                    var peak=h.Query("peak",t.AddMinutes(-1),t.AddMinutes(3),1).Single();
                    Require(peak.MinTemperature==28 && peak.MaxTemperature==58 && peak.Temperature==43 &&
                            peak.TemperatureUtc==t.AddMinutes(1),"true extrema and last temperature time");
                }
                using (var h = new History(path))
                {
                    Require(h.Query(id, t, t.AddSeconds(30), 2).Single().ReadBytes == 300, "persistence");
                    Require(h.Append(id, t.AddMinutes(61), null, C(120, 6000), 60).ReadBytes == null, "restart");
                    h.Append(id, t.AddDays(366), 50, C(200, 7000), 60);
                    Require(h.Query(id, t.AddDays(-1), t.AddDays(366), 540).Single().Temperature == 50, "retention");
                }
            }
            finally
            {
                foreach (string suffix in new[] { "", "-wal", "-shm", "-journal" }) File.Delete(path + suffix);
            }
        }
    }
}
